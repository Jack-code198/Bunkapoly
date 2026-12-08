using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

public struct PickEntry
{
    public ulong id;
    public string name;
    public int color;     // index in the colour palette, -1 = none
    public int model;     // index in the CharacterLibrary
    public bool ready;    // locked in
}

/// <summary>
/// Network side of the character-selection screen. Uses Netcode "named messages", so it needs NO scene object, NO player prefab and NO extra
/// Inspector setup. The host keeps the truth (Server) and sends the full list to everybody (Entries) whenever something changes.
/// NetworkGameState reads Server when the match starts (colour + character of every human player).
/// </summary>
public static class CharacterPicks
{
    private const string MsgPick = "BP_Pick";
    private const string MsgHello = "BP_Hello";
    private const string MsgState = "BP_State";

    /// <summary>What every screen shows (the host sends it).</summary>
    public static readonly List<PickEntry> Entries = new List<PickEntry>();
    /// <summary>Host only: the answers of every client. Read by NetworkGameState.BuildSeats, which clears it afterwards.</summary>
    public static readonly Dictionary<ulong, PickEntry> Server = new Dictionary<ulong, PickEntry>();
    public static bool GotState;
    public static event Action Changed;

    private static bool active;

    public static void Begin(string myName)
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || nm.CustomMessagingManager == null) return;
        End();
        Entries.Clear();
        GotState = false;
        active = true;

        if (nm.IsServer)
        {
            Server.Clear();
            nm.CustomMessagingManager.RegisterNamedMessageHandler(MsgPick, OnPickMessage);
            nm.CustomMessagingManager.RegisterNamedMessageHandler(MsgHello, OnHelloMessage);
            nm.OnClientConnectedCallback += OnClientConnected;
            nm.OnClientDisconnectCallback += OnClientDisconnected;
            SetName(nm.LocalClientId, myName);   // also creates the host's entry
            Broadcast();
        }
        else
        {
            nm.CustomMessagingManager.RegisterNamedMessageHandler(MsgState, OnStateMessage);
            SendHello(myName);
        }
    }

    public static void End()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (active && nm != null && nm.CustomMessagingManager != null)
        {
            nm.CustomMessagingManager.UnregisterNamedMessageHandler(MsgPick);
            nm.CustomMessagingManager.UnregisterNamedMessageHandler(MsgHello);
            nm.CustomMessagingManager.UnregisterNamedMessageHandler(MsgState);
            nm.OnClientConnectedCallback -= OnClientConnected;
            nm.OnClientDisconnectCallback -= OnClientDisconnected;
        }
        active = false;
    }

    /// <summary>My choice: lockIn = true tries to lock colour + character, false unlocks.</summary>
    public static void Submit(string myName, int color, int model, bool lockIn)
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return;
        if (nm.IsServer) { ApplyPick(nm.LocalClientId, myName, color, model, lockIn); return; }

        using (var w = new FastBufferWriter(256, Allocator.Temp))
        {
            w.WriteValueSafe(myName ?? "");
            w.WriteValueSafe(color);
            w.WriteValueSafe(model);
            w.WriteValueSafe(lockIn);
            nm.CustomMessagingManager.SendNamedMessage(MsgPick, NetworkManager.ServerClientId, w);
        }
    }

    // ---------------------------------------------------------------- client side
    private static void SendHello(string myName)
    {
        NetworkManager nm = NetworkManager.Singleton;
        using (var w = new FastBufferWriter(128, Allocator.Temp))
        {
            w.WriteValueSafe(myName ?? "");
            nm.CustomMessagingManager.SendNamedMessage(MsgHello, NetworkManager.ServerClientId, w);
        }
    }

    private static void OnStateMessage(ulong sender, FastBufferReader r)
    {
        r.ReadValueSafe(out int count);
        Entries.Clear();
        for (int i = 0; i < count; i++)
        {
            PickEntry e = new PickEntry();
            r.ReadValueSafe(out e.id);
            r.ReadValueSafe(out string nm); e.name = nm;
            r.ReadValueSafe(out e.color);
            r.ReadValueSafe(out e.model);
            r.ReadValueSafe(out e.ready);
            Entries.Add(e);
        }
        GotState = true;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- server side
    private static PickEntry Ensure(ulong id)
    {
        if (!Server.TryGetValue(id, out PickEntry e))
        {
            e = new PickEntry { id = id, name = RoomPlayerState.GetKnownName(id), color = -1, model = 0, ready = false };
            Server[id] = e;
        }
        return e;
    }

    private static void SetName(ulong id, string n)
    {
        PickEntry e = Ensure(id);
        if (!string.IsNullOrWhiteSpace(n)) e.name = n.Trim();
        Server[id] = e;
    }

    private static void OnHelloMessage(ulong sender, FastBufferReader r)
    {
        r.ReadValueSafe(out string n);
        SetName(sender, n);
        Broadcast();
    }

    private static void OnPickMessage(ulong sender, FastBufferReader r)
    {
        r.ReadValueSafe(out string n);
        r.ReadValueSafe(out int color);
        r.ReadValueSafe(out int model);
        r.ReadValueSafe(out bool lockIn);
        ApplyPick(sender, n, color, model, lockIn);
    }

    private static void ApplyPick(ulong id, string n, int color, int model, bool lockIn)
    {
        PickEntry e = Ensure(id);
        if (!string.IsNullOrWhiteSpace(n)) e.name = n.Trim();
        e.model = Mathf.Clamp(model, 0, 32);

        if (!lockIn) { e.ready = false; e.color = -1; }
        else
        {
            bool taken = color < 0 || color >= CharacterLibrary.PaletteLength;
            if (!taken)
                foreach (var kv in Server)
                    if (kv.Key != id && kv.Value.ready && kv.Value.color == color) { taken = true; break; }
            if (taken) { e.ready = false; e.color = -1; }
            else { e.ready = true; e.color = color; }
        }
        Server[id] = e;
        Broadcast();
    }

    private static void OnClientConnected(ulong id) { Ensure(id); Broadcast(); }

    private static void OnClientDisconnected(ulong id) { Server.Remove(id); Broadcast(); }

    private static void Broadcast()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || !nm.IsServer) return;

        List<ulong> ids = new List<ulong>(nm.ConnectedClientsIds);
        ids.Sort();
        Entries.Clear();
        foreach (ulong id in ids) Entries.Add(Ensure(id));
        GotState = true;

        using (var w = new FastBufferWriter(1024, Allocator.Temp))
        {
            w.WriteValueSafe(Entries.Count);
            foreach (PickEntry e in Entries)
            {
                w.WriteValueSafe(e.id);
                w.WriteValueSafe(e.name ?? "");
                w.WriteValueSafe(e.color);
                w.WriteValueSafe(e.model);
                w.WriteValueSafe(e.ready);
            }
            foreach (ulong id in ids)
                if (id != nm.LocalClientId) nm.CustomMessagingManager.SendNamedMessage(MsgState, id, w);
        }
        Changed?.Invoke();
    }
}