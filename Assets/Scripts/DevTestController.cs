using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class DevTestController : MonoBehaviour
{
    [Header("Test Setup On Start")]
    [Tooltip("Keep false so tiles stay unbuilt until their district is completed and upgraded.")]
    public bool grantAllPropertiesOnStart = false;
    public int startingTestIP = 99999;

    [Header("Click Behavior")]
    public bool clickTileToUpgrade = false;

    [Header("Manual Testing Keys")]
    public KeyCode addIPKey = KeyCode.M;
    public KeyCode rollDiceKey = KeyCode.Space;
    public KeyCode switchCameraKey = KeyCode.H;
    public KeyCode upgradeSelectedOrNearestKey = KeyCode.U;
    public KeyCode logBuildingPositionsKey = KeyCode.P;
    public KeyCode grantDistrict1Key = KeyCode.G; // 按 G 键一键集齐 District 1
    public KeyCode grantAllPropertiesKey = KeyCode.K; // 按 K 键一键集齐全图地皮

    public int addIPAmount = 5000;

    private TileData lastSelectedTile;

    private void Start()
    {
        if (grantAllPropertiesOnStart)
        {
            GrantAllPropertiesToActivePlayer();
        }
    }

    private void Update()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (kb.mKey.wasPressedThisFrame)
        {
            AddIPToPlayer();
        }

        if (kb.spaceKey.wasPressedThisFrame)
        {
            TriggerRollDice();
        }

        if (kb.hKey.wasPressedThisFrame)
        {
            SwitchCameraTarget();
        }

        if (kb.uKey.wasPressedThisFrame)
        {
            UpgradeSelectedOrNearestTile();
        }

        if (kb.pKey.wasPressedThisFrame)
        {
            LogAllBuildingPositions();
        }

        // 按 G 键一键购买并集齐 District 1
        if (kb.gKey.wasPressedThisFrame)
        {
            GrantSingleDistrictToActivePlayer("District_1");
        }

        // 按 K 键一键获得全图地皮
        if (kb.kKey.wasPressedThisFrame)
        {
            GrantAllPropertiesToActivePlayer();
        }
    }

    private PlayerController GetActivePlayer()
    {
        SmoothBoardCamera cam = UnityEngine.Object.FindAnyObjectByType<SmoothBoardCamera>();
        if (cam != null && cam.targetPlayer != null)
        {
            PlayerController p = cam.targetPlayer.GetComponent<PlayerController>();
            if (p != null) return p;
        }

        DiceManager diceManager = UnityEngine.Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null && diceManager.playerController != null)
        {
            return diceManager.playerController;
        }

        return UnityEngine.Object.FindAnyObjectByType<PlayerController>();
    }

    private bool OwnsCompletedDistrict(PlayerController player, TileData targetTile)
    {
        if (player == null || targetTile == null)
        {
            return false;
        }

        string districtKey = targetTile.GetDistrictKey();
        if (string.IsNullOrEmpty(districtKey))
        {
            return false;
        }

        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>();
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

    /// <summary>
    /// 测试专用：快捷键 G 直接将指定区域（默认 District_1）赋予当前玩家并自动生成建筑
    /// </summary>
    public void GrantSingleDistrictToActivePlayer(string targetDistrictKey)
    {
        PlayerController player = GetActivePlayer();
        if (player == null) return;

        player.currentIP = Mathf.Max(player.currentIP, startingTestIP);

        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>();
        int grantedCount = 0;

        foreach (TileData tile in allTiles)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;

            if (tile.GetDistrictKey() == targetDistrictKey)
            {
                tile.SetPropertyOwner(player.playerName, player.playerColor);
                grantedCount++;
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }

        Debug.Log($"[DevTest] Granted {grantedCount} tiles in '{targetDistrictKey}' and {player.currentIP} IP to {player.playerName}.");
    }

    public void GrantAllPropertiesToActivePlayer()
    {
        PlayerController player = GetActivePlayer();
        if (player == null) return;

        player.currentIP = Mathf.Max(player.currentIP, startingTestIP);

        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>();
        HashSet<string> districts = new HashSet<string>();

        foreach (TileData tile in allTiles)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;
            tile.SetPropertyOwner(player.playerName, player.playerColor);
            string key = tile.GetDistrictKey();
            if (!string.IsNullOrEmpty(key))
            {
                districts.Add(key);
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }

        Debug.Log($"[DevTest] Granted all CulturalBuildings and {player.currentIP} IP to {player.playerName}.");
    }

    private void UpgradeSelectedOrNearestTile()
    {
        PlayerController player = GetActivePlayer();
        if (player == null) return;

        TileData target = TileClickUpgradeUI.Instance != null && TileClickUpgradeUI.Instance.SelectedTile != null
            ? TileClickUpgradeUI.Instance.SelectedTile
            : lastSelectedTile;

        if (target == null || target.tileType != TileType.CulturalBuilding)
        {
            TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>();
            float bestDist = float.MaxValue;
            foreach (TileData t in allTiles)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding) continue;
                if (!OwnsCompletedDistrict(player, t)) continue;

                float d = Vector3.Distance(player.transform.position, t.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    target = t;
                }
            }
        }

        if (target != null)
        {
            lastSelectedTile = target;
            UpgradeTile(player, target);
        }
    }

    private void UpgradeTile(PlayerController player, TileData tile)
    {
        if (player == null || tile == null || tile.tileType != TileType.CulturalBuilding) return;

        string districtKey = tile.GetDistrictKey();
        if (!OwnsCompletedDistrict(player, tile))
        {
            Debug.Log($"[DevTest] Skipped {tile.tileName} ({districtKey}): {player.playerName} has not completed this district.");
            return;
        }

        if (tile.buildingLevel >= 3)
        {
            Debug.Log($"[DevTest] {tile.tileName} is already Lv.3 at {tile.transform.position}.");
            return;
        }

        tile.UpgradeBuilding(player.playerColor);

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }

        Debug.Log($"[DevTest] Upgraded {tile.tileName} (#{tile.tileIndex}, {districtKey}) -> Lv.{tile.buildingLevel} | Pos: {tile.transform.position}");
    }

    private void AddIPToPlayer()
    {
        PlayerController player = GetActivePlayer();
        if (player == null) return;

        player.currentIP += addIPAmount;
        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }
        Debug.Log($"[DevTest] +{addIPAmount} IP -> {player.playerName} (Now: {player.currentIP})");
    }

    private void TriggerRollDice()
    {
        DiceManager diceManager = UnityEngine.Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null)
        {
            diceManager.OnRollDiceButtonClicked();
        }
    }

    private void SwitchCameraTarget()
    {
        SmoothBoardCamera cam = UnityEngine.Object.FindAnyObjectByType<SmoothBoardCamera>();
        if (cam != null)
        {
            cam.CycleNextTarget();
            Debug.Log($"[DevTest] Camera target -> {(cam.targetPlayer != null ? cam.targetPlayer.name : "None")}");
        }
    }

    private void LogAllBuildingPositions()
    {
        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>();
        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding)
            {
                Debug.Log($"[BuildingPos] #{t.tileIndex} {t.tileName} ({t.GetDistrictKey()}) | Lv.{t.buildingLevel} | Owner: {(string.IsNullOrEmpty(t.ownerName) ? "None" : t.ownerName)} | Pos: {t.transform.position}");
            }
        }
    }
}