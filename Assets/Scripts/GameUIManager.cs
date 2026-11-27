using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class GameUIManager : MonoBehaviour
{
    public static GameUIManager Instance { get; private set; }

    [Header("Turn Message Panel & Text")]
    public GameObject turnMessagePanel;
    public TextMeshProUGUI turnMessageText;

    [Header("Other Players IP Panel (Row by Row)")]
    public GameObject otherPlayersIPPanel;
    public List<TextMeshProUGUI> rowPlayerIPTexts = new List<TextMeshProUGUI>();

    [Header("Modal Panels")]
    public GameObject eventCardPanel;
    public TextMeshProUGUI cardTitleText;
    public TextMeshProUGUI cardDescriptionText;
    public Button confirmButton;
    public Button cancelButton;
    public GameObject buyPanel;
    public GameObject upgradePanel;

    [Header("Controls")]
    public Button rollDiceButton;

    public event Action OnEventCardConfirm;
    public event Action OnEventCardCancel;

    private Action pendingConfirmCallback;
    private Action pendingCancelCallback;
    private bool isMainCameraMode = true;

    private static readonly string[] FixedSlotNames = { "Me", "Player 1", "Player 2", "Player 3" };

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (turnMessageText != null)
        {
            turnMessageText.raycastTarget = false;
        }

        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(false);
        }

        if (buyPanel != null)
        {
            buyPanel.SetActive(false);
        }

        if (upgradePanel != null)
        {
            upgradePanel.SetActive(false);
        }

        if (confirmButton != null)
        {
            confirmButton.onClick.RemoveAllListeners();
            confirmButton.onClick.AddListener(HandleConfirmClicked);
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(HandleCancelClicked);
        }

        HideCenterTurnMessage();
    }

    private void HandleConfirmClicked()
    {
        Action cb = pendingConfirmCallback;
        pendingConfirmCallback = null;
        pendingCancelCallback = null;
        HideEventCard();
        cb?.Invoke();
        OnEventCardConfirm?.Invoke();
    }

    private void HandleCancelClicked()
    {
        Action cb = pendingCancelCallback;
        pendingConfirmCallback = null;
        pendingCancelCallback = null;
        HideEventCard();
        cb?.Invoke();
        OnEventCardCancel?.Invoke();
    }

    private void ApplyTurnMessageVisibility(bool visible)
    {
        bool finalVisible = visible && isMainCameraMode;

        if (turnMessagePanel != null)
        {
            turnMessagePanel.SetActive(finalVisible);
        }

        if (turnMessageText != null)
        {
            turnMessageText.raycastTarget = false;
            turnMessageText.gameObject.SetActive(finalVisible);
        }
    }

    public void SetMainCameraMode(bool isMain)
    {
        isMainCameraMode = isMain;

        if (!isMainCameraMode)
        {
            HideCenterTurnMessage();
        }
        else if (turnMessageText != null && !string.IsNullOrEmpty(turnMessageText.text))
        {
            ApplyTurnMessageVisibility(true);
        }
        else
        {
            ApplyTurnMessageVisibility(false);
        }
    }

    public void ShowNotification(string message)
    {
        if (turnMessageText != null)
        {
            turnMessageText.text = message;
        }

        ApplyTurnMessageVisibility(!string.IsNullOrEmpty(message));
        Debug.Log($"[GameUIManager] {message}");
    }

    public void SetCenterTurnMessage(string message)
    {
        if (turnMessageText != null)
        {
            turnMessageText.text = message;
        }

        ApplyTurnMessageVisibility(!string.IsNullOrEmpty(message));
    }

    public void HideCenterTurnMessage()
    {
        ApplyTurnMessageVisibility(false);
    }

    public void ShowOtherPlayersIPPanel()
    {
        if (otherPlayersIPPanel != null)
        {
            otherPlayersIPPanel.SetActive(isMainCameraMode);
        }
        RefreshAllPlayerHUDs();
    }

    public void ShowOtherPlayersIPPanel(PlayerController currentPlayer)
    {
        ShowOtherPlayersIPPanel();
    }

    public void ShowOtherPlayersIPPanel(PlayerController[] players)
    {
        ShowOtherPlayersIPPanel();
    }

    public void HideOtherPlayersIPPanel()
    {
        if (otherPlayersIPPanel != null)
        {
            otherPlayersIPPanel.SetActive(false);
        }
    }

    public void SetRollButtonInteractable(bool interactable)
    {
        if (rollDiceButton != null)
        {
            rollDiceButton.interactable = interactable;
        }
    }

    public void UpdateMyHUD(string playerName, int currentIP)
    {
        UpdatePlayerHUD(playerName, currentIP);
    }

    private PlayerController FindPlayerByName(PlayerController[] players, string targetName)
    {
        if (players == null || string.IsNullOrEmpty(targetName)) return null;

        foreach (PlayerController p in players)
        {
            if (p != null && string.Equals(p.playerName, targetName, StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }

        if (string.Equals(targetName, "Me", StringComparison.OrdinalIgnoreCase))
        {
            foreach (PlayerController p in players)
            {
                if (p != null && !p.isBot)
                {
                    return p;
                }
            }
        }

        return null;
    }

    public void UpdatePlayerHUD(string playerName, int newIP)
    {
        PlayerController[] players = FindObjectsByType<PlayerController>();
        if (players != null)
        {
            foreach (PlayerController p in players)
            {
                if (p != null && string.Equals(p.playerName, playerName, StringComparison.OrdinalIgnoreCase))
                {
                    p.currentIP = newIP;
                }
            }
        }

        RefreshAllPlayerHUDs();
    }

    public void RefreshAllPlayerHUDs()
    {
        PlayerController[] players = FindObjectsByType<PlayerController>();
        for (int i = 0; i < rowPlayerIPTexts.Count; i++)
        {
            TextMeshProUGUI txt = rowPlayerIPTexts[i];
            if (txt == null) continue;

            string slotName = i < FixedSlotNames.Length ? FixedSlotNames[i] : "";
            PlayerController matched = FindPlayerByName(players, slotName);

            if (matched != null)
            {
                string displayName = string.IsNullOrEmpty(matched.playerName) ? slotName : matched.playerName;
                txt.text = $"{displayName}: {matched.currentIP} IP";
            }
            else if (!string.IsNullOrEmpty(slotName))
            {
                txt.text = $"{slotName}: 0 IP";
            }
        }
    }

    public void ShowEventCard(string title, string description)
    {
        HideBuyPanel();
        HideUpgradePanel();
        pendingConfirmCallback = null;
        pendingCancelCallback = null;

        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(true);
            eventCardPanel.transform.SetAsLastSibling();
        }
        if (cardTitleText != null)
        {
            cardTitleText.text = title;
        }
        if (cardDescriptionText != null)
        {
            cardDescriptionText.text = description;
        }
        if (confirmButton != null)
        {
            confirmButton.gameObject.SetActive(false);
        }
        if (cancelButton != null)
        {
            cancelButton.gameObject.SetActive(true);
        }
    }

    public void ShowEventCard(string title, string description, bool showConfirm, bool showCancel, Action onConfirm = null, Action onCancel = null)
    {
        ShowEventCard(title, description);
        pendingConfirmCallback = onConfirm;
        pendingCancelCallback = onCancel;

        if (confirmButton != null)
        {
            confirmButton.gameObject.SetActive(showConfirm);
        }
        if (cancelButton != null)
        {
            cancelButton.gameObject.SetActive(showCancel || showConfirm);
        }
    }

    public void HideEventCard()
    {
        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(false);
        }
    }

    public void SetBuyPanelVisible(bool visible)
    {
        if (visible)
        {
            HideEventCard();
            HideUpgradePanel();
        }

        if (buyPanel != null)
        {
            buyPanel.SetActive(visible);
            if (visible) buyPanel.transform.SetAsLastSibling();
        }
    }

    public void HideBuyPanel()
    {
        if (buyPanel != null)
        {
            buyPanel.SetActive(false);
        }
    }

    public void SetUpgradePanelVisible(bool visible)
    {
        if (visible)
        {
            HideEventCard();
            HideBuyPanel();
        }

        if (upgradePanel != null)
        {
            upgradePanel.SetActive(visible);
            if (visible) upgradePanel.transform.SetAsLastSibling();
        }
    }

    public void HideUpgradePanel()
    {
        if (upgradePanel != null)
        {
            upgradePanel.SetActive(false);
        }
    }
}