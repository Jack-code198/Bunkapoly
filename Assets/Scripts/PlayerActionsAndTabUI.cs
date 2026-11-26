using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

public class PlayerActionsAndTabUI : MonoBehaviour
{
    public static PlayerActionsAndTabUI Instance { get; private set; }

    [Header("Buy Panel")]
    public GameObject buyPanel;

    [Header("Tab Overview Panel")]
    public GameObject tabPanel;
    public TextMeshProUGUI objectiveText;

    [TextArea(3, 6)]
    public string objectiveSummary =
        "WIN: 4,000 IP | 2 Full Districts | 4 Lv.3 Buildings\n" +
        "LOSE: 0 IP (Bankrupt) or Surrender";

    [Header("Win Conditions Targets")]
    public int targetWinIP = 4000;
    public int targetWinDistricts = 2;
    public int targetWinMaxLevelBuildings = 4;

    [Header("My Properties Panel")]
    public Button propertiesButton;
    public GameObject myPropertiesPanel;
    public TextMeshProUGUI myPropertiesText;

    [Header("Simple Trade Panel")]
    public Button tradeButton;
    public GameObject tradePanel;
    public TMP_Dropdown targetPlayerDropdown;
    public TMP_Dropdown myBuildingDropdown;
    public TMP_Dropdown targetBuildingDropdown;
    public TMP_InputField ipOfferInput;
    public Button confirmTradeButton;
    public TextMeshProUGUI tradeStatusText;

    private PlayerController currentPlayer;
    private readonly List<PlayerController> otherPlayers = new List<PlayerController>();
    private readonly List<TileData> myOwnedBuildings = new List<TileData>();
    private readonly List<TileData> targetOwnedBuildings = new List<TileData>();

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        if (tabPanel != null && objectiveText == null)
        {
            objectiveText = tabPanel.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (buyPanel != null) buyPanel.SetActive(false);
        if (tabPanel != null) tabPanel.SetActive(false);
        if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
        if (tradePanel != null) tradePanel.SetActive(false);

        if (propertiesButton != null)
        {
            propertiesButton.onClick.RemoveAllListeners();
            propertiesButton.onClick.AddListener(ToggleMyPropertiesPanel);
        }

        if (tradeButton != null)
        {
            tradeButton.onClick.RemoveAllListeners();
            tradeButton.onClick.AddListener(ToggleTradePanel);
        }

        if (targetPlayerDropdown != null)
        {
            targetPlayerDropdown.onValueChanged.RemoveAllListeners();
            targetPlayerDropdown.onValueChanged.AddListener(_ => RebuildTradeBuildingDropdowns());
        }

        if (confirmTradeButton != null)
        {
            confirmTradeButton.onClick.RemoveAllListeners();
            confirmTradeButton.onClick.AddListener(ExecuteTrade);
        }

        RefreshTabPanel();
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current ?? InputSystem.GetDevice<Keyboard>();
        if (kb != null && kb.tabKey.wasPressedThisFrame)
        {
            ToggleTabPanel();
        }

        CheckGameWinLoseConditions();
    }

    public void ToggleTabPanel()
    {
        if (tabPanel == null) return;

        bool next = !tabPanel.activeSelf;
        tabPanel.SetActive(next);
        if (next)
        {
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (tradePanel != null) tradePanel.SetActive(false);
            tabPanel.transform.SetAsLastSibling();
            RefreshTabPanel();
        }
    }

    public void RefreshTabPanel()
    {
        if (tabPanel != null && objectiveText == null)
        {
            objectiveText = tabPanel.GetComponentInChildren<TextMeshProUGUI>(true);
        }

        if (objectiveText != null)
        {
            objectiveText.gameObject.SetActive(true);
            ResolvePlayers();

            string summaryText = string.IsNullOrWhiteSpace(objectiveSummary)
                ? "WIN: 4,000 IP | 2 Full Districts | 4 Lv.3 Buildings\nLOSE: 0 IP (Bankrupt) or Surrender"
                : objectiveSummary;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(summaryText);

            if (currentPlayer != null)
            {
                int completedDistricts = CountCompletedDistricts(currentPlayer);
                int lv3Count = CountLv3Buildings(currentPlayer);

                sb.AppendLine($"IP: {currentPlayer.currentIP:N0}/{targetWinIP:N0} | Districts: {completedDistricts}/{targetWinDistricts} | Lv.3: {lv3Count}/{targetWinMaxLevelBuildings}");
            }

            objectiveText.text = sb.ToString();
        }
    }

    public void CheckGameWinLoseConditions()
    {
        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>();
        if (allPlayers == null || allPlayers.Length == 0) return;

        foreach (PlayerController p in allPlayers)
        {
            if (p == null) continue;

            if (p.currentIP <= 0)
            {
                HandlePlayerBankrupt(p);
            }

            int districtsCount = CountCompletedDistricts(p);
            int lv3Count = CountLv3Buildings(p);

            if (p.currentIP >= targetWinIP || districtsCount >= targetWinDistricts || lv3Count >= targetWinMaxLevelBuildings)
            {
                TriggerVictory(p);
                return;
            }
        }
    }

    public void SurrenderPlayer(PlayerController player)
    {
        if (player == null) return;
        Debug.Log($"[Game Mechanics] Player {player.playerName} has surrendered!");
        HandlePlayerBankrupt(player);
    }

    private void HandlePlayerBankrupt(PlayerController player)
    {
        if (player == null) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        foreach (TileData tile in allTiles)
        {
            if (tile != null && tile.ownerName == player.playerName)
            {
                tile.SetPropertyOwner("", Color.white);
                tile.buildingLevel = 0;
                tile.ClearOwnBuilding();
            }
        }

        Debug.Log($"[Game Mechanics] Player {player.playerName} is Bankrupt / Eliminated.");
    }

    private void TriggerVictory(PlayerController winner)
    {
        Debug.Log($"[VICTORY] {winner.playerName} Wins the game!");
        if (objectiveText != null)
        {
            objectiveText.text = $"VICTORY! {winner.playerName} wins!";
        }
        Time.timeScale = 0f;
    }

    public int CountCompletedDistricts(PlayerController owner)
    {
        if (owner == null) return 0;
        HashSet<string> completedDistricts = new HashSet<string>();
        TileData[] allTiles = Object.FindObjectsByType<TileData>();

        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && !string.IsNullOrEmpty(t.ownerName))
            {
                if (t.ownerName == owner.playerName && t.IsDistrictCompletedByOwner(owner.playerName))
                {
                    string districtKey = t.GetDistrictKey();
                    if (!string.IsNullOrEmpty(districtKey)) completedDistricts.Add(districtKey);
                }
            }
        }
        return completedDistricts.Count;
    }

    public int CountLv3Buildings(PlayerController owner)
    {
        if (owner == null) return 0;
        int count = 0;
        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && t.ownerName == owner.playerName && t.buildingLevel >= 3)
            {
                count++;
            }
        }
        return count;
    }

    public void SetBuyPanelVisible(bool visible)
    {
        if (buyPanel == null) return;
        if (visible)
        {
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (tradePanel != null) tradePanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            buyPanel.SetActive(true);
            buyPanel.transform.SetAsLastSibling();
        }
        else buyPanel.SetActive(false);
    }

    public void HideBuyPanel() { if (buyPanel != null) buyPanel.SetActive(false); }

    private void ResolvePlayers()
    {
        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>();
        otherPlayers.Clear();
        currentPlayer = null;
        if (allPlayers == null || allPlayers.Length == 0) return;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p.playerName == "Me") { currentPlayer = p; break; }
        }
        if (currentPlayer == null) currentPlayer = allPlayers[0];

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p != currentPlayer) otherPlayers.Add(p);
        }
    }

    private List<TileData> GetOwnedCulturalBuildings(PlayerController owner)
    {
        List<TileData> result = new List<TileData>();
        if (owner == null) return result;
        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        if (allTiles == null) return result;

        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && t.ownerName == owner.playerName)
            {
                result.Add(t);
            }
        }

        result.Sort((a, b) =>
        {
            int districtCmp = a.districtID.CompareTo(b.districtID);
            if (districtCmp != 0) return districtCmp;
            return a.tileIndex.CompareTo(b.tileIndex);
        });

        return result;
    }

    private string FormatBuildingName(TileData tile)
    {
        string baseName = string.IsNullOrEmpty(tile.tileName) ? $"District {tile.districtID}" : tile.tileName;
        return $"{baseName} (Lv.{tile.buildingLevel})";
    }

    public void ToggleMyPropertiesPanel()
    {
        if (myPropertiesPanel == null) return;
        bool next = !myPropertiesPanel.activeSelf;
        myPropertiesPanel.SetActive(next);
        if (next)
        {
            myPropertiesPanel.transform.SetAsLastSibling();
            if (tradePanel != null) tradePanel.SetActive(false);
            if (buyPanel != null) buyPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            RefreshMyPropertiesPanel();
        }
    }

    public void RefreshMyPropertiesPanel()
    {
        ResolvePlayers();
        if (myPropertiesText == null) return;
        if (currentPlayer == null) { myPropertiesText.text = "No active player."; return; }

        List<TileData> owned = GetOwnedCulturalBuildings(currentPlayer);
        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"{currentPlayer.playerName} Cultural Buildings ({owned.Count})");

        if (owned.Count == 0) sb.AppendLine("• None");
        else
        {
            foreach (TileData t in owned) sb.AppendLine($"• {FormatBuildingName(t)}");
        }
        myPropertiesText.text = sb.ToString();
    }

    public void ToggleTradePanel()
    {
        if (tradePanel == null) return;
        bool next = !tradePanel.activeSelf;
        tradePanel.SetActive(next);
        if (next)
        {
            tradePanel.transform.SetAsLastSibling();
            if (myPropertiesPanel != null) myPropertiesPanel.SetActive(false);
            if (buyPanel != null) buyPanel.SetActive(false);
            if (tabPanel != null) tabPanel.SetActive(false);
            SetupTradeOptions();
        }
    }

    private void SetupTradeOptions()
    {
        ResolvePlayers();
        if (tradeStatusText != null) tradeStatusText.text = "";
        if (ipOfferInput != null) ipOfferInput.text = "";

        if (targetPlayerDropdown != null)
        {
            targetPlayerDropdown.ClearOptions();
            List<string> playerNames = new List<string>();
            foreach (PlayerController p in otherPlayers)
            {
                playerNames.Add(string.IsNullOrEmpty(p.playerName) ? p.name : p.playerName);
            }
            if (playerNames.Count == 0) playerNames.Add("No Other Player");
            targetPlayerDropdown.AddOptions(playerNames);
            targetPlayerDropdown.value = 0;
        }
        RebuildTradeBuildingDropdowns();
    }

    private void RebuildTradeBuildingDropdowns()
    {
        ResolvePlayers();
        myOwnedBuildings.Clear();
        myOwnedBuildings.AddRange(GetOwnedCulturalBuildings(currentPlayer));

        if (myBuildingDropdown != null)
        {
            myBuildingDropdown.ClearOptions();
            List<string> myOpts = new List<string> { "None" };
            foreach (TileData t in myOwnedBuildings) myOpts.Add(FormatBuildingName(t));
            myBuildingDropdown.AddOptions(myOpts);
            myBuildingDropdown.value = 0;
        }

        PlayerController selectedTarget = GetSelectedTargetPlayer();
        targetOwnedBuildings.Clear();
        targetOwnedBuildings.AddRange(GetOwnedCulturalBuildings(selectedTarget));

        if (targetBuildingDropdown != null)
        {
            targetBuildingDropdown.ClearOptions();
            List<string> targetOpts = new List<string> { "None" };
            foreach (TileData t in targetOwnedBuildings) targetOpts.Add(FormatBuildingName(t));
            targetBuildingDropdown.AddOptions(targetOpts);
            targetBuildingDropdown.value = 0;
        }
    }

    private PlayerController GetSelectedTargetPlayer()
    {
        if (targetPlayerDropdown == null || otherPlayers.Count == 0) return null;
        int idx = Mathf.Clamp(targetPlayerDropdown.value, 0, otherPlayers.Count - 1);
        return otherPlayers[idx];
    }

    private void ExecuteTrade()
    {
        ResolvePlayers();
        PlayerController target = GetSelectedTargetPlayer();
        if (currentPlayer == null || target == null)
        {
            if (tradeStatusText != null) tradeStatusText.text = "No valid target player.";
            return;
        }

        int myIdx = (myBuildingDropdown != null) ? myBuildingDropdown.value - 1 : -1;
        int targetIdx = (targetBuildingDropdown != null) ? targetBuildingDropdown.value - 1 : -1;

        TileData myOfferTile = (myIdx >= 0 && myIdx < myOwnedBuildings.Count) ? myOwnedBuildings[myIdx] : null;
        TileData targetOfferTile = (targetIdx >= 0 && targetIdx < targetOwnedBuildings.Count) ? targetOwnedBuildings[targetIdx] : null;

        int ipDelta = 0;
        if (ipOfferInput != null && !string.IsNullOrWhiteSpace(ipOfferInput.text))
        {
            if (!int.TryParse(ipOfferInput.text.Trim(), out ipDelta))
            {
                if (tradeStatusText != null) tradeStatusText.text = "Invalid IP number.";
                return;
            }
        }

        if (myOfferTile == null && targetOfferTile == null && ipDelta == 0)
        {
            if (tradeStatusText != null) tradeStatusText.text = "Select a building or enter IP.";
            return;
        }

        if (ipDelta > 0 && currentPlayer.currentIP < ipDelta)
        {
            if (tradeStatusText != null) tradeStatusText.text = "Not enough IP.";
            return;
        }

        if (ipDelta < 0 && target.currentIP < Mathf.Abs(ipDelta))
        {
            if (tradeStatusText != null) tradeStatusText.text = $"{target.playerName} lacks IP.";
            return;
        }

        bool anySuccess = false;

        if (myOfferTile != null && TradeManager.Instance != null)
        {
            if (TradeManager.Instance.ExecutePropertyTrade(currentPlayer, target, myOfferTile, 0))
            {
                anySuccess = true;
            }
        }

        if (targetOfferTile != null && TradeManager.Instance != null)
        {
            if (TradeManager.Instance.ExecutePropertyTrade(target, currentPlayer, targetOfferTile, 0))
            {
                anySuccess = true;
            }
        }

        if (ipDelta != 0)
        {
            if (ipDelta > 0)
            {
                currentPlayer.currentIP -= ipDelta;
                target.currentIP += ipDelta;
            }
            else
            {
                int absIp = Mathf.Abs(ipDelta);
                target.currentIP -= absIp;
                currentPlayer.currentIP += absIp;
            }
            anySuccess = true;
        }

        if (anySuccess)
        {
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(currentPlayer.playerName, currentPlayer.currentIP);
                GameUIManager.Instance.UpdatePlayerHUD(target.playerName, target.currentIP);
            }

            RefreshMyPropertiesPanel();
            RefreshTabPanel();
            CheckGameWinLoseConditions();

            if (tradeStatusText != null) tradeStatusText.text = "Trade completed!";
            SetupTradeOptions();
        }
        else if (tradeStatusText != null)
        {
            tradeStatusText.text = "Trade failed.";
        }
    }
}