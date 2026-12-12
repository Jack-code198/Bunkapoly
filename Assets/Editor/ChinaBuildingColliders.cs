#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Bunkapoly > China Buildings: Colliders + Weather Names (open scene)
/// Every building and statue of the China map (storehouses HZ026, corner houses HZ046, towers KF006C,
/// guardian lions, kneeling soldiers) gets a MeshCollider on each of its meshes, so players bump into them
/// and rain / snow particles land on them. The guardian lions (named "model") are renamed "GuardianLion"
/// so WeatherFx puts snow caps and drips on them too. Run it in China and in China3D
/// (Copy China Layout into China3D runs it for you).
/// </summary>
public static class ChinaBuildingColliders
{
    static readonly string[] Prefixes = { "HZ026", "HZ046", "KF006C", "GuardianLion", "KneelSoldier" };

    [MenuItem("Bunkapoly/China Buildings: Colliders + Weather Names (open scene)")]
    public static void RunOnOpenScene()
    {
        Scene s = SceneManager.GetActiveScene();
        int n = Apply(s, out int renamed, out int buildings);
        EditorSceneManager.MarkSceneDirty(s);
        EditorUtility.DisplayDialog("China Buildings",
            $"{buildings} buildings / statues checked in {s.name}.\nAdded {n} mesh colliders, renamed {renamed} lions to GuardianLion.\n\nCtrl+S to save.", "OK");
    }

    /// <summary>Returns how many colliders were added.</summary>
    public static int Apply(Scene scene, out int renamed, out int buildings)
    {
        renamed = 0; buildings = 0;
        int added = 0;
        foreach (GameObject root in scene.GetRootGameObjects())
            added += Walk(root.transform, 0, ref renamed, ref buildings);
        return added;
    }

    static int Walk(Transform t, int depth, ref int renamed, ref int buildings)
    {
        GameObject g = t.gameObject;
        if (IsLion(g)) { Undo.RecordObject(g, "Rename lion"); g.name = "GuardianLion" + g.name.Substring(5); renamed++; }
        if (IsBuilding(g.name)) { buildings++; return AddColliders(g); }
        if (depth >= 3) return 0;   // decor sits at the root (China) or under MapScale (China3D)
        int n = 0;
        foreach (Transform c in t) n += Walk(c, depth + 1, ref renamed, ref buildings);
        return n;
    }

    // "model", "model (3)" made from the guardian lion scan
    static bool IsLion(GameObject g)
    {
        if (!(g.name == "model" || g.name.StartsWith("model ("))) return false;
        GameObject src = PrefabUtility.GetCorrespondingObjectFromSource(g);
        string path = src != null ? AssetDatabase.GetAssetPath(src) : "";
        return path.Contains("guardian-lion") || path.Contains("lion");
    }

    static bool IsBuilding(string n)
    {
        foreach (string p in Prefixes) if (n.StartsWith(p)) return true;
        return false;
    }

    static int AddColliders(GameObject building)
    {
        int n = 0;
        foreach (MeshFilter mf in building.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null || mf.GetComponent<Collider>() != null) continue;
            if (mf.GetComponent<Renderer>() == null) continue;
            MeshCollider mc = Undo.AddComponent<MeshCollider>(mf.gameObject);
            mc.sharedMesh = mf.sharedMesh;
            n++;
        }
        foreach (SkinnedMeshRenderer sr in building.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (sr.sharedMesh == null || sr.GetComponent<Collider>() != null) continue;
            MeshCollider mc = Undo.AddComponent<MeshCollider>(sr.gameObject);
            mc.sharedMesh = sr.sharedMesh;
            n++;
        }
        return n;
    }
}
#endif
