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
    [Tooltip("Optional: an Image in this popup that shows the pattern of the tile's zone (Zone 1-11).")]
    public Image zoneImage;

    [Header("Sell building (optional - if left empty a copy of the Upgrade button is created under it)")]
    public Button sellButton;
    public TextMeshProUGUI sellButtonText;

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

        EnsureSellButton();
        if (sellButton != null)
        {
            sellButton.onClick.RemoveAllListeners();
            sellButton.onClick.AddListener(OnClickSell);
        }
    }

    private Vector2 closeBasePos;
    private Vector2 panelBaseSize;
    private bool layoutCaptured;
    private const float SellGap = 10f;

    private void EnsureSellButton()
    {
        if (upgradeButton == null) return;
        if (sellButton == null)
        {
            GameObject copy = Instantiate(upgradeButton.gameObject, upgradeButton.transform.parent);
            copy.name = "SellButton_Auto";
            RectTransform rt = copy.GetComponent<RectTransform>();
            RectTransform src = upgradeButton.GetComponent<RectTransform>();
            rt.anchoredPosition = src.anchoredPosition + new Vector2(0f, -(src.rect.height + SellGap));
            sellButton = copy.GetComponent<Button>();
            sellButtonText = copy.GetComponentInChildren<TextMeshProUGUI>(true);
            Image img = copy.GetComponent<Image>();
            if (img != null) img.color = new Color(0.75f, 0.28f, 0.22f, 1f);
        }
        CaptureLayout();
    }

    private void CaptureLayout()
    {
        if (layoutCaptured) return;
        if (closeButton != null) closeBasePos = closeButton.GetComponent<RectTransform>().anchoredPosition;
        if (upgradePanel != null)
        {
            RectTransform prt = upgradePanel.GetComponent<RectTransform>();
            if (prt != null) panelBaseSize = prt.sizeDelta;
        }
        layoutCaptured = true;
    }

    // Pushes Close (and the panel) down when the Sell button is visible so they never overlap.
    private void ApplySellLayout(bool sellVisible)
    {
        if (sellButton == null || upgradeButton == null) return;
        CaptureLayout();
        float step = upgradeButton.GetComponent<RectTransform>().rect.height + SellGap;
        if (closeButton != null)
        {
            RectTransform crt = closeButton.GetComponent<RectTransform>();
            crt.anchoredPosition = closeBasePos + new Vector2(0f, sellVisible ? -step : 0f);
        }
        if (upgradePanel != null)
        {
            RectTransform prt = upgradePanel.GetComponent<RectTransform>();
            if (prt != null) prt.sizeDelta = panelBaseSize + new Vector2(0f, sellVisible ? step : 0f);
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
        if (StealTilesUI.IsOpen) return;   // the Smog picker is using board clicks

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

    /// <summary>No Zone Image assigned: create one inside the popup, between the title and the info text.</summary>
    private void EnsureZoneImage()
    {
        if (zoneImage != null || upgradePanel == null) return;
        Transform parent = upgradePanel.transform;
        GameObject go = new GameObject("ZonePattern", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(90f, 90f);
        if (titleText != null && infoText != null && titleText.transform.parent == infoText.transform.parent)
        {
            go.transform.SetParent(titleText.transform.parent, false);
            RectTransform a = titleText.rectTransform, b = infoText.rectTransform;
            rt.anchorMin = rt.anchorMax = a.anchorMin == a.anchorMax ? a.anchorMin : new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            Vector3 pa = a.localPosition, pb = b.localPosition;
            rt.localPosition = Vector3.Lerp(pa, pb, 0.42f);
        }
        Image im = go.GetComponent<Image>();
        im.raycastTarget = false;
        im.preserveAspect = true;
        zoneImage = im;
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

        EnsureZoneImage();
        TradePanelUI.ShowZonePattern(zoneImage, selectedTile);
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

        if (sellButton != null)
        {
            bool canSell = mine && hasBuilding && !movingNow;
            sellButton.gameObject.SetActive(mine && hasBuilding);
            ApplySellLayout(mine && hasBuilding);
            sellButton.interactable = canSell;
            if (sellButtonText != null)
                sellButtonText.text = gs != null ? $"Sell Lv.{selectedTile.buildingLevel} building (+{gs.SellValueOf(selectedTile)} IP)" : "Sell building";
        }
    }

    private void OnClickSell()
    {
        if (selectedTile == null || NetworkGameState.Instance == null) return;
        NetworkGameState.Instance.RequestSellBuilding(selectedTile);
    }

    private void OnClickUpgradeOrBuyBuilding()
    {
        if (selectedTile == null || NetworkGameState.Instance == null) return;
        NetworkGameState.Instance.RequestBuild(selectedTile);
    }
}