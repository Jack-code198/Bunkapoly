using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Menu: Bunkapoly > Create Training Dummy. Builds a straw dummy 3 m in front of the player (or at the Scene view centre).</summary>
public static class TrainingDummyCreator
{
    private const string MatFolder = "Assets/Materials/TrainingDummy";

    [MenuItem("Bunkapoly/Create Training Dummy")]
    public static void Create()
    {
        // where to put it
        Vector3 pos; Quaternion rot = Quaternion.identity;
        PlayerControl player = Object.FindFirstObjectByType<PlayerControl>();
        if (player != null)
        {
            Vector3 fwd = player.transform.forward; fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();
            pos = player.transform.position + fwd * 3f;
            rot = Quaternion.LookRotation(-fwd, Vector3.up);   // face the player
        }
        else pos = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.pivot : Vector3.zero;

        // stand it on the ground
        RaycastHit[] hits = Physics.RaycastAll(pos + Vector3.up * 5f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        foreach (RaycastHit h in hits)
        {
            if (player != null && h.transform.IsChildOf(player.transform)) continue;
            if (h.distance < best) { best = h.distance; pos.y = h.point.y; }
        }

        Material straw = GetMat("Straw", new Color(0.86f, 0.72f, 0.42f));
        Material wood = GetMat("Wood", new Color(0.45f, 0.30f, 0.18f));
        Material rope = GetMat("Rope", new Color(0.70f, 0.15f, 0.12f));

        GameObject root = new GameObject("TrainingDummy");
        root.transform.SetPositionAndRotation(pos, rot);
        CapsuleCollider col = root.AddComponent<CapsuleCollider>();
        col.center = new Vector3(0f, 0.95f, 0f);
        col.height = 1.9f;
        col.radius = 0.35f;

        Transform visual = new GameObject("Visual").transform;
        visual.SetParent(root.transform, false);

        Part(PrimitiveType.Cylinder, "Base",  visual, new Vector3(0f, 0.04f, 0f), Vector3.zero, new Vector3(0.6f, 0.04f, 0.6f), wood);
        Part(PrimitiveType.Cylinder, "Pole",  visual, new Vector3(0f, 0.5f, 0f),  Vector3.zero, new Vector3(0.09f, 0.5f, 0.09f), wood);
        Part(PrimitiveType.Capsule,  "Body",  visual, new Vector3(0f, 1.15f, 0f), Vector3.zero, new Vector3(0.55f, 0.42f, 0.42f), straw);
        Part(PrimitiveType.Cylinder, "Belt",  visual, new Vector3(0f, 0.98f, 0f), Vector3.zero, new Vector3(0.5f, 0.035f, 0.4f), rope);
        Part(PrimitiveType.Cylinder, "Arms",  visual, new Vector3(0f, 1.3f, 0f),  new Vector3(0f, 0f, 90f), new Vector3(0.08f, 0.45f, 0.08f), wood);
        Part(PrimitiveType.Sphere,   "Head",  visual, new Vector3(0f, 1.68f, 0f), Vector3.zero, new Vector3(0.34f, 0.34f, 0.34f), straw);
        Part(PrimitiveType.Cylinder, "Band",  visual, new Vector3(0f, 1.72f, 0f), Vector3.zero, new Vector3(0.35f, 0.025f, 0.35f), rope);

        // match the player's size: the dummy is about as tall as the player (built 1.9 m tall)
        float scale = 1f;
        if (player != null)
        {
            Bounds b = new Bounds(); bool any = false;
            foreach (Renderer r in player.GetComponentsInChildren<Renderer>())
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r is ParticleSystemRenderer) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            if (any && b.size.y > 0.2f) scale = Mathf.Clamp(b.size.y * 1.1f / 1.9f, 0.2f, 3f);
        }
        root.transform.localScale = Vector3.one * scale;

        TrainingDummy td = root.AddComponent<TrainingDummy>();
        td.visual = visual;

        Undo.RegisterCreatedObjectUndo(root, "Create Training Dummy");
        Selection.activeGameObject = root;
        EditorSceneManager.MarkSceneDirty(root.scene);
        Debug.Log("[TrainingDummy] Created at " + pos.ToString("F2") + ", scale " + scale.ToString("F2") + (player != null ? " (3 m in front of the player)." : " (Scene view centre - no PlayerControl found)."), root);
    }

    private static void Part(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 euler, Vector3 scale, Material mat)
    {
        GameObject g = GameObject.CreatePrimitive(type);
        g.name = name;
        Object.DestroyImmediate(g.GetComponent<Collider>());   // the root capsule is the only collider
        g.transform.SetParent(parent, false);
        g.transform.localPosition = pos;
        g.transform.localEulerAngles = euler;
        g.transform.localScale = scale;
        g.GetComponent<Renderer>().sharedMaterial = mat;
    }

    private static Material GetMat(string name, Color color)
    {
        string path = MatFolder + "/Dummy_" + name + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        if (!AssetDatabase.IsValidFolder("Assets/Materials")) AssetDatabase.CreateFolder("Assets", "Materials");
        if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/Materials", "TrainingDummy");
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        m = new Material(s) { color = color };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
        AssetDatabase.CreateAsset(m, path);
        return m;
    }
}
