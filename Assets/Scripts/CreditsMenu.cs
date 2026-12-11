using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Credits screen for the main menu (Menu scene). Nothing to set up:
///   - a CREDITS button is added under QUIT (a copy of QUIT, so it has the same look, hover and click sound)
///   - it opens a full-screen credits roll that scrolls up by itself (mouse wheel scrolls it too)
///   - BACK or ESC closes it
/// The text is Resources/Credits.txt (TextMesh Pro rich text): edit that file to change the credits.
/// </summary>
public class CreditsMenu : MonoBehaviour
{
    private const string MenuScene = "Menu";
    private const float ScrollSpeed = 55f;          // pixels per second at 1080p

    private TMP_Text sourceText;                     // QUIT's label: its font is reused
    private GameObject quitButton;
    private GameObject overlay;
    private RectTransform content;
    private float scrollY;
    private bool autoScroll;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Boot()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    private static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name != MenuScene || FindFirstObjectByType<CreditsMenu>() != null) return;
        new GameObject("CreditsMenu").AddComponent<CreditsMenu>();
    }

    private void Start()
    {
        // find the QUIT button of the main menu
        foreach (TMP_Text t in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (t.text.Trim().ToUpperInvariant() != "QUIT") continue;
            Button b = t.GetComponentInParent<Button>(true);
            if (b == null) continue;
            quitButton = b.gameObject; sourceText = t;
            break;
        }
        if (quitButton == null) { Debug.LogWarning("[Credits] No QUIT button found in the main menu - no Credits button added."); return; }

        // CREDITS button = copy of QUIT, one row lower
        GameObject credits = CopyButton(quitButton, quitButton.transform.parent, "CREDITS", Open);
        var qrt = (RectTransform)quitButton.transform;
        var crt = (RectTransform)credits.transform;
        crt.anchoredPosition = qrt.anchoredPosition + new Vector2(0f, -(qrt.sizeDelta.y + 8f));
        credits.transform.SetSiblingIndex(quitButton.transform.GetSiblingIndex() + 1);
    }

    private GameObject CopyButton(GameObject from, Transform parent, string label, UnityEngine.Events.UnityAction onClick)
    {
        GameObject copy = Instantiate(from, parent);
        copy.name = label;
        copy.SetActive(true);
        Button b = copy.GetComponent<Button>();
        b.onClick = new Button.ButtonClickedEvent();     // drop QUIT's own click (inspector listeners included)
        b.onClick.AddListener(onClick);
        foreach (TMP_Text t in copy.GetComponentsInChildren<TMP_Text>(true)) t.text = label;
        return copy;
    }

    // ================================================================
    //  The credits roll
    // ================================================================
    private void Open()
    {
        if (overlay == null) Build();
        overlay.SetActive(true);
        scrollY = -1080f * 0.55f;                          // start near the bottom of the window
        autoScroll = true;
        content.anchoredPosition = new Vector2(0f, scrollY);
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    private void Close()
    {
        if (overlay != null) overlay.SetActive(false);
    }

    private void Update()
    {
        if (overlay == null || !overlay.activeSelf) return;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        var mouse = UnityEngine.InputSystem.Mouse.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame) { Close(); return; }
        float wheel = mouse != null ? mouse.scroll.ReadValue().y / 120f : 0f;
#else
        if (Input.GetKeyDown(KeyCode.Escape)) { Close(); return; }
        float wheel = Input.mouseScrollDelta.y;
#endif
        if (Mathf.Abs(wheel) > 0.01f) { autoScroll = false; scrollY -= wheel * 90f; }
        if (autoScroll) scrollY += ScrollSpeed * Time.unscaledDeltaTime;

        if (scrollY > content.sizeDelta.y + 20f)
        {
            if (autoScroll) scrollY = -1080f * 0.55f;      // the roll ran out: start again
            else scrollY = content.sizeDelta.y + 20f;
        }
        scrollY = Mathf.Max(scrollY, -1080f * 0.6f);
        content.anchoredPosition = new Vector2(0f, scrollY);
    }

    private void Build()
    {
        overlay = new GameObject("CreditsOverlay");
        var canvas = overlay.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 4000;
        var scaler = overlay.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        overlay.AddComponent<GraphicRaycaster>();

        // dark backdrop
        Image bg = NewUI<Image>("Backdrop", overlay.transform);
        Stretch(bg.rectTransform, 0f, 0f, 0f, 0f);
        bg.color = new Color(0.05f, 0.06f, 0.1f, 0.96f);

        // title
        TMP_Text title = NewText("Title", overlay.transform, "CREDITS", 72, new Color(1f, 0.85f, 0.35f));
        var trt = title.rectTransform;
        trt.anchorMin = new Vector2(0f, 1f); trt.anchorMax = new Vector2(1f, 1f); trt.pivot = new Vector2(0.5f, 1f);
        trt.anchoredPosition = new Vector2(0f, -40f); trt.sizeDelta = new Vector2(0f, 100f);

        // scrolling window (masked between the title and the BACK button)
        Image view = NewUI<Image>("Viewport", overlay.transform);
        view.color = new Color(0f, 0f, 0f, 0f);
        Stretch(view.rectTransform, 160f, 170f, 360f, 360f);
        view.gameObject.AddComponent<RectMask2D>();

        TMP_Text body = NewText("Body", view.transform, LoadCredits(), 32, Color.white);
        body.richText = true;
        body.alignment = TextAlignmentOptions.Top;
        body.textWrappingMode = TextWrappingModes.Normal;
        content = body.rectTransform;
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f); content.pivot = new Vector2(0.5f, 1f);
        content.sizeDelta = new Vector2(0f, 100f);
        body.ForceMeshUpdate();
        content.sizeDelta = new Vector2(0f, body.preferredHeight + 40f);

        // BACK = another copy of QUIT, bottom centre
        GameObject back = CopyButton(quitButton, overlay.transform, "BACK", Close);
        var brt = (RectTransform)back.transform;
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 0f);
        brt.pivot = new Vector2(0.5f, 0f);
        brt.anchoredPosition = new Vector2(0f, 40f);

        overlay.SetActive(false);
    }

    private string LoadCredits()
    {
        TextAsset ta = Resources.Load<TextAsset>("Credits");
        if (ta != null && !string.IsNullOrWhiteSpace(ta.text)) return ta.text;
        return "<size=150%><color=#FFD966>BUNKAPOLY</color></size>\n\nHeng Jun Zhe\nLoi Huai Xuan\nWong Woon Wai\n\n(Resources/Credits.txt is missing)";
    }

    private TMP_Text NewText(string name, Transform parent, string text, float size, Color color)
    {
        TextMeshProUGUI t = NewUI<TextMeshProUGUI>(name, parent);
        if (sourceText != null && sourceText.font != null) t.font = sourceText.font;   // the menu's own font
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
        return t;
    }

    private static T NewUI<T>(string name, Transform parent) where T : Component
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.AddComponent<T>();
    }

    private static void Stretch(RectTransform rt, float top, float bottom, float left, float right)
    {
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(left, bottom);
        rt.offsetMax = new Vector2(-right, -top);
    }
}
