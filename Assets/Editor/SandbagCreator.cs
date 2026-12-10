using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Create Sandbag Character
/// Makes Assets/Prefabs/Sandbag.prefab: a real character (first one in the CharacterLibrary) that stands idle,
/// plays Hit Reaction when punched / hit by a snowball, shows HP and damage numbers, falls (Defeated) at 0 HP
/// and gets back up after a few seconds. Also puts one in the open scene, 3 m in front of the player.
/// Run "Bunkapoly > Setup Combat Animations" first so the Animator has the hit_reaction / defeated states.
/// To use another character: open the prefab and swap the model under "Visual" (keep its Animator Controller = PlayerAnim_Male_3D).
/// </summary>
public static class SandbagCreator
{
    private const string PrefabPath = "Assets/Prefabs/Sandbag.prefab";
    private const string ControllerPath = "Assets/Animation/PlayerAnim_Male_3D.controller";

    [MenuItem("Bunkapoly/Create Sandbag Character")]
    public static void Create()
    {
        // ---- size: same as the players ----
        float height = 0f;
        BrawlPlayer bpPrefab = AssetDatabase.LoadAssetAtPath<BrawlPlayer>("Assets/Prefabs/BrawlPlayer.prefab");
        if (bpPrefab != null) height = bpPrefab.characterHeight;
        PlayerControl player = null;
        foreach (PlayerControl p in Object.FindObjectsByType<PlayerControl>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (p.GetComponent<Unity.Netcode.NetworkObject>() == null) { player = p; break; }
        if (height <= 0f && player != null)
        {
            Bounds b = new Bounds(); bool any = false;
            foreach (Renderer r in player.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (any && b.size.y > 0.2f) height = b.size.y;
        }
        if (height <= 0f) height = 1.1f;

        // ---- model ----
        GameObject modelPrefab = null;
        CharacterLibrary lib = CharacterLibrary.Load();
        if (lib != null && lib.characters != null)
            foreach (CharacterLibrary.Entry e in lib.characters) if (e != null && e.prefab != null) { modelPrefab = e.prefab; break; }
        if (modelPrefab == null) modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Models/Male1.fbx");
        if (modelPrefab == null) { EditorUtility.DisplayDialog("Sandbag", "No character model found (CharacterLibrary or Assets/Models/Male1.fbx).", "OK"); return; }

        // ---- build ----
        GameObject root = new GameObject("Sandbag");
        CapsuleCollider col = root.AddComponent<CapsuleCollider>();
        col.height = height;
        col.radius = height * 0.22f;
        col.center = new Vector3(0f, height * 0.5f, 0f);

        Transform visual = new GameObject("Visual").transform;
        visual.SetParent(root.transform, false);

        GameObject model = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab, visual);
        model.name = "Model";
        model.transform.localPosition = Vector3.zero;
        model.transform.localRotation = Quaternion.identity;
        foreach (Collider c in model.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
        PlayerController.FitCharacterModel(model.transform, root.transform, height);

        Animator anim = model.GetComponentInChildren<Animator>(true);
        if (anim != null)
        {
            RuntimeAnimatorController ctrl = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            if (ctrl != null) anim.runtimeAnimatorController = ctrl;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        TrainingDummy td = root.AddComponent<TrainingDummy>();
        td.visual = visual;
        td.animator = anim;
        td.tiltWhenKnockedOut = false;   // plays the Defeated animation instead
        td.wobblePerForce = 0f;          // plays Hit Reaction instead of swaying
        td.labelHeight = height + 0.45f;
        td.maxHP = 100f;
        td.respawnDelay = 3f;

        if (!AssetDatabase.IsValidFolder("Assets/Prefabs")) AssetDatabase.CreateFolder("Assets", "Prefabs");
        GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
        Object.DestroyImmediate(root);
        if (prefab == null) { EditorUtility.DisplayDialog("Sandbag", "Could not save " + PrefabPath, "OK"); return; }

        // ---- one in the scene, in front of the player, facing them ----
        GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Vector3 pos = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;
        Quaternion rot = Quaternion.identity;
        if (player != null)
        {
            Vector3 fwd = player.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            pos = player.transform.position + fwd * 3f;
            rot = Quaternion.LookRotation(-fwd);
        }
        float best = float.MaxValue;
        foreach (RaycastHit h in Physics.RaycastAll(pos + Vector3.up * 5f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore))
            if ((player == null || !h.transform.IsChildOf(player.transform)) && h.distance < best) { best = h.distance; pos.y = h.point.y; }
        inst.transform.SetPositionAndRotation(pos, rot);
        Undo.RegisterCreatedObjectUndo(inst, "Create Sandbag");
        Selection.activeGameObject = inst;
        EditorSceneManager.MarkSceneDirty(inst.scene);
        Debug.Log("[Sandbag] Prefab saved to " + PrefabPath + " (height " + height.ToString("F2") + " m, model " + modelPrefab.name + ") and one placed in the scene. Save the scene (Ctrl+S).", inst);
    }
}
