using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Client-side trade facade + avatar lookup. Trades are validated and executed ONLY on the server
/// (NetworkGameState). This class sends the requests, exposes player / property queries and
/// resolves avatars (local profile, synced custom avatars of remote players, inspector avatars for bots).
/// </summary>
public class TradeManager : MonoBehaviour
{
    public static TradeManager Instance { get; private set; }

    [Serializable]
    public class PlayerAvatarProfile
    {
        public string playerName = "";
        public Sprite avatarSprite;
    }

    [Header("Avatars for Bots / names without a synced photo (e.g. 'Bot 1')")]
    public List<PlayerAvatarProfile> playerProfileAvatars = new List<PlayerAvatarProfile>();

    private readonly Dictionary<string, Sprite> runtimeAvatarLookup =
        new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);

    public event Action OnTradeCompleted;
    public event Action<string, bool> OnTradeStatus;
    public event Action<string, Sprite> OnPlayerAvatarChanged;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        RebuildAvatarLookupFromInspector();
    }

    private void OnEnable()
    {
        MatchSessionData.OnProfileUpdated += HandleAvatarSourcesChanged;
        RoomPlayerState.OnAnyPlayerStateUpdated += HandleAvatarSourcesChanged;
    }

    private void OnDisable()
    {
        MatchSessionData.OnProfileUpdated -= HandleAvatarSourcesChanged;
        RoomPlayerState.OnAnyPlayerStateUpdated -= HandleAvatarSourcesChanged;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void HandleAvatarSourcesChanged()
    {
        if (GameUIManager.Instance != null) GameUIManager.Instance.RefreshAllPlayerHUDs();
        if (TradePanelUI.Instance != null) TradePanelUI.Instance.RefreshAllPlayerAvatars();

        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;
        for (int s = 0; s < gs.SeatCount; s++)
        {
            Sprite sp = gs.GetSeatAvatar(s);
            if (sp != null) OnPlayerAvatarChanged?.Invoke(gs.GetSeatName(s), sp);
        }
    }

    // ------------------------------------------------------------------
    //  Avatars
    // ------------------------------------------------------------------
    private void RebuildAvatarLookupFromInspector()
    {
        runtimeAvatarLookup.Clear();
        if (playerProfileAvatars == null) return;

        foreach (PlayerAvatarProfile profile in playerProfileAvatars)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.playerName) || profile.avatarSprite == null) continue;
            runtimeAvatarLookup[profile.playerName.Trim()] = profile.avatarSprite;
        }
    }

    public void SyncLocalProfileAvatarFromSession() { HandleAvatarSourcesChanged(); }
    public void SyncConfiguredAvatarsToHUDAndTrade() { RebuildAvatarLookupFromInspector(); HandleAvatarSourcesChanged(); }

    public void SetPlayerAvatar(string playerName, Sprite avatarSprite)
    {
        if (string.IsNullOrWhiteSpace(playerName) || avatarSprite == null) return;
        string key = playerName.Trim();
        runtimeAvatarLookup[key] = avatarSprite;
        OnPlayerAvatarChanged?.Invoke(key, avatarSprite);
        if (TradePanelUI.Instance != null) TradePanelUI.Instance.RefreshAllPlayerAvatars();
    }

    public Sprite GetPlayerAvatar(PlayerController player)
    {
        if (player == null) return null;

        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && !player.isBot)
        {
            Sprite seatSprite = gs.GetSeatAvatar(player.playerID);
            if (seatSprite != null) return seatSprite;
        }

        Sprite found = !string.IsNullOrWhiteSpace(player.playerName) ? GetPlayerAvatar(player.playerName.Trim()) : null;
        if (found != null) return found;

        // Nothing synced (yet): show the shared bot / default picture instead of a white square.
        return player.isBot ? BotFallbackAvatar() : MatchSessionData.defaultAvatarSprite;
    }

    public Sprite GetPlayerAvatar(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return null;
        string key = playerName.Trim();

        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null)
        {
            int seat = gs.SeatByName(key);
            if (seat >= 0 && !gs.IsBot(seat))
            {
                Sprite s = gs.GetSeatAvatar(seat);
                if (s != null) return s;
            }
        }

        if (runtimeAvatarLookup.TryGetValue(key, out Sprite cached) && cached != null) return cached;

        // Bots (and bot-taken-over seats) with no Inspector entry: use the shared bot avatar instead of a white square.
        if (gs != null)
        {
            int bs = gs.SeatByName(key);
            if (bs >= 0 && gs.IsBot(bs)) return BotFallbackAvatar();
        }
        return null;
    }

    private Sprite BotFallbackAvatar()
    {
        if (HostSettingManager.Instance != null && HostSettingManager.Instance.botAvatarSprite != null)
            return HostSettingManager.Instance.botAvatarSprite;
        return MatchSessionData.defaultAvatarSprite;
    }

    // ------------------------------------------------------------------
    //  Status events
    // ------------------------------------------------------------------
    public void NotifyTradeStatus(string message, bool accepted = true)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        OnTradeStatus?.Invoke(message, accepted);
    }

    /// <summary>Called by NetworkGameState on every peer when a trade went through.</summary>
    public void RaiseTradeCompletedFromNetwork(string message)
    {
        OnTradeCompleted?.Invoke();
        if (GameUIManager.Instance != null) GameUIManager.Instance.RefreshAllPlayerHUDs();
    }

    // ------------------------------------------------------------------
    //  Queries
    // ------------------------------------------------------------------
    public PlayerController GetLocalPlayer() => PlayerController.Local;

    public List<PlayerController> GetOtherPlayers(PlayerController excludePlayer)
    {
        List<PlayerController> result = new List<PlayerController>();
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return result;

        for (int s = 0; s < gs.SeatCount; s++)
        {
            PlayerController p = gs.GetPlayer(s);
            if (p != null && p != excludePlayer && !p.isBankrupt) result.Add(p);
        }
        return result;
    }

    public List<TileData> GetOwnedProperties(PlayerController owner)
    {
        List<TileData> result = new List<TileData>();
        if (owner == null) return result;

        foreach (TileData t in TileData.All)
        {
            if (t != null && t.tileType == TileType.CulturalBuilding && !string.IsNullOrEmpty(t.ownerName) && t.ownerName == owner.playerName)
                result.Add(t);
        }

        result.Sort((a, b) =>
        {
            int zoneCmp = a.zoneID.CompareTo(b.zoneID);
            return zoneCmp != 0 ? zoneCmp : a.tileIndex.CompareTo(b.tileIndex);
        });
        return result;
    }

    // ------------------------------------------------------------------
    //  Trade requests (all go to the server)
    // ------------------------------------------------------------------
    private bool SendProposal(PlayerController initiator, PlayerController target, int giveIP, int askIP,
                              List<TileData> giveTiles, List<TileData> askTiles, int replaceOfferId, out string message)
    {
        message = string.Empty;
        NetworkGameState gs = NetworkGameState.Instance;

        if (gs == null) { message = "Not connected to a match."; NotifyTradeStatus(message, false); return false; }
        if (initiator == null || target == null || initiator == target) { message = "Invalid trade participants."; NotifyTradeStatus(message, false); return false; }
        if (initiator != PlayerController.Local) { message = "You can only trade for yourself."; NotifyTradeStatus(message, false); return false; }

        giveIP = Mathf.Max(0, giveIP);
        askIP = Mathf.Max(0, askIP);

        if (giveIP == 0 && askIP == 0 && (giveTiles == null || giveTiles.Count == 0) && (askTiles == null || askTiles.Count == 0))
        {
            message = "Please select at least one property or IP amount to trade.";
            NotifyTradeStatus(message, false);
            return false;
        }

        gs.RequestPropose(target.playerID, giveIP, askIP, giveTiles, askTiles, replaceOfferId);
        message = $"Trade request sent to {target.playerName}...";
        return true;
    }

    /// <summary>Sends an offer. The real result (accepted by a bot, saved as pending, rejected) arrives via OnTradeStatus.</summary>
    public bool EvaluateAndExecuteTrade(PlayerController initiator, PlayerController target, int giveIP, int askIP,
                                        List<TileData> giveTiles, List<TileData> askTiles, out string message)
    {
        return SendProposal(initiator, target, giveIP, askIP, giveTiles, askTiles, 0, out message);
    }

    public bool SubmitBundleTrade(PlayerController initiator, PlayerController target, int giveIP, int askIP,
                                  List<TileData> giveTiles, List<TileData> askTiles, out string message)
    {
        return SendProposal(initiator, target, giveIP, askIP, giveTiles, askTiles, 0, out message);
    }

    public bool SendCounterOffer(PlayerController initiator, PlayerController target, int giveIP, int askIP,
                                 List<TileData> giveTiles, List<TileData> askTiles, int replaceOfferId, out string message)
    {
        return SendProposal(initiator, target, giveIP, askIP, giveTiles, askTiles, replaceOfferId, out message);
    }

    /// <summary>Accept an incoming offer (by network offer id).</summary>
    public void AcceptOffer(int offerId)
    {
        if (NetworkGameState.Instance != null) NetworkGameState.Instance.RequestAcceptOffer(offerId);
    }

    public void CancelOffer(int offerId)
    {
        if (NetworkGameState.Instance != null) NetworkGameState.Instance.RequestCancelOffer(offerId);
    }

    /// <summary>Old API: a direct one-property transfer. Sent as a normal offer to the other player.</summary>
    public bool ExecutePropertyTrade(PlayerController seller, PlayerController buyer, TileData tile, int priceIP)
    {
        if (seller == null || buyer == null || tile == null) return false;
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return false;

        if (seller == PlayerController.Local)
            gs.RequestPropose(buyer.playerID, 0, Mathf.Max(0, priceIP), new List<TileData> { tile }, null);
        else if (buyer == PlayerController.Local)
            gs.RequestPropose(seller.playerID, Mathf.Max(0, priceIP), 0, null, new List<TileData> { tile });
        else
            return false;
        return true;
    }

    public bool ExecuteDirectOffer(PlayerController sender, PlayerController receiver, int senderGivesIP, int senderAsksIP,
                                   List<TileData> senderGivesTiles, List<TileData> senderAsksTiles, out string message)
    {
        return SendProposal(sender, receiver, senderGivesIP, senderAsksIP, senderGivesTiles, senderAsksTiles, 0, out message);
    }

    /// <summary>Bots now start their own offers on the server at the end of their turn.</summary>
    public bool TryBotInitiateTrade(PlayerController bot) { return false; }
}
