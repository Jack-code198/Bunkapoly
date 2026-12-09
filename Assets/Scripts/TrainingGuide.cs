using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Step-by-step tutorial for Training mode (3D scene, offline). A panel at the top left tells you what to do next
/// and ticks it off when you have done it: walk, look, run, jump, crouch, punch, combo, knee, make snowballs, aim, throw,
/// knock the sandbag out. Tab skips a step. At the end: Practice more / Back to Map Menu.
/// Started by BrawlMatchManager when the scene is played without a network match - nothing to set up.
/// </summary>
public class TrainingGuide : MonoBehaviour
{
    public static TrainingGuide Instance { get; private set; }

    private class Step
    {
        public string title, how;
        public Func<bool> done;
        public Step(string t, string h, Func<bool> d) { title = t; how = h; done = d; }
    }

    private readonly List<Step> steps = new List<Step>();
    private int index;
    private float doneFlash, stepStart;
    private bool finished;

    // what the player has done
    private PlayerControl player;
    private Vector3 lastPos; private float walked, runTime, airTime, crouchTime, aimTime, lookTurned, lastCamYaw;
    private int lastSnowballs = -1; private bool madeSnowball;
    private readonly HashSet<string> hitsBy = new HashSet<string>();
    private bool knockedOut;

    // UI
    private GameObject canvasGo, endPanel;
    private Text counterText, titleText, howText, doneText, listText, hintText;
    private Image panelImg;
    private static Font font;

    public static void Ensure()
    {
        if (Instance != null) return;
        new GameObject("TrainingGuide").AddComponent<TrainingGuide>();
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        TrainingDummy.AnyHit += OnDummyHit;
        TrainingDummy.AnyKnockedOut += OnDummyKO;

        steps.Add(new Step("Move", "Use W A S D to walk around.", () => walked > 4f));
        steps.Add(new Step("Look around", "Move the mouse to turn the camera.", () => lookTurned > 150f));
        steps.Add(new Step("Run", "Hold SHIFT while walking.", () => runTime > 1.2f));
        steps.Add(new Step("Jump", "Press SPACE.", () => airTime > 0.2f));
        steps.Add(new Step("Crouch", "Hold CTRL.", () => crouchTime > 0.6f));
        steps.Add(new Step("Punch", "Walk up to the sandbag and LEFT CLICK to punch it.", () => hitsBy.Contains("Punch")));
        steps.Add(new Step("Punch combo", "LEFT CLICK again and again while punching for a combo.", () => hitsBy.Contains("PunchCombo")));
        steps.Add(new Step("Flying knee", "Hold SPACE and LEFT CLICK to knee the sandbag.", () => hitsBy.Contains("KneePunch")));
        steps.Add(new Step("Make snowballs", "Stand on a snow pile and hold E (bottom right shows how many you carry).", () => madeSnowball));
        steps.Add(new Step("Aim", "Hold RIGHT MOUSE to aim (the camera zooms in).", () => aimTime > 0.5f));
        steps.Add(new Step("Throw", "While aiming, LEFT CLICK to throw. Hit the sandbag with a snowball!", () => hitsBy.Contains("Snowball")));
        steps.Add(new Step("Knock it out", "Bring the sandbag's HP down to 0 with anything you like.", () => knockedOut));
    }

    private void OnDestroy()
    {
        TrainingDummy.AnyHit -= OnDummyHit;
        TrainingDummy.AnyKnockedOut -= OnDummyKO;
        if (Instance == this) Instance = null;
    }

    private void OnDummyHit(TrainingDummy d, CombatHit hit) { if (!string.IsNullOrEmpty(hit.attack)) hitsBy.Add(hit.attack); }
    private void OnDummyKO(TrainingDummy d) { knockedOut = true; }

    private void Start()
    {
        BuildUI();
        stepStart = Time.time;
        Show();
    }

    private PlayerControl FindPlayer()
    {
        foreach (PlayerControl p in FindObjectsByType<PlayerControl>(FindObjectsSortMode.None))
            if (p != null && p.isActiveAndEnabled && !p.IsBot && !p.IsNetworkInstance) return p;
        return null;
    }

    private void Update()
    {
        if (player == null)
        {
            player = FindPlayer();
            if (player != null)
            {
                lastPos = player.transform.position;
                lastSnowballs = player.Snowballs;
                if (Camera.main != null) lastCamYaw = Camera.main.transform.eulerAngles.y;
            }
        }
        if (player != null) Track();

        if (finished) return;

        bool skip = false;
#if ENABLE_INPUT_SYSTEM
        skip = Keyboard.current != null && Keyboard.current.tabKey.wasPressedThisFrame;
#else
        skip = Input.GetKeyDown(KeyCode.Tab);
#endif
        if (doneFlash > 0f)
        {
            doneFlash -= Time.unscaledDeltaTime;
            if (doneFlash <= 0f) Next();
            return;
        }
        if (skip || (Time.time - stepStart > 0.3f && steps[index].done())) { doneFlash = skip ? 0.05f : 1.0f; Show(); }
    }

    private void Track()
    {
        float dt = Time.deltaTime;
        Vector3 p = player.transform.position;
        Vector3 d = p - lastPos; d.y = 0f;
        float speed = dt > 0f ? d.magnitude / dt : 0f;
        if (d.magnitude < 2f) walked += d.magnitude;   // ignore teleports
        if (speed > player.walkSpeed * 1.25f && player.IsGrounded) runTime += dt;
        if (!player.IsGrounded) airTime += dt; else if (airTime < 0.2f) airTime = 0f;
        if (player.IsCrouching) crouchTime += dt;
        if (player.IsAiming) aimTime += dt;
        lastPos = p;

        Camera c = Camera.main;
        if (c != null)
        {
            float y = c.transform.eulerAngles.y;
            lookTurned += Mathf.Abs(Mathf.DeltaAngle(lastCamYaw, y));
            lastCamYaw = y;
        }
        if (lastSnowballs >= 0 && player.Snowballs > lastSnowballs) madeSnowball = true;
        lastSnowballs = player.Snowballs;
    }

    private void Next()
    {
        index++;
        stepStart = Time.time;
        if (index >= steps.Count) { Finish(); return; }
        Show();
    }

    // ================================================================
    //  UI
    // ================================================================
    private void Show()
    {
        if (titleText == null || index >= steps.Count) return;
        Step s = steps[index];
        counterText.text = "TRAINING   " + (index + 1) + " / " + steps.Count;
        titleText.text = s.title;
        howText.text = s.how;
        doneText.gameObject.SetActive(doneFlash > 0f);
        panelImg.color = doneFlash > 0f ? new Color(0.1f, 0.35f, 0.15f, 0.88f) : new Color(0.08f, 0.1f, 0.18f, 0.85f);

        string list = "";
        for (int i = 0; i < steps.Count; i++)
            list += (i < index || (i == index && doneFlash > 0f) ? "<color=#7CFF8A>v  " : i == index ? "<color=#FFD966>>  " : "<color=#9AA0B0>-  ") + steps[i].title + "</color>\n";
        listText.text = list;

        bool noSandbag = FindFirstObjectByType<TrainingDummy>() == null && index >= 5 && index != 8 && index != 9;
        hintText.text = noSandbag ? "No sandbag in this scene: add one with Bunkapoly > Create Sandbag Character (or press TAB to skip)." : "TAB = skip this step     ESC = pause";
    }

    private void Finish()
    {
        finished = true;
        canvasGo.transform.Find("Panel").gameObject.SetActive(false);
        endPanel.SetActive(true);
        PlayerControl.UiOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void PracticeMore()
    {
        endPanel.SetActive(false);
        PlayerControl.UiOpen = false;
        PlayerControl.RelockLocalCursor();
    }

    private void BuildUI()
    {
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            GameObject es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
#if ENABLE_INPUT_SYSTEM
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
#endif
        }

        canvasGo = new GameObject("TrainingGuideCanvas");
        canvasGo.transform.SetParent(transform, false);
        Canvas c = canvasGo.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = 4000;
        CanvasScaler cs = canvasGo.AddComponent<CanvasScaler>();
        cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        cs.referenceResolution = new Vector2(1920, 1080);
        cs.matchWidthOrHeight = 0.5f;
        canvasGo.AddComponent<GraphicRaycaster>();

        // ---- step panel (top left) ----
        panelImg = Img(canvasGo.transform, "Panel", new Color(0.08f, 0.1f, 0.18f, 0.85f));
        RectTransform pr = panelImg.rectTransform;
        pr.anchorMin = pr.anchorMax = pr.pivot = new Vector2(0f, 1f);
        pr.anchoredPosition = new Vector2(30f, -30f);
        pr.sizeDelta = new Vector2(620f, 560f);

        counterText = Txt(pr, "TRAINING", 22, new Color(1f, 0.85f, 0.4f), new Vector2(24, -18), new Vector2(560, 30), TextAnchor.UpperLeft);
        titleText = Txt(pr, "", 44, Color.white, new Vector2(24, -52), new Vector2(560, 56), TextAnchor.UpperLeft);
        howText = Txt(pr, "", 26, new Color(0.88f, 0.9f, 1f), new Vector2(24, -112), new Vector2(572, 70), TextAnchor.UpperLeft);
        howText.horizontalOverflow = HorizontalWrapMode.Wrap;
        doneText = Txt(pr, "Nice!", 40, new Color(0.5f, 1f, 0.55f), new Vector2(420, -52), new Vector2(180, 56), TextAnchor.UpperRight);
        listText = Txt(pr, "", 22, Color.white, new Vector2(24, -196), new Vector2(560, 320), TextAnchor.UpperLeft);
        listText.supportRichText = true;
        listText.lineSpacing = 1.05f;
        hintText = Txt(pr, "", 18, new Color(0.7f, 0.72f, 0.8f), new Vector2(24, -520), new Vector2(572, 30), TextAnchor.UpperLeft);
        hintText.horizontalOverflow = HorizontalWrapMode.Wrap;

        // ---- end panel (centre) ----
        Image end = Img(canvasGo.transform, "EndPanel", new Color(0.08f, 0.1f, 0.18f, 0.94f));
        RectTransform er = end.rectTransform;
        er.anchorMin = er.anchorMax = er.pivot = new Vector2(0.5f, 0.5f);
        er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(720f, 420f);
        Text t1 = Txt(er, "TRAINING COMPLETE!", 54, new Color(1f, 0.85f, 0.4f), new Vector2(0, -50), new Vector2(700, 70), TextAnchor.UpperCenter);
        t1.rectTransform.anchorMin = t1.rectTransform.anchorMax = t1.rectTransform.pivot = new Vector2(0.5f, 1f); t1.rectTransform.anchoredPosition = new Vector2(0, -40);
        Text t2 = Txt(er, "You know every move. Ready for the Brawl!", 26, Color.white, Vector2.zero, new Vector2(700, 40), TextAnchor.UpperCenter);
        t2.rectTransform.anchorMin = t2.rectTransform.anchorMax = t2.rectTransform.pivot = new Vector2(0.5f, 1f); t2.rectTransform.anchoredPosition = new Vector2(0, -130);
        Btn(er, "Practice more", new Vector2(0, -40), PracticeMore);
        Btn(er, "Back to Map Menu", new Vector2(0, -130), () => { PlayerControl.UiOpen = false; NetworkGameState.LeaveMatchToMenu("MapSelection"); });
        endPanel = end.gameObject;
        endPanel.SetActive(false);
    }

    private static Image Img(Transform parent, string n, Color c)
    {
        GameObject g = new GameObject(n, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        g.transform.SetParent(parent, false);
        Image i = g.GetComponent<Image>(); i.color = c;
        return i;
    }

    private static Text Txt(RectTransform parent, string s, int size, Color col, Vector2 pos, Vector2 box, TextAnchor a)
    {
        GameObject g = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        g.transform.SetParent(parent, false);
        Text t = g.GetComponent<Text>();
        t.font = font; t.fontSize = size; t.fontStyle = FontStyle.Bold; t.color = col; t.text = s; t.alignment = a;
        t.raycastTarget = false; t.horizontalOverflow = HorizontalWrapMode.Overflow; t.verticalOverflow = VerticalWrapMode.Overflow;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = pos; rt.sizeDelta = box;
        Outline o = g.AddComponent<Outline>(); o.effectColor = new Color(0, 0, 0, 0.8f); o.effectDistance = new Vector2(2, -2);
        return t;
    }

    private static void Btn(RectTransform parent, string label, Vector2 pos, UnityEngine.Events.UnityAction onClick)
    {
        Image img = Img(parent, label, new Color(0.2f, 0.24f, 0.36f, 1f));
        RectTransform rt = img.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(420f, 70f);
        Button b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        ColorBlock cb = b.colors; cb.highlightedColor = new Color(1f, 0.85f, 0.4f); cb.pressedColor = new Color(0.8f, 0.65f, 0.2f); b.colors = cb;
        b.onClick.AddListener(onClick);
        Text t = Txt(rt, label, 30, new Color(1f, 0.92f, 0.7f), Vector2.zero, new Vector2(420f, 70f), TextAnchor.MiddleCenter);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
    }
}
