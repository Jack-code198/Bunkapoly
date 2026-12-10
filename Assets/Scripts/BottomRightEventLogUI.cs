using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

public enum EventFeedCategory
{
    EventCard,
    Payment,
    PropertyBuy,
    PropertyUpgrade,
    TradeAccepted,
    TradeRejected,
    TradeInfo,
    General
}

/// <summary>
/// Forwards mouse wheel and horizontal scroll input to a target ScrollRect when hovered.
/// </summary>
public class HoverScrollArea : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IScrollHandler
{
    public ScrollRect targetScrollRect;
    public float wheelMultiplier = 45f;

    private bool isHovered = false;

    public void OnPointerEnter(PointerEventData eventData)
    {
        isHovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        isHovered = false;
    }

    public void OnScroll(PointerEventData eventData)
    {
        if (targetScrollRect == null) return;
        ApplyScroll(eventData.scrollDelta.y, eventData.scrollDelta.x);
    }

    private void Update()
    {
        if (!isHovered || targetScrollRect == null) return;

        float scrollY = 0f;
        float scrollX = 0f;
#if ENABLE_INPUT_SYSTEM
        if (Mouse.current != null)
        {
            Vector2 delta = Mouse.current.scroll.ReadValue() / 120f;
            scrollY = delta.y;
            scrollX = delta.x;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        scrollY = Input.mouseScrollDelta.y;
        scrollX = Input.GetAxis("Horizontal");
#endif

        bool shiftHeld = false;
#if ENABLE_INPUT_SYSTEM
        if (Keyboard.current != null)
        {
            shiftHeld = Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        shiftHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
#endif

        // Map vertical wheel to horizontal scroll while holding Shift
        if (shiftHeld && Mathf.Abs(scrollY) > 0.0001f && Mathf.Abs(scrollX) <= 0.0001f)
        {
            scrollX = -scrollY;
            scrollY = 0f;
        }

        if (Mathf.Abs(scrollY) > 0.0001f || Mathf.Abs(scrollX) > 0.0001f)
        {
            ApplyScroll(scrollY, scrollX);
        }
    }

    private void ApplyScroll(float deltaY, float deltaX)
    {
        if (targetScrollRect == null || targetScrollRect.content == null || targetScrollRect.viewport == null)
            return;

        float contentH = targetScrollRect.content.rect.height;
        float viewportH = targetScrollRect.viewport.rect.height;
        float scrollableH = contentH - viewportH;
        if (scrollableH > 1f && Mathf.Abs(deltaY) > 0.0001f)
        {
            float normY = (deltaY * wheelMultiplier) / scrollableH;
            targetScrollRect.verticalNormalizedPosition = Mathf.Clamp01(targetScrollRect.verticalNormalizedPosition + normY);
        }

        float contentW = targetScrollRect.content.rect.width;
        float viewportW = targetScrollRect.viewport.rect.width;
        float scrollableW = contentW - viewportW;
        if (scrollableW > 1f && Mathf.Abs(deltaX) > 0.0001f)
        {
            float normX = (deltaX * wheelMultiplier) / scrollableW;
            targetScrollRect.horizontalNormalizedPosition = Mathf.Clamp01(targetScrollRect.horizontalNormalizedPosition + normX);
        }
    }
}

/// <summary>
/// Displays categorized match events, payments, property actions, and trade updates in a scrollable panel.
/// </summary>
public class BottomRightEventLogUI : MonoBehaviour
{
    public static BottomRightEventLogUI Instance { get; private set; }

    [Header("Optional: Bind Existing UI Controls (leave empty to auto-generate a bottom-right panel with H/V Scrollbars)")]
    public RectTransform panelRoot;
    public TMP_Text logText;
    public ScrollRect scrollRect;
    public Scrollbar verticalScrollbar;
    public Scrollbar horizontalScrollbar;

    [Header("Display Settings")]
    [Min(5)]
    public int maxEntries = 80;
    public bool showTimestamp = false;
    public float fontSize = 18f;
    public float scrollSensitivity = 45f;
    public Color panelBackgroundColor = new Color(0x26 / 255f, 0x26 / 255f, 0x26 / 255f, 0.92f);
    public Vector2 panelSize = new Vector2(490f, 260f);
    public Vector2 bottomRightMargin = new Vector2(20f, 100f);

    private readonly List<string> entries = new List<string>();
    private bool subscribedTradeManager = false;
    private string lastCardSignature = "";
    private bool wasCardOpen = false;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (panelRoot == null || logText == null)
        {
            BuildDefaultBottomRightUI();
        }
        else
        {
            EnsureScrollableSetup();
            ApplyPanelVisualSettings();
        }
    }

    private void OnEnable()
    {
        TrySubscribeTradeEvents();
    }

    private void Start()
    {
        if (HiddenIn3D) { gameObject.SetActive(false); if (panelRoot != null) panelRoot.gameObject.SetActive(false); return; }
        TrySubscribeTradeEvents();
        PushEntry("<color=#9AA5B1>[System] Activity feed ready. Drag H/V bars or scroll.</color>");
    }

    private void Update()
    {
        if (!subscribedTradeManager && TradeManager.Instance != null)
        {
            TrySubscribeTradeEvents();
        }

        WatchCardEventUI();
    }

    /// <summary>
    /// Detects newly opened event cards in CardEventUI and logs their details once.
    /// </summary>
    private void WatchCardEventUI()
    {
        CardEventUI cardUi = CardEventUI.Instance;
        if (cardUi == null || cardUi.panelRoot == null) return;

        bool isOpen = cardUi.panelRoot.activeInHierarchy;
        if (!isOpen)
        {
            wasCardOpen = false;
            return;
        }

        string deck = cardUi.deckLabelText != null ? cardUi.deckLabelText.text.Trim() : "";
        string title = cardUi.titleText != null ? cardUi.titleText.text.Trim() : "";
        string desc = cardUi.descriptionText != null ? cardUi.descriptionText.text.Trim() : "";

        desc = desc.Replace("\r\n", " | ").Replace("\n", " | ").Replace("\r", " ").Trim();

        string detail = "";
        if (!string.IsNullOrWhiteSpace(deck)) detail += $"[{deck}] ";
        if (!string.IsNullOrWhiteSpace(title)) detail += title;
        if (!string.IsNullOrWhiteSpace(desc))
        {
            detail += string.IsNullOrWhiteSpace(detail) ? desc : $" — {desc}";
        }

        if (string.IsNullOrWhiteSpace(detail)) return;

        string sig = detail;
        if (!wasCardOpen || sig != lastCardSignature)
        {
            wasCardOpen = true;
            lastCardSignature = sig;
            Log(detail, EventFeedCategory.EventCard);
        }
    }

    private void OnDisable()
    {
        UnsubscribeTradeEvents();
    }

    private void AttachHoverScroller(GameObject targetGo)
    {
        if (targetGo == null || scrollRect == null) return;

        Graphic graphic = targetGo.GetComponent<Graphic>();
        if (graphic == null)
        {
            graphic = targetGo.AddComponent<Image>();
            graphic.color = new Color(1f, 1f, 1f, 0.005f);
        }
        graphic.raycastTarget = true;

        HoverScrollArea forwarder = targetGo.GetComponent<HoverScrollArea>();
        if (forwarder == null)
        {
            forwarder = targetGo.AddComponent<HoverScrollArea>();
        }
        forwarder.targetScrollRect = scrollRect;
        forwarder.wheelMultiplier = scrollSensitivity;
    }

    /// <summary>
    /// Ensures scrollbars, masks, and hover scrollers are configured on bound UI elements.
    /// </summary>
    private void EnsureScrollableSetup()
    {
        if (scrollRect != null)
        {
            if (verticalScrollbar == null && scrollRect.verticalScrollbar != null)
            {
                verticalScrollbar = scrollRect.verticalScrollbar;
            }
            if (verticalScrollbar == null)
            {
                verticalScrollbar = CreateVerticalScrollbar(scrollRect.transform);
            }

            if (horizontalScrollbar == null && scrollRect.horizontalScrollbar != null)
            {
                horizontalScrollbar = scrollRect.horizontalScrollbar;
            }
            if (horizontalScrollbar == null)
            {
                horizontalScrollbar = CreateHorizontalScrollbar(scrollRect.transform);
            }

            scrollRect.horizontal = true;
            scrollRect.vertical = true;
            scrollRect.movementType = ScrollRect.MovementType.Clamped;
            scrollRect.scrollSensitivity = scrollSensitivity;

            scrollRect.verticalScrollbar = verticalScrollbar;
            scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scrollRect.verticalScrollbarSpacing = 4f;

            scrollRect.horizontalScrollbar = horizontalScrollbar;
            scrollRect.horizontalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
            scrollRect.horizontalScrollbarSpacing = 4f;

            AttachHoverScroller(scrollRect.gameObject);

            if (scrollRect.viewport != null)
            {
                Mask mask = scrollRect.viewport.GetComponent<Mask>();
                RectMask2D rectMask = scrollRect.viewport.GetComponent<RectMask2D>();
                if (mask == null && rectMask == null)
                {
                    mask = scrollRect.viewport.gameObject.AddComponent<Mask>();
                    mask.showMaskGraphic = false;
                }
                AttachHoverScroller(scrollRect.viewport.gameObject);
            }
        }

        if (logText != null)
        {
            logText.raycastTarget = false;
            logText.textWrappingMode = TextWrappingModes.NoWrap;
            logText.overflowMode = TextOverflowModes.Overflow;

            RectTransform contentRt = logText.rectTransform.parent as RectTransform;
            if (contentRt != null)
            {
                if (scrollRect != null && scrollRect.content == null)
                {
                    scrollRect.content = contentRt;
                }
                AttachHoverScroller(contentRt.gameObject);
            }
        }
    }

    private void ApplyPanelVisualSettings()
    {
        if (panelRoot != null)
        {
            panelRoot.anchoredPosition = new Vector2(-bottomRightMargin.x, bottomRightMargin.y);

            Image bg = panelRoot.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = panelBackgroundColor;
                bg.raycastTarget = true;
            }
            AttachHoverScroller(panelRoot.gameObject);
        }

        if (logText != null)
        {
            logText.fontSize = fontSize;
        }
    }

    private void TrySubscribeTradeEvents()
    {
        if (subscribedTradeManager || TradeManager.Instance == null) return;

        TradeManager.Instance.OnTradeStatus += HandleTradeStatus;
        subscribedTradeManager = true;
    }

    private void UnsubscribeTradeEvents()
    {
        if (!subscribedTradeManager || TradeManager.Instance == null) return;

        TradeManager.Instance.OnTradeStatus -= HandleTradeStatus;
        subscribedTradeManager = false;
    }

    /// <summary>
    /// Handles trade status updates emitted by TradeManager.OnTradeStatus (Action&lt;string, bool&gt;).
    /// </summary>
    private void HandleTradeStatus(string message, bool accepted)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        EventFeedCategory cat = EventFeedCategory.TradeInfo;
        if (!accepted)
        {
            cat = EventFeedCategory.TradeRejected;
        }
        else
        {
            string lower = message.ToLowerInvariant();
            if (lower.Contains("accept") || lower.Contains("complete") || lower.Contains("transferred"))
            {
                cat = EventFeedCategory.TradeAccepted;
            }
        }

        Log(message, cat);
    }

    /// <summary>Brawl / Training (3D scenes): there is no board game, so no activity feed.</summary>
    public static bool HiddenIn3D => BrawlMatchManager.Instance != null;

    public static void Log(string message, EventFeedCategory category = EventFeedCategory.General)
    {
        if (string.IsNullOrWhiteSpace(message) || HiddenIn3D) return;

        if (Instance == null)
        {
            var go = new GameObject("BottomRightEventLog");
            Instance = go.AddComponent<BottomRightEventLogUI>();
        }

        Instance.AddEntry(message, category);
    }

    public static void LogCardDrawn(string deckTitleAndMessage)
    {
        if (string.IsNullOrWhiteSpace(deckTitleAndMessage) || HiddenIn3D) return;

        if (Instance == null)
        {
            var go = new GameObject("BottomRightEventLog");
            Instance = go.AddComponent<BottomRightEventLogUI>();
        }

        Instance.lastCardSignature = deckTitleAndMessage;
        Instance.wasCardOpen = true;
        Instance.AddEntry(deckTitleAndMessage, EventFeedCategory.EventCard);
    }

    public static void LogEvent(string playerName, string eventTitleOrDetail)
    {
        Log($"{playerName} triggered event: {eventTitleOrDetail}", EventFeedCategory.EventCard);
    }

    public static void LogPayment(string payerName, string receiverName, int amountIP, string reason = "")
    {
        string targetPart = string.IsNullOrWhiteSpace(receiverName) ? "Bank / Penalty" : receiverName;
        string reasonPart = string.IsNullOrWhiteSpace(reason) ? "" : $" ({reason})";
        Log($"{payerName} paid {amountIP} IP to {targetPart}{reasonPart}", EventFeedCategory.Payment);
    }

    public static void LogBuyProperty(string buyerName, string tileName, int costIP)
    {
        Log($"{buyerName} bought {tileName} for {costIP} IP", EventFeedCategory.PropertyBuy);
    }

    public static void LogUpgradeProperty(string ownerName, string tileName, int newLevel, int costIP)
    {
        Log($"{ownerName} upgraded {tileName} to Lv.{newLevel} (-{costIP} IP)", EventFeedCategory.PropertyUpgrade);
    }

    public void AddEntry(string message, EventFeedCategory category = EventFeedCategory.General)
    {
        string colored = FormatByCategory(message, category);
        if (showTimestamp)
        {
            colored = $"<color=#7B8794>[{System.DateTime.Now:HH:mm:ss}]</color> {colored}";
        }

        entries.Add(colored);
        while (entries.Count > maxEntries)
        {
            entries.RemoveAt(0);
        }

        RefreshText(autoScrollToBottom: true);
    }

    private string FormatByCategory(string msg, EventFeedCategory category)
    {
        switch (category)
        {
            case EventFeedCategory.EventCard:
                return $"<color=#7CC6FE>[Event]</color> {msg}";
            case EventFeedCategory.Payment:
                return $"<color=#FFB84D>[Pay]</color> {msg}";
            case EventFeedCategory.PropertyBuy:
                return $"<color=#7AE582>[Buy]</color> {msg}";
            case EventFeedCategory.PropertyUpgrade:
                return $"<color=#A8E6CF>[Upgrade]</color> {msg}";
            case EventFeedCategory.TradeAccepted:
                return $"<color=#52D681>[Trade Accepted]</color> {msg}";
            case EventFeedCategory.TradeRejected:
                return $"<color=#FF6B6B>[Trade Rejected]</color> {msg}";
            case EventFeedCategory.TradeInfo:
                return $"<color=#B892FF>[Trade]</color> {msg}";
            default:
                return $"<color=#E2E8F0>[Info]</color> {msg}";
        }
    }

    private void PushEntry(string rawRichText)
    {
        entries.Add(rawRichText);
        while (entries.Count > maxEntries)
        {
            entries.RemoveAt(0);
        }
        RefreshText(autoScrollToBottom: true);
    }

    /// <summary>
    /// Rebuilds the TMP log text, resizes the scroll content, and updates scrollbar sizes.
    /// </summary>
    private void RefreshText(bool autoScrollToBottom)
    {
        if (logText == null) return;

        bool wasNearBottom = scrollRect == null || scrollRect.verticalNormalizedPosition <= 0.08f;

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < entries.Count; i++)
        {
            sb.AppendLine(entries[i]);
        }

        logText.text = sb.ToString();
        logText.fontSize = fontSize;
        logText.textWrappingMode = TextWrappingModes.NoWrap;
        logText.overflowMode = TextOverflowModes.Overflow;

        try
        {
            Canvas.ForceUpdateCanvases();

            Vector2 pref = logText.GetPreferredValues(logText.text, Mathf.Infinity, Mathf.Infinity);
            float contentW = Mathf.Max(200f, pref.x + 20f);
            float contentH = Mathf.Max(80f, pref.y + 14f);

            RectTransform textRt = logText.rectTransform;
            textRt.anchorMin = new Vector2(0f, 1f);
            textRt.anchorMax = new Vector2(0f, 1f);
            textRt.pivot = new Vector2(0f, 1f);
            textRt.anchoredPosition = Vector2.zero;
            textRt.sizeDelta = new Vector2(contentW, contentH);

            logText.ForceMeshUpdate(true, true);

            if (scrollRect != null && scrollRect.content != null)
            {
                RectTransform contentRt = scrollRect.content;
                contentRt.anchorMin = new Vector2(0f, 1f);
                contentRt.anchorMax = new Vector2(0f, 1f);
                contentRt.pivot = new Vector2(0f, 1f);
                contentRt.sizeDelta = new Vector2(contentW, contentH);

                Canvas.ForceUpdateCanvases();

                if (scrollRect.viewport != null)
                {
                    float vpW = Mathf.Max(1f, scrollRect.viewport.rect.width);
                    float vpH = Mathf.Max(1f, scrollRect.viewport.rect.height);

                    if (verticalScrollbar != null)
                        verticalScrollbar.size = Mathf.Clamp01(vpH / contentH);

                    if (horizontalScrollbar != null)
                        horizontalScrollbar.size = Mathf.Clamp01(vpW / contentW);
                }

                if (autoScrollToBottom && wasNearBottom)
                {
                    scrollRect.verticalNormalizedPosition = 0f;
                    scrollRect.horizontalNormalizedPosition = 0f;
                }
            }
        }
        catch
        {
        }
    }

    private Scrollbar CreateVerticalScrollbar(Transform parent)
    {
        GameObject sbGo = new GameObject("VerticalScrollbar");
        sbGo.transform.SetParent(parent, false);

        RectTransform sbRt = sbGo.AddComponent<RectTransform>();
        sbRt.anchorMin = new Vector2(1f, 0f);
        sbRt.anchorMax = new Vector2(1f, 1f);
        sbRt.pivot = new Vector2(1f, 1f);
        sbRt.sizeDelta = new Vector2(15f, -18f);
        sbRt.anchoredPosition = new Vector2(0f, 0f);

        Image sbBg = sbGo.AddComponent<Image>();
        sbBg.color = new Color(0.10f, 0.11f, 0.14f, 0.85f);

        GameObject slideArea = new GameObject("Sliding Area");
        slideArea.transform.SetParent(sbGo.transform, false);
        RectTransform saRt = slideArea.AddComponent<RectTransform>();
        saRt.anchorMin = Vector2.zero;
        saRt.anchorMax = Vector2.one;
        saRt.offsetMin = new Vector2(2f, 2f);
        saRt.offsetMax = new Vector2(-2f, -2f);

        GameObject handleGo = new GameObject("Handle");
        handleGo.transform.SetParent(slideArea.transform, false);
        RectTransform handleRt = handleGo.AddComponent<RectTransform>();
        handleRt.sizeDelta = Vector2.zero;

        Image handleImg = handleGo.AddComponent<Image>();
        handleImg.color = new Color(0.75f, 0.82f, 0.92f, 0.95f);

        Scrollbar sb = sbGo.AddComponent<Scrollbar>();
        sb.handleRect = handleRt;
        sb.targetGraphic = handleImg;
        sb.direction = Scrollbar.Direction.BottomToTop;

        return sb;
    }

    private Scrollbar CreateHorizontalScrollbar(Transform parent)
    {
        GameObject sbGo = new GameObject("HorizontalScrollbar");
        sbGo.transform.SetParent(parent, false);

        RectTransform sbRt = sbGo.AddComponent<RectTransform>();
        sbRt.anchorMin = new Vector2(0f, 0f);
        sbRt.anchorMax = new Vector2(1f, 0f);
        sbRt.pivot = new Vector2(0f, 0f);
        sbRt.sizeDelta = new Vector2(-18f, 14f);
        sbRt.anchoredPosition = new Vector2(0f, 0f);

        Image sbBg = sbGo.AddComponent<Image>();
        sbBg.color = new Color(0.10f, 0.11f, 0.14f, 0.85f);

        GameObject slideArea = new GameObject("Sliding Area");
        slideArea.transform.SetParent(sbGo.transform, false);
        RectTransform saRt = slideArea.AddComponent<RectTransform>();
        saRt.anchorMin = Vector2.zero;
        saRt.anchorMax = Vector2.one;
        saRt.offsetMin = new Vector2(2f, 2f);
        saRt.offsetMax = new Vector2(-2f, -2f);

        GameObject handleGo = new GameObject("Handle");
        handleGo.transform.SetParent(slideArea.transform, false);
        RectTransform handleRt = handleGo.AddComponent<RectTransform>();
        handleRt.sizeDelta = Vector2.zero;

        Image handleImg = handleGo.AddComponent<Image>();
        handleImg.color = new Color(0.75f, 0.82f, 0.92f, 0.95f);

        Scrollbar sb = sbGo.AddComponent<Scrollbar>();
        sb.handleRect = handleRt;
        sb.targetGraphic = handleImg;
        sb.direction = Scrollbar.Direction.LeftToRight;

        return sb;
    }

    /// <summary>
    /// Creates a default bottom-right log panel with horizontal and vertical scrollbars when none are bound.
    /// </summary>
    private void BuildDefaultBottomRightUI()
    {
        Canvas canvas = Object.FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            GameObject canvasGo = new GameObject("EventFeedCanvas");
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
        }

        GameObject boxGo = new GameObject("BottomRightEventPanel");
        boxGo.transform.SetParent(canvas.transform, false);

        panelRoot = boxGo.AddComponent<RectTransform>();
        panelRoot.anchorMin = new Vector2(1f, 0f);
        panelRoot.anchorMax = new Vector2(1f, 0f);
        panelRoot.pivot = new Vector2(1f, 0f);
        panelRoot.anchoredPosition = new Vector2(-bottomRightMargin.x, bottomRightMargin.y);
        panelRoot.sizeDelta = panelSize;

        Image bg = boxGo.AddComponent<Image>();
        bg.color = panelBackgroundColor;
        bg.raycastTarget = true;

        GameObject scrollGo = new GameObject("InformationScroller");
        scrollGo.transform.SetParent(boxGo.transform, false);
        RectTransform scrollRt = scrollGo.AddComponent<RectTransform>();
        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = new Vector2(10f, 10f);
        scrollRt.offsetMax = new Vector2(-10f, -10f);

        Image scrollImg = scrollGo.AddComponent<Image>();
        scrollImg.color = new Color(1f, 1f, 1f, 0.005f);
        scrollImg.raycastTarget = true;

        scrollRect = scrollGo.AddComponent<ScrollRect>();
        scrollRect.horizontal = true;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = scrollSensitivity;

        GameObject viewportGo = new GameObject("Viewport");
        viewportGo.transform.SetParent(scrollGo.transform, false);
        RectTransform vpRt = viewportGo.AddComponent<RectTransform>();
        vpRt.anchorMin = Vector2.zero;
        vpRt.anchorMax = Vector2.one;
        vpRt.offsetMin = new Vector2(0f, 18f);
        vpRt.offsetMax = new Vector2(-18f, 0f);

        Image vpImg = viewportGo.AddComponent<Image>();
        vpImg.color = new Color(1f, 1f, 1f, 0.01f);
        vpImg.raycastTarget = true;

        Mask mask = viewportGo.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        scrollRect.viewport = vpRt;

        GameObject contentGo = new GameObject("Content");
        contentGo.transform.SetParent(viewportGo.transform, false);
        RectTransform contentRt = contentGo.AddComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(0f, 1f);
        contentRt.pivot = new Vector2(0f, 1f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = new Vector2(360f, 120f);

        scrollRect.content = contentRt;

        GameObject textGo = new GameObject("LogText");
        textGo.transform.SetParent(contentGo.transform, false);
        RectTransform textRt = textGo.AddComponent<RectTransform>();
        textRt.anchorMin = new Vector2(0f, 1f);
        textRt.anchorMax = new Vector2(0f, 1f);
        textRt.pivot = new Vector2(0f, 1f);
        textRt.anchoredPosition = Vector2.zero;
        textRt.sizeDelta = new Vector2(360f, 120f);

        TextMeshProUGUI tmp = textGo.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
        logText = tmp;

        verticalScrollbar = CreateVerticalScrollbar(scrollGo.transform);
        horizontalScrollbar = CreateHorizontalScrollbar(scrollGo.transform);

        EnsureScrollableSetup();
        AttachHoverScroller(boxGo);
    }
}