#if UNITY_EDITOR
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Bunkapoly > Replace UI Fonts with Anton (saves scenes + prefabs)
/// Swaps the old fonts for Anton SDF (the "Starting IP" font) IN THE FILES, so the Editor shows it too:
///  - MapSelection scene: every TextMeshPro text.
///  - Game scenes (Japan, China, Japan3D, China3D, CharacterSelect, MainGame) and every UI prefab in Assets:
///    the text on buttons and dropdowns (MainMenu.prefab is skipped: the main menu keeps its fonts).
/// Only the font (and its material) changes: colours, sizes and layout stay. The main menu is not touched.
/// </summary>
public static class ReplaceUiFonts
{
    const string FontPath = "Assets/TextMesh Pro/Examples & Extras/Resources/Fonts & Materials/Anton SDF.asset";
    const string AllTextsScene = "Assets/Scenes/MapSelection.unity";
    static readonly string[] ButtonScenes =
    {
        "Assets/Scenes/Japan.unity", "Assets/Scenes/China.unity", "Assets/Scenes/Japan3D.unity",
        "Assets/Scenes/China3D.unity", "Assets/Scenes/CharacterSelect.unity", "Assets/Scenes/MainGame.unity",
    };

    [MenuItem("Bunkapoly/Replace UI Fonts with Anton (saves scenes + prefabs)")]
    public static void Run()
    {
        TMP_FontAsset font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
        if (font == null) { EditorUtility.DisplayDialog("Replace UI Fonts", "Anton SDF not found at\n" + FontPath, "OK"); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = SceneManager.GetActiveScene().path;

        var log = new System.Text.StringBuilder();
        int total = 0;

        // 1) prefabs first, so the scene copies of them follow
        foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".prefab") || path.Contains("/TextMesh Pro/")) continue;   // skip model files and TMP examples
            if (System.IO.Path.GetFileNameWithoutExtension(path) == "MainMenu") continue;   // the main menu keeps its own fonts
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            int n = 0;
            try
            {
                foreach (TMP_Text t in root.GetComponentsInChildren<TMP_Text>(true))
                    if (OnButton(t) && Swap(t, font)) n++;
                if (n > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            if (n > 0) { log.AppendLine($"{path}: {n}"); total += n; }
        }

        // 2) scenes
        total += DoScene(AllTextsScene, font, true, log);
        foreach (string s in ButtonScenes) total += DoScene(s, font, false, log);

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene, OpenSceneMode.Single);
        Debug.Log("[ReplaceUiFonts] " + total + " texts switched to Anton SDF\n" + log);
        EditorUtility.DisplayDialog("Replace UI Fonts", total + " texts switched to Anton.\nScenes and prefabs are saved (details in the Console).", "OK");
    }

    static int DoScene(string path, TMP_FontAsset font, bool all, System.Text.StringBuilder log)
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null) return 0;
        Scene scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        int n = 0;
        foreach (GameObject r in scene.GetRootGameObjects())
            foreach (TMP_Text t in r.GetComponentsInChildren<TMP_Text>(true))
                if ((all || OnButton(t)) && Swap(t, font)) n++;
        if (n > 0) { EditorSceneManager.MarkSceneDirty(scene); EditorSceneManager.SaveScene(scene); log.AppendLine($"{path}: {n}"); }
        return n;
    }

    static bool OnButton(TMP_Text t)
    {
        if (t is TextMeshPro) return false;   // 3D world texts (tile names) are not buttons
        return t.GetComponentInParent<Button>(true) != null || t.GetComponentInParent<TMP_Dropdown>(true) != null;
    }

    static bool Swap(TMP_Text t, TMP_FontAsset font)
    {
        if (t.font == font && t.fontSharedMaterial == font.material) return false;
        Undo.RecordObject(t, "Replace font");
        t.font = font;
        t.fontSharedMaterial = font.material;   // the old font's material would show the wrong atlas
        EditorUtility.SetDirty(t);
        if (PrefabUtility.IsPartOfPrefabInstance(t)) PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        return true;
    }
}
#endif
