using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Fix Build Scene List (add China & China3D)
///  - Build Profiles scene list becomes: Menu, MapSelection, CharacterSelect, Japan, Japan3D, China, China3D
///    (duplicates removed, every one ticked; other scenes already in the list stay, after these).
///  - China3D does not exist yet? It can be made as a copy of Japan3D (everything for Brawl / Training already set up:
///    player, BrawlMatch, snow piles, sandbags, weather, pause menu ...). Then swap the Japanese scenery for Chinese.
/// The map menu already finds them: China -> "China" (board game), China + Brawl / Training -> "China3D".
/// </summary>
public static class SceneListSetup
{
    private const string Dir = "Assets/Scenes/";
    private static readonly string[] Order = { "Menu", "MapSelection", "CharacterSelect", "Japan", "Japan3D", "China", "China3D" };

    [MenuItem("Bunkapoly/Fix Build Scene List (add China & China3D)")]
    public static void Run()
    {
        List<string> notes = new List<string>();

        if (!File.Exists(Dir + "China3D.unity"))
        {
            int pick = EditorUtility.DisplayDialogComplex("China3D",
                "There is no China3D scene yet (Brawl / Training on the China map).\n\nMake it as a copy of Japan3D? Everything for the 3D modes is already set up there; afterwards replace the Japanese buildings with Chinese ones.",
                "Copy Japan3D", "Skip China3D", "Cancel");
            if (pick == 2) return;
            if (pick == 0)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                if (AssetDatabase.CopyAsset(Dir + "Japan3D.unity", Dir + "China3D.unity")) notes.Add("Made China3D (copy of Japan3D).");
                else notes.Add("Could not copy Japan3D to China3D.");
                AssetDatabase.Refresh();
            }
        }

        List<EditorBuildSettingsScene> list = new List<EditorBuildSettingsScene>();
        HashSet<string> added = new HashSet<string>();
        foreach (string n in Order)
        {
            string path = Dir + n + ".unity";
            if (!File.Exists(path)) { if (n != "China3D") notes.Add("Missing scene: " + path); continue; }
            list.Add(new EditorBuildSettingsScene(path, true));
            added.Add(path);
        }
        foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)   // keep anything else that was in the list
            if (!added.Contains(s.path) && File.Exists(s.path)) { list.Add(new EditorBuildSettingsScene(s.path, s.enabled)); added.Add(s.path); }
        EditorBuildSettings.scenes = list.ToArray();

        string order = "";
        for (int i = 0; i < list.Count; i++) order += "\n" + i + "  " + Path.GetFileNameWithoutExtension(list[i].path) + (list[i].enabled ? "" : "  (off)");
        string msg = string.Join("\n", notes) + (notes.Count > 0 ? "\n\n" : "") + "Scene list:" + order;
        Debug.Log("[SceneList] " + msg.Replace("\n", "  |  "));
        EditorUtility.DisplayDialog("Build Scene List", msg, "OK");
    }
}
