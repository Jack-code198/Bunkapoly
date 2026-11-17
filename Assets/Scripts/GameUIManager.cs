using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class GameUIManager : MonoBehaviour
{
    public static GameUIManager Instance;

    [Header("HUD (Personal Player Info)")]
    public TextMeshProUGUI playerNameText;
    public TextMeshProUGUI ipBalanceText;
    public TextMeshProUGUI notificationText;

    [Header("Turn Message Panel & Text")]
    public GameObject turnMessagePanel;
    public TextMeshProUGUI turnMessageText;

    [Header("Other Players IP Panel")]
    public GameObject otherPlayersIPPanel;
    public TextMeshProUGUI otherPlayersIPText;

    [Header("Modal Panel")]
    public GameObject eventCardPanel;
    public TextMeshProUGUI cardTitleText;
    public TextMeshProUGUI cardDescriptionText;

    [Header("Action Buttons")]
    public Button buyButton;
    public Button cancelButton;
    public Button upgradeButton;

    [Header("Controls")]
    public Button rollDiceButton;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
    }

    private void Start()
    {
        HideEventCard();
        HideCenterTurnMessage();
        HideOtherPlayersIPPanel();

        if (buyButton != null)
        {
            buyButton.onClick.RemoveAllListeners();
            buyButton.onClick.AddListener(OnBuyClicked);
        }

        if (cancelButton != null)
        {
            cancelButton.onClick.RemoveAllListeners();
            cancelButton.onClick.AddListener(OnCancelClicked);
        }

        if (upgradeButton != null)
        {
            upgradeButton.onClick.RemoveAllListeners();
            upgradeButton.onClick.AddListener(OnUpgradeClicked);
        }
    }

    private void OnBuyClicked()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        PlayerController player = (diceManager != null) ? diceManager.playerController : Object.FindAnyObjectByType<PlayerController>();

        if (player != null && player.currentLandedTile != null)
        {
            TileData tile = player.currentLandedTile;
            if (tile.tileType == TileType.CulturalBuilding && string.IsNullOrEmpty(tile.ownerName) && player.currentIP >= tile.purchaseCost)
            {
                player.currentIP -= tile.purchaseCost;
                tile.SetPropertyOwner(player.playerName, player.playerColor);
                UpdatePlayerHUD(player.playerName, player.currentIP);
                ShowNotification($"Purchased {tile.tileName}");
            }
        }
        HideEventCard();
        FinishTurn();
    }

    private void OnCancelClicked()
    {
        HideEventCard();
        FinishTurn();
    }

    private void OnUpgradeClicked()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        PlayerController player = (diceManager != null) ? diceManager.playerController : Object.FindAnyObjectByType<PlayerController>();

        if (player != null && player.currentLandedTile != null)
        {
            TileData tile = player.currentLandedTile;
            if (tile.ownerName == player.playerName && tile.buildingLevel < 3 && player.currentIP >= tile.upgradeCost)
            {
                player.currentIP -= tile.upgradeCost;
                tile.UpgradeBuilding(player.playerColor);
                UpdatePlayerHUD(player.playerName, player.currentIP);
                ShowNotification($"Upgraded {tile.tileName}");
            }
        }
        HideEventCard();
        FinishTurn();
    }

    private void FinishTurn()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null)
        {
            diceManager.ReadyForNextTurn();
        }
    }

    public void UpdatePlayerHUD(string name, int ipAmount)
    {
        UpdateMyHUD(name, ipAmount);
    }

    public void UpdateMyHUD(string name, int ipAmount)
    {
        if (playerNameText != null)
        {
            playerNameText.text = name;
        }
        if (ipBalanceText != null)
        {
            ipBalanceText.text = "IP: " + ipAmount;
        }
    }

    public void ShowOtherPlayersIPPanel(PlayerController[] allPlayers)
    {
        if (otherPlayersIPPanel == null)
        {
            Transform panelTrans = transform.Find("OtherPlayersIPPanel") ?? GameObject.Find("OtherPlayersIPPanel")?.transform;
            if (panelTrans != null)
            {
                otherPlayersIPPanel = panelTrans.gameObject;
            }
        }

        if (otherPlayersIPPanel != null)
        {
            otherPlayersIPPanel.SetActive(true);
        }

        if (otherPlayersIPText != null)
        {
            string info = "PLAYERS IP\n";
            foreach (var p in allPlayers)
            {
                if (p != null)
                {
                    info += $"{p.playerName}: <color=yellow>{p.currentIP} IP</color>\n";
                }
            }
            otherPlayersIPText.text = info;
        }
    }

    public void HideOtherPlayersIPPanel()
    {
        if (otherPlayersIPPanel == null)
        {
            Transform panelTrans = transform.Find("OtherPlayersIPPanel") ?? GameObject.Find("OtherPlayersIPPanel")?.transform;
            if (panelTrans != null)
            {
                otherPlayersIPPanel = panelTrans.gameObject;
            }
        }

        if (otherPlayersIPPanel != null)
        {
            otherPlayersIPPanel.SetActive(false);
        }
    }

    public void SetCenterTurnMessage(string message)
    {
        if (turnMessagePanel == null)
        {
            Transform panelTrans = transform.Find("TurnMessagePanel") ?? GameObject.Find("TurnMessagePanel")?.transform;
            if (panelTrans != null)
            {
                turnMessagePanel = panelTrans.gameObject;
            }
        }

        if (turnMessagePanel != null)
        {
            turnMessagePanel.SetActive(true);
        }

        if (turnMessageText != null)
        {
            turnMessageText.text = message;
        }
    }

    public void HideCenterTurnMessage()
    {
        if (turnMessagePanel == null)
        {
            Transform panelTrans = transform.Find("TurnMessagePanel") ?? GameObject.Find("TurnMessagePanel")?.transform;
            if (panelTrans != null)
            {
                turnMessagePanel = panelTrans.gameObject;
            }
        }

        if (turnMessagePanel != null)
        {
            turnMessagePanel.SetActive(false);
        }

        if (turnMessageText != null)
        {
            turnMessageText.text = string.Empty;
        }
    }

    public void ShowNotification(string message)
    {
        if (notificationText != null)
        {
            notificationText.text = message;
            CancelInvoke("ClearNotification");
            Invoke("ClearNotification", 3f);
        }
    }

    private void ClearNotification()
    {
        if (notificationText != null)
        {
            notificationText.text = string.Empty;
        }
    }

    public void ShowEventCard(string title, string description, bool showBuy = false, bool showUpgrade = false)
    {
        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(true);
            if (cardTitleText != null)
            {
                cardTitleText.text = title;
            }
            if (cardDescriptionText != null)
            {
                cardDescriptionText.text = description;
            }

            if (buyButton != null)
            {
                buyButton.gameObject.SetActive(showBuy);
            }
            if (upgradeButton != null)
            {
                upgradeButton.gameObject.SetActive(showUpgrade);
            }
            if (cancelButton != null)
            {
                cancelButton.gameObject.SetActive(true);
            }

            if (rollDiceButton != null)
            {
                rollDiceButton.gameObject.SetActive(false);
            }
        }
    }

    public void HideEventCard()
    {
        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(false);
        }
    }

    public void SetRollButtonInteractable(bool interactable)
    {
        if (rollDiceButton != null)
        {
            rollDiceButton.interactable = interactable;
        }
    }
}