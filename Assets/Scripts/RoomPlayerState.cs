using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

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

    private string lastProfileSignature = "";
    private string lastAvatarPath = "\u0001";   // sentinel: forces the first avatar send
    private byte[] serverAvatarBytes;           // server copy (so late joiners can be served)

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();

        NetworkPlayerName.OnValueChanged += HandleNameChanged;
        NetworkAvatarIndex.OnValueChanged += HandleAvatarIndexChanged;
        NetworkModelIndex.OnValueChanged += HandleModelIndexChanged;
        NetworkIsReady.OnValueChanged += HandleReadyChanged;
        MatchSessionData.OnProfileUpdated += HandleLocalProfileUpdated;

        selectedModelIndex = NetworkModelIndex.Value;
        isReady = NetworkIsReady.Value;

        if (IsOwner)
        {
            lastProfileSignature = "";
            lastAvatarPath = "\u0001";
            PushLocalProfileToNetwork(force: true);
        }
        else
        {
            // I just learned about someone else's state: ask the server for their avatar.
            RequestAvatarServerRpc();
        }

        OnAnyPlayerStateUpdated?.Invoke();
    }

    public override void OnNetworkDespawn()
    {
        NetworkPlayerName.OnValueChanged -= HandleNameChanged;
        NetworkAvatarIndex.OnValueChanged -= HandleAvatarIndexChanged;
        NetworkModelIndex.OnValueChanged -= HandleModelIndexChanged;
        NetworkIsReady.OnValueChanged -= HandleReadyChanged;
        MatchSessionData.OnProfileUpdated -= HandleLocalProfileUpdated;

        ClearCachedAvatarForClient(OwnerClientId);
        base.OnNetworkDespawn();
        OnAnyPlayerStateUpdated?.Invoke();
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

        // Avatar image: only when the file actually changed (never on ready toggles / renames)
        string avatarPath = MatchSessionData.AvatarFilePath ?? "";
        if (force || !string.Equals(lastAvatarPath, avatarPath, StringComparison.Ordinal))
        {
            lastAvatarPath = avatarPath;
            byte[] bytes = !string.IsNullOrEmpty(avatarPath)
                ? EncodeAvatarSpriteToJpg(MatchSessionData.GetAvatarSprite(), 128, 70)
                : Array.Empty<byte>();

            if (bytes != null && bytes.Length > MaxAvatarBytes) bytes = EncodeAvatarSpriteToJpg(MatchSessionData.GetAvatarSprite(), 96, 55);
            if (bytes == null || bytes.Length > MaxAvatarBytes) bytes = Array.Empty<byte>();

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
        float scale = Mathf.Min(1f, (float)maxSize / Mathf.Max(16, Mathf.Max(src.width, src.height)));
        int targetW = Mathf.Clamp(Mathf.RoundToInt(src.width * scale), 16, maxSize);
        int targetH = Mathf.Clamp(Mathf.RoundToInt(src.height * scale), 16, maxSize);

        RenderTexture rt = RenderTexture.GetTemporary(targetW, targetH, 0, RenderTextureFormat.ARGB32);
        RenderTexture prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt);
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

        string cleanName = string.IsNullOrWhiteSpace(playerName) ? $"Player {OwnerClientId + 1}" : playerName.Trim();
        if (cleanName.Length > 24) cleanName = cleanName.Substring(0, 24);

        NetworkPlayerName.Value = NetText.ToFS64(cleanName);
        NetworkAvatarIndex.Value = Mathf.Max(0, avatarIndex);
        NetworkModelIndex.Value = Mathf.Clamp(modelIndex, 0, 32);
        NetworkIsReady.Value = readyFlag;
    }

    [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
    public void SubmitAvatarServerRpc(byte[] jpgBytes, RpcParams rpcParams = default)
    {
        if (rpcParams.Receive.SenderClientId != OwnerClientId) return;

        if (jpgBytes == null || jpgBytes.Length > MaxAvatarBytes) jpgBytes = Array.Empty<byte>();
        serverAvatarBytes = jpgBytes;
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
    private void HandleNameChanged(FixedString64Bytes o, FixedString64Bytes n) { OnAnyPlayerStateUpdated?.Invoke(); }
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

    // ------------------------------------------------------------------
    //  Avatar cache
    // ------------------------------------------------------------------
    private void ApplyAvatarBytes(byte[] raw)
    {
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
        return syncedAvatarSpriteByClient.TryGetValue(clientId, out Sprite sp) && sp != null ? sp : null;
    }

    public static RoomPlayerState FindForClient(ulong clientId)
    {
        RoomPlayerState[] all = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
        foreach (var r in all)
            if (r != null && r.IsSpawned && r.OwnerClientId == clientId) return r;
        return null;
    }
}
