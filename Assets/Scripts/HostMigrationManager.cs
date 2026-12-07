using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Persistent helper (created automatically, nothing to attach).
///  - keeps the room's Lobby alive during a match and lets every human be a Lobby member
///  - when the host leaves in the middle of a match, the remaining humans elect a new host (lowest seat first),
///    the new host starts a fresh Relay session from the last replicated game state, and everybody reconnects.
/// If anything goes wrong, players simply return to the menu with a message.
/// Needs the room's Lobby (always created now). Works for a host that leaves normally (Back / quit); a hard crash
/// is best effort only, because the Lobby of a dead host expires after about 30 seconds.
/// </summary>
public class HostMigrationManager : MonoBehaviour
{
    public static HostMigrationManager Instance { get; private set; }
    public static bool Migrating { get; private set; }
    public static bool IsMigrationSession { get; private set; }
    public static int Generation { get; private set; }

    private static readonly Dictionary<ulong, string> clientNames = new Dictionary<ulong, string>();

    private string lobbyId = "";
    private bool iAmLobbyHost;
    private Coroutine heartbeat;
    private string pendingJoinLobbyId = "";
    private NetworkManager hookedNm;
    private string overlayText = "";

    public static HostMigrationManager Ensure()
    {
        if (Instance != null) return Instance;
        GameObject go = new GameObject("HostMigrationManager");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<HostMigrationManager>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void OnApplicationQuit()
    {
        // Leaving the game window counts as a normal exit.
        NotifyLeavingMatch();
    }

    /// <summary>Waits for a task but never longer than `seconds` (network calls can hang).</summary>
    private static IEnumerator WaitTask(Task t, float seconds)
    {
        float start = Time.unscaledTime;
        while (!t.IsCompleted && Time.unscaledTime - start < seconds) yield return null;
    }

    private static bool Ok(Task t) => t != null && t.IsCompleted && !t.IsFaulted && !t.IsCanceled;

    private float overlayHideAt = -1f;

    private void Update()
    {
        // Safety net: the message never stays on screen once nothing is migrating any more.
        if (!Migrating && !string.IsNullOrEmpty(overlayText))
        {
            if (overlayHideAt < 0f) overlayHideAt = Time.unscaledTime + 2.5f;
            if (Time.unscaledTime >= overlayHideAt) { overlayText = ""; overlayHideAt = -1f; }
        }
        else overlayHideAt = -1f;
    }

    public string CurrentLobbyId => lobbyId ?? "";

    /// <summary>A guest that has not found the room lobby by itself joins it with the id the host sent through the game state.</summary>
    public void EnsureMembership(string id)
    {
        if (string.IsNullOrEmpty(id) || iAmLobbyHost || !string.IsNullOrEmpty(lobbyId) || Migrating) return;
        Debug.Log("[HostMigration] Got the room lobby id from the host; joining the lobby.");
        _ = JoinLobbyAsync(id);
    }

    public static string NameOfClient(ulong id) => clientNames.TryGetValue(id, out string n) ? n : "";

    // ------------------------------------------------------------------
    //  Lobby membership (called by HostSettingManager)
    // ------------------------------------------------------------------
    /// <summary>Match is starting: this manager now owns the room's lobby (heartbeat, lock, later removal).</summary>
    public void AdoptHostedLobby(string id)
    {
        if (string.IsNullOrEmpty(id)) return;
        lobbyId = id;
        iAmLobbyHost = true;
        if (heartbeat != null) StopCoroutine(heartbeat);
        heartbeat = StartCoroutine(HeartbeatLoop(id));
        _ = LockLobbyLaterAsync(id, 45);
    }

    /// <summary>Guest: after the host approved me, become a member of the room's lobby too (needed to find a new host later).</summary>
    public void BeginAsClient(string joinLobbyId)
    {
        pendingJoinLobbyId = joinLobbyId ?? "";
        lobbyId = "";
        iAmLobbyHost = false;
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null) return;
        if (hookedNm != null) hookedNm.OnClientConnectedCallback -= OnLocalConnected;
        hookedNm = nm;
        nm.OnClientConnectedCallback += OnLocalConnected;
    }

    private void OnLocalConnected(ulong id)
    {
        NetworkManager nm = hookedNm;
        if (nm == null || id != nm.LocalClientId || nm.IsServer) return;
        if (string.IsNullOrEmpty(pendingJoinLobbyId)) return;
        _ = JoinLobbyAsync(pendingJoinLobbyId);
    }

    private bool joiningLobby;

    private async Task JoinLobbyAsync(string id)
    {
        if (joiningLobby || (!string.IsNullOrEmpty(lobbyId) && lobbyId == id)) return;
        joiningLobby = true;
        try
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    await LobbyService.Instance.JoinLobbyByIdAsync(id);
                    lobbyId = id;
                    iAmLobbyHost = false;
                    Debug.Log("[HostMigration] Joined the room lobby as a member (host migration available).");
                    return;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[HostMigration] Could not join the room lobby (try {attempt + 1}/3): {e.Message}");
                    await Task.Delay(1500);
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[HostMigration] Could not join the room lobby: {e.Message}. Host migration will not be available.");
        }
        finally { joiningLobby = false; }
    }

    private IEnumerator HeartbeatLoop(string id)
    {
        WaitForSecondsRealtime wait = new WaitForSecondsRealtime(12f);
        while (!string.IsNullOrEmpty(id) && id == lobbyId && iAmLobbyHost)
        {
            yield return wait;
            if (id != lobbyId || !iAmLobbyHost) yield break;
            Task t = SafePing(id);
            while (!t.IsCompleted) yield return null;
        }
    }

    private static async Task SafePing(string id)
    {
        try { await LobbyService.Instance.SendHeartbeatPingAsync(id); }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] Heartbeat failed: {e.Message}"); }
    }

    /// <summary>Locks the room lobby a while after the match started, so every guest has time to join it first.</summary>
    private static async Task LockLobbyLaterAsync(string id, int seconds)
    {
        await Task.Delay(seconds * 1000);
        await LockLobbyAsync(id);
    }

    private static async Task LockLobbyAsync(string id)
    {
        try { await LobbyService.Instance.UpdateLobbyAsync(id, new UpdateLobbyOptions { IsLocked = true }); }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] Lock lobby failed: {e.Message}"); }
    }

    /// <summary>Called whenever I leave a running match on purpose (menu / quit).</summary>
    public static void NotifyLeavingMatch()
    {
        if (Instance == null) return;
        Instance.LeaveLobbyNow();
    }

    private void LeaveLobbyNow()
    {
        string id = lobbyId;
        bool wasHost = iAmLobbyHost;
        lobbyId = "";
        iAmLobbyHost = false;
        pendingJoinLobbyId = "";
        if (heartbeat != null) { StopCoroutine(heartbeat); heartbeat = null; }
        if (string.IsNullOrEmpty(id)) return;

        bool othersRemain = false;
        NetworkManager nm = NetworkManager.Singleton;
        if (nm != null && nm.IsServer) othersRemain = nm.ConnectedClientsIds.Count > 1;

        _ = LeaveLobbyAsync(id, wasHost && !othersRemain);
    }

    private static async Task LeaveLobbyAsync(string id, bool delete)
    {
        try
        {
            if (delete) await LobbyService.Instance.DeleteLobbyAsync(id);
            else await LobbyService.Instance.RemovePlayerAsync(id, AuthenticationService.Instance.PlayerId);
        }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] Leaving lobby: {e.Message}"); }
    }

    // ------------------------------------------------------------------
    //  Migration
    // ------------------------------------------------------------------
    public bool CanMigrate(NetworkGameState.MatchSnapshot snap)
    {
        if (Migrating || snap == null || snap.seats == null || snap.gameEnded) return false;
        if (string.IsNullOrEmpty(lobbyId)) return false;
        return CandidateSeats(snap).Count > 0;
    }

    public string WhyNotMigrate(NetworkGameState.MatchSnapshot snap)
    {
        if (Migrating) return "already migrating";
        if (snap == null || snap.seats == null) return "no saved match state yet";
        if (snap.gameEnded) return "the game had ended";
        if (string.IsNullOrEmpty(lobbyId))
            return string.IsNullOrEmpty(pendingJoinLobbyId)
                ? "this player never found the room lobby (join by room code failed to locate it)"
                : "this player could not join the room lobby (see Console: [HostMigration] Could not join)";
        if (CandidateSeats(snap).Count == 0) return "no other human player left";
        return "unknown";
    }

    private static List<int> CandidateSeats(NetworkGameState.MatchSnapshot snap)
    {
        List<int> list = new List<int>();
        for (int s = 0; s < snap.seats.Length; s++)
        {
            SeatInfo si = snap.seats[s];
            if (si.isBot || si.clientId == NetworkManager.ServerClientId) continue;   // bots and the old host
            list.Add(s);
        }
        // Players still in the game first, then by seat order.
        list.Sort((a, b) =>
        {
            int ba = snap.dyn[a].bankrupt ? 1 : 0, bb = snap.dyn[b].bankrupt ? 1 : 0;
            return ba != bb ? ba.CompareTo(bb) : a.CompareTo(b);
        });
        return list;
    }

    public void StartMigration(NetworkGameState.MatchSnapshot snap)
    {
        if (Migrating) return;
        Migrating = true;
        StartCoroutine(MigrationRoutine(snap));
    }

    private IEnumerator MigrationRoutine(NetworkGameState.MatchSnapshot snap)
    {
        NetworkManager nm = NetworkManager.Singleton;
        overlayText = "The host left the game.\nChoosing a new host...";
        Debug.Log("[HostMigration] Host lost. Starting migration.");

        int mySeat = snap.localSeat;
        string myName = (mySeat >= 0 && mySeat < snap.seats.Length) ? snap.seats[mySeat].name.ToString() : MatchSessionData.PlayerName;
        List<int> cands = CandidateSeats(snap);
        int rank = cands.IndexOf(mySeat);
        if (rank < 0) rank = cands.Count;

        if (nm.IsListening) nm.Shutdown();
        while (nm.ShutdownInProgress) yield return null;

        // Fresh copy of the match scene: clean in-scene objects for the new session.
        AsyncOperation op = SceneManager.LoadSceneAsync(snap.sceneName, LoadSceneMode.Single);
        if (op != null) while (!op.isDone) yield return null;
        yield return new WaitForSecondsRealtime(0.5f);

        float start = Time.unscaledTime;
        float hostAt = 1.0f + rank * 12f;
        bool done = false;
        int nextGen = Generation + 1;
        string oldLobby = lobbyId;
        int hostFailures = 0;

        while (!done && Time.unscaledTime - start < 100f)
        {
            // 1) Has somebody else already become the host?
            Task<Lobby> get = SafeGetLobby(oldLobby);
            yield return WaitTask(get, 8f);
            Lobby lob = Ok(get) ? get.Result : null;
            if (lob != null && lob.Players != null)
            {
                foreach (Player p in lob.Players)
                {
                    if (p == null || p.Data == null || !p.Data.TryGetValue("mig", out PlayerDataObject d)) continue;
                    if (!ParseMig(d.Value, out int gen, out string relay, out string newLobby) || gen <= Generation) continue;
                    if (p.Id == AuthenticationService.Instance.PlayerId) continue;

                    overlayText = "A new host was chosen.\nReconnecting...";
                    yield return JoinNewHost(relay, newLobby, gen, myName);
                    if (Migrating == false) { done = true; break; }
                }
                if (done) break;
            }

            // 2) My turn to host?
            if (Time.unscaledTime - start >= hostAt)
            {
                overlayText = "You are the new host.\nRestoring the match...";
                yield return BecomeHost(snap, myName, oldLobby, nextGen);
                if (Migrating == false) { done = true; break; }
                hostFailures++;
                overlayText = $"Could not start the new host (try {hostFailures}/3).\nRetrying...";
                if (hostFailures >= 3) break;
                hostAt = Time.unscaledTime - start + 6f;   // failed: try again a bit later
            }

            yield return new WaitForSecondsRealtime(1.2f);
        }

        if (!done)
        {
            Migrating = false;
            overlayText = "";
            NetworkGameState.PendingMenuMessage = "The host left and no new host could be set up. The match ended.";
            NetworkGameState.ForceLeaveToMenu("MapSelection");
        }
        else
        {
            yield return new WaitForSecondsRealtime(4f);
            overlayText = "";
        }
    }

    private static bool ParseMig(string value, out int gen, out string relay, out string lobby)
    {
        gen = 0; relay = ""; lobby = "";
        if (string.IsNullOrEmpty(value)) return false;
        string[] parts = value.Split('|');
        if (parts.Length < 2 || !int.TryParse(parts[0], out gen)) return false;
        relay = parts[1];
        lobby = parts.Length > 2 ? parts[2] : "";
        return !string.IsNullOrEmpty(relay);
    }

    private static async Task<Lobby> SafeGetLobby(string id)
    {
        try { return await LobbyService.Instance.GetLobbyAsync(id); }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] GetLobby: {e.Message}"); return null; }
    }

    // ---- become the host --------------------------------------------------
    private IEnumerator BecomeHost(NetworkGameState.MatchSnapshot snap, string myName, string oldLobby, int gen)
    {
        NetworkManager nm = NetworkManager.Singleton;
        int humanCount = 0;
        foreach (SeatInfo si in snap.seats) if (!si.isBot) humanCount++;

        Debug.Log("[HostMigration] Becoming host: creating relay allocation...");
        Task<Allocation> allocTask = RelayService.Instance.CreateAllocationAsync(Mathf.Max(1, humanCount));
        yield return WaitTask(allocTask, 15f);
        if (!Ok(allocTask)) { Debug.LogWarning($"[HostMigration] Allocation failed or timed out: {allocTask.Exception?.GetBaseException().Message}"); yield break; }
        Allocation alloc = allocTask.Result;

        Task<string> codeTask = RelayService.Instance.GetJoinCodeAsync(alloc.AllocationId);
        yield return WaitTask(codeTask, 15f);
        if (!Ok(codeTask)) { Debug.LogWarning("[HostMigration] Join code failed."); yield break; }
        string joinCode = codeTask.Result;

        // Never start on top of a session that is still running (e.g. a solo host the scene started by itself).
        if (nm.IsListening) { Debug.LogWarning("[HostMigration] NetworkManager was still running; stopping it first."); nm.Shutdown(); }
        while (nm.ShutdownInProgress) yield return null;

        UnityTransport transport = nm.GetComponent<UnityTransport>();
        if (transport == null) yield break;
        transport.SetRelayServerData(alloc.RelayServer.IpV4, (ushort)alloc.RelayServer.Port, alloc.AllocationIdBytes, alloc.Key, alloc.ConnectionData);

        clientNames.Clear();
        nm.NetworkConfig.ConnectionApproval = true;
        nm.NetworkConfig.ClientConnectionBufferTimeout = 60;
        nm.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(myName);
        nm.ConnectionApprovalCallback = null;
        nm.ConnectionApprovalCallback = MigrationApproval;

        NetworkGameState.PendingRestore = snap;
        IsMigrationSession = true;

        if (!nm.StartHost())
        {
            NetworkGameState.PendingRestore = null;
            IsMigrationSession = false;
            Debug.LogWarning("[HostMigration] StartHost failed.");
            yield break;
        }
        clientNames[nm.LocalClientId] = myName;
        overlayText = "";                                   // the host is up: no more blocking message
        Migrating = false;                                  // the others reconnect on their own now
        Generation = gen;
        Debug.Log("[HostMigration] Host started. Creating the new lobby and announcing it...");

        // New lobby for this session (so the NEXT migration works too), then announce everything in the old lobby.
        string newLobbyId = "";
        Task<Lobby> lobbyTask = SafeCreateLobby(joinCode, Mathf.Max(2, humanCount), gen);
        yield return WaitTask(lobbyTask, 12f);
        if (Ok(lobbyTask) && lobbyTask.Result != null) newLobbyId = lobbyTask.Result.Id;

        // The announcement is what the other players are waiting for: try a few times.
        for (int attempt = 0; attempt < 4; attempt++)
        {
            Task<bool> pub = PublishMigration(oldLobby, $"{gen}|{joinCode}|{newLobbyId}");
            yield return WaitTask(pub, 8f);
            if (Ok(pub) && pub.Result) { Debug.Log("[HostMigration] New host announced."); break; }
            yield return new WaitForSecondsRealtime(1.5f);
        }

        if (!string.IsNullOrEmpty(newLobbyId))
        {
            lobbyId = newLobbyId;
            iAmLobbyHost = true;
            if (heartbeat != null) StopCoroutine(heartbeat);
            heartbeat = StartCoroutine(HeartbeatLoop(newLobbyId));
        }
        else lobbyId = "";

        if (NetworkGameState.Instance != null) NetworkGameState.Instance.ServerPublishRoomLobby();

        Debug.Log($"[HostMigration] I am the new host. Relay code {joinCode}, generation {gen}.");
    }

    private static async Task<Lobby> SafeCreateLobby(string joinCode, int max, int gen)
    {
        try
        {
            CreateLobbyOptions o = new CreateLobbyOptions
            {
                IsPrivate = true,
                Data = new Dictionary<string, DataObject>
                {
                    { "relayJoinCode", new DataObject(DataObject.VisibilityOptions.Public, joinCode) },
                    { "gen", new DataObject(DataObject.VisibilityOptions.Public, gen.ToString()) }
                }
            };
            return await LobbyService.Instance.CreateLobbyAsync($"Room_gen{gen}", max, o);
        }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] Create lobby failed: {e.Message}"); return null; }
    }

    private static async Task<bool> PublishMigration(string oldLobby, string value)
    {
        try
        {
            await LobbyService.Instance.UpdatePlayerAsync(oldLobby, AuthenticationService.Instance.PlayerId, new UpdatePlayerOptions
            {
                Data = new Dictionary<string, PlayerDataObject>
                {
                    { "mig", new PlayerDataObject(PlayerDataObject.VisibilityOptions.Member, value) }
                }
            });
            return true;
        }
        catch (Exception e) { Debug.LogWarning($"[HostMigration] Publish failed: {e.Message}"); return false; }
    }

    private void MigrationApproval(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
    {
        string name = request.Payload != null && request.Payload.Length > 0 ? Encoding.UTF8.GetString(request.Payload).Trim() : "";
        clientNames[request.ClientNetworkId] = name;

        // Only players of the running match may come back.
        bool known = false;
        NetworkGameState.MatchSnapshot snap = NetworkGameState.LastSnapshot;
        if (snap != null && snap.seats != null)
            foreach (SeatInfo si in snap.seats)
                if (!si.isBot && string.Equals(si.name.ToString(), name, StringComparison.OrdinalIgnoreCase)) { known = true; break; }

        response.Approved = known || request.ClientNetworkId == NetworkManager.Singleton.LocalClientId;
        response.CreatePlayerObject = true;
        response.Pending = false;
        if (!response.Approved) response.Reason = "This match is already running.";
    }

    // ---- join the new host ------------------------------------------------
    private IEnumerator JoinNewHost(string relayCode, string newLobbyId, int gen, string myName)
    {
        NetworkManager nm = NetworkManager.Singleton;

        Task<JoinAllocation> joinTask = RelayService.Instance.JoinAllocationAsync(relayCode);
        yield return WaitTask(joinTask, 15f);
        if (!Ok(joinTask)) { Debug.LogWarning($"[HostMigration] Join relay failed: {joinTask.Exception?.GetBaseException().Message}"); yield break; }
        JoinAllocation ja = joinTask.Result;

        if (nm.IsListening) { Debug.LogWarning("[HostMigration] NetworkManager was still running; stopping it first."); nm.Shutdown(); }
        while (nm.ShutdownInProgress) yield return null;

        UnityTransport transport = nm.GetComponent<UnityTransport>();
        if (transport == null) yield break;
        transport.SetRelayServerData(ja.RelayServer.IpV4, (ushort)ja.RelayServer.Port, ja.AllocationIdBytes, ja.Key, ja.ConnectionData, ja.HostConnectionData);

        nm.NetworkConfig.ConnectionApproval = true;
        nm.NetworkConfig.ClientConnectionBufferTimeout = 60;
        nm.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(myName);

        if (!nm.StartClient()) { Debug.LogWarning("[HostMigration] StartClient failed."); yield break; }

        float t = 0f;
        while (t < 25f && !nm.IsConnectedClient) { t += Time.unscaledDeltaTime; yield return null; }

        if (!nm.IsConnectedClient)
        {
            nm.Shutdown();
            while (nm.ShutdownInProgress) yield return null;
            yield break;
        }

        Generation = gen;
        Migrating = false;
        overlayText = "";

        if (!string.IsNullOrEmpty(newLobbyId))
        {
            Task j = JoinLobbyAsync(newLobbyId);
            yield return WaitTask(j, 10f);
        }
        else lobbyId = "";
        Debug.Log("[HostMigration] Reconnected to the new host.");
    }

    // ------------------------------------------------------------------
    private void OnGUI()
    {
        if (string.IsNullOrEmpty(overlayText)) return;
        float w = 520f, h = 130f;
        Rect r = new Rect((Screen.width - w) * 0.5f, (Screen.height - h) * 0.5f, w, h);
        GUI.color = new Color(0f, 0f, 0f, 0.85f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUIStyle st = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 26, wordWrap = true };
        GUI.Label(r, overlayText, st);
    }
}