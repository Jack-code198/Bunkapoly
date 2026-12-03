using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Test keys for the networked game. Everything goes through the server (NetworkGameState.DevCommandRpc),
/// so it works for host and clients. Only active in the Editor / Development Builds.
///   M = add IP     G = give next single Zone (no building)     K = give ALL zones (no building)
///   U = build / upgrade selected (or nearest owned) tile      Space = roll dice     H = switch camera
/// After G / K, click a tile you own and press "Buy Building" (server needs: full zone + enough IP + not mid-move).
/// </summary>
public class DevTestController : MonoBehaviour
{
    [Header("Test Setup")]
    public bool grantAllPropertiesOnStart = false;
    public int startingTestIP = 99999;
    [Tooltip("Raise IP to startingTestIP automatically when you press G or K.")]
    public bool fillIPOnGrant = true;

    [Header("Single Zone Step By G Key (1..11)")]
    [Range(1, 11)] public int currentZoneIndex = 1;
    public bool autoAdvanceZoneAfterGrant = true;

    public int addIPAmount = 5000;

    private bool startGranted;

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        if (grantAllPropertiesOnStart && !startGranted && gs.LocalSeat >= 0)
        {
            startGranted = true;
            GrantAll();
        }

        Keyboard kb = Keyboard.current;
        if (kb == null) return;

        if (kb.mKey.wasPressedThisFrame) gs.DevCommandRpc(2, 0, addIPAmount);
        if (kb.spaceKey.wasPressedThisFrame) TriggerRollDice();
        if (kb.hKey.wasPressedThisFrame) SwitchCameraTarget();
        if (kb.uKey.wasPressedThisFrame) UpgradeSelectedOrNearestTile();
        if (kb.pKey.wasPressedThisFrame) LogAllBuildingPositions();

        if (kb.gKey.wasPressedThisFrame)
        {
            GrantSingleZone(currentZoneIndex);
            if (autoAdvanceZoneAfterGrant) currentZoneIndex = currentZoneIndex >= 11 ? 1 : currentZoneIndex + 1;
        }

        if (kb.kKey.wasPressedThisFrame) GrantAll();
#endif
    }

    public void GrantSingleZone(int zone)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;
        zone = Mathf.Clamp(zone, 1, 11);
        if (fillIPOnGrant) gs.DevCommandRpc(3, 0, startingTestIP);
        gs.DevCommandRpc(0, zone, 0);
        Debug.Log($"[DevTest] Requested Zone_{zone} for my seat.");
    }

    public void GrantAll()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;
        if (fillIPOnGrant) gs.DevCommandRpc(3, 0, startingTestIP);
        gs.DevCommandRpc(1, 0, 0);
        Debug.Log("[DevTest] Requested ALL tiles for my seat.");
    }

    private void UpgradeSelectedOrNearestTile()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        PlayerController me = PlayerController.Local;
        if (gs == null || me == null) return;

        TileData target = TileClickUpgradeUI.Instance != null ? TileClickUpgradeUI.Instance.SelectedTile : null;

        if (target == null || gs.OwnerSeatOf(target.boardIndex) != gs.LocalSeat)
        {
            target = null;
            float best = float.MaxValue;
            foreach (TileData t in TileData.All)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
                if (gs.OwnerSeatOf(t.boardIndex) != gs.LocalSeat || gs.LevelOf(t.boardIndex) >= 3) continue;
                float d = Vector3.Distance(me.transform.position, t.transform.position);
                if (d < best) { best = d; target = t; }
            }
        }

        if (target != null) gs.RequestBuild(target);
    }

    private void TriggerRollDice()
    {
        DiceManager dm = Object.FindAnyObjectByType<DiceManager>();
        if (dm != null) dm.OnRollDiceButtonClicked();
    }

    private void SwitchCameraTarget()
    {
        CameraSwitcher switcher = Object.FindAnyObjectByType<CameraSwitcher>();
        if (switcher == null) return;
        bool diceView = switcher.diceCamera != null && switcher.diceCamera.gameObject.activeSelf;
        switcher.SetView(!diceView);
    }

    private void LogAllBuildingPositions()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        foreach (TileData t in TileData.All)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding)
                Debug.Log($"[BuildingPos] #{t.tileIndex} {t.tileName} ({t.GetDistrictKey()}) | Lv.{t.buildingLevel} | Owner: {t.ownerName}");
        }
    }
}