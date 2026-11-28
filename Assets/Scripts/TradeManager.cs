using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Handles trade execution, property transfers, IP settlements, status events,
/// player/property queries, selective player profile avatars, and bot-initiated trade requests.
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

    [Header("Player Profile Avatars (Other Players Only; 'Me' is auto-synced)")]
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
        SyncLocalProfileAvatarFromSession();
    }

    private void Start()
    {
        SyncConfiguredAvatarsToHUDAndTrade();
    }

    private void OnEnable()
    {
        MatchSessionData.OnProfileUpdated += HandleSessionProfileUpdated;
        SyncLocalProfileAvatarFromSession();
    }

    private void OnDisable()
    {
        MatchSessionData.OnProfileUpdated -= HandleSessionProfileUpdated;
    }

    private void HandleSessionProfileUpdated()
    {
        SyncLocalProfileAvatarFromSession();
    }

    private static bool IsLocalPlayerName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string clean = name.Trim();
        if (string.Equals(clean, "Me", StringComparison.OrdinalIgnoreCase)) return true;

        string sessionName = MatchSessionData.PlayerName;
        return !string.IsNullOrWhiteSpace(sessionName) &&
               string.Equals(clean, sessionName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    public void SyncLocalProfileAvatarFromSession()
    {
        Sprite sessionSprite = MatchSessionData.GetAvatarSprite();
        if (sessionSprite == null) return;

        string savedName = MatchSessionData.PlayerName;
        runtimeAvatarLookup["Me"] = sessionSprite;
        if (!string.IsNullOrWhiteSpace(savedName))
        {
            runtimeAvatarLookup[savedName.Trim()] = sessionSprite;
        }

        SyncLocalAvatarToUI(sessionSprite, savedName);
    }

    private void SyncLocalAvatarToUI(Sprite sessionSprite, string savedName)
    {
        if (sessionSprite == null) return;

        PlayerAvatarHoverTooltip[] tooltips = FindObjectsByType<PlayerAvatarHoverTooltip>(FindObjectsInactive.Include);
        foreach (PlayerAvatarHoverTooltip tip in tooltips)
        {
            if (tip == null) continue;
            string tipName = tip.InferExpectedPlayerName();
            bool isLocal = IsLocalPlayerName(tipName) ||
                           (tip.targetPlayer != null && (!tip.targetPlayer.isBot || IsLocalPlayerName(tip.targetPlayer.playerName)));

            if (isLocal)
            {
                Image img = tip.avatarImage != null ? tip.avatarImage : tip.GetComponent<Image>();
                if (img != null)
                {
                    img.sprite = sessionSprite;
                    img.color = Color.white;
                    img.type = Image.Type.Simple;
                    img.preserveAspect = true;
                }
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.RefreshAllPlayerHUDs();
        }

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.RefreshAllPlayerAvatars();
        }

        OnPlayerAvatarChanged?.Invoke("Me", sessionSprite);
        if (!string.IsNullOrWhiteSpace(savedName))
        {
            OnPlayerAvatarChanged?.Invoke(savedName.Trim(), sessionSprite);
        }
    }

    private void RebuildAvatarLookupFromInspector()
    {
        runtimeAvatarLookup.Clear();
        if (playerProfileAvatars == null) return;

        foreach (PlayerAvatarProfile profile in playerProfileAvatars)
        {
            if (profile == null) continue;
            if (string.IsNullOrWhiteSpace(profile.playerName)) continue;

            string key = profile.playerName.Trim();
            if (IsLocalPlayerName(key)) continue;

            if (profile.avatarSprite != null)
            {
                runtimeAvatarLookup[key] = profile.avatarSprite;
            }
        }
    }

    /// <summary>
    /// Only syncs entries that have a non-empty Player Name (excluding Me) and a valid Avatar Sprite.
    /// Players without a configured entry/sprite are left untouched.
    /// </summary>
    public void SyncConfiguredAvatarsToHUDAndTrade()
    {
        RebuildAvatarLookupFromInspector();

        foreach (KeyValuePair<string, Sprite> kv in runtimeAvatarLookup)
        {
            string targetName = kv.Key;
            Sprite sp = kv.Value;
            if (string.IsNullOrWhiteSpace(targetName) || sp == null || IsLocalPlayerName(targetName)) continue;

            ApplySpriteToMatchingTooltips(targetName, sp);
            ApplySpriteToMatchingNameRows(targetName, sp);
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.RefreshAllPlayerHUDs();
        }

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.RefreshAllPlayerAvatars();
        }
    }

    private void ApplySpriteToMatchingTooltips(string targetName, Sprite sp)
    {
        PlayerAvatarHoverTooltip[] tooltips = FindObjectsByType<PlayerAvatarHoverTooltip>(FindObjectsInactive.Include);
        foreach (PlayerAvatarHoverTooltip tip in tooltips)
        {
            if (tip == null) continue;

            string inferred = tip.InferExpectedPlayerName();
            string ctrlName = tip.targetPlayer != null ? tip.targetPlayer.playerName : "";

            bool matched = (!string.IsNullOrWhiteSpace(inferred) && string.Equals(inferred.Trim(), targetName, StringComparison.OrdinalIgnoreCase)) ||
                           (!string.IsNullOrWhiteSpace(ctrlName) && string.Equals(ctrlName.Trim(), targetName, StringComparison.OrdinalIgnoreCase));

            if (!matched) continue;

            Image img = tip.avatarImage != null ? tip.avatarImage : tip.GetComponent<Image>();
            if (img != null)
            {
                img.sprite = sp;
                img.color = Color.white;
                img.type = Image.Type.Simple;
                img.preserveAspect = true;
            }
        }
    }

    private void ApplySpriteToMatchingNameRows(string targetName, Sprite sp)
    {
        TMP_Text[] allTexts = FindObjectsByType<TMP_Text>(FindObjectsInactive.Include);
        foreach (TMP_Text tmp in allTexts)
        {
            if (tmp == null || string.IsNullOrWhiteSpace(tmp.text)) continue;

            string raw = tmp.text.Trim();
            int colonIdx = raw.IndexOf(':');
            string prefix = colonIdx > 0 ? raw.Substring(0, colonIdx).Trim() : raw;

            if (!string.Equals(prefix, targetName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(raw, targetName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Transform row = tmp.transform.parent;
            if (row == null) continue;

            Image[] rowImages = row.GetComponentsInChildren<Image>(true);
            foreach (Image rImg in rowImages)
            {
                if (rImg == null || rImg.gameObject == tmp.gameObject) continue;
                if (rImg.GetComponent<TMP_Text>() != null) continue;

                rImg.sprite = sp;
                rImg.color = Color.white;
                rImg.type = Image.Type.Simple;
                rImg.preserveAspect = true;
                break;
            }
        }
    }

    public void SetPlayerAvatar(string playerName, Sprite avatarSprite)
    {
        if (string.IsNullOrWhiteSpace(playerName) || avatarSprite == null) return;
        string key = playerName.Trim();
        if (IsLocalPlayerName(key)) return;

        runtimeAvatarLookup[key] = avatarSprite;

        bool foundInList = false;
        if (playerProfileAvatars != null)
        {
            foreach (PlayerAvatarProfile profile in playerProfileAvatars)
            {
                if (profile != null && string.Equals(profile.playerName?.Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    profile.avatarSprite = avatarSprite;
                    foundInList = true;
                    break;
                }
            }
            if (!foundInList)
            {
                playerProfileAvatars.Add(new PlayerAvatarProfile
                {
                    playerName = key,
                    avatarSprite = avatarSprite
                });
            }
        }

        ApplySpriteToMatchingTooltips(key, avatarSprite);
        ApplySpriteToMatchingNameRows(key, avatarSprite);
        OnPlayerAvatarChanged?.Invoke(key, avatarSprite);

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.RefreshAllPlayerAvatars();
        }
    }

    public Sprite GetPlayerAvatar(string playerName)
    {
        if (string.IsNullOrWhiteSpace(playerName)) return null;
        string key = playerName.Trim();

        if (IsLocalPlayerName(key))
        {
            Sprite sessionSprite = MatchSessionData.GetAvatarSprite();
            if (sessionSprite != null) return sessionSprite;
        }

        if (runtimeAvatarLookup.TryGetValue(key, out Sprite cached) && cached != null)
        {
            return cached;
        }

        if (playerProfileAvatars != null)
        {
            foreach (PlayerAvatarProfile profile in playerProfileAvatars)
            {
                if (profile != null && !string.IsNullOrWhiteSpace(profile.playerName) &&
                    profile.avatarSprite != null &&
                    string.Equals(profile.playerName.Trim(), key, StringComparison.OrdinalIgnoreCase))
                {
                    runtimeAvatarLookup[key] = profile.avatarSprite;
                    return profile.avatarSprite;
                }
            }
        }

        return null;
    }

    public Sprite GetPlayerAvatar(PlayerController player)
    {
        if (player == null) return null;

        if (!player.isBot || IsLocalPlayerName(player.playerName))
        {
            Sprite sessionSprite = MatchSessionData.GetAvatarSprite();
            if (sessionSprite != null) return sessionSprite;
        }

        if (!string.IsNullOrWhiteSpace(player.playerName))
        {
            Sprite byName = GetPlayerAvatar(player.playerName.Trim());
            if (byName != null) return byName;
        }

        return null;
    }

    public void NotifyTradeStatus(string message, bool accepted = true)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        OnTradeStatus?.Invoke(message, accepted);
    }

    private void RaiseTradeCompleted()
    {
        OnTradeCompleted?.Invoke();
    }

    public PlayerController GetLocalPlayer()
    {
        PlayerController[] allPlayers = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        if (allPlayers == null || allPlayers.Length == 0) return null;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && IsLocalPlayerName(p.playerName))
                return p;
        }

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && !p.isBot)
                return p;
        }

        return allPlayers[0];
    }

    public List<PlayerController> GetOtherPlayers(PlayerController excludePlayer)
    {
        List<PlayerController> result = new List<PlayerController>();
        PlayerController[] allPlayers = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        if (allPlayers == null) return result;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p != excludePlayer)
            {
                result.Add(p);
            }
        }
        return result;
    }

    public List<TileData> GetOwnedProperties(PlayerController owner)
    {
        List<TileData> result = new List<TileData>();
        if (owner == null) return result;

        TileData[] allTiles = FindObjectsByType<TileData>(FindObjectsSortMode.None);
        if (allTiles == null) return result;

        string ownerLabel = string.IsNullOrWhiteSpace(owner.playerName) ? owner.gameObject.name : owner.playerName;

        foreach (TileData t in allTiles)
        {
            if (t == null) continue;
            if (t.ownerName == owner.playerName || (!string.IsNullOrEmpty(ownerLabel) && t.ownerName == ownerLabel))
            {
                result.Add(t);
            }
        }

        result.Sort((a, b) =>
        {
            int zoneCmp = a.zoneID.CompareTo(b.zoneID);
            if (zoneCmp != 0) return zoneCmp;
            return a.tileIndex.CompareTo(b.tileIndex);
        });

        return result;
    }

    public bool ExecutePropertyTrade(PlayerController seller, PlayerController buyer, TileData tile, int priceIP)
    {
        if (seller == null || buyer == null || tile == null)
        {
            Debug.LogWarning("[TradeManager] Invalid trade parameters: null reference detected.");
            return false;
        }

        if (tile.ownerName != seller.playerName)
        {
            Debug.LogWarning($"[TradeManager] {seller.playerName} does not own {tile.tileName}.");
            return false;
        }

        if (priceIP < 0)
        {
            Debug.LogWarning("[TradeManager] Trade price cannot be negative.");
            return false;
        }

        if (priceIP > 0 && buyer.currentIP < priceIP)
        {
            Debug.LogWarning($"[TradeManager] {buyer.playerName} lacks IP ({buyer.currentIP}) to buy {tile.tileName} for {priceIP} IP.");
            return false;
        }

        if (priceIP > 0)
        {
            buyer.currentIP -= priceIP;
            seller.currentIP += priceIP;
        }

        tile.SetPropertyOwner(buyer.playerName, buyer.playerColor);

        SyncPlayerHUD(seller, buyer);

        string msg = $"Transferred {tile.tileName} from {seller.playerName} to {buyer.playerName} for {priceIP} IP.";
        Debug.Log($"[TradeManager] {msg}");
        NotifyTradeStatus(msg, true);
        RaiseTradeCompleted();

        return true;
    }

    public bool SubmitBundleTrade(
        PlayerController initiator,
        PlayerController target,
        int giveIP,
        int askIP,
        List<TileData> giveTiles,
        List<TileData> askTiles,
        out string message)
    {
        message = string.Empty;

        if (initiator == null || target == null || initiator == target)
        {
            message = "Invalid trade participants.";
            NotifyTradeStatus(message, false);
            return false;
        }

        giveIP = Mathf.Max(0, giveIP);
        askIP = Mathf.Max(0, askIP);

        List<TileData> validGiveTiles = new List<TileData>();
        if (giveTiles != null)
        {
            foreach (TileData t in giveTiles)
            {
                if (t != null && !validGiveTiles.Contains(t))
                    validGiveTiles.Add(t);
            }
        }

        List<TileData> validAskTiles = new List<TileData>();
        if (askTiles != null)
        {
            foreach (TileData t in askTiles)
            {
                if (t != null && !validAskTiles.Contains(t))
                    validAskTiles.Add(t);
            }
        }

        if (giveIP == 0 && askIP == 0 && validGiveTiles.Count == 0 && validAskTiles.Count == 0)
        {
            message = "Please select at least one property or IP amount to trade.";
            NotifyTradeStatus(message, false);
            return false;
        }

        if (initiator.currentIP < giveIP)
        {
            message = $"{initiator.playerName} does not have enough IP ({giveIP}).";
            NotifyTradeStatus(message, false);
            return false;
        }

        if (target.currentIP < askIP)
        {
            message = $"{target.playerName} does not have enough IP ({askIP}).";
            NotifyTradeStatus(message, false);
            return false;
        }

        foreach (TileData t in validGiveTiles)
        {
            if (t.ownerName != initiator.playerName)
            {
                message = $"{initiator.playerName} no longer owns {t.tileName}.";
                NotifyTradeStatus(message, false);
                return false;
            }
        }

        foreach (TileData t in validAskTiles)
        {
            if (t.ownerName != target.playerName)
            {
                message = $"{target.playerName} no longer owns {t.tileName}.";
                NotifyTradeStatus(message, false);
                return false;
            }
        }

        if (giveIP > 0)
        {
            initiator.currentIP -= giveIP;
            target.currentIP += giveIP;
        }

        if (askIP > 0)
        {
            target.currentIP -= askIP;
            initiator.currentIP += askIP;
        }

        foreach (TileData t in validGiveTiles)
        {
            t.SetPropertyOwner(target.playerName, target.playerColor);
        }

        foreach (TileData t in validAskTiles)
        {
            t.SetPropertyOwner(initiator.playerName, initiator.playerColor);
        }

        SyncPlayerHUD(initiator, target);

        message = $"Trade completed between {initiator.playerName} and {target.playerName}.";
        Debug.Log($"[TradeManager] {message}");
        NotifyTradeStatus(message, true);
        RaiseTradeCompleted();
        return true;
    }

    public bool EvaluateAndExecuteTrade(
        PlayerController initiator,
        PlayerController target,
        int giveIP,
        int askIP,
        List<TileData> giveTiles,
        List<TileData> askTiles,
        out string message)
    {
        message = string.Empty;
        if (initiator == null || target == null)
        {
            message = "Invalid players.";
            return false;
        }

        bool botAccepts = true;
        if (target.isBot)
        {
            int offeredValue = giveIP + (giveTiles != null ? giveTiles.Count * 150 : 0);
            int askedValue = askIP + (askTiles != null ? askTiles.Count * 150 : 0);
            if (askedValue > 0 && offeredValue < askedValue)
            {
                botAccepts = false;
            }
        }

        if (!botAccepts)
        {
            message = $"{target.playerName} wants to review/counter this offer.";
            NotifyTradeStatus(message, false);
            return false;
        }

        return SubmitBundleTrade(initiator, target, giveIP, askIP, giveTiles, askTiles, out message);
    }

    public bool ExecuteDirectOffer(
        PlayerController sender,
        PlayerController receiver,
        int senderGivesIP,
        int senderAsksIP,
        List<TileData> senderGivesTiles,
        List<TileData> senderAsksTiles,
        out string message)
    {
        return SubmitBundleTrade(sender, receiver, senderGivesIP, senderAsksIP, senderGivesTiles, senderAsksTiles, out message);
    }

    private void SyncPlayerHUD(PlayerController a, PlayerController b)
    {
        if (GameUIManager.Instance == null) return;
        if (a != null) GameUIManager.Instance.UpdatePlayerHUD(a.playerName, a.currentIP);
        if (b != null) GameUIManager.Instance.UpdatePlayerHUD(b.playerName, b.currentIP);
    }

    public bool TryBotInitiateTrade(PlayerController bot)
    {
        if (bot == null || !bot.isBot) return false;

        PlayerController[] allPlayers = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        PlayerController target = null;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && p != bot && (IsLocalPlayerName(p.playerName) || !p.isBot))
            {
                target = p;
                break;
            }
        }

        if (target == null)
        {
            foreach (PlayerController p in allPlayers)
            {
                if (p != null && p != bot)
                {
                    target = p;
                    break;
                }
            }
        }

        if (target == null) return false;

        TileData[] allTiles = FindObjectsByType<TileData>(FindObjectsSortMode.None);
        List<TileData> targetBuildings = new List<TileData>();
        List<TileData> botBuildings = new List<TileData>();

        foreach (TileData t in allTiles)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding) continue;
            if (t.ownerName == target.playerName) targetBuildings.Add(t);
            else if (t.ownerName == bot.playerName) botBuildings.Add(t);
        }

        if (targetBuildings.Count == 0) return false;

        TileData wantedTile = targetBuildings[UnityEngine.Random.Range(0, targetBuildings.Count)];
        List<TileData> offeredTiles = new List<TileData>();
        if (botBuildings.Count > 0 && UnityEngine.Random.value < 0.35f)
        {
            offeredTiles.Add(botBuildings[UnityEngine.Random.Range(0, botBuildings.Count)]);
        }

        int offerIP = Mathf.Min(bot.currentIP / 4, 150);
        int askIP = 0;

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.ReceiveIncomingTrade(
                bot,
                offerIP,
                askIP,
                offeredTiles,
                new List<TileData> { wantedTile },
                $"Bot trade offer to {target.playerName}"
            );
        }

        string status = $"{bot.playerName} sent a trade offer to {target.playerName} for {wantedTile.tileName}.";
        NotifyTradeStatus(status, true);
        return true;
    }
}