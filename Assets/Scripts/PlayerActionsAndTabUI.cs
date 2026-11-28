using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

public class PlayerActionsAndTabUI : MonoBehaviour
{
    public static PlayerActionsAndTabUI Instance { get; private set; }

    [Header("Buy Panel")]
    public GameObject buyPanel;

    [Header("Tab Overview Panel")]
    public GameObject tabPanel;
    public TextMeshProUGUI objectiveText;

    [TextArea(3, 6)]
    public string objectiveSummary =
        "WIN: 4,000 IP | 2 Full Districts | 4 Lv.3 Buildings\n" +
        "LOSE: 0 IP (Bankrupt) or Surrender";

    [Header("Win / Lose Conditions Targets")]
    public int targetWinIP = 4000;
    public int targetWinDistricts = 2;
    public int targetWinMaxLevelBuildings = 4;
    public int loseAtOrBelowIP = 0;

    [Header("End Game Card Popup")]
    public GameObject endCardPanel;
    public Image endCardFrame;
    public Image endCardInner;
    public TextMeshProUGUI endCardBadgeText;
    public TextMeshProUGUI endCardTitleText;
    public TextMeshProUGUI endCardReasonText;
    public TextMeshProUGUI endCardStatsText;
    public Button endCardRestartButton;
    public float endCardPopDuration = 0.28f;

    [Header("My Properties Panel")]
    public Button propertiesButton;
    public GameObject myPropertiesPanel;
    public TextMeshProUGUI myPropertiesText;

    [Header("Simple Trade Panel")]
    public Button tradeButton;
    public GameObject selectTradePlayerPanel;
    public GameObject tradePanel;
    public TMP_Dropdown targetPlayerDropdown;
    public TMP_Dropdown myBuildingDropdown;
    public TMP_Dropdown targetBuildingDropdown;
    public TMP_InputField ipOfferInput;
    public Button confirmTradeButton;
    public TextMeshProUGUI tradeStatusText;

    [Header("Pending Trades Button & Panel")]
    public Button pendingTradesButton;
    public GameObject pendingTradesPanel;
    public Transform pendingTradesListContainer;
    public TextMeshProUGUI pendingTradesEmptyText;
    public Button closePendingTradesButton;
    public Button backToTradeButton;

    private PlayerController currentPlayer;
    private readonly List<PlayerController> otherPlayers = new List<PlayerController>();
    private readonly List<TileData> myOwnedBuildings = new List<TileData>();
    private readonly List<TileData> targetOwnedBuildings = new List<TileData>();

    private readonly List<PendingTradeEntry> fallbackPendingTrades = new List<PendingTradeEntry>();

    private bool gameEnded = false;
    private Coroutine cardPopRoutine;

    [Serializable]
    public class PendingTradeEntry
    {
        public string fromPlayer = "Player 2";
        public string toPlayer = "Me";
        public int giveIP = 150;
        public int wantIP = 100;
        public string giveBuilding = "";
        public string wantBuilding = "District 11 [District_3]";
        public object visualSource;
        public object rawTradeObject;

        public string FormatSummary()
        {
            string givePart = $"{giveIP} IP";
            if (!string.IsNullOrWhiteSpace(giveBuilding))
                givePart += $" + [{giveBuilding}]";

            string wantPart = $"{wantIP} IP";
            if (!string.IsNullOrWhiteSpace(wantBuilding))
                wantPart += $" + [{wantBuilding}]";

            string sender = string.IsNullOrWhiteSpace(fromPlayer) ? "Player" : fromPlayer;
            return $"[Pending] {sender}: Gives {givePart} / Wants {wantPart}";
        }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (tabPanel != null && objectiveText == null)
        {
            objectiveText = tabPanel.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (buyPanel != null) buyPanel.SetActive(false);
        if (tabPanel != null) tabPanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (tradePanel != null) tradePanel.SetActive(false);
        if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);
        if (endCardPanel != null) endCardPanel.SetActive(false);

        AutoFindSelectTradePlayerPanelIfMissing();
        EnsurePendingTradesButtonAbovePlayer1();

        if (propertiesButton != null)
        {
            propertiesButton.onClick.RemoveAllListeners();
            propertiesButton.onClick.AddListener(ToggleMyPropertiesPanel);
        }

        if (tradeButton != null)
        {
            tradeButton.onClick.RemoveAllListeners();
            tradeButton.onClick.AddListener(ToggleTradePanel);
        }

        if (pendingTradesButton != null)
        {
            pendingTradesButton.onClick.RemoveAllListeners();
            pendingTradesButton.onClick.AddListener(TogglePendingTradesPanel);
        }

        if (closePendingTradesButton != null)
        {
            closePendingTradesButton.onClick.RemoveAllListeners();
            closePendingTradesButton.onClick.AddListener(HidePendingTradesPanel);
        }

        if (backToTradeButton != null)
        {
            backToTradeButton.onClick.RemoveAllListeners();
            backToTradeButton.onClick.AddListener(BackToTradeFromPending);
        }

        if (targetPlayerDropdown != null)
        {
            targetPlayerDropdown.onValueChanged.RemoveAllListeners();
            targetPlayerDropdown.onValueChanged.AddListener(_ => RebuildTradeBuildingDropdowns());
        }

        if (confirmTradeButton != null)
        {
            confirmTradeButton.onClick.RemoveAllListeners();
            confirmTradeButton.onClick.AddListener(ExecuteTrade);
        }

        if (endCardRestartButton != null)
        {
            endCardRestartButton.onClick.RemoveAllListeners();
            endCardRestartButton.onClick.AddListener(RestartMatch);
        }

        RefreshTabPanel();
        RefreshPendingTradesButtonLabel();
    }

    private void AutoFindSelectTradePlayerPanelIfMissing()
    {
        if (selectTradePlayerPanel != null) return;

        Transform[] allTransforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Transform t in allTransforms)
        {
            if (t != null && t.name.IndexOf("SelectTradePlayer", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                selectTradePlayerPanel = t.gameObject;
                return;
            }
        }
    }

    private Button FindPlayer1SelectButton()
    {
        Button[] allButtons = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Button btn in allButtons)
        {
            if (btn == null || btn == pendingTradesButton) continue;
            if (btn.name.IndexOf("Player1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                btn.name.IndexOf("Player 1", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return btn;
            }

            TextMeshProUGUI tmp = btn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null && string.Equals(tmp.text.Trim(), "Player 1", StringComparison.OrdinalIgnoreCase))
            {
                return btn;
            }
        }
        return null;
    }

    public void EnsurePendingTradesButtonAbovePlayer1()
    {
        AutoFindSelectTradePlayerPanelIfMissing();
        Button p1Btn = FindPlayer1SelectButton();
        Transform panelParent = selectTradePlayerPanel != null
            ? selectTradePlayerPanel.transform
            : (p1Btn != null && p1Btn.transform.parent != null ? p1Btn.transform.parent.parent ?? p1Btn.transform.parent : transform);

        if (pendingTradesButton == null)
        {
            if (panelParent == null) return;

            GameObject btnGo = new GameObject("Btn_PendingTrades");
            btnGo.transform.SetParent(panelParent, false);

            Image img = btnGo.AddComponent<Image>();
            img.color = new Color(0.22f, 0.42f, 0.72f, 1f);

            pendingTradesButton = btnGo.AddComponent<Button>();
            pendingTradesButton.targetGraphic = img;

            GameObject txtGo = new GameObject("Text");
            txtGo.transform.SetParent(btnGo.transform, false);
            RectTransform txtRt = txtGo.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.sizeDelta = Vector2.zero;

            TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
            tmp.text = "Pending Trades";
            tmp.fontSize = 16f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
        }

        if (pendingTradesButton != null && panelParent != null)
        {
            if (pendingTradesButton.transform.parent != panelParent)
            {
                pendingTradesButton.transform.SetParent(panelParent, false);
            }

            LayoutElement selfLe = pendingTradesButton.GetComponent<LayoutElement>();
            if (selfLe != null) selfLe.ignoreLayout = true;

            RectTransform ptRt = pendingTradesButton.GetComponent<RectTransform>();
            if (ptRt != null)
            {
                if (p1Btn != null)
                {
                    RectTransform p1Rt = p1Btn.GetComponent<RectTransform>();
                    Vector3 p1WorldCenter = p1Rt.TransformPoint(p1Rt.rect.center);
                    Vector2 localInPanel;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(
                        panelParent as RectTransform,
                        RectTransformUtility.WorldToScreenPoint(null, p1WorldCenter),
                        null,
                        out localInPanel
                    );

                    float btnW = Mathf.Max(140f, p1Rt.rect.width);
                    float btnH = Mathf.Max(34f, p1Rt.rect.height);
                    ptRt.anchorMin = new Vector2(0.5f, 0.5f);
                    ptRt.anchorMax = new Vector2(0.5f, 0.5f);
                    ptRt.pivot = new Vector2(0.5f, 0.5f);
                    ptRt.sizeDelta = new Vector2(btnW, btnH);
                    ptRt.anchoredPosition = new Vector2(localInPanel.x, localInPanel.y + p1Rt.rect.height * 0.5f + btnH * 0.5f + 18f);
                }
                else
                {
                    ptRt.anchorMin = new Vector2(0.5f, 0.5f);
                    ptRt.anchorMax = new Vector2(0.5f, 0.5f);
                    ptRt.pivot = new Vector2(0.5f, 0.5f);
                    ptRt.sizeDelta = new Vector2(180f, 38f);
                    ptRt.anchoredPosition = new Vector2(0f, 125f);
                }
            }

            pendingTradesButton.transform.SetAsLastSibling();
        }
    }

    private void Update()
    {
        if (gameEnded) return;

        Keyboard kb = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
        if (kb != null && kb.tabKey.wasPressedThisFrame)
        {
            ToggleTabPanel();
        }

        if (tradePanel != null && tradePanel.activeSelf &&
            pendingTradesPanel != null && pendingTradesPanel.activeSelf)
        {
            pendingTradesPanel.SetActive(false);
        }

        CheckGameWinLoseConditions();
    }

    public void TogglePendingTradesPanel()
    {
        if (pendingTradesPanel == null)
        {
            BuildDefaultPendingTradesUI();
        }

        if (pendingTradesPanel == null) return;

        bool next = !pendingTradesPanel.activeSelf;

        if (next)
        {
            if (tradePanel != null) tradePanel.SetActive(false);
            if (selectTradePlayerPanel != null) selectTradePlayerPanel.SetActive(false);
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (buyPanel != null) buyPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);

            pendingTradesPanel.SetActive(true);
            pendingTradesPanel.transform.SetAsLastSibling();
            RefreshPendingTradesList();
        }
        else
        {
            pendingTradesPanel.SetActive(false);
        }

        RefreshPendingTradesButtonLabel();
    }

    public void HidePendingTradesPanel()
    {
        if (pendingTradesPanel != null)
        {
            pendingTradesPanel.SetActive(false);
        }
        RefreshPendingTradesButtonLabel();
    }

    /// <summary>
    /// 从 Pending Trades 返回到 SelectTradePlayerPanel（有 Pending Trades 和 Player 1/2/3 的那张界面）
    /// </summary>
    public void BackToTradeFromPending()
    {
        HidePendingTradesPanel();
        AutoFindSelectTradePlayerPanelIfMissing();

        if (tradePanel != null) tradePanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (buyPanel != null) buyPanel.SetActive(false);
        if (tabPanel != null) tabPanel.SetActive(false);

        if (selectTradePlayerPanel != null)
        {
            selectTradePlayerPanel.SetActive(true);
            selectTradePlayerPanel.transform.SetAsLastSibling();
            EnsurePendingTradesButtonAbovePlayer1();
        }
    }

    public void AddPendingTradeRequest(PendingTradeEntry entry)
    {
        if (entry == null) return;
        fallbackPendingTrades.Add(entry);
        RefreshPendingTradesButtonLabel();
        if (pendingTradesPanel != null && pendingTradesPanel.activeSelf)
        {
            RefreshPendingTradesList();
        }
    }

    public void RefreshPendingTradesButtonLabel()
    {
        if (pendingTradesButton == null) return;
        int count = GetPendingTradesSnapshot().Count;
        TextMeshProUGUI tmp = pendingTradesButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (tmp != null)
        {
            tmp.text = count > 0 ? $"Pending Trades ({count})" : "Pending Trades";
        }
    }

    private List<PendingTradeEntry> GetPendingTradesSnapshot()
    {
        List<PendingTradeEntry> list = new List<PendingTradeEntry>();

        if (TradeManager.Instance != null)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;
            Type tmType = TradeManager.Instance.GetType();
            string[] candidateMembers = { "pendingTrades", "pendingTradeRequests", "activeTrades", "tradeRequests", "pendingList" };

            foreach (string memberName in candidateMembers)
            {
                object rawCollection = null;
                FieldInfo f = tmType.GetField(memberName, flags);
                if (f != null) rawCollection = f.GetValue(TradeManager.Instance);
                else
                {
                    PropertyInfo p = tmType.GetProperty(memberName, flags);
                    if (p != null && p.CanRead) rawCollection = p.GetValue(TradeManager.Instance);
                }

                if (rawCollection is IEnumerable enumerable)
                {
                    foreach (object item in enumerable)
                    {
                        if (item == null) continue;
                        list.Add(ConvertObjectToPendingEntry(item));
                    }
                    return list;
                }
            }
        }

        list.AddRange(fallbackPendingTrades);
        return list;
    }

    private PendingTradeEntry ConvertObjectToPendingEntry(object item)
    {
        PendingTradeEntry entry = new PendingTradeEntry { rawTradeObject = item, visualSource = item };
        if (item is PendingTradeEntry direct) return direct;

        Type t = item.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;

        entry.fromPlayer = ReadString(item, t, flags, "fromPlayer", "initiatorName", "senderName", "proposerName", "from");
        entry.toPlayer = ReadString(item, t, flags, "toPlayer", "targetName", "receiverName", "to");
        entry.giveIP = ReadInt(item, t, flags, "giveIP", "offeredIP", "offerIP", "fromIP", "ipOffer");
        entry.wantIP = ReadInt(item, t, flags, "wantIP", "requestedIP", "requestIP", "toIP", "ipRequest");
        entry.giveBuilding = ReadBuildingName(item, t, flags, "giveTile", "giveBuilding", "offeredTile", "offeredBuilding", "fromTile");
        entry.wantBuilding = ReadBuildingName(item, t, flags, "wantTile", "wantBuilding", "requestedTile", "requestedBuilding", "toTile");

        object tileObj = ReadObject(item, t, flags, "wantTile", "giveTile", "offeredTile", "requestedTile", "tile", "targetTile");
        if (tileObj != null) entry.visualSource = tileObj;

        if (string.IsNullOrWhiteSpace(entry.fromPlayer)) entry.fromPlayer = "Player 2";
        return entry;
    }

    private static object ReadObject(object obj, Type t, BindingFlags flags, params string[] names)
    {
        foreach (string n in names)
        {
            FieldInfo f = t.GetField(n, flags);
            if (f != null)
            {
                object v = f.GetValue(obj);
                if (v != null) return v;
            }
            PropertyInfo p = t.GetProperty(n, flags);
            if (p != null && p.CanRead)
            {
                object v = p.GetValue(obj);
                if (v != null) return v;
            }
        }
        return null;
    }

    private static string ReadString(object obj, Type t, BindingFlags flags, params string[] names)
    {
        foreach (string n in names)
        {
            FieldInfo f = t.GetField(n, flags);
            if (f != null)
            {
                object v = f.GetValue(obj);
                if (v is PlayerController pc) return string.IsNullOrWhiteSpace(pc.playerName) ? pc.name : pc.playerName;
                if (v != null) return v.ToString();
            }
            PropertyInfo p = t.GetProperty(n, flags);
            if (p != null && p.CanRead)
            {
                object v = p.GetValue(obj);
                if (v is PlayerController pc) return string.IsNullOrWhiteSpace(pc.playerName) ? pc.name : pc.playerName;
                if (v != null) return v.ToString();
            }
        }
        return "";
    }

    private static int ReadInt(object obj, Type t, BindingFlags flags, params string[] names)
    {
        foreach (string n in names)
        {
            FieldInfo f = t.GetField(n, flags);
            if (f != null && (f.FieldType == typeof(int) || f.FieldType == typeof(float) || f.FieldType == typeof(long)))
                return Convert.ToInt32(f.GetValue(obj));

            PropertyInfo p = t.GetProperty(n, flags);
            if (p != null && p.CanRead && (p.PropertyType == typeof(int) || p.PropertyType == typeof(float) || p.PropertyType == typeof(long)))
                return Convert.ToInt32(p.GetValue(obj));
        }
        return 0;
    }

    private static string ReadBuildingName(object obj, Type t, BindingFlags flags, params string[] names)
    {
        foreach (string n in names)
        {
            object v = null;
            FieldInfo f = t.GetField(n, flags);
            if (f != null) v = f.GetValue(obj);
            else
            {
                PropertyInfo p = t.GetProperty(n, flags);
                if (p != null && p.CanRead) v = p.GetValue(obj);
            }

            if (v is TileData tile)
            {
                string bName = string.IsNullOrWhiteSpace(tile.tileName) ? $"District {tile.districtID}" : tile.tileName;
                string dKey = tile.GetDistrictKey();
                return string.IsNullOrWhiteSpace(dKey) ? bName : $"{bName} [{dKey}]";
            }
            if (v != null && !string.IsNullOrWhiteSpace(v.ToString()))
            {
                return v.ToString();
            }
        }
        return "";
    }

    public void RefreshPendingTradesList()
    {
        if (pendingTradesPanel == null)
        {
            BuildDefaultPendingTradesUI();
        }
        if (pendingTradesListContainer == null) return;

        for (int i = pendingTradesListContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(pendingTradesListContainer.GetChild(i).gameObject);
        }

        List<PendingTradeEntry> entries = GetPendingTradesSnapshot();

        if (pendingTradesEmptyText != null)
        {
            pendingTradesEmptyText.gameObject.SetActive(entries.Count == 0);
        }

        foreach (PendingTradeEntry entry in entries)
        {
            CreatePendingTradeRow(entry);
        }

        Canvas.ForceUpdateCanvases();
        LayoutRebuilder.ForceRebuildLayoutImmediate(pendingTradesListContainer as RectTransform);
        if (pendingTradesListContainer.parent is RectTransform viewportRt)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(viewportRt);
        }

        RefreshPendingTradesButtonLabel();
    }

    private void CreatePendingTradeRow(PendingTradeEntry entry)
    {
        GameObject rowGo = new GameObject("PendingTradeRow");
        rowGo.transform.SetParent(pendingTradesListContainer, false);

        RectTransform rowRt = rowGo.AddComponent<RectTransform>();
        rowRt.sizeDelta = new Vector2(0f, 58f);

        HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 8f;
        hlg.padding = new RectOffset(8, 8, 6, 6);
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = true;

        LayoutElement rowLe = rowGo.AddComponent<LayoutElement>();
        rowLe.preferredHeight = 58f;
        rowLe.flexibleWidth = 1f;

        GameObject textBoxGo = new GameObject("RequestSummaryBg");
        textBoxGo.transform.SetParent(rowGo.transform, false);
        Image textBoxImg = textBoxGo.AddComponent<Image>();
        textBoxImg.color = new Color(0.24f, 0.44f, 0.72f, 0.95f);

        LayoutElement textLe = textBoxGo.AddComponent<LayoutElement>();
        textLe.flexibleWidth = 1f;
        textLe.preferredHeight = 46f;

        HorizontalLayoutGroup innerHlg = textBoxGo.AddComponent<HorizontalLayoutGroup>();
        innerHlg.spacing = 8f;
        innerHlg.padding = new RectOffset(6, 8, 4, 4);
        innerHlg.childAlignment = TextAnchor.MiddleLeft;
        innerHlg.childControlWidth = false;
        innerHlg.childControlHeight = true;
        innerHlg.childForceExpandWidth = false;
        innerHlg.childForceExpandHeight = true;

        GameObject iconGo = new GameObject("MaterialPreview");
        iconGo.transform.SetParent(textBoxGo.transform, false);
        LayoutElement iconLe = iconGo.AddComponent<LayoutElement>();
        iconLe.preferredWidth = 38f;
        iconLe.preferredHeight = 38f;
        ApplyVisualPreview(iconGo, entry.visualSource ?? (object)entry.rawTradeObject);

        GameObject labelGo = new GameObject("SummaryLabel");
        labelGo.transform.SetParent(textBoxGo.transform, false);
        LayoutElement labelLe = labelGo.AddComponent<LayoutElement>();
        labelLe.flexibleWidth = 1f;

        TextMeshProUGUI tmp = labelGo.AddComponent<TextMeshProUGUI>();
        tmp.text = entry.FormatSummary();
        tmp.fontSize = 16f;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.textWrappingMode = TextWrappingModes.Normal;

        Button delBtn = CreateSmallActionButton(rowGo.transform, "Delete", new Color(0.68f, 0.16f, 0.20f, 1f), 78f, () =>
        {
            RemovePendingTrade(entry);
        });
        delBtn.name = "DeleteBtn";
    }

    private void ApplyVisualPreview(GameObject iconParent, object sourceObj)
    {
        if (iconParent == null) return;

        Sprite foundSprite = null;
        Texture foundTex = null;
        Color fallbackColor = new Color(0.35f, 0.42f, 0.54f, 1f);

        if (sourceObj != null)
        {
            if (sourceObj is Sprite sp)
            {
                foundSprite = sp;
            }
            else if (sourceObj is Texture tex)
            {
                foundTex = tex;
            }
            else if (sourceObj is Material mat)
            {
                foundTex = mat.mainTexture;
                if (mat.HasProperty("_Color")) fallbackColor = mat.color;
            }
            else if (sourceObj is TileData tile)
            {
                foundSprite = ExtractSpriteFromObject(tile);
                foundTex = ExtractTextureFromObject(tile);
                Renderer r = tile.GetComponentInChildren<Renderer>();
                if (r != null && r.sharedMaterial != null)
                {
                    foundTex = foundTex ?? r.sharedMaterial.mainTexture;
                    if (foundTex == null && r.sharedMaterial.HasProperty("_Color"))
                        fallbackColor = r.sharedMaterial.color;
                }
            }
            else
            {
                foundSprite = ExtractSpriteFromObject(sourceObj);
                foundTex = ExtractTextureFromObject(sourceObj);
            }
        }

        Image img = iconParent.GetComponent<Image>();
        RawImage rawImg = iconParent.GetComponent<RawImage>();

        if (foundSprite != null)
        {
            if (img == null) img = iconParent.AddComponent<Image>();
            img.sprite = foundSprite;
            img.color = Color.white;
            img.preserveAspect = true;
            img.enabled = true;
            if (rawImg != null) rawImg.enabled = false;
            return;
        }

        if (foundTex != null)
        {
            if (rawImg == null) rawImg = iconParent.AddComponent<RawImage>();
            rawImg.texture = foundTex;
            rawImg.color = Color.white;
            rawImg.enabled = true;
            if (img != null) img.enabled = false;
            return;
        }

        if (img == null) img = iconParent.AddComponent<Image>();
        img.sprite = null;
        img.color = fallbackColor;
        img.enabled = true;
        if (rawImg != null) rawImg.enabled = false;
    }

    private static Sprite ExtractSpriteFromObject(object obj)
    {
        if (obj == null) return null;
        Type t = obj.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;
        string[] names = { "sprite", "icon", "artwork", "cardArtwork", "thumbnail", "previewSprite", "buildingSprite" };

        foreach (string n in names)
        {
            FieldInfo f = t.GetField(n, flags);
            if (f != null && f.GetValue(obj) is Sprite s && s != null) return s;

            PropertyInfo p = t.GetProperty(n, flags);
            if (p != null && p.CanRead && p.GetValue(obj) is Sprite sp && sp != null) return sp;
        }
        return null;
    }

    private static Texture ExtractTextureFromObject(object obj)
    {
        if (obj == null) return null;
        Type t = obj.GetType();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;
        string[] names = { "texture", "mainTexture", "previewTexture", "renderTexture", "material" };

        foreach (string n in names)
        {
            object val = null;
            FieldInfo f = t.GetField(n, flags);
            if (f != null) val = f.GetValue(obj);
            else
            {
                PropertyInfo p = t.GetProperty(n, flags);
                if (p != null && p.CanRead) val = p.GetValue(obj);
            }

            if (val is Texture tex && tex != null) return tex;
            if (val is Material mat && mat != null && mat.mainTexture != null) return mat.mainTexture;
        }
        return null;
    }

    private Button CreateSmallActionButton(Transform parent, string text, Color bgColor, float width, UnityEngine.Events.UnityAction onClick)
    {
        GameObject btnGo = new GameObject("Btn_" + text);
        btnGo.transform.SetParent(parent, false);

        Image img = btnGo.AddComponent<Image>();
        img.color = bgColor;

        LayoutElement le = btnGo.AddComponent<LayoutElement>();
        le.preferredWidth = width;
        le.preferredHeight = 46f;
        le.flexibleWidth = 0f;

        Button btn = btnGo.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        GameObject txtGo = new GameObject("Text");
        txtGo.transform.SetParent(btnGo.transform, false);
        RectTransform txtRt = txtGo.AddComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero;
        txtRt.anchorMax = Vector2.one;
        txtRt.sizeDelta = Vector2.zero;

        TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = 16f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.Center;

        return btn;
    }

    private void RemovePendingTrade(PendingTradeEntry entry)
    {
        if (entry == null) return;

        if (TradeManager.Instance != null && entry.rawTradeObject != null)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.IgnoreCase;
            Type tmType = TradeManager.Instance.GetType();
            string[] candidateLists = { "pendingTrades", "pendingTradeRequests", "activeTrades", "tradeRequests", "pendingList" };

            foreach (string listName in candidateLists)
            {
                FieldInfo f = tmType.GetField(listName, flags);
                if (f != null && f.GetValue(TradeManager.Instance) is IList list && list.Contains(entry.rawTradeObject))
                {
                    list.Remove(entry.rawTradeObject);
                    break;
                }
            }
        }

        fallbackPendingTrades.Remove(entry);
        RefreshPendingTradesList();
    }

    private void BuildDefaultPendingTradesUI()
    {
        Canvas canvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            GameObject canvasGo = new GameObject("PendingTradesCanvas");
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
        }

        pendingTradesPanel = new GameObject("PendingTradesPanel");
        pendingTradesPanel.transform.SetParent(canvas.transform, false);

        RectTransform rt = pendingTradesPanel.AddComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, 30f);
        rt.sizeDelta = new Vector2(560f, 430f);

        Image bg = pendingTradesPanel.AddComponent<Image>();
        bg.color = new Color(0.14f, 0.18f, 0.25f, 0.96f);

        VerticalLayoutGroup vlg = pendingTradesPanel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(12, 12, 10, 10);
        vlg.spacing = 8f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        GameObject headerGo = new GameObject("HeaderRow");
        headerGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement headerLe = headerGo.AddComponent<LayoutElement>();
        headerLe.preferredHeight = 34f;
        headerLe.flexibleHeight = 0f;

        TextMeshProUGUI titleTmp = headerGo.AddComponent<TextMeshProUGUI>();
        titleTmp.text = "Pending Trades";
        titleTmp.fontSize = 20f;
        titleTmp.fontStyle = FontStyles.Bold;
        titleTmp.color = Color.white;
        titleTmp.alignment = TextAlignmentOptions.Center;

        GameObject scrollGo = new GameObject("PendingTradesScrollView");
        scrollGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement scrollLe = scrollGo.AddComponent<LayoutElement>();
        scrollLe.flexibleWidth = 1f;
        scrollLe.flexibleHeight = 1f;
        scrollLe.minHeight = 250f;

        Image scrollBg = scrollGo.AddComponent<Image>();
        scrollBg.color = new Color(0.09f, 0.12f, 0.18f, 0.85f);
        scrollGo.AddComponent<RectMask2D>();

        GameObject contentGo = new GameObject("PendingTradesList");
        contentGo.transform.SetParent(scrollGo.transform, false);
        RectTransform contentRt = contentGo.AddComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot = new Vector2(0.5f, 1f);
        contentRt.anchoredPosition = Vector2.zero;
        contentRt.sizeDelta = new Vector2(0f, 0f);

        VerticalLayoutGroup listVlg = contentGo.AddComponent<VerticalLayoutGroup>();
        listVlg.padding = new RectOffset(6, 6, 6, 6);
        listVlg.spacing = 6f;
        listVlg.childControlWidth = true;
        listVlg.childControlHeight = false;
        listVlg.childForceExpandWidth = true;
        listVlg.childForceExpandHeight = false;

        ContentSizeFitter csf = contentGo.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect scrollRect = scrollGo.AddComponent<ScrollRect>();
        scrollRect.content = contentRt;
        scrollRect.viewport = scrollGo.GetComponent<RectTransform>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Elastic;
        scrollRect.scrollSensitivity = 28f;

        pendingTradesListContainer = contentGo.transform;

        GameObject emptyGo = new GameObject("EmptyLabel");
        emptyGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement emptyLe = emptyGo.AddComponent<LayoutElement>();
        emptyLe.preferredHeight = 26f;
        emptyLe.flexibleHeight = 0f;
        pendingTradesEmptyText = emptyGo.AddComponent<TextMeshProUGUI>();
        pendingTradesEmptyText.text = "No pending trade requests.";
        pendingTradesEmptyText.fontSize = 15f;
        pendingTradesEmptyText.color = new Color(0.75f, 0.80f, 0.88f, 1f);
        pendingTradesEmptyText.alignment = TextAlignmentOptions.Center;

        // 底部按钮行：Back 与 Close
        GameObject footerGo = new GameObject("FooterRow");
        footerGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement footerLe = footerGo.AddComponent<LayoutElement>();
        footerLe.preferredHeight = 42f;
        footerLe.flexibleHeight = 0f;

        HorizontalLayoutGroup footerHlg = footerGo.AddComponent<HorizontalLayoutGroup>();
        footerHlg.spacing = 12f;
        footerHlg.childAlignment = TextAnchor.MiddleCenter;
        footerHlg.childControlWidth = true;
        footerHlg.childControlHeight = true;
        footerHlg.childForceExpandWidth = true;
        footerHlg.childForceExpandHeight = true;

        Button backBtn = CreateSmallActionButton(footerGo.transform, "Back", new Color(0.20f, 0.45f, 0.75f, 1f), 160f, BackToTradeFromPending);
        backBtn.name = "Btn_BackToSelectPlayer";
        backToTradeButton = backBtn;

        Button closeBtn = CreateSmallActionButton(footerGo.transform, "Close", new Color(0.55f, 0.18f, 0.22f, 1f), 130f, HidePendingTradesPanel);
        closeBtn.name = "Btn_ClosePendingTrades";
        closePendingTradesButton = closeBtn;

        pendingTradesPanel.SetActive(false);
    }

    public void ToggleTabPanel()
    {
        if (tabPanel == null) return;

        bool next = !tabPanel.activeSelf;
        tabPanel.SetActive(next);
        if (next)
        {
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (tradePanel != null) tradePanel.SetActive(false);
            if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);
            tabPanel.transform.SetAsLastSibling();
            RefreshTabPanel();
        }
    }

    public void RefreshTabPanel()
    {
        if (tabPanel != null && objectiveText == null)
        {
            objectiveText = tabPanel.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (objectiveText != null)
        {
            objectiveText.gameObject.SetActive(true);
            ResolvePlayers();

            string summaryText = string.IsNullOrWhiteSpace(objectiveSummary)
                ? "WIN: 4,000 IP | 2 Full Districts | 4 Lv.3 Buildings\nLOSE: 0 IP (Bankrupt) or Surrender"
                : objectiveSummary;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(summaryText);

            if (currentPlayer != null)
            {
                int completedDistricts = CountCompletedDistricts(currentPlayer);
                int lv3Count = CountLv3Buildings(currentPlayer);

                sb.AppendLine($"IP: {currentPlayer.currentIP:N0}/{targetWinIP:N0} | Districts: {completedDistricts}/{targetWinDistricts} | Lv.3: {lv3Count}/{targetWinMaxLevelBuildings}");
            }

            objectiveText.text = sb.ToString();
        }
    }

    public void CheckGameWinLoseConditions()
    {
        if (gameEnded) return;

        ResolvePlayers();
        PlayerController me = currentPlayer;
        if (me == null) return;

        if (me.currentIP <= loseAtOrBelowIP)
        {
            HandlePlayerBankrupt(me);
            TriggerDefeat($"Bankrupt ({me.currentIP} IP <= {loseAtOrBelowIP} IP)");
            return;
        }

        int districtsCount = CountCompletedDistricts(me);
        int lv3Count = CountLv3Buildings(me);

        List<string> metReasons = new List<string>();
        if (me.currentIP >= targetWinIP)
            metReasons.Add($"Reached {me.currentIP:N0} IP (Goal: {targetWinIP:N0})");
        if (districtsCount >= targetWinDistricts)
            metReasons.Add($"Full Districts {districtsCount}/{targetWinDistricts}");
        if (lv3Count >= targetWinMaxLevelBuildings)
            metReasons.Add($"Lv.3 Buildings {lv3Count}/{targetWinMaxLevelBuildings}");

        if (metReasons.Count > 0)
        {
            TriggerVictory(me, string.Join(" | ", metReasons));
            return;
        }

        foreach (PlayerController bot in otherPlayers)
        {
            if (bot == null) continue;
            int botDistricts = CountCompletedDistricts(bot);
            int botLv3 = CountLv3Buildings(bot);
            if (bot.currentIP >= targetWinIP || botDistricts >= targetWinDistricts || botLv3 >= targetWinMaxLevelBuildings)
            {
                TriggerDefeat($"{bot.playerName} achieved a Win Condition first.");
                return;
            }
        }
    }

    public void SurrenderPlayer(PlayerController player)
    {
        if (player == null || gameEnded) return;
        Debug.Log($"[Game Mechanics] Player {player.playerName} has surrendered!");

        HandlePlayerBankrupt(player);
        if (!player.isBot || player == currentPlayer)
        {
            TriggerDefeat($"{player.playerName} surrendered.");
        }
        else
        {
            RefreshTabPanel();
        }
    }

    private void HandlePlayerBankrupt(PlayerController player)
    {
        if (player == null) return;

        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        foreach (TileData tile in allTiles)
        {
            if (tile != null && tile.ownerName == player.playerName)
            {
                tile.SetPropertyOwner("", Color.white);
                tile.buildingLevel = 0;
                tile.ClearOwnBuilding();
            }
        }

        Debug.Log($"[Game Mechanics] Player {player.playerName} is Bankrupt / Eliminated.");
    }

    private void TriggerVictory(PlayerController winner, string reason)
    {
        if (gameEnded) return;
        gameEnded = true;

        if (objectiveText != null)
        {
            objectiveText.text = $"YOU WIN! {reason}";
        }

        ShowEndGameCard(true, "YOU WIN", reason, winner);
        Time.timeScale = 0f;
    }

    private void TriggerDefeat(string reason)
    {
        if (gameEnded) return;
        gameEnded = true;

        if (objectiveText != null)
        {
            objectiveText.text = $"YOU LOSE! {reason}";
        }

        ResolvePlayers();
        ShowEndGameCard(false, "YOU LOSE", reason, currentPlayer);
        Time.timeScale = 0f;
    }

    private void ShowEndGameCard(bool win, string title, string reason, PlayerController statsPlayer)
    {
        if (endCardPanel == null)
        {
            BuildCardStylePopup();
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.HideEventCard();
            GameUIManager.Instance.HideBuyPanel();
            GameUIManager.Instance.HideUpgradePanel();
            GameUIManager.Instance.SetRollButtonInteractable(false);
            if (GameUIManager.Instance.rollDiceButton != null)
                GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);
        }

        if (CardEventUI.Instance != null && CardEventUI.Instance.panelRoot != null)
        {
            CardEventUI.Instance.panelRoot.SetActive(false);
        }

        if (buyPanel != null) buyPanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (tradePanel != null) tradePanel.SetActive(false);
        if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);

        if (endCardFrame != null)
        {
            endCardFrame.color = win
                ? new Color(1.0f, 0.78f, 0.22f, 1f)
                : new Color(0.92f, 0.24f, 0.26f, 1f);
        }

        if (endCardInner != null)
        {
            endCardInner.color = win
                ? new Color(0.11f, 0.14f, 0.22f, 0.98f)
                : new Color(0.18f, 0.09f, 0.11f, 0.98f);
        }

        if (endCardBadgeText != null)
        {
            endCardBadgeText.text = win ? "VICTORY CARD" : "DEFEAT CARD";
            endCardBadgeText.color = win
                ? new Color(1.0f, 0.84f, 0.32f, 1f)
                : new Color(1.0f, 0.45f, 0.45f, 1f);
        }

        if (endCardTitleText != null)
        {
            endCardTitleText.text = title;
            endCardTitleText.color = win
                ? new Color(1.0f, 0.88f, 0.38f, 1f)
                : new Color(1.0f, 0.36f, 0.38f, 1f);
        }

        if (endCardReasonText != null)
        {
            endCardReasonText.text = reason;
        }

        if (endCardStatsText != null)
        {
            int ip = statsPlayer != null ? statsPlayer.currentIP : 0;
            int dist = statsPlayer != null ? CountCompletedDistricts(statsPlayer) : 0;
            int lv3 = statsPlayer != null ? CountLv3Buildings(statsPlayer) : 0;

            endCardStatsText.text =
                $"IP: {ip:N0} / {targetWinIP:N0}\n" +
                $"Full Districts: {dist} / {targetWinDistricts}\n" +
                $"Lv.3 Buildings: {lv3} / {targetWinMaxLevelBuildings}";
        }

        if (endCardPanel != null)
        {
            endCardPanel.SetActive(true);
            endCardPanel.transform.SetAsLastSibling();

            if (cardPopRoutine != null)
            {
                StopCoroutine(cardPopRoutine);
            }
            cardPopRoutine = StartCoroutine(PopCardAnimation());
        }
    }

    private IEnumerator PopCardAnimation()
    {
        RectTransform targetRt = endCardFrame != null
            ? endCardFrame.rectTransform
            : (endCardPanel != null ? endCardPanel.GetComponent<RectTransform>() : null);

        if (targetRt == null) yield break;

        targetRt.localScale = Vector3.one * 0.25f;
        targetRt.localRotation = Quaternion.Euler(0f, 70f, -5f);

        float elapsed = 0f;
        while (elapsed < endCardPopDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / endCardPopDuration);
            float easeOut = 1f - Mathf.Pow(1f - t, 3f);
            float bounce = Mathf.Sin(t * Mathf.PI) * 0.08f;

            targetRt.localScale = Vector3.one * (Mathf.Lerp(0.25f, 1f, easeOut) + bounce);
            targetRt.localRotation = Quaternion.Euler(
                0f,
                Mathf.Lerp(70f, 0f, easeOut),
                Mathf.Lerp(-5f, 0f, easeOut)
            );
            yield return null;
        }

        targetRt.localScale = Vector3.one;
        targetRt.localRotation = Quaternion.identity;
        cardPopRoutine = null;
    }

    private void BuildCardStylePopup()
    {
        Canvas canvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
        if (canvas == null)
        {
            GameObject canvasGo = new GameObject("EndGameCardCanvas");
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvasGo.AddComponent<CanvasScaler>();
            canvasGo.AddComponent<GraphicRaycaster>();
        }

        endCardPanel = new GameObject("EndGameCardPopup");
        endCardPanel.transform.SetParent(canvas.transform, false);

        RectTransform rootRt = endCardPanel.AddComponent<RectTransform>();
        rootRt.anchorMin = Vector2.zero;
        rootRt.anchorMax = Vector2.one;
        rootRt.sizeDelta = Vector2.zero;

        Image overlay = endCardPanel.AddComponent<Image>();
        overlay.color = new Color(0f, 0f, 0f, 0.58f);
        overlay.raycastTarget = true;

        GameObject frameGo = new GameObject("CardFrame");
        frameGo.transform.SetParent(endCardPanel.transform, false);
        RectTransform frameRt = frameGo.AddComponent<RectTransform>();
        frameRt.anchorMin = new Vector2(0.5f, 0.5f);
        frameRt.anchorMax = new Vector2(0.5f, 0.5f);
        frameRt.pivot = new Vector2(0.5f, 0.5f);
        frameRt.anchoredPosition = Vector2.zero;
        frameRt.sizeDelta = new Vector2(460f, 620f);

        endCardFrame = frameGo.AddComponent<Image>();
        endCardFrame.color = new Color(1.0f, 0.78f, 0.22f, 1f);

        GameObject innerGo = new GameObject("CardInner");
        innerGo.transform.SetParent(frameGo.transform, false);
        RectTransform innerRt = innerGo.AddComponent<RectTransform>();
        innerRt.anchorMin = Vector2.zero;
        innerRt.anchorMax = Vector2.one;
        innerRt.offsetMin = new Vector2(12f, 12f);
        innerRt.offsetMax = new Vector2(-12f, -12f);

        endCardInner = innerGo.AddComponent<Image>();
        endCardInner.color = new Color(0.11f, 0.14f, 0.22f, 0.98f);

        endCardBadgeText = CreateCardLabel(innerGo.transform, "CARD", new Vector2(0f, 235f), new Vector2(380f, 36f), 20f, FontStyles.Bold);
        endCardTitleText = CreateCardLabel(innerGo.transform, "YOU WIN", new Vector2(0f, 155f), new Vector2(400f, 78f), 54f, FontStyles.Bold);
        endCardReasonText = CreateCardLabel(innerGo.transform, "", new Vector2(0f, 55f), new Vector2(390f, 92f), 21f, FontStyles.Normal);
        endCardStatsText = CreateCardLabel(innerGo.transform, "", new Vector2(0f, -75f), new Vector2(390f, 120f), 20f, FontStyles.Normal);

        endCardRestartButton = CreateCardButton(innerGo.transform, "Play Again", new Vector2(0f, -215f), new Vector2(200f, 54f), new Color(0.15f, 0.65f, 0.25f, 1f), RestartMatch);
    }

    private TextMeshProUGUI CreateCardLabel(Transform parent, string text, Vector2 pos, Vector2 size, float fontSize, FontStyles style)
    {
        GameObject go = new GameObject("CardLabel");
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.fontStyle = style;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        return tmp;
    }

    private Button CreateCardButton(Transform parent, string label, Vector2 pos, Vector2 size, Color bgColor, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = new GameObject("CardBtn_" + label);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;

        Image img = go.AddComponent<Image>();
        img.color = bgColor;

        Button btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        GameObject txtGo = new GameObject("Label");
        txtGo.transform.SetParent(go.transform, false);
        RectTransform txtRt = txtGo.AddComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero;
        txtRt.anchorMax = Vector2.one;
        txtRt.sizeDelta = Vector2.zero;

        TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.fontSize = 22f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;

        return btn;
    }

    public void RestartMatch()
    {
        StopAllCoroutines();
        Time.timeScale = 1f;
        gameEnded = false;

        Scene active = SceneManager.GetActiveScene();
        if (active.IsValid())
        {
            SceneManager.LoadScene(active.buildIndex);
        }
    }

    public int CountCompletedDistricts(PlayerController owner)
    {
        if (owner == null) return 0;
        HashSet<string> completedDistricts = new HashSet<string>();
        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);

        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && !string.IsNullOrEmpty(t.ownerName))
            {
                if (t.ownerName == owner.playerName && t.IsDistrictCompletedByOwner(owner.playerName))
                {
                    string districtKey = t.GetDistrictKey();
                    if (!string.IsNullOrEmpty(districtKey)) completedDistricts.Add(districtKey);
                }
            }
        }
        return completedDistricts.Count;
    }

    public int CountLv3Buildings(PlayerController owner)
    {
        if (owner == null) return 0;
        int count = 0;
        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && t.ownerName == owner.playerName && t.buildingLevel >= 3)
            {
                count++;
            }
        }
        return count;
    }

    public void SetBuyPanelVisible(bool visible)
    {
        if (buyPanel == null) return;
        if (visible)
        {
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (tradePanel != null) tradePanel.SetActive(false);
            if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            buyPanel.SetActive(true);
            buyPanel.transform.SetAsLastSibling();
        }
        else buyPanel.SetActive(false);
    }

    public void HideBuyPanel() { if (buyPanel != null) buyPanel.SetActive(false); }

    private void ResolvePlayers()
    {
        PlayerController[] allPlayers = UnityEngine.Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        otherPlayers.Clear();
        currentPlayer = null;
        if (allPlayers == null || allPlayers.Length == 0) return;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p.playerName == "Me") { currentPlayer = p; break; }
        }
        if (currentPlayer == null) currentPlayer = allPlayers[0];

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p != currentPlayer) otherPlayers.Add(p);
        }
    }

    private List<TileData> GetOwnedCulturalBuildings(PlayerController owner)
    {
        List<TileData> result = new List<TileData>();
        if (owner == null) return result;
        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        if (allTiles == null) return result;

        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && t.ownerName == owner.playerName)
            {
                result.Add(t);
            }
        }

        result.Sort((a, b) =>
        {
            int districtCmp = a.districtID.CompareTo(b.districtID);
            if (districtCmp != 0) return districtCmp;
            return a.tileIndex.CompareTo(b.tileIndex);
        });

        return result;
    }

    private string FormatBuildingName(TileData tile)
    {
        string baseName = string.IsNullOrEmpty(tile.tileName) ? $"District {tile.districtID}" : tile.tileName;
        return $"{baseName} (Lv.{tile.buildingLevel})";
    }

    public void ToggleMyPropertiesPanel()
    {
        if (myPropertiesPanel == null) return;
        bool next = !myPropertiesPanel.activeSelf;
        myPropertiesPanel.SetActive(next);
        if (next)
        {
            myPropertiesPanel.transform.SetAsLastSibling();
            if (tradePanel != null) tradePanel.SetActive(false);
            if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);
            if (buyPanel != null) buyPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            RefreshMyPropertiesPanel();
        }
    }

    public void RefreshMyPropertiesPanel()
    {
        ResolvePlayers();
        if (myPropertiesText == null) return;
        if (currentPlayer == null) { myPropertiesText.text = "No active player."; return; }

        List<TileData> owned = GetOwnedCulturalBuildings(currentPlayer);
        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"{currentPlayer.playerName} Cultural Buildings ({owned.Count})");

        if (owned.Count == 0) sb.AppendLine("• None");
        else
        {
            foreach (TileData t in owned) sb.AppendLine($"• {FormatBuildingName(t)}");
        }
        myPropertiesText.text = sb.ToString();
    }

    public void ToggleTradePanel()
    {
        if (tradePanel == null) return;
        bool next = !tradePanel.activeSelf;
        tradePanel.SetActive(next);

        if (pendingTradesPanel != null)
        {
            pendingTradesPanel.SetActive(false);
        }

        if (next)
        {
            EnsurePendingTradesButtonAbovePlayer1();
            tradePanel.transform.SetAsLastSibling();
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (buyPanel != null) buyPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            SetupTradeOptions();
        }
    }

    private void SetupTradeOptions()
    {
        ResolvePlayers();
        if (tradeStatusText != null) tradeStatusText.text = "";
        if (ipOfferInput != null) ipOfferInput.text = "";

        if (targetPlayerDropdown != null)
        {
            targetPlayerDropdown.ClearOptions();
            List<string> playerNames = new List<string>();
            foreach (PlayerController p in otherPlayers)
            {
                playerNames.Add(string.IsNullOrEmpty(p.playerName) ? p.name : p.playerName);
            }
            if (playerNames.Count == 0) playerNames.Add("No Other Player");
            targetPlayerDropdown.AddOptions(playerNames);
            targetPlayerDropdown.value = 0;
        }
        RebuildTradeBuildingDropdowns();
    }

    private void RebuildTradeBuildingDropdowns()
    {
        ResolvePlayers();
        myOwnedBuildings.Clear();
        myOwnedBuildings.AddRange(GetOwnedCulturalBuildings(currentPlayer));

        if (myBuildingDropdown != null)
        {
            myBuildingDropdown.ClearOptions();
            List<string> myOpts = new List<string> { "None" };
            foreach (TileData t in myOwnedBuildings) myOpts.Add(FormatBuildingName(t));
            myBuildingDropdown.AddOptions(myOpts);
            myBuildingDropdown.value = 0;
        }

        PlayerController selectedTarget = GetSelectedTargetPlayer();
        targetOwnedBuildings.Clear();
        targetOwnedBuildings.AddRange(GetOwnedCulturalBuildings(selectedTarget));

        if (targetBuildingDropdown != null)
        {
            targetBuildingDropdown.ClearOptions();
            List<string> targetOpts = new List<string> { "None" };
            foreach (TileData t in targetOwnedBuildings) targetOpts.Add(FormatBuildingName(t));
            targetBuildingDropdown.AddOptions(targetOpts);
            targetBuildingDropdown.value = 0;
        }
    }

    private PlayerController GetSelectedTargetPlayer()
    {
        if (targetPlayerDropdown == null || otherPlayers.Count == 0) return null;
        int idx = Mathf.Clamp(targetPlayerDropdown.value, 0, otherPlayers.Count - 1);
        return otherPlayers[idx];
    }

    private void ExecuteTrade()
    {
        ResolvePlayers();
        PlayerController target = GetSelectedTargetPlayer();
        if (currentPlayer == null || target == null)
        {
            if (tradeStatusText != null) tradeStatusText.text = "No valid target player.";
            return;
        }

        int myIdx = (myBuildingDropdown != null) ? myBuildingDropdown.value - 1 : -1;
        int targetIdx = (targetBuildingDropdown != null) ? targetBuildingDropdown.value - 1 : -1;

        TileData myOfferTile = (myIdx >= 0 && myIdx < myOwnedBuildings.Count) ? myOwnedBuildings[myIdx] : null;
        TileData targetOfferTile = (targetIdx >= 0 && targetIdx < targetOwnedBuildings.Count) ? targetOwnedBuildings[targetIdx] : null;

        int ipDelta = 0;
        if (ipOfferInput != null && !string.IsNullOrWhiteSpace(ipOfferInput.text))
        {
            if (!int.TryParse(ipOfferInput.text.Trim(), out ipDelta))
            {
                if (tradeStatusText != null) tradeStatusText.text = "Invalid IP number.";
                return;
            }
        }

        if (myOfferTile == null && targetOfferTile == null && ipDelta == 0)
        {
            if (tradeStatusText != null) tradeStatusText.text = "Select a building or enter IP.";
            return;
        }

        if (ipDelta > 0 && currentPlayer.currentIP < ipDelta)
        {
            if (tradeStatusText != null) tradeStatusText.text = "Not enough IP.";
            return;
        }

        if (ipDelta < 0 && target.currentIP < Mathf.Abs(ipDelta))
        {
            if (tradeStatusText != null) tradeStatusText.text = $"{target.playerName} lacks IP.";
            return;
        }

        bool anySuccess = false;

        if (myOfferTile != null && TradeManager.Instance != null)
        {
            if (TradeManager.Instance.ExecutePropertyTrade(currentPlayer, target, myOfferTile, 0))
            {
                anySuccess = true;
            }
        }

        if (targetOfferTile != null && TradeManager.Instance != null)
        {
            if (TradeManager.Instance.ExecutePropertyTrade(target, currentPlayer, targetOfferTile, 0))
            {
                anySuccess = true;
            }
        }

        if (ipDelta != 0)
        {
            if (ipDelta > 0)
            {
                currentPlayer.currentIP -= ipDelta;
                target.currentIP += ipDelta;
            }
            else
            {
                int absIp = Mathf.Abs(ipDelta);
                target.currentIP -= absIp;
                currentPlayer.currentIP += absIp;
            }
            anySuccess = true;
        }

        if (anySuccess)
        {
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(currentPlayer.playerName, currentPlayer.currentIP);
                GameUIManager.Instance.UpdatePlayerHUD(target.playerName, target.currentIP);
            }

            RefreshMyPropertiesPanel();
            RefreshTabPanel();
            CheckGameWinLoseConditions();

            if (tradeStatusText != null) tradeStatusText.text = "Trade completed!";
            SetupTradeOptions();
        }
        else if (tradeStatusText != null)
        {
            tradeStatusText.text = "Trade failed.";
        }
    }

    [ContextMenu("测试：加一条 Pending Trade")]
    public void TestAddSamplePendingTrade()
    {
        AddPendingTradeRequest(new PendingTradeEntry
        {
            fromPlayer = "Player 2",
            toPlayer = "Me",
            giveIP = 150,
            wantIP = 100,
            giveBuilding = "",
            wantBuilding = "District 11 [District_3]"
        });
    }

    [ContextMenu("测试：弹出 YOU WIN 卡片")]
    public void TestShowWinCard()
    {
        gameEnded = false;
        ResolvePlayers();
        TriggerVictory(currentPlayer, "Reached 4,000 IP (Goal: 4,000)");
    }

    [ContextMenu("测试：弹出 YOU LOSE 卡片")]
    public void TestShowLoseCard()
    {
        gameEnded = false;
        ResolvePlayers();
        TriggerDefeat("Bankrupt (0 IP <= 0 IP)");
    }
}