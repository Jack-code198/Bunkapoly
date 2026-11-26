using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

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

public class BottomRightEventLogUI : MonoBehaviour
{
    public static BottomRightEventLogUI Instance { get; private set; }

    [Header("可选：绑定已有 UI 控件（留空则自动在右下角生成）")]
    public RectTransform panelRoot;
    public TMP_Text logText;
    public ScrollRect scrollRect;

    [Header("显示设置")]
    [Min(5)]
    public int maxEntries = 25;
    public bool showTimestamp = false;
    public float fontSize = 20f;
    public Color panelBackgroundColor = new Color(0x26 / 255f, 0x26 / 255f, 0x26 / 255f, 0.9f);
    public Vector2 panelSize = new Vector2(440f, 240f);
    public Vector2 bottomRightMargin = new Vector2(20f, 70f);

    private readonly List<string> entries = new List<string>();
    private bool subscribedTradeManager = false;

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
            ApplyPanelVisualSettings();
        }
    }

    private void OnEnable()
    {
        TrySubscribeTradeEvents();
    }

    private void Start()
    {
        TrySubscribeTradeEvents();
        PushEntry("<color=#9AA5B1>[System] Activity feed ready.</color>");
    }

    private void Update()
    {
        if (!subscribedTradeManager && TradeManager.Instance != null)
        {
            TrySubscribeTradeEvents();
        }
    }

    private void OnDisable()
    {
        UnsubscribeTradeEvents();
    }

    private void ApplyPanelVisualSettings()
    {
        if (panelRoot != null)
        {
            Image bg = panelRoot.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = panelBackgroundColor;
            }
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

    private void HandleTradeStatus(string message, bool accepted)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        Log(message, accepted ? EventFeedCategory.TradeAccepted : EventFeedCategory.TradeRejected);
    }

    public static void Log(string message, EventFeedCategory category = EventFeedCategory.General)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        if (Instance == null)
        {
            var go = new GameObject("BottomRightEventLog");
            Instance = go.AddComponent<BottomRightEventLogUI>();
        }

        Instance.AddEntry(message, category);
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

        RefreshText();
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
        RefreshText();
    }

    private void RefreshText()
    {
        if (logText == null) return;

        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < entries.Count; i++)
        {
            sb.AppendLine(entries[i]);
        }

        logText.text = sb.ToString();
        logText.fontSize = fontSize;
        Canvas.ForceUpdateCanvases();

        if (scrollRect != null)
        {
            scrollRect.verticalNormalizedPosition = 0f;
        }
    }

    private void BuildDefaultBottomRightUI()
    {
        Canvas canvas = Object.FindFirstObjectByType<Canvas>();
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
        bg.raycastTarget = false;

        GameObject scrollGo = new GameObject("ScrollView");
        scrollGo.transform.SetParent(boxGo.transform, false);
        RectTransform scrollRt = scrollGo.AddComponent<RectTransform>();
        scrollRt.anchorMin = Vector2.zero;
        scrollRt.anchorMax = Vector2.one;
        scrollRt.offsetMin = new Vector2(12f, 12f);
        scrollRt.offsetMax = new Vector2(-12f, -12f);

        scrollRect = scrollGo.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;

        GameObject viewportGo = new GameObject("Viewport");
        viewportGo.transform.SetParent(scrollGo.transform, false);
        RectTransform vpRt = viewportGo.AddComponent<RectTransform>();
        vpRt.anchorMin = Vector2.zero;
        vpRt.anchorMax = Vector2.one;
        vpRt.sizeDelta = Vector2.zero;

        Image vpImg = viewportGo.AddComponent<Image>();
        vpImg.color = new Color(1f, 1f, 1f, 0.01f);
        vpImg.raycastTarget = false;

        Mask mask = viewportGo.AddComponent<Mask>();
        mask.showMaskGraphic = false;
        scrollRect.viewport = vpRt;

        GameObject contentGo = new GameObject("Content");
        contentGo.transform.SetParent(viewportGo.transform, false);
        RectTransform contentRt = contentGo.AddComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot = new Vector2(0.5f, 1f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = new Vector2(0f, 0f);

        ContentSizeFitter fitter = contentGo.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.content = contentRt;

        GameObject textGo = new GameObject("LogText");
        textGo.transform.SetParent(contentGo.transform, false);
        RectTransform textRt = textGo.AddComponent<RectTransform>();
        textRt.anchorMin = new Vector2(0f, 1f);
        textRt.anchorMax = new Vector2(1f, 1f);
        textRt.pivot = new Vector2(0.5f, 1f);
        textRt.sizeDelta = new Vector2(0f, 0f);

        TextMeshProUGUI tmp = textGo.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.raycastTarget = false;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        logText = tmp;
    }
}