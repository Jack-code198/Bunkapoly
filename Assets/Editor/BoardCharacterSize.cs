using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Board Character Size   (open a board scene: Japan / China)
/// Measures the board tiles, then for every player pawn (PlayerController) in the scene:
///  - sets how tall the character is (Character Height), as a part of the tile width,
///  - resizes and centres the character models already standing under the pawns (so the Scene view shows it now),
///  - sets how far apart players stand on the same tile (Seat Spread) and the space kept around gates.
/// At runtime PlayerController uses Character Height for the character each player picked, whatever the model's import size.
/// Run it again with other numbers until it looks right. Ctrl+Z undoes it.
/// </summary>
public class BoardCharacterSize : EditorWindow
{
    [Range(0.2f, 1.5f)] public float heightOfTile = 0.7f;
    [Range(0.05f, 0.45f)] public float spreadOfTile = 0.2f;
    [Range(0f, 0.5f)] public float gateClearanceOfTile = 0.12f;

    private float measuredTile = -1f;
    private string report = "";

    [MenuItem("Bunkapoly/Board Character Size")]
    public static void Open()
    {
        BoardCharacterSize w = GetWindow<BoardCharacterSize>(true, "Board Character Size");
        w.minSize = new Vector2(420, 300);
        w.measuredTile = MeasureTile();
    }

    private void OnGUI()
    {
        EditorGUILayout.HelpBox("Open the board scene (Japan / China) first. Sizes are a part of ONE board tile's width.", MessageType.Info);
        if (GUILayout.Button("Measure tiles again")) measuredTile = MeasureTile();
        EditorGUILayout.LabelField("Tile width", measuredTile > 0f ? measuredTile.ToString("F3") + " units" : "not found (is there a Board with Tile_ objects?)");
        EditorGUILayout.Space();

        heightOfTile = EditorGUILayout.Slider(new GUIContent("Character height", "Character height as a part of the tile width. 0.7 = 70% of a tile."), heightOfTile, 0.2f, 1.5f);
        spreadOfTile = EditorGUILayout.Slider(new GUIContent("Distance apart", "How far each player stands from the tile middle (they stand in the 4 corners). Bigger = further apart."), spreadOfTile, 0.05f, 0.45f);
        gateClearanceOfTile = EditorGUILayout.Slider(new GUIContent("Gate clearance", "Free space kept around torii gates on a tile."), gateClearanceOfTile, 0f, 0.5f);

        if (measuredTile > 0f)
            EditorGUILayout.LabelField(" ", "= height " + (heightOfTile * measuredTile).ToString("F3") + ", apart " + (spreadOfTile * measuredTile * 2f).ToString("F3") + " between neighbours");

        EditorGUILayout.Space();
        GUI.enabled = measuredTile > 0f;
        if (GUILayout.Button("Apply to all players in this scene", GUILayout.Height(34))) Apply();
        GUI.enabled = true;
        if (!string.IsNullOrEmpty(report)) EditorGUILayout.HelpBox(report, MessageType.None);
    }

    /// <summary>Typical width of one normal board tile (the narrow side), in world units.</summary>
    private static float MeasureTile()
    {
        List<float> sizes = new List<float>();
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!t.name.StartsWith("Tile_")) continue;
            Renderer r = t.GetComponent<Renderer>();
            if (r == null) continue;
            float w = Mathf.Min(r.bounds.size.x, r.bounds.size.z);
            if (w > 1e-4f) sizes.Add(w);
        }
        if (sizes.Count > 0) { sizes.Sort(); return sizes[sizes.Count / 2]; }   // median = a normal side tile

        BoardGenerator bg = Object.FindFirstObjectByType<BoardGenerator>();
        if (bg != null) return bg.sideWidth * Mathf.Abs(bg.transform.lossyScale.x);
        return -1f;
    }

    private void Apply()
    {
        measuredTile = MeasureTile();
        if (measuredTile <= 0f) return;
        float height = heightOfTile * measuredTile;
        float spread = spreadOfTile * measuredTile;
        float clear = gateClearanceOfTile * measuredTile;

        int pawns = 0, models = 0;
        foreach (PlayerController pc in Object.FindObjectsByType<PlayerController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (!pc.gameObject.scene.IsValid() || EditorUtility.IsPersistent(pc)) continue;
            Undo.RecordObject(pc, "Board Character Size");
            float s = Mathf.Max(0.0001f, Mathf.Abs(pc.transform.lossyScale.x));
            pc.characterHeight = height;
            pc.seatSpreadPerScale = spread / s;
            pc.toriiClearancePerScale = clear / s;
            EditorUtility.SetDirty(pc);
            pawns++;

            // models already standing under this pawn (direct children that hold a skinned mesh)
            foreach (Transform child in pc.transform)
            {
                bool visibleMesh = false;   // skip the pawn's own hidden mesh (e.g. idle.fbx with its renderer switched off)
                foreach (SkinnedMeshRenderer smr in child.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (smr.enabled) { visibleMesh = true; break; }
                if (!visibleMesh) continue;
                if (child.GetComponent<Camera>() != null) continue;
                Undo.RecordObject(child, "Board Character Size");
                PlayerController.FitCharacterModel(child, pc.transform, height);
                EditorUtility.SetDirty(child);
                models++;
            }
        }
        if (pawns > 0) EditorSceneManager.MarkSceneDirty(UnityEngine.SceneManagement.SceneManager.GetActiveScene());
        report = pawns == 0
            ? "No PlayerController found in this scene."
            : "Done: " + pawns + " pawns, " + models + " models resized. Height " + height.ToString("F3") + ", " + spread.ToString("F3") + " from the tile middle. Save the scene (Ctrl+S).";
        Debug.Log("[BoardCharacterSize] " + report);
        SceneView.RepaintAll();
    }
}
