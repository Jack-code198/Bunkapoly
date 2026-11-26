using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;
using TMPro;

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

        if (upgradePanel != null)
        {
            upgradePanel.SetActive(false);
        }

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

    private void Update()
    {
        if ((upgradePanel != null && upgradePanel.activeSelf) ||
            (TileBuyUI.Instance != null && TileBuyUI.Instance.buyPanel != null && TileBuyUI.Instance.buyPanel.activeSelf) ||
            (GameUIManager.Instance != null && GameUIManager.Instance.eventCardPanel != null && GameUIManager.Instance.eventCardPanel.activeSelf))
        {
            return;
        }

        Mouse mouse = Mouse.current ?? InputSystem.GetDevice<Mouse>();
        if (mouse == null || !mouse.leftButton.wasPressedThisFrame)
        {
            return;
        }

        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
        {
            return;
        }

        Camera cam = ResolveCamera();
        if (cam == null)
        {
            return;
        }

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        RaycastHit[] hits = Physics.RaycastAll(ray, 500f);
        if (hits == null || hits.Length == 0)
        {
            return;
        }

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
            PlayerController buyer = TileBuyUI.Instance.ResolveBuyerForTile(clickedTile);
            TileBuyUI.Instance.OpenForTile(clickedTile, buyer);
            if (TileBuyUI.Instance.buyPanel.activeSelf)
            {
                return;
            }
        }

        OpenForTile(clickedTile);
    }

    private Camera ResolveCamera()
    {
        if (targetCamera != null && targetCamera.isActiveAndEnabled)
        {
            return targetCamera;
        }

        if (Camera.main != null && Camera.main.isActiveAndEnabled)
        {
            return Camera.main;
        }

        Camera[] cams = Camera.allCameras;
        if (cams != null && cams.Length > 0)
        {
            return cams[0];
        }

        return null;
    }

    private PlayerController ResolveActivePlayer()
    {
        if (selectedTile != null && !string.IsNullOrEmpty(selectedTile.ownerName))
        {
            PlayerController[] all = Object.FindObjectsByType<PlayerController>();
            foreach (PlayerController p in all)
            {
                if (p != null && p.playerName == selectedTile.ownerName)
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
            if (players.Length > 0)
            {
                return players[0];
            }
        }

        return null;
    }

    private bool OwnsCompletedDistrict(PlayerController player, TileData tile)
    {
        if (tile == null) return false;

        if (!string.IsNullOrEmpty(tile.ownerName) && tile.IsDistrictCompletedByOwner(tile.ownerName))
        {
            return true;
        }

        if (player == null) return false;

        string districtKey = tile.GetDistrictKey();
        if (string.IsNullOrEmpty(districtKey)) return false;

        if (!string.IsNullOrEmpty(tile.colorGroup) && player.PlayerHasMonopoly(tile.colorGroup))
        {
            return true;
        }

        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        bool foundAnyInDistrict = false;

        foreach (TileData t in allTiles)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding) continue;
            if (t.GetDistrictKey() == districtKey)
            {
                foundAnyInDistrict = true;
                if (t.ownerName != player.playerName)
                {
                    return false;
                }
            }
        }

        return foundAnyInDistrict;
    }

    public void OpenForTile(TileData tile)
    {
        if (tile == null || tile.tileType != TileType.CulturalBuilding)
        {
            return;
        }

        selectedTile = tile;
        activePlayer = ResolveActivePlayer();

        if (TileBuyUI.Instance != null && TileBuyUI.Instance.buyPanel != null)
        {
            TileBuyUI.Instance.buyPanel.SetActive(false);
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.HideEventCard();
            if (GameUIManager.Instance.buyPanel != null)
            {
                GameUIManager.Instance.buyPanel.SetActive(false);
            }
        }

        if (CardEventUI.Instance != null)
        {
            CardEventUI.Instance.Dismiss();
        }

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

        if (upgradePanel != null)
        {
            upgradePanel.SetActive(false);
        }
    }

    private void RefreshUI()
    {
        if (selectedTile == null)
        {
            return;
        }

        int nextCost = selectedTile.GetNextUpgradeCost();
        int cost = nextCost > 0 ? nextCost : 150;
        bool isMaxLevel = selectedTile.buildingLevel >= 3;
        bool hasEnoughIP = activePlayer != null && activePlayer.currentIP >= cost;
        bool districtOk = !requireCompletedDistrictToUpgrade || OwnsCompletedDistrict(activePlayer, selectedTile);
        bool hasBuilding = selectedTile.buildingLevel >= 1;
        string districtLabel = selectedTile.GetDistrictKey();

        if (titleText != null)
        {
            titleText.text = string.IsNullOrEmpty(selectedTile.tileName)
                ? $"Tile {selectedTile.tileIndex} ({districtLabel})"
                : selectedTile.tileName;
        }

        if (infoText != null)
        {
            string owner = string.IsNullOrEmpty(selectedTile.ownerName) ? "Unowned" : selectedTile.ownerName;
            string districtStatus = $"{districtLabel}: {(districtOk ? "Completed" : "Incomplete")}";
            infoText.text = $"Owner: {owner}\nLevel: Lv.{selectedTile.buildingLevel} / 3\n{districtStatus}\nUpgrade Cost: {cost} IP";
        }

        if (upgradeButton != null)
        {
            upgradeButton.interactable = !isMaxLevel && hasEnoughIP && districtOk;
        }

        if (upgradeButtonText != null)
        {
            if (!districtOk)
            {
                upgradeButtonText.text = "Need Full District";
            }
            else if (isMaxLevel)
            {
                upgradeButtonText.text = "Max Level (Lv.3)";
            }
            else if (!hasEnoughIP)
            {
                upgradeButtonText.text = $"Need {cost} IP";
            }
            else if (!hasBuilding)
            {
                upgradeButtonText.text = $"Buy Lv.1 ({cost} IP)";
            }
            else
            {
                upgradeButtonText.text = $"Upgrade ({cost} IP)";
            }
        }
    }

    private void OnClickUpgradeOrBuyBuilding()
    {
        if (selectedTile == null)
        {
            return;
        }

        if (activePlayer == null)
        {
            activePlayer = ResolveActivePlayer();
        }

        if (activePlayer == null || selectedTile.buildingLevel >= 3)
        {
            return;
        }

        if (requireCompletedDistrictToUpgrade && !OwnsCompletedDistrict(activePlayer, selectedTile))
        {
            return;
        }

        int nextCost = selectedTile.GetNextUpgradeCost();
        int cost = nextCost > 0 ? nextCost : 150;
        if (activePlayer.currentIP < cost)
        {
            return;
        }

        activePlayer.currentIP -= cost;

        if (string.IsNullOrEmpty(selectedTile.ownerName))
        {
            selectedTile.ownerName = activePlayer.playerName;
        }

        if (selectedTile.buildingLevel <= 0)
        {
            selectedTile.buildingLevel = 1;
            selectedTile.SpawnOwnBuildingForCurrentLevel();
            selectedTile.RefreshTileUI();
        }
        else
        {
            selectedTile.UpgradeBuilding(activePlayer.playerColor);
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(activePlayer.playerName, activePlayer.currentIP);
        }

        RefreshUI();
    }
}