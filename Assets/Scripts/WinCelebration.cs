using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.UI;

/// <summary>
/// Win celebration (replaces the "YOU WIN" card). Runs on EVERY screen when the match ends with a winner:
///  - the winner walks onto the centre platform (where the Bunkapoly logo is) and plays a Mixamo win animation
///    (the clips in "Win Clips" are played one after another, starting with a random one)
///  - the losers stand next to the winner, everybody faces a dedicated celebration camera
///  - a big "WINNER" text with the winner's name floats above the winner's head
///  - fireworks shoot up from the centre platform
/// Add this component ONCE to the object that has NetworkGameState (Add Component > Win Celebration).
/// If it is not in the scene, the game falls back to the old victory card.
/// Losers still get their normal defeat card, after "Loser Card Delay" seconds so they can watch first.
/// </summary>
public class WinCelebration : MonoBehaviour
{
    public static WinCelebration Instance { get; private set; }
    /// <summary>True when this component is in the scene and switched on.</summary>
    public static bool Ready => Instance != null && Instance.isActiveAndEnabled;

    [Header("Animations (Humanoid clips)")]
    [Tooltip("Drag the 2 win animation CLIPS here (expand the FBX in Project and drag the clip inside it). They play one after another.")]
    public AnimationClip[] winClips;

    [Tooltip("Animations for the LOSERS (Idle, Defeated ...). Each loser gets one of them at random.")]
    public AnimationClip[] loserClips;
    [Tooltip("How many times each clip plays before the next one starts (same order as Win Clips). Element 0 = shoot, Element 1 = win. Missing = 1.")]
    public int[] clipRepeats = new int[] { 3, 1 };
    [Tooltip("Extra turn (degrees) for each clip, same order as Win Clips. If the shoot clip does not point at the camera, try 90, -90 or 180 for it.")]
    public float[] clipYaw = new float[] { 0f, 0f };

    [Header("Fireworks")]
    [Tooltip("Optional: your own firework Particle System prefab. Empty = fireworks are made by code.")]
    public ParticleSystem fireworksPrefab;
    [Tooltip("Optional: the centre of the platform. Empty = the middle of all tiles.")]
    public Transform centerPoint;
    [Tooltip("Move the stage up / down (world units) if the characters float or sink on the platform.")]
    public float centerHeightOffset = 0f;

    [Header("Stage (all distances are multiplied by the winner's height, so they fit any model size)")]
    [Tooltip("How far the camera is from the winner. Smaller = closer.")]
    public float camDistance = 2.0f;
    public float cameraHeight = 0.9f;
    public float lookAtHeight = 0.55f;
    public float loserSpacing = 1.15f;
    public float loserBackOffset = 0.7f;
    [Tooltip("Slow camera sway (degrees). 0 = camera stays still.")]
    public float cameraSway = 10f;

    [Tooltip("Turn the characters around if they show their back to the camera (try 180).")]
    public float faceAngleOffset = 0f;

    [Header("Winner text")]
    [Tooltip("Size of the WINNER text. Smaller number = smaller text.")]
    public float textSize = 0.16f;
    [Tooltip("Gap between the head and the text (x winner height).")]
    public float textHeadGap = 0.45f;
    public Color winnerColor = new Color(1f, 0.82f, 0.2f, 1f);
    public string winnerWord = "WINNER";

    [Header("Screen")]
    [Tooltip("Hide the 'Your Turn' text, player IP list, Trade / Heritages buttons, trade panels, event log and Surrender button during the celebration.")]
    public bool hideGameUI = true;

    [Header("Back button")]
    public string backButtonText = "Back to Map Menu";
    [Tooltip("Seconds after the celebration starts before the button appears.")]
    public float backButtonDelay = 1.5f;

    [Header("Losers")]
    [Tooltip("Seconds the losers watch the celebration before their defeat card pops up.")]
    public float loserCardDelay = 7f;

    private Camera winCam;
    private Transform winCamTf;
    private Vector3 stageCenter;
    private Vector3 stageFwd;
    private Vector3 stageRight;
    private Vector3 camBasePos;
    private Vector3 lookTarget;
    private float unit = 1f;
    private bool playing;
    private PlayableGraph graph;
    private readonly List<PlayableGraph> loserGraphs = new List<PlayableGraph>();
    private TextMeshPro winnerText;
    private Transform winnerTextTf;
    private Vector3 winnerTextBaseScale;
    private float startTime;
    private readonly List<Transform> placed = new List<Transform>();
    private float groundBaseY;
    private Transform winnerTf;
    private Quaternion winnerBaseRot;
    private Material sparkMat;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void OnEnable() { NetworkGameState.OnGameFinished += OnFinished; }
    private void OnDisable() { NetworkGameState.OnGameFinished -= OnFinished; }

    private void OnDestroy()
    {
        if (graph.IsValid()) graph.Destroy();
        foreach (PlayableGraph g in loserGraphs) if (g.IsValid()) g.Destroy();
        if (backCanvasGo != null) Destroy(backCanvasGo);
        if (Instance == this) Instance = null;
    }

    // =================================================================
    //  Line-up with name cards (avatar + name above every character)
    // =================================================================
    [Header("Line-up")]
    [Tooltip("ON: everybody stands in ONE row facing the camera, the winner in the middle. OFF: the others stand a bit behind the winner.")]
    public bool lineUp = true;
    [Tooltip("Show a card with the profile picture and the name above every character.")]
    public bool showNameCards = true;

    private class CardInfo { public string name; public Sprite avatar; public Color color; }
    private readonly Dictionary<GameObject, CardInfo> cardInfo = new Dictionary<GameObject, CardInfo>();
    private readonly List<Transform> cards = new List<Transform>();
    private static Sprite whiteSprite;

    /// <summary>Name, profile picture and colour shown on the card above this character in the celebration.</summary>
    public void SetCardInfo(GameObject character, string playerName, Sprite avatar, Color color)
    {
        if (character == null) return;
        cardInfo[character] = new CardInfo { name = playerName ?? "", avatar = avatar, color = color };
    }

    private Vector3 rowCenter;
    private float cardBaseY, cardTopY;

    /// <summary>One height for every card: just above the tallest character.</summary>
    private void MeasureCardLine(List<GameObject> all)
    {
        float top = float.MinValue;
        foreach (GameObject g in all) if (g != null) top = Mathf.Max(top, unitOverride > 0f ? groundBaseY + HeightOffset + unit : BoundsOf(g).max.y);
        cardBaseY = top + unit * 0.05f;
        cardTopY = cardBaseY + unit * CardWorldW(true) * (270f / 220f);
    }

    private static float CardWorldW(bool isWinner) { return isWinner ? 0.36f : 0.3f; }   // x unit (small: sits on the head)

    private void BuildCard(GameObject who, bool isWinner)
    {
        if (!cardInfo.TryGetValue(who, out CardInfo info)) return;
        if (whiteSprite == null) whiteSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), new Vector2(0.5f, 0.5f));
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        const float W = 220f, Hgt = 270f;

        GameObject go = new GameObject("CelebrationCard " + info.name);
        Canvas cv = go.AddComponent<Canvas>();
        cv.renderMode = RenderMode.WorldSpace;
        RectTransform root = (RectTransform)go.transform;
        root.sizeDelta = new Vector2(W, Hgt);
        float worldW = unit * CardWorldW(isWinner);
        go.transform.localScale = Vector3.one * (worldW / W);
        float headTop = unitOverride > 0f ? groundBaseY + HeightOffset + unit : BoundsOf(who).max.y;
        go.transform.position = new Vector3(who.transform.position.x, headTop + unit * 0.06f + worldW * (Hgt / W) * 0.5f, who.transform.position.z);

        Color frameCol = isWinner ? winnerColor : info.color;
        Image frame = CardImage(go.transform, "Frame", frameCol, new Vector2(0, 30), new Vector2(W, W));
        Image av = CardImage(frame.transform, "Avatar", Color.white, Vector2.zero, new Vector2(W - 18f, W - 18f));
        if (info.avatar != null) { av.sprite = info.avatar; av.preserveAspect = true; }
        else av.color = info.color * 0.6f;

        Image plate = CardImage(go.transform, "NamePlate", new Color(0f, 0f, 0f, 0.7f), new Vector2(0, -(Hgt * 0.5f) + 26f), new Vector2(W + 40f, 52f));
        GameObject tg = new GameObject("Name", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        tg.transform.SetParent(plate.transform, false);
        Text t = tg.GetComponent<Text>();
        t.font = f; t.fontSize = 32; t.fontStyle = FontStyle.Bold; t.alignment = TextAnchor.MiddleCenter;
        t.color = isWinner ? winnerColor : Color.white; t.text = info.name;
        t.horizontalOverflow = HorizontalWrapMode.Overflow; t.raycastTarget = false;
        RectTransform tr = (RectTransform)tg.transform; tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = tr.offsetMax = Vector2.zero;
        cards.Add(go.transform);
    }

    private static Image CardImage(Transform parent, string n, Color c, Vector2 pos, Vector2 size)
    {
        GameObject g = new GameObject(n, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        g.transform.SetParent(parent, false);
        Image i = g.GetComponent<Image>();
        i.sprite = whiteSprite; i.color = c; i.raycastTarget = false;
        RectTransform rt = i.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos; rt.sizeDelta = size;
        return i;
    }

    private void OnFinished(int winnerSeat, string reason)
    {
        if (playing || winnerSeat < 0) return;
        finishedWinnerSeat = winnerSeat;
        StartCoroutine(Run(winnerSeat));
    }

    // =================================================================
    private IEnumerator Run(int winnerSeat)
    {
        playing = true;
        HideGameUI();
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) yield break;

        // let the final board update / last move finish
        yield return new WaitForSeconds(0.8f);

        PlayerController winner = gs.GetPlayer(winnerSeat);
        if (winner == null) { Debug.LogWarning("[WinCelebration] Winner token not found."); yield break; }

        var losers = new List<PlayerController>();
        for (int s = 0; s < gs.SeatCount; s++)
        {
            if (s == winnerSeat) continue;
            PlayerController p = gs.GetPlayer(s);
            if (p != null) { losers.Add(p); SetCardInfo(p.gameObject, gs.GetSeatName(s), gs.GetSeatAvatar(s), gs.GetSeatColor(s)); }
        }

        SetCardInfo(winner.gameObject, gs.GetSeatName(winnerSeat), gs.GetSeatAvatar(winnerSeat), gs.GetSeatColor(winnerSeat));
        List<GameObject> loserGos = new List<GameObject>();
        foreach (PlayerController lp in losers) loserGos.Add(lp.gameObject);
        winnerDisplayName = gs.GetSeatName(winnerSeat);
        localLost = gs.LocalSeat >= 0 && gs.LocalSeat != winnerSeat;
        // board game: victory fanfare for the winner (and anyone watching), defeat sound for the others
        if (BrawlMatchManager.Instance == null)   // the brawl plays its own
        {
            SfxBank.Sound end = localLost && Sfx.B != null && Sfx.B.defeat.clips.Length > 0 ? Sfx.B.defeat : Sfx.B?.victory;
            Sfx.UiLater(end, 0.4f);
        }
        localDisplayName = gs.LocalSeat >= 0 ? gs.GetSeatName(gs.LocalSeat) : "";
        yield return Stage(winner.gameObject, loserGos, winnerDisplayName, !localLost, centerPoint != null ? centerPoint.position : BoardCentre());
    }

    // =================================================================
    //  Multiplayer brawl (共斗模式): same celebration, called by BrawlMatchManager
    // =================================================================
    private string winnerDisplayName = "", localDisplayName = "";
    private bool localLost;

    /// <summary>
    /// Plays the win celebration for any characters (not board pawns): the winner in the middle, the others beside it,
    /// camera, fireworks, WINNER text (winner's screen) or the YOU LOSE banner (others), and the Back to Map Menu button.
    /// </summary>
    private float unitOverride = -1f;
    private float heightOffsetOverride = float.NaN;
    private float HeightOffset => float.IsNaN(heightOffsetOverride) ? centerHeightOffset : heightOffsetOverride;

    /// <param name="characterHeight">Real height of the characters (metres). The stage, spacing, cards and camera are sized from it.</param>
    private Vector3 fixedViewDir = Vector3.zero;
    private bool fixedGround;

    /// <param name="viewForward">Multiplayer: the direction the celebration camera looks. Give every computer the SAME one so the
    /// stage is built identically everywhere (the characters' positions are synced over the network).</param>
    public void PlayForCharacters(GameObject winner, List<GameObject> losers, string winnerName, bool localIsWinner, bool localTookPart, string localName, Vector3 centre, float characterHeight = 0f, Vector3 viewForward = default)
    {
        fixedViewDir = new Vector3(viewForward.x, 0f, viewForward.z);
        fixedGround = fixedViewDir.sqrMagnitude > 0.0001f;
        if (playing || winner == null) return;
        unitOverride = characterHeight;
        heightOffsetOverride = 0f;   // 3D characters stand on the real ground (the board lift is for board pawns)
        playing = true;
        winnerDisplayName = winnerName ?? "";
        localLost = localTookPart && !localIsWinner;
        localDisplayName = localName ?? "";
        HideGameUI();
        StartCoroutine(StageAfter(0.6f, winner, losers ?? new List<GameObject>(), winnerDisplayName, !localLost, centre));
    }

    private IEnumerator StageAfter(float delay, GameObject winner, List<GameObject> losers, string winnerName, bool showText, Vector3 centre)
    {
        yield return new WaitForSeconds(delay);
        yield return Stage(winner, losers, winnerName, showText, centre);
    }

    private IEnumerator Stage(GameObject winner, List<GameObject> losers, string winnerName, bool showWinnerText, Vector3 centre)
    {
        if (winner == null) yield break;
        Camera mainCam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();

        // ---------- stage geometry ----------
        stageCenter = centre;
        groundBaseY = fixedGround ? centre.y : winner.transform.position.y;   // multiplayer: same ground on every computer
        float groundY = groundBaseY + HeightOffset;
        stageCenter.y = groundY;

        Bounds wb = BoundsOf(winner.gameObject);
        unit = unitOverride > 0f ? unitOverride : Mathf.Max(0.3f, wb.size.y);

        Vector3 camFwd = fixedViewDir.sqrMagnitude > 0.0001f ? fixedViewDir
                       : (mainCam != null ? mainCam.transform.forward : Vector3.forward);
        camFwd.y = 0f;
        if (camFwd.sqrMagnitude < 0.01f) camFwd = Vector3.forward;
        camFwd.Normalize();
        Vector3 camRight = Vector3.Cross(Vector3.up, camFwd).normalized;
        stageFwd = camFwd; stageRight = camRight;
        Quaternion faceCam = Quaternion.LookRotation(-camFwd, Vector3.up) * Quaternion.Euler(0f, faceAngleOffset, 0f);

        PlaceToken(winner, stageCenter, faceCam);
        placed.Add(winner.transform);
        winnerTf = winner.transform;
        winnerBaseRot = faceCam;
        int count = losers.Count + 1;
        int winnerSlot = (count - 1) / 2;                       // middle slot (left-middle for an even number)
        rowCenter = stageCenter + camRight * unit * loserSpacing * ((count - 1) * 0.5f - winnerSlot);
        for (int i = 0; i < losers.Count; i++)
        {
            Vector3 pos;
            if (lineUp)
            {
                int slot = i < winnerSlot ? i : i + 1;            // fill the slots left to right, skipping the winner's
                pos = stageCenter + camRight * unit * loserSpacing * (slot - winnerSlot);
            }
            else
            {
                int side = (i % 2 == 0) ? 1 : -1;
                int rank = i / 2;
                pos = stageCenter
                        + camRight * side * unit * loserSpacing * (1f + rank)
                        + camFwd * unit * loserBackOffset * (1f + rank * 0.35f);
            }
            PlaceToken(losers[i], pos, faceCam);
            placed.Add(losers[i].transform);
        }

        // losers: each one gets a random clip from "Loser Clips" (Idle / Defeated ...)
        if (loserClips != null && loserClips.Length > 0)
            foreach (GameObject lp in losers)
            {
                Animator la = ActiveAnimator(lp.gameObject);
                if (la == null) continue;
                AnimationClip lc = loserClips[Random.Range(0, loserClips.Length)];
                if (lc != null) StartCoroutine(PlayLoserClip(la, lc));
            }

        // ---------- camera ----------
        BuildCamera(mainCam);
        camBasePos = stageCenter - camFwd * unit * camDistance + Vector3.up * unit * cameraHeight;
        lookTarget = stageCenter + Vector3.up * unit * lookAtHeight;
        List<GameObject> everyone = new List<GameObject>(losers) { winner };
        MeasureCardLine(everyone);
        if (lineUp && winCam != null)
        {
            // as close as possible while the whole row and all the cards (+ the WINNER text) still fit
            float halfRow = unit * (loserSpacing * (count - 1) * 0.5f + 0.45f);
            float ground = stageCenter.y;
            float top = (showNameCards ? cardTopY : ground + wb.size.y) - ground + unit * (showWinnerText ? 0.42f : 0.1f);
            float vfov = winCam.fieldOfView * Mathf.Deg2Rad;
            float hfov = 2f * Mathf.Atan(Mathf.Tan(vfov * 0.5f) * Mathf.Max(0.5f, winCam.aspect));
            float needW = halfRow / Mathf.Tan(hfov * 0.5f);
            const float band = 0.68f;      // part of the screen height the stage may use (top: banner, bottom: button)
            const float lower = 0.06f;     // stage centre slightly below the screen centre
            float tanHalf = Mathf.Tan(vfov * 0.5f);
            float needH = top * 0.5f / (tanHalf * band);
            float dist = Mathf.Max(needW, needH) * 1.04f;
            float lookY = top * 0.5f + lower * dist * tanHalf * 2f;
            lookTarget = rowCenter + Vector3.up * lookY;
            camBasePos = rowCenter - camFwd * dist + Vector3.up * (lookY + top * 0.05f);
        }
        winCamTf.position = camBasePos;
        winCamTf.LookAt(lookTarget);
        if (showNameCards)
        {
            BuildCard(winner, true);
            foreach (GameObject l in losers) BuildCard(l, false);
        }
        startTime = Time.unscaledTime;

        // ---------- winner text ----------
        // the floating WINNER text is only for the winner's own screen; losers get the "YOU LOSE / Winner is ..." banner instead
        if (showWinnerText)
            BuildWinnerText(winnerName, showNameCards
                ? new Vector3(stageCenter.x, cardTopY + unit * 0.22f, stageCenter.z)
                : stageCenter + Vector3.up * (wb.size.y + unit * textHeadGap));

        // ---------- animation + fireworks ----------
        Animator an = ActiveAnimator(winner.gameObject);
        if (an == null) Debug.LogWarning($"[WinCelebration] The winner token '{winner.name}' has NO Animator component (also looked in its children), so no win animation can play.");
        else if (winClips == null || winClips.Length == 0) Debug.LogWarning("[WinCelebration] 'Win Clips' is empty.");
        else
        {
            Debug.Log($"[WinCelebration] Animator on '{an.gameObject.name}', enabled={an.enabled}, isHuman={an.isHuman}, avatar={(an.avatar != null ? an.avatar.name : "NONE")}, clips={winClips.Length}");
            if (!an.isHuman)
                Debug.LogWarning("[WinCelebration] This Animator is NOT Humanoid (avatar missing or Generic). Mixamo Humanoid clips cannot move it. Set the token model's Rig to Humanoid (Animation Type = Humanoid) and Apply.");
            StartCoroutine(PlayClips(an));
        }
        StartCoroutine(Fireworks());
        StartCoroutine(ShowBackButton());
    }

    // =================================================================
    //  "Back to Map Menu" button (built by code, bottom centre)
    // =================================================================
    private GameObject backCanvasGo;
    private int finishedWinnerSeat = -1;

    private IEnumerator ShowBackButton()
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, backButtonDelay));

        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            var esGo = new GameObject("EventSystem");
            esGo.AddComponent<UnityEngine.EventSystems.EventSystem>();
#if ENABLE_INPUT_SYSTEM
            esGo.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            esGo.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
#endif
        }

        backCanvasGo = new GameObject("WinBackButtonCanvas");
        var canvas = backCanvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 5000;
        backCanvasGo.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        backCanvasGo.GetComponent<CanvasScaler>().referenceResolution = new Vector2(1920, 1080);
        backCanvasGo.AddComponent<GraphicRaycaster>();
        CanvasGroup cg = backCanvasGo.AddComponent<CanvasGroup>();
        cg.alpha = 0f;

        // Losers watch the same celebration (no defeat card): a banner at the top says who lost and who won.
        if (localLost)
        {
            AddBannerLine(backCanvasGo.transform, $"YOU LOSE  {localDisplayName}", 54, new Color(1f, 0.36f, 0.38f, 1f), -18f);
            if (!string.IsNullOrEmpty(winnerDisplayName))
                AddBannerLine(backCanvasGo.transform, $"Winner is {winnerDisplayName}", 36, new Color(1f, 0.88f, 0.4f, 1f), -88f);
        }

        var btnGo = new GameObject("BackToMapMenuButton", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(backCanvasGo.transform, false);
        var rt = (RectTransform)btnGo.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0f);
        rt.pivot = new Vector2(0.5f, 0f);
        rt.anchoredPosition = new Vector2(0f, 50f);
        rt.sizeDelta = new Vector2(380f, 76f);
        var img = btnGo.GetComponent<Image>();
        img.color = new Color(0.12f, 0.14f, 0.22f, 0.92f);
        var btn = btnGo.GetComponent<Button>();
        btn.targetGraphic = img;
        var colors = btn.colors;
        colors.highlightedColor = new Color(1f, 0.85f, 0.4f, 1f);
        colors.pressedColor = new Color(0.8f, 0.65f, 0.2f, 1f);
        btn.colors = colors;
        btn.onClick.AddListener(GoBackToMapMenu);

        var txGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        txGo.transform.SetParent(btnGo.transform, false);
        var trt = (RectTransform)txGo.transform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one; trt.offsetMin = trt.offsetMax = Vector2.zero;
        var tx = txGo.GetComponent<Text>();
        tx.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tx.text = backButtonText;
        tx.alignment = TextAnchor.MiddleCenter;
        tx.fontSize = 32;
        tx.fontStyle = FontStyle.Bold;
        tx.color = new Color(1f, 0.88f, 0.4f, 1f);
        tx.raycastTarget = false;

        float t = 0f;
        while (t < 0.5f) { t += Time.unscaledDeltaTime; cg.alpha = Mathf.Clamp01(t / 0.5f); yield return null; }
        cg.alpha = 1f;
    }

    private static void AddBannerLine(Transform parent, string text, int size, Color col, float y)
    {
        var go = new GameObject("Banner", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
        rt.pivot = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, y);
        rt.sizeDelta = new Vector2(1400f, 90f);
        var tx = go.GetComponent<Text>();
        tx.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tx.text = text;
        tx.alignment = TextAnchor.MiddleCenter;
        tx.fontSize = size;
        tx.fontStyle = FontStyle.Bold;
        tx.color = col;
        tx.raycastTarget = false;
        var ol = go.AddComponent<Outline>();
        ol.effectColor = new Color(0f, 0f, 0f, 0.85f);
        ol.effectDistance = new Vector2(3f, -3f);
    }

    private bool leaving;

    private void GoBackToMapMenu()
    {
        if (leaving) return;
        leaving = true;
        Debug.Log("[WinCelebration] Back to Map Menu pressed.");

        string menu = "MapSelection";
        if (PlayerActionsAndTabUI.Instance != null && !string.IsNullOrWhiteSpace(PlayerActionsAndTabUI.Instance.mapSelectionSceneName))
            menu = PlayerActionsAndTabUI.Instance.mapSelectionSceneName.Trim();
        if (!Application.CanStreamedLevelBeLoaded(menu)) menu = "MapSelection";

        Time.timeScale = 1f;
        try { NetworkGameState.LeaveMatchToMenu(menu); }
        catch (System.Exception e) { Debug.LogException(e); }
        StartCoroutine(ForceLoadMenu(menu));   // if the normal way did not leave the scene, do it directly
    }

    private IEnumerator ForceLoadMenu(string menu)
    {
        yield return new WaitForSecondsRealtime(0.6f);
        Debug.LogWarning("[WinCelebration] Still in the match scene: loading '" + menu + "' directly.");
        var nm = Unity.Netcode.NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();
        UnityEngine.SceneManagement.SceneManager.LoadScene(menu);
    }

    private PlayerSurrenderController surrender;

    private static void Off(GameObject g) { if (g != null && g.activeSelf) g.SetActive(false); }

    /// <summary>Hides the turn text, IP list, trade / heritage buttons and panels, the event log and the surrender button (kept hidden every frame).</summary>
    private void HideGameUI()
    {
        if (!hideGameUI) return;
        GameUIManager gu = GameUIManager.Instance;
        if (gu != null)
        {
            Off(gu.turnMessagePanel);
            Off(gu.otherPlayersIPPanel);
            if (gu.turnMessageText != null) Off(gu.turnMessageText.gameObject);
        }
        PlayerActionsAndTabUI pa = PlayerActionsAndTabUI.Instance;
        if (pa != null)
        {
            if (pa.propertiesButton != null) Off(pa.propertiesButton.gameObject);
            if (pa.tradeButton != null) Off(pa.tradeButton.gameObject);
            if (pa.pendingTradesButton != null) Off(pa.pendingTradesButton.gameObject);
            Off(pa.myPropertiesPanel);
            Off(pa.selectTradePlayerPanel);
            Off(pa.tradePanel);
            Off(pa.pendingTradesPanel);
        }
        HideEventLog();
        if (surrender == null) surrender = FindFirstObjectByType<PlayerSurrenderController>(FindObjectsInactive.Include);
        if (surrender != null && surrender.surrenderButton != null) Off(surrender.surrenderButton.gameObject);
    }

    private Component eventLog;
    private float nextLogSearch;

    private static bool LooksLikeLogLine(string t)
    {
        if (string.IsNullOrEmpty(t)) return false;
        return t.Contains("Activity feed") || t.StartsWith("[System]") || t.StartsWith("[Buy]") ||
               t.StartsWith("[Event]") || t.StartsWith("[Pay]") || t.StartsWith("[Info]") || t.StartsWith("[Upgrade]");
    }

    private static Transform PanelOf(Transform line)
    {
        ScrollRect sr = line.GetComponentInParent<ScrollRect>();
        if (sr != null)
        {
            Transform root = sr.transform;
            Transform par = root.parent;
            if (par != null && par.GetComponent<Canvas>() == null && par.GetComponent<Image>() != null) root = par;
            return root;
        }
        return line.parent != null ? line.parent : line;
    }

    /// <summary>Hides the bottom-right activity / event log (fades it out, its script keeps running).</summary>
    private void HideEventLog()
    {
        if (eventLog == null && Time.unscaledTime >= nextLogSearch)
        {
            nextLogSearch = Time.unscaledTime + 0.5f;

            // 1) find the visible log by its text lines (works whatever the object is called)
            foreach (TMP_Text tx in FindObjectsByType<TMP_Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (LooksLikeLogLine(tx.text)) { eventLog = PanelOf(tx.transform); break; }
            if (eventLog == null)
                foreach (Text tx in FindObjectsByType<Text>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (LooksLikeLogLine(tx.text)) { eventLog = PanelOf(tx.transform); break; }

            // 2) by the script / object name
            if (eventLog == null)
            {
                System.Type t = System.Type.GetType("BottomRightEventLogUI");
                if (t != null && typeof(Component).IsAssignableFrom(t))
                    eventLog = FindFirstObjectByType(t, FindObjectsInactive.Include) as Component;
            }
            if (eventLog == null)
                foreach (Transform tr in FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                    if (tr.name.IndexOf("EventLog", System.StringComparison.OrdinalIgnoreCase) >= 0 ||
                        tr.name.IndexOf("ActivityFeed", System.StringComparison.OrdinalIgnoreCase) >= 0)
                    { eventLog = tr; break; }

            if (eventLog != null) Debug.Log($"[WinCelebration] Hiding the event log: {eventLog.name} (path {PathOf(eventLog.transform)})");
        }
        if (eventLog == null) return;
        CanvasGroup cg = eventLog.GetComponent<CanvasGroup>();
        if (cg == null) cg = eventLog.gameObject.AddComponent<CanvasGroup>();
        cg.alpha = 0f;
        cg.blocksRaycasts = false;
        cg.interactable = false;
    }

    private static string PathOf(Transform t)
    {
        string path = t.name;
        while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }
        return path;
    }

    private void LateUpdate()
    {
        // the pause menu has its own Return to Map Menu: hide ours (and the lose banner) while it is open
        if (backCanvasGo != null)
        {
            bool show = !PauseMenuScript.Paused;
            if (backCanvasGo.activeSelf != show) backCanvasGo.SetActive(show);
        }

        if (!playing || winCamTf == null) return;
        HideGameUI();

        // live height: change "Center Height Offset" while playing to lift the characters out of the floor
        foreach (Transform pt in placed)
        {
            if (pt == null) continue;
            Vector3 pp = pt.position;
            pp.y = groundBaseY + HeightOffset;
            pt.position = pp;
        }
        stageCenter.y = groundBaseY + HeightOffset;

        float t = Time.unscaledTime - startTime;

        // slow dolly-in + sway around the winner
        float dolly = Mathf.Lerp(1.35f, 1f, Mathf.SmoothStep(0f, 1f, t / 1.8f));
        Vector3 off = camBasePos - lookTarget;
        off.x *= dolly; off.z *= dolly;
        off = Quaternion.AngleAxis(Mathf.Sin(t * 0.45f) * cameraSway, Vector3.up) * off;
        winCamTf.position = lookTarget + off;
        winCamTf.LookAt(lookTarget);

        foreach (Transform c in cards) if (c != null) c.rotation = winCamTf.rotation;

        if (winnerTextTf != null)
        {
            Vector3 toCam = winnerTextTf.position - winCamTf.position;
            if (toCam.sqrMagnitude > 0.001f) winnerTextTf.rotation = Quaternion.LookRotation(toCam, Vector3.up);
            float pop = Mathf.Clamp01(t / 0.7f);
            float overshoot = 1f + Mathf.Sin(pop * Mathf.PI) * 0.35f;
            float pulse = 1f + Mathf.Sin(t * 4f) * 0.05f;
            winnerTextTf.localScale = winnerTextBaseScale * (pop < 1f ? pop * overshoot : pulse);
        }
    }

    // =================================================================
    //  Helpers
    // =================================================================
    private static void PlaceToken(GameObject go, Vector3 pos, Quaternion rot)
    {
        if (go == null) return;
        if (!go.activeSelf) go.SetActive(true);
        PlayerController p = go.GetComponent<PlayerController>();
        if (p != null)
        {
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                if ((r is MeshRenderer || r is SkinnedMeshRenderer) && !r.enabled) r.enabled = true;
            p.StopAllCoroutines();   // cancel any walking
        }
        // 3D characters (not board pawns): reset the Animator so a knocked-out player stands up straight on the stage
        if (p == null)
        {
            Animator an3 = ActiveAnimator(go);
            if (an3 != null)
            {
                an3.speed = 1f;
                an3.Rebind();
                an3.Update(0f);
            }
        }
        // multiplayer characters: stop the network / controller from moving it off the stage (each screen stages its own copy)
        foreach (Unity.Netcode.Components.NetworkTransform nt in go.GetComponents<Unity.Netcode.Components.NetworkTransform>()) nt.enabled = false;
        CharacterController ccon = go.GetComponent<CharacterController>();
        if (ccon != null) ccon.enabled = false;
        Animator a = ActiveAnimator(go);
        if (a != null)
        {
            a.applyRootMotion = false;
            if (HasParam(a, "IsWalking")) a.SetBool("IsWalking", false);
        }
        go.transform.SetPositionAndRotation(pos, rot);
    }

    /// <summary>The Animator of the character that is really shown. A pawn can still hold hidden old models (with their own Animator): those must not be picked.</summary>
    private static Animator ActiveAnimator(GameObject go)
    {
        Animator fallback = null;
        foreach (Animator a in go.GetComponentsInChildren<Animator>(true))
        {
            if (a == null) continue;
            if (fallback == null) fallback = a;
            if (a.gameObject.activeInHierarchy) return a;
        }
        return fallback;
    }

    private static bool HasParam(Animator a, string name)
    {
        if (a.runtimeAnimatorController == null) return false;
        foreach (AnimatorControllerParameter ap in a.parameters) if (ap.name == name) return true;
        return false;
    }

    private static Bounds BoundsOf(GameObject go)
    {
        bool has = false;
        Bounds b = new Bounds(go.transform.position, Vector3.zero);
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        if (!has) b.size = Vector3.one;
        return b;
    }

    private static Vector3 BoardCentre()
    {
        TileData[] tiles = FindObjectsByType<TileData>(FindObjectsSortMode.None);
        if (tiles == null || tiles.Length == 0) return Vector3.zero;
        Vector3 sum = Vector3.zero;
        foreach (TileData t in tiles) sum += t.transform.position;
        return sum / tiles.Length;
    }

    private void BuildCamera(Camera src)
    {
        var go = new GameObject("WinCelebrationCamera");
        winCamTf = go.transform;
        winCam = go.AddComponent<Camera>();
        if (src != null)
        {
            winCam.clearFlags = src.clearFlags;
            winCam.backgroundColor = src.backgroundColor;
            winCam.cullingMask = src.cullingMask;
            winCam.fieldOfView = src.fieldOfView;
            winCam.nearClipPlane = src.nearClipPlane;
            winCam.farClipPlane = src.farClipPlane;
            winCam.depth = src.depth + 50f;
        }
        else winCam.depth = 100f;
        winCam.nearClipPlane = Mathf.Min(winCam.nearClipPlane, 0.1f);
        winCam.fieldOfView = Mathf.Clamp(winCam.fieldOfView, 35f, 60f);
    }

    private void BuildWinnerText(string playerName, Vector3 pos)
    {
        var go = new GameObject("WinnerText");
        winnerText = go.AddComponent<TextMeshPro>();
        // TextMeshPro swaps the Transform for a RectTransform, so take the transform AFTER adding it
        winnerTextTf = winnerText.rectTransform;
        winnerTextTf.position = pos;
        winnerText.rectTransform.sizeDelta = new Vector2(40f, 12f);
        winnerText.alignment = TextAlignmentOptions.Center;
        winnerText.fontStyle = FontStyles.Bold;
        winnerText.fontSize = 10f;
        winnerText.color = winnerColor;
        winnerText.richText = true;
        winnerText.text = $"{winnerWord}!\n<size=55%><color=#FFFFFF>{playerName}</color></size>";
        winnerText.outlineWidth = 0.22f;
        winnerText.outlineColor = new Color32(90, 40, 0, 255);
        winnerText.raycastTarget = false;
        winnerTextBaseScale = Vector3.one * (unit * textSize);
        winnerTextTf.localScale = Vector3.zero;
    }

    // =================================================================
    //  Winner animation: the clips play one after another (starting with a random one), forever
    // =================================================================
    private IEnumerator PlayClips(Animator an)
    {
        an.enabled = true;
        an.speed = 1f;
        an.applyRootMotion = false;
        an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        graph = PlayableGraph.Create("WinCelebration");
        graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        var output = AnimationPlayableOutput.Create(graph, "WinAnim", an);
        graph.Play();

        int idx = Random.Range(0, winClips.Length);
        int guard = 0;
        while (playing && guard++ < 1000)
        {
            int ci = idx % winClips.Length;
            idx++;
            AnimationClip clip = winClips[ci];
            if (clip == null) { yield return null; continue; }

            int repeats = (clipRepeats != null && ci < clipRepeats.Length) ? Mathf.Max(1, clipRepeats[ci]) : 1;
            float yaw = (clipYaw != null && ci < clipYaw.Length) ? clipYaw[ci] : 0f;
            if (winnerTf != null) winnerTf.rotation = winnerBaseRot * Quaternion.Euler(0f, yaw, 0f);

            for (int r = 0; r < repeats && playing; r++)
            {
                AnimationClipPlayable cp = AnimationClipPlayable.Create(graph, clip);
                output.SetSourcePlayable(cp);
                yield return new WaitForSeconds(Mathf.Max(0.5f, clip.length));
                cp.Destroy();
            }
        }
    }

    private IEnumerator PlayLoserClip(Animator an, AnimationClip clip)
    {
        an.enabled = true;
        an.speed = 1f;
        an.applyRootMotion = false;
        an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        PlayableGraph g = PlayableGraph.Create("WinCelebrationLoser");
        g.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
        var output = AnimationPlayableOutput.Create(g, "LoserAnim", an);
        g.Play();
        loserGraphs.Add(g);
        Debug.Log($"[WinCelebration] Loser '{an.gameObject.name}' plays '{clip.name}' (isHuman={an.isHuman})");
        int guard = 0;
        while (playing && guard++ < 1000)
        {
            AnimationClipPlayable cp = AnimationClipPlayable.Create(g, clip);
            output.SetSourcePlayable(cp);
            yield return new WaitForSeconds(Mathf.Max(0.5f, clip.length));
            cp.Destroy();
        }
    }

    // =================================================================
    //  Fireworks from the centre platform
    // =================================================================
    private IEnumerator Fireworks()
    {
        yield return new WaitForSeconds(0.4f);
        while (playing)
        {
            // behind the characters (away from the camera) and spread left / right so they are inside the picture
            Vector3 launch = stageCenter + stageFwd * unit * 1.2f + stageRight * unit * Random.Range(-1.6f, 1.6f);
            Vector3 top = launch + stageRight * unit * Random.Range(-1.2f, 1.2f)
                                 + stageFwd * unit * Random.Range(0f, 1.5f)
                                 + Vector3.up * unit * Random.Range(1.6f, 2.8f);
            StartCoroutine(OneFirework(launch, top, Color.HSVToRGB(Random.value, 0.75f, 1f)));
            yield return new WaitForSeconds(Random.Range(0.35f, 0.85f));
        }
    }

    private IEnumerator OneFirework(Vector3 from, Vector3 to, Color col)
    {
        // rising spark with a tail
        var rocket = new GameObject("FireworkRocket");
        rocket.transform.position = from;
        TrailRenderer tr = rocket.AddComponent<TrailRenderer>();
        tr.material = SparkMaterial();
        tr.time = 0.35f;
        tr.startWidth = unit * 0.06f;
        tr.endWidth = 0f;
        tr.startColor = Color.white;
        tr.endColor = new Color(col.r, col.g, col.b, 0f);
        float dur = 0.65f, t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            rocket.transform.position = Vector3.Lerp(from, to, 1f - Mathf.Pow(1f - Mathf.Clamp01(t / dur), 2f));
            yield return null;
        }
        Destroy(rocket, 0.5f);

        if (fireworksPrefab != null)
        {
            ParticleSystem p = Instantiate(fireworksPrefab, to, Quaternion.identity);
            p.Play(true);
            Destroy(p.gameObject, 5f);
        }
        else BuildBurst(to, col);
    }

    private void BuildBurst(Vector3 pos, Color col)
    {
        var go = new GameObject("FireworkBurst");
        go.transform.position = pos;
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 1f;
        main.loop = false;
        main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 1.8f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(unit * 1.3f, unit * 2.6f);
        main.startSize = new ParticleSystem.MinMaxCurve(unit * 0.07f, unit * 0.14f);
        main.startColor = col;
        main.gravityModifier = 0.25f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 200;

        var em = ps.emission;
        em.rateOverTime = 0;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 90) });

        var sh = ps.shape;
        sh.shapeType = ParticleSystemShapeType.Sphere;
        sh.radius = 0.05f;

        var col2 = ps.colorOverLifetime;
        col2.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(col, 0.25f), new GradientColorKey(col, 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.55f), new GradientAlphaKey(0f, 1f) });
        col2.color = g;

        var sz = ps.sizeOverLifetime;
        sz.enabled = true;
        sz.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));

        var rend = go.GetComponent<ParticleSystemRenderer>();
        rend.material = SparkMaterial();
        rend.renderMode = ParticleSystemRenderMode.Billboard;

        ps.Play();
        Destroy(go, 3f);
    }

    private Material SparkMaterial()
    {
        if (sparkMat != null) return sparkMat;
        const int N = 32;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(N / 2f - 0.5f, N / 2f - 0.5f)) / (N / 2f);
                float a = Mathf.Clamp01(1f - d);
                a *= a;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        sparkMat = new Material(Shader.Find("Sprites/Default"));
        sparkMat.mainTexture = tex;
        return sparkMat;
    }
}