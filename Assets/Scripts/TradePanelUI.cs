using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TradePanelUI : MonoBehaviour
{
    [Serializable]
    public class DistrictAvatarEntry
    {
        public int districtID = 1;
        public string districtKey;
        public Sprite avatarSprite;
        public Material avatarMaterial;
        [Tooltip("设为透明(Alpha=0)即可仅显示 Sprite 或 Material，不叠加徽章底色")]
        public Color badgeColor = new Color(0.28f, 0.48f, 0.78f, 0f);
    }

    [Serializable]
    public class IncomingTradeOffer
    {
        public PlayerController sender;
        public int senderGivesIP;
        public int senderAsksIP;
        public List<TileData> senderGivesTiles = new List<TileData>();
        public List<TileData> senderAsksTiles = new List<TileData>();
        public string note;
        public bool isUnread = true;

        public string SummaryText
        {
            get
            {
                string who = GetPlayerLabel(sender);
                string gProp = FormatTilesWithDistrict(senderGivesTiles);
                string aProp = FormatTilesWithDistrict(senderAsksTiles);
                string tag = isUnread ? "[Pending] " : "[Reviewed] ";
                return $"{tag}{who}: Gives {senderGivesIP} IP{gProp} / Wants {senderAsksIP} IP{aProp}";
            }
        }
    }

    [Header("主界面 Trade 按钮与两个弹窗")]
    public Button openTradeButton;
    public GameObject selectPlayerPanel;
    public GameObject createTradePanel;

    [Header("Step 1: 选人弹窗")]
    public Transform playerListContent;
    public GameObject playerButtonPrefab;
    public Button closeSelectButton;

    [Header("Step 2: 交易弹窗（滑动条 + Property + 紧凑 Pending）")]
    public Button closeCreateButton;
    public Button sendTradeButton;
    public TMP_Text feedbackText;

    [Header("可选：外部交易历史文本")]
    public ScrollRect tradeInfoScrollRect;
    public RectTransform tradeInfoContent;
    public TMP_Text tradeInfoText;
    public float tradeInfoFontSize = 18f;

    [Header("紧凑 Pending Trade 列表")]
    public GameObject incomingOffersSection;
    public Transform incomingOffersContent;
    public GameObject incomingOfferItemPrefab;
    public float pendingItemFontSize = 18f;

    [Header("左侧（Me / 发起方）")]
    public TMP_Text leftNameText;
    public Image leftAvatarImage;
    public Slider leftIpSlider;
    public TMP_Text leftIpValueText;
    public TMP_Text leftIpMaxText;
    public TMP_Text leftDistrictLabelText;
    public Image leftDistrictIconImage;
    public Transform leftPropertyListContainer;

    [Header("右侧（选中的 Bot / 玩家）")]
    public TMP_Text rightNameText;
    public Image rightAvatarImage;
    public Slider rightIpSlider;
    public TMP_Text rightIpValueText;
    public TMP_Text rightIpMaxText;
    public TMP_Text rightDistrictLabelText;
    public Image rightDistrictIconImage;
    public Transform rightPropertyListContainer;

    [Header("Property 按钮与 District 1-11 配置")]
    public GameObject propertyButtonPrefab;
    [Tooltip("可配置 District 1 到 11 的 Material / Sprite / BadgeColor")]
    public List<DistrictAvatarEntry> districtAvatars = new List<DistrictAvatarEntry>();
    public Sprite defaultPropertyAvatar;
    public Material defaultPropertyMaterial;

    [Header("收到交易请求弹窗（中间弹出：Accept / Negotiate / Later / Decline）")]
    public GameObject incomingRequestPopup;
    public TMP_Text incomingTitleText;
    public TMP_Text incomingDetailText;
    public Button acceptTradeButton;
    public Button declineTradeButton;
    public Button negotiateTradeButton;

    [Header("交易面板排版设置")]
    public bool autoArrangeSliderPanel = true;
    public Vector2 sliderPanelSize = new Vector2(1520f, 800f);
    public float sideSpacingX = 480f;
    public Color sliderPanelColor = new Color(0x26 / 255f, 0x26 / 255f, 0x26 / 255f, 0.96f);
    public float sliderTextFontSize = 23f;

    [Header("可选：指定本地玩家（留空自动找名为 Me 的玩家）")]
    public PlayerController localPlayer;

    private PlayerController targetPlayer;
    private readonly List<GameObject> spawnedItems = new List<GameObject>();
    private readonly List<GameObject> spawnedOfferItems = new List<GameObject>();
    private readonly List<IncomingTradeOffer> pendingOffers = new List<IncomingTradeOffer>();
    private readonly StringBuilder tradeLogBuilder = new StringBuilder();
    private IncomingTradeOffer activePopupOffer;
    private bool isSubscribedToTradeEvents = false;
    private Sprite runtimeSolidWhiteSprite;

    private readonly List<TileData> leftAvailableTiles = new List<TileData>();
    private readonly List<TileData> rightAvailableTiles = new List<TileData>();
    private readonly HashSet<TileData> selectedLeftTiles = new HashSet<TileData>();
    private readonly HashSet<TileData> selectedRightTiles = new HashSet<TileData>();
    private readonly List<GameObject> spawnedLeftPropButtons = new List<GameObject>();
    private readonly List<GameObject> spawnedRightPropButtons = new List<GameObject>();

    private Sprite GetSolidWhiteSprite()
    {
        if (runtimeSolidWhiteSprite == null)
        {
            runtimeSolidWhiteSprite = Sprite.Create(
                Texture2D.whiteTexture,
                new Rect(0f, 0f, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height),
                new Vector2(0.5f, 0.5f)
            );
        }
        return runtimeSolidWhiteSprite;
    }

    private void Awake()
    {
        if (selectPlayerPanel != null) selectPlayerPanel.SetActive(false);
        if (createTradePanel != null) createTradePanel.SetActive(false);
        if (incomingRequestPopup != null) incomingRequestPopup.SetActive(false);

        if (autoArrangeSliderPanel)
        {
            ApplySliderPanelLayout();
        }

        if (openTradeButton != null) openTradeButton.onClick.AddListener(OpenSelectPlayer);
        if (closeSelectButton != null) closeSelectButton.onClick.AddListener(CloseAll);
        if (closeCreateButton != null) closeCreateButton.onClick.AddListener(CloseAll);
        if (sendTradeButton != null) sendTradeButton.onClick.AddListener(HandleSendTrade);

        if (acceptTradeButton != null) acceptTradeButton.onClick.AddListener(AcceptActiveOffer);
        if (declineTradeButton != null) declineTradeButton.onClick.AddListener(DeclineActiveOffer);
        if (negotiateTradeButton != null) negotiateTradeButton.onClick.AddListener(NegotiateActiveOffer);

        if (leftIpSlider != null) leftIpSlider.onValueChanged.AddListener(_ => RefreshSliderLabels());
        if (rightIpSlider != null) rightIpSlider.onValueChanged.AddListener(_ => RefreshSliderLabels());

        RefreshIncomingOffersUI();
    }

    private void Start()
    {
        RefreshTradeHistoryText();
    }

    private void OnEnable()
    {
        TrySubscribeTradeEvents();
    }

    private void Update()
    {
        if (!isSubscribedToTradeEvents)
        {
            TrySubscribeTradeEvents();
        }
    }

    private void OnDisable()
    {
        UnsubscribeTradeEvents();
    }

    private void TrySubscribeTradeEvents()
    {
        if (isSubscribedToTradeEvents || TradeManager.Instance == null) return;
        TradeManager.Instance.OnTradeCompleted += HandleExternalTradeCompleted;
        TradeManager.Instance.OnTradeStatus += HandleExternalTradeStatus;
        isSubscribedToTradeEvents = true;
    }

    private void UnsubscribeTradeEvents()
    {
        if (!isSubscribedToTradeEvents) return;
        if (TradeManager.Instance != null)
        {
            TradeManager.Instance.OnTradeCompleted -= HandleExternalTradeCompleted;
            TradeManager.Instance.OnTradeStatus -= HandleExternalTradeStatus;
        }
        isSubscribedToTradeEvents = false;
    }

    private void HandleExternalTradeCompleted()
    {
        RefreshOpenTradeState();
    }

    private void HandleExternalTradeStatus(string message, bool accepted)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        string prefix = accepted ? "[Accepted]" : "[Rejected]";
        AppendTradeInformation($"{prefix} {message}");
    }

    public void AppendTradeInformation(string detailLine)
    {
        if (string.IsNullOrWhiteSpace(detailLine)) return;
        string timestamp = Time.realtimeSinceStartup.ToString("0.0") + "s";
        tradeLogBuilder.AppendLine($"• ({timestamp}) {detailLine}");
        RefreshTradeHistoryText();
    }

    private void RefreshTradeHistoryText()
    {
        if (tradeInfoText == null) return;
        tradeInfoText.text = tradeLogBuilder.ToString();
        tradeInfoText.fontSize = tradeInfoFontSize;
    }

    public void RefreshOpenTradeState()
    {
        if (selectPlayerPanel != null && selectPlayerPanel.activeSelf)
        {
            BuildPlayerList();
        }

        if (createTradePanel != null && createTradePanel.activeSelf && targetPlayer != null)
        {
            PlayerController me = GetMe();
            selectedLeftTiles.RemoveWhere(t => t == null || me == null || t.ownerName != me.playerName);
            selectedRightTiles.RemoveWhere(t => t == null || targetPlayer == null || t.ownerName != targetPlayer.playerName);

            SetupSlider(leftIpSlider, leftIpMaxText, me != null ? me.currentIP : 0, leftIpSlider != null ? Mathf.RoundToInt(leftIpSlider.value) : 0);
            SetupSlider(rightIpSlider, rightIpMaxText, targetPlayer.currentIP, rightIpSlider != null ? Mathf.RoundToInt(rightIpSlider.value) : 0);
            RefreshSliderLabels();

            BuildPropertyButtons(me, leftAvailableTiles, selectedLeftTiles, leftPropertyListContainer, spawnedLeftPropButtons);
            BuildPropertyButtons(targetPlayer, rightAvailableTiles, selectedRightTiles, rightPropertyListContainer, spawnedRightPropButtons);
            UpdateTradeSelectionFeedback();
        }

        RefreshIncomingOffersUI();
    }

    private static string GetPlayerLabel(PlayerController p)
    {
        if (p == null) return "Unknown";
        return string.IsNullOrWhiteSpace(p.playerName) ? p.gameObject.name : p.playerName;
    }

    private static string FormatTilesWithDistrict(IEnumerable<TileData> tiles)
    {
        if (tiles == null) return "";
        List<string> labels = new List<string>();
        foreach (var t in tiles)
        {
            if (t == null) continue;
            string dist = t.GetDistrictKey();
            if (!string.IsNullOrWhiteSpace(dist))
                labels.Add($"{t.tileName} [{dist}]");
            else
                labels.Add(t.tileName);
        }
        return labels.Count > 0 ? $" + [{string.Join(", ", labels)}]" : "";
    }

    [ContextMenu("立即自动排版交易面板")]
    public void ApplySliderPanelLayout()
    {
        if (createTradePanel != null)
        {
            RectTransform panelRt = createTradePanel.GetComponent<RectTransform>();
            RemoveLayoutComponents(createTradePanel);
            ResetRect(panelRt, Vector2.zero, sliderPanelSize);

            Image bg = createTradePanel.GetComponent<Image>();
            if (bg != null)
            {
                bg.color = sliderPanelColor;
            }
        }

        HideUnusedDistrictHeader(leftDistrictIconImage, leftDistrictLabelText);
        HideUnusedDistrictHeader(rightDistrictIconImage, rightDistrictLabelText);

        leftPropertyListContainer = EnsurePropertyContainer(
            leftPropertyListContainer,
            leftIpValueText,
            "LeftPropertyList",
            new Vector2(-sideSpacingX, -150f),
            new Vector2(420f, 185f)
        );

        rightPropertyListContainer = EnsurePropertyContainer(
            rightPropertyListContainer,
            rightIpValueText,
            "RightPropertyList",
            new Vector2(sideSpacingX, -150f),
            new Vector2(420f, 185f)
        );

        ArrangeSideGroup(
            leftNameText,
            leftAvatarImage,
            leftIpSlider,
            leftIpValueText,
            leftIpMaxText,
            new Vector2(-sideSpacingX, 110f)
        );

        ArrangeSideGroup(
            rightNameText,
            rightAvatarImage,
            rightIpSlider,
            rightIpValueText,
            rightIpMaxText,
            new Vector2(sideSpacingX, 110f)
        );

        EnsurePendingOffersBoxInTradePanel();

        float bottomY = -sliderPanelSize.y * 0.5f + 44f;

        if (sendTradeButton != null)
        {
            RectTransform sendRt = sendTradeButton.GetComponent<RectTransform>();
            RemoveLayoutComponents(sendTradeButton.gameObject);
            ResetRect(sendRt, new Vector2(-150f, bottomY), new Vector2(210f, 48f));
            SetupButtonLabel(sendTradeButton, "Send Trade", Mathf.Max(20f, sliderTextFontSize - 2f));
        }

        if (closeCreateButton != null)
        {
            RectTransform closeRt = closeCreateButton.GetComponent<RectTransform>();
            RemoveLayoutComponents(closeCreateButton.gameObject);
            ResetRect(closeRt, new Vector2(150f, bottomY), new Vector2(210f, 48f));
            SetupButtonLabel(closeCreateButton, "Close Trade", Mathf.Max(20f, sliderTextFontSize - 2f));
        }

        if (feedbackText != null)
        {
            RemoveLayoutComponents(feedbackText.gameObject);
            ResetRect(feedbackText.rectTransform, new Vector2(0f, bottomY + 42f), new Vector2(1100f, 30f));
            FormatTmp(feedbackText, Mathf.Max(18f, sliderTextFontSize - 4f), TextAlignmentOptions.Center);
        }
    }

    private void HideUnusedDistrictHeader(Image icon, TMP_Text label)
    {
        if (icon != null)
        {
            icon.gameObject.SetActive(false);
        }
        if (label != null)
        {
            label.gameObject.SetActive(false);
        }
    }

    private void EnsurePendingOffersBoxInTradePanel()
    {
        Transform parent = createTradePanel != null ? createTradePanel.transform : transform;

        if (incomingOffersSection == null)
        {
            incomingOffersSection = new GameObject("PendingOffersBox");
            incomingOffersSection.transform.SetParent(parent, false);
            RectTransform secRt = incomingOffersSection.AddComponent<RectTransform>();
            ResetRect(secRt, new Vector2(0f, -155f), new Vector2(460f, 125f));

            Image secBg = incomingOffersSection.AddComponent<Image>();
            secBg.color = new Color(0.14f, 0.13f, 0.22f, 0.95f);

            GameObject titleGo = new GameObject("PendingTitle");
            titleGo.transform.SetParent(incomingOffersSection.transform, false);
            RectTransform titleRt = titleGo.AddComponent<RectTransform>();
            titleRt.anchorMin = new Vector2(0f, 1f);
            titleRt.anchorMax = new Vector2(1f, 1f);
            titleRt.pivot = new Vector2(0.5f, 1f);
            titleRt.anchoredPosition = new Vector2(0f, -4f);
            titleRt.sizeDelta = new Vector2(-12f, 26f);

            var titleTmp = titleGo.AddComponent<TextMeshProUGUI>();
            titleTmp.text = "Pending Trades";
            titleTmp.fontSize = 18f;
            titleTmp.fontStyle = FontStyles.Bold;
            titleTmp.color = new Color(0.82f, 0.92f, 1f, 1f);
            titleTmp.alignment = TextAlignmentOptions.Center;

            GameObject listGo = new GameObject("PendingListContent");
            listGo.transform.SetParent(incomingOffersSection.transform, false);
            RectTransform listRt = listGo.AddComponent<RectTransform>();
            listRt.anchorMin = new Vector2(0f, 0f);
            listRt.anchorMax = new Vector2(1f, 1f);
            listRt.offsetMin = new Vector2(8f, 6f);
            listRt.offsetMax = new Vector2(-8f, -32f);

            VerticalLayoutGroup vlg = listGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            incomingOffersContent = listGo.transform;
        }
        else if (incomingOffersContent == null)
        {
            incomingOffersContent = incomingOffersSection.transform;
        }
    }

    private void EnsurePendingBoxInSelectPlayerPanel()
    {
        if (selectPlayerPanel == null) return;

        Transform topBox = selectPlayerPanel.transform.Find("SelectPendingTradesBox");
        if (topBox == null)
        {
            GameObject boxGo = new GameObject("SelectPendingTradesBox");
            boxGo.transform.SetParent(selectPlayerPanel.transform, false);
            boxGo.transform.SetAsFirstSibling();

            RectTransform rt = boxGo.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1f);
            rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -14f);
            rt.sizeDelta = new Vector2(580f, 130f);

            Image bg = boxGo.AddComponent<Image>();
            bg.color = new Color(0.14f, 0.16f, 0.24f, 0.96f);

            GameObject headerGo = new GameObject("PendingHeader");
            headerGo.transform.SetParent(boxGo.transform, false);
            RectTransform hRt = headerGo.AddComponent<RectTransform>();
            hRt.anchorMin = new Vector2(0f, 1f);
            hRt.anchorMax = new Vector2(1f, 1f);
            hRt.pivot = new Vector2(0.5f, 1f);
            hRt.anchoredPosition = new Vector2(0f, -4f);
            hRt.sizeDelta = new Vector2(-12f, 26f);

            var hTmp = headerGo.AddComponent<TextMeshProUGUI>();
            hTmp.text = "Pending Trades";
            hTmp.fontSize = 18f;
            hTmp.fontStyle = FontStyles.Bold;
            hTmp.color = new Color(0.82f, 0.92f, 1f, 1f);
            hTmp.alignment = TextAlignmentOptions.Center;

            GameObject contentGo = new GameObject("SelectPendingContent");
            contentGo.transform.SetParent(boxGo.transform, false);
            RectTransform cRt = contentGo.AddComponent<RectTransform>();
            cRt.anchorMin = new Vector2(0f, 0f);
            cRt.anchorMax = new Vector2(1f, 1f);
            cRt.offsetMin = new Vector2(8f, 6f);
            cRt.offsetMax = new Vector2(-8f, -32f);

            VerticalLayoutGroup vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            topBox = boxGo.transform;
        }

        topBox.gameObject.SetActive(pendingOffers.Count > 0);
        Transform targetContent = topBox.Find("SelectPendingContent");
        if (targetContent != null)
        {
            PopulatePendingListInto(targetContent);
        }
    }

    private Transform EnsurePropertyContainer(
        Transform existing,
        TMP_Text anchorRef,
        string objName,
        Vector2 fallbackPos,
        Vector2 size)
    {
        if (existing != null)
        {
            RectTransform rt = existing.GetComponent<RectTransform>();
            if (rt != null)
            {
                ResetRect(rt, fallbackPos, size);
            }
            EnsureGrid(existing.gameObject);
            return existing;
        }

        Transform parent = createTradePanel != null ? createTradePanel.transform : transform;
        if (anchorRef != null && anchorRef.transform.parent != null && anchorRef.transform.parent != parent)
        {
            parent = anchorRef.transform.parent;
            fallbackPos = new Vector2(0f, -150f);
        }

        GameObject go = new GameObject(objName);
        go.transform.SetParent(parent, false);
        RectTransform newRt = go.AddComponent<RectTransform>();
        ResetRect(newRt, fallbackPos, size);

        Image bg = go.AddComponent<Image>();
        bg.color = new Color(0.14f, 0.14f, 0.14f, 0.75f);

        EnsureGrid(go);
        return go.transform;
    }

    private void EnsureGrid(GameObject containerGo)
    {
        if (containerGo == null) return;
        GridLayoutGroup grid = containerGo.GetComponent<GridLayoutGroup>();
        if (grid == null)
        {
            grid = containerGo.AddComponent<GridLayoutGroup>();
        }
        grid.cellSize = new Vector2(198f, 46f);
        grid.spacing = new Vector2(8f, 8f);
        grid.padding = new RectOffset(8, 8, 8, 8);
        grid.startCorner = GridLayoutGroup.Corner.UpperLeft;
        grid.startAxis = GridLayoutGroup.Axis.Horizontal;
        grid.childAlignment = TextAnchor.UpperLeft;
        grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        grid.constraintCount = 2;
    }

    private void SetupButtonLabel(Button btn, string labelText, float fontSize)
    {
        if (btn == null) return;
        TMP_Text btnTmp = btn.GetComponentInChildren<TMP_Text>();
        if (btnTmp != null)
        {
            RemoveLayoutComponents(btnTmp.gameObject);
            ResetRect(btnTmp.rectTransform, Vector2.zero, btn.GetComponent<RectTransform>().sizeDelta);
            if (string.IsNullOrWhiteSpace(btnTmp.text))
            {
                btnTmp.text = labelText;
            }
            FormatTmp(btnTmp, fontSize, TextAlignmentOptions.Center);
        }
    }

    private void ArrangeSideGroup(
        TMP_Text nameTxt,
        Image avatarImg,
        Slider slider,
        TMP_Text valueTxt,
        TMP_Text maxTxt,
        Vector2 sideOffset)
    {
        if (avatarImg != null)
        {
            RemoveLayoutComponents(avatarImg.gameObject);
            ResetRect(avatarImg.rectTransform, sideOffset + new Vector2(-155f, 105f), new Vector2(52f, 52f));
            if (avatarImg.sprite == null)
            {
                avatarImg.color = new Color(1f, 1f, 1f, 0.15f);
            }
        }

        if (nameTxt != null)
        {
            RemoveLayoutComponents(nameTxt.gameObject);
            ResetRect(nameTxt.rectTransform, sideOffset + new Vector2(15f, 105f), new Vector2(240f, 40f));
            FormatTmp(nameTxt, sliderTextFontSize, TextAlignmentOptions.Left);
        }

        if (slider != null)
        {
            RectTransform sliderRt = slider.GetComponent<RectTransform>();
            RemoveLayoutComponents(slider.gameObject);
            ResetRect(sliderRt, sideOffset + new Vector2(0f, 48f), new Vector2(340f, 26f));
            slider.minValue = 0;
            slider.wholeNumbers = true;
        }

        if (maxTxt != null)
        {
            RemoveLayoutComponents(maxTxt.gameObject);
            ResetRect(maxTxt.rectTransform, sideOffset + new Vector2(125f, 10f), new Vector2(120f, 32f));
            FormatTmp(maxTxt, Mathf.Max(18f, sliderTextFontSize - 4f), TextAlignmentOptions.Right);
        }

        if (valueTxt != null)
        {
            RemoveLayoutComponents(valueTxt.gameObject);
            ResetRect(valueTxt.rectTransform, sideOffset + new Vector2(0f, -28f), new Vector2(190f, 36f));
            FormatTmp(valueTxt, sliderTextFontSize, TextAlignmentOptions.Center);
        }
    }

    private void FormatTmp(TMP_Text tmp, float size, TextAlignmentOptions align)
    {
        tmp.fontSize = size;
        tmp.alignment = align;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.overflowMode = TextOverflowModes.Overflow;
    }

    private void ResetRect(RectTransform rt, Vector2 anchoredPos, Vector2 size)
    {
        if (rt == null) return;
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.localScale = Vector3.one;
        rt.localRotation = Quaternion.identity;
        rt.anchoredPosition = anchoredPos;
        rt.sizeDelta = size;
    }

    private void RemoveLayoutComponents(GameObject go)
    {
        if (go == null) return;

        foreach (var lg in go.GetComponents<LayoutGroup>())
        {
            DestroyImmediate(lg);
        }

        foreach (var csf in go.GetComponents<ContentSizeFitter>())
        {
            DestroyImmediate(csf);
        }
    }

    private PlayerController GetMe()
    {
        if (localPlayer != null) return localPlayer;

        var all = UnityEngine.Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        foreach (var p in all)
        {
            if (p != null && string.Equals((p.playerName ?? p.gameObject.name).Trim(), "Me", StringComparison.OrdinalIgnoreCase))
            {
                localPlayer = p;
                return p;
            }
        }
        return all.Length > 0 ? all[0] : null;
    }

    public void OpenSelectPlayer()
    {
        CloseAll();
        if (selectPlayerPanel == null) return;

        selectPlayerPanel.SetActive(true);
        BuildPlayerList();
    }

    public void CloseAll()
    {
        if (selectPlayerPanel != null) selectPlayerPanel.SetActive(false);
        if (createTradePanel != null) createTradePanel.SetActive(false);
        targetPlayer = null;
    }

    private void BuildPlayerList()
    {
        foreach (var go in spawnedItems)
        {
            if (go != null) Destroy(go);
        }
        spawnedItems.Clear();

        if (TradeManager.Instance != null && playerListContent != null && playerButtonPrefab != null)
        {
            PlayerController me = GetMe();
            List<PlayerController> others = TradeManager.Instance.GetOtherPlayers(me);

            foreach (var p in others)
            {
                if (p == null) continue;

                GameObject row = Instantiate(playerButtonPrefab, playerListContent);
                spawnedItems.Add(row);

                var label = row.GetComponentInChildren<TMP_Text>();
                if (label != null)
                    label.text = GetPlayerLabel(p);

                var btn = row.GetComponent<Button>();
                PlayerController captured = p;
                if (btn != null)
                    btn.onClick.AddListener(() => OpenCreateTrade(captured));
            }
        }

        RefreshIncomingOffersUI();
    }

    public void OpenCreateTrade(
        PlayerController selected,
        int initialLeftGiveIP = 0,
        int initialRightAskIP = 0,
        IEnumerable<TileData> initialLeftTiles = null,
        IEnumerable<TileData> initialRightTiles = null)
    {
        if (selected == null) return;
        targetPlayer = selected;

        if (selectPlayerPanel != null) selectPlayerPanel.SetActive(false);
        if (createTradePanel != null) createTradePanel.SetActive(true);
        if (feedbackText != null) feedbackText.text = "";

        if (autoArrangeSliderPanel)
        {
            ApplySliderPanelLayout();
        }

        PlayerController me = GetMe();
        if (leftNameText != null && me != null)
            leftNameText.text = GetPlayerLabel(me);

        if (rightNameText != null)
            rightNameText.text = GetPlayerLabel(selected);

        SetupSlider(leftIpSlider, leftIpMaxText, me != null ? me.currentIP : 0, initialLeftGiveIP);
        SetupSlider(rightIpSlider, rightIpMaxText, selected.currentIP, initialRightAskIP);
        RefreshSliderLabels();

        selectedLeftTiles.Clear();
        selectedRightTiles.Clear();
        if (initialLeftTiles != null)
            foreach (var t in initialLeftTiles) if (t != null) selectedLeftTiles.Add(t);
        if (initialRightTiles != null)
            foreach (var t in initialRightTiles) if (t != null) selectedRightTiles.Add(t);

        BuildPropertyButtons(me, leftAvailableTiles, selectedLeftTiles, leftPropertyListContainer, spawnedLeftPropButtons);
        BuildPropertyButtons(selected, rightAvailableTiles, selectedRightTiles, rightPropertyListContainer, spawnedRightPropButtons);

        RefreshTradeHistoryText();
        RefreshIncomingOffersUI();
    }

    private Image FindAvatarImageInButton(GameObject btnGo, Image cardBg)
    {
        if (btnGo == null) return null;

        Transform named = btnGo.transform.Find("DistrictAvatar")
            ?? btnGo.transform.Find("Avatar")
            ?? btnGo.transform.Find("Icon")
            ?? btnGo.transform.Find("DistrictIcon");
        if (named != null)
        {
            var img = named.GetComponent<Image>();
            if (img != null) return img;
        }

        foreach (var img in btnGo.GetComponentsInChildren<Image>(true))
        {
            if (img == null || img == cardBg) continue;
            if (img.GetComponent<TMP_Text>() != null) continue;
            return img;
        }
        return null;
    }

    private void BuildPropertyButtons(
        PlayerController owner,
        List<TileData> cacheList,
        HashSet<TileData> selectedSet,
        Transform container,
        List<GameObject> spawnedList)
    {
        foreach (var go in spawnedList)
        {
            if (go != null) Destroy(go);
        }
        spawnedList.Clear();
        cacheList.Clear();

        if (container == null) return;

        List<TileData> owned = TradeManager.Instance != null
            ? TradeManager.Instance.GetOwnedProperties(owner)
            : new List<TileData>();

        cacheList.AddRange(owned);

        if (cacheList.Count == 0)
        {
            GameObject emptyGo = new GameObject("NoPropertyHint");
            emptyGo.transform.SetParent(container, false);
            var tmp = emptyGo.AddComponent<TextMeshProUGUI>();
            tmp.text = "No owned properties";
            tmp.fontSize = 16f;
            tmp.color = new Color(0.75f, 0.75f, 0.75f, 0.85f);
            tmp.alignment = TextAlignmentOptions.Left;
            spawnedList.Add(emptyGo);
            return;
        }

        foreach (var tile in cacheList)
        {
            if (tile == null) continue;

            GameObject btnGo;
            Image cardBg;
            Image avatarImg;
            TMP_Text labelTmp;

            if (propertyButtonPrefab != null)
            {
                btnGo = Instantiate(propertyButtonPrefab, container);
                cardBg = btnGo.GetComponent<Image>();
                avatarImg = FindAvatarImageInButton(btnGo, cardBg);
                labelTmp = btnGo.GetComponentInChildren<TMP_Text>();
            }
            else
            {
                btnGo = new GameObject("PropBtn_" + tile.tileName);
                btnGo.transform.SetParent(container, false);

                cardBg = btnGo.AddComponent<Image>();
                var btnComp = btnGo.AddComponent<Button>();
                btnComp.targetGraphic = cardBg;

                GameObject avGo = new GameObject("DistrictAvatar");
                avGo.transform.SetParent(btnGo.transform, false);
                RectTransform avRt = avGo.AddComponent<RectTransform>();
                avRt.anchorMin = new Vector2(0f, 0.5f);
                avRt.anchorMax = new Vector2(0f, 0.5f);
                avRt.pivot = new Vector2(0f, 0.5f);
                avRt.anchoredPosition = new Vector2(6f, 0f);
                avRt.sizeDelta = new Vector2(32f, 32f);

                avatarImg = avGo.AddComponent<Image>();

                GameObject txtGo = new GameObject("Label");
                txtGo.transform.SetParent(btnGo.transform, false);
                RectTransform txtRt = txtGo.AddComponent<RectTransform>();
                txtRt.anchorMin = new Vector2(0f, 0f);
                txtRt.anchorMax = new Vector2(1f, 1f);
                txtRt.offsetMin = new Vector2(44f, 2f);
                txtRt.offsetMax = new Vector2(-6f, -2f);

                labelTmp = txtGo.AddComponent<TextMeshProUGUI>();
                labelTmp.fontSize = 15f;
                labelTmp.alignment = TextAlignmentOptions.Left;
                labelTmp.color = Color.white;
                labelTmp.textWrappingMode = TextWrappingModes.NoWrap;
                labelTmp.overflowMode = TextOverflowModes.Ellipsis;
            }

            spawnedList.Add(btnGo);

            ResolveDistrictVisual(tile, out Sprite sprite, out Material mat, out Color districtColor);
            if (avatarImg != null && avatarImg != cardBg)
            {
                ApplyVisualToImage(avatarImg, sprite, mat, districtColor);
            }

            Button button = btnGo.GetComponent<Button>();
            string distKey = tile.GetDistrictKey();
            string distLabel = string.IsNullOrWhiteSpace(distKey) ? "" : $" [{distKey}]";

            void RefreshVisual()
            {
                bool isSelected = selectedSet.Contains(tile);
                if (cardBg != null)
                {
                    cardBg.color = isSelected
                        ? new Color(0.20f, 0.55f, 0.36f, 0.98f)
                        : new Color(0.22f, 0.23f, 0.28f, 0.92f);
                }
                if (labelTmp != null)
                {
                    string prefix = isSelected ? "✓ " : "";
                    labelTmp.text = $"{prefix}{tile.tileName}{distLabel}";
                }
            }

            RefreshVisual();

            if (button != null)
            {
                button.onClick.AddListener(() =>
                {
                    if (selectedSet.Contains(tile))
                        selectedSet.Remove(tile);
                    else
                        selectedSet.Add(tile);

                    RefreshVisual();
                    UpdateTradeSelectionFeedback();
                });
            }
        }
    }

    private static string NormalizeMatchToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        return raw.Trim().Replace(" ", "").Replace("_", "").Replace("-", "").ToLowerInvariant();
    }

    private void ResolveDistrictVisual(TileData tile, out Sprite outSprite, out Material outMaterial, out Color outColor)
    {
        outSprite = defaultPropertyAvatar;
        outMaterial = defaultPropertyMaterial;
        outColor = Color.clear;

        if (tile == null || districtAvatars == null || districtAvatars.Count == 0)
            return;

        string dKey = tile.GetDistrictKey();
        string normDKey = NormalizeMatchToken(dKey);
        string normGroup = NormalizeMatchToken(tile.colorGroup);
        string normTile = NormalizeMatchToken(tile.tileName);

        // 1. 按 districtID (1-11) 匹配
        foreach (var item in districtAvatars)
        {
            if (item == null) continue;
            if (tile.districtID > 0 && item.districtID == tile.districtID)
            {
                if (item.avatarMaterial != null) outMaterial = item.avatarMaterial;
                if (item.avatarSprite != null) outSprite = item.avatarSprite;
                outColor = item.badgeColor;
                return;
            }
        }

        // 2. 按 districtKey / colorGroup / tileName 匹配
        foreach (var item in districtAvatars)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.districtKey)) continue;
            string normEntryKey = NormalizeMatchToken(item.districtKey);
            if (string.IsNullOrEmpty(normEntryKey)) continue;

            bool matched =
                (!string.IsNullOrEmpty(normDKey) && (normDKey.Contains(normEntryKey) || normEntryKey.Contains(normDKey))) ||
                (!string.IsNullOrEmpty(normGroup) && (normGroup.Contains(normEntryKey) || normEntryKey.Contains(normGroup))) ||
                (!string.IsNullOrEmpty(normTile) && normTile.Contains(normEntryKey));

            if (matched)
            {
                if (item.avatarMaterial != null) outMaterial = item.avatarMaterial;
                if (item.avatarSprite != null) outSprite = item.avatarSprite;
                outColor = item.badgeColor;
                return;
            }
        }
    }

    private Color ExtractMaterialColor(Material mat, Color fallback)
    {
        if (mat == null) return fallback;

        if (mat.HasProperty("_BaseColor"))
        {
            Color c = mat.GetColor("_BaseColor");
            return new Color(c.r, c.g, c.b, c.a > 0.01f ? c.a : 1f);
        }

        if (mat.HasProperty("_Color"))
        {
            Color c = mat.GetColor("_Color");
            return new Color(c.r, c.g, c.b, c.a > 0.01f ? c.a : 1f);
        }

        return fallback.a > 0.01f ? fallback : Color.white;
    }

    private void ApplyVisualToImage(Image targetImg, Sprite sprite, Material mat, Color badgeColor)
    {
        if (targetImg == null) return;

        if (mat != null)
        {
            targetImg.material = mat;
            Sprite activeSprite = sprite != null ? sprite : (defaultPropertyAvatar != null ? defaultPropertyAvatar : GetSolidWhiteSprite());
            targetImg.sprite = activeSprite;
            targetImg.color = badgeColor.a > 0.01f ? badgeColor : ExtractMaterialColor(mat, Color.white);
        }
        else
        {
            targetImg.material = null;
            if (sprite != null)
            {
                targetImg.sprite = sprite;
                targetImg.color = badgeColor.a <= 0.001f ? Color.white : badgeColor;
            }
            else if (defaultPropertyAvatar != null)
            {
                targetImg.sprite = defaultPropertyAvatar;
                targetImg.color = badgeColor.a <= 0.001f ? Color.white : badgeColor;
            }
            else
            {
                targetImg.sprite = GetSolidWhiteSprite();
                targetImg.color = badgeColor;
            }
        }
    }

    private void UpdateTradeSelectionFeedback()
    {
        if (feedbackText == null) return;
        List<string> lNames = new List<string>();
        foreach (var t in selectedLeftTiles)
        {
            if (t == null) continue;
            string d = t.GetDistrictKey();
            lNames.Add(string.IsNullOrWhiteSpace(d) ? t.tileName : $"{t.tileName} ({d})");
        }

        List<string> rNames = new List<string>();
        foreach (var t in selectedRightTiles)
        {
            if (t == null) continue;
            string d = t.GetDistrictKey();
            rNames.Add(string.IsNullOrWhiteSpace(d) ? t.tileName : $"{t.tileName} ({d})");
        }

        string lSel = lNames.Count > 0 ? $"Me Props: [{string.Join(", ", lNames)}]" : "";
        string rSel = rNames.Count > 0 ? $"Target Props: [{string.Join(", ", rNames)}]" : "";
        feedbackText.text = $"{lSel}  {rSel}".Trim();
    }

    private void SetupSlider(Slider slider, TMP_Text maxText, int maxValue, int initialValue = 0)
    {
        if (slider == null) return;
        int safeMax = Mathf.Max(0, maxValue);
        slider.wholeNumbers = true;
        slider.minValue = 0;
        slider.maxValue = safeMax;
        slider.value = Mathf.Clamp(initialValue, 0, safeMax);
        slider.interactable = safeMax > 0;

        if (maxText != null)
            maxText.text = safeMax.ToString();
    }

    private void RefreshSliderLabels()
    {
        if (leftIpValueText != null && leftIpSlider != null)
            leftIpValueText.text = $"{Mathf.RoundToInt(leftIpSlider.value)} IP";

        if (rightIpValueText != null && rightIpSlider != null)
            rightIpValueText.text = $"{Mathf.RoundToInt(rightIpSlider.value)} IP";
    }

    private void HandleSendTrade()
    {
        if (TradeManager.Instance == null) return;
        PlayerController me = GetMe();
        if (me == null || targetPlayer == null) return;

        int giveIP = leftIpSlider != null ? Mathf.RoundToInt(leftIpSlider.value) : 0;
        int askIP = rightIpSlider != null ? Mathf.RoundToInt(rightIpSlider.value) : 0;

        List<TileData> giveTiles = new List<TileData>(selectedLeftTiles);
        List<TileData> askTiles = new List<TileData>(selectedRightTiles);

        string summary = $"{GetPlayerLabel(me)} gives {giveIP} IP{FormatTilesWithDistrict(giveTiles)} <-> {GetPlayerLabel(targetPlayer)} gives {askIP} IP{FormatTilesWithDistrict(askTiles)}";
        bool ok = TradeManager.Instance.SubmitBundleTrade(me, targetPlayer, giveIP, askIP, giveTiles, askTiles, out string msg);

        if (ok)
        {
            AppendTradeInformation($"[Completed] {summary}");
            pendingOffers.RemoveAll(o => o.sender == targetPlayer);
            RefreshIncomingOffersUI();
            CloseAll();
        }
        else if (feedbackText != null)
        {
            feedbackText.text = msg;
        }
    }

    public void ReceiveIncomingTrade(
        PlayerController sender,
        int senderGivesIP,
        int senderAsksIP,
        List<TileData> senderGivesTiles = null,
        List<TileData> senderAsksTiles = null,
        string note = "")
    {
        if (sender == null) return;

        var offer = new IncomingTradeOffer
        {
            sender = sender,
            senderGivesIP = Mathf.Max(0, senderGivesIP),
            senderAsksIP = Mathf.Max(0, senderAsksIP),
            note = note,
            isUnread = true
        };
        if (senderGivesTiles != null)
            foreach (var t in senderGivesTiles) if (t != null) offer.senderGivesTiles.Add(t);
        if (senderAsksTiles != null)
            foreach (var t in senderAsksTiles) if (t != null) offer.senderAsksTiles.Add(t);

        AppendTradeInformation($"[New Pending Trade] {offer.SummaryText}");

        pendingOffers.Add(offer);
        RefreshIncomingOffersUI();
        ShowIncomingPopup(offer);
    }

    [ContextMenu("测试：模拟 Bot 发起交易")]
    public void SimulateIncomingTradeFromFirstOther()
    {
        if (TradeManager.Instance == null) return;
        var others = TradeManager.Instance.GetOtherPlayers(GetMe());
        if (others != null && others.Count > 0)
        {
            List<TileData> botTiles = TradeManager.Instance.GetOwnedProperties(others[0]);
            List<TileData> giveSample = botTiles.Count > 0 ? new List<TileData> { botTiles[0] } : null;
            ReceiveIncomingTrade(others[0], 100, 50, giveSample, null, "Test offer");
        }
    }

    public void DeleteOffer(IncomingTradeOffer offer)
    {
        if (offer == null) return;
        if (activePopupOffer == offer)
        {
            HideIncomingPopup();
        }
        AppendTradeInformation($"[Deleted Trade] {offer.SummaryText}");
        pendingOffers.Remove(offer);
        RefreshIncomingOffersUI();
    }

    public void PutOfferAsideForLater()
    {
        if (activePopupOffer != null)
        {
            activePopupOffer.isUnread = true;
            AppendTradeInformation($"[Saved for Later] {activePopupOffer.SummaryText}");
        }
        HideIncomingPopup();
        RefreshIncomingOffersUI();
    }

    public void ShowIncomingPopup(IncomingTradeOffer offer)
    {
        if (offer == null) return;
        activePopupOffer = offer;
        offer.isUnread = false;

        if (incomingRequestPopup == null)
        {
            BuildDefaultIncomingPopup();
        }

        if (incomingRequestPopup != null)
        {
            incomingRequestPopup.SetActive(true);
            incomingRequestPopup.transform.SetAsLastSibling();
        }

        string senderName = GetPlayerLabel(offer.sender);
        string meName = GetPlayerLabel(GetMe());

        if (incomingTitleText != null)
            incomingTitleText.text = $"Trade Offer: {senderName} <-> {meName}";

        if (incomingDetailText != null)
        {
            string gProp = FormatTilesWithDistrict(offer.senderGivesTiles);
            string aProp = FormatTilesWithDistrict(offer.senderAsksTiles);
            incomingDetailText.text = $"{senderName} gives {offer.senderGivesIP} IP{gProp}  <->  wants {offer.senderAsksIP} IP{aProp} from {meName}";
        }

        RefreshIncomingOffersUI();
    }

    public void HideIncomingPopup()
    {
        activePopupOffer = null;
        if (incomingRequestPopup != null)
        {
            incomingRequestPopup.SetActive(false);
        }
    }

    private void AcceptActiveOffer()
    {
        if (activePopupOffer == null) return;
        IncomingTradeOffer offer = activePopupOffer;
        HideIncomingPopup();

        PlayerController me = GetMe();
        if (TradeManager.Instance != null && me != null && offer.sender != null)
        {
            bool ok = TradeManager.Instance.SubmitBundleTrade(
                me,
                offer.sender,
                offer.senderAsksIP,
                offer.senderGivesIP,
                offer.senderAsksTiles,
                offer.senderGivesTiles,
                out string msg
            );
            if (ok)
            {
                AppendTradeInformation($"[Accepted] {offer.SummaryText}");
                pendingOffers.Remove(offer);
            }
            else
            {
                BottomRightEventLogUI.Log($"Cannot accept trade: {msg}", EventFeedCategory.TradeRejected);
            }
        }
        else
        {
            pendingOffers.Remove(offer);
        }

        RefreshIncomingOffersUI();
    }

    private void DeclineActiveOffer()
    {
        if (activePopupOffer == null) return;
        IncomingTradeOffer offer = activePopupOffer;
        string senderName = GetPlayerLabel(offer.sender);

        AppendTradeInformation($"[Declined] {offer.SummaryText}");
        pendingOffers.Remove(offer);
        HideIncomingPopup();
        RefreshIncomingOffersUI();
        BottomRightEventLogUI.Log($"Declined trade offer from {senderName}.", EventFeedCategory.TradeRejected);
    }

    private void NegotiateActiveOffer()
    {
        if (activePopupOffer == null) return;
        IncomingTradeOffer offer = activePopupOffer;
        HideIncomingPopup();

        if (offer.sender != null)
        {
            AppendTradeInformation($"[Negotiating] {offer.SummaryText}");
            OpenCreateTrade(
                offer.sender,
                offer.senderAsksIP,
                offer.senderGivesIP,
                offer.senderAsksTiles,
                offer.senderGivesTiles
            );
            if (feedbackText != null)
                feedbackText.text = $"Negotiating with {GetPlayerLabel(offer.sender)} (select IP/Properties & click Send Trade)";
        }
    }

    private void RefreshIncomingOffersUI()
    {
        foreach (var go in spawnedOfferItems)
        {
            if (go != null) Destroy(go);
        }
        spawnedOfferItems.Clear();

        if (incomingOffersSection != null)
        {
            incomingOffersSection.SetActive(pendingOffers.Count > 0);
        }

        if (incomingOffersContent != null && pendingOffers.Count > 0)
        {
            PopulatePendingListInto(incomingOffersContent);
        }

        EnsurePendingBoxInSelectPlayerPanel();
    }

    private void PopulatePendingListInto(Transform targetContent)
    {
        if (targetContent == null) return;

        foreach (var offer in pendingOffers)
        {
            if (offer == null || offer.sender == null) continue;

            GameObject row;
            if (incomingOfferItemPrefab != null)
            {
                row = Instantiate(incomingOfferItemPrefab, targetContent);
                var label = row.GetComponentInChildren<TMP_Text>();
                if (label != null)
                {
                    label.text = offer.SummaryText;
                    label.fontSize = pendingItemFontSize;
                }

                var button = row.GetComponent<Button>();
                IncomingTradeOffer captured = offer;
                if (button != null)
                    button.onClick.AddListener(() => ShowIncomingPopup(captured));
            }
            else
            {
                row = new GameObject("PendingTradeRow");
                row.transform.SetParent(targetContent, false);
                var rt = row.AddComponent<RectTransform>();
                rt.sizeDelta = new Vector2(0f, 44f);

                var hlg = row.AddComponent<HorizontalLayoutGroup>();
                hlg.spacing = 6f;
                hlg.childControlWidth = true;
                hlg.childControlHeight = true;
                hlg.childForceExpandWidth = false;
                hlg.childForceExpandHeight = true;

                GameObject viewGo = new GameObject("ViewBtn");
                viewGo.transform.SetParent(row.transform, false);
                var viewImg = viewGo.AddComponent<Image>();
                viewImg.color = offer.isUnread
                    ? new Color(0.24f, 0.44f, 0.72f, 0.96f)
                    : new Color(0.22f, 0.26f, 0.34f, 0.94f);
                var viewBtn = viewGo.AddComponent<Button>();
                viewBtn.targetGraphic = viewImg;
                var viewLe = viewGo.AddComponent<LayoutElement>();
                viewLe.flexibleWidth = 1f;

                var txtGo = new GameObject("Label");
                txtGo.transform.SetParent(viewGo.transform, false);
                var tmp = txtGo.AddComponent<TextMeshProUGUI>();
                tmp.text = offer.SummaryText;
                tmp.fontSize = pendingItemFontSize;
                tmp.alignment = TextAlignmentOptions.Left;
                tmp.color = Color.white;
                tmp.textWrappingMode = TextWrappingModes.Normal;
                tmp.overflowMode = TextOverflowModes.Overflow;
                var txtRt = txtGo.GetComponent<RectTransform>();
                txtRt.anchorMin = Vector2.zero;
                txtRt.anchorMax = Vector2.one;
                txtRt.offsetMin = new Vector2(8f, 2f);
                txtRt.offsetMax = new Vector2(-6f, -2f);

                IncomingTradeOffer captured = offer;
                viewBtn.onClick.AddListener(() => ShowIncomingPopup(captured));

                GameObject delGo = new GameObject("DeleteBtn");
                delGo.transform.SetParent(row.transform, false);
                var delImg = delGo.AddComponent<Image>();
                delImg.color = new Color(0.70f, 0.22f, 0.24f, 0.96f);
                var delBtn = delGo.AddComponent<Button>();
                delBtn.targetGraphic = delImg;
                var delLe = delGo.AddComponent<LayoutElement>();
                delLe.preferredWidth = 78f;
                delLe.flexibleWidth = 0f;

                var delTxtGo = new GameObject("DelLabel");
                delTxtGo.transform.SetParent(delGo.transform, false);
                var delTmp = delTxtGo.AddComponent<TextMeshProUGUI>();
                delTmp.text = "Delete";
                delTmp.fontSize = pendingItemFontSize;
                delTmp.fontStyle = FontStyles.Bold;
                delTmp.alignment = TextAlignmentOptions.Center;
                delTmp.color = Color.white;
                var delTxtRt = delTxtGo.GetComponent<RectTransform>();
                delTxtRt.anchorMin = Vector2.zero;
                delTxtRt.anchorMax = Vector2.one;
                delTxtRt.sizeDelta = Vector2.zero;

                delBtn.onClick.AddListener(() => DeleteOffer(captured));
            }

            spawnedOfferItems.Add(row);
        }
    }

    private void BuildDefaultIncomingPopup()
    {
        Canvas canvas = UnityEngine.Object.FindFirstObjectByType<Canvas>();
        if (canvas == null) return;

        incomingRequestPopup = new GameObject("IncomingTradePopup");
        incomingRequestPopup.transform.SetParent(canvas.transform, false);

        RectTransform rootRt = incomingRequestPopup.AddComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0.5f, 0.5f);
        rootRt.anchorMax = new Vector2(0.5f, 0.5f);
        rootRt.pivot = new Vector2(0.5f, 0.5f);
        rootRt.anchoredPosition = new Vector2(0f, 40f);
        rootRt.sizeDelta = new Vector2(820f, 300f);

        Image bg = incomingRequestPopup.AddComponent<Image>();
        bg.color = new Color(0.12f, 0.13f, 0.18f, 0.97f);

        incomingTitleText = CreatePopupLabel(incomingRequestPopup.transform, "Incoming Trade", new Vector2(0f, 92f), new Vector2(760f, 42f), 25f, FontStyles.Bold);
        incomingDetailText = CreatePopupLabel(incomingRequestPopup.transform, "", new Vector2(0f, 20f), new Vector2(770f, 64f), 20f, FontStyles.Normal);

        acceptTradeButton = CreatePopupButton(incomingRequestPopup.transform, "Accept", new Vector2(-290f, -74f), new Color(0.18f, 0.62f, 0.36f, 1f), AcceptActiveOffer);
        negotiateTradeButton = CreatePopupButton(incomingRequestPopup.transform, "Negotiate", new Vector2(-97f, -74f), new Color(0.24f, 0.45f, 0.78f, 1f), NegotiateActiveOffer);
        CreatePopupButton(incomingRequestPopup.transform, "Later", new Vector2(97f, -74f), new Color(0.55f, 0.46f, 0.16f, 1f), PutOfferAsideForLater);
        declineTradeButton = CreatePopupButton(incomingRequestPopup.transform, "Decline", new Vector2(290f, -74f), new Color(0.68f, 0.24f, 0.26f, 1f), DeclineActiveOffer);
    }

    private TMP_Text CreatePopupLabel(Transform parent, string text, Vector2 pos, Vector2 size, float fontSize, FontStyles style)
    {
        GameObject go = new GameObject("PopupText");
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

    private Button CreatePopupButton(Transform parent, string label, Vector2 pos, Color bgColor, UnityEngine.Events.UnityAction onClick)
    {
        GameObject go = new GameObject("Btn_" + label);
        go.transform.SetParent(parent, false);
        RectTransform rt = go.AddComponent<RectTransform>();
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(160f, 50f);

        Image img = go.AddComponent<Image>();
        img.color = bgColor;

        Button btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.onClick.AddListener(onClick);

        GameObject txtGo = new GameObject("Text");
        txtGo.transform.SetParent(go.transform, false);
        RectTransform txtRt = txtGo.AddComponent<RectTransform>();
        txtRt.anchorMin = Vector2.zero;
        txtRt.anchorMax = Vector2.one;
        txtRt.sizeDelta = Vector2.zero;

        TextMeshProUGUI tmp = txtGo.AddComponent<TextMeshProUGUI>();
        tmp.text = label;
        tmp.fontSize = 20f;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.color = Color.white;

        return btn;
    }
}