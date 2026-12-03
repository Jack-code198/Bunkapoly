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
    public TMP_InputField customRoomCodeInput;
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
    public string emptySlotLabel = "Waiting...";

    [Header("Start Rules")]
    [Tooltip("Host can only start when every other player pressed Ready (CS / PUBG style).")]
    public bool requireAllReady = true;
    public string menuSceneName = "MapSelection";
    public string defaultMapScene = "MainGame";

    [Header("Host Approval Popup")]
    public GameObject approvalPanel;
    public TextMeshProUGUI approvalMessageText;
    public Button approveButton;
    public Button rejectButton;

    [Header("Game Settings (Compatible with MapSelectionMenuUI)")]
    public TMP_InputField startingIpInput;
    public Slider rollTimeSlider;
    public TMP_Dropdown startingIPDropdown;
    public int defaultStartingIP = 2050;
    public int defaultRollTimeSeconds = 60;
    public int maxPlayers = 4;

    public int StartingIP { get; private set; }
    public int RollTimeSeconds { get; private set; }
    public int MaxHumanPlayers => Mathf.Clamp(MatchSessionData.TargetHumanCount, 1, Mathf.Max(1, maxPlayers));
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
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);

        StartingIP = MatchSessionData.StartingIP > 0 ? MatchSessionData.StartingIP : defaultStartingIP;
        RollTimeSeconds = MatchSessionData.RollTimeLimit > 0 ? Mathf.RoundToInt(MatchSessionData.RollTimeLimit) : defaultRollTimeSeconds;

        if (approvalPanel != null) approvalPanel.SetActive(false);
        if (joinRoomPanel != null) joinRoomPanel.SetActive(false);
        if (lobbyPanel != null) lobbyPanel.SetActive(false);
        if (joinStatusText != null) joinStatusText.text = "";

        if (startHostButton != null)
        {
            startHostButton.onClick.RemoveAllListeners();
            startHostButton.onClick.AddListener(() => _ = StartHostAsync());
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

        if (startingIPDropdown != null)
        {
            startingIPDropdown.onValueChanged.RemoveAllListeners();
            startingIPDropdown.onValueChanged.AddListener(_ => ReadAllSettings());
        }
    }

    private void OnEnable()
    {
        RoomPlayerState.OnAnyPlayerStateUpdated += HandleAnyPlayerStateUpdated;
        SceneManager.sceneLoaded += HandleSceneLoaded;
    }

    private void OnDisable()
    {
        RoomPlayerState.OnAnyPlayerStateUpdated -= HandleAnyPlayerStateUpdated;
        SceneManager.sceneLoaded -= HandleSceneLoaded;
    }

    // Many network variables can change in one frame; refresh the lobby once per frame at most.
    private void HandleAnyPlayerStateUpdated() { lobbyDirty = true; }

    private void LateUpdate()
    {
        if (!lobbyDirty) return;
        lobbyDirty = false;
        RefreshLobbyUI();
        RefreshLobby3DModels();
        FindAnyObjectByType<MapSelectionMenuUI>()?.RefreshPlayerListUI();
    }

    private void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // Entering the match scene (host and clients alike): the lobby is over.
        if (scene.name != menuSceneName && scene.name != gameObject.scene.name)
        {
            ClearLobbyModels();
            if (lobbyPanel != null) lobbyPanel.SetActive(false);
            if (joinRoomPanel != null) joinRoomPanel.SetActive(false);
        }
    }

    private void Start()
    {
        ReadAllSettings();
        BindNetworkCallbacks();
        SetStatus("Ready. Enter a custom room code to Host, or click Join Room.");
    }

    private void OnDestroy()
    {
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
        string lobbyToDelete = hostedLobbyId;
        hostedLobbyId = "";
        if (heartbeatRoutine != null) { StopCoroutine(heartbeatRoutine); heartbeatRoutine = null; }

        var nm = NetworkManager.Singleton;
        if (nm != null && nm.IsListening) nm.Shutdown();

        HideLobbyView();
        activeJoinedCode = "";
        RelayJoinCode = "";
        CustomRoomCode = "";
        SetStatus("Left the room.");

        if (!string.IsNullOrEmpty(lobbyToDelete))
        {
            try { await LobbyService.Instance.DeleteLobbyAsync(lobbyToDelete); }
            catch (Exception e) { Debug.LogWarning($"[HostSettingManager] Delete lobby failed: {e.Message}"); }
        }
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
        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
        if (states == null) return;
        foreach (var st in states)
        {
            if (st != null && st.IsSpawned && st.IsOwner)
            {
                st.SetReadyState(!st.NetworkIsReady.Value);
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
            foreach (RoomPlayerState st in FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None))
            {
                if (st == null || !st.IsSpawned) continue;
                if (st.OwnerClientId == CurrentHostClientId) continue;
                if (!st.NetworkIsReady.Value)
                {
                    SetStatus($"Waiting for {GetPlayerNameForClient(st.OwnerClientId)} to be ready.");
                    return;
                }
            }
        }

        string targetScene = !string.IsNullOrWhiteSpace(pendingSceneName)
            ? pendingSceneName
            : (FindAnyObjectByType<MapSelectionMenuUI>()?.japanSceneName ?? defaultMapScene);

        ReadAllSettings();
        _ = LockLobbyAsync();
        EnterMapScene(targetScene);
    }

    private async Task LockLobbyAsync()
    {
        if (string.IsNullOrEmpty(hostedLobbyId)) return;
        try
        {
            await LobbyService.Instance.UpdateLobbyAsync(hostedLobbyId, new UpdateLobbyOptions { IsLocked = true });
        }
        catch (Exception e) { Debug.LogWarning($"[HostSettingManager] Lock lobby failed: {e.Message}"); }
    }

    /// <summary>Called by MapSelectionMenuUI when a map card is pressed.</summary>
    public void OnMapChosen(string sceneName)
    {
        ReadAllSettings();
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

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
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
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"Status: {role} | Players: {connectedCount}/{MaxHumanPlayers}");
            foreach (var st in activeStates)
            {
                string pName = st.NetworkPlayerName.Value.ToString();
                if (string.IsNullOrWhiteSpace(pName)) pName = GetPlayerNameForClient(st.OwnerClientId);
                string tag = st.OwnerClientId == CurrentHostClientId ? "[HOST]" : (st.NetworkIsReady.Value ? "[READY]" : "[WAITING]");
                sb.AppendLine($"• {pName} {tag}");
            }
            lobbyInfoText.text = sb.ToString();
        }

        // Slot cards: host first (lowest clientId), others after
        int slotCount = Mathf.Max(
            lobbySlotRoots != null ? lobbySlotRoots.Length : 0,
            Mathf.Max(lobbySlotNameTexts != null ? lobbySlotNameTexts.Length : 0,
                      lobbySlotAvatarImages != null ? lobbySlotAvatarImages.Length : 0));
        for (int i = 0; i < slotCount; i++)
        {
            RoomPlayerState st = i < activeStates.Count ? activeStates[i] : null;

            if (lobbySlotRoots != null && i < lobbySlotRoots.Length && lobbySlotRoots[i] != null)
                lobbySlotRoots[i].SetActive(true);

            if (lobbySlotNameTexts != null && i < lobbySlotNameTexts.Length && lobbySlotNameTexts[i] != null)
            {
                string n = st == null ? emptySlotLabel : st.NetworkPlayerName.Value.ToString();
                if (st != null && string.IsNullOrWhiteSpace(n)) n = GetPlayerNameForClient(st.OwnerClientId);
                lobbySlotNameTexts[i].text = n;
            }

            if (lobbySlotStatusTexts != null && i < lobbySlotStatusTexts.Length && lobbySlotStatusTexts[i] != null)
            {
                lobbySlotStatusTexts[i].text = st == null ? "" :
                    (st.OwnerClientId == CurrentHostClientId ? "HOST" : (st.NetworkIsReady.Value ? "READY" : "WAITING"));
            }

            if (lobbySlotAvatarImages != null && i < lobbySlotAvatarImages.Length && lobbySlotAvatarImages[i] != null)
            {
                Sprite sp = null;
                if (st != null)
                {
                    sp = st.IsOwner ? MatchSessionData.GetAvatarSprite() : RoomPlayerState.GetSyncedAvatarForClient(st.OwnerClientId);
                    if (sp == null) sp = MatchSessionData.defaultAvatarSprite;
                }
                else sp = emptyAvatarSprite;

                lobbySlotAvatarImages[i].sprite = sp;
                lobbySlotAvatarImages[i].enabled = sp != null;
                lobbySlotAvatarImages[i].color = st == null ? new Color(1, 1, 1, 0.35f) : Color.white;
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

    private void RefreshLobby3DModels()
    {
        if (lobbyModelSlots == null || lobbyModelSlots.Length == 0) return;
        if (lobbyCharacterPrefabs == null || lobbyCharacterPrefabs.Length == 0) return;

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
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
            StartingIP = inputIp;
            MatchSessionData.StartingIP = inputIp;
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
                StartingIP = parsed;
                MatchSessionData.StartingIP = parsed;
            }
        }
        else if (MatchSessionData.StartingIP > 0)
        {
            StartingIP = MatchSessionData.StartingIP;
        }
        else
        {
            StartingIP = defaultStartingIP;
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

        if (customRoomCodeInput != null && !string.IsNullOrWhiteSpace(customRoomCodeInput.text))
        {
            CustomRoomCode = customRoomCodeInput.text.Trim().ToUpperInvariant();
        }
    }

    public void PrepareSceneForHostStart(string sceneName)
    {
        pendingSceneName = sceneName;
        EnterLobbyView(RoomCode);
    }

    public void EnterMapScene(string sceneName)
    {
        if (string.IsNullOrWhiteSpace(sceneName)) return;
        ReadAllSettings();
        HideLobbyView();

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

        nm.ConnectionApprovalCallback -= HandleConnectionApproval;
        nm.ConnectionApprovalCallback += HandleConnectionApproval;

        nm.OnClientConnectedCallback -= HandleClientConnected;
        nm.OnClientConnectedCallback += HandleClientConnected;

        nm.OnClientDisconnectCallback -= HandleClientDisconnected;
        nm.OnClientDisconnectCallback += HandleClientDisconnected;
    }

    private void UnbindNetworkCallbacks()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null) return;

        nm.ConnectionApprovalCallback -= HandleConnectionApproval;
        nm.OnClientConnectedCallback -= HandleClientConnected;
        nm.OnClientDisconnectCallback -= HandleClientDisconnected;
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

    public async Task StartHostAsync()
    {
        if (isBusy) return;
        isBusy = true;

        try
        {
            BindNetworkCallbacks();
            ReadAllSettings();

            string hostName = !string.IsNullOrWhiteSpace(MatchSessionData.PlayerName)
                ? MatchSessionData.PlayerName.Trim()
                : "Host";
            MatchSessionData.PlayerName = hostName;

            string rawCustomCode = customRoomCodeInput != null ? customRoomCodeInput.text.Trim().ToUpperInvariant() : "";
            CustomRoomCode = rawCustomCode;

            SetStatus("Initializing Relay & starting Host...");

            await EnsureUnityServicesSignedInAsync();

            int allowedHumans = MaxHumanPlayers;
            int maxConnections = Mathf.Max(0, allowedHumans - 1);
            Allocation allocation = await RelayService.Instance.CreateAllocationAsync(Mathf.Max(1, maxConnections));
            string relayJoinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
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

            if (!string.IsNullOrEmpty(CustomRoomCode))
            {
                if (CustomRoomCode.Length < 3 || CustomRoomCode.Length > 16)
                {
                    SetStatus("Custom room code must be 3-16 characters.");
                    return;
                }

                // Refuse a code that is already taken
                string existing = await ResolveCustomRoomCodeToRelayCodeAsync(CustomRoomCode);
                if (!string.IsNullOrEmpty(existing))
                {
                    SetStatus($"Room code '{CustomRoomCode}' is already in use. Pick another one.");
                    return;
                }

                try
                {
                    CreateLobbyOptions options = new CreateLobbyOptions
                    {
                        IsPrivate = false,
                        Data = new Dictionary<string, DataObject>
                        {
                            { "customRoomCode", new DataObject(DataObject.VisibilityOptions.Public, CustomRoomCode, DataObject.IndexOptions.S1) },
                            { "relayJoinCode", new DataObject(DataObject.VisibilityOptions.Public, relayJoinCode) }
                        }
                    };

                    Lobby createdLobby = await LobbyService.Instance.CreateLobbyAsync(
                        $"Room_{CustomRoomCode}",
                        Mathf.Max(1, allowedHumans),
                        options
                    );
                    hostedLobbyId = createdLobby.Id;

                    if (heartbeatRoutine != null) StopCoroutine(heartbeatRoutine);
                    heartbeatRoutine = StartCoroutine(LobbyHeartbeatCoroutine(hostedLobbyId));
                }
                catch (Exception lobbyEx)
                {
                    // Custom code can't work without the lobby entry: fall back to the relay code and say so.
                    Debug.LogWarning($"[HostSettingManager] Lobby register failed: {lobbyEx.Message}");
                    CustomRoomCode = "";
                    SetStatus("Custom code unavailable (lobby service error). Use the Relay code instead.");
                }
            }

            // Host sends its name for approval of itself (never shown to anyone)
            nm.NetworkConfig.ConnectionData = Encoding.UTF8.GetBytes(hostName);

            if (!nm.StartHost())
            {
                SetStatus("Failed to start Host.");
                return;
            }

            CurrentHostClientId = nm.LocalClientId;
            clientNames[nm.LocalClientId] = hostName;

            if (!string.IsNullOrEmpty(CustomRoomCode))
            {
                SetStatus($"Host Active ({allowedHumans}P + {BotCount}B) | Custom Code: {CustomRoomCode} | Relay Code: {RelayJoinCode}");
            }
            else
            {
                SetStatus($"Host Active ({allowedHumans}P + {BotCount}B) | Room Code: {RelayJoinCode}");
            }

            EnterLobbyView(RoomCode);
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
        if (isBusy) return;
        isBusy = true;

        try
        {
            BindNetworkCallbacks();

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
            await EnsureUnityServicesSignedInAsync();

            // 1) Is it a custom room code? (works for ANY length, incl. exactly 6 chars)
            string resolvedRelayCode = await ResolveCustomRoomCodeToRelayCodeAsync(inputCode);
            if (!string.IsNullOrEmpty(resolvedRelayCode))
            {
                CustomRoomCode = inputCode;
            }
            else
            {
                // 2) Otherwise treat it as a raw Relay join code (always 6 chars)
                if (inputCode.Length != 6)
                {
                    SetJoinStatus($"Room '{inputCode}' not found. Check the room code and try again.");
                    return;
                }
                resolvedRelayCode = inputCode;
            }

            activeJoinedCode = inputCode;
            JoinAllocation joinAllocation = await RelayService.Instance.JoinAllocationAsync(resolvedRelayCode);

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

            if (!nm.StartClient())
            {
                SetJoinStatus("Failed to start Client.");
                return;
            }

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

    private async Task<string> ResolveCustomRoomCodeToRelayCodeAsync(string customCode)
    {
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

            QueryResponse result = await LobbyService.Instance.QueryLobbiesAsync(queryOptions);
            if (result != null && result.Results != null && result.Results.Count > 0)
            {
                Lobby matched = result.Results[0];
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

    private IEnumerator LobbyHeartbeatCoroutine(string lobbyId)
    {
        WaitForSeconds wait = new WaitForSeconds(15f);
        while (!string.IsNullOrEmpty(lobbyId) && lobbyId == hostedLobbyId)
        {
            yield return wait;
            if (string.IsNullOrEmpty(lobbyId) || lobbyId != hostedLobbyId) yield break;
            _ = LobbyService.Instance.SendHeartbeatPingAsync(lobbyId);
        }
    }

    private void HandleConnectionApproval(
        NetworkManager.ConnectionApprovalRequest request,
        NetworkManager.ConnectionApprovalResponse response)
    {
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

        string msg = $"Player '{currentApproval.playerName}' (ID: {currentApproval.clientId}) wants to join the room.";
        SetStatus(msg);

        if (approvalPanel != null)
        {
            approvalPanel.SetActive(true);
            approvalPanel.transform.SetAsLastSibling();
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
            HideLobbyView();
            SetJoinStatus(string.IsNullOrEmpty(reason) ? "Disconnected from the room." : reason);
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

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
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

    public void CopyCurrentRoomCode()
    {
        // Friends type the custom code if there is one; otherwise the relay code.
        string codeToCopy = !string.IsNullOrEmpty(CustomRoomCode)
            ? CustomRoomCode
            : RelayJoinCode;

        if (!string.IsNullOrEmpty(codeToCopy))
        {
            GUIUtility.systemCopyBuffer = codeToCopy;
            SetStatus($"Copied Room Code: {codeToCopy}");
        }
    }

    private void SetJoinStatus(string msg)
    {
        if (joinStatusText != null)
        {
            joinStatusText.text = msg;
        }
        SetStatus(msg);
    }

    private void SetStatus(string msg)
    {
        if (statusText != null)
        {
            statusText.text = msg;
        }
        Debug.Log($"[HostSettingManager] {msg}");
    }
}