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

        // Press G: Buy only the current single Zone's property tiles (buildingLevel = 0, no Building)
        if (kb.gKey.wasPressedThisFrame)
        {
            GrantSingleZoneToActivePlayer(currentZoneIndex);
            if (autoAdvanceZoneAfterGrant)
            {
                currentZoneIndex = currentZoneIndex >= 11 ? 1 : currentZoneIndex + 1;
            }
        }

        // Press K: Buy all property tiles on the map (buildingLevel = 0, no Building)
        if (kb.kKey.wasPressedThisFrame)
        {
            GrantAllPropertiesToActivePlayer();
        }
    }

    private PlayerController GetActivePlayer()
    {
        // Prefer whatever player the DiceManager is currently tracking
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null && diceManager.playerController != null)
        {
            return diceManager.playerController;
        }

        // Otherwise fall back to the first non-bot player, then to any player
        PlayerController[] players = Object.FindObjectsByType<PlayerController>();
        foreach (var p in players)
        {
            if (p != null && (!p.isBot || p.playerName == "Me")) return p;
        }

        return players.Length > 0 ? players[0] : null;
    }

    /// <summary>
    /// Press G: Buy ownership of a specific Zone (1..11) only, without spawning a Building (buildingLevel = 0).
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
            if (tile.zoneID == clampedZone || tile.GetDistrictKey() == targetZoneKey)
            {
                tile.SetPropertyOwner(player.playerName, player.playerColor, 0);
                count++;
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(player.playerName, player.currentIP);
            // Removed the center-screen [DevTest] Bought Zone_x notification popup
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

    /// <summary>
    /// H key: toggle between the main camera and the dice camera via CameraSwitcher.
    /// </summary>
    private void SwitchCameraTarget()
    {
        CameraSwitcher switcher = Object.FindAnyObjectByType<CameraSwitcher>();
        if (switcher == null) return;

        // Determine the current view from which camera is active, then flip it
        bool currentlyDiceView = switcher.diceCamera != null && switcher.diceCamera.gameObject.activeSelf;
        switcher.SetView(!currentlyDiceView);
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