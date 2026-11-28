using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Handles trade execution, property transfers, IP settlements, status events,
/// player/property queries, and bot-initiated trade requests.
/// </summary>
public class TradeManager : MonoBehaviour
{
    public static TradeManager Instance { get; private set; }

    public event Action OnTradeCompleted;
    public event Action<string, bool> OnTradeStatus;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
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

    /// <summary>
    /// Returns the local human player ("Me"), or the first non-bot / first available player as fallback.
    /// </summary>
    public PlayerController GetLocalPlayer()
    {
        PlayerController[] allPlayers = FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        if (allPlayers == null || allPlayers.Length == 0) return null;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && string.Equals(p.playerName, "Me", StringComparison.OrdinalIgnoreCase))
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

    /// <summary>
    /// Evaluates whether target accepts the trade offer and executes it if accepted.
    /// </summary>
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

        // Bot 评估规则：若 Bot 没要对方的地块且对方给出的 IP/地块不少于 Bot 索要的，则直接接受；否则作为待处理/还价报价存入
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

    /// <summary>
    /// Executes an incoming offer directly when accepted by the receiver.
    /// </summary>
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
            if (p != null && p != bot && (p.playerName == "Me" || !p.isBot))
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