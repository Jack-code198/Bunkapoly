using System;
using System.Collections.Generic;
using UnityEngine;

public class TradeManager : MonoBehaviour
{
    public static TradeManager Instance { get; private set; }

    [Header("Bot Trade Settings")]
    [Tooltip("Bot 接受交易时，收到价值与付出价值的最低比例")]
    [Range(0.5f, 2.0f)]
    public float botFairnessRatio = 0.95f;

    [Tooltip("Bot 交易后至少保留的安全资金 IP")]
    public int botReserveIP = 200;

    [Tooltip("Bot 主动发起交易的概率")]
    [Range(0f, 1f)]
    public float botInitiateChance = 0.55f;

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

    public List<PlayerController> GetAllPlayers()
    {
        var found = UnityEngine.Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        var list = new List<PlayerController>();
        foreach (var p in found)
        {
            if (p != null) list.Add(p);
        }
        list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
        return list;
    }

    public List<PlayerController> GetOtherPlayers(PlayerController current)
    {
        var all = GetAllPlayers();
        var others = new List<PlayerController>();
        foreach (var p in all)
        {
            if (p != null && p != current)
                others.Add(p);
        }
        return others;
    }

    public List<TileData> GetOwnedProperties(PlayerController owner)
    {
        var result = new List<TileData>();
        if (owner == null) return result;

        TileData[] allTiles = UnityEngine.Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        foreach (var tile in allTiles)
        {
            if (tile == null) continue;
            if (tile.tileType == TileType.CulturalBuilding &&
                !string.IsNullOrEmpty(tile.ownerName) &&
                string.Equals(tile.ownerName, owner.playerName, StringComparison.Ordinal))
            {
                result.Add(tile);
            }
        }
        result.Sort((a, b) => a.tileIndex.CompareTo(b.tileIndex));
        return result;
    }

    public bool IsBot(PlayerController player)
    {
        return player != null && player.isBot;
    }

    public bool SubmitIPTrade(
        PlayerController initiator,
        PlayerController target,
        int initiatorIP,
        int targetIP,
        out string feedbackMessage
    )
    {
        return SubmitBundleTrade(initiator, target, initiatorIP, targetIP, null, null, out feedbackMessage);
    }

    public bool SubmitBundleTrade(
        PlayerController initiator,
        PlayerController target,
        int initiatorIP,
        int targetIP,
        List<TileData> initiatorTiles,
        List<TileData> targetTiles,
        out string feedbackMessage
    )
    {
        feedbackMessage = "";

        if (initiator == null || target == null || initiator == target)
        {
            feedbackMessage = "Invalid trade target.";
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        if (initiatorIP < 0 || targetIP < 0)
        {
            feedbackMessage = "IP amount cannot be negative.";
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        int iTileCount = initiatorTiles != null ? initiatorTiles.Count : 0;
        int tTileCount = targetTiles != null ? targetTiles.Count : 0;

        if (initiatorIP == 0 && targetIP == 0 && iTileCount == 0 && tTileCount == 0)
        {
            feedbackMessage = "Select IP or properties first.";
            return false;
        }

        if (initiator.currentIP < initiatorIP)
        {
            feedbackMessage = $"{initiator.playerName} doesn't have enough IP.";
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        if (target.currentIP < targetIP)
        {
            feedbackMessage = $"{target.playerName} doesn't have enough IP.";
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        if (initiatorTiles != null)
        {
            foreach (var t in initiatorTiles)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding || t.ownerName != initiator.playerName)
                {
                    feedbackMessage = $"{initiator.playerName} no longer owns {(t != null ? t.tileName : "property")}.";
                    OnTradeStatus?.Invoke(feedbackMessage, false);
                    return false;
                }
            }
        }

        if (targetTiles != null)
        {
            foreach (var t in targetTiles)
            {
                if (t == null || t.tileType != TileType.CulturalBuilding || t.ownerName != target.playerName)
                {
                    feedbackMessage = $"{target.playerName} no longer owns {(t != null ? t.tileName : "property")}.";
                    OnTradeStatus?.Invoke(feedbackMessage, false);
                    return false;
                }
            }
        }

        if (IsBot(target) && !EvaluateBotBundleTrade(target, initiatorIP, targetIP, initiatorTiles, targetTiles))
        {
            feedbackMessage = $"{target.playerName} rejected trade with {initiator.playerName}.";
            if (GameUIManager.Instance != null)
                GameUIManager.Instance.ShowNotification(feedbackMessage);
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        // 结算 IP
        initiator.currentIP = initiator.currentIP - initiatorIP + targetIP;
        target.currentIP = target.currentIP - targetIP + initiatorIP;

        // 过户 initiator -> target 的地皮
        if (initiatorTiles != null)
        {
            foreach (var t in initiatorTiles)
            {
                t.SetPropertyOwner(target.playerName, target.playerColor);
                if (t.buildingLevel > 0) t.SpawnPrefabForCurrentLevel();
            }
        }

        // 过户 target -> initiator 的地皮
        if (targetTiles != null)
        {
            foreach (var t in targetTiles)
            {
                t.SetPropertyOwner(initiator.playerName, initiator.playerColor);
                if (t.buildingLevel > 0) t.SpawnPrefabForCurrentLevel();
            }
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(initiator.playerName, initiator.currentIP);
            GameUIManager.Instance.UpdatePlayerHUD(target.playerName, target.currentIP);
        }

        string iPart = FormatOfferPart(initiatorIP, initiatorTiles);
        string tPart = FormatOfferPart(targetIP, targetTiles);
        feedbackMessage = $"{initiator.playerName} [{iPart}] <-> {target.playerName} [{tPart}]";

        if (GameUIManager.Instance != null)
            GameUIManager.Instance.ShowNotification($"Trade accepted: {feedbackMessage}");

        OnTradeStatus?.Invoke(feedbackMessage, true);
        OnTradeCompleted?.Invoke();
        Debug.Log($"[TradeManager] {feedbackMessage}");
        return true;
    }

    private string FormatOfferPart(int ip, List<TileData> tiles)
    {
        List<string> parts = new List<string>();
        if (ip > 0) parts.Add($"{ip} IP");
        if (tiles != null && tiles.Count > 0)
        {
            List<string> names = new List<string>();
            foreach (var t in tiles)
                if (t != null) names.Add(t.tileName);
            if (names.Count > 0) parts.Add(string.Join(", ", names));
        }
        return parts.Count > 0 ? string.Join(" + ", parts) : "0 IP";
    }

    private int EstimateTileValue(TileData t)
    {
        if (t == null) return 0;
        int val = Mathf.Max(50, t.purchaseCost);
        if (t.buildingLevel >= 1) val += t.upgradeCostLv1;
        if (t.buildingLevel >= 2) val += t.upgradeCostLv2;
        if (t.buildingLevel >= 3) val += t.upgradeCostLv3;
        return val;
    }

    private bool EvaluateBotBundleTrade(
        PlayerController bot,
        int receivedIP,
        int givenIP,
        List<TileData> receivedTiles,
        List<TileData> givenTiles
    )
    {
        if (bot == null) return false;
        if (bot.currentIP - givenIP < botReserveIP) return false;

        int givenValue = givenIP;
        if (givenTiles != null)
            foreach (var t in givenTiles) givenValue += EstimateTileValue(t);

        int receivedValue = receivedIP;
        if (receivedTiles != null)
            foreach (var t in receivedTiles) receivedValue += EstimateTileValue(t);

        if (givenValue == 0 && receivedValue > 0) return true;
        if (receivedValue == 0 && givenValue > 0) return false;

        float ratio = (float)receivedValue / Mathf.Max(1, givenValue);
        return ratio >= botFairnessRatio;
    }

    public void TryBotInitiateTrade(PlayerController bot)
    {
        if (bot == null || !IsBot(bot)) return;
        if (UnityEngine.Random.value > botInitiateChance) return;

        var candidates = GetOtherPlayers(bot);
        if (candidates.Count == 0) return;

        PlayerController partner = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        if (partner == null) return;

        List<TileData> botProps = GetOwnedProperties(bot);
        List<TileData> partnerProps = GetOwnedProperties(partner);

        int maxGiveIP = Mathf.Max(0, bot.currentIP - botReserveIP);
        int offerIP = maxGiveIP > 0 ? Mathf.Min(150, maxGiveIP / 2) : 0;
        int askIP = partner.currentIP >= 100 ? Mathf.Min(100, partner.currentIP / 5) : 0;

        List<TileData> botOfferTiles = new List<TileData>();
        List<TileData> botAskTiles = new List<TileData>();

        // 优先尝试用空闲地块或 IP 换取对方地块/IP
        if (partnerProps.Count > 0 && (offerIP > 0 || botProps.Count > 0))
        {
            botAskTiles.Add(partnerProps[UnityEngine.Random.Range(0, partnerProps.Count)]);
            if (botProps.Count > 0 && UnityEngine.Random.value < 0.5f)
                botOfferTiles.Add(botProps[UnityEngine.Random.Range(0, botProps.Count)]);
        }
        else if (botProps.Count > 0 && askIP > 0)
        {
            botOfferTiles.Add(botProps[UnityEngine.Random.Range(0, botProps.Count)]);
        }

        if (offerIP == 0 && askIP == 0 && botOfferTiles.Count == 0 && botAskTiles.Count == 0)
            return;

        if (IsBot(partner))
        {
            if (EvaluateBotBundleTrade(partner, offerIP, askIP, botOfferTiles, botAskTiles))
            {
                SubmitBundleTrade(bot, partner, offerIP, askIP, botOfferTiles, botAskTiles, out _);
            }
            else
            {
                OnTradeStatus?.Invoke($"{partner.playerName} rejected {bot.playerName}'s trade.", false);
            }
        }
        else
        {
            // 对人类玩家（Me）发起交易：弹出中央 Accept / Decline / Negotiate 框并记入待处理列表
            TradePanelUI panelUI = UnityEngine.Object.FindFirstObjectByType<TradePanelUI>();
            if (panelUI != null)
            {
                panelUI.ReceiveIncomingTrade(bot, offerIP, askIP, botOfferTiles, botAskTiles, "Bot trade offer");
            }
            else
            {
                OnTradeStatus?.Invoke($"{bot.playerName} offers {offerIP} IP for your {askIP} IP.", true);
            }
        }
    }

    public bool ExecutePropertyTrade(
        PlayerController seller,
        PlayerController buyer,
        TileData offeredTile,
        int ipFromBuyerToSeller
    )
    {
        if (seller == null || buyer == null || offeredTile == null) return false;
        return SubmitBundleTrade(
            buyer,
            seller,
            ipFromBuyerToSeller,
            0,
            null,
            new List<TileData> { offeredTile },
            out _
        );
    }

    public bool SellPropertyToBank(PlayerController owner, TileData tile, float refundRatio = 0.5f)
    {
        if (owner == null || tile == null) return false;
        if (tile.tileType != TileType.CulturalBuilding) return false;
        if (tile.ownerName != owner.playerName) return false;

        int upgradeValue = 0;
        if (tile.buildingLevel >= 1) upgradeValue += Mathf.Max(0, tile.upgradeCostLv1);
        if (tile.buildingLevel >= 2) upgradeValue += Mathf.Max(0, tile.upgradeCostLv2);
        if (tile.buildingLevel >= 3) upgradeValue += Mathf.Max(0, tile.upgradeCostLv3);

        int baseValue = tile.purchaseCost + upgradeValue;
        int refundIP = Mathf.Max(10, Mathf.RoundToInt(baseValue * Mathf.Clamp01(refundRatio)));

        owner.currentIP += refundIP;
        tile.ownerName = "";
        tile.buildingLevel = 0;
        tile.ClearOwnBuilding();
        tile.RefreshTileUI();

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(owner.playerName, owner.currentIP);
            GameUIManager.Instance.ShowNotification($"Sold {tile.tileName} for +{refundIP} IP");
        }

        OnTradeCompleted?.Invoke();
        Debug.Log($"[TradeManager] {owner.playerName} sold {tile.tileName} for {refundIP} IP.");
        return true;
    }
}