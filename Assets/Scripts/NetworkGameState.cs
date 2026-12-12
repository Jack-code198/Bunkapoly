using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// =====================================================================
//  Network data structs
// =====================================================================
public struct SeatInfo : INetworkSerializable, IEquatable<SeatInfo>
{
    public int seat;
    public ulong clientId;
    public bool isBot;
    public int modelIndex;
    public int colorIndex;   // index in the CharacterLibrary palette (-1 = default colour of the seat)
    public FixedString64Bytes name;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref seat);
        s.SerializeValue(ref clientId);
        s.SerializeValue(ref isBot);
        s.SerializeValue(ref modelIndex);
        s.SerializeValue(ref colorIndex);
        s.SerializeValue(ref name);
    }

    public bool Equals(SeatInfo o) =>
        seat == o.seat && clientId == o.clientId && isBot == o.isBot && modelIndex == o.modelIndex && colorIndex == o.colorIndex && name.Equals(o.name);
}

public struct SeatDyn : INetworkSerializable, IEquatable<SeatDyn>
{
    public int ip;
    public int tileIndex;
    public int jailCards;
    public bool bankrupt;
    public bool skipNext;
    // Snapshot taken when a player is eliminated (their tiles are released, so the scoreboard needs this).
    public int finalDistricts;
    public int finalBuilt;
    public int finalLv3;
    public int finalZones;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref ip);
        s.SerializeValue(ref tileIndex);
        s.SerializeValue(ref jailCards);
        s.SerializeValue(ref bankrupt);
        s.SerializeValue(ref skipNext);
        s.SerializeValue(ref finalDistricts);
        s.SerializeValue(ref finalBuilt);
        s.SerializeValue(ref finalLv3);
        s.SerializeValue(ref finalZones);
    }

    public bool Equals(SeatDyn o) =>
        ip == o.ip && tileIndex == o.tileIndex && jailCards == o.jailCards && bankrupt == o.bankrupt && skipNext == o.skipNext
        && finalDistricts == o.finalDistricts && finalBuilt == o.finalBuilt && finalLv3 == o.finalLv3 && finalZones == o.finalZones;
}

public struct TileDyn : INetworkSerializable, IEquatable<TileDyn>
{
    public int boardIndex;
    public int ownerSeat; // -1 = unowned
    public int level;     // 0..3

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref boardIndex);
        s.SerializeValue(ref ownerSeat);
        s.SerializeValue(ref level);
    }

    public bool Equals(TileDyn o) => boardIndex == o.boardIndex && ownerSeat == o.ownerSeat && level == o.level;
}

/// <summary>Pending trade offer. Tile sets are bit masks over board index (board must have &lt;= 64 tiles).</summary>
public struct TradeNet : INetworkSerializable, IEquatable<TradeNet>
{
    public int id;
    public int fromSeat;   // sender (the one who "gives giveIP / giveMask" and "asks askIP / askMask")
    public int toSeat;     // receiver
    public int giveIP;
    public int askIP;
    public ulong giveMask;
    public ulong askMask;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref id);
        s.SerializeValue(ref fromSeat);
        s.SerializeValue(ref toSeat);
        s.SerializeValue(ref giveIP);
        s.SerializeValue(ref askIP);
        s.SerializeValue(ref giveMask);
        s.SerializeValue(ref askMask);
    }

    public bool Equals(TradeNet o) =>
        id == o.id && fromSeat == o.fromSeat && toSeat == o.toSeat && giveIP == o.giveIP &&
        askIP == o.askIP && giveMask == o.giveMask && askMask == o.askMask;
}

/// <summary>Helpers shared by the networking scripts.</summary>
public static class NetText
{
    /// <summary>FixedString64Bytes only holds ~61 UTF-8 bytes; CJK names would throw without trimming.</summary>
    public static FixedString64Bytes ToFS64(string s)
    {
        if (string.IsNullOrEmpty(s)) return new FixedString64Bytes("");
        while (s.Length > 0 && Encoding.UTF8.GetByteCount(s) > 58) s = s.Substring(0, s.Length - 1);
        return new FixedString64Bytes(s);
    }
}

// =====================================================================
//  NetworkGameState : the single authority for a running match
//  Put ONE of these (with a NetworkObject) in the game scene.
// =====================================================================
public class NetworkGameState : NetworkBehaviour
{
    public static NetworkGameState Instance { get; private set; }

    /// <summary>Everything needed to continue the match under a new host. Each peer keeps the latest copy.</summary>
    public class MatchSnapshot
    {
        public SeatInfo[] seats;
        public SeatDyn[] dyn;
        public TileDyn[] tiles;
        public int currentSeat;
        public int turnCounter;
        public int rollLimit;
        public bool gameEnded;
        public ulong localClientId;
        public int localSeat;
        public string sceneName;
    }

    public static MatchSnapshot LastSnapshot;
    /// <summary>Set on the new host by HostMigrationManager right before StartHost(); consumed in ServerBootstrap.</summary>
    public static MatchSnapshot PendingRestore;

    private void CaptureSnapshot()
    {
        if (seats == null || seatDyn == null || tileDyn == null || seats.Count == 0 || seatDyn.Count != seats.Count) return;
        MatchSnapshot m = new MatchSnapshot();
        m.seats = new SeatInfo[seats.Count];
        m.dyn = new SeatDyn[seatDyn.Count];
        m.tiles = new TileDyn[tileDyn.Count];
        for (int i = 0; i < seats.Count; i++) m.seats[i] = seats[i];
        for (int i = 0; i < seatDyn.Count; i++) m.dyn[i] = seatDyn[i];
        for (int i = 0; i < tileDyn.Count; i++) m.tiles[i] = tileDyn[i];
        m.currentSeat = currentSeat.Value;
        m.turnCounter = turnCounter.Value;
        m.rollLimit = rollLimit.Value;
        m.gameEnded = gameEnded.Value;
        m.localClientId = NetworkManager != null ? NetworkManager.LocalClientId : 0;
        m.localSeat = LocalSeat;
        m.sceneName = gameObject.scene.IsValid() ? gameObject.scene.name : SceneManager.GetActiveScene().name;
        LastSnapshot = m;
    }

    /// <summary>Message to show on the menu after the match was left because the host disappeared.</summary>
    public static string PendingMenuMessage = "";

    public const int MaxSeats = 4;
    public const int PhaseInit = 0;
    public const int PhaseWaitRoll = 1;
    public const int PhaseRolling = 2;
    public const int PhaseMoving = 3;
    public const int PhaseLanding = 4;
    public const int PhaseBetween = 5;
    public const int PhaseGameOver = 6;

    // ---- events (static so UI can subscribe before the object spawns) ----
    public static event Action OnStateChanged;
    public static event Action<int, int> OnTurnStateChanged;     // currentSeat, phase
    public static event Action<int> OnRollStarted;               // seat
    public static event Action<int, int, int> OnDiceRolled;      // seat, d1, d2
    public static event Action<int, int, int, int> OnRollAnimation; // seat, d1, d2, seed (every peer plays the same dice animation)
    public const float DiceAnimSeconds = 2.6f;
    public static event Action<int, int> OnMoveStarted;          // seat, steps
    public static event Action OnOffersChanged;
    public static event Action<int, string> OnSeatEliminated;    // seat, reason
    public static event Action<int, string> OnGameFinished;      // winnerSeat (-1 = none), reason
    public static event Action<string, bool> OnTradeResult;      // message, success

    [Header("Server Timeouts (seconds)")]
    public float promptTimeout = 45f;
    [Tooltip("Info-only popups (rent paid, your own tile, corner info ...): closed automatically after this many seconds if the player does not press the button, so the turn never gets stuck.")]
    public float infoPromptTimeout = 8f;
    public float cardTimeout = 60f;
    public float rollingTimeout = 25f;
    public int botTradeOfferCap = 8;

    // ---- replicated state ----
    private NetworkList<SeatInfo> seats;
    private NetworkList<SeatDyn> seatDyn;
    private NetworkList<TileDyn> tileDyn;
    private NetworkList<TradeNet> offers;

    private readonly NetworkVariable<int> currentSeat = new NetworkVariable<int>(-1);
    private readonly NetworkVariable<int> phase = new NetworkVariable<int>(PhaseInit);
    private readonly NetworkVariable<int> turnCounter = new NetworkVariable<int>(0);
    private readonly NetworkVariable<int> rollLimit = new NetworkVariable<int>(60);
    private readonly NetworkVariable<int> winnerSeat = new NetworkVariable<int>(-2);
    private readonly NetworkVariable<bool> gameEnded = new NetworkVariable<bool>(false);
    /// <summary>The room's Lobby id, sent by the host so every guest can join the lobby (needed for host migration) without relying on a search.</summary>
    private readonly NetworkVariable<FixedString64Bytes> roomLobbyId = new NetworkVariable<FixedString64Bytes>(default);

    public int CurrentSeat => currentSeat.Value;
    public int Phase => phase.Value;
    public int TurnCounter => turnCounter.Value;
    public int RollLimit => rollLimit.Value;
    public bool GameEnded => gameEnded.Value;
    public int WinnerSeat => winnerSeat.Value;
    public int SeatCount => seats != null ? seats.Count : 0;
    public int OfferCount => offers != null ? offers.Count : 0;

    // ---- local (per peer) caches ----
    private readonly PlayerController[] playersBySeat = new PlayerController[MaxSeats];
    private readonly Dictionary<int, int> tileListIndex = new Dictionary<int, int>();
    private TileData[] tilesByIndex;
    private bool tilesRegistered;
    private int boardLength;
    private bool uiDirty;
    private bool turnDirty;

    // ---- server only ----
    private bool sceneLoadDone;
    private int turnToken;
    private Coroutine turnRoutine;
    private Coroutine watchdogRoutine;
    private int offerIdCounter;

    // ---- doubles (Monopoly rule): same number on both dice = roll again; the third double in a row = Heritage Inspection ----
    [Header("Doubles Rule")]
    public bool doublesRollAgain = true;
    public int doublesLimit = 3;                 // this many doubles in a row send you to the inspection tile
    public int doublesPenaltyTile = 10;
    [Header("Go-to-START cards")]
    [Tooltip("A card that moves you to START teleports you there instead of walking round the whole board.")]
    public bool teleportToStartCards = true;
    [Tooltip("Pay the START salary when teleported to START by a card (the walk used to pass START and pay it).")]
    public bool teleportToStartPaysSalary = true;          // board index of the Heritage Inspection corner
    private int doublesStreak;

    private bool promptOpen;
    private int promptSeat = -1;
    private int promptChoice;

    private bool cardOpen;
    private int cardSeat = -1;
    private string cardTitle = "";
    private int[] cardTypes = new int[0];
    private int[] cardValues = new int[0];
    private string cardKeys = "";
    private int[] cardValues2 = new int[0];
    private string cardVfx = "";

    // ---- card events: extra turn / fog ----
    private bool extraTurnPending;
    private int devForceLandSeat = -1;   // test only: set by DevCommandRpc mode 11
    private int devForceLandTile = -1;
    private int fogUntilTurn = -1;
    private bool fogShown;

    // =================================================================
    //  Lifecycle
    // =================================================================
    private void Awake()
    {
        seats = new NetworkList<SeatInfo>();
        seatDyn = new NetworkList<SeatDyn>();
        tileDyn = new NetworkList<TileDyn>();
        offers = new NetworkList<TradeNet>();
    }

    public override void OnNetworkSpawn()
    {
        Instance = this;

        seats.OnListChanged += OnSeatsListChanged;
        seatDyn.OnListChanged += OnSeatDynListChanged;
        tileDyn.OnListChanged += OnTileDynListChanged;
        offers.OnListChanged += OnOffersListChanged;
        currentSeat.OnValueChanged += OnTurnVarChanged;
        phase.OnValueChanged += OnTurnVarChanged;
        turnCounter.OnValueChanged += OnTurnVarChanged;

        ApplyAll();
        turnDirty = true;

        if (!IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback += OnLostHost;
            roomLobbyId.OnValueChanged += OnRoomLobbyChanged;
            if (roomLobbyId.Value.Length > 0) HostMigrationManager.Ensure().EnsureMembership(roomLobbyId.Value.ToString());
        }

        if (IsServer)
        {
            ServerPublishRoomLobby();
            NetworkManager.OnClientDisconnectCallback += OnClientGone;
            if (NetworkManager.SceneManager != null)
                NetworkManager.SceneManager.OnLoadEventCompleted += OnSceneLoadCompleted;
            StartCoroutine(ServerBootstrap());
        }
    }

    public override void OnNetworkDespawn()
    {
        seats.OnListChanged -= OnSeatsListChanged;
        seatDyn.OnListChanged -= OnSeatDynListChanged;
        tileDyn.OnListChanged -= OnTileDynListChanged;
        offers.OnListChanged -= OnOffersListChanged;
        currentSeat.OnValueChanged -= OnTurnVarChanged;
        phase.OnValueChanged -= OnTurnVarChanged;
        turnCounter.OnValueChanged -= OnTurnVarChanged;

        if (!IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback -= OnLostHost;
            roomLobbyId.OnValueChanged -= OnRoomLobbyChanged;
        }

        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback -= OnClientGone;
            if (NetworkManager.SceneManager != null)
                NetworkManager.SceneManager.OnLoadEventCompleted -= OnSceneLoadCompleted;
        }

        fogUntilTurn = -1;
        fogShown = false;
        BoardFogOverlay.Set(false, 0);

        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (!IsSpawned) return;

        if (!tilesRegistered && EnsureTiles())
        {
            RebuildTileIndexMap();
            ApplyAll();
        }

        bool fogged = fogUntilTurn > turnCounter.Value && !gameEnded.Value;
        if (fogged || fogged != fogShown)
        {
            fogShown = fogged;
            BoardFogOverlay.Set(fogged, fogUntilTurn - turnCounter.Value);
        }

        if (turnDirty)
        {
            turnDirty = false;
            OnTurnStateChanged?.Invoke(currentSeat.Value, phase.Value);
        }

        if (uiDirty)
        {
            uiDirty = false;
            RefreshUI();
        }
    }

    private void OnRoomLobbyChanged(FixedString64Bytes oldV, FixedString64Bytes newV)
    {
        if (newV.Length > 0) HostMigrationManager.Ensure().EnsureMembership(newV.ToString());
    }

    /// <summary>Server: tell every guest which lobby belongs to this room. Called at start and again after a host migration.</summary>
    public void ServerPublishRoomLobby()
    {
        if (!IsServer) return;
        string id = HostMigrationManager.Instance != null ? HostMigrationManager.Instance.CurrentLobbyId : "";
        roomLobbyId.Value = new FixedString64Bytes(id ?? "");
    }

    /// <summary>Guest side: the host closed the game / left / connection died. Nobody can host on, so go back to the menu.</summary>
    private void OnLostHost(ulong clientId)
    {
        if (NetworkManager == null) return;
        if (clientId != NetworkManager.LocalClientId && clientId != NetworkManager.ServerClientId) return;
        if (LeavingNow) return; // I left on purpose
        if (HostMigrationManager.Migrating) return;

        // Somebody else takes over as host and the match continues from the last replicated state.
        HostMigrationManager hm = HostMigrationManager.Instance;
        if (hm != null && hm.CanMigrate(LastSnapshot))
        {
            hm.StartMigration(LastSnapshot);
            return;
        }

        string why = hm != null ? hm.WhyNotMigrate(LastSnapshot) : "no migration manager";
        Debug.LogWarning("[HostMigration] Cannot migrate: " + why);
        string reason = NetworkManager.DisconnectReason;
        PendingMenuMessage = (string.IsNullOrEmpty(reason) ? "The host left. The room was closed." : reason)
                             + "\n(Host migration unavailable: " + why + ")";
        LeaveMatchToMenu("MapSelection");
    }

    private void OnSceneLoadCompleted(string sceneName, LoadSceneMode mode, List<ulong> ok, List<ulong> timedOut)
    {
        sceneLoadDone = true;
    }

    // =================================================================
    //  Public read API (all peers)
    // =================================================================
    public int LocalSeat
    {
        get
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || seats == null) return -1;
            for (int i = 0; i < seats.Count; i++)
                if (!seats[i].isBot && seats[i].clientId == nm.LocalClientId) return i;
            return -1;
        }
    }

    public bool IsMyTurn => LocalSeat >= 0 && LocalSeat == currentSeat.Value;

    public bool CanActAsBuyerNow =>
        !gameEnded.Value && IsMyTurn && phase.Value == PhaseWaitRoll;

    public int SeatOfClient(ulong clientId)
    {
        for (int i = 0; i < seats.Count; i++)
            if (!seats[i].isBot && seats[i].clientId == clientId) return i;
        return -1;
    }

    public ulong ClientIdOfSeat(int seat) => (seat >= 0 && seat < seats.Count) ? seats[seat].clientId : ulong.MaxValue;
    public bool IsBot(int seat) => seat >= 0 && seat < seats.Count && seats[seat].isBot;
    public bool IsBankrupt(int seat) => seat < 0 || seat >= seatDyn.Count || seatDyn[seat].bankrupt;
    public int GetIP(int seat) => (seat >= 0 && seat < seatDyn.Count) ? seatDyn[seat].ip : 0;
    public int GetTileIndexOfSeat(int seat) => (seat >= 0 && seat < seatDyn.Count) ? seatDyn[seat].tileIndex : 0;
    public string GetSeatName(int seat) => (seat >= 0 && seat < seats.Count) ? seats[seat].name.ToString() : "";
    public Color GetSeatColor(int seat)
    {
        if (seat >= 0 && seat < seats.Count && seats[seat].colorIndex >= 0) return CharacterLibrary.ColorAt(seats[seat].colorIndex);
        return NetworkPlayerState.SeatColors[Mathf.Abs(seat) % NetworkPlayerState.SeatColors.Length];
    }

    public int SeatByName(string playerName)
    {
        if (string.IsNullOrEmpty(playerName)) return -1;
        for (int i = 0; i < seats.Count; i++)
            if (string.Equals(seats[i].name.ToString(), playerName, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }

    public PlayerController GetPlayer(int seat)
    {
        if (seat < 0 || seat >= MaxSeats) return null;
        if (playersBySeat[seat] == null) CachePlayers();
        return playersBySeat[seat];
    }

    public Sprite GetSeatAvatar(int seat)
    {
        if (seat < 0 || seat >= seats.Count) return null;
        SeatInfo s = seats[seat];
        if (s.isBot) return null;
        var nm = NetworkManager.Singleton;
        if (nm != null && s.clientId == nm.LocalClientId)
        {
            Sprite local = MatchSessionData.GetAvatarSprite();
            if (local != null) return local;
        }
        return RoomPlayerState.GetSyncedAvatarForClient(s.clientId);
    }

    public int OwnerSeatOf(int boardIndex)
    {
        return tileListIndex.TryGetValue(boardIndex, out int i) && i < tileDyn.Count ? tileDyn[i].ownerSeat : -1;
    }

    public int LevelOf(int boardIndex)
    {
        return tileListIndex.TryGetValue(boardIndex, out int i) && i < tileDyn.Count ? tileDyn[i].level : 0;
    }

    public TileData TileAt(int boardIndex)
    {
        if (!EnsureTiles()) return null;
        return (boardIndex >= 0 && boardIndex < tilesByIndex.Length) ? tilesByIndex[boardIndex] : null;
    }

    public int BoardLength => EnsureTiles() ? boardLength : 0;

    public bool ZoneCompletedBySeat(int seat, TileData tile)
    {
        if (tile == null || seat < 0 || tile.tileType != TileType.CulturalBuilding) return false;
        string zone = tile.GetZoneKey();
        if (string.IsNullOrEmpty(zone)) return false;

        bool any = false;
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
            if (t.GetZoneKey() != zone) continue;
            any = true;
            if (OwnerSeatOf(t.boardIndex) != seat) return false;
        }
        return any;
    }

    /// <summary>Districts owned / buildings built / Lv.3 buildings. For an eliminated player returns the snapshot taken when they went out.</summary>
    public void CountOwned(int seat, out int districts, out int built, out int lv3)
    {
        districts = built = lv3 = 0;
        if (seat >= 0 && seat < seatDyn.Count && seatDyn[seat].bankrupt && seatDyn[seat].finalDistricts > 0)
        {
            districts = seatDyn[seat].finalDistricts; built = seatDyn[seat].finalBuilt; lv3 = seatDyn[seat].finalLv3;
            return;
        }
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
            if (OwnerSeatOf(t.boardIndex) != seat) continue;
            districts++;
            int lv = LevelOf(t.boardIndex);
            if (lv >= 1) built++;
            if (lv >= 3) lv3++;
        }
    }

    /// <summary>Full zones for the scoreboard (snapshot for eliminated players).</summary>
    public int ScoreboardZones(int seat)
    {
        if (seat >= 0 && seat < seatDyn.Count && seatDyn[seat].bankrupt && seatDyn[seat].finalDistricts > 0) return seatDyn[seat].finalZones;
        return CountCompletedZones(seat);
    }

    public int CountCompletedZones(int seat)
    {
        HashSet<string> zones = new HashSet<string>();
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
            if (OwnerSeatOf(t.boardIndex) != seat) continue;
            if (ZoneCompletedBySeat(seat, t)) zones.Add(t.GetZoneKey());
        }
        return zones.Count;
    }

    public int CountLevel3(int seat)
    {
        int c = 0;
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
            if (OwnerSeatOf(t.boardIndex) == seat && LevelOf(t.boardIndex) >= 3) c++;
        }
        return c;
    }

    public List<TradeNet> GetOffersSnapshot()
    {
        List<TradeNet> list = new List<TradeNet>();
        if (offers == null) return list;
        for (int i = 0; i < offers.Count; i++) list.Add(offers[i]);
        return list;
    }

    public ulong MaskOf(List<TileData> tiles)
    {
        ulong m = 0;
        if (tiles == null) return m;
        foreach (TileData t in tiles)
            if (t != null && t.boardIndex >= 0 && t.boardIndex < 64) m |= 1UL << t.boardIndex;
        return m;
    }

    public List<TileData> TilesFromMask(ulong mask)
    {
        List<TileData> list = new List<TileData>();
        for (int b = 0; b < 64; b++)
        {
            if (((mask >> b) & 1UL) == 0) continue;
            TileData t = TileAt(b);
            if (t != null) list.Add(t);
        }
        return list;
    }

    // =================================================================
    //  Client -> Server request wrappers (what the UI calls)
    // =================================================================
    public void RequestRollStart() => RequestRollStartRpc();
    public void SubmitRoll(int d1, int d2) => SubmitRollRpc(d1, d2);
    public void RequestSurrender() => SurrenderRpc();

    public void RequestBuy(TileData tile)
    {
        if (tile != null && tile.boardIndex >= 0) BuyTileRpc(tile.boardIndex);
    }

    public void RequestBuild(TileData tile)
    {
        if (tile != null && tile.boardIndex >= 0) BuildTileRpc(tile.boardIndex);
    }

    public void RequestSellBuilding(TileData tile)
    {
        if (tile != null && tile.boardIndex >= 0) SellBuildingRpc(tile.boardIndex);
    }

    /// <summary>IP you get back for selling the top level of this tile (0 if there is no building).</summary>
    public int SellValueOf(TileData t)
    {
        if (t == null || t.buildingLevel < 1) return 0;
        int cost = t.buildingLevel == 1 ? t.upgradeCostLv1 : t.buildingLevel == 2 ? t.upgradeCostLv2 : t.upgradeCostLv3;
        return Mathf.Max(1, Mathf.RoundToInt(cost * Mathf.Clamp01(sellRefundPercent)));
    }

    public void RequestPropose(int toSeat, int giveIP, int askIP, List<TileData> giveTiles, List<TileData> askTiles, int replaceOfferId = 0)
    {
        ProposeTradeRpc(toSeat, giveIP, askIP, MaskOf(giveTiles), MaskOf(askTiles), replaceOfferId);
    }

    public void RequestAcceptOffer(int offerId) => AcceptTradeRpc(offerId);
    public void RequestCancelOffer(int offerId) => CancelTradeRpc(offerId);

    private static float lastLeaveTime = -10f;
    /// <summary>True for 1 s after leaving on purpose. (A time from an earlier Play session - the clock restarted - never counts.)</summary>
    public static bool LeavingNow { get { float d = Time.realtimeSinceStartup - lastLeaveTime; return d >= 0f && d < 1f; } }

    // Enter Play Mode without domain reload keeps statics between Play sessions: start clean every time
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetLeaveTimer() { lastLeaveTime = -10f; }

    /// <summary>Menu exit that ignores the "already leaving" guard (used when a migration failed).</summary>
    public static void ForceLeaveToMenu(string menuSceneName)
    {
        lastLeaveTime = -10f;
        LeaveMatchToMenu(menuSceneName);
    }

    public static void LeaveMatchToMenu(string menuSceneName)
    {
        if (LeavingNow) return; // already leaving
        lastLeaveTime = Time.realtimeSinceStartup;
        HostMigrationManager.NotifyLeavingMatch();   // lobby: leave (host with others still playing: they will elect a new host)
        LastSnapshot = null;
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();
        RoomPlayerState.ClearAllCaches();
        Time.timeScale = 1f;
        SceneManager.LoadScene(string.IsNullOrWhiteSpace(menuSceneName) ? "MapSelection" : menuSceneName.Trim());
    }

    // =================================================================
    //  Replication -> local views
    // =================================================================
    private void OnTurnVarChanged(int a, int b) { turnDirty = true; }

    private void OnSeatsListChanged(NetworkListEvent<SeatInfo> e)
    {
        ApplySeatsToPlayers();
        ApplyAllTiles();
        uiDirty = true;
    }

    private void OnSeatDynListChanged(NetworkListEvent<SeatDyn> e)
    {
        ApplySeatDyn();
        uiDirty = true;
    }

    private void OnTileDynListChanged(NetworkListEvent<TileDyn> e)
    {
        if (e.Type == NetworkListEvent<TileDyn>.EventType.Value && e.Index >= 0 && e.Index < tileDyn.Count)
        {
            ApplyTileDyn(tileDyn[e.Index]);
        }
        else
        {
            RebuildTileIndexMap();
            ApplyAllTiles();
        }
        uiDirty = true;
    }

    private void OnOffersListChanged(NetworkListEvent<TradeNet> e)
    {
        OnOffersChanged?.Invoke();
        uiDirty = true;
    }

    private void ApplyAll()
    {
        CachePlayers();
        RebuildTileIndexMap();
        ApplySeatsToPlayers();
        ApplyAllTiles();
        ApplySeatDyn();
        uiDirty = true;
    }

    private void CachePlayers()
    {
        Array.Clear(playersBySeat, 0, MaxSeats);
        PlayerController[] all = FindObjectsByType<PlayerController>(FindObjectsInactive.Include);
        foreach (PlayerController p in all)
            if (p != null && p.playerID >= 0 && p.playerID < MaxSeats) playersBySeat[p.playerID] = p;
    }

    private void ApplySeatsToPlayers()
    {
        if (playersBySeat[0] == null && playersBySeat[1] == null) CachePlayers();
        int local = LocalSeat;
        PlayerController.SetLocalPlayer(null);

        for (int s = 0; s < MaxSeats; s++)
        {
            PlayerController pc = playersBySeat[s];
            if (pc == null) continue;

            if (s < seats.Count)
            {
                SeatInfo si = seats[s];
                if (!pc.gameObject.activeSelf) pc.gameObject.SetActive(true);
                pc.BindSeat(s, si.name.ToString(), si.isBot, GetSeatColor(s), s == local);
                pc.ApplyCharacter(si.modelIndex);   // the character this player picked (needs the CharacterLibrary in Resources)
            }
            else if (pc.gameObject.activeSelf)
            {
                pc.gameObject.SetActive(false);
            }
        }
    }

    private void ApplySeatDyn()
    {
        for (int s = 0; s < seatDyn.Count && s < MaxSeats; s++)
        {
            PlayerController pc = playersBySeat[s];
            if (pc == null) { CachePlayers(); pc = playersBySeat[s]; }
            if (pc == null) continue;

            // A seat that is still in the match (including a player who left and was replaced by a bot) always keeps a visible pawn.
            if (s < seats.Count && !seatDyn[s].bankrupt) pc.EnsureVisible();

            SeatDyn d = seatDyn[s];
            pc.currentIP = d.ip;
            pc.SetBankrupt(d.bankrupt);
            pc.skipNextTurn = d.skipNext;
            pc.getOutOfJailCards = d.jailCards;

            if (!pc.IsMoving && pc.currentTileIndex != d.tileIndex) pc.SnapToTile(d.tileIndex);
        }
    }

    /// <summary>Called by PlayerController when a move animation ends, to correct any drift.</summary>
    public void ResyncSeat(int seat)
    {
        if (seat < 0 || seat >= seatDyn.Count) return;
        PlayerController pc = GetPlayer(seat);
        if (pc != null && !pc.IsMoving && pc.currentTileIndex != seatDyn[seat].tileIndex)
            pc.SnapToTile(seatDyn[seat].tileIndex);
    }

    private bool EnsureTiles()
    {
        if (tilesRegistered) return true;

        BoardGenerator bg = FindAnyObjectByType<BoardGenerator>();
        if (bg == null || bg.generatedTiles == null || bg.generatedTiles.Length == 0) return false;

        Transform[] arr = bg.generatedTiles;
        for (int i = 0; i < arr.Length; i++) if (arr[i] == null) return false;

        tilesByIndex = new TileData[arr.Length];
        for (int i = 0; i < arr.Length; i++)
        {
            TileData td = arr[i].GetComponent<TileData>();
            tilesByIndex[i] = td;
            if (td != null) td.boardIndex = i;
        }

        boardLength = arr.Length;
        RepairZoneIds();
        tilesRegistered = true;
        if (boardLength > 64) Debug.LogError("[NetworkGameState] Board has more than 64 tiles; trade bit masks only support 64.");
        return true;
    }

    /// <summary>Default 40-tile district layout (same as TileDistrictAndOutlineSetup).</summary>
    private static int DefaultZoneForIndex(int i)
    {
        if (i >= 1 && i <= 4) return 1;
        if (i >= 6 && i <= 9) return 2;
        if (i >= 11 && i <= 12) return 3;
        if (i >= 13 && i <= 14) return 4;
        if (i >= 16 && i <= 19) return 5;
        if (i >= 21 && i <= 22) return 6;
        if (i >= 23 && i <= 24) return 7;
        if (i >= 26 && i <= 27) return 8;
        if (i >= 28 && i <= 29) return 9;
        if (i >= 31 && i <= 34) return 10;
        if (i >= 36 && i <= 39) return 11;
        return 0;
    }

    /// <summary>
    /// If the scene's tiles never got their zone numbers (every tile is still Zone 1), nobody can ever own a
    /// full district, so no building is possible. Detect that and assign the default 1-11 layout on every peer.
    /// </summary>
    private void RepairZoneIds()
    {
        if (tilesByIndex == null || tilesByIndex.Length != 40) return;

        HashSet<int> distinct = new HashSet<int>();
        for (int i = 0; i < tilesByIndex.Length; i++)
        {
            TileData t = tilesByIndex[i];
            if (t == null || t.tileType != TileType.CulturalBuilding) continue;
            distinct.Add(t.zoneID);
        }
        if (distinct.Count >= 5) return; // looks configured

        for (int i = 0; i < tilesByIndex.Length; i++)
        {
            TileData t = tilesByIndex[i];
            if (t == null || t.tileType != TileType.CulturalBuilding) continue;
            int z = DefaultZoneForIndex(i);
            if (z <= 0) continue;
            t.zoneID = z;
            t.colorGroup = "Zone_" + z;
        }
        Debug.Log("[NetworkGameState] Tile zone IDs not set in the scene - using the default 11-district layout (normal, nothing to fix).");
    }

    private void RebuildTileIndexMap()
    {
        tileListIndex.Clear();
        for (int i = 0; i < tileDyn.Count; i++) tileListIndex[tileDyn[i].boardIndex] = i;
    }

    private void ApplyAllTiles()
    {
        if (!EnsureTiles()) return;
        for (int i = 0; i < tileDyn.Count; i++) ApplyTileDyn(tileDyn[i]);
    }

    private void ApplyTileDyn(TileDyn d)
    {
        if (!EnsureTiles()) return;
        if (d.boardIndex < 0 || d.boardIndex >= tilesByIndex.Length) return;
        TileData td = tilesByIndex[d.boardIndex];
        if (td == null) return;

        if (d.ownerSeat < 0 || d.ownerSeat >= seats.Count)
            td.ApplyReplicatedState("", Color.white, 0);
        else
            td.ApplyReplicatedState(seats[d.ownerSeat].name.ToString(), GetSeatColor(d.ownerSeat), d.level);
    }

    private void RefreshUI()
    {
        CaptureSnapshot();
        OnStateChanged?.Invoke();

        if (GameUIManager.Instance != null) GameUIManager.Instance.RefreshAllPlayerHUDs();

        PlayerActionsAndTabUI pa = PlayerActionsAndTabUI.Instance;
        if (pa != null)
        {
            pa.RefreshTabPanel();
            if (pa.myPropertiesPanel != null && pa.myPropertiesPanel.activeSelf) pa.RefreshMyPropertiesPanel();
        }
    }

    // =================================================================
    //  SERVER : bootstrap
    // =================================================================
    private IEnumerator ServerBootstrap()
    {
        if (PendingRestore != null)
        {
            yield return ServerRestoreRoutine();
            yield break;
        }

        float t = 0f;
        while (!sceneLoadDone && t < 10f) { t += Time.unscaledDeltaTime; yield return null; }

        t = 0f;
        while (!EnsureTiles() && t < 10f) { t += Time.unscaledDeltaTime; yield return null; }
        if (!tilesRegistered)
        {
            Debug.LogError("[NetworkGameState] Board tiles were not found; cannot start the match.");
            yield break;
        }

        BuildTileDyn();
        BuildSeats();
        rollLimit.Value = Mathf.Max(10, Mathf.RoundToInt(MatchSessionData.RollTimeLimit));

        yield return new WaitForSeconds(0.8f);

        // The FIRST roller is random (the host does not automatically start); after that the turns follow the seat order.
        turnOrder.Clear();
        debtSinceTurn.Clear();
        int first = seats.Count > 0 ? UnityEngine.Random.Range(0, seats.Count) : 0;
        NotifyAllRpc($"{GetSeatName(first)} rolls first!");
        ServerBeginTurn(first);
    }

    /// <summary>New host after a host migration: rebuild seats / money / tiles from the last snapshot and go on.</summary>
    private IEnumerator ServerRestoreRoutine()
    {
        MatchSnapshot snap = PendingRestore;
        PendingRestore = null;

        float t = 0f;
        while (!EnsureTiles() && t < 15f) { t += Time.unscaledDeltaTime; yield return null; }
        if (!tilesRegistered) { Debug.LogError("[NetworkGameState] Restore: board tiles not found."); yield break; }

        // Wait for the other humans to reconnect (names come from the connection payload = their old seat name).
        t = 0f;
        while (t < 30f)
        {
            bool allBack = true;
            foreach (SeatInfo si in snap.seats)
            {
                if (si.isBot || si.clientId == NetworkManager.ServerClientId) continue;
                if (FindClientByName(si.name.ToString()) == ulong.MaxValue) { allBack = false; break; }
            }
            if (allBack) break;
            t += Time.unscaledDeltaTime;
            yield return null;
        }

        tileDyn.Clear();
        foreach (TileDyn td in snap.tiles) tileDyn.Add(td);
        RebuildTileIndexMap();

        seats.Clear();
        seatDyn.Clear();
        for (int s = 0; s < snap.seats.Length; s++)
        {
            SeatInfo si = snap.seats[s];
            string nm = si.name.ToString();

            if (!si.isBot)
            {
                ulong cid = (si.clientId == NetworkManager.ServerClientId) ? ulong.MaxValue : FindClientByName(nm);
                if (cid == ulong.MaxValue)
                {
                    // The old host (or somebody who never came back): a bot continues with everything they owned.
                    si.isBot = true;
                    si.clientId = ulong.MaxValue;
                    si.name = NetText.ToFS64(nm.EndsWith(" (AI)") ? nm : nm + " (AI)");
                }
                else si.clientId = cid;
            }

            seats.Add(si);
            seatDyn.Add(snap.dyn[s]);
        }

        NetworkPlayerState[] pstates = FindObjectsByType<NetworkPlayerState>();
        foreach (NetworkPlayerState st in pstates)
        {
            if (st == null || !st.IsSpawned) continue;
            int seat = SeatOfClient(st.OwnerClientId);
            if (seat >= 0) st.ServerAssignSeat(seat);
        }

        rollLimit.Value = Mathf.Max(10, snap.rollLimit);
        turnCounter.Value = snap.turnCounter;
        NotifyAllRpc("A new host took over. The match continues!");

        yield return new WaitForSeconds(1.0f);
        ServerBeginTurn(Mathf.Clamp(snap.currentSeat, 0, Mathf.Max(0, seats.Count - 1)));
    }

    private ulong FindClientByName(string seatName)
    {
        foreach (ulong cid in NetworkManager.ConnectedClientsIds)
            if (string.Equals(HostMigrationManager.NameOfClient(cid), seatName, StringComparison.OrdinalIgnoreCase)) return cid;
        return ulong.MaxValue;
    }

    private void BuildTileDyn()
    {
        tileDyn.Clear();
        for (int i = 0; i < boardLength; i++)
        {
            TileData td = tilesByIndex[i];
            if (td != null && td.tileType == TileType.CulturalBuilding)
                tileDyn.Add(new TileDyn { boardIndex = i, ownerSeat = -1, level = 0 });
        }
        RebuildTileIndexMap();
    }

    private void BuildSeats()
    {
        List<ulong> humans = new List<ulong>(NetworkManager.ConnectedClientsIds);
        humans.Sort();
        if (humans.Count > MaxSeats) humans.RemoveRange(MaxSeats, humans.Count - MaxSeats);

        int targetHumans = Mathf.Clamp(MatchSessionData.TargetHumanCount, 1, MaxSeats);
        int botCount = Mathf.Clamp(MatchSessionData.BotCount, 0, 3);
        // Humans the host expected but who never joined are replaced by bots, so the board always has the chosen seat count.
        int total = Mathf.Clamp(Mathf.Max(humans.Count, targetHumans) + botCount, 1, MaxSeats);
        botCount = total - humans.Count;

        RoomPlayerState[] rooms = FindObjectsByType<RoomPlayerState>(FindObjectsInactive.Include);
        HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        seats.Clear();
        seatDyn.Clear();
        HashSet<int> usedColors = new HashSet<int>();

        int startIP = Mathf.Max(MatchSessionData.MinStartingIP, MatchSessionData.StartingIP);

        for (int i = 0; i < humans.Count; i++)
        {
            ulong cid = humans[i];
            string n = "";
            int model = 0;
            foreach (RoomPlayerState r in rooms)
            {
                if (r != null && r.IsSpawned && r.OwnerClientId == cid)
                {
                    n = r.NetworkPlayerName.Value.ToString();
                    model = r.NetworkModelIndex.Value;
                    break;
                }
            }
            // Fallbacks: the static name table (filled in the lobby), then my own local name if I am this client.
            if (string.IsNullOrWhiteSpace(n) || n.Trim() == "Player") n = RoomPlayerState.GetKnownName(cid);
            if (string.IsNullOrWhiteSpace(n) && NetworkManager != null && cid == NetworkManager.LocalClientId) n = MatchSessionData.PlayerName;
            if (string.IsNullOrWhiteSpace(n)) n = $"Player {i + 1}";
            n = MakeUnique(n.Trim(), used);

            int wantedColor = -1;
            foreach (RoomPlayerState r in rooms)
                if (r != null && r.IsSpawned && r.OwnerClientId == cid) { wantedColor = r.NetworkColorIndex.Value; break; }
            // what the player locked in on the character-selection screen
            if (CharacterPicks.Server.TryGetValue(cid, out PickEntry pick) && pick.ready) { wantedColor = pick.color; model = pick.model; }
            int color = TakeColor(usedColors, wantedColor);

            seats.Add(new SeatInfo { seat = i, clientId = cid, isBot = false, modelIndex = model, colorIndex = color, name = NetText.ToFS64(n) });
            seatDyn.Add(new SeatDyn { ip = startIP, tileIndex = 0 });
        }

        for (int b = 0; b < botCount; b++)
        {
            int seat = humans.Count + b;
            string n = MakeUnique($"Bot {b + 1}", used);
            int botModel = CharacterLibrary.Count > 0 ? UnityEngine.Random.Range(0, CharacterLibrary.Count) : 0;
            seats.Add(new SeatInfo { seat = seat, clientId = ulong.MaxValue, isBot = true, modelIndex = botModel, colorIndex = TakeColor(usedColors, -1), name = NetText.ToFS64(n) });
            seatDyn.Add(new SeatDyn { ip = startIP, tileIndex = 0 });
        }

        CharacterPicks.Server.Clear();   // used up (a later match without the selection screen must not reuse old answers)

        NetworkPlayerState[] states = FindObjectsByType<NetworkPlayerState>();
        foreach (NetworkPlayerState st in states)
        {
            if (st == null || !st.IsSpawned) continue;
            int seat = SeatOfClient(st.OwnerClientId);
            if (seat >= 0) st.ServerAssignSeat(seat);
        }
    }

    /// <summary>The wanted colour when it is still free, otherwise the first free colour of the palette.</summary>
    private static int TakeColor(HashSet<int> used, int wanted)
    {
        int n = CharacterLibrary.PaletteLength;
        if (wanted >= 0 && wanted < n && !used.Contains(wanted)) { used.Add(wanted); return wanted; }
        for (int c = 0; c < n; c++)
            if (!used.Contains(c)) { used.Add(c); return c; }
        return 0;
    }

    private static string MakeUnique(string name, HashSet<string> used)
    {
        string candidate = name;
        int n = 2;
        while (used.Contains(candidate)) candidate = $"{name} ({n++})";
        used.Add(candidate);
        return candidate;
    }

    private void OnClientGone(ulong clientId)
    {
        if (!IsServer || gameEnded.Value) return;
        int seat = SeatOfClient(clientId);
        if (seat < 0 || IsBankrupt(seat)) return;

        // Is any other human still playing?
        bool humanLeft = false;
        for (int s = 0; s < seats.Count; s++)
            if (s != seat && !seats[s].isBot && !seatDyn[s].bankrupt) { humanLeft = true; break; }

        if (!humanLeft)
        {
            ServerEliminate(seat, $"{GetSeatName(seat)} disconnected.");
            return;
        }

        // A bot takes over the seat: money, properties and position stay, the game goes on.
        SeatInfo old = seats[seat];
        string oldName = old.name.ToString();
        string botName = oldName.EndsWith(" (AI)") ? oldName : oldName + " (AI)";
        seats[seat] = new SeatInfo { seat = old.seat, clientId = ulong.MaxValue, isBot = true, modelIndex = old.modelIndex, colorIndex = old.colorIndex, name = NetText.ToFS64(botName) };

        NotifyAllRpc($"{oldName} left the game. A bot takes over.");
        FeedRpc(0, $"{oldName} left. A bot takes over.", "", "", 0, 0);

        if (promptOpen && promptSeat == seat) promptOpen = false;
        if (cardOpen && cardSeat == seat) cardOpen = false;
        if (stealOpen && stealSeat == seat) stealOpen = false;

        if (seat == currentSeat.Value)
        {
            turnToken++;
            StopTurnRoutines();
            StartCoroutine(DelayedBeginTurn(seat, 1.0f, turnToken)); // same seat, now played by the bot
        }
    }

    // =================================================================
    //  SERVER : state mutators
    // =================================================================
    private void ServerSetDyn(int seat, Func<SeatDyn, SeatDyn> mutate)
    {
        if (seat < 0 || seat >= seatDyn.Count) return;
        seatDyn[seat] = mutate(seatDyn[seat]);
    }

    public void ServerAddIP(int seat, int delta, bool coinFx = true)
    {
        if (!IsServer) return;
        ServerSetDyn(seat, d => { d.ip += delta; return d; });
        if (delta < 0 && coinFx && IsSpawned) CoinFxRpc(seat, -delta);   // show the coin burst for lost IP
    }

    [Rpc(SendTo.Everyone)]
    private void CoinFxRpc(int seat, int amount)
    {
        if (MoneyFx.Instance == null) { Debug.LogWarning("[CoinFx] No MoneyFx in this scene."); return; }
        PlayerController pc = GetPlayer(seat);
        if (pc == null) return;
        Debug.Log($"[CoinFx] seat {seat} lost {amount} IP");
        MoneyFx.Instance.CoinBurst(pc.transform.position + Vector3.up * 1.5f, amount);
    }

    public void ServerSetIP(int seat, int value)
    {
        if (!IsServer) return;
        ServerSetDyn(seat, d => { d.ip = value; return d; });
    }

    private void ServerSetSkip(int seat, bool v) => ServerSetDyn(seat, d => { d.skipNext = v; return d; });
    private void ServerSetTileIndex(int seat, int idx) => ServerSetDyn(seat, d => { d.tileIndex = idx; return d; });

    private void ServerSetTile(int boardIndex, int owner, int level)
    {
        if (!tileListIndex.TryGetValue(boardIndex, out int i) || i >= tileDyn.Count) return;
        TileDyn d = tileDyn[i];
        d.ownerSeat = owner;
        d.level = level;
        tileDyn[i] = d;
    }

    /// <summary>Dev test only: while true nobody can win, so you can test with K / G (all zones) without the game ending.</summary>
    private bool devSuppressWin;

    public void ServerCheckStatus()
    {
        if (!IsServer || gameEnded.Value || seats.Count == 0) return;

        // IP may go to 0 or below: that is only DEBT now. The player is eliminated if they have not climbed back above 0 IP
        // (selling buildings / trading) by the start of their next turn, see ServerBeginTurn.
        DebtUpdateAll();
        if (gameEnded.Value) return;

        if (devSuppressWin) return;

        PlayerActionsAndTabUI ui = PlayerActionsAndTabUI.Instance;
        int winZones = ui != null ? ui.winZonesRequired : 3;
        int winLv3 = ui != null ? ui.winLv3Required : 1;

        // WIN = enough complete zones AND at least N top-level (Lv.3) buildings. Both are needed, so nobody can
        // win by chasing only the easiest goal, and selling buildings can never win the game.
        for (int s = 0; s < seatDyn.Count; s++)
        {
            if (seatDyn[s].bankrupt) continue;
            int zones = CountCompletedZones(s);
            int lv3 = CountLevel3(s);
            if (zones >= winZones && lv3 >= winLv3)
            {
                ServerFinish(s, $"Full Zones {zones}/{winZones} + Lv.3 Buildings {lv3}/{winLv3}");
                return;
            }
        }
    }

    // =================================================================
    //  DEBT : IP can go to 0 or below. Climb back above 0 before your next turn (sell buildings / trade) or you are out.
    // =================================================================
    private readonly Dictionary<int, int> debtSinceTurn = new Dictionary<int, int>();

    private int AliveCount()
    {
        int c = 0;
        for (int s = 0; s < seatDyn.Count; s++) if (!seatDyn[s].bankrupt) c++;
        return c;
    }

    public bool IsInDebt(int seat) => seat >= 0 && seat < seatDyn.Count && !seatDyn[seat].bankrupt && seatDyn[seat].ip <= 0;

    /// <summary>Starts / ends the debt state of every seat after any IP change, and announces it.</summary>
    private void DebtUpdateAll()
    {
        if (!IsServer) return;
        for (int s = 0; s < seatDyn.Count; s++)
        {
            if (seatDyn[s].bankrupt) { debtSinceTurn.Remove(s); continue; }

            bool inDebt = seatDyn[s].ip <= 0;
            bool tracked = debtSinceTurn.ContainsKey(s);

            if (inDebt && !tracked)
            {
                debtSinceTurn[s] = turnCounter.Value;
                if (IsBot(s)) ServerBotRecoverFromDebt(s);                    // bots sell buildings straight away
                if (seatDyn[s].ip > 0) { debtSinceTurn.Remove(s); continue; }  // ... and may climb out at once

                string nm = GetSeatName(s);
                NotifyAllRpc($"{nm} is in debt!");
                FeedRpc(0, $"{nm} is in debt ({seatDyn[s].ip} IP).", "", "", 0, 0);
                NotifyTo(s, "IN DEBT! Sell or trade to get above 0 IP");
            }
            else if (!inDebt && tracked)
            {
                debtSinceTurn.Remove(s);
                NotifyAllRpc($"{GetSeatName(s)} is back above 0 IP.");
                FeedRpc(0, $"{GetSeatName(s)} paid off the debt.", "", "", 0, 0);
            }
        }
    }

    /// <summary>A bot in debt sells building levels (most valuable first) until it is above 0 IP again.</summary>
    private void ServerBotRecoverFromDebt(int seat)
    {
        int guard = 40;
        while (seat >= 0 && seat < seatDyn.Count && seatDyn[seat].ip <= 0 && guard-- > 0)
        {
            int best = -1, bestRefund = 0;
            foreach (int b in BuiltTilesOf(seat))
            {
                TileData t = TileAt(b);
                if (t == null) continue;
                int lv = LevelOf(b);
                int cost = lv == 1 ? t.upgradeCostLv1 : lv == 2 ? t.upgradeCostLv2 : t.upgradeCostLv3;
                int refund = Mathf.Max(1, Mathf.RoundToInt(cost * Mathf.Clamp01(sellRefundPercent)));
                if (refund > bestRefund) { best = b; bestRefund = refund; }
            }
            if (best < 0) break;   // nothing left to sell

            TileData bt = TileAt(best);
            int newLv = LevelOf(best) - 1;
            ServerSetTile(best, seat, newLv);
            ServerAddIP(seat, bestRefund);
            string tn = bt != null && !string.IsNullOrEmpty(bt.tileName) ? bt.tileName : $"Tile {best}";
            FeedRpc(0, $"{GetSeatName(seat)} sold a building on {tn} (now Lv.{newLv}) +{bestRefund} IP to pay its debt.", "", "", 0, 0);
        }
    }

    private void ServerEliminate(int seat, string reason)
    {
        if (!IsServer || seat < 0 || seat >= seatDyn.Count || seatDyn[seat].bankrupt) return;

        // remember what this player owned BEFORE the tiles are released, for the final scoreboard
        CountOwned(seat, out int snapDistricts, out int snapBuilt, out int snapLv3);
        int snapZones = CountCompletedZones(seat);
        ServerSetDyn(seat, d =>
        {
            d.bankrupt = true; d.ip = 0; d.skipNext = false;
            d.finalDistricts = snapDistricts; d.finalBuilt = snapBuilt; d.finalLv3 = snapLv3; d.finalZones = snapZones;
            return d;
        });
        if (seat == currentSeat.Value) doublesStreak = 0;

        for (int i = 0; i < tileDyn.Count; i++)
            if (tileDyn[i].ownerSeat == seat) ServerSetTile(tileDyn[i].boardIndex, -1, 0);

        PruneOffers();
        FeedRpc(0, $"{GetSeatName(seat)} eliminated: {reason}", "", "", 0, 0);
        EliminatedRpc(seat, reason);

        if (promptOpen && promptSeat == seat) promptOpen = false;
        if (cardOpen && cardSeat == seat) cardOpen = false;
        if (stealOpen && stealSeat == seat) stealOpen = false;

        int alive = 0, last = -1;
        for (int s = 0; s < seatDyn.Count; s++)
            if (!seatDyn[s].bankrupt) { alive++; last = s; }

        if (alive <= 1)
        {
            ServerFinish(alive == 1 ? last : -1, alive == 1 ? "Last player standing" : "No players left");
            return;
        }

        if (seat == currentSeat.Value)
        {
            turnToken++;
            StopTurnRoutines();
            StartCoroutine(DelayedBeginTurn(OrderNext(seat), 1.0f, turnToken));
        }
    }

    private void ServerFinish(int winner, string reason)
    {
        if (!IsServer || gameEnded.Value) return;
        turnToken++;
        StopTurnRoutines();
        winnerSeat.Value = winner;
        phase.Value = PhaseGameOver;
        gameEnded.Value = true;
        GameFinishedRpc(winner, reason);
    }

    // =================================================================
    //  SERVER : turn state machine
    // =================================================================
    // ---- turn order (random at match start; seats keep their colours / spawn spots) ----
    private readonly List<int> turnOrder = new List<int>();

    private void EnsureTurnOrder()
    {
        if (turnOrder.Count == seats.Count) return;
        turnOrder.Clear();
        for (int i = 0; i < seats.Count; i++) turnOrder.Add(i);
    }

    /// <summary>The seat that plays after 'seat' in the turn order (bankrupt seats are skipped later by NextAliveSeat).</summary>
    private int OrderNext(int seat)
    {
        EnsureTurnOrder();
        if (turnOrder.Count == 0) return seat + 1;
        int p = turnOrder.IndexOf(seat);
        return turnOrder[(p + 1 + turnOrder.Count) % turnOrder.Count];
    }

    /// <summary>First alive seat in turn order, starting at seat 'from' (inclusive).</summary>
    private int NextAliveSeat(int from)
    {
        int n = seats.Count;
        if (n == 0) return -1;
        EnsureTurnOrder();
        int p = Mathf.Max(0, turnOrder.IndexOf(((from % n) + n) % n));
        for (int i = 0; i < n; i++)
        {
            int s = turnOrder[(p + i) % n];
            if (!seatDyn[s].bankrupt) return s;
        }
        return -1;
    }

    private void StopTurnRoutines()
    {
        if (turnRoutine != null) { StopCoroutine(turnRoutine); turnRoutine = null; }
        if (watchdogRoutine != null) { StopCoroutine(watchdogRoutine); watchdogRoutine = null; }
    }

    private void StartTurnRoutine(IEnumerator r)
    {
        if (turnRoutine != null) StopCoroutine(turnRoutine);
        turnRoutine = StartCoroutine(r);
    }

    private IEnumerator DelayedBeginTurn(int from, float delay, int token)
    {
        yield return new WaitForSeconds(delay);
        if (token != turnToken || gameEnded.Value) yield break;
        ServerBeginTurn(from);
    }

    private void ServerBeginTurn(int from)
    {
        if (!IsServer || gameEnded.Value) return;

        StopTurnRoutines();
        promptOpen = false;
        cardOpen = false;
        stealOpen = false;

        int seat = NextAliveSeat(from);
        if (seat < 0) { ServerFinish(-1, "No players left"); return; }

        // Debt check: still at 0 IP or below when their NEXT turn begins = out. They always get at least one full lap.
        DebtUpdateAll();
        if (gameEnded.Value) return;
        if (IsInDebt(seat) && IsBot(seat)) { ServerBotRecoverFromDebt(seat); DebtUpdateAll(); }
        if (IsInDebt(seat))
        {
            int since = debtSinceTurn.TryGetValue(seat, out int sv) ? sv : turnCounter.Value;
            int lap = Mathf.Max(2, AliveCount() - 1);
            if (turnCounter.Value + 1 - since >= lap)
            {
                bool wasCurrent = seat == currentSeat.Value;
                ServerEliminate(seat, "Still in debt (0 IP or below) when their next turn began");
                if (gameEnded.Value) return;
                if (!wasCurrent) ServerBeginTurn(OrderNext(seat));   // ServerEliminate only restarts the flow for the current seat
                return;
            }
            NotifyTo(seat, "STILL IN DEBT! Get above 0 IP now");
        }

        turnToken++;
        int token = turnToken;

        currentSeat.Value = seat;
        turnCounter.Value = turnCounter.Value + 1;

        if (seatDyn[seat].skipNext)
        {
            ServerSetSkip(seat, false);
            phase.Value = PhaseBetween;
            NotifyAllRpc($"{GetSeatName(seat)} skips a turn.");
            StartCoroutine(DelayedBeginTurn(OrderNext(seat), 1.5f, token));
            return;
        }

        phase.Value = PhaseWaitRoll;

        if (seats[seat].isBot) StartTurnRoutine(BotRollRoutine(seat, token));
        else watchdogRoutine = StartCoroutine(RollWatchdog(seat, token));
    }

    private void ServerEndTurnNow()
    {
        if (!IsServer || gameEnded.Value) return;

        doublesStreak = 0;
        int seat = currentSeat.Value;
        if (seat >= 0 && IsBot(seat) && !IsBankrupt(seat)) ServerBotTrade(seat);

        phase.Value = PhaseBetween;
        turnToken++;
        StopTurnRoutines();
        StartCoroutine(DelayedBeginTurn(OrderNext(seat), 0.5f, turnToken));
    }

    private IEnumerator BotRollRoutine(int seat, int token)
    {
        yield return new WaitForSeconds(1.5f);
        if (token != turnToken || phase.Value != PhaseWaitRoll) yield break;

        // Same animated roll as for humans, so everybody watches the bot's dice fall and land on the real numbers.
        int d1 = UnityEngine.Random.Range(1, 7);
        int d2 = UnityEngine.Random.Range(1, 7);
        phase.Value = PhaseRolling;
        RollStartedRpc(seat);
        RollAnimationRpc(seat, d1, d2, UnityEngine.Random.Range(1, int.MaxValue));
        yield return new WaitForSeconds(DiceAnimSeconds);
        if (token != turnToken || gameEnded.Value) yield break;
        ServerHandleRoll(seat, d1, d2);
    }

    /// <summary>Human rolled: server picks the numbers now, everybody animates them, then the move starts.</summary>
    private IEnumerator HumanRollRoutine(int seat, int token)
    {
        int d1 = UnityEngine.Random.Range(1, 7);
        int d2 = UnityEngine.Random.Range(1, 7);
        RollStartedRpc(seat);
        RollAnimationRpc(seat, d1, d2, UnityEngine.Random.Range(1, int.MaxValue));
        yield return new WaitForSeconds(DiceAnimSeconds);
        if (token != turnToken || gameEnded.Value) yield break;
        ServerHandleRoll(seat, d1, d2);
    }

    private IEnumerator RollWatchdog(int seat, int token)
    {
        float waited = 0f;
        float rolling = 0f;

        while (token == turnToken && !gameEnded.Value)
        {
            int p = phase.Value;
            if (p == PhaseWaitRoll)
            {
                waited += Time.deltaTime;
                if (waited >= rollLimit.Value + 1f)
                {
                    NotifyAllRpc($"{GetSeatName(seat)} ran out of time! Turn passed.");
                    ServerEndTurnNow();
                    yield break;
                }
            }
            else if (p == PhaseRolling)
            {
                rolling += Time.deltaTime;
                if (rolling >= rollingTimeout)
                {
                    ServerHandleRoll(seat, UnityEngine.Random.Range(1, 7), UnityEngine.Random.Range(1, 7));
                    yield break;
                }
            }
            else
            {
                yield break;
            }
            yield return null;
        }
    }

    private void ServerHandleRoll(int seat, int d1, int d2)
    {
        if (!IsServer || gameEnded.Value || seat != currentSeat.Value) return;
        if (phase.Value != PhaseWaitRoll && phase.Value != PhaseRolling) return;

        if (watchdogRoutine != null) { StopCoroutine(watchdogRoutine); watchdogRoutine = null; }

        bool isDouble = doublesRollAgain && d1 == d2;
        if (isDouble) doublesStreak++; else doublesStreak = 0;

        phase.Value = PhaseMoving;
        DiceRolledRpc(seat, d1, d2);

        if (isDouble && doublesStreak >= doublesLimit)
        {
            doublesStreak = 0;
            StartTurnRoutine(TooManyDoublesRoutine(seat, turnToken));
            return;
        }

        StartTurnRoutine(MoveAndResolveRoutine(seat, d1 + d2, turnToken, isDouble));
    }

    /// <summary>Third double in a row: no move, straight to the inspection corner and the turn ends.</summary>
    private IEnumerator TooManyDoublesRoutine(int seat, int token)
    {
        yield return new WaitForSeconds(1.6f);
        if (token != turnToken || gameEnded.Value) yield break;

        string name = GetSeatName(seat);
        NotifyAllRpc($"{name} rolled doubles {doublesLimit} times in a row! Sent to Heritage Inspection.");
        FeedRpc(0, $"{name} rolled doubles {doublesLimit}x in a row and was sent to Heritage Inspection.", "", "", 0, 0);
        ServerSetSkip(seat, true);
        ServerTeleport(seat, doublesPenaltyTile);
        yield return new WaitForSeconds(1.2f);

        if (token == turnToken && !gameEnded.Value) ServerEndTurnNow();
    }

    private IEnumerator MoveAndResolveRoutine(int seat, int steps, int token, bool wasDouble = false)
    {
        yield return new WaitForSeconds(1.6f); // dice result display time on every client
#if UNITY_EDITOR || DEBUG
        if (devForceLandTile >= 0 && devForceLandSeat == seat && boardLength > 0)
        {
            // test only: walk exactly to the chosen corner instead of the rolled number
            int cur = seatDyn[seat].tileIndex;
            int forced = ((devForceLandTile - cur) % boardLength + boardLength) % boardLength;
            steps = forced == 0 ? boardLength : forced;
            devForceLandTile = -1;
            devForceLandSeat = -1;
        }
#endif
        yield return ServerMove(seat, steps);
        yield return ServerResolveLanding(seat);

        if (token == turnToken && !gameEnded.Value)
        {
            ServerCheckStatus();
            if (token == turnToken && !gameEnded.Value)
            {
                // Doubles: the same player rolls again (unless they are out or must skip their next turn).
                bool again = (wasDouble || extraTurnPending) && !IsBankrupt(seat) && !seatDyn[seat].skipNext;
                bool fromCard = extraTurnPending;
                extraTurnPending = false;
                if (again)
                {
                    if (!fromCard || wasDouble) NotifyAllRpc($"Doubles! {GetSeatName(seat)} rolls again.");
                    if (wasDouble) FeedRpc(0, $"{GetSeatName(seat)} rolled doubles and rolls again.", "", "", 0, 0);
                    phase.Value = PhaseBetween;
                    turnToken++;
                    StopTurnRoutines();
                    StartCoroutine(DelayedBeginTurn(seat, 1.0f, turnToken));
                }
                else
                {
                    doublesStreak = 0;
                    ServerEndTurnNow();
                }
            }
        }
    }

    private IEnumerator ServerMove(int seat, int steps)
    {
        if (steps == 0 || boardLength == 0) yield break;

        phase.Value = PhaseMoving;
        int dir = steps > 0 ? 1 : -1;
        int n = Mathf.Abs(steps);
        int idx = seatDyn[seat].tileIndex;
        int passes = 0;
        for (int i = 0; i < n; i++)
        {
            idx = (idx + dir + boardLength) % boardLength;
            if (dir > 0 && idx == 0) passes++;
        }

        MoveAnimRpc(seat, steps);

        PlayerController pc = GetPlayer(seat);
        yield return null;
        float t = 0f, max = n * 1.0f + 3f;
        while (pc != null && pc.IsMoving && t < max) { t += Time.deltaTime; yield return null; }
        yield return new WaitForSeconds(0.25f);

        ServerSetTileIndex(seat, idx);

        if (passes > 0)
        {
            PlayerController p0 = GetPlayer(0);
            int salary = p0 != null ? p0.salaryOnPassingStart : 200;
            ServerAddIP(seat, salary * passes);
            FeedRpc(0, $"{GetSeatName(seat)} passed START (+{salary * passes} IP)", "", "", 0, 0);
            ServerCheckStatus();
        }
    }

    private void ServerTeleport(int seat, int idx)
    {
        if (idx < 0 || idx >= boardLength) return;
        TeleportAnimRpc(seat, idx);
        ServerSetTileIndex(seat, idx);
    }

    // =================================================================
    //  SERVER : landing resolution
    // =================================================================
    private IEnumerator ServerResolveLanding(int seat)
    {
        if (gameEnded.Value || IsBankrupt(seat)) yield break;

        phase.Value = PhaseLanding;
        int idx = seatDyn[seat].tileIndex;
        TileData tile = TileAt(idx);
        if (tile == null) yield break;

        bool bot = IsBot(seat);

        switch (tile.tileType)
        {
            case TileType.CulturalBuilding:
                yield return LandCultural(seat, tile, bot);
                break;

            case TileType.ChanceOrCommunity:
            case TileType.ChanceCard:
            case TileType.CommunityChest:
                yield return LandCard(seat, idx, bot);
                break;

            case TileType.CornerSpecial:
            case TileType.CornerEvent:
                yield return LandCorner(seat, tile, bot);
                break;

            default:
                {
                    // Corner tiles are often left with Tile Type = Start in the scene: go by the Corner Type (or the tile name) instead.
                    CornerSpecialType ec = EffectiveCorner(tile);
                    if (ec != CornerSpecialType.None && ec != CornerSpecialType.ChanceOrCommunity)
                    {
                        yield return LandCorner(seat, tile, bot);
                        break;
                    }
                    string title = string.IsNullOrEmpty(tile.tileName) ? "Board Event" : tile.tileName;
                    FeedRpc(4, GetSeatName(seat), title, "", 0, 0);
                    if (tile.tileType == TileType.Start || tile.tileType == TileType.CornerSpecial || tile.tileType == TileType.CornerEvent)
                        yield return new WaitForSeconds(0.8f);   // corner / start tiles: no popup (the board art already says it)
                    else
                        yield return ServerPrompt(seat, title, "Special board tile reached.", false);
                    break;
                }
        }

        ServerCheckStatus();
    }

    private IEnumerator LandCultural(int seat, TileData tile, bool bot)
    {
        int owner = OwnerSeatOf(tile.boardIndex);
        int level = LevelOf(tile.boardIndex);

        if (owner < 0)
        {
            int cost = tile.purchaseCost > 0 ? tile.purchaseCost : 200;
            if (bot)
            {
                if (GetIP(seat) >= cost) ServerDoBuy(seat, tile);
                yield return new WaitForSeconds(1.2f);
            }
            else
            {
                yield return ServerPrompt(seat, tile.tileName, $"Cultural Building\nPurchase Cost: {cost} IP", true, tile.boardIndex);
                if (promptChoice == 1 && !ServerDoBuy(seat, tile))
                    NotifyTo(seat, $"Not enough IP to buy {tile.tileName}.");
            }
        }
        else if (owner != seat)
        {
            int rent = ComputeRent(tile, owner, level);
            ServerAddIP(seat, -rent);
            ServerAddIP(owner, rent);
            FeedRpc(3, GetSeatName(seat), GetSeatName(owner), "Rent", rent, 0);
            ServerCheckStatus();

            if (!gameEnded.Value && !IsBankrupt(seat))
                yield return ServerPrompt(seat, tile.tileName, $"Owned by {GetSeatName(owner)}\nPay Rent: {rent} IP", false, tile.boardIndex);
        }
        else
        {
            bool full = ZoneCompletedBySeat(seat, tile);
            int next = tile.GetNextUpgradeCost();

            if (full && level < 3)
            {
                if (bot)
                {
                    if (GetIP(seat) >= next) ServerDoBuild(seat, tile);
                    yield return new WaitForSeconds(1.2f);
                }
                else
                {
                    string body = level <= 0
                        ? $"Full District Owned!\nBuild Lv.1 Cost: {next} IP"
                        : $"Full District Owned! Upgrade to Lv.{level + 1}\nUpgrade Cost: {next} IP";
                    yield return ServerPrompt(seat, tile.tileName, body, true, tile.boardIndex);
                    if (promptChoice == 1 && !ServerDoBuild(seat, tile))
                        NotifyTo(seat, "Not enough IP to build.");
                }
            }
            else if (!full)
            {
                yield return ServerPrompt(seat, tile.tileName,
                    $"Your Property ({tile.GetZoneKey()})\nOwn the full district to unlock building & upgrades.", false, tile.boardIndex);
            }
            else
            {
                yield return ServerPrompt(seat, tile.tileName, "Max building level (Lv.3) reached.", false, tile.boardIndex);
            }
        }
    }

    /// <summary>Corner tile popup: the lander gets the normal prompt, everybody else sees the same card-style popup (like card events).</summary>
    [Tooltip("On = Heritage Inspection / Expedition Retreat show a card (same flip card as Chance / Event) to EVERYONE, the lander included. Off = no card, only a short notice.")]
    public bool showCornerCards = true;
    [Tooltip("How long the corner card stays on screen before it flips and closes by itself.")]
    public float cornerCardSeconds = 4f;
    [Tooltip("Picture shown on the Heritage Inspection card (drag a Sprite here).")]
    public Sprite inspectionCardArtwork;
    [Tooltip("Picture shown on the Expedition Retreat card (drag a Sprite here).")]
    public Sprite retreatCardArtwork;

    private IEnumerator CornerShow(int seat, string title, string body, bool hasConfirm)
    {
        string[] lines = (body ?? "").Split('\n');
        bool hasEffect = lines.Length > 1;   // START has only one plain line: no card for it

        if (showCornerCards && hasEffect)
        {
            string tl = (title ?? "").ToLowerInvariant();
            int artKind = tl.Contains("inspection") ? 1 : (tl.Contains("expedition") || tl.Contains("retreat")) ? 2 : 0;
            CornerCardRpc(title, body, seat, Mathf.Max(2f, cornerCardSeconds), artKind);
            yield return new WaitForSeconds(Mathf.Max(2f, cornerCardSeconds) + 0.6f);
            yield break;
        }

        if (hasEffect)
            NotifyAllRpc($"{GetSeatName(seat)}: {title}  {string.Join(", ", lines, 1, lines.Length - 1)}");
        yield return new WaitForSeconds(1.2f);
    }

    private Sprite CornerCardBackArt()
    {
        CardDeckManager m = CardDeckManager.Instance;
        if (m == null) return null;
        foreach (CardData c in m.eventCards) if (c != null && c.cardBackArtwork != null) return c.cardBackArtwork;
        foreach (CardData c in m.chanceCards) if (c != null && c.cardBackArtwork != null) return c.cardBackArtwork;
        return null;
    }

    /// <summary>Corner tile card: the same popup / flip animation as a Chance / Event card, shown on every screen.</summary>
    [Rpc(SendTo.Everyone)]
    private void CornerCardRpc(string title, string body, int landerSeat, float seconds, int artKind)
    {
        if (CardEventUI.Instance == null) return;
        CardData c = ScriptableObject.CreateInstance<CardData>();
        c.deck = CardDeck.Event;
        c.title = LocalSeat == landerSeat ? title : $"{GetSeatName(landerSeat)}: {title}";
        c.message = body;
        c.cardBackArtwork = CornerCardBackArt();
        c.cardArtwork = artKind == 1 ? inspectionCardArtwork : artKind == 2 ? retreatCardArtwork : null;
        CardEventUI.Instance.ShowCard(c, () => { }, seconds, false);
    }

    /// <summary>The real corner type of a tile. Uses the Corner Type, and the tile NAME when the type is empty / wrong
    /// (e.g. a tile called "Heritage Courier" whose Corner Type was left on Cultural Festival).</summary>
    private static CornerSpecialType EffectiveCorner(TileData t)
    {
        if (t == null || t.tileType == TileType.CulturalBuilding) return CornerSpecialType.None;
        string n = (t.tileName ?? "").ToLowerInvariant();
        CornerSpecialType c = t.cornerType;
        if (n.Contains("courier")) return CornerSpecialType.HeritageCourier;
        if (n.Contains("inspection")) return CornerSpecialType.HeritageInspection;
        if (n.Contains("expedition")) return CornerSpecialType.ExpeditionRetreat;
        return c;
    }

    /// <summary>Corner tiles already show their rule on the board art, so there is NO popup: a short notice at the top, then the turn goes on.</summary>
    private IEnumerator CornerNote(int seat, string title, string body)
    {
        yield return CornerShow(seat, title, body, false);
    }

    private IEnumerator LandCorner(int seat, TileData tile, bool bot)
    {
        string title = string.IsNullOrEmpty(tile.tileName) ? "CORNER EVENT" : tile.tileName;
        string name = GetSeatName(seat);
        FeedRpc(4, name, title, "", 0, 0);

        switch (EffectiveCorner(tile))
        {
            case CornerSpecialType.Start:
                yield return new WaitForSeconds(0.6f);   // START: nothing to show
                break;

            case CornerSpecialType.HeritageInspection:
                if (seatDyn[seat].jailCards > 0)
                {
                    // Inspection Pass: ignore this inspection once (no fine, no skipped turn).
                    ServerSetDyn(seat, d => { d.jailCards--; return d; });
                    NotifyAllRpc($"{name} used an Inspection Pass and passed the Heritage Inspection!");
                    FeedRpc(0, $"{name} used an Inspection Pass at {title}.", "", "", 0, 0);
                    yield return CornerNote(seat, title, "You used your Inspection Pass.\nNo fine, no skipped turn!");
                    break;
                }
                ServerAddIP(seat, -tile.inspectionPenaltyIP);
                ServerSetSkip(seat, true);
                FeedRpc(3, name, "Heritage Inspection", title, tile.inspectionPenaltyIP, 0);
                FeedRpc(0, $"{name} will skip the next turn due to {title}", "", "", 0, 0);
                yield return CornerNote(seat, title, $"Evaluation / Fine Zone\n-{tile.inspectionPenaltyIP} IP\nSkip next turn!");
                break;

            case CornerSpecialType.HeritageCourier:
            case CornerSpecialType.CulturalFestival:
                {
                    // "Draw 1 Chance / Event card": the courier picks one of the two decks at random.
                    CardDeck courierDeck = UnityEngine.Random.value < 0.5f ? CardDeck.Chance : CardDeck.Event;
                    NotifyAllRpc($"{name} meets the Heritage Courier: {courierDeck} card!");
                    yield return LandCard(seat, tile.boardIndex, bot, (int)courierDeck);
                    break;
                }

            case CornerSpecialType.ExpeditionRetreat:
                ServerAddIP(seat, tile.retreatRewardIP);
                FeedRpc(0, $"{name} gained +{tile.retreatRewardIP} IP at {title}", "", "", 0, 0);
                yield return CornerNote(seat, title, $"Study & Rest Zone\n+{tile.retreatRewardIP} IP");
                break;

            default:
                yield return new WaitForSeconds(0.6f);
                break;
        }
    }

    [Header("Rent")]
    [Tooltip("Rent per building level: index 0 = no building (0 = use the tile's Base Rent), 1 = Lv.1, 2 = Lv.2, 3 = Lv.3.")]
    public int[] rentByLevel = new int[] { 0, 200, 300, 500 };
    [Tooltip("Used for level 0 when rentByLevel[0] is 0: max(tile Base Rent, purchase cost x this).")]
    public float minRentPercentOfCost = 0.1f;
    [Tooltip("Extra multiplier when the owner holds the whole district. 1 = no bonus (rent is exactly rentByLevel).")]
    public float completeDistrictRentBonus = 1f;
    public float globalRentMultiplier = 1f;

    private int ComputeRent(TileData tile, int ownerSeat, int level)
    {
        float rent;
        if (rentByLevel != null && level >= 1 && level < rentByLevel.Length && rentByLevel[level] > 0)
        {
            rent = rentByLevel[level];
        }
        else
        {
            int cost = tile.purchaseCost > 0 ? tile.purchaseCost : 200;
            float baseRent = (rentByLevel != null && rentByLevel.Length > 0 && rentByLevel[0] > 0)
                ? rentByLevel[0]
                : Mathf.Max(tile.baseRent, cost * Mathf.Max(0f, minRentPercentOfCost));
            rent = baseRent;
        }

        if (ZoneCompletedBySeat(ownerSeat, tile)) rent *= Mathf.Max(1f, completeDistrictRentBonus);
        return Mathf.Max(1, Mathf.RoundToInt(rent * Mathf.Max(0.1f, globalRentMultiplier)));
    }

    private bool ServerDoBuy(int seat, TileData tile)
    {
        if (tile == null || OwnerSeatOf(tile.boardIndex) >= 0) return false;
        int cost = tile.purchaseCost > 0 ? tile.purchaseCost : 200;
        if (GetIP(seat) < cost) return false;

        ServerAddIP(seat, -cost,false);
        ServerSetTile(tile.boardIndex, seat, 0);
        FeedRpc(1, GetSeatName(seat), tile.tileName, "", cost, 0);
        ServerCheckStatus();
        return true;
    }

    private bool ServerDoBuild(int seat, TileData tile)
    {
        if (tile == null || OwnerSeatOf(tile.boardIndex) != seat) return false;
        int level = LevelOf(tile.boardIndex);
        if (level >= 3 || !ZoneCompletedBySeat(seat, tile)) return false;

        int cost = tile.GetNextUpgradeCost();
        if (cost <= 0) cost = 150;
        if (GetIP(seat) < cost) return false;

        ServerAddIP(seat, -cost, false);
        ServerSetTile(tile.boardIndex, seat, level + 1);
        FeedRpc(2, GetSeatName(seat), tile.tileName, "", level + 1, cost);
        ServerCheckStatus();
        return true;
    }

    // ---- prompt (human decision) ----
    private IEnumerator ServerPrompt(int seat, string title, string body, bool hasConfirm, int boardIndex = -1)
    {
        promptChoice = 0;

        if (IsBot(seat) || IsBankrupt(seat) || !ClientConnected(seat))
        {
            yield return new WaitForSeconds(1.0f);
            yield break;
        }

        promptSeat = seat;
        promptOpen = true;
        ulong cid = ClientIdOfSeat(seat);
        ShowPromptRpc(title, body, hasConfirm, boardIndex, RpcTarget.Single(cid, RpcTargetUse.Temp));

        // Buy / build questions wait at most one round time (the host's roll time limit); info popups only a few seconds.
        // When the time is up the popup is closed as "Cancel" (nothing is bought) and the turn goes on to the next player.
        float limit = hasConfirm
            ? Mathf.Min(promptTimeout, Mathf.Max(10f, rollLimit.Value))
            : Mathf.Min(promptTimeout, Mathf.Max(2f, infoPromptTimeout));

        float t = 0f;
        while (promptOpen && t < limit) { t += Time.deltaTime; yield return null; }

        if (promptOpen)
        {
            promptOpen = false;
            HidePromptRpc(RpcTarget.Single(cid, RpcTargetUse.Temp));
        }
    }

    private bool ClientConnected(int seat)
    {
        ulong cid = ClientIdOfSeat(seat);
        return NetworkManager != null && NetworkManager.ConnectedClients.ContainsKey(cid);
    }

    // ---- cards ----
    private IEnumerator LandCard(int seat, int tileBoardIndex, bool bot, int forceDeck = -1)
    {
        CardDeck deck = forceDeck >= 0
            ? (CardDeck)forceDeck
            : (((tileBoardIndex / 10) % 2 == 0) ? CardDeck.Chance : CardDeck.Event);
        string name = GetSeatName(seat);

        if (bot || !ClientConnected(seat))
        {
            if (CardDeckManager.Instance == null)
            {
                FeedRpc(4, name, "Card Event", "", 0, 0);
                yield return new WaitForSeconds(1.2f);
                yield break;
            }

            CardData card = CardDeckManager.Instance.Draw(deck);
            if (card == null) { yield return new WaitForSeconds(1.0f); yield break; }

            FeedRpc(4, name, card.title, "", 0, 0);
            NotifyAllRpc($"{name} drew: {card.title}");
            BotCardShownRpc((int)deck, card.title ?? "", seat);   // every human sees the card animation

            List<int> types = new List<int>();
            List<int> values = new List<int>();
            List<int> values2 = new List<int>();
            List<string> keys = new List<string>();
            if (card.effects != null)
            {
                foreach (var eff in card.effects)
                {
                    if (eff == null) continue;
                    types.Add((int)eff.type);
                    values.Add(eff.value);
                    values2.Add(eff.value2);
                    keys.Add(eff.customKey ?? "");
                }
            }

            yield return new WaitForSeconds(2.8f);   // time for the pop + flip + reading
            yield return ServerApplyCard(seat, card.title, types.ToArray(), values.ToArray(), values2.ToArray(), keys.ToArray(), card.vfxKey ?? "");
            yield break;
        }

        // Human: their own client draws + shows the card, then reports the effects back.
        cardOpen = true;
        cardSeat = seat;
        cardTitle = "";
        cardTypes = new int[0];
        cardValues = new int[0];
        cardKeys = "";
        cardValues2 = new int[0];
        cardVfx = "";
        DrawCardRpc((int)deck, RpcTarget.Single(ClientIdOfSeat(seat), RpcTargetUse.Temp));

        float t = 0f;
        while (cardOpen && t < cardTimeout) { t += Time.deltaTime; yield return null; }
        cardOpen = false;

        if (string.IsNullOrEmpty(cardTitle) && cardTypes.Length == 0)
        {
            if (CardDeckManager.Instance == null || CardEventUI.Instance == null)
            {
                ServerAddIP(seat, 150);
                FeedRpc(4, name, "Fate Card (+150 IP)", "", 0, 0);
                NotifyAllRpc($"{name}: Fate smiles +150 IP");
            }
            yield break;
        }

        FeedRpc(4, name, cardTitle, "", 0, 0);
        string[] keyArr = string.IsNullOrEmpty(cardKeys) ? new string[0] : cardKeys.Split('|');
        yield return ServerApplyCard(seat, cardTitle, cardTypes, cardValues, cardValues2, keyArr, cardVfx);
    }

    private IEnumerator ServerApplyCard(int seat, string title, int[] types, int[] values, int[] values2, string[] keys, string vfxKey)
    {
        string name = GetSeatName(seat);
        bool willMove = false, useTarget = false, jail = false;
        int moveSteps = 0, moveTarget = -1;

        // Card-level particle: plays for everybody, EXCEPT when a smog-type effect (fog / steal) on the card uses the same key:
        // that effect plays it for everyone but the player who drew the card, so the drawer's screen stays clear.
        if (!string.IsNullOrEmpty(vfxKey))
        {
            bool smogOwnsKey = false;
            for (int k = 0; k < types.Length; k++)
            {
                CardEffectType et = (CardEffectType)types[k];
                string ek = (keys != null && k < keys.Length) ? keys[k] : "";
                if ((et == CardEffectType.FogOthers || et == CardEffectType.StealTiles) &&
                    string.Equals(ek, vfxKey, System.StringComparison.OrdinalIgnoreCase)) smogOwnsKey = true;
            }
            if (!smogOwnsKey) PlayVfxRpc(vfxKey, -1, seat, 0);   // otherwise the effect itself plays it (for everyone but the drawer)
        }

        for (int i = 0; i < types.Length; i++)
        {
            int val = i < values.Length ? values[i] : 0;
            int v2 = (values2 != null && i < values2.Length) ? values2[i] : 0;
            string ekey = (keys != null && i < keys.Length) ? keys[i] : "";
            switch ((CardEffectType)types[i])
            {
                case CardEffectType.DisasterOthers:
                    if (disasterDelayApplies(ekey)) yield return new WaitForSeconds(delayedDisasterSeconds);
                    ServerDisaster(seat, false, val, v2, ekey, title); break;

                case CardEffectType.DisasterAll:
                    if (disasterDelayApplies(ekey)) yield return new WaitForSeconds(delayedDisasterSeconds);
                    ServerDisaster(seat, true, val, v2, ekey, title); break;

                case CardEffectType.FogOthers:
                    ServerFog(seat, val, ekey); break;

                case CardEffectType.ExtraTurn:
                    extraTurnPending = true;
                    NotifyAllRpc($"{name} gets an extra turn!");
                    FeedRpc(0, $"{name} gets an extra turn ({title}).", "", "", 0, 0);
                    break;

                case CardEffectType.StealIP:
                    ServerStealIP(seat, val); break;

                case CardEffectType.TyphoonStrike:
                    ServerTyphoon(seat, val, v2, ekey, title); break;

                case CardEffectType.FreeUpgrade:
                    ServerFreeUpgrade(seat, ekey); break;

                case CardEffectType.RepairFee:
                    ServerRepairFee(seat, val); break;

                case CardEffectType.StealTiles:
                    yield return ServerStealTiles(seat, val > 0 ? val : 2, ekey, title); break;

                case CardEffectType.Money:
                    ServerAddIP(seat, val);
                    if (val < 0) FeedRpc(3, name, "Card Penalty", title, Mathf.Abs(val), 0);
                    break;

                case CardEffectType.MoveSteps:
                    willMove = true; moveSteps = val; break;

                case CardEffectType.MoveToTile:
                    willMove = true; useTarget = true; moveTarget = val; break;

                case CardEffectType.HeritageInspection:
                    willMove = true; useTarget = true; moveTarget = FindInspectionTileIndex(); jail = true; break;

                case CardEffectType.InspectionPass:
                    ServerSetDyn(seat, d => { d.jailCards++; return d; }); break;

                case CardEffectType.SkipTurn:
                    ServerSetSkip(seat, true); break;

                case CardEffectType.CollectFromEachPlayer:
                    for (int s = 0; s < seatDyn.Count; s++)
                    {
                        if (s == seat || seatDyn[s].bankrupt) continue;
                        ServerAddIP(s, -val);
                        ServerAddIP(seat, val);
                        FeedRpc(3, GetSeatName(s), name, "Collected", val, 0);
                    }
                    NotifyAllRpc($"{name} collected {val} IP from each player");
                    break;

                case CardEffectType.PayEachPlayer:
                    for (int s = 0; s < seatDyn.Count; s++)
                    {
                        if (s == seat || seatDyn[s].bankrupt) continue;
                        ServerAddIP(s, val);
                        ServerAddIP(seat, -val);
                        FeedRpc(3, name, GetSeatName(s), "Card Payment", val, 0);
                    }
                    NotifyAllRpc($"{name} paid {val} IP to each player");
                    break;

                case CardEffectType.Custom:
                    {
                        PlayerController pc = GetPlayer(seat);
                        string key = i < keys.Length ? keys[i] : "";
                        if (pc != null)
                        {
                            int before = GetIP(seat);
                            pc.currentIP = before;
                            CardEvents.RaiseCustom(key, pc);
                            if (pc.currentIP != before) ServerSetIP(seat, pc.currentIP);
                        }
                        break;
                    }
            }
        }

        ServerCheckStatus();
        if (gameEnded.Value || IsBankrupt(seat)) yield break;
        if (!willMove) yield break;

        if (useTarget)
        {
            if (jail)
            {
                NotifyAllRpc($"{name} is sent to Heritage Inspection!");
                ServerTeleport(seat, moveTarget);
                yield return new WaitForSeconds(0.3f);
                yield return ServerResolveLanding(seat);
            }
            else
            {
                int cur = seatDyn[seat].tileIndex;
                int steps = boardLength > 0 ? (moveTarget - cur + boardLength) % boardLength : 0;

                if (teleportToStartCards && IsStartTarget(moveTarget, title) && cur != 0)
                {
                    // Straight back to START: no walk around the board.
                    ServerTeleport(seat, 0);
                    if (teleportToStartPaysSalary)
                    {
                        PlayerController p0 = GetPlayer(0);
                        int salary = p0 != null ? p0.salaryOnPassingStart : 200;
                        ServerAddIP(seat, salary);
                        FeedRpc(0, $"{name} returned to START (+{salary} IP)", "", "", 0, 0);
                    }
                    yield return new WaitForSeconds(0.6f);
                    yield return ServerResolveLanding(seat);
                }
                else if (steps != 0)
                {
                    yield return ServerMove(seat, steps);
                    yield return ServerResolveLanding(seat);
                }
            }
        }
        else if (moveSteps != 0)
        {
            int cur2 = seatDyn[seat].tileIndex;
            bool endsOnStart = boardLength > 0 && ((cur2 + moveSteps) % boardLength + boardLength) % boardLength == 0;
            if (teleportToStartCards && moveSteps > 0 && cur2 != 0 && endsOnStart && TitleMentionsStart(title))
            {
                ServerTeleport(seat, 0);
                if (teleportToStartPaysSalary)
                {
                    PlayerController p0 = GetPlayer(0);
                    int salary = p0 != null ? p0.salaryOnPassingStart : 200;
                    ServerAddIP(seat, salary);
                    FeedRpc(0, $"{name} returned to START (+{salary} IP)", "", "", 0, 0);
                }
                yield return new WaitForSeconds(0.6f);
                yield return ServerResolveLanding(seat);
            }
            else
            {
                yield return ServerMove(seat, moveSteps);
                yield return ServerResolveLanding(seat);
            }
        }
    }

    // =================================================================
    //  SERVER : card events (disasters, fog, steal, free upgrade ...)
    // =================================================================
    private static void ShuffleInts(List<int> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            int t = list[i]; list[i] = list[j]; list[j] = t;
        }
    }

    private List<int> BuiltTilesOf(int seat)
    {
        List<int> built = new List<int>();
        for (int i = 0; i < tileDyn.Count; i++)
            if (tileDyn[i].ownerSeat == seat && tileDyn[i].level >= 1) built.Add(tileDyn[i].boardIndex);
        return built;
    }

    /// <summary>Every victim's buildings lose 1 level (Lv.1 disappears, the district stays owned). No building = IP fee instead.</summary>
    // The player who drew a disaster card is ALWAYS spared (hard rule, no Inspector switch that could be left off).

    [Header("Disaster timing")]
    [Tooltip("The Custom Key of a disaster effect whose damage must WAIT (e.g. tsunami: buildings only drop after the water has covered the board). Empty = nobody waits.")]
    public string delayedDisasterKey = "tsunami";
    [Tooltip("Seconds between the card being played and the damage / IP fee. Roughly 40% of the tsunami_big 'Flood Seconds' (9 s -> 3.6 s) plus a moment. 0 = no wait.")]
    public float delayedDisasterSeconds = 4.5f;

    private bool disasterDelayApplies(string key)
    {
        return delayedDisasterSeconds > 0f && !string.IsNullOrEmpty(delayedDisasterKey) && !string.IsNullOrEmpty(key) &&
               string.Equals(key, delayedDisasterKey, System.StringComparison.OrdinalIgnoreCase);
    }

    [Tooltip("ON (default): a player with no buildings pays the card's IP fee. Their owned tiles still burn (particle only).")]
    public bool disasterFinesPlayersWithoutBuildings = true;

    private List<int> OwnedTilesOf(int seat)
    {
        List<int> owned = new List<int>();
        for (int i = 0; i < tileDyn.Count; i++)
            if (tileDyn[i].ownerSeat == seat) owned.Add(tileDyn[i].boardIndex);
        return owned;
    }

    private void ServerDisaster(int drawer, bool includeDrawer, int ipFee, int maxBuildings, string tileVfx, string title)
    {
        int hitBuildings = 0, finedPlayers = 0;
        includeDrawer = false;
        List<string> hurtNames = new List<string>();
        string drawerName = drawer >= 0 && drawer < seats.Count ? GetSeatName(drawer) : "?";

        for (int s = 0; s < seats.Count; s++)
        {
            if (seatDyn[s].bankrupt) continue;
            if (s == drawer) continue;   // never the player who drew the card

            List<int> built = BuiltTilesOf(s);
            if (built.Count == 0)
            {
                // No building yet: the fire still burns on every tile this player OWNS (same spot as a building would
                // stand). A tile nobody owns (empty owner) never burns.
                List<int> owned = OwnedTilesOf(s);
                if (!string.IsNullOrEmpty(tileVfx))
                {
                    ShuffleInts(owned);
                    int burn = maxBuildings <= 0 ? owned.Count : Mathf.Min(maxBuildings, owned.Count);
                    for (int k = 0; k < burn; k++) PlayVfxRpc(tileVfx, owned[k], drawer, 0);
                }
                if (owned.Count > 0 && !hurtNames.Contains(GetSeatName(s))) hurtNames.Add(GetSeatName(s));

                if (ipFee > 0 && disasterFinesPlayersWithoutBuildings)
                {
                    int loss = ipFee;   // the full fee: IP may go below 0 (debt), the player has until their next turn to recover
                    if (loss > 0)
                    {
                        ServerAddIP(s, -loss);
                        finedPlayers++;
                        if (!hurtNames.Contains(GetSeatName(s))) hurtNames.Add(GetSeatName(s));
                        FeedRpc(0, $"{GetSeatName(s)} lost {loss} IP in the disaster ({title}).", "", "", 0, 0);
                    }
                }
                continue;
            }

            ShuffleInts(built);
            int count = maxBuildings <= 0 ? built.Count : Mathf.Min(maxBuildings, built.Count);
            for (int k = 0; k < count; k++)
            {
                int b = built[k];
                int lv = LevelOf(b);
                ServerSetTile(b, s, Mathf.Max(0, lv - 1));
                hitBuildings++;
                if (!hurtNames.Contains(GetSeatName(s))) hurtNames.Add(GetSeatName(s));
                Debug.Log($"[Disaster] {title}: board tile {b} of seat {s} ({GetSeatName(s)}) Lv.{lv} -> Lv.{Mathf.Max(0, lv - 1)}  [card drawn by seat {drawer}]");

                if (!string.IsNullOrEmpty(tileVfx)) PlayVfxRpc(tileVfx, b, drawer, 0);
                TileData td = TileAt(b);
                string tn = td != null ? td.tileName : "A building";
                string what = lv > 1 ? $"Lv.{lv} -> Lv.{lv - 1}" : "destroyed";
                FeedRpc(0, $"{tn} ({GetSeatName(s)}) was hit: {what}.", "", "", 0, 0);
            }

            // The same player's other owned tiles that have no building at all burn too (particles only).
            if (!string.IsNullOrEmpty(tileVfx))
            {
                foreach (int ob in OwnedTilesOf(s))
                    if (!built.Contains(ob)) PlayVfxRpc(tileVfx, ob, drawer, 0);
            }
        }

        Debug.Log($"[Disaster] '{title}' finished: {hitBuildings} building(s) damaged, {finedPlayers} player(s) fined (drawer seat {drawer}, includeDrawer={includeDrawer}).");
        NotifyAllRpc(hitBuildings > 0 || finedPlayers > 0
            ? $"{title} (drawn by {drawerName})! {hitBuildings} building(s) damaged. Hit: {string.Join(", ", hurtNames)}."
            : $"{title} (drawn by {drawerName})! Nobody was hurt.");
        ServerCheckStatus();
    }


    // =================================================================
    //  SMOG : the player who drew the card steals up to 2 heritages (one per zone), with their building level
    // =================================================================
    [Header("Smog steal")]
    [Tooltip("How long a human has to pick the tiles before the best ones are taken automatically.")]
    public float stealTimeout = 45f;
    [Tooltip("Optional particle key played on every stolen tile (leave empty for none).")]
    public string stolenTileVfxKey = "";
    [Tooltip("ON: the stolen tile keeps its building level. OFF: it comes over empty (Lv.0), like a normal trade.")]
    public bool stealKeepsBuildingLevel = true;

    private bool stealOpen;
    private int stealSeat = -1;
    private int stealMax = 2;
    private int[] stealPicked = new int[0];
    private bool stealAnswered;

    private bool CanStealTile(int thief, TileData t)
    {
        if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) return false;
        int owner = OwnerSeatOf(t.boardIndex);
        return owner >= 0 && owner != thief && !IsBankrupt(owner);
    }

    private int TileWorth(TileData t)
    {
        int lv = LevelOf(t.boardIndex);
        int w = t.purchaseCost > 0 ? t.purchaseCost : 200;
        if (lv >= 1) w += t.upgradeCostLv1;
        if (lv >= 2) w += t.upgradeCostLv2;
        if (lv >= 3) w += t.upgradeCostLv3;
        return w;
    }

    /// <summary>Best tiles for a bot / timeout: highest worth first, +1000 when it completes a zone, one tile per zone.</summary>
    private List<int> AutoPickStealTiles(int thief, int max)
    {
        List<TileData> cands = new List<TileData>();
        foreach (TileData t in TileData.All) if (CanStealTile(thief, t)) cands.Add(t);

        Dictionary<TileData, int> score = new Dictionary<TileData, int>();
        foreach (TileData t in cands)
        {
            int sc = TileWorth(t);
            string zk = t.GetZoneKey();
            bool completes = !string.IsNullOrEmpty(zk);
            if (completes)
                foreach (TileData o in TileData.All)
                {
                    if (o == null || o == t || o.tileType != TileType.CulturalBuilding || o.GetZoneKey() != zk) continue;
                    if (OwnerSeatOf(o.boardIndex) != thief) { completes = false; break; }
                }
            if (completes) sc += 1000;
            score[t] = sc;
        }
        cands.Sort((a, b) => score[b].CompareTo(score[a]));

        List<int> result = new List<int>();
        HashSet<string> usedZones = new HashSet<string>();
        foreach (TileData t in cands)
        {
            if (result.Count >= max) break;
            string zk = t.GetZoneKey();
            if (!string.IsNullOrEmpty(zk) && usedZones.Contains(zk)) continue;
            if (!string.IsNullOrEmpty(zk)) usedZones.Add(zk);
            result.Add(t.boardIndex);
        }
        return result;
    }

    private IEnumerator ServerStealTiles(int thief, int max, string vfxKey, string title)
    {
        string thiefName = GetSeatName(thief);
        // The smog covers everybody EXCEPT the player who drew the card, so he can see the board and aim.
        if (!string.IsNullOrEmpty(vfxKey))
        {
            PlayVfxRpc(vfxKey, -1, thief, 1);
            FogRpc(thief, 1);   // full-screen fog for everyone else until this turn ends (the particles alone never cover the whole screen)
        }

        bool any = false;
        foreach (TileData t in TileData.All) if (CanStealTile(thief, t)) { any = true; break; }
        if (!any)
        {
            // Nobody owns a tile that can be taken yet: the smog still rolls in (same as a normal steal), and the drawer is paid back with an extra turn.
            yield return new WaitForSeconds(1.5f);
            extraTurnPending = true;
            NotifyAllRpc($"{thiefName} found nothing to steal - extra turn!");
            FeedRpc(0, $"{title}: nothing to steal, {thiefName} gets an extra turn.", "", "", 0, 0);
            yield break;
        }

        yield return new WaitForSeconds(1.2f);   // let the smog roll in

        List<int> chosen;
        bool human = !IsBot(thief) && ClientConnected(thief);
        if (!human)
        {
            yield return new WaitForSeconds(1.0f);
            chosen = AutoPickStealTiles(thief, max);
        }
        else
        {
            stealOpen = true;
            stealSeat = thief;
            stealMax = max;
            stealPicked = new int[0];
            stealAnswered = false;
            NotifyAllRpc($"{thiefName} is choosing what to steal...");
            StealPickRpc(max, RpcTarget.Single(ClientIdOfSeat(thief), RpcTargetUse.Temp));

            float t = 0f;
            while (stealOpen && t < stealTimeout) { t += Time.deltaTime; yield return null; }
            stealOpen = false;

            // Answered = the player confirmed / skipped. Timeout or a seat swap (bot takeover) = best tiles automatically.
            chosen = stealAnswered ? new List<int>(stealPicked) : AutoPickStealTiles(thief, max);
            if (IsBankrupt(thief)) chosen = new List<int>();
        }

        // Server-side validation (never trust the client): other players' tiles, max N, one per zone.
        List<int> valid = new List<int>();
        HashSet<string> zones = new HashSet<string>();
        foreach (int b in chosen)
        {
            if (valid.Count >= max) break;
            TileData td = TileAt(b);
            if (!CanStealTile(thief, td) || valid.Contains(b)) continue;
            string zk = td.GetZoneKey();
            if (!string.IsNullOrEmpty(zk) && zones.Contains(zk)) continue;
            if (!string.IsNullOrEmpty(zk)) zones.Add(zk);
            valid.Add(b);
        }

        if (valid.Count == 0)
        {
            NotifyAllRpc($"{thiefName} took nothing.");
            FeedRpc(0, $"{title}: {thiefName} took nothing.", "", "", 0, 0);
            yield break;
        }

        foreach (int b in valid)
        {
            TileData td = TileAt(b);
            int victim = OwnerSeatOf(b);
            bool hadFullZone = victim >= 0 && ZoneCompletedBySeat(victim, td);   // checked BEFORE the tile changes hands
            int lv = stealKeepsBuildingLevel ? LevelOf(b) : 0;
            ServerSetTile(b, thief, lv);   // the property changes hands (with or without its building)
            if (!string.IsNullOrEmpty(stolenTileVfxKey)) PlayVfxRpc(stolenTileVfxKey, b, thief, 0);

            string tn = string.IsNullOrEmpty(td.tileName) ? $"Tile {b}" : td.tileName;
            string lvTxt = lv > 0 ? $" (Lv.{lv})" : "";
            string zoneLabel = td.zoneID > 0 ? $"Zone {td.zoneID}" : td.GetZoneKey();

            NotifyAllRpc($"{thiefName} stole {tn}{lvTxt} from {GetSeatName(victim)}!");
            FeedRpc(0, $"{thiefName} stole {tn}{lvTxt} ({zoneLabel}) from {GetSeatName(victim)} ({title}).", "", "", 0, 0);
            yield return new WaitForSeconds(0.7f);

            // A message just for the victim: which zone / heritage was taken, and whether their full zone is now broken.
            NotifyTo(victim, $"Your {zoneLabel} heritage \"{tn}\"{lvTxt} was stolen by {thiefName}!" +
                             (hadFullZone ? $" Your full {zoneLabel} is broken." : ""));
            yield return new WaitForSeconds(0.7f);
        }

        PruneOffers();
        ServerCheckStatus();
    }

    /// <summary>Opens the "choose tiles to steal" window on the player who drew the Smog card.</summary>
    [Rpc(SendTo.SpecifiedInParams)]
    private void StealPickRpc(int maxCount, RpcParams rpcParams = default)
    {
        // the camera may still be on the dice view: switch to the main board view so the tiles can be seen and picked
        if (DiceManager.Instance != null) DiceManager.Instance.ForceMainCamera();
        StealTilesUI.Open(maxCount);
    }

    /// <summary>The picked board indices (empty = skip). Only accepted from the player who drew the card.</summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void StealSubmitRpc(int[] boardIndices, RpcParams rpcParams = default)
    {
        if (!stealOpen) return;
        if (SeatOfClient(rpcParams.Receive.SenderClientId) != stealSeat) return;
        stealPicked = boardIndices ?? new int[0];
        stealAnswered = true;
        stealOpen = false;
    }

    /// <summary>Client helper: tiles the local player may pick.</summary>
    public bool CanLocalStealTile(TileData t) => LocalSeat >= 0 && CanStealTile(LocalSeat, t);

    private void ServerFog(int drawer, int turns, string vfxKey)
    {
        turns = turns <= 0 ? 4 : turns;
        FogRpc(drawer, turns);
        if (!string.IsNullOrEmpty(vfxKey)) PlayVfxRpc(vfxKey, -1, drawer, 1);   // mode 1: everybody except the player who drew the card
        NotifyAllRpc($"A thick smog covers the board! Only {GetSeatName(drawer)} can see.");
        FeedRpc(0, $"Smog: everyone except {GetSeatName(drawer)} cannot see the board for {turns} turns.", "", "", 0, 0);
    }

    private void ServerStealIP(int seat, int amount)
    {
        List<int> victims = new List<int>();
        for (int s = 0; s < seats.Count; s++)
            if (s != seat && !seatDyn[s].bankrupt && GetIP(s) > 1) victims.Add(s);
        if (victims.Count == 0 || amount <= 0) return;

        int v = victims[UnityEngine.Random.Range(0, victims.Count)];
        int take = Mathf.Min(amount, GetIP(v) - 1);
        ServerAddIP(v, -take);
        ServerAddIP(seat, take);
        NotifyAllRpc($"{GetSeatName(seat)} stole {take} IP from {GetSeatName(v)}!");
        FeedRpc(3, GetSeatName(v), GetSeatName(seat), "Stolen", take, 0);
        ServerCheckStatus();
    }

    private void ServerFreeUpgrade(int seat, string vfxKey)
    {
        List<int> options = new List<int>();
        for (int i = 0; i < tileDyn.Count; i++)
        {
            if (tileDyn[i].ownerSeat != seat || tileDyn[i].level >= 3) continue;
            TileData td = TileAt(tileDyn[i].boardIndex);
            if (td != null && ZoneCompletedBySeat(seat, td)) options.Add(tileDyn[i].boardIndex);
        }

        if (options.Count == 0)
        {
            NotifyAllRpc($"{GetSeatName(seat)} has no building that can be upgraded.");
            return;
        }

        int b = options[UnityEngine.Random.Range(0, options.Count)];
        int lv = LevelOf(b);
        ServerSetTile(b, seat, lv + 1);
        if (!string.IsNullOrEmpty(vfxKey)) PlayVfxRpc(vfxKey, b, seat, 0);
        TileData t = TileAt(b);
        NotifyAllRpc($"{GetSeatName(seat)}'s {(t != null ? t.tileName : "building")} was upgraded for free!");
        FeedRpc(0, $"{GetSeatName(seat)} got a free upgrade: {(t != null ? t.tileName : "building")} -> Lv.{lv + 1}.", "", "", 0, 0);
        ServerCheckStatus();
    }

    /// <summary>Typhoon: EVERY other player loses 1 random building level-chunk: one building (inside a completed zone if possible) drops
    /// 'levelsDrop' levels (a Lv.1 building simply disappears, no fee). A player with no building at all pays 'ipFee' instead.</summary>
    private void ServerTyphoon(int drawer, int ipFee, int levelsDrop, string tileVfx, string title)
    {
        if (levelsDrop <= 0) levelsDrop = 99;
        string drawerName = drawer >= 0 && drawer < seats.Count ? GetSeatName(drawer) : "?";
        int hit = 0, fined = 0;
        List<string> hurtNames = new List<string>();

        for (int s = 0; s < seats.Count; s++)
        {
            if (s == drawer || seatDyn[s].bankrupt) continue;   // the drawer is always spared

            List<int> strong = new List<int>();   // buildings inside a completed zone
            List<int> any = new List<int>();      // any building of this player (used when no zone is completed)
            for (int i = 0; i < tileDyn.Count; i++)
            {
                if (tileDyn[i].ownerSeat != s || tileDyn[i].level < 1) continue;
                int bi = tileDyn[i].boardIndex;
                any.Add(bi);
                TileData td = TileAt(bi);
                if (td != null && ZoneCompletedBySeat(s, td)) strong.Add(bi);
            }

            if (any.Count == 0)
            {
                // no building at all -> the loss fee
                if (ipFee > 0 && disasterFinesPlayersWithoutBuildings)
                {
                    ServerAddIP(s, -ipFee);
                    fined++;
                    if (!hurtNames.Contains(GetSeatName(s))) hurtNames.Add(GetSeatName(s));
                    FeedRpc(0, $"{GetSeatName(s)} lost {ipFee} IP in the disaster ({title}).", "", "", 0, 0);
                }
                continue;
            }

            List<int> pool = strong.Count > 0 ? strong : any;
            int target = pool[UnityEngine.Random.Range(0, pool.Count)];
            int lv = LevelOf(target);
            int newLv = Mathf.Max(0, lv - levelsDrop);
            ServerSetTile(target, s, newLv);     // newLv 0 = the building is gone (the district stays owned), no fee
            hit++;
            if (!hurtNames.Contains(GetSeatName(s))) hurtNames.Add(GetSeatName(s));
            Debug.Log($"[Typhoon] {title}: board tile {target} of seat {s} ({GetSeatName(s)}) Lv.{lv} -> Lv.{newLv}  [card drawn by seat {drawer}]");

            if (!string.IsNullOrEmpty(tileVfx)) PlayVfxRpc(tileVfx, target, drawer, 0);
            TileData tdt = TileAt(target);
            string tn = tdt != null ? tdt.tileName : "A building";
            string what = newLv <= 0 ? "destroyed" : $"Lv.{lv} -> Lv.{newLv}";
            FeedRpc(0, $"{tn} ({GetSeatName(s)}) was smashed by the typhoon: {what}.", "", "", 0, 0);
        }

        NotifyAllRpc(hit > 0 || fined > 0
            ? $"{title} (drawn by {drawerName})! {hit} building(s) smashed, {fined} player(s) fined. Hit: {string.Join(", ", hurtNames)}."
            : $"{title} (drawn by {drawerName})! Nobody was hurt.");
        ServerCheckStatus();
    }

    private void ServerRepairFee(int seat, int perBuilding)
    {
        int count = BuiltTilesOf(seat).Count;
        if (count == 0 || perBuilding <= 0)
        {
            NotifyAllRpc($"{GetSeatName(seat)} has no buildings to repair.");
            return;
        }

        int fee = Mathf.Min(count * perBuilding, Mathf.Max(0, GetIP(seat) - 1));
        ServerAddIP(seat, -fee);
        NotifyAllRpc($"{GetSeatName(seat)} paid {fee} IP for repairs ({count} buildings).");
        FeedRpc(3, GetSeatName(seat), "Repairs", "Restoration fund", fee, 0);
        ServerCheckStatus();
    }

    /// <summary>Board index of the Heritage Inspection corner (falls back to 10).</summary>
    private int FindInspectionTileIndex()
    {
        for (int i = 0; i < boardLength; i++)
        {
            TileData t = TileAt(i);
            if (t != null && EffectiveCorner(t) == CornerSpecialType.HeritageInspection)
                return i;
        }
        return 10;
    }

    private static bool TitleMentionsStart(string title)
    {
        if (string.IsNullOrEmpty(title)) return false;
        string t = title.ToLowerInvariant();
        return t.Contains("start") || t.Contains("go ") || t.Contains("advance") || t.Contains("起点");
    }

    // True when a MoveToTile card target means "go back to START".
    private bool IsStartTarget(int target, string title)
    {
        if (boardLength <= 0) return target == 0;
        int t = ((target % boardLength) + boardLength) % boardLength;
        if (t == 0) return true;
        TileData td = TileAt(t);
        if (td != null && (td.cornerType == CornerSpecialType.Start || (td.tileType == TileType.Start && EffectiveCorner(td) == CornerSpecialType.None))) return true;
        if (title != null && title.ToLowerInvariant().Contains("start")) return true;
        return false;
    }

    // =================================================================
    //  SERVER : trades
    // =================================================================
    private static int PopCount(ulong v) { int c = 0; while (v != 0) { v &= v - 1; c++; } return c; }

    private bool OwnsAll(int seat, ulong mask)
    {
        for (int b = 0; b < 64; b++)
            if (((mask >> b) & 1UL) != 0 && OwnerSeatOf(b) != seat) return false;
        return true;
    }

    private int OfferIndex(int id)
    {
        for (int i = 0; i < offers.Count; i++) if (offers[i].id == id) return i;
        return -1;
    }

    private void AddOffer(int from, int to, int giveIP, int askIP, ulong giveMask, ulong askMask)
    {
        offers.Add(new TradeNet
        {
            id = ++offerIdCounter,
            fromSeat = from,
            toSeat = to,
            giveIP = giveIP,
            askIP = askIP,
            giveMask = giveMask,
            askMask = askMask
        });
    }

    private bool ValidateTrade(int from, int to, int giveIP, int askIP, ulong giveMask, ulong askMask, out string err)
    {
        err = "";
        if (gameEnded.Value) { err = "The match has ended."; return false; }
        if (from < 0 || to < 0 || from >= seats.Count || to >= seats.Count || from == to) { err = "Invalid trade participants."; return false; }
        if (IsBankrupt(from) || IsBankrupt(to)) { err = "A player in this trade is out of the game."; return false; }
        if (giveIP < 0 || askIP < 0) { err = "Invalid IP amount."; return false; }
        if (giveIP == 0 && askIP == 0 && giveMask == 0 && askMask == 0) { err = "Please select at least one property or IP amount to trade."; return false; }
        if (GetIP(from) < giveIP) { err = $"{GetSeatName(from)} does not have enough IP ({giveIP})."; return false; }
        if (GetIP(to) < askIP) { err = $"{GetSeatName(to)} does not have enough IP ({askIP})."; return false; }
        if (!OwnsAll(from, giveMask)) { err = $"{GetSeatName(from)} no longer owns one of the offered properties."; return false; }
        if (!OwnsAll(to, askMask)) { err = $"{GetSeatName(to)} no longer owns one of the requested properties."; return false; }
        return true;
    }

    private bool ServerExecuteTrade(int from, int to, int giveIP, int askIP, ulong giveMask, ulong askMask, out string msg)
    {
        if (!ValidateTrade(from, to, giveIP, askIP, giveMask, askMask, out msg)) return false;

        if (giveIP > 0) { ServerAddIP(from, -giveIP, false); ServerAddIP(to, giveIP); }
        if (askIP > 0) { ServerAddIP(to, -askIP, false); ServerAddIP(from, askIP); }

        // NOTE: same rule as the original script: transferred tiles lose their building (level 0).
        for (int b = 0; b < 64; b++)
        {
            if (((giveMask >> b) & 1UL) != 0) ServerSetTile(b, to, 0);
            if (((askMask >> b) & 1UL) != 0) ServerSetTile(b, from, 0);
        }

        msg = $"Trade completed between {GetSeatName(from)} and {GetSeatName(to)}.";
        FeedRpc(0, msg, "", "", 0, 0);
        TradeCompletedRpc(msg);
        PruneOffers();
        ServerCheckStatus();
        return true;
    }

    private void PruneOffers()
    {
        for (int i = offers.Count - 1; i >= 0; i--)
        {
            TradeNet t = offers[i];
            bool bad = IsBankrupt(t.fromSeat) || IsBankrupt(t.toSeat) ||
                       !OwnsAll(t.fromSeat, t.giveMask) || !OwnsAll(t.toSeat, t.askMask);
            if (bad) offers.RemoveAt(i);
        }
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void ProposeTradeRpc(int toSeat, int giveIP, int askIP, ulong giveMask, ulong askMask, int replaceOfferId, RpcParams rpcParams = default)
    {
        int from = SeatOfClient(rpcParams.Receive.SenderClientId);
        ulong senderId = rpcParams.Receive.SenderClientId;

        if (!ValidateTrade(from, toSeat, giveIP, askIP, giveMask, askMask, out string err))
        {
            TradeResultRpc(err, false, RpcTarget.Single(senderId, RpcTargetUse.Temp));
            return;
        }

        if (replaceOfferId > 0)
        {
            int ri = OfferIndex(replaceOfferId);
            if (ri >= 0 && (offers[ri].toSeat == from || offers[ri].fromSeat == from)) offers.RemoveAt(ri);
        }

        if (IsBot(toSeat))
        {
            // The bot judges the deal by what the properties are really worth (price + buildings), not a flat number.
            int botGets = giveIP + TradeWorthOfMask(giveMask, toSeat, from);
            int botLoses = askIP + TradeWorthOfMask(askMask, from, toSeat);
            int botIpAfter = GetIP(toSeat) - askIP + giveIP;
            // debt rescue: a player in debt sells properties for IP only -> the bot pays more and keeps a smaller reserve
            bool rescue = botRescueDebtors && IsInDebt(from) && giveMask != 0 && askMask == 0 && giveIP == 0 && askIP > 0;
            bool fair = rescue
                ? askIP <= Mathf.FloorToInt(botGets * Mathf.Max(1f, botRescuePayRatio))
                : botGets >= Mathf.CeilToInt(botLoses * Mathf.Max(0.1f, botTradeAcceptRatio));
            int reserve = rescue ? botRescueReserveIP : botTradeReserveIP;
            bool keepsReserve = botIpAfter >= reserve || askIP <= giveIP;

            if (botLoses == 0 || (fair && keepsReserve))
            {
                bool ok = ServerExecuteTrade(from, toSeat, giveIP, askIP, giveMask, askMask, out string msg);
                TradeResultRpc(msg, ok, RpcTarget.Single(senderId, RpcTargetUse.Temp));
            }
            else if (rescue)
            {
                // too expensive for the bot: it offers the most it can pay (a counter-offer the player can accept in Trades)
                int maxPay = Mathf.FloorToInt(botGets * Mathf.Max(1f, botRescuePayRatio));
                maxPay = Mathf.Min(maxPay, GetIP(toSeat) - botRescueReserveIP);
                maxPay = (maxPay / 10) * 10;
                if (maxPay >= 10)
                {
                    for (int i = offers.Count - 1; i >= 0; i--)
                        if (offers[i].fromSeat == toSeat && offers[i].toSeat == from) offers.RemoveAt(i);
                    AddOffer(toSeat, from, maxPay, 0, 0, giveMask);
                    string after = GetIP(from) + maxPay > 0 ? " That gets you out of debt." : "";
                    TradeResultRpc($"{GetSeatName(toSeat)} cannot pay {askIP} IP, but would pay {maxPay} IP.{after} (Counter-offer saved to Trades)", false,
                        RpcTarget.Single(senderId, RpcTargetUse.Temp));
                }
                else
                {
                    TradeResultRpc($"{GetSeatName(toSeat)} cannot afford to buy it right now.", false, RpcTarget.Single(senderId, RpcTargetUse.Temp));
                }
            }
            else
            {
                int gap = Mathf.CeilToInt(botLoses * Mathf.Max(0.1f, botTradeAcceptRatio)) - botGets;
                gap = Mathf.Max(10, RoundUp10(gap));
                if (!keepsReserve && fair) gap = 0;

                // counter-offer: same properties, but the human adds the missing IP (only if they can afford it)
                if (gap > 0 && GetIP(from) >= giveIP + gap)
                {
                    for (int i = offers.Count - 1; i >= 0; i--)
                        if (offers[i].fromSeat == toSeat && offers[i].toSeat == from) offers.RemoveAt(i);
                    AddOffer(toSeat, from, askIP, giveIP + gap, askMask, giveMask);
                    TradeResultRpc($"{GetSeatName(toSeat)} says: not enough. They would do it if you add {gap} IP. (Counter-offer saved to Trades)", false,
                        RpcTarget.Single(senderId, RpcTargetUse.Temp));
                }
                else
                {
                    TradeResultRpc($"{GetSeatName(toSeat)} declined: the offer is worth about {botGets} IP to them but they would give up about {botLoses} IP.", false,
                        RpcTarget.Single(senderId, RpcTargetUse.Temp));
                }
            }
            return;
        }

        AddOffer(from, toSeat, giveIP, askIP, giveMask, askMask);
        TradeResultRpc($"Trade offer sent to {GetSeatName(toSeat)}. Waiting for their answer.", true,
            RpcTarget.Single(senderId, RpcTargetUse.Temp));
        NotifyTo(toSeat, $"{GetSeatName(from)} sent you a trade offer.");
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void AcceptTradeRpc(int offerId, RpcParams rpcParams = default)
    {
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        ulong senderId = rpcParams.Receive.SenderClientId;
        int idx = OfferIndex(offerId);

        if (idx < 0) { TradeResultRpc("This offer is no longer available.", false, RpcTarget.Single(senderId, RpcTargetUse.Temp)); return; }

        TradeNet t = offers[idx];
        if (t.toSeat != seat) return;

        offers.RemoveAt(idx);
        bool ok = ServerExecuteTrade(t.fromSeat, t.toSeat, t.giveIP, t.askIP, t.giveMask, t.askMask, out string msg);
        TradeResultRpc(msg, ok, RpcTarget.Single(senderId, RpcTargetUse.Temp));
        if (!IsBot(t.fromSeat) && ClientConnected(t.fromSeat))
            TradeResultRpc(msg, ok, RpcTarget.Single(ClientIdOfSeat(t.fromSeat), RpcTargetUse.Temp));
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void CancelTradeRpc(int offerId, RpcParams rpcParams = default)
    {
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        int idx = OfferIndex(offerId);
        if (idx < 0) return;
        if (offers[idx].fromSeat != seat && offers[idx].toSeat != seat) return;
        offers.RemoveAt(idx);
    }

    [Header("Bot Trading")]
    [Tooltip("Chance (0-1) that a bot tries to buy a property from a human at the start of its turn.")]
    public float botTradeChance = 0.4f;
    [Tooltip("A bot accepts a human's offer when what it gets is worth at least this fraction of what it gives up.")]
    public float botTradeAcceptRatio = 1.0f;
    [Tooltip("A bot never spends IP below this amount when buying (it keeps a safety reserve).")]
    public int botTradeReserveIP = 300;
    [Tooltip("Debt rescue: bots help a player who is in debt (IP 0 or below) get back above 0 by buying the properties they sell.")]
    public bool botRescueDebtors = true;
    [Tooltip("Debt rescue: a bot pays up to this x the fair value of a property sold by a player in debt.")]
    public float botRescuePayRatio = 1.25f;
    [Tooltip("Debt rescue: a bot keeps at least this much IP after buying from a player in debt.")]
    public int botRescueReserveIP = 100;
    [Tooltip("Bot offers are the fair value x a random number in this range (a little above fair so humans may agree).")]
    public Vector2 botOfferPremium = new Vector2(1.05f, 1.25f);

    private static int RoundUp10(int v) { return ((Mathf.Max(0, v) + 9) / 10) * 10; }

    /// <summary>What a property is worth: purchase price + every upgrade already built on it.</summary>
    private int TradeBaseValue(int boardIndex)
    {
        TileData t = TileAt(boardIndex);
        if (t == null) return 0;
        int v = t.purchaseCost;
        int lv = LevelOf(boardIndex);
        if (lv >= 1) v += t.upgradeCostLv1;
        if (lv >= 2) v += t.upgradeCostLv2;
        if (lv >= 3) v += t.upgradeCostLv3;
        return v;
    }

    private void ZoneCounts(int seat, string zone, out int owned, out int total)
    {
        owned = 0; total = 0;
        foreach (TileData t in TileData.All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
            if (t.GetZoneKey() != zone) continue;
            total++;
            if (OwnerSeatOf(t.boardIndex) == seat) owned++;
        }
    }

    /// <summary>Worth of one property in a deal: base value, x1.6 if it completes the buyer's district, x1.4 if the seller breaks a full district.</summary>
    private int TradeWorth(int boardIndex, int buyerSeat, int sellerSeat)
    {
        TileData t = TileAt(boardIndex);
        if (t == null) return 0;
        float v = TradeBaseValue(boardIndex);
        if (t.tileType == TileType.CulturalBuilding)
        {
            string zone = t.GetZoneKey();
            if (!string.IsNullOrEmpty(zone))
            {
                ZoneCounts(buyerSeat, zone, out int bo, out int tot);
                if (tot > 1 && bo == tot - 1) v *= 1.6f;
                ZoneCounts(sellerSeat, zone, out int so, out int tot2);
                if (tot2 > 1 && so == tot2) v *= 1.4f;
            }
        }
        return Mathf.RoundToInt(v);
    }

    private int TradeWorthOfMask(ulong mask, int buyerSeat, int sellerSeat)
    {
        int sum = 0;
        for (int b = 0; b < 64; b++)
            if (((mask >> b) & 1UL) != 0) sum += TradeWorth(b, buyerSeat, sellerSeat);
        return sum;
    }

    private void ServerBotTrade(int bot)
    {
        if (offers.Count >= botTradeOfferCap) return;
        bool anyDebtor = false;
        if (botRescueDebtors)
            for (int s0 = 0; s0 < seats.Count; s0++)
                if (s0 != bot && !seats[s0].isBot && IsInDebt(s0)) { anyDebtor = true; break; }
        if (!anyDebtor && UnityEngine.Random.value > botTradeChance) return;

        int spendable = GetIP(bot) - (anyDebtor ? botRescueReserveIP : botTradeReserveIP);
        if (spendable < 50) return;   // a sensible bot does not shop when it is nearly broke

        // Candidate properties: other humans' tiles the bot can actually afford.
        List<int> cand = new List<int>();
        List<float> weight = new List<float>();
        for (int s = 0; s < seats.Count; s++)
        {
            if (s == bot || seats[s].isBot || seatDyn[s].bankrupt) continue;
            if (anyDebtor && !IsInDebt(s)) continue;   // while somebody is in debt the bots only try to help that player
            bool dup = false;
            for (int i = 0; i < offers.Count; i++)
                if (offers[i].fromSeat == bot && offers[i].toSeat == s) { dup = true; break; }
            if (dup) continue;

            for (int i = 0; i < tileDyn.Count; i++)
            {
                if (tileDyn[i].ownerSeat != s) continue;
                int b = tileDyn[i].boardIndex;
                TileData t = TileAt(b);
                if (t == null) continue;
                int worth = TradeWorth(b, bot, s);
                if (worth > spendable + 600) continue;   // far out of reach, do not even ask

                float w = anyDebtor ? 3f : 0.5f;   // random property (debtor's tiles: all equally likely)
                if (t.tileType == TileType.CulturalBuilding)
                {
                    ZoneCounts(bot, t.GetZoneKey(), out int bo, out int tot);
                    if (tot > 1 && bo == tot - 1) w = 4f;      // completes a district
                    else if (bo > 0) w = 2f;                    // same district as something it owns
                }
                cand.Add(b); weight.Add(w);
            }
        }
        if (cand.Count == 0) return;

        float total = 0f; foreach (float w in weight) total += w;
        float r = UnityEngine.Random.value * total;
        int pick = 0;
        for (int i = 0; i < cand.Count; i++) { r -= weight[i]; if (r <= 0f) { pick = i; break; } }
        int wanted = cand[pick];
        int target = OwnerSeatOf(wanted);

        float premium = UnityEngine.Random.Range(Mathf.Min(botOfferPremium.x, botOfferPremium.y), Mathf.Max(botOfferPremium.x, botOfferPremium.y));
        int price = RoundUp10(Mathf.RoundToInt(TradeWorth(wanted, bot, target) * premium));
        if (anyDebtor && IsInDebt(target))
        {
            // enough to lift the player above 0 if the tile is worth it (at most the rescue ratio x fair value), never below the fair price
            int cap = RoundUp10(Mathf.RoundToInt(TradeWorth(wanted, bot, target) * Mathf.Max(1f, botRescuePayRatio)));
            int need = RoundUp10(-GetIP(target) + 50);
            price = Mathf.Max(price, Mathf.Min(cap, need));
        }

        // If the bot cannot pay the whole price, it adds one of its own cheap, non-essential properties.
        ulong giveMask = 0;
        int offerIP = price;
        if (offerIP > spendable)
        {
            int bestTile = -1, bestWorth = 0;
            for (int i = 0; i < tileDyn.Count; i++)
            {
                if (tileDyn[i].ownerSeat != bot) continue;
                int b = tileDyn[i].boardIndex;
                TileData t = TileAt(b);
                if (t == null) continue;
                if (t.tileType == TileType.CulturalBuilding)
                {
                    ZoneCounts(bot, t.GetZoneKey(), out int bo, out int tot);
                    if (tot > 1 && bo == tot) continue;   // never gives away part of a full district
                }
                int w = TradeWorth(b, target, bot);
                if (w > price) continue;                   // would overpay the human
                if (w > bestWorth) { bestWorth = w; bestTile = b; }
            }
            if (bestTile < 0) return;
            giveMask = 1UL << bestTile;
            offerIP = RoundUp10(Mathf.Max(0, price - bestWorth));
            if (offerIP > spendable) return;               // still cannot afford it: no offer
        }

        AddOffer(bot, target, offerIP, 0, giveMask, 1UL << wanted);

        TileData wt = TileAt(wanted);
        string wname = wt != null ? wt.tileName : "a property";
        string deal = giveMask != 0
            ? $"{offerIP} IP + {TileAt(MaskFirst(giveMask))?.tileName ?? "a property"}"
            : $"{offerIP} IP";
        NotifyTo(target, $"{GetSeatName(bot)} offers {deal} for {wname}. (see Trades)");
    }

    private static int MaskFirst(ulong mask)
    {
        for (int b = 0; b < 64; b++) if (((mask >> b) & 1UL) != 0) return b;
        return -1;
    }

    // =================================================================
    //  RPCs : client -> server (gameplay)
    // =================================================================
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void RequestRollStartRpc(RpcParams rpcParams = default)
    {
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        if (gameEnded.Value || seat < 0 || seat != currentSeat.Value || phase.Value != PhaseWaitRoll) return;

        phase.Value = PhaseRolling;
        StartTurnRoutine(HumanRollRoutine(seat, turnToken));
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitRollRpc(int d1, int d2, RpcParams rpcParams = default)
    {
        // Obsolete: the server rolls the dice itself now (so every player sees the same animation). Ignored.
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void PromptChoiceRpc(int choice, RpcParams rpcParams = default)
    {
        if (!promptOpen) return;
        if (SeatOfClient(rpcParams.Receive.SenderClientId) != promptSeat) return;
        promptChoice = choice;
        promptOpen = false;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void CardResultRpc(string title, int[] types, int[] values, int[] values2, string keys, string vfxKey, RpcParams rpcParams = default)
    {
        if (!cardOpen) return;
        if (SeatOfClient(rpcParams.Receive.SenderClientId) != cardSeat) return;

        cardTitle = title ?? "";
        cardTypes = types ?? new int[0];
        cardValues = values ?? new int[0];
        cardValues2 = values2 ?? new int[0];
        cardKeys = keys ?? "";
        cardVfx = vfxKey ?? "";
        cardOpen = false;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void BuyTileRpc(int boardIndex, RpcParams rpcParams = default)
    {
        ulong cid = rpcParams.Receive.SenderClientId;
        int seat = SeatOfClient(cid);
        if (gameEnded.Value || seat < 0 || IsBankrupt(seat)) return;

        if (seat != currentSeat.Value || phase.Value != PhaseWaitRoll)
        {
            NotifyToRpc("You can only buy a tile on your own turn (before rolling).", RpcTarget.Single(cid, RpcTargetUse.Temp));
            return;
        }

        TileData tile = TileAt(boardIndex);
        if (tile == null || !ServerDoBuy(seat, tile))
            NotifyToRpc("Cannot buy this tile.", RpcTarget.Single(cid, RpcTargetUse.Temp));
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void BuildTileRpc(int boardIndex, RpcParams rpcParams = default)
    {
        ulong cid = rpcParams.Receive.SenderClientId;
        int seat = SeatOfClient(cid);
        if (gameEnded.Value || seat < 0 || IsBankrupt(seat)) return;

        if (seat == currentSeat.Value && (phase.Value == PhaseLanding || phase.Value == PhaseMoving))
        {
            NotifyToRpc("Please finish your move first.", RpcTarget.Single(cid, RpcTargetUse.Temp));
            return;
        }

        TileData tile = TileAt(boardIndex);
        if (tile == null || !ServerDoBuild(seat, tile))
            NotifyToRpc("Cannot build here (need the full zone, enough IP and level < 3).", RpcTarget.Single(cid, RpcTargetUse.Temp));
    }

    [Header("Selling buildings")]
    [Tooltip("Share of the building cost you get back when you sell one level (0.5 = half).")]
    [Range(0f, 1f)] public float sellRefundPercent = 0.5f;

    /// <summary>Sell ONE building level of your own tile (works even with a full zone): the level drops by 1 and you get IP.</summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SellBuildingRpc(int boardIndex, RpcParams rpcParams = default)
    {
        ulong cid = rpcParams.Receive.SenderClientId;
        int seat = SeatOfClient(cid);
        if (gameEnded.Value || seat < 0 || IsBankrupt(seat)) return;

        if (seat == currentSeat.Value && (phase.Value == PhaseLanding || phase.Value == PhaseMoving))
        {
            NotifyToRpc("Please finish your move first.", RpcTarget.Single(cid, RpcTargetUse.Temp));
            return;
        }

        TileData tile = TileAt(boardIndex);
        if (tile == null || OwnerSeatOf(boardIndex) != seat || tile.buildingLevel < 1)
        {
            NotifyToRpc("You can only sell a building on your own tile.", RpcTarget.Single(cid, RpcTargetUse.Temp));
            return;
        }

        int refund = SellValueOf(tile);
        int newLevel = tile.buildingLevel - 1;
        ServerSetTile(boardIndex, seat, newLevel);
        ServerAddIP(seat, refund);

        string name = GetSeatName(seat);
        string tn = string.IsNullOrEmpty(tile.tileName) ? $"Tile {boardIndex}" : tile.tileName;
        NotifyAllRpc($"{name} sold a building on {tn} (now Lv.{newLevel}) for +{refund} IP.");
        FeedRpc(0, $"{name} sold a building on {tn} (Lv.{newLevel + 1} > Lv.{newLevel}) +{refund} IP", "", "", 0, 0);
        ServerCheckStatus();
    }

    /// <summary>
    /// DEV / TEST ONLY (Editor and Development Builds). mode 0 = give one zone, 1 = give all tiles,
    /// 2 = add IP, 3 = raise IP to at least `amount`. Applies to the sender's seat.
    /// </summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void DevCommandRpc(int mode, int zone, int amount, RpcParams rpcParams = default)
    {
#if UNITY_EDITOR || DEBUG
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        if (seat < 0 || gameEnded.Value || IsBankrupt(seat) || !EnsureTiles()) return;

        if (mode == 0 || mode == 1)
        {
            foreach (TileData t in TileData.All)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding || t.boardIndex < 0) continue;
                if (mode == 0 && t.zoneID != zone) continue;
                ServerSetTile(t.boardIndex, seat, 0);
            }
        }
        else if (mode == 2) ServerAddIP(seat, amount);
        else if (mode == 9)
        {
            // test debt: set MY IP to exactly 'amount' (negative allowed) and run the normal status check
            ServerSetIP(seat, amount);
            ServerCheckStatus();
        }
        else if (mode == 13)
        {
            // test the win celebration: this player wins right now
            ServerFinish(seat, "[TEST] Win celebration test");
        }
        else if (mode == 14)
        {
            // test the losers' view: another (alive) seat wins right now, this player loses
            int w = -1;
            for (int ws = 0; ws < seatDyn.Count; ws++)
                if (ws != seat && !IsBankrupt(ws)) { w = ws; break; }
            if (w >= 0) ServerFinish(w, "[TEST] Lose screen test");
        }
        else if (mode == 12)
        {
            // test the victim's view: the first alive BOT plays the Smog (steal tiles) card right now
            int bot = -1;
            for (int bs = 0; bs < seatDyn.Count; bs++)
                if (bs != seat && IsBot(bs) && !IsBankrupt(bs)) { bot = bs; break; }
            CardData smog = null;
            CardDeckManager dm = CardDeckManager.Instance;
            if (dm != null)
                foreach (CardData[] list in new[] { dm.eventCards, dm.chanceCards })
                {
                    if (list == null || smog != null) continue;
                    foreach (CardData c in list)
                    {
                        if (c == null || c.effects == null) continue;
                        foreach (CardEffect ce in c.effects) if (ce != null && ce.type == CardEffectType.StealTiles) { smog = c; break; }
                        if (smog != null) break;
                    }
                }
            if (bot < 0 || smog == null) NotifyTo(seat, "[TEST] Need an alive bot and a Smog (Steal Tiles) card in CardDeckManager.");
            else
            {
                int n = smog.effects.Length;
                int[] ty = new int[n], v1 = new int[n], v2 = new int[n]; string[] ks = new string[n];
                for (int i = 0; i < n; i++) { ty[i] = (int)smog.effects[i].type; v1[i] = smog.effects[i].value; v2[i] = smog.effects[i].value2; ks[i] = smog.effects[i].customKey ?? ""; }
                NotifyTo(seat, $"[TEST] {GetSeatName(bot)} plays {smog.title} now - you are the victim.");
                StartCoroutine(ServerApplyCard(bot, smog.title, ty, v1, v2, ks, smog.vfxKey ?? ""));
            }
        }
        else if (mode == 11)
        {
            // test corner tiles: the NEXT roll of this player ends exactly on the corner of type 'amount' (a CornerSpecialType number)
            int target = -1;
            for (int ci = 0; ci < boardLength; ci++)
                if ((int)EffectiveCorner(TileAt(ci)) == amount) { target = ci; break; }
            if (target < 0) NotifyTo(seat, $"[TEST] No tile of corner type {(CornerSpecialType)amount} found on this board.");
            else
            {
                devForceLandSeat = seat;
                devForceLandTile = target;
                NotifyTo(seat, $"[TEST] Your next roll lands on {(CornerSpecialType)amount} (tile {target}). Roll now!");
            }
        }
        else if (mode == 10)
        {
            // test debt on a BOT: set the first alive bot's IP to exactly 'amount'
            for (int bs = 0; bs < seatDyn.Count; bs++)
            {
                if (bs == seat || !IsBot(bs) || IsBankrupt(bs)) continue;
                ServerSetIP(bs, amount);
                break;
            }
            ServerCheckStatus();
        }
        else if (mode == 3) ServerSetDyn(seat, d => { if (d.ip < amount) d.ip = amount; return d; });
        else if (mode == 5)
        {
            devSuppressWin = amount != 0;
            NotifyAllRpc(devSuppressWin ? "[TEST] Win conditions are OFF." : "[TEST] Win conditions are ON.");
        }
        else if (mode == 7)
        {
            // test timers: roll limit + prompt / card timeouts (amount = seconds, 0 = back to defaults)
            int secs = amount > 0 ? Mathf.Clamp(amount, 10, 36000) : Mathf.Max(10, Mathf.RoundToInt(MatchSessionData.RollTimeLimit));
            rollLimit.Value = secs;
            promptTimeout = amount > 0 ? secs : 45f;
            cardTimeout = amount > 0 ? secs : 60f;
            NotifyAllRpc(amount > 0 ? $"[TEST] Timers set to {secs}s (applies from the next turn)." : "[TEST] Timers back to normal.");
        }
        else if (mode == 8)
        {
            // give every bot some full zones, fully upgraded (Lv.3), so disasters / downgrades can be tested.
            // Zones you already own are left alone. amount = building level (default 3).
            int lvl = amount > 0 ? Mathf.Clamp(amount, 1, 3) : 3;
            List<int> bots = new List<int>();
            for (int s = 0; s < seatDyn.Count; s++)
                if (s != seat && IsBot(s) && !IsBankrupt(s)) bots.Add(s);

            if (bots.Count == 0) { NotifyAllRpc("[TEST] No bots to give buildings to."); }
            else
            {
                var zoneOrder = new List<int>();
                foreach (TileData t in TileData.All)
                    if (t != null && t.tileType == TileType.CulturalBuilding && t.boardIndex >= 0 && !zoneOrder.Contains(t.zoneID))
                        zoneOrder.Add(t.zoneID);
                zoneOrder.Sort();

                int given = 0;
                for (int zi = 0; zi < zoneOrder.Count; zi++)
                {
                    int zone8 = zoneOrder[zi];
                    int botSeat = bots[zi % bots.Count];

                    // skip a zone if I own any tile in it
                    bool mine = false;
                    foreach (TileData t in TileData.All)
                        if (t != null && t.tileType == TileType.CulturalBuilding && t.zoneID == zone8 && t.boardIndex >= 0 && OwnerSeatOf(t.boardIndex) == seat) { mine = true; break; }
                    if (mine) continue;

                    foreach (TileData t in TileData.All)
                    {
                        if (t == null || t.tileType != TileType.CulturalBuilding || t.zoneID != zone8 || t.boardIndex < 0) continue;
                        ServerSetTile(t.boardIndex, botSeat, lvl);
                        given++;
                    }
                }

                foreach (int b in bots) ServerSetDyn(b, d => { if (d.ip < 5000) d.ip = 5000; return d; });
                NotifyAllRpc($"[TEST] Bots received {given} building(s) at Lv.{lvl}.");
            }
        }
        else if (mode == 6)
        {
            // refill every bot / other player's IP (so test cards cannot bankrupt them)
            for (int s = 0; s < seatDyn.Count; s++)
                if (!seatDyn[s].bankrupt) ServerSetDyn(s, d => { if (d.ip < amount) d.ip = amount; return d; });
        }
        else if (mode == 4)
        {
            // force a card (zone = card index): only on your own turn, before rolling
            if (currentSeat.Value == seat && phase.Value == PhaseWaitRoll)
                StartCoroutine(DevForceCardRoutine(seat, zone));
            else
                NotifyToRpc("[TEST] Card not played: it must be YOUR turn and you must not have rolled yet.", RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
        }
#endif
    }

    private IEnumerator DevForceCardRoutine(int seat, int cardIndex)
    {
        CardData card = CardDeckManager.Instance != null ? CardDeckManager.Instance.GetCardByIndex(cardIndex) : null;
        if (card == null) yield break;

        phase.Value = PhaseBetween;   // blocks rolling while the card plays
        string name = GetSeatName(seat);
        FeedRpc(4, name, card.title, "", 0, 0);
        NotifyAllRpc($"[TEST] {name} drew: {card.title}");
        BotCardShownRpc((int)card.deck, card.title ?? "", seat);

        List<int> types = new List<int>();
        List<int> values = new List<int>();
        List<int> values2 = new List<int>();
        List<string> keys = new List<string>();
        if (card.effects != null)
            foreach (var eff in card.effects)
            {
                if (eff == null) continue;
                types.Add((int)eff.type); values.Add(eff.value); values2.Add(eff.value2); keys.Add(eff.customKey ?? "");
            }

        Debug.Log($"[DevCard] Playing '{card.title}' for seat {seat}: {types.Count} effect(s): " + string.Join(", ", types.ConvertAll(t => ((CardEffectType)t).ToString())));
        if (types.Count == 0) NotifyAllRpc($"[TEST] The card '{card.title}' has NO effects set (open the card asset and check the Effects list).");

        yield return new WaitForSeconds(2.8f);
        yield return ServerApplyCard(seat, card.title, types.ToArray(), values.ToArray(), values2.ToArray(), keys.ToArray(), card.vfxKey ?? "");

        // give the turn back so you can roll normally (a test card may have moved you)
        if (!gameEnded.Value && currentSeat.Value == seat && !IsBankrupt(seat) && phase.Value != PhaseGameOver)
            phase.Value = PhaseWaitRoll;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SurrenderRpc(RpcParams rpcParams = default)
    {
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        if (seat < 0 || gameEnded.Value) return;
        ServerEliminate(seat, $"{GetSeatName(seat)} surrendered.");
    }

    // =================================================================
    //  RPCs : server -> clients
    // =================================================================
    [Rpc(SendTo.Everyone)]
    private void RollStartedRpc(int seat)
    {
        OnRollStarted?.Invoke(seat);
    }

    [Rpc(SendTo.Everyone)]
    private void RollAnimationRpc(int seat, int d1, int d2, int seed)
    {
        OnRollAnimation?.Invoke(seat, d1, d2, seed);
    }

    [Rpc(SendTo.Everyone)]
    private void DiceRolledRpc(int seat, int d1, int d2)
    {
        OnDiceRolled?.Invoke(seat, d1, d2);
    }

    [Rpc(SendTo.Everyone)]
    private void MoveAnimRpc(int seat, int steps)
    {
        PlayerController pc = GetPlayer(seat);
        if (pc != null) pc.PlayAnimatedMove(steps);
        OnMoveStarted?.Invoke(seat, steps);
    }

    [Rpc(SendTo.Everyone)]
    private void TeleportAnimRpc(int seat, int idx)
    {
        PlayerController pc = GetPlayer(seat);
        if (pc != null) pc.SnapToTile(idx);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void ShowPromptRpc(string title, string body, bool hasConfirm, int boardIndex, RpcParams rpcParams = default)
    {
        StartCoroutine(ClientShowPrompt(title, body, hasConfirm, boardIndex));
    }

    private IEnumerator ClientShowPrompt(string title, string body, bool hasConfirm, int boardIndex)
    {
        PlayerController pc = PlayerController.Local;
        float t = 0f;
        while (pc != null && pc.IsMoving && t < 10f) { t += Time.deltaTime; yield return null; }

        if (GameUIManager.Instance == null)
        {
            PromptChoiceRpc(0);
            yield break;
        }

        TileData zoneTile = null;
        if (boardIndex >= 0)
            foreach (TileData td in TileData.All) if (td != null && td.boardIndex == boardIndex) { zoneTile = td; break; }

        GameUIManager.Instance.ShowEventCard(title, body, hasConfirm, true,
            onConfirm: () => PromptChoiceRpc(1),
            onCancel: () => PromptChoiceRpc(0),
            zoneTile: zoneTile);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void HidePromptRpc(RpcParams rpcParams = default)
    {
        if (GameUIManager.Instance != null) GameUIManager.Instance.HideEventCard();
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void DrawCardRpc(int deck, RpcParams rpcParams = default)
    {
        StartCoroutine(ClientDrawCard(deck));
    }

    [Header("Card popup")]
    [Tooltip("The card the player drew closes by itself after this many seconds (OK still closes it at once). Then the card effect runs and the turn goes on.")]
    public float drawerCardAutoCloseSeconds = 5f;

    private IEnumerator ClientDrawCard(int deck)
    {
        PlayerController pc = PlayerController.Local;
        float t = 0f;
        while (pc != null && pc.IsMoving && t < 10f) { t += Time.deltaTime; yield return null; }

        if (CardDeckManager.Instance == null || CardEventUI.Instance == null)
        {
            CardResultRpc("", new int[0], new int[0], new int[0], "", "");
            yield break;
        }

        CardData card = CardDeckManager.Instance.Draw((CardDeck)deck);
        if (card == null)
        {
            CardResultRpc("", new int[0], new int[0], new int[0], "", "");
            yield break;
        }

        AnnounceCardRpc((int)card.deck, card.title ?? "");   // everybody else gets to see what was drawn

        CardEventUI.Instance.ShowCard(card, () =>
        {
            List<int> types = new List<int>();
            List<int> values = new List<int>();
            List<int> values2 = new List<int>();
            List<string> keys = new List<string>();
            if (card.effects != null)
            {
                foreach (var eff in card.effects)
                {
                    if (eff == null) continue;
                    types.Add((int)eff.type);
                    values.Add(eff.value);
                    values2.Add(eff.value2);
                    keys.Add(eff.customKey ?? "");
                }
            }
            CardResultRpc(card.title ?? "Card", types.ToArray(), values.ToArray(), values2.ToArray(), string.Join("|", keys), card.vfxKey ?? "");
        }, drawerCardAutoCloseSeconds);
    }

    /// <summary>A human drew a card: tell the server, which shows the same card to every OTHER player.</summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void AnnounceCardRpc(int deck, string title, RpcParams rpcParams = default)
    {
        if (!cardOpen) return;
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        if (seat < 0 || seat != cardSeat) return;
        NotifyAllRpc($"{GetSeatName(seat)} drew: {title}");
        SpectateCardRpc(deck, title, seat);
    }

    /// <summary>Everyone except the drawer sees the card pop up (auto closes).</summary>
    [Rpc(SendTo.Everyone)]
    private void SpectateCardRpc(int deck, string title, int drawerSeat)
    {
        if (LocalSeat == drawerSeat) return;
        if (CardEventUI.Instance == null || CardDeckManager.Instance == null) return;
        CardData card = CardDeckManager.Instance.FindCard((CardDeck)deck, title);
        if (card == null) { Debug.LogWarning($"[Card] Spectate: card '{title}' not found in this client's deck lists (deck {deck})."); return; }
        CardEventUI.Instance.ShowCard(card, () => { }, 4f, false);
    }

    [Rpc(SendTo.Everyone)]
    private void FeedRpc(int kind, string a, string b, string c, int n1, int n2)
    {
        switch (kind)
        {
            case 1: BottomRightEventLogUI.LogBuyProperty(a, b, n1); break;
            case 2: BottomRightEventLogUI.LogUpgradeProperty(a, b, n1, n2); break;
            case 3: BottomRightEventLogUI.LogPayment(a, b, n1, c);  break;
            case 4: BottomRightEventLogUI.LogEvent(a, b); break;
            default: BottomRightEventLogUI.Log(a, EventFeedCategory.General); break;
        }
    }



    [Rpc(SendTo.Everyone)]
    private void NotifyAllRpc(string msg)
    {
        if (GameUIManager.Instance != null) GameUIManager.Instance.ShowNotification(msg);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void NotifyToRpc(string msg, RpcParams rpcParams = default)
    {
        if (GameUIManager.Instance != null) GameUIManager.Instance.ShowNotification(msg);
    }

    private void NotifyTo(int seat, string msg)
    {
        if (IsBot(seat) || !ClientConnected(seat)) return;
        NotifyToRpc(msg, RpcTarget.Single(ClientIdOfSeat(seat), RpcTargetUse.Temp));
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void TradeResultRpc(string msg, bool ok, RpcParams rpcParams = default)
    {
        OnTradeResult?.Invoke(msg, ok);
        if (TradeManager.Instance != null) TradeManager.Instance.NotifyTradeStatus(msg, ok);
    }

    /// <summary>Particle effect for a card event. mode 0 = everybody, mode 1 = everybody except 'seat'.</summary>
    [Rpc(SendTo.Everyone)]
    private void PlayVfxRpc(string key, int tileIndex, int seat, int mode)
    {
        if (mode == 1 && LocalSeat == seat) return;
        CardVfxManager.Play(key, tileIndex, seat);
    }

    /// <summary>Server -> everybody: the same random weather (rain / thunderstorm / snow) starts on every screen.</summary>
    public void ServerBroadcastWeather(int kind, float seconds, float intensity, float darkness)
    {
        if (!IsServer || !IsSpawned) return;
        WeatherRpc(kind, seconds, intensity, darkness);
    }

    [Rpc(SendTo.Everyone)]
    private void WeatherRpc(int kind, float seconds, float intensity, float darkness)
    {
        CardVfxManager cvm = FindAnyObjectByType<CardVfxManager>();
        WeatherFx.Play((WeatherKind)kind, seconds, intensity, darkness, true, cvm != null ? cvm.thunderClip : null);
    }

    /// <summary>Server -> guests: the sun's rotation, so everybody has the same time of day.</summary>
    public void ServerSyncDay(Quaternion sunRotation)
    {
        if (!IsServer || !IsSpawned) return;
        DaySyncRpc(sunRotation);
    }

    [Rpc(SendTo.NotServer)]
    private void DaySyncRpc(Quaternion sunRotation)
    {
        DayNightCycle dn = FindAnyObjectByType<DayNightCycle>();
        if (dn != null) dn.SyncTo(sunRotation);   // glide to the host's time (a jump made the light flash)
    }

    /// <summary>Smog: every player except the one who drew the card loses sight of the board for a few turns.</summary>
    [Rpc(SendTo.Everyone)]
    private void FogRpc(int drawerSeat, int turns)
    {
        int me = LocalSeat;
        if (me < 0 || me == drawerSeat) return;
        fogUntilTurn = turnCounter.Value + Mathf.Max(1, turns);
    }

    /// <summary>A bot (or offline player) drew a card: every human client plays the same card animation, then it closes by itself.</summary>
    [Rpc(SendTo.Everyone)]
    private void BotCardShownRpc(int deck, string title, int drawerSeat)
    {
        if (CardEventUI.Instance == null || CardDeckManager.Instance == null) return;
        CardData card = CardDeckManager.Instance.FindCard((CardDeck)deck, title);
        if (card == null) { Debug.LogWarning($"[Card] Bot card '{title}' not found in this client's deck lists (deck {deck})."); return; }
        // empty callback: closing this view must not touch the turn flow. Roll button is left alone.
        CardEventUI.Instance.ShowCard(card, () => { }, 2.4f, false);
    }

    [Rpc(SendTo.Everyone)]
    private void TradeCompletedRpc(string msg)
    {
        ApplyAllTiles();
        uiDirty = true;
        if (TradeManager.Instance != null) TradeManager.Instance.RaiseTradeCompletedFromNetwork(msg);
    }

    [Rpc(SendTo.Everyone)]
    private void EliminatedRpc(int seat, string reason)
    {
        OnSeatEliminated?.Invoke(seat, reason);
    }

    [Rpc(SendTo.Everyone)]
    private void GameFinishedRpc(int winner, string reason)
    {
        OnGameFinished?.Invoke(winner, reason);
    }
}