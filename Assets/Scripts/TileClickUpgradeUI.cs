using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using TMPro;

/// <summary>Click a tile on the board to see info / build or upgrade. All changes are server requests.</summary>
public class TileClickUpgradeUI : MonoBehaviour
{
    public static TileClickUpgradeUI Instance { get; private set; }

    [Header("UI References")]
    public GameObject upgradePanel;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI infoText;
    public Button upgradeButton;
    public TextMeshProUGUI upgradeButtonText;
    public Button closeButton;

    [Header("Camera")]
    public Camera targetCamera;

    [Header("Rules")]
    public bool requireCompletedDistrictToUpgrade = true;

    private TileData selectedTile;
    private PlayerController activePlayer;

    public TileData SelectedTile => selectedTile;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (upgradePanel != null) upgradePanel.SetActive(false);

        if (upgradeButton != null)
        {
            upgradeButton.onClick.RemoveAllListeners();
            upgradeButton.onClick.AddListener(OnClickUpgradeOrBuyBuilding);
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
        if (upgradePanel != null && upgradePanel.activeSelf && selectedTile != null) RefreshUI();
    }

    private void Update()
    {
        if ((upgradePanel != null && upgradePanel.activeSelf) ||
            (TileBuyUI.Instance != null && TileBuyUI.Instance.buyPanel != null && TileBuyUI.Instance.buyPanel.activeSelf) ||
            (GameUIManager.Instance != null && GameUIManager.Instance.eventCardPanel != null && GameUIManager.Instance.eventCardPanel.activeSelf))
        {
            return;
        }

        Mouse mouse = Mouse.current ?? InputSystem.GetDevice<Mouse>();
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame) return;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;

        Camera cam = ResolveCamera();
        if (cam == null) return;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        RaycastHit[] hits = Physics.RaycastAll(ray, 500f);
        if (hits == null || hits.Length == 0) return;

        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        TileData clickedTile = null;
        foreach (RaycastHit hit in hits)
        {
            TileData hitTile = hit.collider.GetComponentInParent<TileData>();
            if (hitTile != null && hitTile.tileType == TileType.CulturalBuilding)
            {
                clickedTile = hitTile;
                break;
            }
        }

        if (clickedTile == null) return;

        bool unowned = string.IsNullOrEmpty(clickedTile.ownerName);
        if (unowned && TileBuyUI.Instance != null && TileBuyUI.Instance.buyPanel != null)
        {
            TileBuyUI.Instance.OpenForTile(clickedTile, PlayerController.Local);
            if (TileBuyUI.Instance.buyPanel.activeSelf) return;
        }

        OpenForTile(clickedTile);
    }

    private Camera ResolveCamera()
    {
        if (targetCamera != null && targetCamera.isActiveAndEnabled) return targetCamera;
        if (Camera.main != null && Camera.main.isActiveAndEnabled) return Camera.main;

        Camera[] cams = Camera.allCameras;
        return (cams != null && cams.Length > 0) ? cams[0] : null;
    }

    private bool OwnsCompletedZone(TileData tile)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || tile == null) return false;
        int me = gs.LocalSeat;
        return me >= 0 && gs.OwnerSeatOf(tile.boardIndex) == me && gs.ZoneCompletedBySeat(me, tile);
    }

    public void OpenForTile(TileData tile)
    {
        if (tile == null || tile.tileType != TileType.CulturalBuilding) return;

        selectedTile = tile;
        activePlayer = PlayerController.Local;

        if (TileBuyUI.Instance != null && TileBuyUI.Instance.buyPanel != null) TileBuyUI.Instance.buyPanel.SetActive(false);

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.HideEventCard();
            if (GameUIManager.Instance.buyPanel != null) GameUIManager.Instance.buyPanel.SetActive(false);
        }

        if (CardEventUI.Instance != null) CardEventUI.Instance.Dismiss();

        if (upgradePanel != null)
        {
            upgradePanel.SetActive(true);
            upgradePanel.transform.SetAsLastSibling();
        }

        RefreshUI();
    }

    public void HidePanel()
    {
        selectedTile = null;
        if (upgradePanel != null) upgradePanel.SetActive(false);
    }

    private void RefreshUI()
    {
        if (selectedTile == null) return;
        NetworkGameState gs = NetworkGameState.Instance;

        int nextCost = selectedTile.GetNextUpgradeCost();
        int cost = nextCost > 0 ? nextCost : 150;
        bool isMaxLevel = selectedTile.buildingLevel >= 3;
        bool mine = activePlayer != null && selectedTile.ownerName == activePlayer.playerName;
        bool hasEnoughIP = activePlayer != null && activePlayer.currentIP >= cost;
        bool zoneOk = !requireCompletedDistrictToUpgrade || OwnsCompletedZone(selectedTile);
        bool hasBuilding = selectedTile.buildingLevel >= 1;
        bool movingNow = gs != null && gs.IsMyTurn && (gs.Phase == NetworkGameState.PhaseMoving || gs.Phase == NetworkGameState.PhaseLanding);
        string zoneLabel = selectedTile.GetDistrictKey();

        if (titleText != null)
            titleText.text = string.IsNullOrEmpty(selectedTile.tileName) ? $"Tile {selectedTile.tileIndex} ({zoneLabel})" : selectedTile.tileName;

        if (infoText != null)
        {
            string owner = string.IsNullOrEmpty(selectedTile.ownerName) ? "Unowned" : selectedTile.ownerName;
            string zoneStatus = $"{zoneLabel}: {(zoneOk ? "Completed" : "Incomplete")}";
            infoText.text = $"Owner: {owner}\nLevel: Lv.{selectedTile.buildingLevel} / 3\n{zoneStatus}\nBuilding Cost: {cost} IP";
        }

        if (upgradeButton != null)
            upgradeButton.interactable = mine && !isMaxLevel && hasEnoughIP && zoneOk && !movingNow;

        if (upgradeButtonText != null)
        {
            if (!mine) upgradeButtonText.text = "Not your property";
            else if (!zoneOk) upgradeButtonText.text = "Need Full Zone";
            else if (isMaxLevel) upgradeButtonText.text = "Max Level (Lv.3)";
            else if (movingNow) upgradeButtonText.text = "Finish your move first";
            else if (!hasEnoughIP) upgradeButtonText.text = $"Need {cost} IP";
            else if (!hasBuilding) upgradeButtonText.text = $"Buy Lv.1 ({cost} IP)";
            else upgradeButtonText.text = $"Upgrade ({cost} IP)";
        }
    }

    private void OnClickUpgradeOrBuyBuilding()
    {
        if (selectedTile == null || NetworkGameState.Instance == null) return;
        NetworkGameState.Instance.RequestBuild(selectedTile);
    }
}
