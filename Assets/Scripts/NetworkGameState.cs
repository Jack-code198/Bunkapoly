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
    public FixedString64Bytes name;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref seat);
        s.SerializeValue(ref clientId);
        s.SerializeValue(ref isBot);
        s.SerializeValue(ref modelIndex);
        s.SerializeValue(ref name);
    }

    public bool Equals(SeatInfo o) =>
        seat == o.seat && clientId == o.clientId && isBot == o.isBot && modelIndex == o.modelIndex && name.Equals(o.name);
}

public struct SeatDyn : INetworkSerializable, IEquatable<SeatDyn>
{
    public int ip;
    public int tileIndex;
    public int jailCards;
    public bool bankrupt;
    public bool skipNext;

    public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
    {
        s.SerializeValue(ref ip);
        s.SerializeValue(ref tileIndex);
        s.SerializeValue(ref jailCards);
        s.SerializeValue(ref bankrupt);
        s.SerializeValue(ref skipNext);
    }

    public bool Equals(SeatDyn o) =>
        ip == o.ip && tileIndex == o.tileIndex && jailCards == o.jailCards && bankrupt == o.bankrupt && skipNext == o.skipNext;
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
    public static event Action<int, int> OnMoveStarted;          // seat, steps
    public static event Action OnOffersChanged;
    public static event Action<int, string> OnSeatEliminated;    // seat, reason
    public static event Action<int, string> OnGameFinished;      // winnerSeat (-1 = none), reason
    public static event Action<string, bool> OnTradeResult;      // message, success

    [Header("Server Timeouts (seconds)")]
    public float promptTimeout = 45f;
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

    private bool promptOpen;
    private int promptSeat = -1;
    private int promptChoice;

    private bool cardOpen;
    private int cardSeat = -1;
    private string cardTitle = "";
    private int[] cardTypes = new int[0];
    private int[] cardValues = new int[0];
    private string cardKeys = "";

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

        if (IsServer)
        {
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

        if (IsServer && NetworkManager != null)
        {
            NetworkManager.OnClientDisconnectCallback -= OnClientGone;
            if (NetworkManager.SceneManager != null)
                NetworkManager.SceneManager.OnLoadEventCompleted -= OnSceneLoadCompleted;
        }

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
    public Color GetSeatColor(int seat) => NetworkPlayerState.SeatColors[Mathf.Abs(seat) % NetworkPlayerState.SeatColors.Length];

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

    public void RequestPropose(int toSeat, int giveIP, int askIP, List<TileData> giveTiles, List<TileData> askTiles, int replaceOfferId = 0)
    {
        ProposeTradeRpc(toSeat, giveIP, askIP, MaskOf(giveTiles), MaskOf(askTiles), replaceOfferId);
    }

    public void RequestAcceptOffer(int offerId) => AcceptTradeRpc(offerId);
    public void RequestCancelOffer(int offerId) => CancelTradeRpc(offerId);

    public static void LeaveMatchToMenu(string menuSceneName)
    {
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();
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
        PlayerController[] all = FindObjectsByType<PlayerController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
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

            SeatDyn d = seatDyn[s];
            pc.currentIP = d.ip;
            pc.isBankrupt = d.bankrupt;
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
        tilesRegistered = true;
        if (boardLength > 64) Debug.LogError("[NetworkGameState] Board has more than 64 tiles; trade bit masks only support 64.");
        return true;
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
        ServerBeginTurn(0);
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

        int botCount = Mathf.Clamp(MatchSessionData.BotCount, 0, 3);
        int total = Mathf.Clamp(humans.Count + botCount, 1, MaxSeats);
        botCount = total - humans.Count;

        RoomPlayerState[] rooms = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
        HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        seats.Clear();
        seatDyn.Clear();

        int startIP = Mathf.Max(100, MatchSessionData.StartingIP);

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
            if (string.IsNullOrWhiteSpace(n)) n = $"Player {i + 1}";
            n = MakeUnique(n.Trim(), used);

            seats.Add(new SeatInfo { seat = i, clientId = cid, isBot = false, modelIndex = model, name = NetText.ToFS64(n) });
            seatDyn.Add(new SeatDyn { ip = startIP, tileIndex = 0 });
        }

        for (int b = 0; b < botCount; b++)
        {
            int seat = humans.Count + b;
            string n = MakeUnique($"Bot {b + 1}", used);
            seats.Add(new SeatInfo { seat = seat, clientId = ulong.MaxValue, isBot = true, modelIndex = 0, name = NetText.ToFS64(n) });
            seatDyn.Add(new SeatDyn { ip = startIP, tileIndex = 0 });
        }

        NetworkPlayerState[] states = FindObjectsByType<NetworkPlayerState>(FindObjectsSortMode.None);
        foreach (NetworkPlayerState st in states)
        {
            if (st == null || !st.IsSpawned) continue;
            int seat = SeatOfClient(st.OwnerClientId);
            if (seat >= 0) st.ServerAssignSeat(seat);
        }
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
        if (seat >= 0 && !IsBankrupt(seat)) ServerEliminate(seat, $"{GetSeatName(seat)} disconnected.");
    }

    // =================================================================
    //  SERVER : state mutators
    // =================================================================
    private void ServerSetDyn(int seat, Func<SeatDyn, SeatDyn> mutate)
    {
        if (seat < 0 || seat >= seatDyn.Count) return;
        seatDyn[seat] = mutate(seatDyn[seat]);
    }

    public void ServerAddIP(int seat, int delta)
    {
        if (!IsServer) return;
        ServerSetDyn(seat, d => { d.ip += delta; return d; });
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

    public void ServerCheckStatus()
    {
        if (!IsServer || gameEnded.Value || seats.Count == 0) return;

        for (int s = 0; s < seatDyn.Count; s++)
        {
            if (!seatDyn[s].bankrupt && seatDyn[s].ip <= 0)
            {
                ServerEliminate(s, "Bankrupt (0 IP)");
                if (gameEnded.Value) return;
            }
        }

        int winIP = PlayerActionsAndTabUI.Instance != null ? PlayerActionsAndTabUI.Instance.targetWinIP : 4000;
        int winZones = PlayerActionsAndTabUI.Instance != null ? PlayerActionsAndTabUI.Instance.targetWinDistricts : 2;
        int winLv3 = PlayerActionsAndTabUI.Instance != null ? PlayerActionsAndTabUI.Instance.targetWinMaxLevelBuildings : 4;

        for (int s = 0; s < seatDyn.Count; s++)
        {
            if (seatDyn[s].bankrupt) continue;

            List<string> reasons = new List<string>();
            if (seatDyn[s].ip >= winIP) reasons.Add($"Reached {seatDyn[s].ip:N0} IP (Goal: {winIP:N0})");
            int zones = CountCompletedZones(s);
            if (zones >= winZones) reasons.Add($"Full Zones {zones}/{winZones}");
            int lv3 = CountLevel3(s);
            if (lv3 >= winLv3) reasons.Add($"Lv.3 Buildings {lv3}/{winLv3}");

            if (reasons.Count > 0)
            {
                ServerFinish(s, string.Join(" | ", reasons));
                return;
            }
        }
    }

    private void ServerEliminate(int seat, string reason)
    {
        if (!IsServer || seat < 0 || seat >= seatDyn.Count || seatDyn[seat].bankrupt) return;

        ServerSetDyn(seat, d => { d.bankrupt = true; d.ip = 0; d.skipNext = false; return d; });

        for (int i = 0; i < tileDyn.Count; i++)
            if (tileDyn[i].ownerSeat == seat) ServerSetTile(tileDyn[i].boardIndex, -1, 0);

        PruneOffers();
        FeedRpc(0, $"{GetSeatName(seat)} eliminated: {reason}", "", "", 0, 0);
        EliminatedRpc(seat, reason);

        if (promptOpen && promptSeat == seat) promptOpen = false;
        if (cardOpen && cardSeat == seat) cardOpen = false;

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
            StartCoroutine(DelayedBeginTurn(seat + 1, 1.0f, turnToken));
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
    private int NextAliveSeat(int from)
    {
        int n = seats.Count;
        if (n == 0) return -1;
        for (int i = 0; i < n; i++)
        {
            int s = ((from + i) % n + n) % n;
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

        int seat = NextAliveSeat(from);
        if (seat < 0) { ServerFinish(-1, "No players left"); return; }

        turnToken++;
        int token = turnToken;

        currentSeat.Value = seat;
        turnCounter.Value = turnCounter.Value + 1;

        if (seatDyn[seat].skipNext)
        {
            ServerSetSkip(seat, false);
            phase.Value = PhaseBetween;
            NotifyAllRpc($"{GetSeatName(seat)} skips a turn.");
            StartCoroutine(DelayedBeginTurn(seat + 1, 1.5f, token));
            return;
        }

        phase.Value = PhaseWaitRoll;

        if (seats[seat].isBot) StartTurnRoutine(BotRollRoutine(seat, token));
        else watchdogRoutine = StartCoroutine(RollWatchdog(seat, token));
    }

    private void ServerEndTurnNow()
    {
        if (!IsServer || gameEnded.Value) return;

        int seat = currentSeat.Value;
        if (seat >= 0 && IsBot(seat) && !IsBankrupt(seat)) ServerBotTrade(seat);

        phase.Value = PhaseBetween;
        turnToken++;
        StopTurnRoutines();
        StartCoroutine(DelayedBeginTurn(seat + 1, 0.5f, turnToken));
    }

    private IEnumerator BotRollRoutine(int seat, int token)
    {
        yield return new WaitForSeconds(1.5f);
        if (token != turnToken || phase.Value != PhaseWaitRoll) yield break;
        ServerHandleRoll(seat, UnityEngine.Random.Range(1, 7), UnityEngine.Random.Range(1, 7));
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

        phase.Value = PhaseMoving;
        DiceRolledRpc(seat, d1, d2);
        StartTurnRoutine(MoveAndResolveRoutine(seat, d1 + d2, turnToken));
    }

    private IEnumerator MoveAndResolveRoutine(int seat, int steps, int token)
    {
        yield return new WaitForSeconds(1.6f); // dice result display time on every client
        yield return ServerMove(seat, steps);
        yield return ServerResolveLanding(seat);

        if (token == turnToken && !gameEnded.Value)
        {
            ServerCheckStatus();
            if (token == turnToken && !gameEnded.Value) ServerEndTurnNow();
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
                    string title = string.IsNullOrEmpty(tile.tileName) ? "Board Event" : tile.tileName;
                    FeedRpc(4, GetSeatName(seat), title, "", 0, 0);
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
                yield return ServerPrompt(seat, tile.tileName, $"Cultural Building\nPurchase Cost: {cost} IP", true);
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
                yield return ServerPrompt(seat, tile.tileName, $"Owned by {GetSeatName(owner)}\nPay Rent: {rent} IP", false);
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
                    yield return ServerPrompt(seat, tile.tileName, body, true);
                    if (promptChoice == 1 && !ServerDoBuild(seat, tile))
                        NotifyTo(seat, "Not enough IP to build.");
                }
            }
            else if (!full)
            {
                yield return ServerPrompt(seat, tile.tileName,
                    $"Your Property ({tile.GetZoneKey()})\nOwn the full district to unlock building & upgrades.", false);
            }
            else
            {
                yield return ServerPrompt(seat, tile.tileName, "Max building level (Lv.3) reached.", false);
            }
        }
    }

    private IEnumerator LandCorner(int seat, TileData tile, bool bot)
    {
        string title = string.IsNullOrEmpty(tile.tileName) ? "CORNER EVENT" : tile.tileName;
        string name = GetSeatName(seat);
        FeedRpc(4, name, title, "", 0, 0);

        switch (tile.cornerType)
        {
            case CornerSpecialType.Start:
                yield return ServerPrompt(seat, title, "Starting point of the heritage board.", false);
                break;

            case CornerSpecialType.HeritageInspection:
                ServerAddIP(seat, -tile.inspectionPenaltyIP);
                ServerSetSkip(seat, true);
                FeedRpc(3, name, "Heritage Inspection", title, tile.inspectionPenaltyIP, 0);
                FeedRpc(0, $"{name} will skip the next turn due to {title}", "", "", 0, 0);
                yield return ServerPrompt(seat, title, $"Evaluation / Fine Zone\n-{tile.inspectionPenaltyIP} IP\nSkip next turn!", false);
                break;

            case CornerSpecialType.HeritageCourier:
                yield return LandCard(seat, tile.boardIndex, bot);
                break;

            case CornerSpecialType.ExpeditionRetreat:
                ServerAddIP(seat, tile.retreatRewardIP);
                FeedRpc(0, $"{name} gained +{tile.retreatRewardIP} IP at {title}", "", "", 0, 0);
                yield return ServerPrompt(seat, title, $"Study & Rest Zone\n+{tile.retreatRewardIP} IP", false);
                break;

            default:
                yield return ServerPrompt(seat, title, "Corner Event triggered!", false);
                break;
        }
    }

    private int ComputeRent(TileData tile, int ownerSeat, int level)
    {
        float mult = 1f;
        if (level == 1) mult = 1.5f;
        else if (level == 2) mult = 3f;
        else if (level >= 3) mult = 6f;
        if (ZoneCompletedBySeat(ownerSeat, tile)) mult *= 1.5f;
        return Mathf.RoundToInt(tile.baseRent * mult);
    }

    private bool ServerDoBuy(int seat, TileData tile)
    {
        if (tile == null || OwnerSeatOf(tile.boardIndex) >= 0) return false;
        int cost = tile.purchaseCost > 0 ? tile.purchaseCost : 200;
        if (GetIP(seat) < cost) return false;

        ServerAddIP(seat, -cost);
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

        ServerAddIP(seat, -cost);
        ServerSetTile(tile.boardIndex, seat, level + 1);
        FeedRpc(2, GetSeatName(seat), tile.tileName, "", level + 1, cost);
        ServerCheckStatus();
        return true;
    }

    // ---- prompt (human decision) ----
    private IEnumerator ServerPrompt(int seat, string title, string body, bool hasConfirm)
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
        ShowPromptRpc(title, body, hasConfirm, RpcTarget.Single(cid, RpcTargetUse.Temp));

        float t = 0f;
        while (promptOpen && t < promptTimeout) { t += Time.deltaTime; yield return null; }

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
    private IEnumerator LandCard(int seat, int tileBoardIndex, bool bot)
    {
        CardDeck deck = ((tileBoardIndex / 10) % 2 == 0) ? CardDeck.Chance : CardDeck.Community;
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

            List<int> types = new List<int>();
            List<int> values = new List<int>();
            List<string> keys = new List<string>();
            if (card.effects != null)
            {
                foreach (var eff in card.effects)
                {
                    if (eff == null) continue;
                    types.Add((int)eff.type);
                    values.Add(eff.value);
                    keys.Add(eff.customKey ?? "");
                }
            }

            yield return new WaitForSeconds(1.5f);
            yield return ServerApplyCard(seat, card.title, types.ToArray(), values.ToArray(), keys.ToArray());
            yield break;
        }

        // Human: their own client draws + shows the card, then reports the effects back.
        cardOpen = true;
        cardSeat = seat;
        cardTitle = "";
        cardTypes = new int[0];
        cardValues = new int[0];
        cardKeys = "";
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
        yield return ServerApplyCard(seat, cardTitle, cardTypes, cardValues, keyArr);
    }

    private IEnumerator ServerApplyCard(int seat, string title, int[] types, int[] values, string[] keys)
    {
        string name = GetSeatName(seat);
        bool willMove = false, useTarget = false, jail = false;
        int moveSteps = 0, moveTarget = -1;

        for (int i = 0; i < types.Length; i++)
        {
            int val = i < values.Length ? values[i] : 0;
            switch ((CardEffectType)types[i])
            {
                case CardEffectType.Money:
                    ServerAddIP(seat, val);
                    if (val < 0) FeedRpc(3, name, "Card Penalty", title, Mathf.Abs(val), 0);
                    break;

                case CardEffectType.MoveSteps:
                    willMove = true; moveSteps = val; break;

                case CardEffectType.MoveToTile:
                    willMove = true; useTarget = true; moveTarget = val; break;

                case CardEffectType.GoToJail:
                    willMove = true; useTarget = true; moveTarget = 10; jail = true; break;

                case CardEffectType.GetOutOfJail:
                    ServerSetDyn(seat, d => { d.jailCards++; return d; }); break;

                case CardEffectType.SkipTurn:
                    ServerSetSkip(seat, true); break;

                case CardEffectType.CollectFromEachPlayer:
                    for (int s = 0; s < seatDyn.Count; s++)
                    {
                        if (s == seat || seatDyn[s].bankrupt) continue;
                        ServerSetDyn(s, d => { d.ip = Mathf.Max(0, d.ip - val); return d; });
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
                if (seatDyn[seat].jailCards > 0) ServerSetDyn(seat, d => { d.jailCards--; return d; });
                else ServerSetSkip(seat, true);
                ServerTeleport(seat, moveTarget);
                yield return new WaitForSeconds(0.3f);
                yield return ServerResolveLanding(seat);
            }
            else
            {
                int cur = seatDyn[seat].tileIndex;
                int steps = boardLength > 0 ? (moveTarget - cur + boardLength) % boardLength : 0;
                if (steps != 0)
                {
                    yield return ServerMove(seat, steps);
                    yield return ServerResolveLanding(seat);
                }
            }
        }
        else if (moveSteps != 0)
        {
            yield return ServerMove(seat, moveSteps);
            yield return ServerResolveLanding(seat);
        }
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

        if (giveIP > 0) { ServerAddIP(from, -giveIP); ServerAddIP(to, giveIP); }
        if (askIP > 0) { ServerAddIP(to, -askIP); ServerAddIP(from, askIP); }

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
            int offered = giveIP + PopCount(giveMask) * 150;
            int asked = askIP + PopCount(askMask) * 150;

            if (asked > 0 && offered < asked)
            {
                AddOffer(toSeat, from, askIP, giveIP, askMask, giveMask);
                TradeResultRpc($"{GetSeatName(toSeat)} wants to review/counter this offer. (Saved to Trades)", false,
                    RpcTarget.Single(senderId, RpcTargetUse.Temp));
            }
            else
            {
                bool ok = ServerExecuteTrade(from, toSeat, giveIP, askIP, giveMask, askMask, out string msg);
                TradeResultRpc(msg, ok, RpcTarget.Single(senderId, RpcTargetUse.Temp));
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

    private void ServerBotTrade(int bot)
    {
        if (offers.Count >= botTradeOfferCap) return;

        List<int> targets = new List<int>();
        for (int s = 0; s < seats.Count; s++)
        {
            if (s == bot || seats[s].isBot || seatDyn[s].bankrupt) continue;
            bool dup = false;
            for (int i = 0; i < offers.Count; i++)
                if (offers[i].fromSeat == bot && offers[i].toSeat == s) { dup = true; break; }
            if (dup) continue;

            for (int i = 0; i < tileDyn.Count; i++)
                if (tileDyn[i].ownerSeat == s) { targets.Add(s); break; }
        }
        if (targets.Count == 0) return;

        int target = targets[UnityEngine.Random.Range(0, targets.Count)];

        List<int> targetTiles = new List<int>();
        List<int> botTiles = new List<int>();
        for (int i = 0; i < tileDyn.Count; i++)
        {
            if (tileDyn[i].ownerSeat == target) targetTiles.Add(tileDyn[i].boardIndex);
            else if (tileDyn[i].ownerSeat == bot) botTiles.Add(tileDyn[i].boardIndex);
        }

        int wanted = targetTiles[UnityEngine.Random.Range(0, targetTiles.Count)];
        ulong giveMask = 0;
        if (botTiles.Count > 0 && UnityEngine.Random.value < 0.35f)
            giveMask |= 1UL << botTiles[UnityEngine.Random.Range(0, botTiles.Count)];

        int offerIP = Mathf.Min(GetIP(bot) / 4, 150);
        AddOffer(bot, target, offerIP, 0, giveMask, 1UL << wanted);

        TileData wt = TileAt(wanted);
        NotifyTo(target, $"{GetSeatName(bot)} sent you a trade offer for {(wt != null ? wt.tileName : "a property")}.");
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
        RollStartedRpc(seat);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitRollRpc(int d1, int d2, RpcParams rpcParams = default)
    {
        int seat = SeatOfClient(rpcParams.Receive.SenderClientId);
        if (seat < 0 || seat != currentSeat.Value) return;
        ServerHandleRoll(seat, Mathf.Clamp(d1, 1, 6), Mathf.Clamp(d2, 1, 6));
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
    public void CardResultRpc(string title, int[] types, int[] values, string keys, RpcParams rpcParams = default)
    {
        if (!cardOpen) return;
        if (SeatOfClient(rpcParams.Receive.SenderClientId) != cardSeat) return;

        cardTitle = title ?? "";
        cardTypes = types ?? new int[0];
        cardValues = values ?? new int[0];
        cardKeys = keys ?? "";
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

    /// <summary>
    /// DEV / TEST ONLY (Editor and Development Builds). mode 0 = give one zone, 1 = give all tiles,
    /// 2 = add IP, 3 = raise IP to at least `amount`. Applies to the sender's seat.
    /// </summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void DevCommandRpc(int mode, int zone, int amount, RpcParams rpcParams = default)
    {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
        else if (mode == 3) ServerSetDyn(seat, d => { if (d.ip < amount) d.ip = amount; return d; });
#endif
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
    private void ShowPromptRpc(string title, string body, bool hasConfirm, RpcParams rpcParams = default)
    {
        StartCoroutine(ClientShowPrompt(title, body, hasConfirm));
    }

    private IEnumerator ClientShowPrompt(string title, string body, bool hasConfirm)
    {
        PlayerController pc = PlayerController.Local;
        float t = 0f;
        while (pc != null && pc.IsMoving && t < 10f) { t += Time.deltaTime; yield return null; }

        if (GameUIManager.Instance == null)
        {
            PromptChoiceRpc(0);
            yield break;
        }

        GameUIManager.Instance.ShowEventCard(title, body, hasConfirm, true,
            onConfirm: () => PromptChoiceRpc(1),
            onCancel: () => PromptChoiceRpc(0));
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

    private IEnumerator ClientDrawCard(int deck)
    {
        PlayerController pc = PlayerController.Local;
        float t = 0f;
        while (pc != null && pc.IsMoving && t < 10f) { t += Time.deltaTime; yield return null; }

        if (CardDeckManager.Instance == null || CardEventUI.Instance == null)
        {
            CardResultRpc("", new int[0], new int[0], "");
            yield break;
        }

        CardData card = CardDeckManager.Instance.Draw((CardDeck)deck);
        if (card == null)
        {
            CardResultRpc("", new int[0], new int[0], "");
            yield break;
        }

        CardEventUI.Instance.ShowCard(card, () =>
        {
            List<int> types = new List<int>();
            List<int> values = new List<int>();
            List<string> keys = new List<string>();
            if (card.effects != null)
            {
                foreach (var eff in card.effects)
                {
                    if (eff == null) continue;
                    types.Add((int)eff.type);
                    values.Add(eff.value);
                    keys.Add(eff.customKey ?? "");
                }
            }
            CardResultRpc(card.title ?? "Card", types.ToArray(), values.ToArray(), string.Join("|", keys));
        });
    }

    [Rpc(SendTo.Everyone)]
    private void FeedRpc(int kind, string a, string b, string c, int n1, int n2)
    {
        switch (kind)
        {
            case 1: BottomRightEventLogUI.LogBuyProperty(a, b, n1); break;
            case 2: BottomRightEventLogUI.LogUpgradeProperty(a, b, n1, n2); break;
            case 3: BottomRightEventLogUI.LogPayment(a, b, n1, c); break;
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

    [Rpc(SendTo.Everyone)]
    private void TradeCompletedRpc(string msg)
    {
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