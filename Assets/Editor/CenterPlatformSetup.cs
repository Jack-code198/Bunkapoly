using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Add Center Platform To This Scene   (open Japan3D first)
/// 1. Deletes the old AirWall_* objects (the walls around the centre platform; the brawl now walls the TABLE EDGE instead).
/// 2. Puts Assets/Scenes/CenterPlatform.prefab in the scene, at the same place as in the Japan board scene.
/// 3. Gives the pagodas / torii on it colliders if they have none (so nobody walks through them, and you can jump on them).
/// 4. Moves every snow pile, brawl spawn point, the test player and the sandbags that now stand inside something
///    to the nearest free floor spot.
/// Everything can be undone with Ctrl+Z. Save the scene afterwards (Ctrl+S).
/// </summary>
public static class CenterPlatformSetup
{
    private const string PrefabPath = "Assets/Scenes/CenterPlatform.prefab";

    [MenuItem("Bunkapoly/Add Center Platform To This Scene")]
    public static void Run()
    {
        var scene = EditorSceneManager.GetActiveScene();
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) { EditorUtility.DisplayDialog("Center Platform", "Not found: " + PrefabPath, "OK"); return; }
        if (!EditorUtility.DisplayDialog("Center Platform",
                "Scene: " + scene.name + "\n\n- delete the AirWall_* objects\n- add CenterPlatform\n- give its buildings colliders\n- move snow piles / spawn points / player / sandbags out of buildings\n\nCtrl+Z undoes it.", "Do it", "Cancel"))
            return;
        Undo.SetCurrentGroupName("Add Center Platform");
        int group = Undo.GetCurrentGroup();

        // ---- 1. old air walls ----
        int walls = 0;
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t == null || t.gameObject.scene != scene) continue;
            if (!t.name.StartsWith("AirWall", System.StringComparison.OrdinalIgnoreCase)) continue;
            if (PrefabUtility.IsPartOfPrefabInstance(t.gameObject) && !PrefabUtility.IsAddedGameObjectOverride(t.gameObject) && !PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject))
            {
                // part of a model prefab: cannot be deleted from the scene, switch it off for good instead
                Undo.RecordObject(t.gameObject, "Air wall off");
                t.gameObject.SetActive(false);
                walls++;
                continue;
            }
            Undo.DestroyObjectImmediate(t.gameObject);
            walls++;
        }

        // ---- 2. the platform ----
        GameObject platform = null;
        foreach (GameObject root in scene.GetRootGameObjects())
            if (PrefabUtility.GetCorrespondingObjectFromSource(root) == prefab) { platform = root; break; }
        bool added = false;
        if (platform == null)
        {
            platform = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            // same place as in the Japan scene (child of Board, which sits at the origin): the prefab keeps those values
            platform.transform.SetLocalPositionAndRotation(prefab.transform.localPosition, prefab.transform.localRotation);
            platform.transform.localScale = prefab.transform.localScale;
            Undo.RegisterCreatedObjectUndo(platform, "Add Center Platform");
            added = true;
        }

        // ---- 3. colliders on the buildings ----
        int cols = 0;
        foreach (Transform child in platform.transform)
        {
            if (child.GetComponentInChildren<Collider>(true) != null) continue;
            HashSet<Renderer> skip = new HashSet<Renderer>();
            foreach (LODGroup lg in child.GetComponentsInChildren<LODGroup>(true))
            {
                LOD[] lods = lg.GetLODs();
                for (int i = 1; i < lods.Length; i++) foreach (Renderer r in lods[i].renderers) if (r != null) skip.Add(r);
            }
            foreach (MeshFilter mf in child.GetComponentsInChildren<MeshFilter>(true))
            {
                Renderer r = mf.GetComponent<Renderer>();
                if (mf.sharedMesh == null || r == null || skip.Contains(r)) continue;
                MeshCollider mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
                mc.sharedMesh = mf.sharedMesh;
                cols++;
            }
        }
        Physics.SyncTransforms();

        // ---- 4. move things that now stand inside a building ----
        Vector3 centre = platform.transform.position;
        BrawlMatchManager bm = Object.FindFirstObjectByType<BrawlMatchManager>(FindObjectsInactive.Include);
        List<Transform> movers = new List<Transform>();
        foreach (SnowPile sp in Object.FindObjectsByType<SnowPile>(FindObjectsInactive.Include, FindObjectsSortMode.None)) movers.Add(sp.transform);
        foreach (TrainingDummy d in Object.FindObjectsByType<TrainingDummy>(FindObjectsInactive.Include, FindObjectsSortMode.None)) movers.Add(d.transform);
        if (bm != null)
        {
            centre.y = bm.transform.position.y;
            if (bm.spawnPoints != null) foreach (Transform s in bm.spawnPoints) if (s != null) movers.Add(s);
            if (bm.offlinePlayer != null) movers.Add(bm.offlinePlayer.transform);
        }
        int moved = 0;
        List<Vector3> taken = new List<Vector3>();
        foreach (Transform t in movers)
        {
            if (t == null || t.gameObject.scene != scene) continue;
            bool isPile = t.GetComponent<SnowPile>() != null;
            float r = isPile ? 0.6f : 0.35f;
            if (Free(t.position, r, t, taken, out Vector3 g)) { taken.Add(t.position); continue; }
            if (!FindNearestFree(t.position, r, t, taken, out g)) { Debug.LogWarning("[CenterPlatform] No free spot found near " + t.name, t); continue; }
            Undo.RecordObject(t, "Move out of building");
            Vector3 p = t.position;
            float lift = p.y - GroundY(p, t);   // keep the same height above the floor (players / dummies stand on it)
            t.position = new Vector3(g.x, g.y + (float.IsNaN(lift) ? 0f : Mathf.Max(0f, lift)), g.z);
            taken.Add(t.position);
            moved++;
        }

        EditorSceneManager.MarkSceneDirty(scene);
        Undo.CollapseUndoOperations(group);
        Selection.activeGameObject = platform;
        string msg = (added ? "CenterPlatform added." : "CenterPlatform was already in the scene.")
                     + "\nAir walls removed / switched off: " + walls
                     + "\nColliders added to buildings: " + cols
                     + "\nMoved out of buildings: " + moved + " (snow piles, spawn points, player, sandbags)"
                     + "\n\nSave the scene (Ctrl+S).";
        Debug.Log("[CenterPlatform] " + msg.Replace("\n", "  "), platform);
        EditorUtility.DisplayDialog("Center Platform", msg, "OK");
    }

    private static float GroundY(Vector3 p, Transform ignore)
    {
        float best = float.MaxValue, y = float.NaN;
        foreach (RaycastHit h in Physics.RaycastAll(p + Vector3.up * 0.5f, Vector3.down, 5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.transform.IsChildOf(ignore)) continue;
            if (h.distance < best) { best = h.distance; y = h.point.y; }
        }
        return float.IsNaN(y) ? p.y : y;
    }

    /// <summary>Floor at p is flat, not on a roof, and nothing (building, lantern, tree) stands within r.</summary>
    private static bool Free(Vector3 p, float r, Transform ignore, List<Vector3> taken, out Vector3 ground)
    {
        ground = p;
        RaycastHit best = default; bool hit = false; float bd = float.MaxValue;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(p.x, p.y + 30f, p.z), Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.transform.IsChildOf(ignore) || h.collider.GetComponentInParent<SnowPile>() != null) continue;
            if (h.distance < bd) { bd = h.distance; best = h; hit = true; }
        }
        if (!hit || best.normal.y < 0.85f || Mathf.Abs(best.point.y - p.y) > 1.2f) return false;   // roof / slope / hole
        ground = best.point;
        foreach (Collider c in Physics.OverlapCapsule(ground + Vector3.up * (r + 0.05f), ground + Vector3.up * 1.6f, r, ~0, QueryTriggerInteraction.Ignore))
        {
            if (c == best.collider || c.transform.IsChildOf(ignore) || c.GetComponentInParent<SnowPile>() != null) continue;
            return false;
        }
        foreach (Vector3 q in taken) { Vector3 a = q - ground; a.y = 0f; if (a.magnitude < r * 2.5f) return false; }
        return true;
    }

    private static bool FindNearestFree(Vector3 from, float r, Transform ignore, List<Vector3> taken, out Vector3 g)
    {
        for (float d = 0.5f; d <= 15f; d += 0.5f)
        {
            int n = Mathf.Max(8, Mathf.RoundToInt(d * 6f));
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                Vector3 p = from + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * d;
                if (Free(p, r, ignore, taken, out g)) return true;
            }
        }
        g = from;
        return false;
    }
}
