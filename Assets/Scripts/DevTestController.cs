using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Test keys for the networked game. Everything goes through the server (NetworkGameState.DevCommandRpc),
/// so it works for host and clients. Only active in the Editor / Development Builds.
///   Z = preview next card (animation only, no effect)   X = preview a random card   C = REALLY play the last previewed card on you
///   Y = long timers on / off (roll timer + popups wait much longer)
///   N = give the BOTS full zones with Lv.3 buildings (to test disasters / downgrades)
///   T = turn the WIN conditions off / on (so G / K do not end the game)     B = refill everybody's IP
///   M = add IP     G = give next single Zone (no building)     K = give ALL zones (no building)
///   1 / 2 / 3 = your NEXT roll lands on the Heritage Inspection / Expedition Retreat / Heritage Courier corner (then roll)
///   5 = YOU WIN right now (test the win celebration; match ends)
///   4 = a BOT plays the Smog card right now (to see the victim view)
///   6 = rain  7 = thunderstorm  8 = snow  9 = stop weather
///   I = test the TYPHOON STORM (+ sway)     L = test the TSUNAMI FLOOD (+ shake)     O = test the SCREEN SHAKE (strength 2, 3 s)
///   V = set MY IP to -200 (test debt)     J = set a BOT's IP to -200 (test bot debt)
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
    private int cardCursor = -1;
    private bool winOff;
    private bool longTimers;

    [Header("Test Timers")]
    [Tooltip("Use long timers as soon as the match starts (testing only).")]
    public bool longTimersOnStart = true;
    [Tooltip("Seconds for the roll timer and for popups / cards while long timers are on.")]
    public int longTimerSeconds = 900;

    [Tooltip("Turn the win conditions off as soon as the match starts (testing only).")]
    public bool disableWinOnStart = true;

    [Tooltip("Testing only: cards are NOT shuffled (they come in the order of the lists). Normal play always shuffles.")]
    public bool orderedCardsOnStart = true;
    private bool orderApplied;

    private void Update()
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        if (!orderApplied && CardDeckManager.Instance != null)
        {
            orderApplied = true;
            if (orderedCardsOnStart) CardDeckManager.Instance.SetShuffle(false);
        }

        if (longTimersOnStart && !longTimers && gs.LocalSeat >= 0)
        {
            longTimers = true;
            gs.DevCommandRpc(7, 0, longTimerSeconds);
        }

        if (disableWinOnStart && !winOff && gs.LocalSeat >= 0)
        {
            winOff = true;
            gs.DevCommandRpc(5, 0, 1);
        }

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
        if (kb.lKey.wasPressedThisFrame)
        {
            BoardFlood.Play(9f, 0.045f, 0f, new Color(0.15f, 0.55f, 0.85f, 0.8f));
            ScreenShake.Play(1f, 6f, 0f);
            Debug.Log("[DevTest] Tsunami flood + shake test (9 s).");
        }
        if (kb.digit6Key.wasPressedThisFrame) { WeatherFx.Play(WeatherKind.Rain, 14f, 1f, 0.4f, true, null); Debug.Log("[DevTest] Rain test (14 s)."); }
        if (kb.digit7Key.wasPressedThisFrame) { WeatherFx.Play(WeatherKind.Thunderstorm, 14f, 1f, 0.55f, true, null); Debug.Log("[DevTest] Thunderstorm test (14 s, no sound unless CardVfxManager has a Thunder Clip)."); }
        if (kb.digit8Key.wasPressedThisFrame) { WeatherFx.Play(WeatherKind.Snow, 16f, 1f, 0.3f, true, null); Debug.Log("[DevTest] Snow test (16 s)."); }
        if (kb.digit9Key.wasPressedThisFrame) { WeatherFx.Stop(); Debug.Log("[DevTest] Weather stopped."); }
        if (kb.iKey.wasPressedThisFrame)
        {
            TyphoonStorm.Play(9f, 1f, 0.55f, true);
            ScreenShake.Play(1.2f, 7f, 3f);
            Debug.Log("[DevTest] Typhoon storm + sway test (9 s).");
        }
        if (kb.oKey.wasPressedThisFrame)
        {
            ScreenShake.Play(2f, 3f);
            Debug.Log("[DevTest] Screen shake test (strength 2, 3 s). If you do not feel this, the shake itself is the problem, not the card.");
        }

        if (kb.gKey.wasPressedThisFrame)
        {
            GrantSingleZone(currentZoneIndex);
            if (autoAdvanceZoneAfterGrant) currentZoneIndex = currentZoneIndex >= 11 ? 1 : currentZoneIndex + 1;
        }

        if (kb.kKey.wasPressedThisFrame) GrantAll();

        if (kb.yKey.wasPressedThisFrame)
        {
            longTimers = !longTimers;
            gs.DevCommandRpc(7, 0, longTimers ? longTimerSeconds : 0);
            Debug.Log(longTimers ? $"[DevTest] Long timers ON ({longTimerSeconds}s)" : "[DevTest] Timers back to normal");
        }
        if (kb.nKey.wasPressedThisFrame)
        {
            gs.DevCommandRpc(8, 0, 3);
            Debug.Log("[DevTest] Requested: bots get Lv.3 buildings in zones you do not own.");
        }
        if (kb.tKey.wasPressedThisFrame)
        {
            winOff = !winOff;
            gs.DevCommandRpc(5, 0, winOff ? 1 : 0);
            Debug.Log(winOff ? "[DevTest] Win conditions OFF" : "[DevTest] Win conditions ON");
        }
        if (kb.bKey.wasPressedThisFrame) gs.DevCommandRpc(6, 0, startingTestIP);
        if (kb.vKey.wasPressedThisFrame)
        {
            gs.DevCommandRpc(9, 0, -200);
            Debug.Log("[DevTest] My IP set to -200 (debt). Sell buildings / trade to get above 0 before your next turn.");
        }
        if (kb.jKey.wasPressedThisFrame)
        {
            gs.DevCommandRpc(10, 0, -200);
            Debug.Log("[DevTest] First bot's IP set to -200 (it should sell buildings at once, or be out at its next turn).");
        }

        // corner tile tests: press the key, then roll (Space or the Roll Dice button) - your piece walks exactly to that corner
        if (kb.digit1Key.wasPressedThisFrame) { gs.DevCommandRpc(11, 0, (int)CornerSpecialType.HeritageInspection); Debug.Log("[DevTest] Next roll -> Heritage Inspection corner"); }
        if (kb.digit2Key.wasPressedThisFrame) { gs.DevCommandRpc(11, 0, (int)CornerSpecialType.ExpeditionRetreat); Debug.Log("[DevTest] Next roll -> Expedition Retreat corner"); }
        if (kb.digit4Key.wasPressedThisFrame) { gs.DevCommandRpc(12, 0, 0); Debug.Log("[DevTest] A bot plays the Smog card now (you are the victim)"); }
        if (kb.digit5Key.wasPressedThisFrame) { gs.DevCommandRpc(13, 0, 0); Debug.Log("[DevTest] You win NOW (celebration test)"); }
        if (kb.fKey.wasPressedThisFrame) { gs.DevCommandRpc(14, 0, 0); Debug.Log("[DevTest] Another player wins NOW (you lose screen test)"); }
        if (kb.digit3Key.wasPressedThisFrame) { gs.DevCommandRpc(11, 0, (int)CornerSpecialType.HeritageCourier); Debug.Log("[DevTest] Next roll -> Heritage Courier corner"); }

        if (kb.zKey.wasPressedThisFrame) PreviewCard(false);
        if (kb.xKey.wasPressedThisFrame) PreviewCard(true);
        if (kb.cKey.wasPressedThisFrame) PlayCardForReal();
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

    // ---------------- card tests ----------------
    private void PreviewCard(bool random)
    {
        var mgr = CardDeckManager.Instance;
        if (mgr == null || CardEventUI.Instance == null) { Debug.LogWarning("[DevTest] No CardDeckManager / CardEventUI in the scene."); return; }
        int n = mgr.CardCount;
        if (n == 0) { Debug.LogWarning("[DevTest] CardDeckManager has no cards."); return; }

        cardCursor = random ? Random.Range(0, n) : (cardCursor + 1) % n;
        CardData card = mgr.GetCardByIndex(cardCursor);
        if (card == null) return;

        Debug.Log($"[DevTest] Preview card #{cardCursor}: {card.title}  (press C to play it for real)");
        // empty callback = only the animation, nothing else happens
        CardEventUI.Instance.ShowCard(card, () => { }, -1f, false);
    }

    private void PlayCardForReal()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;
        if (cardCursor < 0) { Debug.LogWarning("[DevTest] Press Z or X first to pick a card."); return; }
        gs.DevCommandRpc(4, cardCursor, 0);
        Debug.Log($"[DevTest] Requested REAL card #{cardCursor} (works on your own turn, before rolling).");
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