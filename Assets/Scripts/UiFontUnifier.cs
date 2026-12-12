using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// One font for the menus (the same as "Starting IP" in Host Setting: Anton SDF).
///  - Map Selection scene: every TextMeshPro text.
///  - Every other scene except the main menu: the text on buttons (and dropdowns).
/// Only the FONT changes - colours, sizes and layout stay as they are.
/// Starts by itself (no object to put in the scene) and also catches popups made while playing.
/// </summary>
public class UiFontUnifier : MonoBehaviour
{
    const string FontPath = "Fonts & Materials/Anton SDF";   // TextMesh Pro/Examples & Extras/Resources/...
    const string MapSelectionScene = "MapSelection";
    const string MainMenuScene = "Menu";
    const float RescanEvery = 0.5f;                          // new popups / buttons get the font within half a second

    static TMP_FontAsset font;
    float nextScan;
    bool allTexts, skipScene;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        font = Resources.Load<TMP_FontAsset>(FontPath);
        if (font == null) { Debug.LogWarning("[UiFontUnifier] Font not found at Resources/" + FontPath); return; }
        var go = new GameObject("UiFontUnifier");
        go.hideFlags = HideFlags.HideInHierarchy;
        DontDestroyOnLoad(go);
        go.AddComponent<UiFontUnifier>();
    }

    void OnEnable() { SceneManager.sceneLoaded += OnSceneLoaded; Setup(SceneManager.GetActiveScene()); }
    void OnDisable() { SceneManager.sceneLoaded -= OnSceneLoaded; }

    void OnSceneLoaded(Scene s, LoadSceneMode mode) { if (mode == LoadSceneMode.Single) Setup(s); }

    void Setup(Scene s)
    {
        allTexts = s.name == MapSelectionScene;
        skipScene = s.name == MainMenuScene;
        nextScan = 0f;
    }

    void LateUpdate()
    {
        if (skipScene || font == null || Time.unscaledTime < nextScan) return;
        nextScan = Time.unscaledTime + RescanEvery;
        foreach (TMP_Text t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t == null || t.font == font) continue;
            if (!allTexts && !OnButton(t)) continue;
            t.font = font;   // also switches to the font's own material; colour stays (it is a vertex colour)
        }
    }

    static bool OnButton(TMP_Text t)
    {
        if (t is TextMeshPro) return false;   // 3D texts in the world (tile names...) are not buttons
        return t.GetComponentInParent<Button>(true) != null || t.GetComponentInParent<TMP_Dropdown>(true) != null;
    }
}
