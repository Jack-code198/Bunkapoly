using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public class DevTestController : MonoBehaviour
{
    [Header("Test Setup On Start")]
    public bool grantAllPropertiesOnStart = false;
    public int startingTestIP = 99999;

    [Header("Single Zone Step By G Key (1..11)")]
    [Range(1, 11)]
    public int currentZoneIndex = 1;
    public bool autoAdvanceZoneAfterGrant = true;

    [Header("Manual Testing Keys")]
    public KeyCode addIPKey = KeyCode.M;
    public KeyCode rollDiceKey = KeyCode.Space;
    public KeyCode switchCameraKey = KeyCode.H;
    public KeyCode upgradeSelectedOrNearestKey = KeyCode.U;
    public KeyCode logBuildingPositionsKey = KeyCode.P;
    public KeyCode grantNextZoneKey = KeyCode.G;
    public KeyCode grantAllPropertiesKey = KeyCode.K;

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

        // 按 G 键：只 Buy 当前单个 Zone 的地皮（buildingLevel = 0，没有 Building）
        if (kb.gKey.wasPressedThisFrame)
        {
            GrantSingleZoneToActivePlayer(currentZoneIndex);
            if (autoAdvanceZoneAfterGrant)
            {
                currentZoneIndex = currentZoneIndex >= 11 ? 1 : currentZoneIndex + 1;
            }
        }

        // 按 K 键：只 Buy 全图地皮（buildingLevel = 0，没有 Building）
        if (kb.kKey.wasPressedThisFrame)
        {
            GrantAllPropertiesToActivePlayer();
        }
    }

    private PlayerController GetActivePlayer()
    {
        SmoothBoardCamera cam = Object.FindAnyObjectByType<SmoothBoardCamera>();
        if (cam != null && cam.targetPlayer != null)
        {
            PlayerController p = cam.targetPlayer.GetComponent<PlayerController>();
            if (p != null) return p;
        }

        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null && diceManager.playerController != null)
        {
            return diceManager.playerController;
        }

        PlayerController[] players = Object.FindObjectsByType<PlayerController>();
        foreach (var p in players)
        {
            if (p != null && (!p.isBot || p.playerName == "Me")) return p;
        }

        return players.Length > 0 ? players[0] : null;
    }

    /// <summary>
    /// 按 G 键：只 Buy 指定 Zone (1..11) 的地皮归属，不生成 Building（buildingLevel = 0）
    /// </summary>
    public void GrantSingleZoneToActivePlayer(int zoneNumber)
    {
        int clampedZone = Mathf.Clamp(zoneNumber, 1, 11);
        string targetZoneKey = $"Zone_{clampedZone}";

        PlayerController player = GetActivePlayer();
        if (player == null) return;

        player.currentIP = Mathf.Max(player.currentIP, startingTestIP);
        TileData[] allTiles = Object.FindObjectsByType<TileData>();

        int count = 0;
        foreach (TileData tile in allTiles)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;
            if (tile.districtID == clampedZone || tile.GetDistrictKey() == targetZoneKey)
            {
                tile.SetPropertyOwner(player.playerName, player.playerColor, 0);
                count++;
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
            // 已移除屏幕中央的 [DevTest] Bought Zone_x 通知提示
        }

        Debug.Log($"[DevTest] Bought {targetZoneKey} tiles ({count}) for {player.playerName}. No building until built/upgraded.");
    }

    public void GrantAllPropertiesToActivePlayer()
    {
        PlayerController player = GetActivePlayer();
        if (player == null) return;

        player.currentIP = Mathf.Max(player.currentIP, startingTestIP);
        TileData[] allTiles = Object.FindObjectsByType<TileData>();

        foreach (TileData tile in allTiles)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;
            tile.SetPropertyOwner(player.playerName, player.playerColor, 0);
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }

        Debug.Log($"[DevTest] Bought all tiles for {player.playerName} (buildingLevel = 0).");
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
            TileData[] allTiles = Object.FindObjectsByType<TileData>();
            float bestDist = float.MaxValue;
            foreach (TileData t in allTiles)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding) continue;
                if (t.ownerName != player.playerName) continue;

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

        if (tile.buildingLevel >= 3)
        {
            Debug.Log($"[DevTest] {tile.tileName} is already Lv.3.");
            return;
        }

        tile.UpgradeBuilding(player.playerColor);

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
        }

        Debug.Log($"[DevTest] {tile.tileName} -> Lv.{tile.buildingLevel}");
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
    }

    private void TriggerRollDice()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null)
        {
            diceManager.OnRollDiceButtonClicked();
        }
    }

    private void SwitchCameraTarget()
    {
        SmoothBoardCamera cam = Object.FindAnyObjectByType<SmoothBoardCamera>();
        if (cam != null)
        {
            cam.CycleNextTarget();
        }
    }

    private void LogAllBuildingPositions()
    {
        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        foreach (TileData t in allTiles)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding)
            {
                Debug.Log($"[BuildingPos] #{t.tileIndex} {t.tileName} ({t.GetDistrictKey()}) | Lv.{t.buildingLevel} | Owner: {t.ownerName}");
            }
        }
    }
}