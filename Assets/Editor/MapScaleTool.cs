using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Scale Brawl Map (Japan3D + China3D)
/// Makes the whole map (table, room, buildings, trees, platform ...) bigger around BrawlMatch, while the characters,
/// snow piles and sandbags keep their size (they only move outwards with the map).
/// How: every scenery root is put under one object "MapScale" and that object is scaled. Running it again scales
/// further (1.5 then 1.5 again = 2.25). Undo: run it with the inverse factor (e.g. 0.6667), or revert the scene.
/// </summary>
public class MapScaleTool : EditorWindow
{
    private float factor = 1.5f;
    private bool japan = true, china = true;
    private static readonly string[] ScenePaths = { "Assets/Scenes/Japan3D.unity", "Assets/Scenes/China3D.unity" };

    [MenuItem("Bunkapoly/Scale Brawl Map (Japan3D + China3D)")]
    public static void Open() { GetWindow<MapScaleTool>(true, "Scale Brawl Map", true).minSize = new Vector2(360, 200); }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Makes the Brawl / Training map bigger. Characters, snow piles and sandbags keep their size.\nThe scenes are opened, scaled and saved one after the other.", MessageType.Info);
        factor = EditorGUILayout.Slider("Scale factor", factor, 0.5f, 3f);
        japan = EditorGUILayout.Toggle("Japan3D", japan);
        china = EditorGUILayout.Toggle("China3D", china);
        GUILayout.Space(8);
        if (GUILayout.Button("Scale", GUILayout.Height(32)))
        {
            if (Mathf.Abs(factor - 1f) < 0.001f) return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string start = EditorSceneManager.GetActiveScene().path;
            List<string> report = new List<string>();
            for (int i = 0; i < ScenePaths.Length; i++)
            {
                if ((i == 0 && !japan) || (i == 1 && !china)) continue;
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePaths[i]) == null) { report.Add(ScenePaths[i] + ": not found"); continue; }
                var scene = EditorSceneManager.OpenScene(ScenePaths[i], OpenSceneMode.Single);
                report.Add(scene.name + ": " + ScaleScene(scene, factor));
                EditorSceneManager.MarkSceneDirty(scene);
                EditorSceneManager.SaveScene(scene);
            }
            if (!string.IsNullOrEmpty(start)) EditorSceneManager.OpenScene(start, OpenSceneMode.Single);
            string msg = string.Join("\n", report);
            Debug.Log("[MapScale] " + msg.Replace("\n", "  |  "));
            EditorUtility.DisplayDialog("Scale Brawl Map", msg, "OK");
        }
    }

    /// <summary>Things that keep their size and only move with the map.</summary>
    private static bool KeepsSize(Transform t) =>
        t.GetComponent<PlayerControl>() != null || t.GetComponent<TrainingDummy>() != null || t.GetComponent<SnowPile>() != null || t.GetComponent<BrawlPlayer>() != null;

    /// <summary>Roots that are not scenery (cameras, lights, UI, managers, network objects): left alone.</summary>
    private static bool NotScenery(GameObject g)
    {
        // the root object itself (a lantern's little light deep inside a building does not count)
        if (g.GetComponent<Camera>() != null || g.GetComponent<Light>() != null || g.GetComponent<Canvas>() != null) return true;
        if (g.GetComponent<UnityEngine.EventSystems.EventSystem>() != null || g.GetComponent<Unity.Cinemachine.CinemachineCamera>() != null) return true;
        if (g.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) != null) return true;   // BrawlMatch, NetworkGameState
        if (g.GetComponent("Volume") != null) return true;
        return g.GetComponentInChildren<Renderer>(true) == null && g.GetComponentInChildren<Collider>(true) == null;
    }

    private static string ScaleScene(UnityEngine.SceneManagement.Scene scene, float f)
    {
        BrawlMatchManager bm = null;
        foreach (GameObject r in scene.GetRootGameObjects()) { bm = r.GetComponentInChildren<BrawlMatchManager>(true); if (bm != null) break; }
        Vector3 pivot = bm != null ? bm.transform.position : Vector3.zero;

        // 1) the MapScale parent (made once, at the pivot)
        GameObject holder = null;
        foreach (GameObject r in scene.GetRootGameObjects()) if (r.name == "MapScale") { holder = r; break; }
        if (holder == null)
        {
            holder = new GameObject("MapScale");
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(holder, scene);
            holder.transform.position = pivot;
        }

        // size-keeping things that are NOT going to be inside MapScale and are not roots (e.g. piles under BrawlMatch)
        List<Transform> looseKeeps = new List<Transform>();
        foreach (GameObject r in scene.GetRootGameObjects())
        {
            if (r == holder || !NotScenery(r)) continue;
            foreach (Transform t in r.GetComponentsInChildren<Transform>(true))
                if (t != r.transform && KeepsSize(t) && !HasKeepParent(t, r.transform)) looseKeeps.Add(t);
        }

        // 2) scenery roots go under it; size-keeping roots (player, sandbags, piles) just move outwards
        int moved = 0, kept = 0;
        foreach (Transform t in looseKeeps) { t.position = pivot + (t.position - pivot) * f; kept++; }
        foreach (GameObject r in scene.GetRootGameObjects())
        {
            if (r == holder) continue;
            if (KeepsSize(r.transform)) { r.transform.position = pivot + (r.transform.position - pivot) * f; kept++; continue; }
            if (NotScenery(r)) continue;
            r.transform.SetParent(holder.transform, true);
            moved++;
        }

        // 3) scale; anything inside that must keep its size gets the opposite scale
        holder.transform.localScale *= f;
        foreach (Transform t in holder.GetComponentsInChildren<Transform>(true))
            if (t != holder.transform && KeepsSize(t) && !HasKeepParent(t, holder.transform)) { t.localScale /= f; kept++; }

        // 4) brawl settings that are distances on the map
        if (bm != null)
        {
            Undo.RecordObject(bm, "Scale map");
            if (bm.spawnPoints != null)
                foreach (Transform s in bm.spawnPoints) if (s != null) s.position = pivot + (s.position - pivot) * f;
            bm.spawnRadius *= f;
            if (bm.pileAreaRadius > 0f) bm.pileAreaRadius *= f;
            bm.minDistanceBetweenPiles *= f;
            if (bm.weatherAreaSize > 0f) bm.weatherAreaSize *= f;
            bm.airWallHeight *= f;
            EditorUtility.SetDirty(bm);
        }
        return "map x" + holder.transform.localScale.x.ToString("0.###") + " (" + moved + " new scenery roots), " + kept + " characters / piles / sandbags kept their size";
    }

    private static bool HasKeepParent(Transform t, Transform stop)
    {
        for (Transform p = t.parent; p != null && p != stop; p = p.parent) if (KeepsSize(p)) return true;
        return false;
    }
}
