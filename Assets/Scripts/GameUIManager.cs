using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class GameUIManager : MonoBehaviour
{
    public static GameUIManager Instance;

    [Header("HUD")]
    public TextMeshProUGUI playerNameText;
    public TextMeshProUGUI ipBalanceText;

    [Header("Modal Panel")]
    public GameObject eventCardPanel;
    public TextMeshProUGUI cardTitleText;
    public TextMeshProUGUI cardDescriptionText;

    [Header("Action Buttons (if not linked here, the code will find them automatically)")]
    public Button buyButton;
    public Button cancelButton;
    public Button upgradeButton;

    [Header("Controls")]
    public Button rollDiceButton;

    private void Awake()
    {
        if (Instance == null) Instance = this;
    }

    private void Start()
    {
        HideEventCard();
        FindButtons();
    }

    // Find the buttons and bind them
    private void FindButtons()
    {
        if (eventCardPanel == null) return;

        Button[] allBtns = eventCardPanel.GetComponentsInChildren<Button>(true);
        foreach (var btn in allBtns)
        {
            if (btn.name.Contains("Confirm")) buyButton = btn;
            if (btn.name.Contains("Cancel")) cancelButton = btn;
            if (btn.name.Contains("Upgrade")) upgradeButton = btn;
        }

        if (buyButton != null) { buyButton.onClick.RemoveAllListeners(); buyButton.onClick.AddListener(OnBuyClicked); }
        if (cancelButton != null) { cancelButton.onClick.RemoveAllListeners(); cancelButton.onClick.AddListener(OnCancelClicked); }
        if (upgradeButton != null) { upgradeButton.onClick.RemoveAllListeners(); upgradeButton.onClick.AddListener(OnUpgradeClicked); }
    }

    private void OnBuyClicked()
    {
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null && player.currentLandedTile != null)
        {
            TileData tile = player.currentLandedTile;
            if (tile.tileType == TileType.CulturalBuilding && string.IsNullOrEmpty(tile.ownerName) && player.currentIP >= tile.purchaseCost)
            {
                player.currentIP -= tile.purchaseCost;
                UpdatePlayerHUD("HENG JUN ZHE", player.currentIP);
                tile.SetPropertyOwner("HENG JUN ZHE", player.playerColor);
                Debug.Log("Purchase successful!");
            }
        }
        HideEventCard();
        FinishTurn();
    }

    private void OnUpgradeClicked()
    {
        PlayerController player = Object.FindAnyObjectByType<PlayerController>();
        if (player != null && player.currentLandedTile != null)
        {
            TileData tile = player.currentLandedTile;
            if (tile.ownerName == "HENG JUN ZHE" && tile.buildingLevel < 3 && player.currentIP >= tile.upgradeCost)
            {
                player.currentIP -= tile.upgradeCost;
                UpdatePlayerHUD("HENG JUN ZHE", player.currentIP);
                tile.UpgradeBuilding(player.playerColor);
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

    private void FinishTurn()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null) diceManager.ReadyForNextTurn();
    }

    public void UpdatePlayerHUD(string name, int ipAmount)
    {
        if (playerNameText != null) playerNameText.text = name;
        if (ipBalanceText != null) ipBalanceText.text = "IP: " + ipAmount;
    }

    public void ShowEventCard(string title, string description, bool showBuy = false, bool showUpgrade = false)
    {
        if (eventCardPanel != null)
        {
            eventCardPanel.SetActive(true);
            if (cardTitleText != null) cardTitleText.text = title;
            if (cardDescriptionText != null) cardDescriptionText.text = description;

            // If the buttons are not found, try finding them again
            if (buyButton == null) FindButtons();

            // Start laying out
            if (buyButton != null)
            {
                buyButton.gameObject.SetActive(showBuy);
                buyButton.GetComponent<RectTransform>().anchoredPosition = new Vector2(-80f, -110f);
            }

            if (cancelButton != null)
            {
                cancelButton.gameObject.SetActive(true);
                cancelButton.GetComponent<RectTransform>().anchoredPosition = (showBuy) ? new Vector2(80f, -110f) : new Vector2(0f, -110f);
            }

            if (upgradeButton != null)
            {
                upgradeButton.gameObject.SetActive(showUpgrade);
            }
        }
    }

    public void HideEventCard()
    {
        if (eventCardPanel != null) eventCardPanel.SetActive(false);
    }

    public void SetRollButtonInteractable(bool interactable)
    {
        if (rollDiceButton != null) rollDiceButton.interactable = interactable;
    }
}