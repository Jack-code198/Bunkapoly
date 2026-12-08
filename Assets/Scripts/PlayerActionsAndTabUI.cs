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

/// <summary>
/// Manages action panels, tab overview, pending trade requests, and win/lose end-game state.
/// </summary>
public class PlayerActionsAndTabUI : MonoBehaviour
{
    public static PlayerActionsAndTabUI Instance { get; private set; }

    [Header("Scene Navigation")]
    public string mapSelectionSceneName = "MapSelection";

    [Header("Buy Panel")]
    public GameObject buyPanel;

    [Header("Tab Overview Panel")]
    public GameObject tabPanel;
    public TextMeshProUGUI objectiveText;

    [Header("Win / Lose Conditions Targets (the host's values are used)")]
    [Tooltip("WIN needs BOTH: this many full zones ...")]
    public int winZonesRequired = 3;
    [Tooltip("... AND at least this many Lv.3 buildings.")]
    public int winLv3Required = 1;
    public int loseAtOrBelowIP = 0;

    private string ObjectiveSummary()
    {
        return $"WIN: {winZonesRequired} Full Zones + {winLv3Required} Lv.3 Building{(winLv3Required > 1 ? "s" : "")}\n" +
               "LOSE: still at 0 IP or below when your next turn begins (sell buildings / trade to recover), or Surrender";
    }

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

    [Header("Simple Trade Panel (Legacy - Disabled by Default)")]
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
        public string wantBuilding = "Zone 11 [Zone_3]";
        [System.NonSerialized] public object visualSource;
        [System.NonSerialized] public object rawTradeObject;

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

    private void OnEnable()
    {
        NetworkGameState.OnGameFinished += HandleNetGameFinished;
        NetworkGameState.OnSeatEliminated += HandleNetSeatEliminated;
        NetworkGameState.OnStateChanged += HandleNetStateChanged;
    }

    private void OnDisable()
    {
        NetworkGameState.OnGameFinished -= HandleNetGameFinished;
        NetworkGameState.OnSeatEliminated -= HandleNetSeatEliminated;
        NetworkGameState.OnStateChanged -= HandleNetStateChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private float nextPropertiesPoll;

    private void HandleNetStateChanged()
    {
        if (myPropertiesPanel != null && myPropertiesPanel.activeInHierarchy) RefreshMyPropertiesPanel();
        if (pendingTradesPanel != null && pendingTradesPanel.activeSelf) RefreshPendingTradesList();
        RefreshPendingTradesButtonLabel();
    }

    private void HandleNetSeatEliminated(int seat, string reason)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gameEnded) return;
        if (seat == gs.LocalSeat && !gs.GameEnded)
        {
            // I'm out, the others keep playing.
            TriggerDefeat(reason, false);
        }
        RefreshTabPanel();
    }

    private System.Collections.IEnumerator DelayedDefeatCard(string who, float delay)
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0f, delay));
        gameEnded = false;
        TriggerDefeat(who, true);
    }

    private void HandleNetGameFinished(int winnerSeat, string reason)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        int me = gs.LocalSeat;
        if (winnerSeat >= 0 && winnerSeat == me)
        {
            gameEnded = false; // allow upgrade from "eliminated" card (cannot happen) / first card
            TriggerVictory(gs.GetPlayer(me), reason);
        }
        else
        {
            string who = winnerSeat >= 0 ? $"{gs.GetSeatName(winnerSeat)} wins: {reason}" : reason;
            gameEnded = false; // always show the final result card, even if I was eliminated earlier
            if (WinCelebration.Ready && winnerSeat >= 0)
            {
                // losers watch the same celebration scene: NO defeat card (WinCelebration shows "YOU LOSE <name> / Winner is <name>")
                HideGameplayPanelsForEnd();
                if (endCardPanel != null) endCardPanel.SetActive(false);   // e.g. the "you are out" card from earlier
            }
            else TriggerDefeat(who, true);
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
            tradeButton.onClick.AddListener(OpenTradeSelectPlayerViaTradePanelUI);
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
            endCardRestartButton.onClick.AddListener(BackToMapMenu);
        }

        RefreshTabPanel();
        RefreshPendingTradesButtonLabel();
    }

    public void OpenTradeSelectPlayerViaTradePanelUI()
    {
        if (tradePanel != null) tradePanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (buyPanel != null) buyPanel.SetActive(false);
        if (tabPanel != null) tabPanel.SetActive(false);
        if (pendingTradesPanel != null) pendingTradesPanel.SetActive(false);

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.OpenSelectPlayerPanel();
        }
        else if (selectTradePlayerPanel != null)
        {
            selectTradePlayerPanel.SetActive(true);
            selectTradePlayerPanel.transform.SetAsLastSibling();
        }
    }

    private void AutoFindSelectTradePlayerPanelIfMissing()
    {
        if (selectTradePlayerPanel != null) return;

        Transform[] allTransforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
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
        Button[] allButtons = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include);
        foreach (Button btn in allButtons)
        {
            if (btn == null || btn == pendingTradesButton) continue;
            if (btn.name.IndexOf("Player1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                btn.name.IndexOf("Player 1", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return btn;
            }

            TextMeshProUGUI tmp = btn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null && string.Equals((tmp.text ?? "").Trim(), "Player 1", StringComparison.OrdinalIgnoreCase))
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

            GameObject btnGo = new GameObject("Btn_Trades");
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
            tmp.text = "Trades";
            tmp.fontSize = 18f;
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

                    float btnW = Mathf.Max(200f, p1Rt.rect.width);
                    float btnH = Mathf.Max(40f, p1Rt.rect.height);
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
                    ptRt.sizeDelta = new Vector2(200f, 42f);
                    ptRt.anchoredPosition = new Vector2(0f, 125f);
                }
            }

            pendingTradesButton.transform.SetAsLastSibling();
        }

        RefreshPendingTradesButtonLabel();
    }

    private void Update()
    {
        // The "Cultural Buildings" list follows ownership on its own: it never depends on somebody else calling refresh.
        if (myPropertiesPanel != null && myPropertiesPanel.activeInHierarchy && Time.unscaledTime >= nextPropertiesPoll)
        {
            nextPropertiesPoll = Time.unscaledTime + 0.25f;
            RefreshMyPropertiesPanel();
        }

        if (gameEnded) return;

        Keyboard kb = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
        if (kb != null && kb.tabKey.wasPressedThisFrame)
        {
            ToggleTabPanel();
        }

        if (pendingTradesPanel != null && pendingTradesPanel.activeSelf &&
            ((tradePanel != null && tradePanel.activeSelf) ||
             (TradePanelUI.Instance != null && TradePanelUI.Instance.tradePanel != null && TradePanelUI.Instance.tradePanel.activeSelf)))
        {
            pendingTradesPanel.SetActive(false);
        }

        CheckGameWinLoseConditions();
    }

    public void OpenPendingTradesPanel()
    {
        if (pendingTradesPanel == null)
        {
            BuildDefaultPendingTradesUI();
        }

        if (pendingTradesPanel == null) return;

        if (tradePanel != null) tradePanel.SetActive(false);
        if (TradePanelUI.Instance != null)
        {
            if (TradePanelUI.Instance.tradePanel != null) TradePanelUI.Instance.tradePanel.SetActive(false);
            if (TradePanelUI.Instance.selectPlayerPanel != null) TradePanelUI.Instance.selectPlayerPanel.SetActive(false);
        }
        if (selectTradePlayerPanel != null) selectTradePlayerPanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (buyPanel != null) buyPanel.SetActive(false);
        if (tabPanel != null) tabPanel.SetActive(false);

        pendingTradesPanel.SetActive(true);
        pendingTradesPanel.transform.SetAsLastSibling();
        RefreshPendingTradesList();
        RefreshPendingTradesButtonLabel();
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
            OpenPendingTradesPanel();
        }
        else
        {
            pendingTradesPanel.SetActive(false);
            RefreshPendingTradesButtonLabel();
        }
    }

    public void HidePendingTradesPanel()
    {
        if (pendingTradesPanel != null)
        {
            pendingTradesPanel.SetActive(false);
        }
        RefreshPendingTradesButtonLabel();
    }

    public void BackToTradeFromPending()
    {
        HidePendingTradesPanel();
        OpenTradeSelectPlayerViaTradePanelUI();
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
        string targetText = count > 0 ? $"Trades ({count})" : "Trades";

        TextMeshProUGUI tmp = pendingTradesButton.GetComponentInChildren<TextMeshProUGUI>(true);
        if (tmp != null)
        {
            tmp.text = targetText;
        }
        else
        {
            Text legacyText = pendingTradesButton.GetComponentInChildren<Text>(true);
            if (legacyText != null)
            {
                legacyText.text = targetText;
            }
        }

        LayoutRebuilder.ForceRebuildLayoutImmediate(pendingTradesButton.GetComponent<RectTransform>());
    }

    private List<PendingTradeEntry> GetPendingTradesSnapshot()
    {
        List<PendingTradeEntry> list = new List<PendingTradeEntry>();

        if (TradePanelUI.Instance != null && TradePanelUI.Instance.pendingOffers != null)
        {
            foreach (var offer in TradePanelUI.Instance.pendingOffers)
            {
                if (offer == null) continue;
                PendingTradeEntry entry = new PendingTradeEntry
                {
                    fromPlayer = offer.sender != null ? offer.sender.playerName : "Unknown",
                    toPlayer = "Me",
                    giveIP = offer.senderGivesIP,
                    wantIP = offer.senderAsksIP,
                    giveBuilding = FormatTileNamesForEntry(offer.senderGivesTiles),
                    wantBuilding = FormatTileNamesForEntry(offer.senderAsksTiles),
                    rawTradeObject = offer
                };
                list.Add(entry);
            }
            return list;
        }

        list.AddRange(fallbackPendingTrades);
        return list;
    }

    private string FormatTileNamesForEntry(List<TileData> tiles)
    {
        if (tiles == null || tiles.Count == 0) return "";
        List<string> names = new List<string>();
        foreach (var t in tiles) if (t != null) names.Add(t.tileName);
        return string.Join(", ", names);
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

    /// <summary>The sprite currently shown in the HUD player list (top right) for this player.</summary>
    private static Sprite GetHudAvatarSprite(PlayerController p)
    {
        GameUIManager ui = GameUIManager.Instance;
        if (ui == null || p == null) return null;

        int slot = ui.GetSlotForPlayer(p);
        if (slot < 0) return null;

        // Same lookup the HUD itself uses: the assigned avatar Image, or the Image inside the row of the IP text.
        Image img = (ui.rowPlayerAvatarImages != null && slot < ui.rowPlayerAvatarImages.Count) ? ui.rowPlayerAvatarImages[slot] : null;
        if (img == null && ui.rowPlayerIPTexts != null && slot < ui.rowPlayerIPTexts.Count)
        {
            TextMeshProUGUI txt = ui.rowPlayerIPTexts[slot];
            if (txt != null && txt.transform.parent != null)
            {
                Image[] imgs = txt.transform.parent.GetComponentsInChildren<Image>(true);
                foreach (Image c in imgs)
                {
                    if (c != null && c.gameObject != txt.gameObject && c.sprite != null) { img = c; break; }
                }
            }
        }
        return img != null ? img.sprite : null;
    }

    private void CreatePendingTradeRow(PendingTradeEntry entry)
    {
        GameObject rowGo = new GameObject("PendingTradeRow");
        rowGo.transform.SetParent(pendingTradesListContainer, false);

        RectTransform rowRt = rowGo.AddComponent<RectTransform>();
        rowRt.sizeDelta = new Vector2(0f, 84f);

        LayoutElement rowLe = rowGo.AddComponent<LayoutElement>();
        rowLe.minHeight = 84f;
        rowLe.preferredHeight = 84f;

        HorizontalLayoutGroup hlg = rowGo.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 8f;
        hlg.padding = new RectOffset(4, 4, 4, 4);
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = true;

        // Summary box: takes all the remaining width, fixed height, so every row looks the same.
        GameObject textBoxGo = new GameObject("RequestSummaryBg");
        textBoxGo.transform.SetParent(rowGo.transform, false);
        Image textBoxImg = textBoxGo.AddComponent<Image>();
        textBoxImg.color = new Color(0.24f, 0.44f, 0.72f, 0.95f);

        LayoutElement textLe = textBoxGo.AddComponent<LayoutElement>();
        textLe.flexibleWidth = 1f;
        textLe.minWidth = 200f;

        HorizontalLayoutGroup innerHlg = textBoxGo.AddComponent<HorizontalLayoutGroup>();
        innerHlg.spacing = 8f;
        innerHlg.padding = new RectOffset(8, 8, 6, 6);
        innerHlg.childAlignment = TextAnchor.MiddleLeft;
        innerHlg.childControlWidth = true;
        innerHlg.childControlHeight = true;
        innerHlg.childForceExpandWidth = false;
        innerHlg.childForceExpandHeight = false;

        GameObject iconGo = new GameObject("MaterialPreview");
        iconGo.transform.SetParent(textBoxGo.transform, false);
        LayoutElement iconLe = iconGo.AddComponent<LayoutElement>();
        iconLe.minWidth = 56f;
        iconLe.preferredWidth = 56f;
        iconLe.minHeight = 56f;
        iconLe.preferredHeight = 56f;
        iconLe.flexibleWidth = 0f;

        // The grey box is now the sender's profile picture (synced avatar for humans, bot picture for bots).
        Sprite senderAvatar = null;
        // 1) exactly the picture shown next to that player in the top-right player list
        if (entry.rawTradeObject is TradePanelUI.IncomingTradeOffer hudOffer && hudOffer.sender != null)
            senderAvatar = GetHudAvatarSprite(hudOffer.sender);
        // 2) otherwise the synced / bot avatar lookup
        if (senderAvatar == null && entry.rawTradeObject is TradePanelUI.IncomingTradeOffer inOffer && inOffer.sender != null && TradeManager.Instance != null)
            senderAvatar = TradeManager.Instance.GetPlayerAvatar(inOffer.sender);
        if (senderAvatar == null && TradeManager.Instance != null && !string.IsNullOrWhiteSpace(entry.fromPlayer))
            senderAvatar = TradeManager.Instance.GetPlayerAvatar(entry.fromPlayer);

        if (senderAvatar != null)
        {
            Image avatarImg = iconGo.AddComponent<Image>();
            avatarImg.sprite = senderAvatar;
            avatarImg.color = Color.white;
            avatarImg.preserveAspect = true;
            avatarImg.raycastTarget = false;
        }
        else
        {
            // No picture available (yet): show a coloured badge with the sender's initial instead of an empty grey box.
            Color badge = new Color(0.35f, 0.42f, 0.54f, 1f);
            if (entry.rawTradeObject is TradePanelUI.IncomingTradeOffer o2 && o2.sender != null && o2.sender.playerColor.a > 0.05f)
                badge = o2.sender.playerColor;

            Image badgeImg = iconGo.AddComponent<Image>();
            badgeImg.color = badge;
            badgeImg.raycastTarget = false;

            GameObject initGo = new GameObject("Initial");
            initGo.transform.SetParent(iconGo.transform, false);
            RectTransform initRt = initGo.AddComponent<RectTransform>();
            initRt.anchorMin = Vector2.zero;
            initRt.anchorMax = Vector2.one;
            initRt.sizeDelta = Vector2.zero;
            TextMeshProUGUI initTmp = initGo.AddComponent<TextMeshProUGUI>();
            string nm = string.IsNullOrWhiteSpace(entry.fromPlayer) ? "?" : entry.fromPlayer.Trim();
            initTmp.text = nm.Substring(0, 1).ToUpperInvariant();
            initTmp.fontSize = 28f;
            initTmp.fontStyle = FontStyles.Bold;
            initTmp.color = Color.white;
            initTmp.alignment = TextAlignmentOptions.Center;
            initTmp.raycastTarget = false;
        }

        GameObject labelGo = new GameObject("SummaryLabel");
        labelGo.transform.SetParent(textBoxGo.transform, false);
        LayoutElement labelLe = labelGo.AddComponent<LayoutElement>();
        labelLe.flexibleWidth = 1f;
        labelLe.flexibleHeight = 1f;

        TextMeshProUGUI tmp = labelGo.AddComponent<TextMeshProUGUI>();
        tmp.text = entry.FormatSummary();
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        tmp.enableAutoSizing = true;      // long offers shrink instead of overflowing the row
        tmp.fontSizeMin = 12f;
        tmp.fontSizeMax = 19f;
        tmp.overflowMode = TextOverflowModes.Ellipsis;

        Button acceptBtn = CreateSmallActionButton(rowGo.transform, "Accept", new Color(0.18f, 0.62f, 0.36f, 1f), 100f, () =>
        {
            if (TradePanelUI.Instance != null && entry.rawTradeObject is TradePanelUI.IncomingTradeOffer offer)
            {
                TradePanelUI.Instance.AcceptOfferDirectly(offer);
            }
        });
        acceptBtn.name = "AcceptBtn";

        Button negBtn = CreateSmallActionButton(rowGo.transform, "Negotiate", new Color(0.85f, 0.65f, 0.15f, 1f), 100f, () =>
        {
            if (TradePanelUI.Instance != null && entry.rawTradeObject is TradePanelUI.IncomingTradeOffer offer)
            {
                TradePanelUI.Instance.NegotiateOfferDirectly(offer);
                HidePendingTradesPanel();
            }
        });
        negBtn.name = "NegotiateBtn";

        Button delBtn = CreateSmallActionButton(rowGo.transform, "Delete", new Color(0.68f, 0.16f, 0.20f, 1f), 100f, () =>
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
        le.minWidth = width;
        le.preferredHeight = 64f;
        le.flexibleWidth = 0f;
        le.flexibleHeight = 0f;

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
        tmp.fontSize = 18f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.enableAutoSizing = true;
        tmp.fontSizeMin = 11f;
        tmp.fontSizeMax = 18f;
        tmp.margin = new Vector4(3f, 0f, 3f, 0f);

        return btn;
    }

    private void RemovePendingTrade(PendingTradeEntry entry)
    {
        if (entry == null) return;

        if (TradePanelUI.Instance != null && entry.rawTradeObject is TradePanelUI.IncomingTradeOffer offer)
        {
            TradePanelUI.Instance.RemoveOfferDirectly(offer);
        }

        fallbackPendingTrades.Remove(entry);
        RefreshPendingTradesList();
    }

    private void BuildDefaultPendingTradesUI()
    {
        Canvas canvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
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
        rt.sizeDelta = new Vector2(800f, 550f);

        Image bg = pendingTradesPanel.AddComponent<Image>();
        bg.color = new Color(0.14f, 0.18f, 0.25f, 0.96f);

        VerticalLayoutGroup vlg = pendingTradesPanel.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(16, 16, 14, 14);
        vlg.spacing = 10f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        GameObject headerGo = new GameObject("HeaderRow");
        headerGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement headerLe = headerGo.AddComponent<LayoutElement>();
        headerLe.preferredHeight = 40f;
        headerLe.flexibleHeight = 0f;

        TextMeshProUGUI titleTmp = headerGo.AddComponent<TextMeshProUGUI>();
        titleTmp.text = "Trades";
        titleTmp.fontSize = 24f;
        titleTmp.fontStyle = FontStyles.Bold;
        titleTmp.color = Color.white;
        titleTmp.alignment = TextAlignmentOptions.Center;

        GameObject scrollGo = new GameObject("PendingTradesScrollView");
        scrollGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement scrollLe = scrollGo.AddComponent<LayoutElement>();
        scrollLe.flexibleWidth = 1f;
        scrollLe.flexibleHeight = 1f;
        scrollLe.minHeight = 300f;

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
        listVlg.padding = new RectOffset(10, 10, 10, 10);
        listVlg.spacing = 10f;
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
        emptyLe.preferredHeight = 30f;
        emptyLe.flexibleHeight = 0f;
        pendingTradesEmptyText = emptyGo.AddComponent<TextMeshProUGUI>();
        pendingTradesEmptyText.text = "No pending trade requests.";
        pendingTradesEmptyText.fontSize = 18f;
        pendingTradesEmptyText.color = new Color(0.75f, 0.80f, 0.88f, 1f);
        pendingTradesEmptyText.alignment = TextAlignmentOptions.Center;

        GameObject footerGo = new GameObject("FooterRow");
        footerGo.transform.SetParent(pendingTradesPanel.transform, false);
        LayoutElement footerLe = footerGo.AddComponent<LayoutElement>();
        footerLe.preferredHeight = 60f;
        footerLe.flexibleHeight = 0f;

        HorizontalLayoutGroup footerHlg = footerGo.AddComponent<HorizontalLayoutGroup>();
        footerHlg.spacing = 16f;
        footerHlg.childAlignment = TextAnchor.MiddleCenter;
        footerHlg.childControlWidth = true;
        footerHlg.childControlHeight = true;
        footerHlg.childForceExpandWidth = true;
        footerHlg.childForceExpandHeight = true;

        Button backBtn = CreateSmallActionButton(footerGo.transform, "Back", new Color(0.20f, 0.45f, 0.75f, 1f), 180f, BackToTradeFromPending);
        backBtn.name = "Btn_BackToSelectPlayer";
        backToTradeButton = backBtn;

        Button closeBtn = CreateSmallActionButton(footerGo.transform, "Close", new Color(0.55f, 0.18f, 0.22f, 1f), 150f, HidePendingTradesPanel);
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

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(ObjectiveSummary());

            if (currentPlayer != null)
            {
                int completedDistricts = CountCompletedDistricts(currentPlayer);
                int lv3Count = CountLv3Buildings(currentPlayer);

                sb.AppendLine($"Zones: {Mathf.Min(completedDistricts, winZonesRequired)}/{winZonesRequired} | Lv.3: {Mathf.Min(lv3Count, winLv3Required)}/{winLv3Required}");
                if (currentPlayer.currentIP <= 0)
                    sb.AppendLine($"<color=#FF6B6B>IP: {currentPlayer.currentIP:N0}  (DEBT)</color>");
                else
                    sb.AppendLine($"IP: {currentPlayer.currentIP:N0}");
            }

            objectiveText.text = sb.ToString();
        }
    }

    /// <summary>Win/lose is decided on the server. Kept so old call sites compile; this only refreshes the UI.</summary>
    public void CheckGameWinLoseConditions()
    {
        RefreshTabPanel();
    }

    public void SurrenderPlayer(PlayerController player)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || player == null || player != PlayerController.Local) return;
        gs.RequestSurrender();
    }

    private void TriggerVictory(PlayerController winner, string reason)
    {
        if (gameEnded) return;
        gameEnded = true;

        if (objectiveText != null) objectiveText.text = $"YOU WIN! {reason}";
        if (WinCelebration.Ready)
        {
            // the 3D celebration (WinCelebration) replaces the victory card
            HideGameplayPanelsForEnd();
            return;
        }
        ShowEndGameCard(true, "YOU WIN", reason, winner);
    }

    private void TriggerDefeat(string reason, bool matchOver = true)
    {
        if (gameEnded) return;
        gameEnded = true;

        if (objectiveText != null) objectiveText.text = $"YOU LOSE! {reason}";

        ResolvePlayers();
        ShowEndGameCard(false, "YOU LOSE", reason, currentPlayer);
    }

    /// <summary>Closes every gameplay popup / button when the match is over.</summary>
    private void HideGameplayPanelsForEnd()
    {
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
    }

    private void ShowEndGameCard(bool win, string title, string reason, PlayerController statsPlayer)
    {
        if (endCardPanel == null)
        {
            BuildCardStylePopup();
        }

        HideGameplayPanelsForEnd();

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
            endCardStatsText.text = BuildEndCardStats(statsPlayer);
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

    /// <summary>Final scoreboard: every player's IP, districts owned, buildings built and completed districts.</summary>
    private string BuildEndCardStats(PlayerController me)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.Append($"<size=85%><color=#B8C4DA>Goal: {winZonesRequired} full zones + {winLv3Required} Lv.3" + "</color></size>\n");
        if (gs == null) return sb.ToString();

        for (int s = 0; s < gs.SeatCount; s++)
        {
            gs.CountOwned(s, out int districts, out int built, out int lv3);

            int zones = gs.ScoreboardZones(s);
            string star = (gs.WinnerSeat == s) ? "\u2605 " : "";
            string mark = gs.IsBankrupt(s) ? " [OUT]" : "";
            bool mine = me != null && me.playerID == s;
            string open = mine ? "<color=#FFE27A>" : "";
            string close = mine ? "</color>" : "";

            sb.Append($"{open}{star}{gs.GetSeatName(s)}{mark}{close}\n");
            sb.Append($"<size=85%>{gs.GetIP(s):N0} IP  \u00B7  {districts} districts  \u00B7  {built} buildings  \u00B7  {lv3} Lv.3  \u00B7  {zones} full zones</size>\n");
        }
        return sb.ToString().TrimEnd('\n');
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
        Canvas canvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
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
        endCardReasonText = CreateCardLabel(innerGo.transform, "", new Vector2(0f, 70f), new Vector2(390f, 64f), 20f, FontStyles.Normal);
        endCardStatsText = CreateCardLabel(innerGo.transform, "", new Vector2(0f, -62f), new Vector2(404f, 190f), 17f, FontStyles.Normal);
        endCardStatsText.richText = true;
        endCardStatsText.enableAutoSizing = true;
        endCardStatsText.fontSizeMin = 11f;
        endCardStatsText.fontSizeMax = 17f;

        endCardRestartButton = CreateCardButton(
            innerGo.transform,
            "Back to Map Menu",
            new Vector2(0f, -228f),
            new Vector2(240f, 50f),
            new Color(0.22f, 0.45f, 0.75f, 1f),
            BackToMapMenu
        );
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
        tmp.fontSize = 20f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;

        return btn;
    }

    public void BackToMapMenu()
    {
        StopAllCoroutines();
        gameEnded = false;
        NetworkGameState.LeaveMatchToMenu(mapSelectionSceneName);
    }

    public void RestartMatch()
    {
        BackToMapMenu();
    }

    public int CountCompletedDistricts(PlayerController owner)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        return (gs == null || owner == null) ? 0 : gs.CountCompletedZones(owner.playerID);
    }

    public int CountLv3Buildings(PlayerController owner)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        return (gs == null || owner == null) ? 0 : gs.CountLevel3(owner.playerID);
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
        otherPlayers.Clear();
        currentPlayer = PlayerController.Local;

        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        if (currentPlayer == null && gs.LocalSeat >= 0) currentPlayer = gs.GetPlayer(gs.LocalSeat);

        for (int s = 0; s < gs.SeatCount; s++)
        {
            PlayerController p = gs.GetPlayer(s);
            if (p != null && p != currentPlayer) otherPlayers.Add(p);
        }
    }

    private List<TileData> GetOwnedCulturalBuildings(PlayerController owner)
    {
        List<TileData> result = new List<TileData>();
        if (owner == null) return result;
        TileData[] allTiles = TileData.All.ToArray();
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
            int zoneCmp = a.zoneID.CompareTo(b.zoneID);
            if (zoneCmp != 0) return zoneCmp;
            return a.tileIndex.CompareTo(b.tileIndex);
        });

        return result;
    }

    private string FormatBuildingName(TileData tile)
    {
        string baseName = string.IsNullOrEmpty(tile.tileName) ? $"Zone {tile.zoneID}" : tile.tileName;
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
        string txt = sb.ToString();
        if (myPropertiesText.text != txt) myPropertiesText.text = txt;
    }

    public void ToggleTradePanel()
    {
        OpenTradeSelectPlayerViaTradePanelUI();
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
        if (currentPlayer == null || target == null || TradeManager.Instance == null)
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

        // ipDelta > 0: I pay; ipDelta < 0: I ask for IP.
        int giveIP = ipDelta > 0 ? ipDelta : 0;
        int askIP = ipDelta < 0 ? -ipDelta : 0;

        bool sent = TradeManager.Instance.SendCounterOffer(
            currentPlayer, target, giveIP, askIP,
            myOfferTile != null ? new List<TileData> { myOfferTile } : null,
            targetOfferTile != null ? new List<TileData> { targetOfferTile } : null,
            0, out string msg);

        if (tradeStatusText != null) tradeStatusText.text = msg;
        if (sent) SetupTradeOptions();
    }

    [ContextMenu("Test: Add a Pending Trade")]
    public void TestAddSamplePendingTrade()
    {
        AddPendingTradeRequest(new PendingTradeEntry
        {
            fromPlayer = "Player 2",
            toPlayer = "Me",
            giveIP = 150,
            wantIP = 100,
            giveBuilding = "",
            wantBuilding = "Zone 11 [Zone_3]"
        });
    }

    [ContextMenu("Test: Show YOU WIN Card")]
    public void TestShowWinCard()
    {
        gameEnded = false;
        ResolvePlayers();
        TriggerVictory(currentPlayer, "Full Zones 3/3 + Lv.3 Buildings 1/1");
    }

    [ContextMenu("Test: Show YOU LOSE Card")]
    public void TestShowLoseCard()
    {
        gameEnded = false;
        ResolvePlayers();
        TriggerDefeat("Still in debt when the next turn began", true);
    }
}