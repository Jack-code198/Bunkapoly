using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Bunkapoly -> Place Statues Around Board
// Puts the four guardian statues at the four CORNERS of the board in the open scene
// (just outside the corner tiles, on the diagonals), all facing the centre.
// Optionally adds a simple capsule collider so brawl-mode players bump into them.
public class StatuePlacer : EditorWindow
{
    // Corner order: north-east, south-east, south-west, north-west
    string[] statueNames = { "MisshakuKongo", "GobuJokyo", "Naraen", "Konpira" };
    bool addCollider = false;   // the statue FBX now gets exact mesh colliders on import
    float gapFromBoard = 1.5f;      // distance from the outer edge of the tiles
    float heightRatio = 0.22f;      // statue height = board width x this
    float yawOffset = 0f;           // use 180 if they end up facing outward

    [MenuItem("Bunkapoly/Place Statues Around Board")]
    static void Open() => GetWindow<StatuePlacer>("Place Statues");

    void OnGUI()
    {
        EditorGUILayout.LabelField("Statues at the corners", EditorStyles.boldLabel);
        string[] sides = { "North-East (+X +Z)", "South-East (+X -Z)", "South-West (-X -Z)", "North-West (-X +Z)" };
        for (int i = 0; i < 4; i++)
            statueNames[i] = EditorGUILayout.TextField(sides[i], statueNames[i]);

        EditorGUILayout.Space();
        gapFromBoard = EditorGUILayout.FloatField("Gap from board edge", gapFromBoard);
        heightRatio = EditorGUILayout.Slider("Height (x board width)", heightRatio, 0.05f, 0.6f);
        yawOffset = EditorGUILayout.FloatField("Extra Y rotation", yawOffset);
        addCollider = EditorGUILayout.Toggle(new GUIContent("Add collider (brawl)", "Capsule collider so players bump into the statue"), addCollider);
        EditorGUILayout.HelpBox("If the statues face outward, set Extra Y rotation to 180 and press Place again.", MessageType.Info);

        if (GUILayout.Button("Place", GUILayout.Height(32))) Place();
    }

    void Place()
    {
        if (!TryBoardBounds(out Bounds board))
        {
            EditorUtility.DisplayDialog("Place Statues", "Could not find the board (BoardGenerator tiles) in this scene.", "OK");
            return;
        }

        Vector3 c = board.center;
        float half = Mathf.Max(board.extents.x, board.extents.z);
        float targetHeight = board.size.x * heightRatio;
        float floorY = board.min.y;
        Vector3[] dirs = { new Vector3(1, 0, 1), new Vector3(1, 0, -1), new Vector3(-1, 0, -1), new Vector3(-1, 0, 1) };
        Debug.Log($"[Statues] Board centre {c}, size {board.size}");
        var placedObjects = new List<Object>();

        int placed = 0;
        for (int i = 0; i < 4; i++)
        {
            GameObject go = FindStatue(statueNames[i]);
            if (go == null) { Debug.LogWarning($"[Statues] '{statueNames[i]}' not found in the scene."); continue; }

            Undo.RecordObject(go.transform, "Place Statues");

            // Face the centre first, then size, then sit on the floor.
            Vector3 pos = c + dirs[i] * (half + gapFromBoard);   // diagonal: same offset on X and Z
            go.transform.rotation = Quaternion.Euler(0f, Quaternion.LookRotation(-dirs[i].normalized).eulerAngles.y + yawOffset, 0f);
            go.transform.position = new Vector3(pos.x, floorY, pos.z);

            Bounds b = RendererBounds(go);
            if (b.size.y > 0.0001f)
                go.transform.localScale *= targetHeight / b.size.y;

            b = RendererBounds(go);
            go.transform.position += new Vector3(pos.x - b.center.x, FloorUnder(pos, floorY, go) - b.min.y, pos.z - b.center.z);

            if (addCollider) FitCollider(go);
            placedObjects.Add(go);
            placed++;
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        if (placedObjects.Count > 0)
        {
            Selection.objects = placedObjects.ToArray();
            SceneView.lastActiveSceneView?.FrameSelected();
        }
        Debug.Log($"[Statues] Placed {placed} statue(s) around the board. Save the scene to keep it.");
    }

    static bool TryBoardBounds(out Bounds bounds)
    {
        bounds = default;
        bool any = false;
        foreach (var gen in Object.FindObjectsByType<BoardGenerator>(FindObjectsSortMode.None))
        {
            var tiles = new List<Transform>();
            if (gen.generatedTiles != null) foreach (var t in gen.generatedTiles) if (t) tiles.Add(t);
            if (tiles.Count == 0)
                foreach (Transform t in gen.transform) if (t.name.StartsWith("Tile_")) tiles.Add(t);

            foreach (var t in tiles)
            {
                // Only the tile itself, not the buildings/trees standing on it.
                var r = t.GetComponent<Renderer>();
                if (r == null) continue;
                if (!any) { bounds = r.bounds; any = true; }
                else bounds.Encapsulate(r.bounds);
            }
        }
        return any;
    }

    static GameObject FindStatue(string name)
    {
        GameObject best = null;
        foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t.name != name || t.GetComponentInChildren<Renderer>() == null) continue;
            // Prefer the top-most match (the statue root, not one of its parts).
            if (best == null || Depth(t) < Depth(best.transform)) best = t.gameObject;
        }
        return best;
    }

    // One capsule on the statue root covering the body (not the wide halo), in the root's local space.
    static void FitCollider(GameObject go)
    {
        Bounds w = RendererBounds(go);
        var cap = go.GetComponent<CapsuleCollider>();
        if (cap == null) cap = Undo.AddComponent<CapsuleCollider>(go);
        else Undo.RecordObject(cap, "Place Statues");

        float s = Mathf.Max(0.0001f, go.transform.lossyScale.y);
        float body = Mathf.Min(w.size.x, w.size.z) * 0.4f;              // world radius
        cap.direction = 1;
        cap.radius = body / s;
        cap.height = w.size.y * 0.85f / s;
        Vector3 centreWorld = new Vector3(w.center.x, w.min.y + w.size.y * 0.425f, w.center.z);
        cap.center = go.transform.InverseTransformPoint(centreWorld);
        cap.isTrigger = false;
    }

    static int Depth(Transform t) { int d = 0; while (t.parent) { t = t.parent; d++; } return d; }

    static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        Bounds b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // Ground height under a point, ignoring the statue itself; falls back to the board height.
    static float FloorUnder(Vector3 p, float fallback, GameObject self)
    {
        var hits = Physics.RaycastAll(new Vector3(p.x, fallback + 200f, p.z), Vector3.down, 400f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.NegativeInfinity;
        foreach (var h in hits)
        {
            if (h.transform.IsChildOf(self.transform)) continue;
            if (h.point.y > fallback + 3f) continue;   // skip roofs/trees above the plaza
            if (h.point.y > best) best = h.point.y;
        }
        return float.IsNegativeInfinity(best) ? fallback : best;
    }
}
