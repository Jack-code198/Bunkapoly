using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Add Trunk Colliders To Trees
/// Gives every tree a Capsule Collider around its TRUNK only (not the leaves), so players can't walk through trees
/// but don't get stuck on the branches. Snowballs hit the trunk too.
///  - Something selected in the Hierarchy: only those objects.
///  - Nothing selected: every object in the open scene whose name contains "Tree" (e.g. SakuraTree_B, JapaneseMapleTree_C).
/// The trunk is measured from the mesh near the ground. Running it again replaces the colliders it made before. Ctrl+Z undoes it.
/// </summary>
public static class TreeTrunkColliders
{
    private const string Marker = "TrunkColliderMarker";   // name of an empty child that marks "this collider was made by the tool"

    [MenuItem("Bunkapoly/Add Trunk Colliders To Trees")]
    public static void Run()
    {
        List<Transform> trees = new List<Transform>();
        if (Selection.transforms.Length > 0) trees.AddRange(Selection.transforms);
        else
        {
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (t.name.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                // only the top object of a tree (skip children whose parent is also a tree)
                if (t.parent != null && t.parent.name.IndexOf("Tree", System.StringComparison.OrdinalIgnoreCase) >= 0) continue;
                trees.Add(t);
            }
        }

        int done = 0, skipped = 0;
        foreach (Transform t in trees)
        {
            if (AddTrunk(t)) done++; else skipped++;
        }
        if (done > 0) EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        Debug.Log("[TreeTrunkColliders] Trunk colliders added to " + done + " trees" + (skipped > 0 ? " (" + skipped + " skipped: no mesh)" : "") + ". Save the scene (Ctrl+S).");
    }

    private static bool AddTrunk(Transform tree)
    {
        // world points of every mesh of the tree
        List<Vector3> pts = new List<Vector3>();
        Bounds all = new Bounds(); bool any = false;
        foreach (MeshFilter mf in tree.GetComponentsInChildren<MeshFilter>())
        {
            Mesh m = mf.sharedMesh;
            Renderer r = mf.GetComponent<Renderer>();
            if (m == null || r == null || !r.enabled) continue;
            if (!any) { all = r.bounds; any = true; } else all.Encapsulate(r.bounds);
            Vector3[] v = m.vertices;
            Matrix4x4 l2w = mf.transform.localToWorldMatrix;
            int step = Mathf.Max(1, v.Length / 20000);   // big meshes: sample
            for (int i = 0; i < v.Length; i += step) pts.Add(l2w.MultiplyPoint3x4(v[i]));
        }
        if (!any || pts.Count == 0) return false;

        float minY = all.min.y, h = Mathf.Max(0.01f, all.size.y);

        // trunk = the points a little above the ground (above the root flare, below the leaves)
        float lo = minY + h * 0.06f, hi = minY + h * 0.22f;
        List<Vector2> trunk = new List<Vector2>();
        foreach (Vector3 p in pts) if (p.y >= lo && p.y <= hi) trunk.Add(new Vector2(p.x, p.z));

        Vector2 centre; float radius;
        if (trunk.Count >= 8)
        {
            centre = Vector2.zero;
            foreach (Vector2 p in trunk) centre += p;
            centre /= trunk.Count;
            List<float> d = new List<float>();
            foreach (Vector2 p in trunk) d.Add(Vector2.Distance(p, centre));
            d.Sort();
            radius = d[Mathf.Clamp(Mathf.RoundToInt(d.Count * 0.8f), 0, d.Count - 1)];   // ignore a few stray points
            radius = Mathf.Clamp(radius, h * 0.015f, h * 0.12f);
        }
        else
        {
            centre = new Vector2(all.center.x, all.center.z);
            radius = h * 0.05f;
        }
        float capHeight = h * 0.45f;   // up to where the leaves start

        // remove a collider this tool made before
        Transform mark = tree.Find(Marker);
        if (mark != null)
        {
            CapsuleCollider oldCol = tree.GetComponent<CapsuleCollider>();
            if (oldCol != null) Undo.DestroyObjectImmediate(oldCol);
            Undo.DestroyObjectImmediate(mark.gameObject);
        }

        CapsuleCollider col = Undo.AddComponent<CapsuleCollider>(tree.gameObject);
        // which local axis of the tree points up in the world (FBX trees are sometimes rotated -90 on X)
        Vector3[] axes = { tree.right, tree.up, tree.forward };
        int dir = 1; float best = -1f;
        for (int i = 0; i < 3; i++) { float d = Mathf.Abs(Vector3.Dot(axes[i].normalized, Vector3.up)); if (d > best) { best = d; dir = i; } }
        Vector3 ls = tree.lossyScale;
        float[] sc = { Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z) };
        float sUp = Mathf.Max(0.0001f, sc[dir]);
        float sSide = 0.0001f;
        for (int i = 0; i < 3; i++) if (i != dir) sSide = Mathf.Max(sSide, sc[i]);
        col.direction = dir;
        col.center = tree.InverseTransformPoint(new Vector3(centre.x, minY + capHeight * 0.5f, centre.y));
        col.radius = radius / sSide;
        col.height = Mathf.Max(capHeight / sUp, col.radius * 2f);

        GameObject marker = new GameObject(Marker);
        marker.hideFlags = HideFlags.HideInHierarchy;
        Undo.RegisterCreatedObjectUndo(marker, "Trunk collider");
        marker.transform.SetParent(tree, false);
        EditorUtility.SetDirty(tree.gameObject);
        return true;
    }
}
