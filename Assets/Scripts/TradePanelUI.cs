using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Controls the Trade & Negotiation UI panel, selective player profile photo sync,
/// IP/heritage controls, scrollable heritage list, and incoming trade popup notifications.
/// </summary>
public class TradePanelUI : MonoBehaviour
{
    public static TradePanelUI Instance { get; private set; }

    [Serializable]
    public class IncomingTradeOffer
    {
        public int offerId;
        public PlayerController sender;
        public PlayerController receiver;
        public int senderGivesIP;
        public int senderAsksIP;
        public List<TileData> senderGivesTiles = new List<TileData>();
        public List<TileData> senderAsksTiles = new List<TileData>();
        public string summaryText;
    }

    [Serializable]
    public class ZoneAvatarEntry
    {
        public int zoneID;
        public string zoneKey;
        public Sprite avatarSprite;
        public Material avatarMaterial;
        public Color badgeColor = new Color(0f, 0f, 0f, 0f);
    }

    [Header("Step 1: Player Selection Popup")]
    public GameObject selectPlayerPanel;
    public Transform playerListContent;
    public GameObject playerButtonPrefab;
    public Button closeSelectPlayerButton;

    [Header("Step 2: Trade & Negotiation Panel")]
    public GameObject tradePanel;
    public TextMeshProUGUI tradeHeaderText;
    public Button sendTradeButton;
    public Button closeTradeButton;
    public TMP_Text statusText;

    [Header("Left Side (Me)")]
    public TMP_Text leftNameText;
    public Image leftAvatarImage;
    public Slider leftIpSlider;
    public TMP_Text leftIpValueText;
    public TMP_Text leftIpMaxText;
    public TMP_Text leftZoneLabelText;
    public Image leftZoneIconImage;
    public Transform leftPropertyListContent;

    [Header("Right Side (Target Player)")]
    public TMP_Text rightNameText;
    public Image rightAvatarImage;
    public Slider rightIpSlider;
    public TMP_Text rightIpValueText;
    public TMP_Text rightIpMaxText;
    public TMP_Text rightZoneLabelText;
    public Image rightZoneIconImage;
    public Transform rightPropertyListContent;

    [Header("Property Buttons & Zone 1-11 Configuration")]
    public GameObject propertyButtonPrefab;
    public List<ZoneAvatarEntry> zoneAvatars = new List<ZoneAvatarEntry>();
    public Sprite defaultPropertyAvatar;
    public Sprite defaultPlayerAvatar;

    [Header("Pending Trades")]
    public List<IncomingTradeOffer> pendingOffers = new List<IncomingTradeOffer>();

    private PlayerController localPlayer;
    private PlayerController targetPlayer;

    private readonly List<TileData> selectedMyProperties = new List<TileData>();
    private readonly List<TileData> selectedTargetProperties = new List<TileData>();

    private readonly Dictionary<TileData, Button> myPropertyButtons = new Dictionary<TileData, Button>();
    private readonly Dictionary<TileData, Button> targetPropertyButtons = new Dictionary<TileData, Button>();

    private bool isUpdatingSliders;
    private bool isNegotiatingExistingOffer;
    private IncomingTradeOffer activeNegotiationOffer;
    private Sprite runtimeWhiteSprite;
    private Sprite runtimeCircleSprite;

    private Sprite lastSyncedLeftAvatar;
    private Sprite lastSyncedRightAvatar;

    private GameObject incomingPopupRoot;
    private TMP_Text incomingPopupTitleText;
    private TMP_Text incomingPopupBodyText;
    private Image incomingPopupAvatarImage;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        EnsurePlayerListReferences();
        BindMainTradeButton();

        if (closeSelectPlayerButton != null)
            closeSelectPlayerButton.onClick.AddListener(HideSelectPlayerPanel);

        if (closeTradeButton != null)
            closeTradeButton.onClick.AddListener(HideTradePanel);

        if (sendTradeButton != null)
            sendTradeButton.onClick.AddListener(OnClickSendTrade);

        if (leftIpSlider != null)
            leftIpSlider.onValueChanged.AddListener(OnLeftIpSliderChanged);

        if (rightIpSlider != null)
            rightIpSlider.onValueChanged.AddListener(OnRightIpSliderChanged);

        if (selectPlayerPanel != null)
            selectPlayerPanel.SetActive(false);

        if (tradePanel != null)
            tradePanel.SetActive(false);
    }

    private void OnEnable()
    {
        if (TradeManager.Instance != null)
        {
            TradeManager.Instance.OnPlayerAvatarChanged += HandleExternalAvatarChanged;
        }
        NetworkGameState.OnOffersChanged += RebuildPendingOffersFromNetwork;
        NetworkGameState.OnStateChanged += HandleNetworkStateChanged;
        NetworkGameState.OnTradeResult += HandleTradeResult;
        RebuildPendingOffersFromNetwork();
        RefreshAllPlayerAvatars();
    }

    private void OnDisable()
    {
        if (TradeManager.Instance != null)
        {
            TradeManager.Instance.OnPlayerAvatarChanged -= HandleExternalAvatarChanged;
        }
        NetworkGameState.OnOffersChanged -= RebuildPendingOffersFromNetwork;
        NetworkGameState.OnStateChanged -= HandleNetworkStateChanged;
        NetworkGameState.OnTradeResult -= HandleTradeResult;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private readonly HashSet<int> knownOfferIds = new HashSet<int>();

    /// <summary>Rebuilds the incoming-offers list from the server-replicated offer list (all peers see the same truth).</summary>
    public void RebuildPendingOffersFromNetwork()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        pendingOffers.Clear();
        if (gs == null) return;

        int me = gs.LocalSeat;
        IncomingTradeOffer newest = null;
        HashSet<int> currentIds = new HashSet<int>();

        foreach (TradeNet t in gs.GetOffersSnapshot())
        {
            currentIds.Add(t.id);
            if (t.toSeat != me) continue;

            IncomingTradeOffer offer = new IncomingTradeOffer
            {
                offerId = t.id,
                sender = gs.GetPlayer(t.fromSeat),
                receiver = gs.GetPlayer(t.toSeat),
                senderGivesIP = t.giveIP,
                senderAsksIP = t.askIP,
                senderGivesTiles = gs.TilesFromMask(t.giveMask),
                senderAsksTiles = gs.TilesFromMask(t.askMask),
                summaryText = $"{gs.GetSeatName(t.fromSeat)} offers {t.giveIP} IP + {PopCountMask(t.giveMask)} heritage(s) for {t.askIP} IP + {PopCountMask(t.askMask)} heritage(s)."
            };
            pendingOffers.Add(offer);
            if (!knownOfferIds.Contains(t.id)) newest = offer;
        }

        knownOfferIds.IntersectWith(currentIds);
        foreach (int id in currentIds) knownOfferIds.Add(id);

        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.RefreshPendingTradesButtonLabel();
            if (PlayerActionsAndTabUI.Instance.pendingTradesPanel != null && PlayerActionsAndTabUI.Instance.pendingTradesPanel.activeSelf)
                PlayerActionsAndTabUI.Instance.RefreshPendingTradesList();
        }

        if (newest != null) ShowIncomingTradePopup(newest);
        else if (pendingOffers.Count == 0) HideIncomingTradePopup();
    }

    private static int PopCountMask(ulong v) { int c = 0; while (v != 0) { v &= v - 1; c++; } return c; }

    private void HandleNetworkStateChanged()
    {
        if (tradePanel != null && tradePanel.activeSelf && localPlayer != null)
        {
            // IP / property ownership changed under us: keep slider limits valid.
            if (leftIpSlider != null) leftIpSlider.maxValue = Mathf.Max(0, localPlayer.currentIP);
            if (rightIpSlider != null && targetPlayer != null) rightIpSlider.maxValue = Mathf.Max(0, targetPlayer.currentIP);
            if (targetPlayer != null && targetPlayer.isBankrupt) HideTradePanel();
            else
            {
                UpdateIpLabels();

                // Somebody's heritages changed hands (a trade, a purchase, an elimination ...): rebuild both lists
                // so sold / received districts appear or disappear right away, for every player with the panel open.
                string sig = OwnershipSignature();
                if (sig != lastOwnershipSignature)
                {
                    RebuildPropertyLists();
                    UpdateZonePreviewDisplays();
                }
            }
        }
        if (selectPlayerPanel != null && selectPlayerPanel.activeSelf) BuildPlayerList();
    }

    private void HandleTradeResult(string message, bool ok)
    {
        if (statusText != null) statusText.text = message;

        if (ok && tradePanel != null && tradePanel.activeSelf && message.StartsWith("Trade completed"))
        {
            selectedMyProperties.Clear();
            selectedTargetProperties.Clear();
            ResetSlidersToDefault();
            RebuildPropertyLists();
            UpdateZonePreviewDisplays();
        }

        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.RefreshMyPropertiesPanel();
            PlayerActionsAndTabUI.Instance.RefreshTabPanel();
            PlayerActionsAndTabUI.Instance.RefreshPendingTradesButtonLabel();
        }
    }

    private void Update()
    {
        if (localPlayer == null && TradeManager.Instance != null)
        {
            localPlayer = PlayerController.Local;
        }

        Sprite currentLeftPhoto = GetResolvedPhotoForPlayer(localPlayer);
        Sprite currentRightPhoto = GetResolvedPhotoForPlayer(targetPlayer);

        if (currentLeftPhoto != lastSyncedLeftAvatar || currentRightPhoto != lastSyncedRightAvatar)
        {
            RefreshAllPlayerAvatars();
        }
    }

    private void HandleExternalAvatarChanged(string playerName, Sprite newSprite)
    {
        RefreshAllPlayerAvatars();
    }

    public void RefreshAllPlayerAvatars()
    {
        if (localPlayer == null && TradeManager.Instance != null)
        {
            localPlayer = PlayerController.Local;
        }

        if (localPlayer != null && leftAvatarImage != null)
        {
            Sprite leftPhoto = GetResolvedPhotoForPlayer(localPlayer);
            lastSyncedLeftAvatar = leftPhoto;
            if (leftPhoto != null)
            {
                ApplyPhotoToAvatarImage(leftAvatarImage, leftPhoto);
            }
            else
            {
                ApplyPlayerFallbackAvatar(localPlayer, leftAvatarImage);
            }
        }

        if (targetPlayer != null && rightAvatarImage != null)
        {
            Sprite rightPhoto = GetResolvedPhotoForPlayer(targetPlayer);
            lastSyncedRightAvatar = rightPhoto;
            if (rightPhoto != null)
            {
                ApplyPhotoToAvatarImage(rightAvatarImage, rightPhoto);
            }
            else
            {
                ApplyPlayerFallbackAvatar(targetPlayer, rightAvatarImage);
            }
        }

        if (incomingPopupRoot != null && incomingPopupRoot.activeSelf && incomingPopupAvatarImage != null)
        {
            IncomingTradeOffer activeOffer = pendingOffers.Count > 0 ? pendingOffers[pendingOffers.Count - 1] : null;
            if (activeOffer != null && activeOffer.sender != null)
            {
                Sprite senderPhoto = GetResolvedPhotoForPlayer(activeOffer.sender);
                if (senderPhoto != null)
                    ApplyPhotoToAvatarImage(incomingPopupAvatarImage, senderPhoto);
                else
                    ApplyPlayerFallbackAvatar(activeOffer.sender, incomingPopupAvatarImage);
            }
        }
    }

    private void ApplyPhotoToAvatarImage(Image target, Sprite photo)
    {
        if (target == null || photo == null) return;
        target.sprite = photo;
        target.material = null;
        target.color = Color.white;
        target.type = Image.Type.Simple;
        target.preserveAspect = true;
        target.gameObject.SetActive(true);
    }

    private Image FindRowAvatarImageForPlayer(PlayerController player)
    {
        if (player == null || string.IsNullOrWhiteSpace(player.playerName)) return null;

        string pName = player.playerName.Trim();

        PlayerAvatarHoverTooltip[] tooltips = UnityEngine.Object.FindObjectsByType<PlayerAvatarHoverTooltip>(FindObjectsInactive.Include);
        foreach (PlayerAvatarHoverTooltip tip in tooltips)
        {
            if (tip == null) continue;
            string inferred = tip.InferExpectedPlayerName();
            bool match = tip.targetPlayer == player ||
                         (!string.IsNullOrWhiteSpace(inferred) && string.Equals(inferred.Trim(), pName, StringComparison.OrdinalIgnoreCase));

            if (match)
            {
                Image img = tip.avatarImage != null ? tip.avatarImage : tip.GetComponent<Image>();
                if (img != null && img != leftAvatarImage && img != rightAvatarImage && img != incomingPopupAvatarImage)
                {
                    return img;
                }
            }
        }

        TMP_Text[] allTexts = UnityEngine.Object.FindObjectsByType<TMP_Text>(FindObjectsInactive.Include);
        foreach (TMP_Text tmp in allTexts)
        {
            if (tmp == null || string.IsNullOrWhiteSpace(tmp.text)) continue;
            if (tmp == leftNameText || tmp == rightNameText) continue;

            string raw = tmp.text.Trim();
            int colonIdx = raw.IndexOf(':');
            string prefix = colonIdx > 0 ? raw.Substring(0, colonIdx).Trim() : raw;

            if (string.Equals(prefix, pName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(raw, pName, StringComparison.OrdinalIgnoreCase))
            {
                Transform row = tmp.transform.parent;
                if (row != null)
                {
                    Image[] rowImages = row.GetComponentsInChildren<Image>(true);
                    foreach (Image rImg in rowImages)
                    {
                        if (rImg == null || rImg == leftAvatarImage || rImg == rightAvatarImage || rImg == incomingPopupAvatarImage)
                            continue;
                        if (rImg.gameObject == tmp.gameObject) continue;
                        if (rImg.GetComponent<TMP_Text>() != null) continue;
                        return rImg;
                    }
                }
            }
        }

        return null;
    }

    private Sprite GetResolvedPhotoForPlayer(PlayerController player)
    {
        if (player == null) return null;

        if (TradeManager.Instance != null)
        {
            Sprite managerPhoto = TradeManager.Instance.GetPlayerAvatar(player);
            if (managerPhoto != null) return managerPhoto;
        }

        Image rowAvatar = FindRowAvatarImageForPlayer(player);
        if (rowAvatar != null && rowAvatar.sprite != null &&
            rowAvatar.sprite != runtimeCircleSprite && rowAvatar.sprite != runtimeWhiteSprite)
        {
            return rowAvatar.sprite;
        }

        return null;
    }

    private void BindMainTradeButton()
    {
        Button[] allButtons = UnityEngine.Object.FindObjectsByType<Button>(FindObjectsInactive.Include);
        foreach (Button btn in allButtons)
        {
            if (btn == null) continue;
            if (string.Equals(btn.gameObject.name, "Btn_Trade", StringComparison.OrdinalIgnoreCase))
            {
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(OpenSelectPlayerPanel);
            }
        }
    }

    /// <summary>Compatibility: offers now come from the server. Forces a refresh from the replicated list.</summary>
    public void ReceiveIncomingTrade(
        PlayerController sender,
        int senderGivesIP,
        int senderAsksIP,
        List<TileData> senderGivesTiles,
        List<TileData> senderAsksTiles,
        string summaryText = "")
    {
        RebuildPendingOffersFromNetwork();
    }

    private void EnsureIncomingTradePopup()
    {
        if (incomingPopupRoot != null) return;

        Canvas targetCanvas = null;
        if (tradePanel != null) targetCanvas = tradePanel.GetComponentInParent<Canvas>();
        if (targetCanvas == null) targetCanvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
        if (targetCanvas == null) return;

        incomingPopupRoot = new GameObject("IncomingTradePopup");
        incomingPopupRoot.transform.SetParent(targetCanvas.transform, false);

        RectTransform rootRt = incomingPopupRoot.AddComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0.5f, 0.84f);
        rootRt.anchorMax = new Vector2(0.5f, 0.84f);
        rootRt.pivot = new Vector2(0.5f, 0.5f);
        rootRt.sizeDelta = new Vector2(460f, 136f);

        Image bg = incomingPopupRoot.AddComponent<Image>();
        bg.color = new Color(0.11f, 0.13f, 0.22f, 0.96f);

        GameObject avatarGo = new GameObject("SenderAvatar");
        avatarGo.transform.SetParent(incomingPopupRoot.transform, false);
        RectTransform avRt = avatarGo.AddComponent<RectTransform>();
        avRt.anchorMin = new Vector2(0f, 0.5f);
        avRt.anchorMax = new Vector2(0f, 0.5f);
        avRt.pivot = new Vector2(0f, 0.5f);
        avRt.anchoredPosition = new Vector2(16f, 10f);
        avRt.sizeDelta = new Vector2(54f, 54f);
        incomingPopupAvatarImage = avatarGo.AddComponent<Image>();

        GameObject titleGo = new GameObject("PopupTitle");
        titleGo.transform.SetParent(incomingPopupRoot.transform, false);
        RectTransform tRt = titleGo.AddComponent<RectTransform>();
        tRt.anchorMin = new Vector2(0f, 1f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.pivot = new Vector2(0f, 1f);
        tRt.offsetMin = new Vector2(82f, -40f);
        tRt.offsetMax = new Vector2(-16f, -10f);
        incomingPopupTitleText = titleGo.AddComponent<TextMeshProUGUI>();
        incomingPopupTitleText.fontSize = 19f;
        incomingPopupTitleText.fontStyle = FontStyles.Bold;
        incomingPopupTitleText.color = new Color(0.55f, 0.85f, 1f, 1f);

        GameObject bodyGo = new GameObject("PopupBody");
        bodyGo.transform.SetParent(incomingPopupRoot.transform, false);
        RectTransform bRt = bodyGo.AddComponent<RectTransform>();
        bRt.anchorMin = new Vector2(0f, 0f);
        bRt.anchorMax = new Vector2(1f, 1f);
        bRt.pivot = new Vector2(0f, 1f);
        bRt.offsetMin = new Vector2(82f, 44f);
        bRt.offsetMax = new Vector2(-16f, -40f);
        incomingPopupBodyText = bodyGo.AddComponent<TextMeshProUGUI>();
        incomingPopupBodyText.fontSize = 15f;
        incomingPopupBodyText.color = Color.white;
        incomingPopupBodyText.textWrappingMode = TextWrappingModes.Normal;

        GameObject viewBtnGo = new GameObject("ViewTradesButton");
        viewBtnGo.transform.SetParent(incomingPopupRoot.transform, false);
        RectTransform vRt = viewBtnGo.AddComponent<RectTransform>();
        vRt.anchorMin = new Vector2(0.5f, 0f);
        vRt.anchorMax = new Vector2(0.5f, 0f);
        vRt.pivot = new Vector2(0.5f, 0f);
        vRt.anchoredPosition = new Vector2(-72f, 10f);
        vRt.sizeDelta = new Vector2(124f, 30f);

        Image vImg = viewBtnGo.AddComponent<Image>();
        vImg.color = new Color(0.24f, 0.62f, 0.38f, 1f);
        Button vBtn = viewBtnGo.AddComponent<Button>();
        vBtn.targetGraphic = vImg;
        vBtn.onClick.AddListener(() =>
        {
            HideIncomingTradePopup();
            if (PlayerActionsAndTabUI.Instance != null)
            {
                PlayerActionsAndTabUI.Instance.OpenPendingTradesPanel();
            }
        });

        GameObject vTxtGo = new GameObject("Label");
        vTxtGo.transform.SetParent(viewBtnGo.transform, false);
        RectTransform vtRt = vTxtGo.AddComponent<RectTransform>();
        vtRt.anchorMin = Vector2.zero;
        vtRt.anchorMax = Vector2.one;
        vtRt.sizeDelta = Vector2.zero;
        TMP_Text vTmp = vTxtGo.AddComponent<TextMeshProUGUI>();
        vTmp.text = "View Trades";
        vTmp.fontSize = 14f;
        vTmp.fontStyle = FontStyles.Bold;
        vTmp.color = Color.white;
        vTmp.alignment = TextAlignmentOptions.Center;

        GameObject dismissBtnGo = new GameObject("DismissPopupButton");
        dismissBtnGo.transform.SetParent(incomingPopupRoot.transform, false);
        RectTransform dRt = dismissBtnGo.AddComponent<RectTransform>();
        dRt.anchorMin = new Vector2(0.5f, 0f);
        dRt.anchorMax = new Vector2(0.5f, 0f);
        dRt.pivot = new Vector2(0.5f, 0f);
        dRt.anchoredPosition = new Vector2(72f, 10f);
        dRt.sizeDelta = new Vector2(110f, 30f);

        Image dImg = dismissBtnGo.AddComponent<Image>();
        dImg.color = new Color(0.75f, 0.25f, 0.28f, 1f);
        Button dBtn = dismissBtnGo.AddComponent<Button>();
        dBtn.targetGraphic = dImg;
        dBtn.onClick.AddListener(HideIncomingTradePopup);

        GameObject dTxtGo = new GameObject("Label");
        dTxtGo.transform.SetParent(dismissBtnGo.transform, false);
        RectTransform dtRt = dTxtGo.AddComponent<RectTransform>();
        dtRt.anchorMin = Vector2.zero;
        dtRt.anchorMax = Vector2.one;
        dtRt.sizeDelta = Vector2.zero;
        TMP_Text dTmp = dTxtGo.AddComponent<TextMeshProUGUI>();
        dTmp.text = "Dismiss";
        dTmp.fontSize = 14f;
        dTmp.fontStyle = FontStyles.Bold;
        dTmp.color = Color.white;
        dTmp.alignment = TextAlignmentOptions.Center;

        incomingPopupRoot.SetActive(false);
    }

    public void ShowIncomingTradePopup(IncomingTradeOffer offer)
    {
        if (offer == null) return;
        EnsureIncomingTradePopup();
        if (incomingPopupRoot == null) return;

        string senderName = offer.sender != null && !string.IsNullOrWhiteSpace(offer.sender.playerName)
            ? offer.sender.playerName
            : (offer.sender != null ? offer.sender.name : "Player");

        if (incomingPopupTitleText != null)
            incomingPopupTitleText.text = $"New Trade Offer from {senderName}";

        if (incomingPopupBodyText != null)
            incomingPopupBodyText.text = offer.summaryText;

        if (incomingPopupAvatarImage != null)
        {
            if (!TryResolvePlayerAvatar(offer.sender, incomingPopupAvatarImage))
            {
                ApplyPlayerFallbackAvatar(offer.sender, incomingPopupAvatarImage);
            }
        }

        incomingPopupRoot.SetActive(true);
        incomingPopupRoot.transform.SetAsLastSibling();
    }

    public void HideIncomingTradePopup()
    {
        if (incomingPopupRoot != null)
            incomingPopupRoot.SetActive(false);
    }

    private void EnsurePlayerListReferences()
    {
        if (selectPlayerPanel == null)
        {
            Transform[] allTransforms = UnityEngine.Object.FindObjectsByType<Transform>(FindObjectsInactive.Include);
            foreach (Transform t in allTransforms)
            {
                if (t != null && t.name.IndexOf("SelectTradePlayer", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    selectPlayerPanel = t.gameObject;
                    break;
                }
            }
        }

        if (playerListContent == null && selectPlayerPanel != null)
        {
            Transform[] children = selectPlayerPanel.GetComponentsInChildren<Transform>(true);
            foreach (Transform child in children)
            {
                if (child == selectPlayerPanel.transform) continue;
                if (child.name.IndexOf("PlayerList", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    child.name.IndexOf("Player List", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    child.name.IndexOf("Content", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    playerListContent = child;
                    break;
                }
            }

            if (playerListContent == null)
            {
                GameObject listGo = new GameObject("PlayerListContent");
                listGo.transform.SetParent(selectPlayerPanel.transform, false);
                playerListContent = listGo.transform;
            }
        }

        if (playerListContent != null)
        {
            RectTransform listRt = playerListContent.GetComponent<RectTransform>();
            if (listRt != null)
            {
                listRt.anchorMin = new Vector2(0.5f, 0.5f);
                listRt.anchorMax = new Vector2(0.5f, 0.5f);
                listRt.pivot = new Vector2(0.5f, 0.5f);
                listRt.anchoredPosition = new Vector2(0f, -15f);
                listRt.sizeDelta = new Vector2(300f, 190f);
            }

            VerticalLayoutGroup vlg = playerListContent.GetComponent<VerticalLayoutGroup>();
            if (vlg == null) vlg = playerListContent.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 12f;
            vlg.padding = new RectOffset(0, 0, 4, 4);
            vlg.childAlignment = TextAnchor.MiddleCenter;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
        }

        if (playerButtonPrefab == null)
        {
            GameObject templateGo = new GameObject("RuntimePlayerButtonTemplate");
            templateGo.transform.SetParent(transform, false);
            templateGo.SetActive(false);

            RectTransform rt = templateGo.AddComponent<RectTransform>();
            rt.sizeDelta = new Vector2(260f, 42f);

            Image img = templateGo.AddComponent<Image>();
            img.color = new Color(0.22f, 0.45f, 0.78f, 1f);

            LayoutElement le = templateGo.AddComponent<LayoutElement>();
            le.preferredWidth = 260f;
            le.preferredHeight = 42f;

            Button btn = templateGo.AddComponent<Button>();
            btn.targetGraphic = img;

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(templateGo.transform, false);
            RectTransform txtRt = txtGo.AddComponent<RectTransform>();
            txtRt.anchorMin = Vector2.zero;
            txtRt.anchorMax = Vector2.one;
            txtRt.sizeDelta = Vector2.zero;

            TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
            tmp.text = "Player";
            tmp.fontSize = 18f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;

            playerButtonPrefab = templateGo;
        }
    }

    private void AlignSelectPlayerPopupLayout()
    {
        if (selectPlayerPanel == null) return;

        RectTransform panelRt = selectPlayerPanel.GetComponent<RectTransform>();
        if (panelRt != null)
        {
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.anchoredPosition = new Vector2(0f, 15f);
            if (panelRt.sizeDelta.x < 340f) panelRt.sizeDelta = new Vector2(360f, 380f);
        }

        if (closeSelectPlayerButton != null)
        {
            RectTransform closeRt = closeSelectPlayerButton.GetComponent<RectTransform>();
            if (closeRt != null)
            {
                closeRt.anchorMin = new Vector2(0.5f, 0.5f);
                closeRt.anchorMax = new Vector2(0.5f, 0.5f);
                closeRt.pivot = new Vector2(0.5f, 0.5f);
                closeRt.sizeDelta = new Vector2(220f, 40f);
                closeRt.anchoredPosition = new Vector2(0f, -150f);
            }
        }
    }

    private Sprite GetCircleSprite()
    {
        if (runtimeCircleSprite != null) return runtimeCircleSprite;

        const int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float radius = size * 0.5f;
        float center = radius - 0.5f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - center;
                float dy = y - center;
                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(radius - dist);
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, alpha));
            }
        }
        tex.Apply();

        runtimeCircleSprite = Sprite.Create(
            tex,
            new Rect(0, 0, size, size),
            new Vector2(0.5f, 0.5f),
            100f,
            0,
            SpriteMeshType.FullRect
        );
        return runtimeCircleSprite;
    }

    private void ApplyPlayerFallbackAvatar(PlayerController player, Image targetAvatar)
    {
        if (targetAvatar == null) return;

        Sprite fallback = defaultPlayerAvatar != null ? defaultPlayerAvatar : GetCircleSprite();
        Color tint = (player != null && player.playerColor.a > 0.05f)
            ? player.playerColor
            : new Color(0.32f, 0.55f, 0.88f, 1f);

        targetAvatar.sprite = fallback;
        targetAvatar.material = null;
        targetAvatar.color = tint;
        targetAvatar.type = Image.Type.Simple;
        targetAvatar.preserveAspect = true;
        targetAvatar.gameObject.SetActive(true);
    }

    private bool TryResolvePlayerAvatar(PlayerController player, Image targetAvatar)
    {
        if (player == null || targetAvatar == null) return false;

        Sprite resolvedPhoto = GetResolvedPhotoForPlayer(player);
        if (resolvedPhoto != null)
        {
            ApplyPhotoToAvatarImage(targetAvatar, resolvedPhoto);
            return true;
        }

        return false;
    }

    private void CleanStrayTextArtifactsOnLeftEdge()
    {
        if (tradePanel == null) return;

        Transform parentTr = tradePanel.transform.parent;
        if (parentTr == null) return;

        for (int i = 0; i < parentTr.childCount; i++)
        {
            Transform child = parentTr.GetChild(i);
            if (child == null || child.gameObject == tradePanel) continue;

            TMP_Text[] texts = child.GetComponentsInChildren<TMP_Text>(true);
            foreach (TMP_Text t in texts)
            {
                if (t == null) continue;
                RectTransform tr = t.rectTransform;
                if (tr == null) continue;
                Vector3[] corners = new Vector3[4];
                tr.GetWorldCorners(corners);
                float centerX = (corners[0].x + corners[2].x) * 0.5f;
                if (centerX < Screen.width * 0.22f && !string.IsNullOrEmpty(t.text) && t.text.Length <= 24)
                {
                    if (string.Equals(t.text.Trim(), "Me", StringComparison.OrdinalIgnoreCase) ||
                        t.text.IndexOf("Trade", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        t.gameObject.SetActive(false);
                    }
                }
            }
        }
    }

    private Transform EnsureScrollableHeritageContainer(Transform currentContent, float sideX, string scrollName)
    {
        if (tradePanel == null) return null;

        Transform existingScrollTr = tradePanel.transform.Find(scrollName);
        GameObject scrollGo = existingScrollTr != null ? existingScrollTr.gameObject : null;
        RectTransform contentRt = null;

        if (scrollGo == null)
        {
            scrollGo = new GameObject(scrollName);
            scrollGo.transform.SetParent(tradePanel.transform, false);

            Image scrollBg = scrollGo.AddComponent<Image>();
            scrollBg.color = new Color(0.14f, 0.13f, 0.22f, 0.94f);

            Mask mask = scrollGo.AddComponent<Mask>();
            mask.showMaskGraphic = true;

            GameObject viewportGo = new GameObject("Viewport");
            viewportGo.transform.SetParent(scrollGo.transform, false);
            RectTransform vpRt = viewportGo.AddComponent<RectTransform>();
            vpRt.anchorMin = Vector2.zero;
            vpRt.anchorMax = Vector2.one;
            vpRt.sizeDelta = Vector2.zero;

            GameObject contentGo = new GameObject("Content");
            contentGo.transform.SetParent(viewportGo.transform, false);
            contentRt = contentGo.AddComponent<RectTransform>();

            ScrollRect sr = scrollGo.AddComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = contentRt;
            sr.horizontal = false;
            sr.vertical = true;
            sr.scrollSensitivity = 32f;
            sr.movementType = ScrollRect.MovementType.Clamped;
        }
        else
        {
            Transform vpTr = scrollGo.transform.Find("Viewport");
            Transform cTr = vpTr != null ? vpTr.Find("Content") : null;
            contentRt = cTr != null ? cTr.GetComponent<RectTransform>() : null;

            if (contentRt == null && vpTr != null)
            {
                GameObject contentGo = new GameObject("Content");
                contentGo.transform.SetParent(vpTr, false);
                contentRt = contentGo.AddComponent<RectTransform>();
                ScrollRect sr = scrollGo.GetComponent<ScrollRect>();
                if (sr != null) sr.content = contentRt;
            }
        }

        scrollGo.SetActive(true);

        RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
        if (scrollRt != null)
        {
            scrollRt.anchorMin = new Vector2(0.5f, 0.5f);
            scrollRt.anchorMax = new Vector2(0.5f, 0.5f);
            scrollRt.pivot = new Vector2(0.5f, 0.5f);
            scrollRt.sizeDelta = new Vector2(304f, 238f);
            scrollRt.anchoredPosition = new Vector2(sideX, -66f);
        }

        if (contentRt != null)
        {
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.anchoredPosition = Vector2.zero;
            contentRt.sizeDelta = new Vector2(0f, 0f);

            VerticalLayoutGroup pvlg = contentRt.GetComponent<VerticalLayoutGroup>();
            if (pvlg == null) pvlg = contentRt.gameObject.AddComponent<VerticalLayoutGroup>();
            pvlg.spacing = 10f;
            pvlg.padding = new RectOffset(8, 8, 8, 8);
            pvlg.childAlignment = TextAnchor.UpperCenter;
            pvlg.childControlWidth = true;
            pvlg.childControlHeight = false;
            pvlg.childForceExpandWidth = true;
            pvlg.childForceExpandHeight = false;

            ContentSizeFitter csf = contentRt.GetComponent<ContentSizeFitter>();
            if (csf == null) csf = contentRt.gameObject.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        }

        if (currentContent != null && !currentContent.IsChildOf(scrollGo.transform))
        {
            currentContent.gameObject.SetActive(false);
        }

        return contentRt;
    }

    private void LayoutTradeSideControls(
        bool isLeft,
        TMP_Text nameText,
        Image avatarImage,
        Slider slider,
        TMP_Text valueText,
        TMP_Text maxText,
        ref Transform propertyContainer)
    {
        float columnCenterX = isLeft ? -168f : 168f;

        if (avatarImage != null)
        {
            RectTransform aRt = avatarImage.GetComponent<RectTransform>();
            if (aRt != null)
            {
                aRt.anchorMin = new Vector2(0.5f, 0.5f);
                aRt.anchorMax = new Vector2(0.5f, 0.5f);
                aRt.pivot = new Vector2(0.5f, 0.5f);
                aRt.sizeDelta = new Vector2(40f, 40f);
                aRt.anchoredPosition = new Vector2(columnCenterX - 70f, 166f);
            }
            avatarImage.type = Image.Type.Simple;
            avatarImage.preserveAspect = true;
        }

        if (nameText != null)
        {
            RectTransform nRt = nameText.GetComponent<RectTransform>();
            if (nRt != null)
            {
                nRt.anchorMin = new Vector2(0.5f, 0.5f);
                nRt.anchorMax = new Vector2(0.5f, 0.5f);
                nRt.pivot = new Vector2(0.5f, 0.5f);
                nRt.sizeDelta = new Vector2(160f, 36f);
                nRt.anchoredPosition = new Vector2(columnCenterX + 34f, 166f);
            }
            nameText.alignment = TextAlignmentOptions.Left;
            nameText.fontSize = 22f;
            nameText.fontStyle = FontStyles.Bold;
            nameText.color = Color.white;
        }

        float sliderCenterX = columnCenterX - 18f;
        float sliderWidth = 176f;

        if (slider != null)
        {
            LayoutGroup lg = slider.GetComponent<LayoutGroup>();
            if (lg != null) lg.enabled = false;

            RectTransform sRt = slider.GetComponent<RectTransform>();
            if (sRt != null)
            {
                sRt.localScale = Vector3.one;
                sRt.anchorMin = new Vector2(0.5f, 0.5f);
                sRt.anchorMax = new Vector2(0.5f, 0.5f);
                sRt.pivot = new Vector2(0.5f, 0.5f);
                sRt.sizeDelta = new Vector2(sliderWidth, 24f);
                sRt.anchoredPosition = new Vector2(sliderCenterX, 118f);
            }

            Transform bgTr = slider.transform.Find("Background");
            if (bgTr != null)
            {
                RectTransform bgRt = bgTr.GetComponent<RectTransform>();
                if (bgRt != null)
                {
                    bgRt.localScale = Vector3.one;
                    bgRt.anchorMin = new Vector2(0f, 0.35f);
                    bgRt.anchorMax = new Vector2(1f, 0.65f);
                    bgRt.offsetMin = Vector2.zero;
                    bgRt.offsetMax = Vector2.zero;
                }
                Image bgImg = bgTr.GetComponent<Image>();
                if (bgImg != null) bgImg.color = new Color(0.25f, 0.28f, 0.38f, 1f);
            }

            Transform fillAreaTr = slider.transform.Find("Fill Area");
            if (fillAreaTr != null)
            {
                RectTransform faRt = fillAreaTr.GetComponent<RectTransform>();
                if (faRt != null)
                {
                    faRt.localScale = Vector3.one;
                    faRt.anchorMin = new Vector2(0f, 0.35f);
                    faRt.anchorMax = new Vector2(1f, 0.65f);
                    faRt.offsetMin = new Vector2(4f, 0f);
                    faRt.offsetMax = new Vector2(-10f, 0f);
                }

                Transform fillTr = fillAreaTr.Find("Fill");
                if (fillTr != null)
                {
                    RectTransform fRt = fillTr.GetComponent<RectTransform>();
                    if (fRt != null)
                    {
                        fRt.localScale = Vector3.one;
                        fRt.anchorMin = new Vector2(0f, 0.35f);
                        fRt.anchorMax = new Vector2(0f, 1f);
                        fRt.offsetMin = Vector2.zero;
                        fRt.offsetMax = new Vector2(8f, 0f);
                    }
                    Image fImg = fillTr.GetComponent<Image>();
                    if (fImg != null) fImg.color = new Color(0.45f, 0.40f, 0.92f, 1f);
                }
            }

            Transform handleAreaTr = slider.transform.Find("Handle Slide Area");
            if (handleAreaTr != null)
            {
                RectTransform haRt = handleAreaTr.GetComponent<RectTransform>();
                if (haRt != null)
                {
                    haRt.localScale = Vector3.one;
                    haRt.anchorMin = Vector2.zero;
                    haRt.anchorMax = Vector2.one;
                    haRt.offsetMin = new Vector2(9f, 0f);
                    haRt.offsetMax = new Vector2(-9f, 0f);
                }

                Transform handleTr = handleAreaTr.Find("Handle");
                if (handleTr != null)
                {
                    RectTransform hRt = handleTr.GetComponent<RectTransform>();
                    if (hRt != null)
                    {
                        hRt.localScale = Vector3.one;
                        hRt.anchorMin = new Vector2(0.5f, 0.5f);
                        hRt.anchorMax = new Vector2(0.5f, 0.5f);
                        hRt.pivot = new Vector2(0.5f, 0.5f);
                        hRt.sizeDelta = new Vector2(18f, 18f);
                    }
                    Image hImg = handleTr.GetComponent<Image>();
                    if (hImg != null)
                    {
                        hImg.sprite = GetCircleSprite();
                        hImg.type = Image.Type.Simple;
                        hImg.preserveAspect = true;
                        hImg.color = Color.white;
                    }
                }
            }
        }

        if (maxText != null)
        {
            RectTransform mRt = maxText.GetComponent<RectTransform>();
            if (mRt != null)
            {
                mRt.anchorMin = new Vector2(0.5f, 0.5f);
                mRt.anchorMax = new Vector2(0.5f, 0.5f);
                mRt.pivot = new Vector2(0f, 0.5f);
                mRt.sizeDelta = new Vector2(76f, 28f);
                mRt.anchoredPosition = new Vector2(sliderCenterX + (sliderWidth * 0.5f) + 10f, 118f);
            }
            maxText.alignment = TextAlignmentOptions.Left;
            maxText.fontSize = 18f;
            maxText.fontStyle = FontStyles.Bold;
            maxText.color = new Color(0.90f, 0.92f, 1f, 1f);
        }

        if (valueText != null)
        {
            RectTransform vRt = valueText.GetComponent<RectTransform>();
            if (vRt != null)
            {
                vRt.anchorMin = new Vector2(0.5f, 0.5f);
                vRt.anchorMax = new Vector2(0.5f, 0.5f);
                vRt.pivot = new Vector2(0.5f, 0.5f);
                vRt.sizeDelta = new Vector2(124f, 32f);
                vRt.anchoredPosition = new Vector2(sliderCenterX, 78f);
            }
            valueText.alignment = TextAlignmentOptions.Center;
            valueText.fontSize = 20f;
            valueText.fontStyle = FontStyles.Bold;
            valueText.color = Color.white;

            Image valBg = valueText.GetComponentInParent<Image>();
            if (valBg != null && valBg.gameObject != slider?.gameObject && valBg.gameObject != tradePanel)
            {
                valBg.color = new Color(0.25f, 0.24f, 0.38f, 0.90f);
            }
        }

        propertyContainer = EnsureScrollableHeritageContainer(
            propertyContainer,
            columnCenterX,
            isLeft ? "LeftHeritageScrollView" : "RightHeritageScrollView"
        );
    }

    private void SetLargeButtonTransform(Button btn, string label, float posX, float posY = -216f, float width = 180f, float height = 48f)
    {
        if (btn == null) return;

        btn.gameObject.SetActive(true);

        RectTransform rt = btn.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.localScale = Vector3.one;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(width, height);
            rt.anchoredPosition = new Vector2(posX, posY);
        }

        Image img = btn.GetComponent<Image>();
        if (img != null)
        {
            img.color = Color.white;
        }

        TMP_Text tmp = btn.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            tmp.text = label;
            tmp.fontSize = 18f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = new Color(0.12f, 0.12f, 0.16f, 1f);
            tmp.alignment = TextAlignmentOptions.Center;
        }
    }

    private void EnsureTradePanelLayout()
    {
        if (tradePanel == null) return;

        CleanStrayTextArtifactsOnLeftEdge();

        RectTransform panelRt = tradePanel.GetComponent<RectTransform>();
        if (panelRt != null)
        {
            panelRt.anchorMin = new Vector2(0.5f, 0.5f);
            panelRt.anchorMax = new Vector2(0.5f, 0.5f);
            panelRt.pivot = new Vector2(0.5f, 0.5f);
            panelRt.anchoredPosition = new Vector2(0f, 20f);
            if (panelRt.sizeDelta.x < 700f) panelRt.sizeDelta = new Vector2(730f, 535f);
            if (panelRt.sizeDelta.y < 515f) panelRt.sizeDelta = new Vector2(730f, 535f);
        }

        Image panelBg = tradePanel.GetComponent<Image>();
        if (panelBg != null)
        {
            panelBg.color = new Color(0.10f, 0.09f, 0.16f, 0.96f);
        }

        if (tradeHeaderText != null)
        {
            RectTransform hRt = tradeHeaderText.GetComponent<RectTransform>();
            if (hRt != null)
            {
                hRt.anchorMin = new Vector2(0.5f, 0.5f);
                hRt.anchorMax = new Vector2(0.5f, 0.5f);
                hRt.pivot = new Vector2(0.5f, 0.5f);
                hRt.sizeDelta = new Vector2(400f, 40f);
                hRt.anchoredPosition = new Vector2(0f, 232f);
            }
            tradeHeaderText.text = "Create a trade";
            tradeHeaderText.fontSize = 24f;
            tradeHeaderText.fontStyle = FontStyles.Bold;
            tradeHeaderText.alignment = TextAlignmentOptions.Center;
            tradeHeaderText.color = Color.white;
        }

        LayoutTradeSideControls(
            true,
            leftNameText,
            leftAvatarImage,
            leftIpSlider,
            leftIpValueText,
            leftIpMaxText,
            ref leftPropertyListContent
        );

        LayoutTradeSideControls(
            false,
            rightNameText,
            rightAvatarImage,
            rightIpSlider,
            rightIpValueText,
            rightIpMaxText,
            ref rightPropertyListContent
        );

        SetLargeButtonTransform(sendTradeButton, "Send trade", -163f, -216f, 180f, 48f);
        SetLargeButtonTransform(closeTradeButton, "Close Trade", 163f, -216f, 180f, 48f);
    }

    private Sprite GetFallbackSprite()
    {
        if (defaultPropertyAvatar != null) return defaultPropertyAvatar;
        if (defaultPlayerAvatar != null) return defaultPlayerAvatar;

        if (runtimeWhiteSprite == null)
        {
            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
            tex.Apply();
            runtimeWhiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f));
        }
        return runtimeWhiteSprite;
    }

    private void ApplyVisualToImage(Image targetImage, Sprite sprite, Material mat, Color badgeColor, Sprite fallbackSprite)
    {
        if (targetImage == null) return;

        Sprite chosenSprite = sprite != null ? sprite : fallbackSprite;
        if (chosenSprite != null)
        {
            targetImage.sprite = chosenSprite;
            targetImage.preserveAspect = true;
        }

        if (mat != null)
        {
            targetImage.material = mat;
            if (badgeColor.a > 0.001f)
            {
                targetImage.color = badgeColor;
            }
            else
            {
                Color matCol = Color.white;
                if (mat.HasProperty("_BaseColor")) matCol = mat.GetColor("_BaseColor");
                else if (mat.HasProperty("_Color")) matCol = mat.GetColor("_Color");
                targetImage.color = matCol.a > 0.001f ? matCol : Color.white;
            }
        }
        else
        {
            targetImage.material = null;
            targetImage.color = badgeColor.a > 0.001f ? badgeColor : Color.white;
        }

        targetImage.gameObject.SetActive(targetImage.sprite != null || mat != null || badgeColor.a > 0.001f);
    }

    private ZoneAvatarEntry FindZoneAvatarEntry(TileData tile)
    {
        if (tile == null || zoneAvatars == null || zoneAvatars.Count == 0) return null;

        int id = tile.zoneID;
        string rawKey = NormalizeZoneKey(tile.GetZoneKey());

        foreach (ZoneAvatarEntry entry in zoneAvatars)
        {
            if (entry == null) continue;
            if (id > 0 && entry.zoneID == id) return entry;
        }

        if (!string.IsNullOrEmpty(rawKey))
        {
            foreach (ZoneAvatarEntry entry in zoneAvatars)
            {
                if (entry == null) continue;
                if (!string.IsNullOrEmpty(entry.zoneKey) && NormalizeZoneKey(entry.zoneKey) == rawKey)
                    return entry;
            }
        }

        if (id >= 1 && id <= zoneAvatars.Count)
        {
            ZoneAvatarEntry positional = zoneAvatars[id - 1];
            if (positional != null && positional.zoneID == 0 && string.IsNullOrWhiteSpace(positional.zoneKey))
                return positional;
        }

        return null;
    }

    private static string NormalizeZoneKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return string.Empty;
        return key.Trim().Replace(" ", "_").Replace("-", "_").ToLowerInvariant();
    }

    public void OpenSelectPlayerPanel()
    {
        EnsurePlayerListReferences();
        AlignSelectPlayerPopupLayout();

        if (TradeManager.Instance == null)
        {
            Debug.LogWarning("[TradePanelUI] TradeManager.Instance is null!");
            return;
        }

        localPlayer = PlayerController.Local;
        if (localPlayer == null)
        {
            Debug.LogWarning("[TradePanelUI] Local player (Me) not found!");
            return;
        }

        if (tradePanel != null) tradePanel.SetActive(false);
        if (selectPlayerPanel != null)
        {
            selectPlayerPanel.SetActive(true);
            selectPlayerPanel.transform.SetAsLastSibling();
        }

        if (playerListContent != null)
        {
            playerListContent.gameObject.SetActive(true);
            playerListContent.SetAsLastSibling();
        }

        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.HidePendingTradesPanel();
            PlayerActionsAndTabUI.Instance.EnsurePendingTradesButtonAbovePlayer1();
        }

        BuildPlayerList();
    }

    public void HideSelectPlayerPanel()
    {
        if (selectPlayerPanel != null)
            selectPlayerPanel.SetActive(false);
    }

    private static int GetPlayerOrderRank(PlayerController p)
    {
        if (p == null) return 999;
        string n = string.IsNullOrWhiteSpace(p.playerName) ? p.name : p.playerName;
        if (string.Equals(n, "Me", StringComparison.OrdinalIgnoreCase)) return 0;
        if (n.IndexOf("1", StringComparison.Ordinal) >= 0) return 1;
        if (n.IndexOf("2", StringComparison.Ordinal) >= 0) return 2;
        if (n.IndexOf("3", StringComparison.Ordinal) >= 0) return 3;
        return 100;
    }

    private void BuildPlayerList()
    {
        EnsurePlayerListReferences();
        AlignSelectPlayerPopupLayout();
        if (playerListContent == null || playerButtonPrefab == null || TradeManager.Instance == null) return;

        for (int i = playerListContent.childCount - 1; i >= 0; i--)
        {
            Transform child = playerListContent.GetChild(i);
            if (child != null && child.gameObject != playerButtonPrefab)
            {
                Destroy(child.gameObject);
            }
        }

        List<PlayerController> others = TradeManager.Instance.GetOtherPlayers(localPlayer);
        if (others == null || others.Count == 0)
        {
            PlayerController[] fallbackAll = UnityEngine.Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
            others = new List<PlayerController>();
            foreach (PlayerController p in fallbackAll)
            {
                if (p != null && p != localPlayer)
                    others.Add(p);
            }
        }

        others.Sort((a, b) => GetPlayerOrderRank(a).CompareTo(GetPlayerOrderRank(b)));

        foreach (PlayerController other in others)
        {
            if (other == null) continue;

            GameObject btnObj = Instantiate(playerButtonPrefab, playerListContent);
            btnObj.SetActive(true);

            RectTransform btnRt = btnObj.GetComponent<RectTransform>();
            if (btnRt != null)
            {
                btnRt.sizeDelta = new Vector2(260f, 40f);
            }

            LayoutElement le = btnObj.GetComponent<LayoutElement>();
            if (le == null) le = btnObj.AddComponent<LayoutElement>();
            le.preferredWidth = 260f;
            le.preferredHeight = 40f;

            TMP_Text tmp = btnObj.GetComponentInChildren<TMP_Text>(true);
            string displayName = string.IsNullOrEmpty(other.playerName) ? other.name : other.playerName;
            if (tmp != null)
            {
                tmp.text = $"{displayName} ({other.currentIP} IP)";
                tmp.alignment = TextAlignmentOptions.Center;
            }
            else
            {
                Text legacyTxt = btnObj.GetComponentInChildren<Text>(true);
                if (legacyTxt != null)
                {
                    legacyTxt.text = $"{displayName} ({other.currentIP} IP)";
                    legacyTxt.alignment = TextAnchor.MiddleCenter;
                }
            }

            Button btn = btnObj.GetComponent<Button>();
            if (btn != null)
            {
                btn.interactable = true;
                PlayerController capturedTarget = other;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => OpenTradeWithPlayer(capturedTarget));
            }
        }

        Canvas.ForceUpdateCanvases();
        if (playerListContent is RectTransform listRt)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(listRt);
        }

        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.EnsurePendingTradesButtonAbovePlayer1();
        }
    }

    public void OpenTradeWithPlayer(PlayerController other)
    {
        if (other == null) return;

        localPlayer = PlayerController.Local;
        if (localPlayer == null) return;

        isNegotiatingExistingOffer = false;
        activeNegotiationOffer = null;
        targetPlayer = other;

        selectedMyProperties.Clear();
        selectedTargetProperties.Clear();

        HideSelectPlayerPanel();
        HideIncomingTradePopup();
        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.HidePendingTradesPanel();
        }

        if (tradePanel != null)
        {
            tradePanel.SetActive(true);
            tradePanel.transform.SetAsLastSibling();
        }

        EnsureTradePanelLayout();

        if (tradeHeaderText != null)
            tradeHeaderText.text = "Create a trade";

        if (statusText != null)
            statusText.text = "Select IP / Heritages & click Send trade";

        RefreshTradePanelUI();
        ResetSlidersToDefault();
    }

    public void HideTradePanel()
    {
        if (tradePanel != null)
            tradePanel.SetActive(false);

        isNegotiatingExistingOffer = false;
        activeNegotiationOffer = null;
    }

    private void ResetSlidersToDefault()
    {
        isUpdatingSliders = true;

        if (leftIpSlider != null)
        {
            leftIpSlider.minValue = 0;
            leftIpSlider.maxValue = localPlayer != null ? Mathf.Max(0, localPlayer.currentIP) : 0;
            leftIpSlider.wholeNumbers = true;
            leftIpSlider.value = leftIpSlider.minValue;
        }

        if (rightIpSlider != null)
        {
            rightIpSlider.minValue = 0;
            rightIpSlider.maxValue = targetPlayer != null ? Mathf.Max(0, targetPlayer.currentIP) : 0;
            rightIpSlider.wholeNumbers = true;
            rightIpSlider.value = rightIpSlider.minValue;
        }

        isUpdatingSliders = false;
        UpdateIpLabels();
    }

    private void RefreshTradePanelUI()
    {
        if (localPlayer == null || targetPlayer == null) return;

        EnsureTradePanelLayout();

        if (leftNameText != null)
            leftNameText.text = string.IsNullOrEmpty(localPlayer.playerName) ? "Me" : localPlayer.playerName;

        if (rightNameText != null)
            rightNameText.text = string.IsNullOrEmpty(targetPlayer.playerName) ? targetPlayer.name : targetPlayer.playerName;

        if (!TryResolvePlayerAvatar(localPlayer, leftAvatarImage))
        {
            ApplyPlayerFallbackAvatar(localPlayer, leftAvatarImage);
        }

        if (!TryResolvePlayerAvatar(targetPlayer, rightAvatarImage))
        {
            ApplyPlayerFallbackAvatar(targetPlayer, rightAvatarImage);
        }

        isUpdatingSliders = true;

        if (leftIpSlider != null)
        {
            leftIpSlider.minValue = 0;
            leftIpSlider.maxValue = Mathf.Max(0, localPlayer.currentIP);
            leftIpSlider.wholeNumbers = true;
            leftIpSlider.value = Mathf.Clamp(leftIpSlider.value, 0, leftIpSlider.maxValue);
        }

        if (rightIpSlider != null)
        {
            rightIpSlider.minValue = 0;
            rightIpSlider.maxValue = Mathf.Max(0, targetPlayer.currentIP);
            rightIpSlider.wholeNumbers = true;
            rightIpSlider.value = Mathf.Clamp(rightIpSlider.value, 0, rightIpSlider.maxValue);
        }

        isUpdatingSliders = false;

        UpdateIpLabels();
        RebuildPropertyLists();
        UpdateZonePreviewDisplays();
    }

    private void OnLeftIpSliderChanged(float val)
    {
        if (isUpdatingSliders) return;
        UpdateIpLabels();
    }

    private void OnRightIpSliderChanged(float val)
    {
        if (isUpdatingSliders) return;
        UpdateIpLabels();
    }

    private void UpdateIpLabels()
    {
        int giveIp = leftIpSlider != null ? Mathf.RoundToInt(leftIpSlider.value) : 0;
        int askIp = rightIpSlider != null ? Mathf.RoundToInt(rightIpSlider.value) : 0;

        if (leftIpValueText != null) leftIpValueText.text = $"{giveIp} IP";
        if (leftIpMaxText != null && localPlayer != null) leftIpMaxText.text = $"{localPlayer.currentIP}";

        if (rightIpValueText != null) rightIpValueText.text = $"{askIp} IP";
        if (rightIpMaxText != null && targetPlayer != null) rightIpMaxText.text = $"{targetPlayer.currentIP}";
    }

    private string lastOwnershipSignature = "";

    private string OwnershipSignature()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        string a = localPlayer != null ? localPlayer.playerName : "";
        string b = targetPlayer != null ? targetPlayer.playerName : "";
        sb.Append(a).Append('|').Append(b).Append('|');
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(t.ownerName)) continue;
            if (t.ownerName == a || t.ownerName == b) sb.Append(t.boardIndex).Append(t.ownerName == a ? 'L' : 'R');
        }
        return sb.ToString();
    }

    private void RebuildPropertyLists()
    {
        lastOwnershipSignature = OwnershipSignature();
        BuildPropertyButtonsForPlayer(
            localPlayer,
            leftPropertyListContent,
            selectedMyProperties,
            myPropertyButtons,
            true
        );

        BuildPropertyButtonsForPlayer(
            targetPlayer,
            rightPropertyListContent,
            selectedTargetProperties,
            targetPropertyButtons,
            false
        );
    }

    private string FormatHeritageDisplayName(TileData tile)
    {
        if (tile == null) return "Heritage";
        string baseName = string.IsNullOrWhiteSpace(tile.tileName) ? "Heritage" : tile.tileName.Trim();
        string zoneStr = !string.IsNullOrWhiteSpace(tile.GetZoneKey())
            ? tile.GetZoneKey().Trim()
            : (tile.zoneID > 0 ? $"District {tile.zoneID}" : "");

        if (!string.IsNullOrEmpty(zoneStr))
        {
            return $"{baseName} ({zoneStr})";
        }
        return baseName;
    }

    private void BuildPropertyButtonsForPlayer(
        PlayerController owner,
        Transform container,
        List<TileData> selectedList,
        Dictionary<TileData, Button> buttonMap,
        bool isMine)
    {
        buttonMap.Clear();
        if (container == null || owner == null || TradeManager.Instance == null) return;

        for (int i = container.childCount - 1; i >= 0; i--)
        {
            Transform child = container.GetChild(i);
            if (child != null) Destroy(child.gameObject);
        }

        List<TileData> ownedTiles = TradeManager.Instance.GetOwnedProperties(owner);
        selectedList.RemoveAll(t => !ownedTiles.Contains(t));

        if (ownedTiles.Count == 0)
        {
            GameObject emptyGo = new GameObject("EmptyHeritageLabel");
            emptyGo.transform.SetParent(container, false);
            LayoutElement emptyLe = emptyGo.AddComponent<LayoutElement>();
            emptyLe.preferredHeight = 40f;
            TextMeshProUGUI emptyTmp = emptyGo.AddComponent<TextMeshProUGUI>();
            emptyTmp.text = "No Heritages owned";
            emptyTmp.fontSize = 16f;
            emptyTmp.color = new Color(0.82f, 0.85f, 0.90f, 1f);
            emptyTmp.alignment = TextAlignmentOptions.Center;
            UpdateZonePreviewDisplays();
            return;
        }

        foreach (TileData tile in ownedTiles)
        {
            if (tile == null) continue;

            GameObject btnObj = propertyButtonPrefab != null
                ? Instantiate(propertyButtonPrefab, container)
                : CreateFallbackPropertyButton(container);

            btnObj.SetActive(true);

            LayoutElement btnLe = btnObj.GetComponent<LayoutElement>();
            if (btnLe == null) btnLe = btnObj.AddComponent<LayoutElement>();
            btnLe.preferredHeight = 48f;

            TMP_Text tmp = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (tmp != null)
            {
                tmp.text = FormatHeritageDisplayName(tile);
                tmp.fontSize = 16.5f;
                tmp.fontStyle = FontStyles.Bold;
            }

            Image[] images = btnObj.GetComponentsInChildren<Image>(true);
            if (images.Length >= 2)
            {
                ZoneAvatarEntry entry = FindZoneAvatarEntry(tile);
                if (entry != null)
                {
                    ApplyVisualToImage(images[1], entry.avatarSprite, entry.avatarMaterial, entry.badgeColor, GetFallbackSprite());
                }
                else
                {
                    ApplyVisualToImage(images[1], defaultPropertyAvatar, null, Color.white, GetFallbackSprite());
                }
            }

            Button btn = btnObj.GetComponent<Button>();
            if (btn != null)
            {
                TileData capturedTile = tile;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => TogglePropertySelection(capturedTile, selectedList, isMine));
                buttonMap[tile] = btn;
            }

            RefreshSinglePropertyButtonVisual(tile, selectedList.Contains(tile), buttonMap);
        }

        Canvas.ForceUpdateCanvases();
        if (container is RectTransform cRt)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(cRt);
        }

        UpdateZonePreviewDisplays();
    }

    private GameObject CreateFallbackPropertyButton(Transform parent)
    {
        GameObject go = new GameObject("HeritageItemBtn");
        go.transform.SetParent(parent, false);

        RectTransform rt = go.AddComponent<RectTransform>();
        rt.sizeDelta = new Vector2(280f, 48f);

        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.22f, 0.25f, 0.32f, 1f);

        Button btn = go.AddComponent<Button>();
        btn.targetGraphic = bg;

        GameObject iconGo = new GameObject("ZoneIcon");
        iconGo.transform.SetParent(go.transform, false);
        RectTransform iconRt = iconGo.AddComponent<RectTransform>();
        iconRt.anchorMin = new Vector2(0f, 0.5f);
        iconRt.anchorMax = new Vector2(0f, 0.5f);
        iconRt.pivot = new Vector2(0f, 0.5f);
        iconRt.anchoredPosition = new Vector2(8f, 0f);
        iconRt.sizeDelta = new Vector2(30f, 30f);
        iconGo.AddComponent<Image>();

        GameObject txtGo = new GameObject("Label");
        txtGo.transform.SetParent(go.transform, false);
        RectTransform txtRt = txtGo.AddComponent<RectTransform>();
        txtRt.anchorMin = new Vector2(0f, 0f);
        txtRt.anchorMax = new Vector2(1f, 1f);
        txtRt.offsetMin = new Vector2(46f, 0f);
        txtRt.offsetMax = new Vector2(-8f, 0f);

        TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = 16.5f;
        tmp.fontStyle = FontStyles.Bold;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.MidlineLeft;

        return go;
    }

    private void TogglePropertySelection(TileData tile, List<TileData> selectedList, bool isMine)
    {
        if (tile == null) return;

        if (selectedList.Contains(tile))
            selectedList.Remove(tile);
        else
            selectedList.Add(tile);

        Dictionary<TileData, Button> map = isMine ? myPropertyButtons : targetPropertyButtons;
        RefreshSinglePropertyButtonVisual(tile, selectedList.Contains(tile), map);
        UpdateZonePreviewDisplays();
    }

    private void RefreshSinglePropertyButtonVisual(TileData tile, bool isSelected, Dictionary<TileData, Button> map)
    {
        if (tile == null || !map.TryGetValue(tile, out Button btn) || btn == null) return;

        Image img = btn.GetComponent<Image>();
        if (img != null)
        {
            img.color = isSelected
                ? new Color(0.40f, 0.35f, 0.88f, 1f)
                : new Color(0.22f, 0.25f, 0.32f, 1f);
        }
    }

    private void UpdateZonePreviewDisplays()
    {
        TileData focusLeft = selectedMyProperties.Count > 0 ? selectedMyProperties[selectedMyProperties.Count - 1] : null;
        if (focusLeft == null && localPlayer != null && TradeManager.Instance != null)
        {
            List<TileData> ownedLeft = TradeManager.Instance.GetOwnedProperties(localPlayer);
            if (ownedLeft.Count > 0) focusLeft = ownedLeft[0];
        }
        ApplyZonePreview(focusLeft, leftZoneLabelText, leftZoneIconImage);

        TileData focusRight = selectedTargetProperties.Count > 0 ? selectedTargetProperties[selectedTargetProperties.Count - 1] : null;
        if (focusRight == null && targetPlayer != null && TradeManager.Instance != null)
        {
            List<TileData> ownedRight = TradeManager.Instance.GetOwnedProperties(targetPlayer);
            if (ownedRight.Count > 0) focusRight = ownedRight[0];
        }
        ApplyZonePreview(focusRight, rightZoneLabelText, rightZoneIconImage);
    }

    private void ApplyZonePreview(TileData tile, TMP_Text labelText, Image iconImage)
    {
        if (tile == null)
        {
            if (labelText != null) labelText.text = "";
            if (iconImage != null) iconImage.gameObject.SetActive(false);
            return;
        }

        ZoneAvatarEntry entry = FindZoneAvatarEntry(tile);
        string zName = tile.zoneID > 0 ? $"Zone {tile.zoneID}" : tile.GetZoneKey();

        if (labelText != null)
            labelText.text = string.IsNullOrEmpty(zName) ? "" : zName;

        if (iconImage != null)
        {
            if (entry != null)
            {
                ApplyVisualToImage(iconImage, entry.avatarSprite, entry.avatarMaterial, entry.badgeColor, GetFallbackSprite());
            }
            else
            {
                ApplyVisualToImage(iconImage, defaultPropertyAvatar, null, Color.white, GetFallbackSprite());
            }
        }
    }

    public void OnClickSendTrade()
    {
        if (TradeManager.Instance == null) return;
        if (localPlayer == null) localPlayer = PlayerController.Local;
        if (localPlayer == null || targetPlayer == null) return;

        int giveIp = leftIpSlider != null ? Mathf.RoundToInt(leftIpSlider.value) : 0;
        int askIp = rightIpSlider != null ? Mathf.RoundToInt(rightIpSlider.value) : 0;

        if (giveIp == 0 && askIp == 0 && selectedMyProperties.Count == 0 && selectedTargetProperties.Count == 0)
        {
            if (statusText != null) statusText.text = "Please select at least IP or a heritage.";
            return;
        }

        int replaceId = (isNegotiatingExistingOffer && activeNegotiationOffer != null) ? activeNegotiationOffer.offerId : 0;

        bool sent = TradeManager.Instance.SendCounterOffer(
            localPlayer,
            targetPlayer,
            giveIp,
            askIp,
            new List<TileData>(selectedMyProperties),
            new List<TileData>(selectedTargetProperties),
            replaceId,
            out string resultMessage
        );

        if (statusText != null) statusText.text = resultMessage;

        if (sent)
        {
            isNegotiatingExistingOffer = false;
            activeNegotiationOffer = null;
            // The server answers through OnTradeResult (completed / saved as pending / rejected).
        }
    }

    public void AcceptOfferDirectly(IncomingTradeOffer offer)
    {
        if (offer == null || TradeManager.Instance == null) return;
        TradeManager.Instance.AcceptOffer(offer.offerId);
        HideIncomingTradePopup();
    }

    public void NegotiateOfferDirectly(IncomingTradeOffer offer)
    {
        if (offer == null) return;

        localPlayer = PlayerController.Local;
        targetPlayer = offer.sender;
        if (localPlayer == null || targetPlayer == null) return;

        isNegotiatingExistingOffer = true;
        activeNegotiationOffer = offer;

        selectedMyProperties.Clear();
        selectedMyProperties.AddRange(offer.senderAsksTiles);

        selectedTargetProperties.Clear();
        selectedTargetProperties.AddRange(offer.senderGivesTiles);

        HideSelectPlayerPanel();
        HideIncomingTradePopup();
        if (tradePanel != null)
        {
            tradePanel.SetActive(true);
            tradePanel.transform.SetAsLastSibling();
        }

        if (tradeHeaderText != null) tradeHeaderText.text = "Create a trade";

        RefreshTradePanelUI();

        isUpdatingSliders = true;
        if (leftIpSlider != null)
            leftIpSlider.value = Mathf.Clamp(offer.senderAsksIP, leftIpSlider.minValue, leftIpSlider.maxValue);
        if (rightIpSlider != null)
            rightIpSlider.value = Mathf.Clamp(offer.senderGivesIP, rightIpSlider.minValue, rightIpSlider.maxValue);
        isUpdatingSliders = false;

        UpdateIpLabels();
        RebuildPropertyLists();

        if (statusText != null)
            statusText.text = $"Negotiating with {targetPlayer.playerName} (Select IP / Heritages & click Send trade)";
    }

    public void RemoveOfferDirectly(IncomingTradeOffer offer)
    {
        if (offer == null || TradeManager.Instance == null) return;
        TradeManager.Instance.CancelOffer(offer.offerId);
    }
}