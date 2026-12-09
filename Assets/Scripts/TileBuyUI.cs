using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>Buy-tile / build panel. Only sends requests; the server validates and applies them.</summary>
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
    [Tooltip("Optional: an Image in this popup that shows the pattern of the tile's zone (Zone 1-11).")]
    public Image zoneImage;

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

        if (buyPanel == null) buyPanel = gameObject;
        if (buyPanel != null) buyPanel.SetActive(false);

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

    private void OnEnable() { NetworkGameState.OnStateChanged += HandleStateChanged; }
    private void OnDisable() { NetworkGameState.OnStateChanged -= HandleStateChanged; }
    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void HandleStateChanged()
    {
        if (buyPanel != null && buyPanel.activeSelf && targetTile != null)
        {
            // Tile got bought/built by someone else (or by us): close or refresh.
            bool unowned = string.IsNullOrEmpty(targetTile.ownerName);
            if (!buildingPurchaseMode && !unowned) { HidePanel(); return; }
            RefreshUI();
        }
    }

    /// <summary>The buyer is always the local human player.</summary>
    public PlayerController ResolveBuyerForTile(TileData tile)
    {
        return PlayerController.Local;
    }

    public void OpenForTile(TileData tile, PlayerController buyer = null)
    {
        if (tile == null || tile.tileType != TileType.CulturalBuilding) return;

        NetworkGameState gs = NetworkGameState.Instance;
        activePlayer = PlayerController.Local;
        if (gs == null || activePlayer == null) return;

        bool isUnownedTile = string.IsNullOrEmpty(tile.ownerName);
        bool ownedByMe = !isUnownedTile && tile.ownerName == activePlayer.playerName;
        bool zoneDone = ownedByMe && gs.ZoneCompletedBySeat(gs.LocalSeat, tile);

        // Only: unowned tile (buy), or my own tile in a completed zone with no building yet.
        if (!isUnownedTile && !(zoneDone && tile.buildingLevel <= 0)) return;

        targetTile = tile;
        buildingPurchaseMode = !isUnownedTile;

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.HideEventCard();
            if (GameUIManager.Instance.upgradePanel != null) GameUIManager.Instance.upgradePanel.SetActive(false);
        }

        if (CardEventUI.Instance != null) CardEventUI.Instance.Dismiss();

        if (TileClickUpgradeUI.Instance != null && TileClickUpgradeUI.Instance.upgradePanel != null)
            TileClickUpgradeUI.Instance.upgradePanel.SetActive(false);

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
        if (buyPanel != null) buyPanel.SetActive(false);
    }

    private void RefreshUI()
    {
        if (targetTile == null) return;
        NetworkGameState gs = NetworkGameState.Instance;

        int nextUpgradeCost = targetTile.GetNextUpgradeCost();
        int cost = buildingPurchaseMode
            ? (nextUpgradeCost > 0 ? nextUpgradeCost : 150)
            : (targetTile.purchaseCost > 0 ? targetTile.purchaseCost : 200);

        bool hasEnoughIP = activePlayer != null && activePlayer.currentIP >= cost;
        bool myTurnOk = gs != null && (buildingPurchaseMode || gs.CanActAsBuyerNow);
        string zoneKey = targetTile.GetDistrictKey();

        TradePanelUI.ShowZonePattern(zoneImage, targetTile);
        if (titleText != null)
        {
            titleText.gameObject.SetActive(true);
            titleText.text = string.IsNullOrEmpty(targetTile.tileName) ? $"Tile {targetTile.tileIndex}" : targetTile.tileName;
        }

        if (infoText != null)
        {
            infoText.gameObject.SetActive(true);
            if (buildingPurchaseMode)
                infoText.text = $"Owner: {targetTile.ownerName}\nZone: {zoneKey} (Completed)\nBuilding Cost: {cost} IP\nClick Buy to build Lv.1";
            else
                infoText.text = $"Zone: {zoneKey}\nTile Cost: {cost} IP\nBase Rent: {targetTile.baseRent} IP\nNo building until built" +
                                (myTurnOk ? "" : "\n(You can buy on your own turn, before rolling)");
        }

        if (buyButton != null) buyButton.interactable = hasEnoughIP && myTurnOk;

        if (buyButtonText != null)
        {
            string actionLabel = buildingPurchaseMode ? "Buy Building" : "Buy Tile";
            if (!myTurnOk) buyButtonText.text = "Not your turn";
            else buyButtonText.text = hasEnoughIP ? $"{actionLabel} ({cost} IP)" : $"Need {cost} IP";
        }
    }

    private void OnClickBuy()
    {
        if (targetTile == null || NetworkGameState.Instance == null) return;

        if (buildingPurchaseMode) NetworkGameState.Instance.RequestBuild(targetTile);
        else NetworkGameState.Instance.RequestBuy(targetTile);

        HidePanel();
    }
}