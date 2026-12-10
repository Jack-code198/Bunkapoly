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

    [Header("Other Players IP Panel (Row by Row). Row 0 = local player, rows 1..3 = the other seats")]
    public GameObject otherPlayersIPPanel;
    public List<TextMeshProUGUI> rowPlayerIPTexts = new List<TextMeshProUGUI>();
    public List<Image> rowPlayerAvatarImages = new List<Image>();

    [Header("Modal Panels")]
    public GameObject eventCardPanel;
    public TextMeshProUGUI cardTitleText;
    public TextMeshProUGUI cardDescriptionText;
    [Tooltip("Optional: the picture on this popup (the white square). It shows the pattern of the tile's zone (Zone 1-11) when the popup is about a tile.")]
    public Image cardZoneImage;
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

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (turnMessageText != null) turnMessageText.raycastTarget = false;
        if (eventCardPanel != null) eventCardPanel.SetActive(false);
        if (buyPanel != null) buyPanel.SetActive(false);
        if (upgradePanel != null) upgradePanel.SetActive(false);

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

    private void OnEnable()
    {
        MatchSessionData.OnProfileUpdated += RefreshAllPlayerHUDs;
        RoomPlayerState.OnAnyPlayerStateUpdated += RefreshAllPlayerHUDs;
    }

    private void OnDisable()
    {
        MatchSessionData.OnProfileUpdated -= RefreshAllPlayerHUDs;
        RoomPlayerState.OnAnyPlayerStateUpdated -= RefreshAllPlayerHUDs;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        RefreshAllPlayerHUDs();
    }

    // ------------------------------------------------------------------
    //  HUD slots: slot 0 = local player, slots 1..3 = remaining seats in seat order
    // ------------------------------------------------------------------
    public PlayerController GetPlayerForSlot(int slot)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.SeatCount == 0) return null;

        int local = gs.LocalSeat;
        if (slot == 0 && local >= 0) return gs.GetPlayer(local);

        int wanted = local >= 0 ? slot - 1 : slot;
        int counter = 0;
        for (int seat = 0; seat < gs.SeatCount; seat++)
        {
            if (seat == local) continue;
            if (counter == wanted) return gs.GetPlayer(seat);
            counter++;
        }
        return null;
    }

    public int GetSlotForPlayer(PlayerController p)
    {
        if (p == null) return -1;
        for (int i = 0; i < Mathf.Max(4, rowPlayerIPTexts.Count); i++)
            if (GetPlayerForSlot(i) == p) return i;
        return -1;
    }

    public void RefreshAllPlayerHUDs()
    {
        NetworkGameState gs = NetworkGameState.Instance;

        for (int i = 0; i < rowPlayerIPTexts.Count; i++)
        {
            TextMeshProUGUI txt = rowPlayerIPTexts[i];
            if (txt == null) continue;

            PlayerController pc = GetPlayerForSlot(i);
            Image avatar = (i < rowPlayerAvatarImages.Count) ? rowPlayerAvatarImages[i] : null;

            if (pc == null)
            {
                txt.gameObject.SetActive(false);
                if (avatar != null) avatar.gameObject.SetActive(false);
                continue;
            }

            txt.gameObject.SetActive(true);
            if (avatar != null) avatar.gameObject.SetActive(true);

            string marker = "";
            if (pc.isBankrupt) marker = " [OUT]";
            else if (gs != null && gs.CurrentSeat == pc.playerID && !gs.GameEnded) marker = " <";
            if (!pc.isBankrupt && pc.currentIP <= 0)
                txt.text = $"<color=#FF6B6B>{pc.playerName}: {pc.currentIP} IP (DEBT){marker}</color>";   // 0 or below: must recover before their next turn
            else
                txt.text = $"{pc.playerName}: {pc.currentIP} IP{marker}";

            Sprite sp = null;
            if (TradeManager.Instance != null) sp = TradeManager.Instance.GetPlayerAvatar(pc);
            if (sp != null)
            {
                Image target = avatar;
                if (target == null && txt.transform.parent != null)
                {
                    Image rowImg = txt.transform.parent.GetComponentInChildren<Image>();
                    if (rowImg != null && rowImg.gameObject != txt.gameObject) target = rowImg;
                }

                if (target != null)
                {
                    target.sprite = sp;
                    target.color = Color.white;
                    target.preserveAspect = true;
                }
            }
        }
    }

    // ------------------------------------------------------------------
    //  Event card (modal)
    // ------------------------------------------------------------------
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
        if (cardTitleText != null) cardTitleText.text = title;
        if (cardDescriptionText != null) cardDescriptionText.text = description;
        EnsureCardZoneImage();
        if (cardZoneImage != null) cardZoneImage.gameObject.SetActive(false);   // a tile popup switches it on again
        if (confirmButton != null) confirmButton.gameObject.SetActive(false);
        if (cancelButton != null) cancelButton.gameObject.SetActive(true);
    }

    /// <summary>If Card Zone Image was not assigned, use the plain square picture already inside the card popup (not a button, not the background). Nothing is added to your layout.</summary>
    private void EnsureCardZoneImage()
    {
        if (cardZoneImage != null || eventCardPanel == null) return;
        Image rootBg = eventCardPanel.GetComponent<Image>();
        foreach (Image im in eventCardPanel.GetComponentsInChildren<Image>(true))
        {
            if (im == rootBg) continue;
            if (im.GetComponentInParent<Button>(true) != null) continue;
            if (im.GetComponent<TMP_Text>() != null) continue;
            RectTransform rt = im.rectTransform;
            float w = rt.rect.width, h = rt.rect.height;
            if (w < 30f || h < 30f || Mathf.Abs(w - h) > 0.15f * Mathf.Max(w, h)) continue;
            cardZoneImage = im;
            return;
        }
    }

    public void ShowEventCard(string title, string description, bool showConfirm, bool showCancel, Action onConfirm = null, Action onCancel = null, TileData zoneTile = null)
    {
        ShowEventCard(title, description);
        if (cardZoneImage != null && zoneTile != null) TradePanelUI.ShowZonePattern(cardZoneImage, zoneTile);
        pendingConfirmCallback = onConfirm;
        pendingCancelCallback = onCancel;

        if (confirmButton != null) confirmButton.gameObject.SetActive(showConfirm);
        if (cancelButton != null) cancelButton.gameObject.SetActive(showCancel || showConfirm);
    }

    public void HideEventCard()
    {
        if (eventCardPanel != null) eventCardPanel.SetActive(false);
    }

    // ------------------------------------------------------------------
    //  Turn message
    // ------------------------------------------------------------------
    private void ApplyTurnMessageVisibility(bool visible)
    {
        bool finalVisible = visible && isMainCameraMode;

        if (turnMessagePanel != null) turnMessagePanel.SetActive(finalVisible);
        if (turnMessageText != null)
        {
            turnMessageText.raycastTarget = false;
            turnMessageText.gameObject.SetActive(finalVisible);
        }
    }

    public void SetMainCameraMode(bool isMain)
    {
        isMainCameraMode = isMain;

        if (!isMainCameraMode) HideCenterTurnMessage();
        else if (turnMessageText != null && !string.IsNullOrEmpty(turnMessageText.text)) ApplyTurnMessageVisibility(true);
        else ApplyTurnMessageVisibility(false);
    }

    [Header("Notifications")]
    [Tooltip("A notification replaces the turn message for this many seconds, then the turn message comes back. Keeps long texts from covering the Roll Dice button.")]
    public float notificationSeconds = 2.5f;

    private string baseCenterMessage = "";
    private Coroutine notifyRoutine;

    public void ShowNotification(string message)
    {
        Debug.Log($"[GameUIManager] {message}");
        if (turnMessageText != null) turnMessageText.text = message;
        ApplyTurnMessageVisibility(!string.IsNullOrEmpty(message));

        if (notifyRoutine != null) StopCoroutine(notifyRoutine);
        if (!string.IsNullOrEmpty(message) && isActiveAndEnabled)
            notifyRoutine = StartCoroutine(RestoreTurnMessageAfter(notificationSeconds));
    }

    private System.Collections.IEnumerator RestoreTurnMessageAfter(float seconds)
    {
        yield return new WaitForSecondsRealtime(Mathf.Max(0.5f, seconds));
        notifyRoutine = null;
        if (turnMessageText != null) turnMessageText.text = baseCenterMessage;
        ApplyTurnMessageVisibility(!string.IsNullOrEmpty(baseCenterMessage));
    }

    public void SetCenterTurnMessage(string message)
    {
        baseCenterMessage = message ?? "";
        if (notifyRoutine != null) { StopCoroutine(notifyRoutine); notifyRoutine = null; }
        if (turnMessageText != null) turnMessageText.text = message;
        ApplyTurnMessageVisibility(!string.IsNullOrEmpty(message));
    }

    public void HideCenterTurnMessage()
    {
        baseCenterMessage = "";
        if (notifyRoutine != null) { StopCoroutine(notifyRoutine); notifyRoutine = null; }
        ApplyTurnMessageVisibility(false);
    }

    // ------------------------------------------------------------------
    //  Panels / controls
    // ------------------------------------------------------------------
    public void ShowOtherPlayersIPPanel()
    {
        if (otherPlayersIPPanel != null) otherPlayersIPPanel.SetActive(isMainCameraMode);
        RefreshAllPlayerHUDs();
    }

    public void ShowOtherPlayersIPPanel(PlayerController currentPlayer) { ShowOtherPlayersIPPanel(); }
    public void ShowOtherPlayersIPPanel(PlayerController[] players) { ShowOtherPlayersIPPanel(); }

    public void HideOtherPlayersIPPanel()
    {
        if (otherPlayersIPPanel != null) otherPlayersIPPanel.SetActive(false);
    }

    public void SetRollButtonInteractable(bool interactable)
    {
        if (rollDiceButton != null) rollDiceButton.interactable = interactable;
    }

    /// <summary>Compatibility: values come from the server now, this only refreshes the HUD.</summary>
    public void UpdateMyHUD(string playerName, int currentIP) { RefreshAllPlayerHUDs(); }
    public void UpdatePlayerHUD(string playerName, int newIP) { RefreshAllPlayerHUDs(); }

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
        if (buyPanel != null) buyPanel.SetActive(false);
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
        if (upgradePanel != null) upgradePanel.SetActive(false);
    }
}