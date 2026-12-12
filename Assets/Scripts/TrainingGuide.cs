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
    private bool partnerSpawned;

    // what the player has done
    private PlayerControl player;
    private Vector3 lastPos; private float walked, runTime, airTime, crouchTime, aimTime, lookTurned, lastCamYaw, rollTime;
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
        steps.Add(new Step("Kick", "Press F to kick the sandbag.", () => hitsBy.Contains("MmaKick")));
        steps.Add(new Step("Kick combo", "Press F again and again while kicking: up to 4 kicks in a row.", () => hitsBy.Contains("MmaKick1") || hitsBy.Contains("MmaKick2") || hitsBy.Contains("MmaKick3")));
        steps.Add(new Step("Flying kick", "Jump (SPACE) and press F in the air - or hold SPACE and press F.", () => hitsBy.Contains("FlyingKick")));
        steps.Add(new Step("Drop kick", "Run at the sandbag (hold SHIFT) and press F.", () => hitsBy.Contains("DropKick")));
        steps.Add(new Step("Flip kick", "Press Q for a flip kick.", () => hitsBy.Contains("FlipKick")));
        steps.Add(new Step("Roll", "Press C to roll (standing or running). Nobody can hit you while you roll - use it to dodge!", () => rollTime > 0.25f));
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
        foreach (PlayerControl p in FindObjectsByType<PlayerControl>())
            if (p != null && p.isActiveAndEnabled && !p.IsBot && !p.IsNetworkInstance) return p;
        return null;
    }

    private void Update()
    {
        if (!finished && panelImg != null) panelImg.gameObject.SetActive(!PauseMenuScript.Paused);   // paused: hide the steps panel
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
        if (skip || (Time.time - stepStart > 0.3f && steps[index].done())) { doneFlash = skip ? 0.05f : 1.0f; if (!skip) Sfx.Ui(Sfx.B?.stepDone); Show(); }
    }

    private void ResetProgress()
    {
        walked = runTime = airTime = crouchTime = aimTime = lookTurned = rollTime = 0f;
        madeSnowball = false;
        knockedOut = false;   // a knock-out before the "Knock it out" step must not pass it
        hitsBy.Clear();
        if (player != null) lastPos = player.transform.position;
        if (Camera.main != null) lastCamYaw = Camera.main.transform.eulerAngles.y;
    }

    private void Track()
    {
        float dt = Time.deltaTime;
        Vector3 p = player.transform.position;
        Vector3 d = p - lastPos; d.y = 0f;
        float speed = dt > 0f ? d.magnitude / dt : 0f;
        if (d.magnitude < 2f) walked += d.magnitude;   // ignore teleports
        if (speed > player.walkSpeed * 1.25f && player.IsGrounded) runTime += dt;
        if (player.IsJumping && !player.IsGrounded) airTime += dt; else if (airTime < 0.2f) airTime = 0f;   // only a real jump counts
        if (player.IsCrouching) crouchTime += dt;
        if (player.IsRolling) rollTime += dt;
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
        ResetProgress();   // every step must be done during that step (not by something done earlier)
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

        // the list shows the steps around the current one (it no longer fits all at once)
        const int Shown = 9;
        int from = Mathf.Clamp(index - 3, 0, Mathf.Max(0, steps.Count - Shown));
        int to = Mathf.Min(steps.Count, from + Shown);
        string list = from > 0 ? "<color=#9AA0B0>   ...</color>\n" : "";
        for (int i = from; i < to; i++)
            list += (i < index || (i == index && doneFlash > 0f) ? "<color=#7CFF8A>v  " : i == index ? "<color=#FFD966>>  " : "<color=#9AA0B0>-  ") + steps[i].title + "</color>\n";
        if (to < steps.Count) list += "<color=#9AA0B0>   ...</color>\n";
        listText.text = list;

        string cur = steps[index].title;
        bool noSandbag = FindAnyObjectByType<TrainingDummy>() == null && index >= 5 && cur != "Make snowballs" && cur != "Aim" && cur != "Roll";
        hintText.text = noSandbag ? "No sandbag in this scene: add one with Bunkapoly > Create Sandbag Character (or press TAB to skip)." : "TAB = skip this step     ESC = pause";
    }

    private void Finish()
    {
        finished = true;
        Sfx.Ui(Sfx.B?.trainingDone);
        SpawnSparringPartner();
        canvasGo.transform.Find("Panel").gameObject.SetActive(false);
        endPanel.SetActive(true);
        PlayerControl.UiOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    /// <summary>Training done: a real character (random, red outline) appears in front of the player to practise on.</summary>
    private void SpawnSparringPartner()
    {
        if (partnerSpawned) return;
        partnerSpawned = true;
        PlayerControl player = null;
        foreach (PlayerControl p in FindObjectsByType<PlayerControl>())
            if (p.isActiveAndEnabled && p.GetComponent<BrawlPlayer>() == null) { player = p; break; }
        if (player == null) return;

        float height = player.animator != null && PlayerControl.TrueModelBounds(player.animator.gameObject, out Bounds pb) ? pb.size.y : 1.1f;
        Vector3 fwd = player.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
        fwd.Normalize();
        Vector3 pos = player.transform.position + fwd * 2.5f;

        // next to the sandbag the player knows, on its RIGHT (as the player looks at it), with a gap so they don't overlap
        TrainingDummy bag = null; float bagDist = float.MaxValue;
        foreach (TrainingDummy d in FindObjectsByType<TrainingDummy>())
        {
            float dd = (d.transform.position - player.transform.position).sqrMagnitude;
            if (dd < bagDist) { bagDist = dd; bag = d; }
        }
        if (bag != null)
        {
            Vector3 look = bag.transform.position - player.transform.position; look.y = 0f;
            if (look.sqrMagnitude > 0.001f) fwd = look.normalized;
            // same X as the sandbag, only moved along Z (side by side), on the side that is the player's right
            Camera cam = Camera.main;
            Vector3 camRight = cam != null ? cam.transform.right : Vector3.Cross(Vector3.up, fwd);
            float sign = camRight.z >= 0f ? 1f : -1f;
            float step = Mathf.Max(1.2f, height * 1.3f);
            float r = height * 0.25f;
            pos = bag.transform.position + Vector3.forward * sign * step;
            for (int k = 0; k < 12; k++)   // something already there: a bit further (then try the other side)
            {
                float sgn = k < 6 ? sign : -sign;
                Vector3 test = bag.transform.position + Vector3.forward * sgn * step * (1f + (k % 6) * 0.5f);
                bool blocked = false;
                foreach (Collider c in Physics.OverlapCapsule(test + Vector3.up * (r + 0.05f), test + Vector3.up * Mathf.Max(r + 0.06f, height - r), r, ~0, QueryTriggerInteraction.Ignore))
                    if (c.GetComponentInParent<TrainingDummy>() != null || c.transform.IsChildOf(player.transform) || c.bounds.max.y > test.y + 0.3f) { blocked = true; break; }
                if (!blocked) { pos = test; break; }
            }
            pos.y = bag.transform.position.y + 1.5f;   // ground found below
        }
        float best = float.MaxValue; bool found = false;
        foreach (RaycastHit h in Physics.RaycastAll(pos + Vector3.up * 3f, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.transform.IsChildOf(player.transform) || h.collider.GetComponentInParent<TrainingDummy>() != null) continue;
            if (bag != null && Mathf.Abs(h.point.y - bag.transform.position.y) > 1f) continue;   // the floor, not a tree / roof above
            if (h.distance < best) { best = h.distance; pos.y = h.point.y; found = true; }
        }
        if (!found) pos.y = player.transform.position.y;
        RuntimeAnimatorController fallback = player.animator != null ? player.animator.runtimeAnimatorController : null;
        Vector3 face = player.transform.position - pos; face.y = 0f;   // looks at the player
        if (face.sqrMagnitude < 0.001f) face = -fwd;
        TrainingDummy td = TrainingDummy.SpawnCharacter(pos, Quaternion.LookRotation(face.normalized), height, Color.red, fallback);
        if (td != null) Debug.Log("[Training] Sparring partner: " + td.name);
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
        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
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
        er.anchoredPosition = Vector2.zero; er.sizeDelta = new Vector2(560f, 320f);
        Text t1 = Txt(er, "TRAINING COMPLETE!", 38, new Color(1f, 0.85f, 0.4f), new Vector2(0, -50), new Vector2(540, 50), TextAnchor.UpperCenter);
        t1.rectTransform.anchorMin = t1.rectTransform.anchorMax = t1.rectTransform.pivot = new Vector2(0.5f, 1f); t1.rectTransform.anchoredPosition = new Vector2(0, -28);
        Text t2 = Txt(er, "You know every move! A sparring partner is waiting for you.", 18, Color.white, Vector2.zero, new Vector2(540, 30), TextAnchor.UpperCenter);
        t2.rectTransform.anchorMin = t2.rectTransform.anchorMax = t2.rectTransform.pivot = new Vector2(0.5f, 1f); t2.rectTransform.anchoredPosition = new Vector2(0, -88);
        Btn(er, "Practice more", new Vector2(0, -15), PracticeMore);
        Btn(er, "Back to Map Menu", new Vector2(0, -85), () => { PlayerControl.UiOpen = false; NetworkGameState.LeaveMatchToMenu("MapSelection"); });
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
        rt.anchoredPosition = pos; rt.sizeDelta = new Vector2(320f, 52f);
        Button b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        ColorBlock cb = b.colors; cb.highlightedColor = new Color(1f, 0.85f, 0.4f); cb.pressedColor = new Color(0.8f, 0.65f, 0.2f); b.colors = cb;
        b.onClick.AddListener(onClick);
        Text t = Txt(rt, label, 22, new Color(1f, 0.92f, 0.7f), Vector2.zero, new Vector2(320f, 52f), TextAnchor.MiddleCenter);
        t.rectTransform.anchorMin = Vector2.zero; t.rectTransform.anchorMax = Vector2.one; t.rectTransform.offsetMin = t.rectTransform.offsetMax = Vector2.zero;
    }
}
