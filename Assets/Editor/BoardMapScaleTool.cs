using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Scale Board Map (Japan, same as Japan3D)
/// Makes the board-game Japan scene as big as Japan3D: table, board, buildings, trees ... go under one "MapScale"
/// object scaled x1.5 around the board. Pawns, dice and the guardian statues keep their size; the cameras move
/// outwards so the overview still shows the whole board. The statues are put on the same spots as in Japan3D,
/// with a body capsule + base box so rain and snow land on them.
/// Run it ONCE (it refuses if the scene already has a MapScale object).
/// </summary>
public static class BoardMapScaleTool
{
    const string ScenePath = "Assets/Scenes/Japan.unity";
    const float Factor = 1.5f;

    // same spots as Japan3D (position, Y rotation)
    static readonly (string name, Vector3 pos, float yaw)[] Statues =
    {
        ("MisshakuKongo", new Vector3(20f, 7.548f, 20f), -135f),
        ("GobuJokyo",     new Vector3(20f, 7.94f, -20f),  -45f),
        ("Naraen",        new Vector3(-20f, 7.484f, -20f), 45f),
        ("Konpira",       new Vector3(-20.65f, 7.54f, 20.65f), 135f),
    };

    [MenuItem("Bunkapoly/Scale Board Map (Japan, same as Japan3D)")]
    public static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        foreach (GameObject r in scene.GetRootGameObjects())
            if (r.name == "MapScale")
            {
                EditorUtility.DisplayDialog("Scale Board Map", "Japan already has a MapScale object - it was scaled before. Nothing changed.", "OK");
                return;
            }

        BoardGenerator board = Object.FindFirstObjectByType<BoardGenerator>();
        Vector3 pivot = board != null ? board.transform.position : Vector3.zero;
        pivot.y = 0f;

        var holder = new GameObject("MapScale");
        holder.transform.position = pivot;

        int moved = 0, kept = 0, cams = 0;
        foreach (GameObject r in scene.GetRootGameObjects())
        {
            if (r == holder) continue;
            if (IsStatue(r)) continue;                                   // placed below
            if (IsCameraRoot(r))
            {
                r.transform.position = pivot + (r.transform.position - pivot) * Factor;   // keep looking at the whole board
                cams++;
                continue;
            }
            if (KeepsSize(r))
            {
                r.transform.position = pivot + (r.transform.position - pivot) * Factor;
                kept++;
                continue;
            }
            if (NotScenery(r)) continue;
            r.transform.SetParent(holder.transform, true);
            moved++;
        }
        holder.transform.localScale = Vector3.one * Factor;

        // pawns / dice that ended up inside MapScale (children of scenery) keep their size
        foreach (Transform t in holder.GetComponentsInChildren<Transform>(true))
            if (t != holder.transform && KeepsSize(t.gameObject) && !HasKeepParent(t, holder.transform)) { t.localScale /= Factor; kept++; }

        int statues = 0;
        foreach (var s in Statues)
        {
            GameObject g = FindRoot(scene, s.name);
            if (g == null) continue;
            g.transform.position = s.pos;
            g.transform.rotation = Quaternion.identity;      // fit the colliders unrotated, then turn to the board
            g.transform.localScale = Vector3.one * 8f;
            FitColliders(g);
            g.transform.rotation = Quaternion.Euler(0f, s.yaw, 0f);
            statues++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        string msg = $"Japan scaled x{Factor}: {moved} scenery roots, {kept} pawns/dice kept their size, {cams} cameras moved out, {statues} statues placed like Japan3D.";
        Debug.Log("[BoardMapScale] " + msg);
        EditorUtility.DisplayDialog("Scale Board Map", msg, "OK");
    }

    static bool IsStatue(GameObject g)
    {
        foreach (var s in Statues) if (g.name == s.name) return true;
        return false;
    }

    static GameObject FindRoot(UnityEngine.SceneManagement.Scene scene, string name)
    {
        foreach (GameObject r in scene.GetRootGameObjects()) if (r.name == name) return r;
        return null;
    }

    static bool IsCameraRoot(GameObject g) =>
        g.GetComponent<Camera>() != null || g.GetComponent<Unity.Cinemachine.CinemachineCamera>() != null;

    /// <summary>Pawns, dice and characters: same size, only move outwards with the map.</summary>
    static bool KeepsSize(GameObject g)
    {
        if (g.GetComponent<PlayerController>() != null) return true;
        if (g.name.StartsWith("Dice") && g.GetComponent<Rigidbody>() != null) return true;
        if (g.name.StartsWith("mixamorig")) return true;
        return false;
    }

    static bool HasKeepParent(Transform t, Transform stop)
    {
        for (Transform p = t.parent; p != null && p != stop; p = p.parent) if (KeepsSize(p.gameObject)) return true;
        return false;
    }

    /// <summary>Lights, UI, managers, network objects: left alone.</summary>
    static bool NotScenery(GameObject g)
    {
        if (g.GetComponent<Light>() != null || g.GetComponent<Canvas>() != null) return true;
        if (g.GetComponent<UnityEngine.EventSystems.EventSystem>() != null) return true;
        if (g.GetComponentInChildren<Unity.Netcode.NetworkObject>(true) != null) return true;
        if (g.GetComponent("Volume") != null) return true;
        return g.GetComponentInChildren<Renderer>(true) == null && g.GetComponentInChildren<Collider>(true) == null;
    }

    /// <summary>Body capsule + base box on the statue root (local space), like the Japan3D statue colliders. Call unrotated.</summary>
    static void FitColliders(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return;
        Bounds w = rs[0].bounds; foreach (var r in rs) w.Encapsulate(r.bounds);
        float s = Mathf.Max(0.0001f, go.transform.lossyScale.y);

        CapsuleCollider cap = go.GetComponent<CapsuleCollider>();
        if (cap == null) cap = go.AddComponent<CapsuleCollider>();
        cap.direction = 1;
        cap.radius = Mathf.Min(w.size.x, w.size.z) * 0.425f / s;
        cap.height = w.size.y * 0.85f / s;
        cap.center = go.transform.InverseTransformPoint(new Vector3(w.center.x, w.min.y + w.size.y * 0.425f, w.center.z));

        BoxCollider box = go.GetComponent<BoxCollider>();
        if (box == null) box = go.AddComponent<BoxCollider>();
        float baseH = w.size.y * 0.14f;                               // the rock the statue stands on
        box.size = new Vector3(w.size.x * 0.8f, baseH, w.size.z * 0.9f) / s;
        box.center = go.transform.InverseTransformPoint(new Vector3(w.center.x, w.min.y + baseH * 0.5f, w.center.z));
    }
}
