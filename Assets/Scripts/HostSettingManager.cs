using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Lobbies;
using Unity.Services.Lobbies.Models;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

public class HostSettingManager : MonoBehaviour
{
    public static HostSettingManager Instance { get; private set; }

    [Header("Room Code & Connection UI")]
    public TMP_InputField joinCodeInput;
    public TextMeshProUGUI statusText;
    public Button startHostButton;
    public Button joinRoomButton;
    public Button copyCodeButton;

    [Header("Independent Join Room Popup Panel")]
    public GameObject joinRoomPanel;
    public TMP_InputField popupJoinCodeInput;
    public TextMeshProUGUI joinStatusText;
    public Button confirmJoinButton;
    public Button cancelJoinButton;

    [Header("Room Lobby Panel (Shown After Joining)")]
    public GameObject lobbyPanel;
    public TextMeshProUGUI lobbyTitleText;
    public TextMeshProUGUI lobbyInfoText;
    public Button hostStartMatchButton;
    public Button toggleReadyButton;
    [Tooltip("Back / Leave button inside the lobby panel. Leaves (or closes) the room.")]
    public Button leaveButton;
    public Transform[] lobbyModelSlots;
    public GameObject[] lobbyCharacterPrefabs;

    [Header("Lobby Slots (index = slot, up to 4). All optional.")]
    public GameObject[] lobbySlotRoots;            // whole slot card (hidden when empty)
    public TextMeshProUGUI[] lobbySlotNameTexts;
    public Image[] lobbySlotAvatarImages;
    public TextMeshProUGUI[] lobbySlotStatusTexts; // HOST / READY / WAITING
    public Sprite emptyAvatarSprite;
    [Tooltip("Avatar shown for Bot slots in the lobby. Falls back to the default avatar if empty.")]
    public Sprite botAvatarSprite;
    public string emptySlotLabel = "Waiting...";

    [Header("Start Rules")]
    [Tooltip("Host can only start when every other player pressed Ready (CS / PUBG style).")]
    public bool requireAllReady = true;
    public string menuSceneName = "MapSelection";
    public string defaultMapScene = "MainGame";

    [Header("Host Approval Popup")]
    [Tooltip("How long (seconds) a guest may wait for the host to press Approve before the request is dropped. Host and guest builds should use the same value.")]
    public float joinWaitSeconds = 600f;
    public GameObject approvalPanel;
    public TextMeshProUGUI approvalMessageText;
    public Button approveButton;
    public Button rejectButton;

    [Header("Game Settings (Compatible with MapSelectionMenuUI)")]
    public TMP_InputField startingIpInput;
    public Slider rollTimeSlider;
    public TMP_Dropdown startingIPDropdown;
    public int defaultStartingIP = 2050;   // also the minimum: Starting IP can never be lower than MatchSessionData.MinStartingIP
    public int defaultRollTimeSeconds = 60;
    public int maxPlayers = 4;

    public int StartingIP { get; private set; }
    public int RollTimeSeconds { get; private set; }
    // Board Game 4 players, Brawl 5 (MatchSessionData.MaxPlayers). The old Max Players field is no longer the limit.
    public int MaxHumanPlayers => Mathf.Clamp(MatchSessionData.TargetHumanCount, 1, MatchSessionData.MaxPlayers);
    public int BotCount => MatchSessionData.BotCount;
    public string CustomRoomCode { get; private set; } = "";
    public string RelayJoinCode { get; private set; } = "";
    public string RoomCode => !string.IsNullOrWhiteSpace(CustomRoomCode) ? CustomRoomCode : RelayJoinCode;
    public ulong CurrentHostClientId { get; private set; } = NetworkManager.ServerClientId;

    private readonly Dictionary<ulong, string> clientNames = new Dictionary<ulong, string>();
    private readonly Queue<PendingJoinRequest> pendingApprovals = new Queue<PendingJoinRequest>();
    private readonly List<GameObject> spawnedLobbyModels = new List<GameObject>();
    private PendingJoinRequest currentApproval;
    private bool isApprovalActive = false;

    private string hostedLobbyId = "";
    private string activeJoinedCode = "";
    private string pendingSceneName = "";
    private Coroutine heartbeatRoutine;
    private bool isBusy = false;
    private float busySince;

    /// <summary>Never wait forever on a network service call (a hung call used to freeze the Host / Join buttons).</summary>
    private static async Task WaitForShutdownAsync()
    {
        NetworkManager nm = NetworkManager.Singleton;
        float t = 0f;
        while (nm != null && (nm.ShutdownInProgress || nm.IsListening) && t < 8f)
        {
            if (nm.IsListening && !nm.ShutdownInProgress) nm.Shutdown();
            await Task.Delay(100);
            t += 0.1f;
        }
    }

    private static async Task<T> WithTimeout<T>(Task<T> task, int ms, string what)
    {
        Task done = await Task.WhenAny(task, Task.Delay(ms));
        if (done != task) throw new TimeoutException(what + " timed out. Check your internet connection and try again.");
        return await task;
    }

    private static async Task WithTimeout(Task task, int ms, string what)
    {
        Task done = await Task.WhenAny(task, Task.Delay(ms));
        if (done != task) throw new TimeoutException(what + " timed out. Check your internet connection and try again.");
        await task;
    }
    private bool lobbyDirty = false;
    private string lobbyModelSignature = "";

    private struct PendingJoinRequest
    {
        public ulong clientId;
        public string playerName;
        public NetworkManager.ConnectionApprovalResponse response;
    }

    private void Awake()
    {
        // NOT DontDestroyOnLoad: every time the menu scene loads (e.g. after a match) it brings its own fresh UI,
        // and this component must be wired to THAT UI. A surviving old instance used to make the new one destroy
        // itself, which left the new Start Host / Join buttons dead ("frozen").
        Instance = this;

        // Subscribed for the whole lifetime (NOT OnEnable/OnDisable): if this object gets deactivated while the lobby is
        // open, the lobby would otherwise stop refreshing (guest stays "Waiting...", names / avatars never update).
        RoomPlayerState.OnAnyPlayerStateUpdated += HandleAnyPlayerStateUpdated;
        SceneManager.sceneLoaded += HandleSceneLoaded;

        GameObject runnerGo = new GameObject("HostSettingRunner");
        DontDestroyOnLoad(runnerGo);
        runner = runnerGo.AddComponent<HostSettingRunner>();
        runner.owner = this;

        StartingIP = Mathf.Max(MatchSessionData.MinStartingIP, MatchSessionData.StartingIP > 0 ? MatchSessionData.StartingIP : defaultStartingIP);
        RollTimeSeconds = MatchSessionData.RollTimeLimit > 0 ? Mathf.RoundToInt(MatchSessionData.RollTimeLimit) : defaultRollTimeSeconds;

        if (approvalPanel == null)
        {
            foreach (Transform t in FindObjectsByType<Transform>(FindObjectsInactive.Include))
            {
                if (t.name == "Approval_Popup" || t.name == "Approval_Panel" || t.name == "ApprovalPanel")
                {
                    approvalPanel = t.gameObject;
                    Debug.LogWarning("[HostSettingManager] 'Approval Panel' slot was empty; auto-found '" + t.name + "'. Please drag it into the slot.");
                    break;
                }
            }
        }

        if (approvalPanel != null) approvalPanel.SetActive(false);
        if (joinRoomPanel != null) joinRoomPanel.SetActive(false);
        if (lobbyPanel != null) lobbyPanel.SetActive(false);
        if (joinStatusText != null) joinStatusText.text = "";

        if (startHostButton != null)
        {
            startHostButton.onClick.RemoveAllListeners();
            startHostButton.onClick.AddListener(() => _ = StartHostAsync());
            RefreshStartHostButton();
        }

        if (joinRoomButton != null)
        {
            joinRoomButton.onClick.RemoveAllListeners();
            joinRoomButton.onClick.AddListener(OpenJoinRoomPanel);
        }

        if (confirmJoinButton != null)
        {
            confirmJoinButton.onClick.RemoveAllListeners();
            confirmJoinButton.onClick.AddListener(() => _ = JoinRoomAsync());
        }

        if (cancelJoinButton != null)
        {
            cancelJoinButton.onClick.RemoveAllListeners();
            cancelJoinButton.onClick.AddListener(CloseJoinRoomPanel);
        }

        if (popupJoinCodeInput != null)
        {
            popupJoinCodeInput.onSubmit.RemoveAllListeners();
            popupJoinCodeInput.onSubmit.AddListener(async _ => await JoinRoomAsync());
        }

        if (copyCodeButton != null)
        {
            copyCodeButton.onClick.RemoveAllListeners();
            copyCodeButton.onClick.AddListener(CopyCurrentRoomCode);
        }

        if (approveButton != null)
        {
            approveButton.onClick.RemoveAllListeners();
            approveButton.onClick.AddListener(ApproveCurrentRequest);
        }

        if (rejectButton != null)
        {
            rejectButton.onClick.RemoveAllListeners();
            rejectButton.onClick.AddListener(RejectCurrentRequest);
        }

        if (hostStartMatchButton != null)
        {
            hostStartMatchButton.onClick.RemoveAllListeners();
            hostStartMatchButton.onClick.AddListener(HostStartMatch);
        }

        if (toggleReadyButton != null)
        {
            toggleReadyButton.onClick.RemoveAllListeners();
            toggleReadyButton.onClick.AddListener(ToggleLocalReady);
        }

        if (leaveButton != null)
        {
            leaveButton.onClick.RemoveAllListeners();
            leaveButton.onClick.AddListener(LeaveRoom);
        }

        if (startingIpInput != null)
        {
            // Too-low values are NOT silently corrected: the status text tells the player and Save & Close refuses.
            startingIpInput.onEndEdit.RemoveAllListeners();
            startingIpInput.onEndEdit.AddListener(_ => ValidateStartingIpUI());
            startingIpInput.onValueChanged.RemoveAllListeners();
            startingIpInput.onValueChanged.AddListener(_ => ClearStartingIpErrorIfValid());
        }

        if (startingIPDropdown != null)
        {
            startingIPDropdown.onValueChanged.RemoveAllListeners();
            startingIPDropdown.onValueChanged.AddListener(_ => ReadAllSettings());
        }
    }

    private HostSettingRunner runner;
    private float nextLobbyPoll;
    private string lastRosterLog = "";

    // Many network variables can change in one frame; refresh the lobby once per frame at most.
    private void HandleAnyPlayerStateUpdated() { lobbyDirty = true; }

    /// <summary>Driven by HostSettingRunner every frame, even if this GameObject is inactive.</summary>
    public void RunnerTick()
    {
        // While the lobby is on screen, also refresh twice a second as a safety net.
        if (lobbyPanel != null && lobbyPanel.activeInHierarchy && Time.unscaledTime >= nextLobbyPoll)
        {
            nextLobbyPoll = Time.unscaledTime + 0.5f;
            lobbyDirty = true;
        }

        if (lobbyDirty)
        {
            lobbyDirty = false;
            RefreshLobbyUI();
            RefreshLobby3DModels();
            FindAnyObjectByType<MapSelectionMenuUI>()?.RefreshPlayerListUI();
        }

        // A guest that gave up (or timed out) never answers the pending request. Without this the popup would
        // stay stuck and every later join request would queue silently behind it.
        if (isApprovalActive && Time.unscaledTime - approvalShownAt > joinWaitSeconds)
        {
            Debug.LogWarning("[HostSettingManager] Approval request timed out; declining it.");
            RejectCurrentRequest();
        }
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (scene.name == menuSceneName && !string.IsNullOrEmpty(NetworkGameState.PendingMenuMessage))
        {
            SetJoinStatus(NetworkGameState.PendingMenuMessage);
            NetworkGameState.PendingMenuMessage = "";
        }

        // Entering the match scene (host and clients alike): the lobby is over.
        if (scene.name != menuSceneName && scene.name != gameObject.scene.name)
        {
            ClearLobbyModels();
            if (lobbyPanel != null) lobbyPanel.SetActive(false);
            if (joinRoomPanel != null) joinRoomPanel.SetActive(false);
        }
    }

    private float approvalShownAt;
    private bool matchStarted = false;

    private void Start()
    {
        ReadAllSettings();
        BindNetworkCallbacks();
        SetStatus("Ready. Click Host to get a room code, or click Join Room.");
    }

    private void OnApplicationQuit()
    {
        if (!string.IsNullOrEmpty(hostedLobbyId)) _ = DeleteHostedLobbyAsync();
    }

    private void OnDestroy()
    {
        RoomPlayerState.OnAnyPlayerStateUpdated -= HandleAnyPlayerStateUpdated;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
        if (runner != null) Destroy(runner.gameObject);
        if (!string.IsNullOrEmpty(hostedLobbyId)) _ = DeleteHostedLobbyAsync();
        ClearAllPendingApprovalsOnShutdown();
        ClearLobbyModels();
        UnbindNetworkCallbacks();
        if (heartbeatRoutine != null)
        {
            StopCoroutine(heartbeatRoutine);
        }
        if (Instance == this) Instance = null;
    }

    /// <summary>Leave the room (client) or close it (host) and go back to the menu state.</summary>
    public async void LeaveRoom()
    {
        matchStarted = false;
        pendingSceneName = "";
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();

        HideLobbyView();
        activeJoinedCode = "";
        RelayJoinCode = "";
        CustomRoomCode = "";
        LobbyProfileSync.End();
        HostMigrationManager.NotifyLeavingMatch();   // a guest also leaves the room's lobby
        RoomPlayerState.ClearAllCaches();
        SetStatus("Left the room.");

        await DeleteHostedLobbyAsync();
    }

    private void ClearAllPendingApprovalsOnShutdown()
    {
        if (isApprovalActive && currentApproval.response != null && currentApproval.response.Pending)
        {
            currentApproval.response.Approved = false;
            currentApproval.response.CreatePlayerObject = false;
            currentApproval.response.Reason = "Host closed or changed scene.";
            currentApproval.response.Pending = false;
        }
        isApprovalActive = false;

        while (pendingApprovals.Count > 0)
        {
            PendingJoinRequest req = pendingApprovals.Dequeue();
            if (req.response != null && req.response.Pending)
            {
                req.response.Approved = false;
                req.response.CreatePlayerObject = false;
                req.response.Reason = "Host closed or changed scene.";
                req.response.Pending = false;
            }
        }

        if (approvalPanel != null) approvalPanel.SetActive(false);
    }

    public void OpenJoinRoomPanel()
    {
        MapSelectionMenuUI menuUI = FindAnyObjectByType<MapSelectionMenuUI>();
        if (menuUI != null)
        {
            menuUI.CloseAllPopups();
        }

        if (joinStatusText != null)
        {
            joinStatusText.text = "";
        }

        TMP_InputField targetInput = GetActiveJoinInputField();

        if (joinRoomPanel != null)
        {
            joinRoomPanel.SetActive(true);
            joinRoomPanel.transform.SetAsLastSibling();
        }

        if (targetInput != null)
        {
            if (string.IsNullOrWhiteSpace(targetInput.text) && joinCodeInput != null && targetInput != joinCodeInput && !string.IsNullOrWhiteSpace(joinCodeInput.text))
            {
                targetInput.text = joinCodeInput.text;
            }
            targetInput.ActivateInputField();
            targetInput.Select();
        }
    }

    public void CloseJoinRoomPanel()
    {
        if (joinRoomPanel != null)
        {
            joinRoomPanel.SetActive(false);
        }
    }

    private TMP_InputField GetActiveJoinInputField()
    {
        if (popupJoinCodeInput != null && (joinRoomPanel == null || joinRoomPanel.activeInHierarchy || popupJoinCodeInput.gameObject.activeInHierarchy))
        {
            return popupJoinCodeInput;
        }
        return joinCodeInput != null ? joinCodeInput : popupJoinCodeInput;
    }

    public void EnterLobbyView(string roomCode)
    {
        CloseJoinRoomPanel();

        MapSelectionMenuUI menuUI = FindAnyObjectByType<MapSelectionMenuUI>();
        if (menuUI != null)
        {
            menuUI.CloseAllPopups();
            menuUI.RefreshPlayerHeaderAndAvatar();
            menuUI.RefreshPlayerListUI();
        }

        if (lobbyPanel != null)
        {
            lobbyPanel.SetActive(true);
            lobbyPanel.transform.SetAsLastSibling();
        }

        lobbyModelSignature = "";
        RefreshLobbyUI(roomCode);
        RefreshLobby3DModels();
    }

    public void HideLobbyView()
    {
        ClearLobbyModels();
        if (lobbyPanel != null)
        {
            lobbyPanel.SetActive(false);
        }
    }

    public void ToggleLocalReady()
    {
        // Works even when my player object is missing: the lobby message channel carries the ready flag.
        LobbyProfileSync.SetLocalReady(!LobbyProfileSync.LocalReady);

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>();
        if (states == null) return;
        foreach (var st in states)
        {
            if (st != null && st.IsSpawned && st.IsOwner)
            {
                st.SetReadyState(LobbyProfileSync.LocalReady);
                break;
            }
        }
        RefreshLobbyUI();
    }

    public void HostStartMatch()
    {
        var nm = NetworkManager.Singleton;
        bool isHost = nm != null && nm.IsListening && (nm.IsHost || nm.IsServer);
        if (!isHost)
        {
            SetStatus("Only Host can start the match.");
            return;
        }

        if (requireAllReady)
        {
            foreach (ulong cid in nm.ConnectedClientsIds)
            {
                if (cid == nm.LocalClientId) continue;
                bool ready = LobbyProfileSync.IsReady(cid);
                foreach (RoomPlayerState st in FindObjectsByType<RoomPlayerState>())
                    if (st != null && st.IsSpawned && st.OwnerClientId == cid && st.NetworkIsReady.Value) ready = true;
                if (!ready)
                {
                    SetStatus($"Waiting for {GetPlayerNameForClient(cid)} to be ready.");
                    return;
                }
            }
        }

        // The host must pick a map first (press Play on a map card). No map = no auto start.
        if (string.IsNullOrWhiteSpace(pendingSceneName))
        {
            HideLobbyView();
            SetStatus("Choose a map first: press Play on a map card, then press Start Game.");
            return;
        }
        string targetScene = pendingSceneName;

        ReadAllSettings();
        matchStarted = true;
        pendingSceneName = "";
        // The lobby stays alive during the match (members find a new host through it). The persistent
        // HostMigrationManager takes it over: heartbeat, lock, and removal when the match ends.
        if (!string.IsNullOrEmpty(hostedLobbyId))
        {
            HostMigrationManager.Ensure().AdoptHostedLobby(hostedLobbyId);
            hostedLobbyId = "";
        }
        EnterMapScene(targetScene);
    }

    private async Task LockLobbyAsync()
    {
        // The match is starting: close the room entry completely so the custom code is free again next time.
        await DeleteHostedLobbyAsync();
    }

    private async Task DeleteHostedLobbyAsync()
    {
        string id = hostedLobbyId;
        hostedLobbyId = "";
        if (heartbeatRoutine != null) { StopCoroutine(heartbeatRoutine); heartbeatRoutine = null; }
        if (string.IsNullOrEmpty(id)) return;
        try { await LobbyService.Instance.DeleteLobbyAsync(id); }
        catch (Exception e) { Debug.LogWarning($"[HostSettingManager] Delete lobby failed: {e.Message}"); }
    }

    /// <summary>A lobby with this custom code that belongs to ME (left over from my previous session) is removed.</summary>
    private async Task<bool> DeleteMyStaleLobbyWithCodeAsync(string customCode)
    {
        try
        {
            QueryLobbiesOptions q = new QueryLobbiesOptions
            {
                Count = 20,
                Filters = new List<QueryFilter>
                {
                    new QueryFilter(QueryFilter.FieldOptions.S1, customCode, QueryFilter.OpOptions.EQ)
                }
            };
            QueryResponse r = await WithTimeout(LobbyService.Instance.QueryLobbiesAsync(q), 12000, "Room lookup");
            if (r == null || r.Results == null) return false;

            string me = AuthenticationService.Instance.PlayerId;
            bool deleted = false;
            foreach (Lobby l in r.Results)
            {
                if (l != null && l.HostId == me)
                {
                    await LobbyService.Instance.DeleteLobbyAsync(l.Id);
                    deleted = true;
                }
            }
            return deleted;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[HostSettingManager] Stale lobby cleanup failed: {e.Message}");
            return false;
        }
    }

    /// <summary>Called by MapSelectionMenuUI when a map card is pressed.</summary>
    public void OnMapChosen(string sceneName)
    {
        ReadAllSettings();
        if (MatchSessionData.IsTraining) { StartTraining(sceneName); return; }
        var nm = NetworkManager.Singleton;

        if (nm != null && nm.IsListening)
        {
            if (nm.IsHost || nm.IsServer)
            {
                PrepareSceneForHostStart(sceneName);   // show lobby, host presses Start
            }
            else
            {
                SetStatus("Only the Host can pick the map.");
            }
            return;
        }

        _ = StartSoloMatchAsync(sceneName);
    }

    /// <summary>Training mode: just you, offline, in the 3D scene of this map (sandbags + training guide). Leaves any room first.</summary>
    private void StartTraining(string boardScene)
    {
        string scene = ResolveSceneForMode(boardScene);
        if (string.IsNullOrWhiteSpace(scene)) return;   // status already says why
        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();
        HideLobbyView();
        Time.timeScale = 1f;
        MatchSessionData.TrainingModel = -1;
        MatchSessionData.TrainingColor = -1;
        // pick a character first (same selection screen as the brawl; it goes back offline before loading the map)
        if (!string.IsNullOrWhiteSpace(characterSelectSceneName) && Application.CanStreamedLevelBeLoaded(characterSelectSceneName))
        {
            MatchSessionData.PendingGameScene = scene;
            SceneManager.LoadScene(characterSelectSceneName, LoadSceneMode.Single);
            return;
        }
        SceneManager.LoadScene(scene, LoadSceneMode.Single);
    }

    /// <summary>Offline play: start a local host (no relay) so NetworkGameState still has an authority.</summary>
    private async Task StartSoloMatchAsync(string sceneName)
    {
        if (isBusy) return;
        isBusy = true;
        try
        {
            var nm = NetworkManager.Singleton;
            if (nm == null) { SceneManager.LoadScene(sceneName); return; }

            BindNetworkCallbacks();
            nm.NetworkConfig.ConnectionApproval = true;
            nm.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(MatchSessionData.PlayerName);

            var transport = nm.GetComponent<UnityTransport>();
            if (transport != null) transport.SetConnectionData("127.0.0.1", 7777);

            if (!nm.StartHost()) { SetStatus("Failed to start local match."); return; }
            LobbyProfileSync.Begin();
            CurrentHostClientId = nm.LocalClientId;
            await Task.Yield();
            EnterMapScene(sceneName);
        }
        finally { isBusy = false; }
    }

    private void RefreshLobbyUI(string roomCode = null)
    {
        string code = !string.IsNullOrWhiteSpace(roomCode) ? roomCode : activeJoinedCode;
        if (string.IsNullOrWhiteSpace(code)) code = RoomCode;

        var nm = NetworkManager.Singleton;
        bool isListening = nm != null && nm.IsListening;
        bool isHost = isListening && (nm.IsHost || nm.IsServer);

        if (lobbyTitleText != null)
        {
            lobbyTitleText.text = string.IsNullOrWhiteSpace(code)
                ? "Room Lobby"
                : $"Room Lobby [{code}]";
        }

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>();
        List<RoomPlayerState> activeStates = new List<RoomPlayerState>();
        if (states != null)
        {
            foreach (var s in states)
            {
                if (s != null && s.IsSpawned && !activeStates.Contains(s))
                    activeStates.Add(s);
            }
        }
        activeStates.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));

        if (lobbyInfoText != null)
        {
            int connectedCount = isListening ? nm.ConnectedClientsIds.Count : 0;
            string role = isHost ? "Host" : (isListening ? "Client" : "Connecting");
            RoomPlayerState infoHost = activeStates.Find(x => x.OwnerClientId == NetworkManager.ServerClientId);
            int infoBots = infoHost != null ? infoHost.NetworkRoomBots.Value : BotCount;
            int infoHumans = infoHost != null ? infoHost.NetworkRoomHumans.Value : MaxHumanPlayers;

            // ONE short line: the slot cards above already show every player and bot.
            lobbyInfoText.textWrappingMode = TextWrappingModes.NoWrap;
            lobbyInfoText.overflowMode = TextOverflowModes.Overflow;
            lobbyInfoText.alignment = TextAlignmentOptions.Center;
            lobbyInfoText.text = $"{role}  |  Players {connectedCount}/{infoHumans}  |  Bots {infoBots}";
        }

        // Slot cards: host first (lowest clientId), others after
        int slotCount = Mathf.Max(
            lobbySlotRoots != null ? lobbySlotRoots.Length : 0,
            Mathf.Max(lobbySlotNameTexts != null ? lobbySlotNameTexts.Length : 0,
                      lobbySlotAvatarImages != null ? lobbySlotAvatarImages.Length : 0));
        // Host's rules (replicated through the host's RoomPlayerState so guests see the same bots)
        RoomPlayerState hostState = null;
        foreach (var s in activeStates) if (s.OwnerClientId == NetworkManager.ServerClientId) { hostState = s; break; }
        int humanTarget = hostState != null ? hostState.NetworkRoomHumans.Value : MaxHumanPlayers;
        int botTotal = hostState != null ? hostState.NetworkRoomBots.Value : BotCount;
        humanTarget = Mathf.Clamp(humanTarget, 1, MatchSessionData.MaxBrawlPlayers);
        botTotal = Mathf.Clamp(botTotal, 0, MatchSessionData.MaxBrawlPlayers - humanTarget);
        // the host's mode decides the seats: 4 cards for Board Game, 5 for Brawl (guests follow the host's numbers)
        int seats = Mathf.Clamp(humanTarget + botTotal, 1, MatchSessionData.MaxBrawlPlayers);
        EnsureLobbySlots(seats);
        slotCount = Mathf.Max(slotCount, lobbySlotRoots != null ? lobbySlotRoots.Length : 0);   // go over every card: the ones past the seats are hidden

        // Human roster: every id we know about (lobby messages, player objects, connected list), host first.
        List<ulong> rosterIds = new List<ulong>(LobbyProfileSync.Ids());
        foreach (var s2 in activeStates) if (!rosterIds.Contains(s2.OwnerClientId)) rosterIds.Add(s2.OwnerClientId);
        if (isListening)
        {
            if (!rosterIds.Contains(nm.LocalClientId)) rosterIds.Add(nm.LocalClientId);
            if (!isHost && !rosterIds.Contains(NetworkManager.ServerClientId)) rosterIds.Add(NetworkManager.ServerClientId);
            if (isHost) foreach (ulong cid in nm.ConnectedClientsIds) if (!rosterIds.Contains(cid)) rosterIds.Add(cid);
        }
        rosterIds.Sort();
        if (isListening && rosterIds.Count > 0 && lastRosterLog != string.Join(",", rosterIds))
        {
            lastRosterLog = string.Join(",", rosterIds);
            Debug.Log($"[Lobby] roster ids=[{lastRosterLog}] lobbyEntries=[{string.Join(",", LobbyProfileSync.Ids())}] playerObjects={activeStates.Count}");
        }

        for (int i = 0; i < slotCount; i++)
        {
            bool hasHuman = isListening && i < rosterIds.Count;
            ulong hid = hasHuman ? rosterIds[i] : 0;
            RoomPlayerState st = null;
            if (hasHuman) foreach (var s3 in activeStates) if (s3.OwnerClientId == hid) { st = s3; break; }
            bool isLocalRow = hasHuman && nm.LocalClientId == hid;

            int botIdx = (!hasHuman && i >= humanTarget) ? i - humanTarget : -1;
            bool isBotSlot = botIdx >= 0 && botIdx < botTotal;

            if (lobbySlotRoots != null && i < lobbySlotRoots.Length && lobbySlotRoots[i] != null)
                lobbySlotRoots[i].SetActive(i < seats);
            if (i >= seats) continue;

            if (lobbySlotNameTexts != null && i < lobbySlotNameTexts.Length && lobbySlotNameTexts[i] != null)
            {
                string n = isBotSlot ? $"Bot {botIdx + 1}" : (!hasHuman ? emptySlotLabel : "");
                if (hasHuman)
                {
                    n = isLocalRow ? MatchSessionData.PlayerName : LobbyProfileSync.GetName(hid);
                    if (string.IsNullOrWhiteSpace(n) && st != null) n = st.NetworkPlayerName.Value.ToString();
                    if (string.IsNullOrWhiteSpace(n) || n.Trim() == "Player") n = GetPlayerNameForClient(hid);
                }
                lobbySlotNameTexts[i].text = n;
            }

            if (lobbySlotStatusTexts != null && i < lobbySlotStatusTexts.Length && lobbySlotStatusTexts[i] != null)
            {
                bool rowReady = hasHuman && ((isLocalRow && LobbyProfileSync.LocalReady) || LobbyProfileSync.IsReady(hid) || (st != null && st.NetworkIsReady.Value));
                lobbySlotStatusTexts[i].text = isBotSlot ? "BOT" : !hasHuman ? "" :
                    (hid == NetworkManager.ServerClientId ? "HOST" : (rowReady ? "READY" : "WAITING"));
            }

            if (lobbySlotAvatarImages != null && i < lobbySlotAvatarImages.Length && lobbySlotAvatarImages[i] != null)
            {
                Sprite sp = null;
                if (hasHuman)
                {
                    sp = isLocalRow ? MatchSessionData.GetAvatarSprite() : RoomPlayerState.GetSyncedAvatarForClient(hid);
                    if (sp == null) sp = MatchSessionData.defaultAvatarSprite;
                }
                else if (isBotSlot) sp = botAvatarSprite != null ? botAvatarSprite : MatchSessionData.defaultAvatarSprite;
                else sp = emptyAvatarSprite;

                lobbySlotAvatarImages[i].sprite = sp;
                lobbySlotAvatarImages[i].enabled = sp != null;
                lobbySlotAvatarImages[i].color = (!hasHuman && !isBotSlot) ? new Color(1, 1, 1, 0.35f) : Color.white;
            }
        }

        if (hostStartMatchButton != null)
        {
            hostStartMatchButton.gameObject.SetActive(isHost);
            hostStartMatchButton.interactable = isHost;
        }

        if (toggleReadyButton != null)
            toggleReadyButton.gameObject.SetActive(isListening && !isHost);
    }

    private float lobbySlotBaseWidth = -1f, lobbySlotStep = -1f, lobbySlotCenterX, lobbySlotY;
    private int lobbySlotsLaidOut = -1;

    /// <summary>
    /// Makes sure there are enough lobby slot cards (the scene has 4; Brawl needs 5: the last card is copied) and
    /// centres the visible ones in a row, shrinking them a little when 5 must fit.
    /// </summary>
    private void EnsureLobbySlots(int seats)
    {
        if (lobbySlotRoots == null || lobbySlotRoots.Length == 0) return;
        GameObject last = lobbySlotRoots[lobbySlotRoots.Length - 1];
        if (last == null) return;

        // remember the hand-made layout once (cards are side by side in the scene)
        if (lobbySlotBaseWidth < 0f)
        {
            RectTransform first = lobbySlotRoots[0] != null ? lobbySlotRoots[0].transform as RectTransform : null;
            RectTransform lr = last.transform as RectTransform;
            if (first == null || lr == null) return;
            lobbySlotBaseWidth = lr.sizeDelta.x;
            int n = lobbySlotRoots.Length;
            lobbySlotStep = n > 1 ? (lr.anchoredPosition.x - first.anchoredPosition.x) / (n - 1) : lobbySlotBaseWidth + 30f;
            lobbySlotCenterX = (first.anchoredPosition.x + lr.anchoredPosition.x) * 0.5f;
            lobbySlotY = lr.anchoredPosition.y;
        }

        while (lobbySlotRoots.Length < seats)
        {
            int i = lobbySlotRoots.Length;
            GameObject copy = Instantiate(last, last.transform.parent);
            copy.name = "Slot_" + i;
            lobbySlotRoots = Append(lobbySlotRoots, copy);
            lobbySlotNameTexts = Append(lobbySlotNameTexts, Twin(lobbySlotNameTexts, last, copy));
            lobbySlotAvatarImages = Append(lobbySlotAvatarImages, Twin(lobbySlotAvatarImages, last, copy));
            lobbySlotStatusTexts = Append(lobbySlotStatusTexts, Twin(lobbySlotStatusTexts, last, copy));
            lobbySlotsLaidOut = -1;
        }

        if (lobbySlotsLaidOut == seats) return;
        lobbySlotsLaidOut = seats;
        int shown = Mathf.Min(seats, lobbySlotRoots.Length);
        RectTransform parent = last.transform.parent as RectTransform;
        float room = parent != null && parent.rect.width > 10f ? parent.rect.width - 40f : float.MaxValue;
        float step = Mathf.Min(lobbySlotStep, room / Mathf.Max(1, shown));
        float scale = Mathf.Clamp01(step / Mathf.Max(1f, lobbySlotStep));
        for (int i = 0; i < lobbySlotRoots.Length; i++)
        {
            if (lobbySlotRoots[i] == null || !(lobbySlotRoots[i].transform is RectTransform rt)) continue;
            rt.anchoredPosition = new Vector2(lobbySlotCenterX + (i - (shown - 1) * 0.5f) * step, lobbySlotY);
            rt.localScale = new Vector3(scale, scale, 1f);
        }
    }

    private static T[] Append<T>(T[] arr, T item)
    {
        var l = new List<T>(arr ?? new T[0]); l.Add(item); return l.ToArray();
    }

    /// <summary>The copy of the last card's name / avatar / status object inside the new card (same path).</summary>
    private static T Twin<T>(T[] arr, GameObject fromCard, GameObject toCard) where T : Component
    {
        if (arr == null || arr.Length == 0 || arr[arr.Length - 1] == null) return null;
        Transform src = arr[arr.Length - 1].transform;
        if (!src.IsChildOf(fromCard.transform)) return null;
        var path = new List<int>();
        for (Transform t = src; t != fromCard.transform; t = t.parent) path.Insert(0, t.GetSiblingIndex());
        Transform dst = toCard.transform;
        foreach (int idx in path) { if (idx >= dst.childCount) return null; dst = dst.GetChild(idx); }
        return dst.GetComponent<T>();
    }

    private void RefreshLobby3DModels()
    {
        if (lobbyModelSlots == null || lobbyModelSlots.Length == 0) return;
        if (lobbyCharacterPrefabs == null || lobbyCharacterPrefabs.Length == 0) return;

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>();
        List<RoomPlayerState> activeStates = new List<RoomPlayerState>();
        if (states != null)
        {
            foreach (var s in states)
            {
                if (s != null && s.IsSpawned && !activeStates.Contains(s))
                    activeStates.Add(s);
            }
        }
        activeStates.Sort((a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));

        // Skip the destroy/instantiate churn unless occupancy or a model choice really changed.
        StringBuilder sig = new StringBuilder();
        foreach (var st in activeStates) sig.Append(st.OwnerClientId).Append(':').Append(st.NetworkModelIndex.Value).Append(';');
        if (sig.ToString() == lobbyModelSignature && spawnedLobbyModels.Count > 0) return;
        lobbyModelSignature = sig.ToString();
        ClearLobbyModels();

        for (int i = 0; i < lobbyModelSlots.Length; i++)
        {
            Transform slot = lobbyModelSlots[i];
            if (slot == null) continue;

            if (i < activeStates.Count)
            {
                slot.gameObject.SetActive(true);
                int modelIdx = Mathf.Clamp(activeStates[i].NetworkModelIndex.Value, 0, lobbyCharacterPrefabs.Length - 1);
                GameObject prefab = lobbyCharacterPrefabs[modelIdx];
                if (prefab != null)
                {
                    GameObject inst = Instantiate(prefab, slot);
                    inst.transform.localPosition = Vector3.zero;
                    inst.transform.localRotation = Quaternion.identity;
                    spawnedLobbyModels.Add(inst);
                }
            }
            else
            {
                slot.gameObject.SetActive(false);
            }
        }
    }

    private void ClearLobbyModels()
    {
        lobbyModelSignature = "";
        for (int i = spawnedLobbyModels.Count - 1; i >= 0; i--)
        {
            if (spawnedLobbyModels[i] != null)
            {
                Destroy(spawnedLobbyModels[i]);
            }
        }
        spawnedLobbyModels.Clear();
    }

    public void ReadAllSettings()
    {
        if (startingIpInput != null && int.TryParse(startingIpInput.text.Trim(), out int inputIp) && inputIp > 0)
        {
            int clamped = Mathf.Max(MatchSessionData.MinStartingIP, inputIp);
            StartingIP = clamped;
            MatchSessionData.StartingIP = clamped;
        }
        else if (startingIPDropdown != null && startingIPDropdown.options != null && startingIPDropdown.options.Count > 0)
        {
            string optText = startingIPDropdown.options[Mathf.Clamp(startingIPDropdown.value, 0, startingIPDropdown.options.Count - 1)].text;
            string digitsOnly = "";
            foreach (char c in optText)
            {
                if (char.IsDigit(c)) digitsOnly += c;
            }
            if (int.TryParse(digitsOnly, out int parsed) && parsed > 0)
            {
                parsed = Mathf.Max(MatchSessionData.MinStartingIP, parsed);
                StartingIP = parsed;
                MatchSessionData.StartingIP = parsed;
            }
        }
        else if (MatchSessionData.StartingIP > 0)
        {
            StartingIP = Mathf.Max(MatchSessionData.MinStartingIP, MatchSessionData.StartingIP);
        }
        else
        {
            StartingIP = Mathf.Max(MatchSessionData.MinStartingIP, defaultStartingIP);
        }

        if (rollTimeSlider != null)
        {
            RollTimeSeconds = Mathf.RoundToInt(rollTimeSlider.value);
            MatchSessionData.RollTimeLimit = rollTimeSlider.value;
        }
        else if (MatchSessionData.RollTimeLimit > 0)
        {
            RollTimeSeconds = Mathf.RoundToInt(MatchSessionData.RollTimeLimit);
        }
        else
        {
            RollTimeSeconds = defaultRollTimeSeconds;
        }
    }

    /// <summary>The host changed Players + Bots in the settings panel: update the status line and the rules the guests see, without Save & Close.</summary>
    public void OnPlayerCountChanged()
    {
        RefreshStartHostButton();   // solo settings: Start Host greyed out
        var nmc = NetworkManager.Singleton;
        if ((nmc == null || !nmc.IsListening) && !CanHostWithCurrentSettings && !MatchSessionData.IsTraining) SetStatus(NeedTwoPlayersMsg);
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || !nm.IsServer) return;

        RoomPlayerState host = RoomPlayerState.FindForClient(nm.LocalClientId);
        if (host != null && host.IsSpawned && host.IsServer)
        {
            host.NetworkRoomBots.Value = MatchSessionData.BotCount;
            host.NetworkRoomHumans.Value = MatchSessionData.TargetHumanCount;
        }

        if (!string.IsNullOrEmpty(RelayJoinCode) && !matchStarted)
            SetStatus($"Host Active ({MaxHumanPlayers}P + {BotCount}B) | Room Code: {RelayJoinCode}");
        RefreshLobbyUI();
    }

    public void PrepareSceneForHostStart(string sceneName)
    {
        pendingSceneName = sceneName;
        EnterLobbyView(RoomCode);
    }

    [Header("Character selection (before the match)")]
    [Tooltip("Name of the scene where every player picks colour / character and presses Ready. It must be in File > Build Profiles > Scene List. Empty (or not in the list) = go straight into the map like before.")]
    public string characterSelectSceneName = "CharacterSelect";

    [System.Serializable]
    public class ThirdPersonMap
    {
        [Tooltip("The board-game scene of the map, exactly as the map card uses it (e.g. MainGame).")]
        public string boardScene;
        [Tooltip("The 3D walking scene of the same map. Must be in File > Build Profiles > Scene List.")]
        public string thirdPersonScene;
    }

    [Header("3D (third person) mode")]
    [Tooltip("When the host picks mode '3D (Third Person)', the board scene of the chosen map is swapped for the scene listed here. Board Game mode ignores this list.")]
    public ThirdPersonMap[] thirdPersonMaps;

    private string ResolveSceneForMode(string boardScene)
    {
        if (!MatchSessionData.IsThirdPerson && !MatchSessionData.IsTraining) return boardScene;
        if (thirdPersonMaps != null)
            foreach (ThirdPersonMap m in thirdPersonMaps)
                if (m != null && m.boardScene == boardScene && !string.IsNullOrWhiteSpace(m.thirdPersonScene))
                {
                    if (Application.CanStreamedLevelBeLoaded(m.thirdPersonScene)) return m.thirdPersonScene;
                    SetStatus("3D scene '" + m.thirdPersonScene + "' is not in Build Profiles.");
                    return null;
                }
        // no entry in the list: use "<map>3D" if that scene exists (Japan -> Japan3D, China -> China3D)
        string guess = boardScene + "3D";
        if (Application.CanStreamedLevelBeLoaded(guess)) return guess;
        SetStatus("3D mode is not ready for this map yet (no '" + guess + "' scene in Build Profiles). Pick Board Game mode.");
        return null;
    }

    [Header("Brawl (3D) mode")]
    [Tooltip("The brawl needs at least this many players in the room before the host can start it.")]
    public int minBrawlPlayers = 2;
    [Tooltip("Testing only: let the host start the brawl alone (it becomes a practice round with no winner).")]
    public bool allowSoloBrawlForTesting = false;

    public void EnterMapScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName)) return;
        ReadAllSettings();
        var nmCheck = NetworkManager.Singleton;
        if (MatchSessionData.IsThirdPerson && !allowSoloBrawlForTesting && (nmCheck == null || !nmCheck.IsListening || nmCheck.IsServer))
        {
            // only the host decides (ConnectedClientsIds exists only on the host)
            int inRoom = nmCheck != null && nmCheck.IsListening ? nmCheck.ConnectedClientsIds.Count : 1;
            int withBots = inRoom + Mathf.Max(0, MatchSessionData.BotCount);   // bots count as players
            if (withBots < minBrawlPlayers)
            {
                SetStatus("Brawl needs at least " + minBrawlPlayers + " players (people + bots). Now " + inRoom + " + " + MatchSessionData.BotCount + " bots.");
                return;
            }
        }
        sceneName = ResolveSceneForMode(sceneName);
        if (string.IsNullOrWhiteSpace(sceneName)) return;
        HideLobbyView();

        // First the character-selection scene; it loads the real map by itself when everybody is ready.
        if (!string.IsNullOrWhiteSpace(characterSelectSceneName) && sceneName != characterSelectSceneName)
        {
            if (Application.CanStreamedLevelBeLoaded(characterSelectSceneName))
            {
                MatchSessionData.PendingGameScene = sceneName;
                sceneName = characterSelectSceneName;
            }
            else Debug.LogWarning("[HostSettingManager] Scene '" + characterSelectSceneName + "' is not in the Build Profiles scene list, so the character selection is skipped.");
        }

        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening)
        {
            if ((nm.IsHost || nm.IsServer) && nm.SceneManager != null)
            {
                nm.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
            }
            else
            {
                SetStatus("Waiting for Host to start the map...");
            }
        }
        else
        {
            SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        }
    }

    private void BindNetworkCallbacks()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        // NGO allows only ONE approval handler. A handler left over from a previous session (e.g. the host-migration one)
        // would make the next Start Host fail with "Only one ConnectionApprovalCallback can be registered at a time".
        nm.ConnectionApprovalCallback = null;
        nm.ConnectionApprovalCallback = HandleConnectionApproval;

        nm.OnClientConnectedCallback -= HandleClientConnected;
        nm.OnClientConnectedCallback += HandleClientConnected;

        nm.OnClientDisconnectCallback -= HandleClientDisconnected;
        nm.OnClientDisconnectCallback += HandleClientDisconnected;

        nm.OnServerStopped -= HandleServerStopped;
        nm.OnServerStopped += HandleServerStopped;
    }

    private void UnbindNetworkCallbacks()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        nm.ConnectionApprovalCallback -= HandleConnectionApproval;
        nm.OnClientConnectedCallback -= HandleClientConnected;
        nm.OnClientDisconnectCallback -= HandleClientDisconnected;
        nm.OnServerStopped -= HandleServerStopped;
    }

    // The host's network stopped (left to menu, closed the game, crashed back): the room must disappear too.
    private void HandleServerStopped(bool wasHost)
    {
        LobbyProfileSync.End();
        if (!string.IsNullOrEmpty(hostedLobbyId)) _ = DeleteHostedLobbyAsync();
    }

    private async Task EnsureUnityServicesSignedInAsync()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized)
        {
            await UnityServices.InitializeAsync();
        }

        if (!AuthenticationService.Instance.IsSignedIn)
        {
            await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }
    }

    /// <summary>Hosting needs at least 2 human players (Board Game / Brawl). Solo with bots = press PLAY on a map; Training is always solo.</summary>
    public static bool CanHostWithCurrentSettings => !MatchSessionData.IsTraining && MatchSessionData.TargetHumanCount >= 2;
    private const string NeedTwoPlayersMsg = "Hosting needs at least 2 Players. Playing alone with bots? Press PLAY on a map instead.";

    /// <summary>Greys out Start Host while the settings are solo (1 Player + bots, or Training).</summary>
    public void RefreshStartHostButton()
    {
        if (startHostButton == null) return;
        startHostButton.interactable = CanHostWithCurrentSettings;
    }

    public async Task StartHostAsync()
    {
        if (!CanHostWithCurrentSettings)
        {
            SetStatus(MatchSessionData.IsTraining ? "Training is single player - press PLAY on a map." : NeedTwoPlayersMsg);
            RefreshStartHostButton();
            return;
        }
        if (isBusy && Time.unscaledTime - busySince < 40f) { SetStatus("Still working on the previous request..."); return; }
        isBusy = true;
        busySince = Time.unscaledTime;

        try
        {
            BindNetworkCallbacks();
            ReadAllSettings();
            ClearAllPendingApprovalsOnShutdown(); // drop any stale request from an earlier attempt
            await WaitForShutdownAsync();         // a session that just ended must be fully stopped first
            RoomPlayerState.ClearAllCaches();
            matchStarted = false;
            pendingSceneName = "";

            string hostName = !string.IsNullOrWhiteSpace(MatchSessionData.PlayerName)
                ? MatchSessionData.PlayerName.Trim()
                : "Host";
            MatchSessionData.PlayerName = hostName;

            CustomRoomCode = "";   // custom codes were removed: the Relay join code is the room code

            SetStatus("Initializing Relay & starting Host...");

            await WithTimeout(EnsureUnityServicesSignedInAsync(), 20000, "Signing in to Unity services");

            int allowedHumans = MaxHumanPlayers;
            // room big enough for the biggest mode (Brawl 5), so the host can still change mode / player count after hosting;
            // the connection check (MaxHumanPlayers) keeps the real limit
            int maxConnections = Mathf.Max(0, MatchSessionData.MaxBrawlPlayers - 1);
            SetStatus("Creating relay allocation...");
            Allocation allocation = await WithTimeout(RelayService.Instance.CreateAllocationAsync(Mathf.Max(1, maxConnections)), 20000, "Creating the relay");
            string relayJoinCode = await WithTimeout(RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId), 20000, "Getting the join code");
            RelayJoinCode = relayJoinCode;

            var nm = NetworkManager.Singleton;
            var transport = nm.GetComponent<UnityTransport>();
            if (transport == null)
            {
                SetStatus("Error: UnityTransport not found on NetworkManager.");
                return;
            }

            transport.SetRelayServerData(
                allocation.RelayServer.IpV4,
                (ushort)allocation.RelayServer.Port,
                allocation.AllocationIdBytes,
                allocation.Key,
                allocation.ConnectionData
            );

            nm.NetworkConfig.ConnectionApproval = true;
            // Default is 10 s: a guest waiting for the host's manual Approve click would be kicked before the host can react.
            nm.NetworkConfig.ClientConnectionBufferTimeout = Mathf.Max(10, Mathf.RoundToInt(joinWaitSeconds));

            // Clear lobbies this player left behind (crashed / stopped sessions).
            try { await WithTimeout(CleanupMyLobbiesAsync(), 12000, "Lobby cleanup"); }
            catch (Exception ce) { Debug.LogWarning($"[HostSettingManager] {ce.Message}"); }

            // Every room gets a lobby (even without a custom code): guests join it as members, which is what lets
            // them pick a new host if this one leaves during the match.
            if (string.IsNullOrEmpty(hostedLobbyId))
            {
                try
                {
                    CreateLobbyOptions plain = new CreateLobbyOptions
                    {
                        IsPrivate = false,
                        Data = new Dictionary<string, DataObject>
                        {
                            { "relayJoinCode", new DataObject(DataObject.VisibilityOptions.Public, relayJoinCode, DataObject.IndexOptions.S2) }
                        }
                    };
                    Lobby l = await WithTimeout(LobbyService.Instance.CreateLobbyAsync($"Room_{relayJoinCode}", MatchSessionData.MaxBrawlPlayers, plain), 15000, "Creating the room");
                    hostedLobbyId = l.Id;
                    _ = LobbyHeartbeatLoopAsync(hostedLobbyId);
                }
                catch (Exception pe) { Debug.LogWarning($"[HostSettingManager] Room lobby not created (host migration unavailable): {pe.Message}"); }
            }

            // Host sends its name for approval of itself (never shown to anyone)
            nm.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(hostName);

            if (!nm.StartHost())
            {
                SetStatus("Failed to start Host.");
                return;
            }

            LobbyProfileSync.Begin();
            CurrentHostClientId = nm.LocalClientId;
            clientNames[nm.LocalClientId] = hostName;
            RoomPlayerState.RegisterKnownName(nm.LocalClientId, hostName);

            SetStatus($"Host Active ({allowedHumans}P + {BotCount}B) | Room Code: {RelayJoinCode}");

            // The host's lobby panel is NOT opened here: it appears only after the host presses Play on a map
            // (PrepareSceneForHostStart). Until then the host stays on the map selection screen.
            GameUIManager.Instance?.RefreshAllPlayerHUDs();
        }
        catch (Exception ex)
        {
            Debug.LogError($"[HostSettingManager] StartHost error: {ex}");
            SetStatus($"Host error: {ex.Message}");
        }
        finally
        {
            isBusy = false;
        }
    }

    public async Task JoinRoomAsync()
    {
        if (isBusy && Time.unscaledTime - busySince < 40f) { SetJoinStatus("Still working on the previous request..."); return; }
        isBusy = true;
        busySince = Time.unscaledTime;

        try
        {
            BindNetworkCallbacks();
            await WaitForShutdownAsync();
            RoomPlayerState.ClearAllCaches();

            TMP_InputField activeInput = GetActiveJoinInputField();
            string inputCode = activeInput != null ? activeInput.text.Trim().ToUpperInvariant() : "";
            if (string.IsNullOrEmpty(inputCode))
            {
                SetJoinStatus("Please enter a Room Code.");
                return;
            }

            string playerName = !string.IsNullOrWhiteSpace(MatchSessionData.PlayerName)
                ? MatchSessionData.PlayerName.Trim()
                : "Player";
            MatchSessionData.PlayerName = playerName;

            SetJoinStatus($"Connecting to room '{inputCode}'...");
            await WithTimeout(EnsureUnityServicesSignedInAsync(), 20000, "Signing in to Unity services");

            // 1) Is it a custom room code? (works for ANY length, incl. exactly 6 chars)
            string resolvedRelayCode = "";
            for (int attempt = 0; attempt < 3 && string.IsNullOrEmpty(resolvedRelayCode); attempt++)
            {
                if (attempt > 0) { SetJoinStatus($"Looking for room '{inputCode}'... ({attempt + 1}/3)"); await Task.Delay(1200); }
                resolvedRelayCode = await ResolveCustomRoomCodeToRelayCodeAsync(inputCode);
            }

            if (!string.IsNullOrEmpty(resolvedRelayCode))
            {
                CustomRoomCode = inputCode;
            }
            else
            {
                // 2) Otherwise treat it as a raw Relay join code (6-12 chars from the Relay alphabet only)
                const string relayAlphabet = "6789BCDFGHJKLMNPQRTW";
                bool looksLikeRelayCode = inputCode.Length >= 6 && inputCode.Length <= 12;
                foreach (char ch in inputCode) if (relayAlphabet.IndexOf(ch) < 0) { looksLikeRelayCode = false; break; }

                if (!looksLikeRelayCode)
                {
                    SetJoinStatus($"Room '{inputCode}' not found. The host may have closed the room, or the code is wrong.");
                    return;
                }
                resolvedRelayCode = inputCode;
                lastResolvedLobbyId = await FindLobbyIdByRelayCodeAsync(inputCode);
            }

            activeJoinedCode = inputCode;
            JoinAllocation joinAllocation = await WithTimeout(RelayService.Instance.JoinAllocationAsync(resolvedRelayCode), 20000, "Joining the relay");

            var nm = NetworkManager.Singleton;
            var transport = nm.GetComponent<UnityTransport>();
            if (transport == null)
            {
                SetJoinStatus("Error: UnityTransport not found on NetworkManager.");
                return;
            }

            transport.SetRelayServerData(
                joinAllocation.RelayServer.IpV4,
                (ushort)joinAllocation.RelayServer.Port,
                joinAllocation.AllocationIdBytes,
                joinAllocation.Key,
                joinAllocation.ConnectionData,
                joinAllocation.HostConnectionData
            );

            byte[] payload = Encoding.UTF8.GetBytes(playerName);
            nm.NetworkConfig.ConnectionData = payload;
            // MUST match the host. Netcode compares this flag in its config check; if the guest's NetworkManager has it
            // OFF while the host turned it ON, the host drops the guest immediately and no approval popup ever appears.
            nm.NetworkConfig.ConnectionApproval = true;
            nm.NetworkConfig.ClientConnectionBufferTimeout = Mathf.Max(10, Mathf.RoundToInt(joinWaitSeconds));

            if (!nm.StartClient())
            {
                SetJoinStatus("Failed to start Client.");
                return;
            }

            LobbyProfileSync.Begin();
            HostMigrationManager.Ensure().BeginAsClient(lastResolvedLobbyId);
            SetJoinStatus($"Join request sent ({resolvedRelayCode}). Waiting for Host approval...");
        }
        catch (Exception ex)
        {
            Debug.LogError($"[HostSettingManager] JoinRoom error: {ex}");
            SetJoinStatus($"Join failed: {ex.Message}");
        }
        finally
        {
            isBusy = false;
        }
    }

    private string lastResolvedLobbyId = "";

    /// <summary>Best effort: the room lobby that belongs to a raw Relay code (needed for host migration).</summary>
    private async Task<string> FindLobbyIdByRelayCodeAsync(string relayCode)
    {
        try
        {
            QueryLobbiesOptions q = new QueryLobbiesOptions
            {
                Count = 5,
                Filters = new List<QueryFilter> { new QueryFilter(QueryFilter.FieldOptions.S2, relayCode, QueryFilter.OpOptions.EQ) }
            };
            QueryResponse r = await WithTimeout(LobbyService.Instance.QueryLobbiesAsync(q), 8000, "Room lookup");
            if (r != null && r.Results != null && r.Results.Count > 0) return r.Results[0].Id;
        }
        catch (Exception) { }
        return "";
    }

    private async Task<string> ResolveCustomRoomCodeToRelayCodeAsync(string customCode)
    {
        lastResolvedLobbyId = "";
        try
        {
            QueryLobbiesOptions queryOptions = new QueryLobbiesOptions
            {
                Count = 20,
                Filters = new List<QueryFilter>
                {
                    new QueryFilter(
                        field: QueryFilter.FieldOptions.S1,
                        op: QueryFilter.OpOptions.EQ,
                        value: customCode
                    )
                }
            };

            QueryResponse result = await WithTimeout(LobbyService.Instance.QueryLobbiesAsync(queryOptions), 12000, "Room lookup");
            if (result != null && result.Results != null && result.Results.Count > 0)
            {
                Lobby matched = result.Results[0];
                lastResolvedLobbyId = matched.Id;
                if (matched.Data != null && matched.Data.TryGetValue("relayJoinCode", out DataObject relayObj) &&
                    !string.IsNullOrEmpty(relayObj.Value))
                {
                    return relayObj.Value.Trim().ToUpperInvariant();
                }
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[HostSettingManager] Custom code lookup failed: {ex.Message}");
        }

        return "";
    }

    // Async loop instead of a coroutine: it keeps running even if this GameObject is deactivated.
    // A lobby that misses its heartbeat for ~30 s disappears, and then nobody can join the custom code any more.
    private async Task LobbyHeartbeatLoopAsync(string lobbyId)
    {
        while (!string.IsNullOrEmpty(lobbyId) && lobbyId == hostedLobbyId)
        {
            await Task.Delay(12000);
            if (string.IsNullOrEmpty(lobbyId) || lobbyId != hostedLobbyId) return;
            try { await LobbyService.Instance.SendHeartbeatPingAsync(lobbyId); }
            catch (Exception e) { Debug.LogWarning($"[HostSettingManager] Heartbeat failed: {e.Message}"); }
        }
    }

    private async Task CleanupMyLobbiesAsync()
    {
        try
        {
            List<string> ids = await LobbyService.Instance.GetJoinedLobbiesAsync();
            if (ids == null) return;
            foreach (string id in ids)
            {
                try { await LobbyService.Instance.DeleteLobbyAsync(id); }
                catch (Exception) { }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[HostSettingManager] Lobby cleanup skipped: {e.Message}");
        }
    }

    private void HandleConnectionApproval(
        NetworkManager.ConnectionApprovalRequest request,
        NetworkManager.ConnectionApprovalResponse response)
    {
        Debug.Log($"[HostSettingManager] Join request received from client {request.ClientNetworkId}.");

        string applicantName = "Guest";
        if (request.Payload != null && request.Payload.Length > 0)
        {
            string decoded = Encoding.UTF8.GetString(request.Payload).Trim();
            if (!string.IsNullOrEmpty(decoded))
            {
                applicantName = decoded;
            }
        }

        if (NetworkManager.Singleton != null && request.ClientNetworkId == NetworkManager.Singleton.LocalClientId)
        {
            clientNames[request.ClientNetworkId] = applicantName;
            response.Approved = true;
            response.CreatePlayerObject = true;
            response.Pending = false;
            return;
        }

        if (matchStarted)
        {
            response.Approved = false;
            response.CreatePlayerObject = false;
            response.Reason = "The match has already started.";
            response.Pending = false;
            return;
        }

        RoomPlayerState.RegisterKnownName(request.ClientNetworkId, applicantName);

        int currentConnected = NetworkManager.Singleton != null
            ? NetworkManager.Singleton.ConnectedClientsIds.Count
            : 1;
        if (currentConnected >= MaxHumanPlayers)
        {
            response.Approved = false;
            response.CreatePlayerObject = false;
            response.Reason = $"Room is full for selected mode ({MaxHumanPlayers} human player(s)).";
            response.Pending = false;
            return;
        }

        response.Pending = true;
        response.CreatePlayerObject = true;

        pendingApprovals.Enqueue(new PendingJoinRequest
        {
            clientId = request.ClientNetworkId,
            playerName = applicantName,
            response = response
        });

        ShowNextApprovalIfIdle();
    }

    private void ShowNextApprovalIfIdle()
    {
        if (isApprovalActive || pendingApprovals.Count == 0) return;

        currentApproval = pendingApprovals.Dequeue();
        isApprovalActive = true;
        approvalShownAt = Time.unscaledTime;

        string msg = $"Player '{currentApproval.playerName}' (ID: {currentApproval.clientId}) wants to join the room.";
        SetStatus(msg);

        if (approvalPanel == null)
        {
            Debug.LogError("[HostSettingManager] 'Approval Panel' is not assigned, so no popup can show. Auto-approving this guest.");
            ApproveCurrentRequest();
            return;
        }

        if (approvalPanel != null)
        {
            approvalPanel.SetActive(true);
            approvalPanel.transform.SetAsLastSibling();

            // Draw above the lobby panel even if the popup sits under a different parent.
            Canvas c = approvalPanel.GetComponent<Canvas>();
            if (c == null) c = approvalPanel.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = 500;
            if (approvalPanel.GetComponent<UnityEngine.UI.GraphicRaycaster>() == null)
                approvalPanel.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        }

        if (approvalMessageText != null)
        {
            approvalMessageText.text = msg;
        }
    }

    public void ApproveCurrentRequest()
    {
        if (!isApprovalActive) return;

        clientNames[currentApproval.clientId] = currentApproval.playerName;
        if (currentApproval.response != null)
        {
            currentApproval.response.Approved = true;
            currentApproval.response.CreatePlayerObject = true;
            currentApproval.response.Pending = false;
        }

        SetStatus($"Approved '{currentApproval.playerName}' to join.");
        FinishApprovalStep();
    }

    public void RejectCurrentRequest()
    {
        if (!isApprovalActive) return;

        if (currentApproval.response != null)
        {
            currentApproval.response.Approved = false;
            currentApproval.response.CreatePlayerObject = false;
            currentApproval.response.Reason = "Host declined the join request.";
            currentApproval.response.Pending = false;
        }

        SetStatus($"Declined '{currentApproval.playerName}'.");
        FinishApprovalStep();
    }

    private void FinishApprovalStep()
    {
        isApprovalActive = false;

        if (pendingApprovals.Count > 0)
        {
            ShowNextApprovalIfIdle();
        }
        else if (approvalPanel != null)
        {
            approvalPanel.SetActive(false);
        }
    }

    private void HandleClientConnected(ulong clientId)
    {
        string pName = GetPlayerNameForClient(clientId);
        SetStatus($"Connected: {pName} (ID: {clientId})");

        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsClient && !nm.IsHost && clientId == nm.LocalClientId)
        {
            EnterLobbyView(activeJoinedCode);
        }

        lobbyDirty = true;
        RefreshLobbyUI();
        RefreshLobby3DModels();
        GameUIManager.Instance?.RefreshAllPlayerHUDs();
    }

    private void HandleClientDisconnected(ulong clientId)
    {
        var nmLocal = NetworkManager.Singleton;
        if (nmLocal != null && !nmLocal.IsServer && clientId == nmLocal.LocalClientId)
        {
            // I was kicked / host closed / join was declined
            string reason = nmLocal.DisconnectReason;
            Debug.LogWarning($"[HostSettingManager] Disconnected from host. Reason: '{reason}'");
            HideLobbyView();
            string msg = string.IsNullOrEmpty(reason) ? "The host left. The room was closed." : reason;
            SetJoinStatus(msg);
            RoomPlayerState.ClearAllCaches();
            HostMigrationManager.NotifyLeavingMatch();

            // In a running match: go back to the menu (the host's game is gone).
            if (!NetworkGameState.LeavingNow && SceneManager.GetActiveScene().name != menuSceneName)
            {
                NetworkGameState.PendingMenuMessage = msg;
                NetworkGameState.LeaveMatchToMenu(menuSceneName);
            }
            return;
        }

        if (clientNames.TryGetValue(clientId, out string pName))
        {
            SetStatus($"Disconnected: {pName}");
            SetJoinStatus($"Disconnected: {pName}");
            clientNames.Remove(clientId);
        }
        else
        {
            SetStatus($"Client {clientId} disconnected.");
            SetJoinStatus($"Could not connect or disconnected (Client {clientId}).");
        }

        RefreshLobbyUI();
        RefreshLobby3DModels();
        GameUIManager.Instance?.RefreshAllPlayerHUDs();
    }

    public string GetPlayerNameForClient(ulong clientId)
    {
        if (clientNames.TryGetValue(clientId, out string name) && !string.IsNullOrWhiteSpace(name))
        {
            return name;
        }

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>();
        if (states != null)
        {
            foreach (var st in states)
            {
                if (st != null && st.IsSpawned && st.OwnerClientId == clientId)
                {
                    string netName = st.NetworkPlayerName.Value.ToString().Trim();
                    if (!string.IsNullOrEmpty(netName))
                    {
                        return netName;
                    }
                }
            }
        }

        return clientId == 0 ? "Host" : $"Player {clientId + 1}";
    }

    private Coroutine copyFeedbackRoutine;

    public void CopyCurrentRoomCode()
    {
        // Friends type the custom code if there is one; otherwise the relay code.
        string codeToCopy = !string.IsNullOrEmpty(CustomRoomCode) ? CustomRoomCode : RelayJoinCode;
        if (string.IsNullOrEmpty(codeToCopy)) codeToCopy = activeJoinedCode;

        if (string.IsNullOrEmpty(codeToCopy))
        {
            SetStatus("No room code yet. Start a host or join a room first.");
            return;
        }

        GUIUtility.systemCopyBuffer = codeToCopy;

        string previous = statusText != null ? statusText.text : "";
        SetStatus($"Room code copied: {codeToCopy}");
        if (copyFeedbackRoutine != null) StopCoroutine(copyFeedbackRoutine);
        copyFeedbackRoutine = StartCoroutine(RestoreStatusAfterCopy(previous, 2f));
    }

    private System.Collections.IEnumerator RestoreStatusAfterCopy(string previous, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        copyFeedbackRoutine = null;
        if (statusText != null && statusText.text.StartsWith("Room code copied")) statusText.text = previous;
    }

    private void SetJoinStatus(string msg)
    {
        if (joinStatusText != null)
        {
            joinStatusText.text = msg;
        }
        SetStatus(msg);
    }

    public static string StartingIpTooLowMessage => $"Starting IP too low, need at least {MatchSessionData.MinStartingIP} IP";

    /// <summary>Shows a message in the lobby status text (used by the Host Settings popup).</summary>
    public void ShowMessage(string msg) { SetStatus(msg); }

    private bool StartingIpTextIsValid()
    {
        if (startingIpInput == null) return true;
        return int.TryParse(startingIpInput.text.Trim(), out int v) && v >= MatchSessionData.MinStartingIP;
    }

    /// <summary>Returns false (and writes the warning into the status text) when Starting IP is below the minimum.</summary>
    public bool ValidateStartingIpUI()
    {
        if (StartingIpTextIsValid()) { ClearStartingIpErrorIfValid(); return true; }
        SetStatus(StartingIpTooLowMessage);
        return false;
    }

    public void ClearStartingIpErrorIfValid()
    {
        if (statusText != null && statusText.text == StartingIpTooLowMessage && StartingIpTextIsValid())
            SetStatus("Ready. Click Host to get a room code, or click Join Room.");
    }

    public void SetStatus(string msg)
    {
        if (statusText != null)
        {
            statusText.text = msg;
        }
        Debug.Log($"[HostSettingManager] {msg}");
    }
}


/// <summary>Tiny helper that ticks HostSettingManager even when the manager's own GameObject is inactive.</summary>
public class HostSettingRunner : MonoBehaviour
{
    public HostSettingManager owner;
    private void Update() { if (owner != null) owner.RunnerTick(); }
}