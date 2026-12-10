using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Setup Brawl Mode In This Scene  (open Japan3D first)
///  1. Builds Assets/Prefabs/BrawlPlayer.prefab from the test player in the scene (same PlayerControl settings, same size).
///  2. Adds it to DefaultNetworkPrefabs so every computer can spawn it.
///  3. Adds a "BrawlMatch" object (round manager), 4 spawn points and 4 snow piles around the test player.
/// Safe to run again: it rebuilds the prefab and replaces the BrawlMatch object.
/// Menu: Bunkapoly > Create Snow Pile  (one pile in front of the Scene view)
/// </summary>
public static class BrawlSetup
{
    private const string PrefabPath = "Assets/Prefabs/BrawlPlayer.prefab";
    private const string PrefabsListPath = "Assets/DefaultNetworkPrefabs.asset";
    private const string ControllerPath = "Assets/Animation/PlayerAnim_Male_3D.controller";
    private const string SnowMatPath = "Assets/Materials/Snow/Snow.mat";

    [MenuItem("Bunkapoly/Setup Brawl Mode In This Scene")]
    public static void Setup()
    {
        // ---- the single-player test character in the scene ----
        PlayerControl scenePlayer = null;
        foreach (PlayerControl p in Object.FindObjectsByType<PlayerControl>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (p.GetComponent<NetworkObject>() == null && p.gameObject.scene.IsValid()) { scenePlayer = p; break; }
        if (scenePlayer == null)
        {
            EditorUtility.DisplayDialog("Brawl setup", "No player with PlayerControl found in this scene.\nOpen Japan3D (the scene with your test player) and try again.", "OK");
            return;
        }
        CharacterController scc = scenePlayer.GetComponent<CharacterController>();
        Vector3 ls = scenePlayer.transform.lossyScale;
        float sy = Mathf.Abs(ls.y), sxz = Mathf.Max(Mathf.Abs(ls.x), Mathf.Abs(ls.z));

        // visible height of the test character = size of the brawl characters
        Bounds vb = new Bounds(); bool any = false;
        foreach (Renderer r in scenePlayer.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
            if (!any) { vb = r.bounds; any = true; } else vb.Encapsulate(r.bounds);
        }
        float charHeight = any && vb.size.y > 0.2f ? vb.size.y : scc.height * sy;

        // ---- 1. the prefab ----
        GameObject go = new GameObject("BrawlPlayer");
        CharacterController cc = go.AddComponent<CharacterController>();
        cc.height = scc.height * sy;
        cc.radius = scc.radius * sxz;
        cc.center = scc.center * sy;
        cc.slopeLimit = scc.slopeLimit;
        cc.stepOffset = Mathf.Min(scc.stepOffset * sy, cc.height * 0.3f);
        cc.skinWidth = Mathf.Max(0.01f, scc.skinWidth * sxz);

        PlayerControl pc = go.AddComponent<PlayerControl>();
        EditorUtility.CopySerialized(scenePlayer, pc);   // all your tuned settings (speeds, camera, attacks, aiming ...)
        pc.enabled = false;                               // BrawlPlayer turns it on for the owner only
        pc.animator = null;
        pc.cameraTarget = null;
        pc.playerVcam = null;
        pc.cam = null;
        pc.showDebugText = false;
        pc.groundOffset = Mathf.Max(0f, pc.groundOffset);

        go.AddComponent<NetworkObject>();
        NetworkTransform nt = go.AddComponent<NetworkTransform>();
        nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;   // each player moves their own character
        nt.SyncRotAngleX = false; nt.SyncRotAngleZ = false;
        nt.SyncScaleX = false; nt.SyncScaleY = false; nt.SyncScaleZ = false;
        nt.Interpolate = true;

        BrawlPlayer bp = go.AddComponent<BrawlPlayer>();
        bp.brawlController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
        bp.characterHeight = charHeight;

        if (!AssetDatabase.IsValidFolder("Assets/Prefabs")) AssetDatabase.CreateFolder("Assets", "Prefabs");
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        Object.DestroyImmediate(go);
        if (prefab == null) { EditorUtility.DisplayDialog("Brawl setup", "Could not save " + PrefabPath, "OK"); return; }

        // ---- 2. network prefab list ----
        NetworkPrefabsList list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabsListPath);
        if (list != null)
        {
            if (!list.Contains(prefab)) list.Add(new NetworkPrefab { Prefab = prefab });
            EditorUtility.SetDirty(list);
        }
        else Debug.LogWarning("[BrawlSetup] " + PrefabsListPath + " not found - add BrawlPlayer.prefab to the NetworkManager's prefab list by hand.");

        // ---- 3. scene objects ----
        GameObject old = GameObject.Find("BrawlMatch");
        if (old != null) Undo.DestroyObjectImmediate(old);

        Vector3 centre = scenePlayer.transform.position;
        GameObject m = new GameObject("BrawlMatch");
        Undo.RegisterCreatedObjectUndo(m, "Setup Brawl Mode");
        m.transform.position = centre;
        m.AddComponent<NetworkObject>();
        BrawlMatchManager mgr = m.AddComponent<BrawlMatchManager>();
        mgr.brawlPlayerPrefab = prefab;
        mgr.offlinePlayer = scenePlayer.gameObject;

        // win screen: copy the board game's WinCelebration settings (win / loser clips, fireworks ...) onto BrawlMatch
        WinCelebration boardWin = null;
        foreach (WinCelebration w in Object.FindObjectsByType<WinCelebration>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (w.gameObject != m) { boardWin = w; break; }
        WinCelebration wc = m.AddComponent<WinCelebration>();
        if (boardWin != null) EditorUtility.CopySerialized(boardWin, wc);
        else
        {
            AnimationClip win = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath("Assets/Animation/win.fbx"))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__")) { win = c; break; }
            if (win != null) wc.winClips = new[] { win };
            Debug.LogWarning("[BrawlSetup] No WinCelebration found in this scene to copy - added a new one (check its Win Clips / Loser Clips / Fireworks).");
        }
        wc.centerPoint = null;    // the stage is where the round ends
        wc.hideGameUI = true;

        float ring = Mathf.Max(3f, charHeight * 3.5f);
        mgr.spawnRadius = ring;
        mgr.spawnPoints = new Transform[4];
        for (int i = 0; i < 4; i++)
        {
            float a = i * Mathf.PI * 0.5f;
            Vector3 pos = Ground(centre + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * ring, scenePlayer.transform);
            GameObject sp = new GameObject("Spawn " + (i + 1));
            sp.transform.SetParent(m.transform, true);
            sp.transform.position = pos;
            Vector3 look = centre - pos; look.y = 0f;
            sp.transform.rotation = look.sqrMagnitude > 0.001f ? Quaternion.LookRotation(look) : Quaternion.identity;
            mgr.spawnPoints[i] = sp.transform;
        }

        GameObject piles = new GameObject("Snow Piles");
        piles.transform.SetParent(m.transform, true);
        for (int i = 0; i < 4; i++)
        {
            float a = (i + 0.5f) * Mathf.PI * 0.5f;
            Vector3 pos = Ground(centre + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * ring * 1.7f, scenePlayer.transform);
            MakeSnowPile(pos, charHeight).transform.SetParent(piles.transform, true);
        }

        Selection.activeGameObject = m;
        EditorSceneManager.MarkSceneDirty(m.scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[BrawlSetup] Done: prefab " + PrefabPath + " (character height " + charHeight.ToString("F2") + " m), registered in DefaultNetworkPrefabs, "
                  + "BrawlMatch + 4 spawn points + 4 snow piles added. Save the scene (Ctrl+S). Move the spawn points / piles if you like.", m);
    }

    [MenuItem("Bunkapoly/Create Snow Pile")]
    public static void CreateSnowPile()
    {
        Vector3 pos = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        float h = 1.1f;
        PlayerControl p = Object.FindFirstObjectByType<PlayerControl>();
        if (p != null)
        {
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>()) if (r.enabled && !(r is ParticleSystemRenderer)) { h = Mathf.Max(0.3f, r.bounds.size.y); break; }
            if (SceneView.lastActiveSceneView == null) pos = p.transform.position + p.transform.forward * 3f;
        }
        GameObject g = MakeSnowPile(Ground(pos, null), h);
        Undo.RegisterCreatedObjectUndo(g, "Create Snow Pile");
        Selection.activeGameObject = g;
        EditorSceneManager.MarkSceneDirty(g.scene);
    }

    private static GameObject MakeSnowPile(Vector3 pos, float charHeight)
    {
        Material snow = AssetDatabase.LoadAssetAtPath<Material>(SnowMatPath);
        if (snow == null)
        {
            if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
            if (!AssetDatabase.IsValidFolder("Assets/Materials/Snow")) AssetDatabase.CreateFolder("Assets/Materials", "Snow");
            Shader s = Shader.Find("Universal Render Pipeline/Lit");
            if (s == null) s = Shader.Find("Standard");
            Color c = new Color(0.94f, 0.97f, 1f);
            snow = new Material(s) { color = c };
            if (snow.HasProperty("_BaseColor")) snow.SetColor("_BaseColor", c);
            if (snow.HasProperty("_Smoothness")) snow.SetFloat("_Smoothness", 0.35f);
            AssetDatabase.CreateAsset(snow, SnowMatPath);
        }

        float k = Mathf.Max(0.5f, charHeight);   // pile size follows the character size
        GameObject root = new GameObject("Snow Pile");
        root.transform.position = pos;
        SnowPile pile = root.AddComponent<SnowPile>();
        pile.radius = 1.4f * k;
        Vector3[] offs = { new Vector3(0f, 0f, 0f), new Vector3(0.35f, 0f, 0.15f), new Vector3(-0.3f, 0f, 0.25f), new Vector3(0.05f, 0f, -0.35f) };
        float[] sizes = { 0.9f, 0.6f, 0.55f, 0.5f };
        for (int i = 0; i < offs.Length; i++)
        {
            GameObject b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            b.name = "Mound " + (i + 1);
            Object.DestroyImmediate(b.GetComponent<Collider>());   // walk-through: the pile is just a marker
            b.transform.SetParent(root.transform, false);
            float sz = sizes[i] * k;
            b.transform.localPosition = offs[i] * k;
            b.transform.localScale = new Vector3(sz, sz * 0.45f, sz);
            b.GetComponent<Renderer>().sharedMaterial = snow;
        }
        return root;
    }

    private static Vector3 Ground(Vector3 pos, Transform ignore)
    {
        RaycastHit[] hits = Physics.RaycastAll(pos + Vector3.up * 5f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (ignore != null && h.transform.IsChildOf(ignore)) continue;
            if (h.distance < best) { best = h.distance; pos.y = h.point.y; }
        }
        return pos;
    }
}
