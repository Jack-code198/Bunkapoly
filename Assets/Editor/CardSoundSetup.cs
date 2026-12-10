using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Menu: Bunkapoly > Setup Card & Weather Sounds
/// Wires the sound files in Assets/Sound into the card / weather scripts (the Inspector settings, which live in the scenes
/// and card assets, not in the scripts):
///   1. every Card_*.asset in Assets/Cards gets its own sound (only when its Sfx Clip is still empty)
///   2. in the OPEN scene: CardVfxManager (also a switched-off one) gets thunder / rain / storm / snow sounds,
///      CardEventUI gets an SFX audio source + the card-flip sound, the BGM audio source gets a BgmDucker
/// Run it once with Japan open, then with Japan3D (and China) open. Save each scene afterwards (Ctrl+S).
/// Never overwrites something that is already set.
/// </summary>
public static class CardSoundSetup
{
    private const string S = "Assets/Sound/";

    // card asset name -> sound file
    private static readonly Dictionary<string, string> CardSounds = new Dictionary<string, string>
    {
        { "Card_Fire", "fire.mp3" },
        { "Card_Earthquake", "skill_spell_eaearthquake.mp3" },
        { "Card_Tsunami", "tsunami.mp3" },
        { "Card_Typhoon", "typhoon.mp3" },
        { "Card_Smog", "smoke.mp3" },
        { "Card_SpringFestival", "carnaval-festival.mp3" },
        { "Card_MoveForward3", "foward.mp3" },
        { "Card_AdvancetoSTART", "foward.mp3" },
        { "Card_MoveBack3", "go back new.mp3" },
        { "Card_BankDividend", "kaching-sound-fx.mp3" },
        { "Card_LuckyFind", "kaching-sound-fx.mp3" },
        { "Card_PropertyInterest", "kaching-sound-fx.mp3" },
        { "Card_CollectFromAll", "kaching-sound-fx.mp3" },
        { "Card_Pickpocket", "kaching-sound-fx.mp3" },
        { "Card_SpeedingFine", "siren sound.mp3" },
        { "Card_TaxAudit", "suspense.mp3" },
        { "Card_HeritageInspection", "suspense.mp3" },
        { "Card_RestorationFund", "time-check.mp3" },
    };

    [MenuItem("Bunkapoly/Setup Card & Weather Sounds")]
    public static void Run()
    {
        List<string> log = new List<string>();

        // ---------- 1. card assets ----------
        int cards = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:CardData"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            CardData cd = AssetDatabase.LoadAssetAtPath<CardData>(path);
            if (cd == null || cd.sfxClip != null) continue;
            if (!CardSounds.TryGetValue(cd.name, out string file)) continue;
            AudioClip c = Clip(file);
            if (c == null) continue;
            Undo.RecordObject(cd, "Card sound");
            cd.sfxClip = c;
            EditorUtility.SetDirty(cd);
            cards++;
            log.Add(cd.name + " -> " + file);
        }
        AssetDatabase.SaveAssets();

        // ---------- 2. the open scene ----------
        var scene = EditorSceneManager.GetActiveScene();
        int sceneChanges = 0;

        foreach (CardVfxManager v in Object.FindObjectsByType<CardVfxManager>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (v.gameObject.scene != scene) continue;
            Undo.RecordObject(v, "Weather sounds");
            sceneChanges += Set(ref v.thunderClip, "thunder-sound-effect.mp3", "Thunder Clip", log);
            sceneChanges += Set(ref v.rainLoop, "heavy-rain.mp3", "Rain Loop", log);
            sceneChanges += Set(ref v.thunderstormLoop, "rain-thunder.mp3", "Thunderstorm Loop", log);
            sceneChanges += Set(ref v.snowLoop, "merry christmas.mp3", "Snow Loop", log, "snow.mp3");
            EditorUtility.SetDirty(v);
        }

        foreach (CardEventUI ui in Object.FindObjectsByType<CardEventUI>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (ui.gameObject.scene != scene) continue;
            Undo.RecordObject(ui, "Card sounds");
            if (ui.sfxSource == null)
            {
                GameObject go = new GameObject("SFX Sound");
                Undo.RegisterCreatedObjectUndo(go, "Card SFX source");
                go.transform.SetParent(ui.transform, false);
                AudioSource a = go.AddComponent<AudioSource>();
                a.playOnAwake = false;
                a.spatialBlend = 0f;
                ui.sfxSource = a;
                sceneChanges++;
                log.Add("CardEventUI: new SFX Sound audio source");
            }
            sceneChanges += Set(ref ui.flipSfx, "draw card.mp3", "Flip Sfx", log);
            EditorUtility.SetDirty(ui);
        }

        // BGM: the audio source playing a file from Assets/Sound/BGM gets a BgmDucker (music goes quieter during weather)
        if (Object.FindFirstObjectByType<BgmDucker>(FindObjectsInactive.Include) == null)
        {
            foreach (AudioSource a in Object.FindObjectsByType<AudioSource>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (a.gameObject.scene != scene || a.clip == null) continue;
                string p = AssetDatabase.GetAssetPath(a.clip);
                if (!p.Replace('\\', '/').Contains("/Sound/BGM/")) continue;
                BgmDucker d = Undo.AddComponent<BgmDucker>(a.gameObject);
                d.bgm = a;
                sceneChanges++;
                log.Add("BgmDucker added to '" + a.name + "' (" + a.clip.name + ")");
                break;
            }
        }

        if (sceneChanges > 0) EditorSceneManager.MarkSceneDirty(scene);
        string msg = "Card sounds set: " + cards + "\nChanges in scene '" + scene.name + "': " + sceneChanges
                     + (log.Count > 0 ? "\n\n" + string.Join("\n", log) : "\n\n(everything was already set)")
                     + (sceneChanges > 0 ? "\n\nSave the scene (Ctrl+S)." : "");
        Debug.Log("[CardSoundSetup] " + msg.Replace("\n", "  |  "));
        EditorUtility.DisplayDialog("Card & Weather Sounds", msg, "OK");
    }

    private static AudioClip Clip(string file)
    {
        AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(S + file);
        if (c == null) Debug.LogWarning("[CardSoundSetup] Missing sound: " + S + file);
        return c;
    }

    private static int Set(ref AudioClip field, string file, string label, List<string> log, string fallback = null)
    {
        if (field != null) return 0;
        AudioClip c = AssetDatabase.LoadAssetAtPath<AudioClip>(S + file);
        if (c == null && fallback != null) { c = AssetDatabase.LoadAssetAtPath<AudioClip>(S + fallback); file = fallback; }
        if (c == null) { Debug.LogWarning("[CardSoundSetup] Missing sound: " + S + file); return 0; }
        field = c;
        log.Add(label + " -> " + file);
        return 1;
    }
}
