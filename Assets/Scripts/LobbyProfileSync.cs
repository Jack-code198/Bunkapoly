using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// Lobby roster that does NOT depend on player objects. Name, avatar, model and ready flag of every human travel as
/// Netcode named messages: client -> host ("bk_profile"), host -> everybody ("bk_sync"). The host also sends the full
/// roster to a newcomer, so everyone ends up with the same picture. HostSettingManager draws the lobby from this table.
/// </summary>
public static class LobbyProfileSync
{
    public class Entry
    {
        public string name = "";
        public bool ready;
        public int model;
        public byte[] bytes = new byte[0];
        public Sprite sprite;
        public Texture2D tex;
    }

    private const string MsgToServer = "bk_profile";
    private const string MsgToClients = "bk_sync";
    private const string MsgRemove = "bk_remove";
    private const int MaxAvatarBytes = 40 * 1024;

    private static readonly Dictionary<ulong, Entry> entries = new Dictionary<ulong, Entry>();
    private static NetworkManager hooked;
    private static bool localReady;
    private static int localModel;
    private static byte[] cachedBytes = new byte[0];
    private static string cachedKey = "\u0001";

    // ------------------------------------------------------------------
    //  Read API
    // ------------------------------------------------------------------
    public static List<ulong> Ids()
    {
        List<ulong> ids = new List<ulong>(entries.Keys);
        ids.Sort();
        return ids;
    }

    public static bool Has(ulong id) => entries.ContainsKey(id);
    public static string GetName(ulong id) => entries.TryGetValue(id, out Entry e) ? e.name : "";
    public static bool IsReady(ulong id) => entries.TryGetValue(id, out Entry e) && e.ready;
    public static int GetModel(ulong id) => entries.TryGetValue(id, out Entry e) ? e.model : 0;
    public static Sprite GetSprite(ulong id) => entries.TryGetValue(id, out Entry e) ? e.sprite : null;

    public static void Clear()
    {
        foreach (var kv in entries) Release(kv.Value);
        entries.Clear();
    }

    private static void Release(Entry e)
    {
        if (e == null) return;
        if (e.sprite != null) UnityEngine.Object.Destroy(e.sprite);
        if (e.tex != null) UnityEngine.Object.Destroy(e.tex);
        e.sprite = null;
        e.tex = null;
    }

    // ------------------------------------------------------------------
    //  Session control (HostSettingManager calls these)
    // ------------------------------------------------------------------
    /// <summary>Call right after StartHost() / StartClient() succeeded.</summary>
    public static void Begin()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null) return;

        Unhook();
        hooked = nm;
        nm.OnClientConnectedCallback += OnConnected;
        nm.OnClientDisconnectCallback += OnDisconnected;
        MatchSessionData.OnProfileUpdated += OnLocalProfileChanged;
        cachedKey = "\u0001";

        RegisterHandlers(nm);

        if (nm.IsServer) SendLocalProfile();
    }

    public static void End()
    {
        Unhook();
        Clear();
        localReady = false;
    }

    private static void Unhook()
    {
        MatchSessionData.OnProfileUpdated -= OnLocalProfileChanged;
        if (hooked != null)
        {
            hooked.OnClientConnectedCallback -= OnConnected;
            hooked.OnClientDisconnectCallback -= OnDisconnected;
            try
            {
                if (hooked.CustomMessagingManager != null)
                {
                    hooked.CustomMessagingManager.UnregisterNamedMessageHandler(MsgToServer);
                    hooked.CustomMessagingManager.UnregisterNamedMessageHandler(MsgToClients);
                    hooked.CustomMessagingManager.UnregisterNamedMessageHandler(MsgRemove);
                }
            }
            catch (Exception) { }
        }
        hooked = null;
    }

    private static void RegisterHandlers(NetworkManager nm)
    {
        var cmm = nm.CustomMessagingManager;
        if (cmm == null) { Debug.LogWarning("[LobbyProfileSync] CustomMessagingManager not ready."); return; }

        if (nm.IsServer) cmm.RegisterNamedMessageHandler(MsgToServer, OnServerGotProfile);
        cmm.RegisterNamedMessageHandler(MsgToClients, OnClientGotSync);
        cmm.RegisterNamedMessageHandler(MsgRemove, OnClientGotRemove);
    }

    // ------------------------------------------------------------------
    //  Local player
    // ------------------------------------------------------------------
    public static void SetLocalReady(bool ready)
    {
        localReady = ready;
        SendLocalProfile();
    }

    public static bool LocalReady => localReady;

    public static void SetLocalModel(int model)
    {
        localModel = Mathf.Max(0, model);
        SendLocalProfile();
    }

    private static void OnLocalProfileChanged() { SendLocalProfile(); }

    private static void OnConnected(ulong clientId)
    {
        NetworkManager nm = hooked;
        if (nm == null) return;

        if (nm.IsServer)
        {
            if (clientId == nm.LocalClientId) { SendLocalProfile(); return; }

            // A newcomer gets the whole roster.
            foreach (var kv in entries)
                SendSyncTo(clientId, kv.Key, kv.Value);
        }
        else if (clientId == nm.LocalClientId)
        {
            RegisterHandlers(nm);
            SendLocalProfile();
        }
    }

    private static void OnDisconnected(ulong clientId)
    {
        NetworkManager nm = hooked;
        if (nm == null) return;

        if (nm.IsServer)
        {
            if (entries.TryGetValue(clientId, out Entry e)) { Release(e); entries.Remove(clientId); }
            try
            {
                using (FastBufferWriter w = new FastBufferWriter(16, Allocator.Temp))
                {
                    w.WriteValueSafe(clientId);
                    nm.CustomMessagingManager.SendNamedMessageToAll(MsgRemove, w, NetworkDelivery.ReliableSequenced);
                }
            }
            catch (Exception) { }
            RoomPlayerState.NotifyExternalUpdate();
        }
    }

    private static byte[] EncodedLocalAvatar()
    {
        Sprite sp = MatchSessionData.GetAvatarSprite();
        if (sp == null) sp = MatchSessionData.defaultAvatarSprite;

        string key = (MatchSessionData.AvatarFilePath ?? "") + "|" + (sp != null ? sp.name + "#" + sp.GetHashCode() : "");
        if (key == cachedKey) return cachedBytes;

        cachedKey = key;
        byte[] bytes = sp != null ? EncodeSprite(sp, 128, 70) : new byte[0];
        if (bytes.Length > MaxAvatarBytes) bytes = EncodeSprite(sp, 96, 55);
        if (bytes.Length > MaxAvatarBytes) bytes = new byte[0];
        cachedBytes = bytes;
        return bytes;
    }

    private static void SendLocalProfile()
    {
        NetworkManager nm = hooked;
        if (nm == null || !nm.IsListening) return;
        if (!nm.IsServer && !nm.IsConnectedClient) return;

        string name = MatchSessionData.PlayerName;
        if (string.IsNullOrWhiteSpace(name)) name = "Player";
        name = name.Trim();
        if (name.Length > 24) name = name.Substring(0, 24);

        byte[] bytes = EncodedLocalAvatar();

        if (nm.IsServer)
        {
            ApplyAndBroadcast(nm.LocalClientId, name, localReady, localModel, bytes);
        }
        else
        {
            try
            {
                using (FastBufferWriter w = new FastBufferWriter(bytes.Length + 256, Allocator.Temp, 128 * 1024))
                {
                    WriteProfile(w, name, localReady, localModel, bytes);
                    nm.CustomMessagingManager.SendNamedMessage(MsgToServer, NetworkManager.ServerClientId, w, NetworkDelivery.ReliableFragmentedSequenced);
                }
                Debug.Log($"[LobbyProfileSync] Sent my profile to the host: '{name}', ready={localReady}, avatar {bytes.Length} bytes.");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[LobbyProfileSync] Send failed: {e.Message}");
            }
        }
    }

    // ------------------------------------------------------------------
    //  Messages
    // ------------------------------------------------------------------
    private static void WriteProfile(FastBufferWriter w, string name, bool ready, int model, byte[] bytes)
    {
        w.WriteValueSafe(name ?? "");
        w.WriteValueSafe(ready);
        w.WriteValueSafe(model);
        w.WriteValueSafe(bytes ?? new byte[0]);
    }

    private static void ReadProfile(FastBufferReader r, out string name, out bool ready, out int model, out byte[] bytes)
    {
        r.ReadValueSafe(out name);
        r.ReadValueSafe(out ready);
        r.ReadValueSafe(out model);
        r.ReadValueSafe(out bytes);
    }

    // Host: a client sent its profile.
    private static void OnServerGotProfile(ulong senderId, FastBufferReader reader)
    {
        ReadProfile(reader, out string name, out bool ready, out int model, out byte[] bytes);
        if (bytes != null && bytes.Length > MaxAvatarBytes) bytes = new byte[0];
        Debug.Log($"[LobbyProfileSync] Host received profile of client {senderId}: '{name}', ready={ready}, avatar {(bytes != null ? bytes.Length : 0)} bytes.");
        ApplyAndBroadcast(senderId, name, ready, model, bytes);
    }

    // Client: the host told me about someone (maybe me).
    private static void OnClientGotSync(ulong senderId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ulong id);
        ReadProfile(reader, out string name, out bool ready, out int model, out byte[] bytes);
        Apply(id, name, ready, model, bytes);
    }

    private static void OnClientGotRemove(ulong senderId, FastBufferReader reader)
    {
        reader.ReadValueSafe(out ulong id);
        if (entries.TryGetValue(id, out Entry e)) { Release(e); entries.Remove(id); }
        RoomPlayerState.NotifyExternalUpdate();
    }

    private static void ApplyAndBroadcast(ulong id, string name, bool ready, int model, byte[] bytes)
    {
        Apply(id, name, ready, model, bytes);

        NetworkManager nm = hooked;
        if (nm == null || !nm.IsServer) return;
        foreach (ulong cid in nm.ConnectedClientsIds)
        {
            if (cid == nm.LocalClientId) continue;
            SendSyncTo(cid, id, entries[id]);
        }
    }

    private static void SendSyncTo(ulong target, ulong about, Entry e)
    {
        NetworkManager nm = hooked;
        if (nm == null || !nm.IsServer || e == null) return;
        try
        {
            byte[] b = e.bytes ?? new byte[0];
            using (FastBufferWriter w = new FastBufferWriter(b.Length + 256, Allocator.Temp, 128 * 1024))
            {
                w.WriteValueSafe(about);
                WriteProfile(w, e.name, e.ready, e.model, b);
                nm.CustomMessagingManager.SendNamedMessage(MsgToClients, target, w, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[LobbyProfileSync] Sync to client {target} failed: {ex.Message}");
        }
    }

    private static void Apply(ulong id, string name, bool ready, int model, byte[] bytes)
    {
        if (!entries.TryGetValue(id, out Entry e))
        {
            e = new Entry();
            entries[id] = e;
        }

        e.name = string.IsNullOrWhiteSpace(name) ? "" : name.Trim();
        e.ready = ready;
        e.model = model;

        bytes = bytes ?? new byte[0];
        bool changed = e.bytes == null || e.bytes.Length != bytes.Length;
        if (!changed)
            for (int i = 0; i < bytes.Length; i += Mathf.Max(1, bytes.Length / 64))
                if (e.bytes[i] != bytes[i]) { changed = true; break; }

        if (changed || e.sprite == null && bytes.Length > 0)
        {
            Release(e);
            e.bytes = bytes;
            if (bytes.Length > 0)
            {
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes))
                {
                    tex.Apply(false, true);
                    e.tex = tex;
                    e.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
                }
                else UnityEngine.Object.Destroy(tex);
            }
        }

        RoomPlayerState.RegisterKnownName(id, e.name);
        RoomPlayerState.NotifyExternalUpdate();
    }

    // ------------------------------------------------------------------
    //  Avatar encoding
    // ------------------------------------------------------------------
    private static byte[] EncodeSprite(Sprite sp, int maxSize, int quality)
    {
        if (sp == null || sp.texture == null) return new byte[0];

        Texture2D src = sp.texture;
        Rect r = sp.textureRect;
        float scale = Mathf.Min(1f, (float)maxSize / Mathf.Max(16f, Mathf.Max(r.width, r.height)));
        int w = Mathf.Clamp(Mathf.RoundToInt(r.width * scale), 16, maxSize);
        int h = Mathf.Clamp(Mathf.RoundToInt(r.height * scale), 16, maxSize);
        Vector2 blitScale = new Vector2(r.width / src.width, r.height / src.height);
        Vector2 blitOffset = new Vector2(r.x / src.width, r.y / src.height);

        RenderTexture rt = RenderTexture.GetTemporary(w, h, 0, RenderTextureFormat.ARGB32);
        RenderTexture prev = RenderTexture.active;
        try
        {
            Graphics.Blit(src, rt, blitScale, blitOffset);
            RenderTexture.active = rt;
            Texture2D readable = new Texture2D(w, h, TextureFormat.RGB24, false);
            readable.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            readable.Apply();
            byte[] jpg = ImageConversion.EncodeToJPG(readable, Mathf.Clamp(quality, 10, 100));
            UnityEngine.Object.Destroy(readable);
            return jpg ?? new byte[0];
        }
        catch (Exception)
        {
            return new byte[0];
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }
}