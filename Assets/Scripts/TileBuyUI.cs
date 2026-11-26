using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class TileBuyUI : MonoBehaviour
{
    public static TileBuyUI Instance { get; private set; }

    [Header("UI References")]
    public GameObject buyPanel;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI infoText;
    public Button buyButton;
    public TextMeshProUGUI buyButtonText;
    public Button closeButton;

    private TileData targetTile;
    private PlayerController activePlayer;
    private bool buildingPurchaseMode;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        if (buyPanel == null)
        {
            buyPanel = gameObject;
        }

        if (buyPanel != null)
        {
            buyPanel.SetActive(false);
        }

        if (buyButton != null)
        {
            buyButton.onClick.RemoveAllListeners();
            buyButton.onClick.AddListener(OnClickBuy);
        }

        if (closeButton != null)
        {
            closeButton.onClick.RemoveAllListeners();
            closeButton.onClick.AddListener(HidePanel);
        }
    }

    public PlayerController ResolveBuyerForTile(TileData tile)
    {
        if (tile != null && !string.IsNullOrEmpty(tile.ownerName))
        {
            PlayerController[] all = Object.FindObjectsByType<PlayerController>();
            foreach (PlayerController p in all)
            {
                if (p != null && p.playerName == tile.ownerName)
                {
                    return p;
                }
            }
        }

        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null && diceManager.playerController != null && !diceManager.playerController.isBot)
        {
            return diceManager.playerController;
        }

        PlayerController[] players = Object.FindObjectsByType<PlayerController>();
        if (players != null)
        {
            foreach (PlayerController p in players)
            {
                if (p != null && p.playerName == "Me")
                {
                    return p;
                }
            }
            foreach (PlayerController p in players)
            {
                if (p != null && !p.isBot)
                {
                    return p;
                }
            }
            if (players.Length > 0)
            {
                return players[0];
            }
        }

        return null;
    }

    public void OpenForTile(TileData tile, PlayerController buyer = null)
    {
        if (tile == null || tile.tileType != TileType.CulturalBuilding)
        {
            return;
        }

        activePlayer = buyer != null ? buyer : ResolveBuyerForTile(tile);
        if (activePlayer == null)
        {
            return;
        }

        bool isUnownedTile = string.IsNullOrEmpty(tile.ownerName);
        string checkerOwner = !string.IsNullOrEmpty(tile.ownerName) ? tile.ownerName : activePlayer.playerName;
        bool districtDone = tile.IsDistrictCompletedByOwner(checkerOwner);

        if (!isUnownedTile && !(districtDone && tile.buildingLevel <= 0))
        {
            return;
        }

        targetTile = tile;
        buildingPurchaseMode = !isUnownedTile && districtDone && tile.buildingLevel <= 0;

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.HideEventCard();
            if (GameUIManager.Instance.upgradePanel != null)
            {
                GameUIManager.Instance.upgradePanel.SetActive(false);
            }
        }

        if (CardEventUI.Instance != null)
        {
            CardEventUI.Instance.Dismiss();
        }

        if (TileClickUpgradeUI.Instance != null && TileClickUpgradeUI.Instance.upgradePanel != null)
        {
            TileClickUpgradeUI.Instance.upgradePanel.SetActive(false);
        }

        if (buyPanel != null)
        {
            buyPanel.SetActive(true);
            buyPanel.transform.SetAsLastSibling();
        }

        RefreshUI();
    }

    public void HidePanel()
    {
        targetTile = null;
        buildingPurchaseMode = false;

        if (buyPanel != null)
        {
            buyPanel.SetActive(false);
        }
    }

    private void RefreshUI()
    {
        if (targetTile == null) return;

        int nextUpgradeCost = targetTile.GetNextUpgradeCost();
        int cost = buildingPurchaseMode
            ? (nextUpgradeCost > 0 ? nextUpgradeCost : 150)
            : (targetTile.purchaseCost > 0 ? targetTile.purchaseCost : 200);

        bool hasEnoughIP = activePlayer != null && activePlayer.currentIP >= cost;
        string district = targetTile.GetDistrictKey();

        if (titleText != null)
        {
            titleText.gameObject.SetActive(true);
            titleText.text = string.IsNullOrEmpty(targetTile.tileName)
                ? $"Tile {targetTile.tileIndex}"
                : targetTile.tileName;
        }

        if (infoText != null)
        {
            infoText.gameObject.SetActive(true);
            if (buildingPurchaseMode)
            {
                infoText.text = $"Owner: {targetTile.ownerName}\nDistrict: {district} (Completed)\nBuilding Cost: {cost} IP\nClick Buy to build Lv.1";
            }
            else
            {
                infoText.text = $"District: {district}\nTile Cost: {cost} IP\nBase Rent: {targetTile.baseRent} IP\nComplete District to buy building";
            }
        }

        if (buyButton != null)
        {
            buyButton.interactable = activePlayer != null && hasEnoughIP;
        }

        if (buyButtonText != null)
        {
            string actionLabel = buildingPurchaseMode ? "Buy Building" : "Buy Tile";
            buyButtonText.text = hasEnoughIP ? $"{actionLabel} ({cost} IP)" : $"Need {cost} IP";
        }
    }

    private void OnClickBuy()
    {
        if (targetTile == null) return;

        if (activePlayer == null)
        {
            activePlayer = ResolveBuyerForTile(targetTile);
        }
        if (activePlayer == null) return;

        if (buildingPurchaseMode)
        {
            int nextUpgradeCost = targetTile.GetNextUpgradeCost();
            int buildCost = nextUpgradeCost > 0 ? nextUpgradeCost : 150;
            if (activePlayer.currentIP < buildCost) return;

            activePlayer.currentIP -= buildCost;

            if (string.IsNullOrEmpty(targetTile.ownerName))
            {
                targetTile.ownerName = activePlayer.playerName;
            }

            targetTile.buildingLevel = 1;
            targetTile.SpawnOwnBuildingForCurrentLevel();
            targetTile.RefreshTileUI();
            Debug.Log($"[TileBuyUI] Spawned Lv.1 building on {targetTile.tileName} ({targetTile.GetDistrictKey()}) for {activePlayer.playerName}");
        }
        else
        {
            if (!string.IsNullOrEmpty(targetTile.ownerName)) return;

            int tileCost = targetTile.purchaseCost > 0 ? targetTile.purchaseCost : 200;
            if (activePlayer.currentIP < tileCost) return;

            activePlayer.currentIP -= tileCost;
            targetTile.SetPropertyOwner(activePlayer.playerName, activePlayer.playerColor);
            Debug.Log($"[TileBuyUI] Bought tile {targetTile.tileName} for {activePlayer.playerName}");
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(activePlayer.playerName, activePlayer.currentIP);
        }

        HidePanel();
    }
}