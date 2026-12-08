using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One per connected human (spawned as the NetworkManager player object). Replicates lobby profile:
/// name, model, ready flag (tiny NetworkVariables) and the custom avatar (sent ONCE as a single compressed
/// JPG blob, never per byte). Late joiners ask the server for the avatars they missed.
/// </summary>
public class RoomPlayerState : NetworkBehaviour
{
    public static event Action OnAnyPlayerStateUpdated;

    private static readonly Dictionary<ulong, byte[]> syncedAvatarBytesByClient = new Dictionary<ulong, byte[]>();
    private static readonly Dictionary<ulong, Sprite> syncedAvatarSpriteByClient = new Dictionary<ulong, Sprite>();
    private static readonly Dictionary<ulong, Texture2D> syncedAvatarTexByClient = new Dictionary<ulong, Texture2D>();

    private const int MaxAvatarBytes = 40 * 1024;

    // Names live in a static table so they survive the lobby -> match scene change on every peer
    // (the in-game seat list, HUD and trade panel read them even if the player objects were rebuilt).
    private static readonly Dictionary<ulong, string> knownNames = new Dictionary<ulong, string>();

    public static void RegisterKnownName(ulong clientId, string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return;
        knownNames[clientId] = playerName.Trim();
    }

    public static string GetKnownName(ulong clientId)
    {
        string fromLobby = LobbyProfileSync.GetName(clientId);
        if (!string.IsNullOrWhiteSpace(fromLobby)) return fromLobby;
        return knownNames.TryGetValue(clientId, out string n) ? n : "";
    }

    /// <summary>Lets LobbyProfileSync tell the UI that a name / avatar changed.</summary>
    public static void NotifyExternalUpdate() { OnAnyPlayerStateUpdated?.Invoke(); }

    /// <summary>Forget every cached name / avatar (call when a session ends or a new one starts).</summary>
    public static void ClearAllCaches()
    {
        knownNames.Clear();
        LobbyProfileSync.Clear();
        foreach (var kv in syncedAvatarSpriteByClient) if (kv.Value != null) Destroy(kv.Value);
        foreach (var kv in syncedAvatarTexByClient) if (kv.Value != null) Destroy(kv.Value);
        syncedAvatarSpriteByClient.Clear();
        syncedAvatarTexByClient.Clear();
        syncedAvatarBytesByClient.Clear();
    }

    [Header("Default Local Values")]
    public string playerNamePrefsKey = "PlayerName";
    public string avatarIndexPrefsKey = "AvatarIndex";
    public string fallbackPlayerName = "Player";
    public int fallbackAvatarIndex = 0;

    [Header("Lobby Ready & Model")]
    public int selectedModelIndex = 0;
    public bool isReady = false;

    public NetworkVariable<FixedString64Bytes> NetworkPlayerName = new NetworkVariable<FixedString64Bytes>(
        new FixedString64Bytes("Player"), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public NetworkVariable<int> NetworkAvatarIndex = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public NetworkVariable<int> NetworkModelIndex = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public NetworkVariable<bool> NetworkIsReady = new NetworkVariable<bool>(
        false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    /// <summary>Colour (index in CharacterLibrary palette) this player locked in on the character-selection screen. -1 = none yet.</summary>
    public NetworkVariable<int> NetworkColorIndex = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // Host's match rules, so guests can show the same bot slots in the lobby.
    public NetworkVariable<int> NetworkRoomBots = new NetworkVariable<int>(
        0, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public NetworkVariable<int> NetworkRoomHumans = new NetworkVariable<int>(
        4, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    private string lastProfileSignature = "";
    private string lastAvatarPath = "\u0001";   // sentinel: forces the first avatar send
    private byte[] serverAvatarBytes;           // server copy (so late joiners can be served)
    private bool serverGotProfile;

    // Server sets this to the received avatar size (-1 = nothing received yet). The owner uses it as an acknowledgement.
    public NetworkVariable<int> avatarAckBytes = new NetworkVariable<int>(
        -1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        NetworkPlayerName.OnValueChanged += HandleNameChanged;
        NetworkAvatarIndex.OnValueChanged += HandleAvatarIndexChanged;
        NetworkModelIndex.OnValueChanged += HandleModelIndexChanged;
        NetworkIsReady.OnValueChanged += HandleReadyChanged;
        MatchSessionData.OnProfileUpdated += HandleLocalProfileUpdated;
        SceneManager.sceneLoaded += HandleSceneLoadedResend;

        selectedModelIndex = NetworkModelIndex.Value;
        isReady = NetworkIsReady.Value;
        RegisterKnownName(OwnerClientId, NetworkPlayerName.Value.ToString());

        if (IsServer)
        {
            NetworkRoomBots.Value = MatchSessionData.BotCount;
            NetworkRoomHumans.Value = MatchSessionData.TargetHumanCount;
        }

        NetworkRoomBots.OnValueChanged += HandleRoomRulesChanged;
        NetworkRoomHumans.OnValueChanged += HandleRoomRulesChanged;

        if (IsOwner)
        {
            lastProfileSignature = "";
            lastAvatarPath = "\u0001";
            PushLocalProfileToNetwork(force: true);
            if (!IsServer) StartCoroutine(OwnerRetryLoop());
        }
        else
        {
            // I just learned about someone else's state: ask the server for their avatar.
            RequestAvatarServerRpc();
            // Server: if this client's profile never arrived, pull it from them (server -> owner always works).
            if (IsServer) StartCoroutine(ServerPullLoop());
        }

        OnAnyPlayerStateUpdated?.Invoke();
    }

    public override void OnNetworkDespawn()
    {
        NetworkPlayerName.OnValueChanged -= HandleNameChanged;
        NetworkAvatarIndex.OnValueChanged -= HandleAvatarIndexChanged;
        NetworkModelIndex.OnValueChanged -= HandleModelIndexChanged;
        NetworkIsReady.OnValueChanged -= HandleReadyChanged;
        NetworkRoomBots.OnValueChanged -= HandleRoomRulesChanged;
        NetworkRoomHumans.OnValueChanged -= HandleRoomRulesChanged;
        MatchSessionData.OnProfileUpdated -= HandleLocalProfileUpdated;
        SceneManager.sceneLoaded -= HandleSceneLoadedResend;

        // Avatar / name caches are kept on purpose: the match scene still needs them.
        base.OnNetworkDespawn();
        OnAnyPlayerStateUpdated?.Invoke();
    }

    // Owner: until the server has really taken over my name, resend (an RPC sent while the connection is still
    // settling can be lost). The server echoes the name back through the NetworkVariable.
    private System.Collections.IEnumerator OwnerRetryLoop()
    {
        for (int i = 0; i < 8; i++)
        {
            yield return new WaitForSeconds(1.5f);
            if (!IsSpawned || !IsOwner) yield break;
            string want = (MatchSessionData.PlayerName ?? "").Trim();
            bool nameOk = NetworkPlayerName.Value.ToString() == want;
            if (nameOk && avatarAckBytes.Value >= 0) yield break;
            Debug.Log($"[RoomPlayerState] Server has not confirmed my profile yet; resending (try {i + 1}).");
            PushLocalProfileToNetwork(force: true);
        }
    }

    // Server: pull the profile from a client whose data did not show up.
    private System.Collections.IEnumerator ServerPullLoop()
    {
        for (int i = 0; i < 10; i++)
        {
            yield return new WaitForSeconds(1.5f);
            if (!IsSpawned) yield break;
            if (serverGotProfile && serverAvatarBytes != null) yield break;
            Debug.Log($"[RoomPlayerState] Asking client {OwnerClientId} for its profile / avatar (try {i + 1}).");
            PullProfileFromOwnerRpc();
        }
    }

    [Rpc(SendTo.Owner)]
    private void PullProfileFromOwnerRpc()
    {
        if (!IsOwner) return;
        PushLocalProfileToNetwork(force: true);
    }

    // After the match scene loads, send / request every avatar once more so nobody misses one.
    private void HandleSceneLoadedResend(Scene scene, LoadSceneMode mode)
    {
        if (!IsSpawned) return;
        StartCoroutine(ResendAfterSceneLoad());
    }

    private System.Collections.IEnumerator ResendAfterSceneLoad()
    {
        yield return new WaitForSeconds(1.0f);
        if (!IsSpawned) yield break;
        if (IsOwner) PushLocalProfileToNetwork(force: true);
        else RequestAvatarServerRpc();
    }

    // ------------------------------------------------------------------
    //  Owner -> server
    // ------------------------------------------------------------------
    private void HandleLocalProfileUpdated()
    {
        if (!IsSpawned || !IsOwner) return;
        PushLocalProfileToNetwork(force: false);
    }

    public void PushLocalProfileToNetwork(bool force = false)
    {
        if (!IsSpawned || !IsOwner) return;

        string localName = MatchSessionData.PlayerName;
        if (string.IsNullOrWhiteSpace(localName)) localName = PlayerPrefs.GetString(playerNamePrefsKey, fallbackPlayerName);
        if (string.IsNullOrWhiteSpace(localName)) localName = $"Player {OwnerClientId + 1}";
        localName = localName.Trim();

        int avatarIdx = Mathf.Max(0, PlayerPrefs.GetInt(avatarIndexPrefsKey, fallbackAvatarIndex));
        int modelIdx = Mathf.Max(0, selectedModelIndex);
        bool readyFlag = isReady;
        string sig = $"{localName}|{avatarIdx}|{modelIdx}|{readyFlag}";

        if (force || !string.Equals(lastProfileSignature, sig, StringComparison.Ordinal))
        {
            lastProfileSignature = sig;
            SubmitProfileServerRpc(localName, avatarIdx, modelIdx, readyFlag);
        }

        // Avatar image: only when it actually changed (never on ready toggles / renames).
        // Default avatars are sent too, so everybody sees the same picture.
        Sprite avatarSprite = MatchSessionData.GetAvatarSprite();
        if (avatarSprite == null) avatarSprite = MatchSessionData.defaultAvatarSprite;
        string avatarKey = (MatchSessionData.AvatarFilePath ?? "") + "|" + (avatarSprite != null ? (avatarSprite.name + "#" + avatarSprite.GetHashCode()) : "");
        if (force || !string.Equals(lastAvatarPath, avatarKey, StringComparison.Ordinal))
        {
            lastAvatarPath = avatarKey;
            byte[] bytes = avatarSprite != null ? EncodeAvatarSpriteToJpg(avatarSprite, 128, 70) : Array.Empty<byte>();

            if (bytes != null && bytes.Length > MaxAvatarBytes) bytes = EncodeAvatarSpriteToJpg(avatarSprite, 96, 55);
            if (bytes == null || bytes.Length > MaxAvatarBytes) bytes = Array.Empty<byte>();

            Debug.Log($"[RoomPlayerState] Client {OwnerClientId} sends avatar: {(bytes != null ? bytes.Length : 0)} bytes.");
            SubmitAvatarServerRpc(bytes);
        }
    }

    public void SetPlayerName(string newName)
    {
        if (!IsSpawned || !IsOwner) return;
        MatchSessionData.PlayerName = string.IsNullOrWhiteSpace(newName) ? fallbackPlayerName : newName.Trim();
        PushLocalProfileToNetwork(force: false);
    }

    public void SetAvatarIndex(int newAvatarIndex)
    {
        if (!IsSpawned || !IsOwner) return;
        PlayerPrefs.SetInt(avatarIndexPrefsKey, Mathf.Max(0, newAvatarIndex));
        PlayerPrefs.Save();
        PushLocalProfileToNetwork(force: false);
    }

    public void SetModelIndex(int newModelIndex)
    {
        if (!IsSpawned || !IsOwner) return;
        selectedModelIndex = Mathf.Max(0, newModelIndex);
        PushLocalProfileToNetwork(force: false);
    }

    public void SetReadyState(bool ready)
    {
        if (!IsSpawned || !IsOwner) return;
        isReady = ready;
        PushLocalProfileToNetwork(force: false);
    }

    private byte[] EncodeAvatarSpriteToJpg(Sprite sp, int maxSize, int jpgQuality)
    {
        if (sp == null || sp.texture == null) return Array.Empty<byte>();

        Texture2D src = sp.texture;
        Rect r = sp.textureRect;
        float scale = Mathf.Min(1f, (float)maxSize / Mathf.Max(16f, Mathf.Max(r.width, r.height)));
        int targetW = Mathf.Clamp(Mathf.RoundToInt(r.width * scale), 16, maxSize);
        int targetH = Mathf.Clamp(Mathf.RoundToInt(r.height * scale), 16, maxSize);
        Vector2 blitScale = new Vector2(r.width / src.width, r.height / src.height);
        Vector2 blitOffset = new Vector2(r.x / src.width, r.y / src.height);

        RenderTexture rt = RenderTexture.GetTemporary(targetW, targetH, 0, RenderTextureFormat.ARGB32);
        RenderTexture prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt, blitScale, blitOffset);
            RenderTexture.active = rt;

            Texture2D readable = new Texture2D(targetW, targetH, TextureFormat.RGB24, false);
            readable.ReadPixels(new Rect(0, 0, targetW, targetH), 0, 0);
            readable.Apply();

            byte[] jpg = ImageConversion.EncodeToJPG(readable, Mathf.Clamp(jpgQuality, 10, 100));
            Destroy(readable);
            return jpg ?? Array.Empty<byte>();
        }
        catch
        {
            return Array.Empty<byte>();
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    // ------------------------------------------------------------------
    //  RPCs
    // ------------------------------------------------------------------
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitProfileServerRpc(string playerName, int avatarIndex, int modelIndex, bool readyFlag, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        serverGotProfile = true;
        Debug.Log($"[RoomPlayerState] Server received profile of client {OwnerClientId}: '{playerName}' ready={readyFlag}");
        string cleanName = string.IsNullOrWhiteSpace(playerName) ? $"Player {OwnerClientId + 1}" : playerName.Trim();
        if (cleanName.Length > 24) cleanName = cleanName.Substring(0, 24);

        NetworkPlayerName.Value = NetText.ToFS64(cleanName);
        RegisterKnownName(OwnerClientId, cleanName);
        NetworkAvatarIndex.Value = Mathf.Max(0, avatarIndex);
        NetworkModelIndex.Value = Mathf.Clamp(modelIndex, 0, 32);
        NetworkIsReady.Value = readyFlag;
    }

    /// <summary>Character-selection screen. lockIn = true: try to lock this colour + character (refused when another player already locked that colour). lockIn = false: unlock.</summary>
    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitLookServerRpc(int colorIndex, int modelIndex, bool lockIn, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        NetworkModelIndex.Value = Mathf.Clamp(modelIndex, 0, 32);
        if (!lockIn)
        {
            NetworkIsReady.Value = false;
            NetworkColorIndex.Value = -1;
            return;
        }

        bool taken = colorIndex < 0;
        if (!taken)
        {
            foreach (RoomPlayerState other in FindObjectsByType<RoomPlayerState>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (other == null || !other.IsSpawned || other == this) continue;
                if (other.NetworkIsReady.Value && other.NetworkColorIndex.Value == colorIndex) { taken = true; break; }
            }
        }

        if (taken)
        {
            NetworkIsReady.Value = false;
            NetworkColorIndex.Value = -1;
            return;
        }
        NetworkColorIndex.Value = colorIndex;
        NetworkIsReady.Value = true;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitAvatarServerRpc(byte[] jpgBytes, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        if (jpgBytes == null || jpgBytes.Length > MaxAvatarBytes) jpgBytes = Array.Empty<byte>();
        serverAvatarBytes = jpgBytes;
        avatarAckBytes.Value = jpgBytes.Length;
        Debug.Log($"[RoomPlayerState] Server received avatar of client {OwnerClientId}: {jpgBytes.Length} bytes. Broadcasting.");
        AvatarClientRpc(jpgBytes);
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    private void RequestAvatarServerRpc(RpcParams rpcParams = default)
    {
        if (serverAvatarBytes == null || serverAvatarBytes.Length == 0) return;
        AvatarToClientRpc(serverAvatarBytes, RpcTarget.Single(rpcParams.Receive.SenderClientId, RpcTargetUse.Temp));
    }

    [Rpc(SendTo.Everyone)]
    private void AvatarClientRpc(byte[] jpgBytes)
    {
        ApplyAvatarBytes(jpgBytes);
    }

    [Rpc(SendTo.SpecifiedInParams)]
    private void AvatarToClientRpc(byte[] jpgBytes, RpcParams rpcParams = default)
    {
        ApplyAvatarBytes(jpgBytes);
    }

    // ------------------------------------------------------------------
    //  Change handlers
    // ------------------------------------------------------------------
    private void HandleNameChanged(FixedString64Bytes o, FixedString64Bytes n)
    {
        RegisterKnownName(OwnerClientId, n.ToString());
        OnAnyPlayerStateUpdated?.Invoke();
    }
    private void HandleAvatarIndexChanged(int o, int n) { OnAnyPlayerStateUpdated?.Invoke(); }

    private void HandleModelIndexChanged(int o, int n)
    {
        selectedModelIndex = n;
        OnAnyPlayerStateUpdated?.Invoke();
    }

    private void HandleReadyChanged(bool o, bool n)
    {
        isReady = n;
        OnAnyPlayerStateUpdated?.Invoke();
    }

    private void HandleRoomRulesChanged(int o, int n)
    {
        OnAnyPlayerStateUpdated?.Invoke();
    }

    // ------------------------------------------------------------------
    //  Avatar cache
    // ------------------------------------------------------------------
    private void ApplyAvatarBytes(byte[] raw)
    {
        Debug.Log($"[RoomPlayerState] Got avatar of client {OwnerClientId}: {(raw != null ? raw.Length : 0)} bytes.");
        if (raw == null || raw.Length == 0)
        {
            ClearCachedAvatarForClient(OwnerClientId);
            OnAnyPlayerStateUpdated?.Invoke();
            return;
        }

        ClearCachedAvatarForClient(OwnerClientId);

        Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (tex.LoadImage(raw))
        {
            tex.Apply(false, true);
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            syncedAvatarBytesByClient[OwnerClientId] = raw;
            syncedAvatarTexByClient[OwnerClientId] = tex;
            syncedAvatarSpriteByClient[OwnerClientId] = sp;
        }
        else
        {
            Destroy(tex);
        }

        OnAnyPlayerStateUpdated?.Invoke();
    }

    private static void ClearCachedAvatarForClient(ulong clientId)
    {
        syncedAvatarBytesByClient.Remove(clientId);

        if (syncedAvatarSpriteByClient.TryGetValue(clientId, out Sprite sp) && sp != null) Destroy(sp);
        syncedAvatarSpriteByClient.Remove(clientId);

        if (syncedAvatarTexByClient.TryGetValue(clientId, out Texture2D tex) && tex != null) Destroy(tex);
        syncedAvatarTexByClient.Remove(clientId);
    }

    public static Sprite GetSyncedAvatarForClient(ulong clientId)
    {
        if (syncedAvatarSpriteByClient.TryGetValue(clientId, out Sprite sp) && sp != null) return sp;
        return LobbyProfileSync.GetSprite(clientId);
    }

    public static RoomPlayerState FindForClient(ulong clientId)
    {
        RoomPlayerState[] all = FindObjectsByType<RoomPlayerState>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (var r in all)
            if (r != null && r.IsSpawned && r.OwnerClientId == clientId) return r;
        return null;
    }
}