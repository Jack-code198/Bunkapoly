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
    public List<Image> rowPlayerAvatarImages = new List<Image>();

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

    private void Start()
    {
        SyncLocalPlayerNameAndAvatar();
        RefreshAllPlayerHUDs();
    }

    private void SyncLocalPlayerNameAndAvatar()
    {
        string savedName = MatchSessionData.PlayerName;
        if (string.IsNullOrWhiteSpace(savedName)) return;

        PlayerController[] players = FindObjectsByType<PlayerController>();
        if (players == null) return;

        foreach (PlayerController p in players)
        {
            if (p != null && (!p.isBot || string.Equals(p.playerName, "Me", StringComparison.OrdinalIgnoreCase)))
            {
                p.playerName = savedName;
                break;
            }
        }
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

    private PlayerController FindPlayerBySlot(PlayerController[] players, int slotIndex, string slotName)
    {
        if (players == null || players.Length == 0) return null;

        if (slotIndex == 0)
        {
            string savedName = MatchSessionData.PlayerName;
            foreach (PlayerController p in players)
            {
                if (p != null && (!p.isBot ||
                    string.Equals(p.playerName, "Me", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(p.playerName, savedName, StringComparison.OrdinalIgnoreCase)))
                {
                    return p;
                }
            }
        }

        foreach (PlayerController p in players)
        {
            if (p != null && string.Equals(p.playerName, slotName, StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }

        return null;
    }

    public void UpdatePlayerHUD(string playerName, int newIP)
    {
        PlayerController[] players = FindObjectsByType<PlayerController>();
        string savedName = MatchSessionData.PlayerName;

        if (players != null)
        {
            foreach (PlayerController p in players)
            {
                if (p == null) continue;
                bool isMatch = string.Equals(p.playerName, playerName, StringComparison.OrdinalIgnoreCase) ||
                               (string.Equals(playerName, "Me", StringComparison.OrdinalIgnoreCase) &&
                                (!p.isBot || string.Equals(p.playerName, savedName, StringComparison.OrdinalIgnoreCase)));

                if (isMatch)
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
        Sprite customAvatar = MatchSessionData.GetAvatarSprite();
        string savedName = MatchSessionData.PlayerName;

        for (int i = 0; i < rowPlayerIPTexts.Count; i++)
        {
            TextMeshProUGUI txt = rowPlayerIPTexts[i];
            if (txt == null) continue;

            string slotName = i < FixedSlotNames.Length ? FixedSlotNames[i] : "";
            PlayerController matched = FindPlayerBySlot(players, i, slotName);

            bool isLocalSlot = (i == 0) || (matched != null && (!matched.isBot ||
                                string.Equals(matched.playerName, savedName, StringComparison.OrdinalIgnoreCase)));

            if (matched != null)
            {
                string displayName = isLocalSlot ? savedName : (string.IsNullOrEmpty(matched.playerName) ? slotName : matched.playerName);
                if (isLocalSlot)
                {
                    matched.playerName = displayName;
                }

                txt.text = $"{displayName}: {matched.currentIP} IP";
            }
            else if (!string.IsNullOrEmpty(slotName))
            {
                string fallbackLabel = isLocalSlot ? savedName : slotName;
                txt.text = $"{fallbackLabel}: 0 IP";
            }

            if (isLocalSlot && customAvatar != null)
            {
                if (i < rowPlayerAvatarImages.Count && rowPlayerAvatarImages[i] != null)
                {
                    rowPlayerAvatarImages[i].sprite = customAvatar;
                    rowPlayerAvatarImages[i].color = Color.white;
                }
                else if (txt.transform.parent != null)
                {
                    Image rowImg = txt.transform.parent.GetComponentInChildren<Image>();
                    if (rowImg != null && rowImg.gameObject != txt.gameObject)
                    {
                        rowImg.sprite = customAvatar;
                        rowImg.color = Color.white;
                    }
                }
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