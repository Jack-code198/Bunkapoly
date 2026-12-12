#if UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Bunkapoly > Copy China Layout into China3D
/// Copies the board (tiles, black base, center platform) and every decoration (bamboo, willows, towers,
/// storehouses, kneeling soldiers, lanterns...) from China.unity into China3D.unity, under its "MapScale"
/// object (x1.5), the same way Japan3D is set up. The generated Board stays switched off, so there are no
/// AirWalls and no DiceFloor on the center platform. Safe to run again: the old copies are replaced.
/// </summary>
public static class ChinaLayoutCopier
{
    const string SourceScene = "Assets/Scenes/China.unity";
    const string TargetScene = "Assets/Scenes/China3D.unity";

    // root objects of China.unity that are game logic, cameras, UI or already in China3D - never copied
    static readonly HashSet<string> SkipRoots = new HashSet<string>
    {
        "Main Camera", "Directional Light", "Global Volume", "Event System", "DiceManager", "BoardCameraController",
        "BGM", "UI Sound", "SFX Sound", "GameUIManager", "Board", "DiceCamera", "MainCamera", "CardManager",
        "DevTestManager", "TradeManager", "BottomRightEventLogUI", "TradePanelUI", "NetworkGameState",
        "OfflineMatchBootstrap", "CardVfxManager", "House", "Cube", "table", "Householdmaterial",
        "Dice1", "Dice2", "player ", "player", "player 1", "player 2", "player 3", "MapScale", "BrawlMatch", "TrainingDummy",
    };

    // children of China's Board that make up the map (DiceFloor and AirWall_* are left out on purpose)
    static bool IsBoardPart(string n) => n.StartsWith("Tile_") || n == "BlackBase" || n == "CenterPlatform";

    [MenuItem("Bunkapoly/Copy China Layout into China3D")]
    public static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Scene target = EditorSceneManager.OpenScene(TargetScene, OpenSceneMode.Single);
        Scene source = EditorSceneManager.OpenScene(SourceScene, OpenSceneMode.Additive);
        SceneManager.SetActiveScene(target);

        Transform mapScale = FindRoot(target, "MapScale");
        GameObject srcBoard = FindRoot(source, "Board")?.gameObject;
        if (mapScale == null || srcBoard == null)
        {
            EditorUtility.DisplayDialog("Copy China Layout", (mapScale == null ? "China3D has no 'MapScale' object." : "China has no 'Board' object.") + " Nothing was changed.", "OK");
            EditorSceneManager.CloseScene(source, true);
            return;
        }

        // what will be copied
        var parts = new List<Transform>();
        foreach (Transform c in srcBoard.transform) if (IsBoardPart(c.name)) parts.Add(c);
        var decor = new List<GameObject>();
        foreach (GameObject r in source.GetRootGameObjects())
        {
            if (SkipRoots.Contains(r.name) || r.name.StartsWith("Vcam_")) continue;
            if (r.GetComponentInChildren<Canvas>(true) != null || r.GetComponentInChildren<Camera>(true) != null) continue;
            if (r.GetComponentInChildren<Renderer>(true) == null) continue;   // only things you can see
            decor.Add(r);
        }

        // remove the old board parts (Japan tiles) and copies from an earlier run
        var names = new HashSet<string>();
        foreach (GameObject d in decor) names.Add(d.name);
        int removed = 0;
        for (int i = mapScale.childCount - 1; i >= 0; i--)
        {
            Transform c = mapScale.GetChild(i);
            if (IsBoardPart(c.name) || c.name == "DiceFloor" || c.name.StartsWith("AirWall") || names.Contains(c.name) || c.name.StartsWith("GuardianLion"))
            {
                Undo.DestroyObjectImmediate(c.gameObject);
                removed++;
            }
        }

        var log = new StringBuilder();
        foreach (Transform p in parts) Clone(p.gameObject, mapScale);
        foreach (GameObject d in decor) { Clone(d, mapScale); log.Append(d.name).Append(", "); }

        // center platform: no invisible walls / blockers left on it
        Transform center = mapScale.Find("CenterPlatform");
        if (center != null) StripInvisibleColliders(center);

        // every building / statue gets mesh colliders, the lions get a name WeatherFx knows
        int cols = ChinaBuildingColliders.Apply(target, out int lions, out int blds);
        Debug.Log($"[ChinaLayoutCopier] colliders: {cols} added on {blds} buildings / statues, {lions} lions renamed");
        int trees = TreeTrunkColliders.AddToTreesUnder(mapScale);   // bamboo, willows, pines: a collider round the trunk only
        Debug.Log($"[ChinaLayoutCopier] trunk colliders on {trees} trees (bamboo / willow / pine)");

        // the old generated Board in China3D stays off (it would make AirWalls again)
        Transform oldBoard = FindRoot(target, "Board");
        if (oldBoard != null) oldBoard.gameObject.SetActive(false);

        EditorSceneManager.CloseScene(source, true);
        EditorSceneManager.MarkSceneDirty(target);
        EditorSceneManager.SaveScene(target);

        Debug.Log($"[ChinaLayoutCopier] China3D: removed {removed} old objects, copied {parts.Count} board parts and {decor.Count} decorations: {log}");
        EditorUtility.DisplayDialog("Copy China Layout",
            $"Done. China3D now has China's board ({parts.Count} parts) and {decor.Count} decorations under MapScale (x1.5).\nThe scene was saved.", "OK");
    }

    static Transform FindRoot(Scene s, string name)
    {
        foreach (GameObject r in s.GetRootGameObjects()) if (r.name == name) return r.transform;
        return null;
    }

    /// <summary>Copies one object (keeps the prefab link and its overrides for prefab instances) into MapScale with the same pose it had in China.</summary>
    static GameObject Clone(GameObject src, Transform parent)
    {
        GameObject copy;
        if (PrefabUtility.IsAnyPrefabInstanceRoot(src) && PrefabUtility.GetCorrespondingObjectFromSource(src) != null)
        {
            copy = (GameObject)PrefabUtility.InstantiatePrefab(PrefabUtility.GetCorrespondingObjectFromSource(src), parent);
            PropertyModification[] mods = PrefabUtility.GetPropertyModifications(src);
            if (mods != null) PrefabUtility.SetPropertyModifications(copy, mods);
            copy.transform.SetParent(parent, false);
        }
        else
        {
            copy = Object.Instantiate(src, parent);
        }
        copy.name = src.name;
        copy.SetActive(src.activeSelf);
        // China's roots sit at the origin with scale 1, so its world pose becomes the local pose under MapScale
        copy.transform.localPosition = src.transform.position;
        copy.transform.localRotation = src.transform.rotation;
        copy.transform.localScale = src.transform.lossyScale;
        Undo.RegisterCreatedObjectUndo(copy, "Copy China Layout");
        return copy;
    }

    /// <summary>Removes colliders you can't see (air walls, dice floor) from the center platform and below it.</summary>
    static void StripInvisibleColliders(Transform root)
    {
        foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
        {
            if (c == null) continue;   // its object was already removed above
            Renderer r = c.GetComponent<Renderer>();
            if (c.name.StartsWith("AirWall") || c.name == "DiceFloor") { Object.DestroyImmediate(c.gameObject); continue; }
            if (r == null || !r.enabled) Object.DestroyImmediate(c);
        }
    }
}
#endif
