using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TradePanelUI : MonoBehaviour
{
    [Header("主界面 Trade 按钮与两个弹窗")]
    public Button openTradeButton;
    public GameObject selectPlayerPanel;
    public GameObject createTradePanel;

    [Header("Step 1: 选人弹窗")]
    public Transform playerListContent;
    public GameObject playerButtonPrefab;
    public Button closeSelectButton;

    [Header("Step 2: 滑动条交易弹窗")]
    public Button closeCreateButton;
    public Button sendTradeButton;
    public TMP_Text feedbackText;

    [Header("左侧（Me / 发起方）")]
    public TMP_Text leftNameText;
    public Image leftAvatarImage;
    public Slider leftIpSlider;
    public TMP_Text leftIpValueText;
    public TMP_Text leftIpMaxText;

    [Header("右侧（选中的 Bot / 玩家）")]
    public TMP_Text rightNameText;
    public Image rightAvatarImage;
    public Slider rightIpSlider;
    public TMP_Text rightIpValueText;
    public TMP_Text rightIpMaxText;

    [Header("可选：指定本地玩家（留空自动找名为 Me 的玩家）")]
    public PlayerController localPlayer;

    private PlayerController targetPlayer;
    private readonly List<GameObject> spawnedItems = new List<GameObject>();

    private void Awake()
    {
        if (selectPlayerPanel != null) selectPlayerPanel.SetActive(false);
        if (createTradePanel != null) createTradePanel.SetActive(false);

        if (openTradeButton != null) openTradeButton.onClick.AddListener(OpenSelectPlayer);
        if (closeSelectButton != null) closeSelectButton.onClick.AddListener(CloseAll);
        if (closeCreateButton != null) closeCreateButton.onClick.AddListener(CloseAll);
        if (sendTradeButton != null) sendTradeButton.onClick.AddListener(HandleSendTrade);

        if (leftIpSlider != null) leftIpSlider.onValueChanged.AddListener(_ => RefreshSliderLabels());
        if (rightIpSlider != null) rightIpSlider.onValueChanged.AddListener(_ => RefreshSliderLabels());
    }

    private PlayerController GetMe()
    {
        if (localPlayer != null) return localPlayer;

        var all = UnityEngine.Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        foreach (var p in all)
        {
            if (p != null && string.Equals((p.playerName ?? p.gameObject.name).Trim(), "Me", System.StringComparison.OrdinalIgnoreCase))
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

        if (TradeManager.Instance == null || playerListContent == null || playerButtonPrefab == null) return;

        PlayerController me = GetMe();
        List<PlayerController> others = TradeManager.Instance.GetOtherPlayers(me);

        foreach (var p in others)
        {
            if (p == null) continue;

            GameObject row = Instantiate(playerButtonPrefab, playerListContent);
            spawnedItems.Add(row);

            var label = row.GetComponentInChildren<TMP_Text>();
            if (label != null)
                label.text = string.IsNullOrWhiteSpace(p.playerName) ? p.gameObject.name : p.playerName;

            var btn = row.GetComponent<Button>();
            PlayerController captured = p;
            if (btn != null)
                btn.onClick.AddListener(() => OpenCreateTrade(captured));
        }
    }

    public void OpenCreateTrade(PlayerController selected)
    {
        if (selected == null) return;
        targetPlayer = selected;

        if (selectPlayerPanel != null) selectPlayerPanel.SetActive(false);
        if (createTradePanel != null) createTradePanel.SetActive(true);
        if (feedbackText != null) feedbackText.text = "";

        PlayerController me = GetMe();
        if (leftNameText != null && me != null)
            leftNameText.text = string.IsNullOrWhiteSpace(me.playerName) ? me.gameObject.name : me.playerName;

        if (rightNameText != null)
            rightNameText.text = string.IsNullOrWhiteSpace(selected.playerName) ? selected.gameObject.name : selected.playerName;

        SetupSlider(leftIpSlider, leftIpMaxText, me != null ? me.currentIP : 0);
        SetupSlider(rightIpSlider, rightIpMaxText, selected.currentIP);
        RefreshSliderLabels();
    }

    private void SetupSlider(Slider slider, TMP_Text maxText, int maxValue)
    {
        if (slider == null) return;
        int safeMax = Mathf.Max(0, maxValue);
        slider.wholeNumbers = true;
        slider.minValue = 0;
        slider.maxValue = safeMax;
        slider.value = 0;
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

        bool ok = TradeManager.Instance.SubmitIPTrade(me, targetPlayer, giveIP, askIP, out string msg);
        if (feedbackText != null)
            feedbackText.text = msg;

        if (ok)
        {
            CloseAll();
        }
    }
}