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
    public float botInitiateChance = 0.4f;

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

        if (initiatorIP == 0 && targetIP == 0)
        {
            feedbackMessage = "Slide IP amount first.";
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

        if (IsBot(target) && !EvaluateBotIPTrade(target, receivedIP: initiatorIP, givenIP: targetIP))
        {
            feedbackMessage = $"{target.playerName} rejected trade with {initiator.playerName} ({initiatorIP} / {targetIP} IP).";
            if (GameUIManager.Instance != null)
                GameUIManager.Instance.ShowNotification(feedbackMessage);
            OnTradeStatus?.Invoke(feedbackMessage, false);
            return false;
        }

        initiator.currentIP -= initiatorIP;
        initiator.currentIP += targetIP;

        target.currentIP -= targetIP;
        target.currentIP += initiatorIP;

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(initiator.playerName, initiator.currentIP);
            GameUIManager.Instance.UpdatePlayerHUD(target.playerName, target.currentIP);
            GameUIManager.Instance.ShowNotification(
                $"Trade accepted: {initiator.playerName} <-> {target.playerName} ({initiatorIP} / {targetIP} IP)"
            );
        }

        feedbackMessage = $"{initiator.playerName} & {target.playerName} accepted trade ({initiatorIP} / {targetIP} IP).";
        OnTradeStatus?.Invoke(feedbackMessage, true);
        OnTradeCompleted?.Invoke();
        Debug.Log($"[TradeManager] {feedbackMessage}");
        return true;
    }

    private bool EvaluateBotIPTrade(PlayerController bot, int receivedIP, int givenIP)
    {
        if (bot == null) return false;
        if (givenIP == 0 && receivedIP > 0) return true;
        if (receivedIP == 0 && givenIP > 0) return false;
        if (bot.currentIP - givenIP < botReserveIP) return false;

        float ratio = (float)receivedIP / Mathf.Max(1, givenIP);
        return ratio >= botFairnessRatio;
    }

    public void TryBotInitiateTrade(PlayerController bot)
    {
        if (bot == null || !IsBot(bot)) return;
        if (UnityEngine.Random.value > botInitiateChance) return;
        if (bot.currentIP <= botReserveIP + 50) return;

        var candidates = GetOtherPlayers(bot);
        if (candidates.Count == 0) return;

        PlayerController partner = candidates[UnityEngine.Random.Range(0, candidates.Count)];
        if (partner == null || partner.currentIP < 100) return;

        int maxGive = Mathf.Max(0, bot.currentIP - botReserveIP);
        int offerIP = Mathf.Min(150, maxGive / 2);
        int askIP = Mathf.Min(offerIP, partner.currentIP / 5);
        if (offerIP <= 0 || askIP <= 0) return;

        if (IsBot(partner))
        {
            if (EvaluateBotIPTrade(partner, receivedIP: offerIP, givenIP: askIP))
            {
                SubmitIPTrade(bot, partner, offerIP, askIP, out _);
            }
            else
            {
                OnTradeStatus?.Invoke($"{partner.playerName} rejected {bot.playerName}'s trade ({offerIP} / {askIP} IP).", false);
            }
        }
        else
        {
            OnTradeStatus?.Invoke($"{bot.playerName} offers {offerIP} IP for {partner.playerName}'s {askIP} IP.", true);
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.ShowNotification(
                    $"{bot.playerName} offers {offerIP} IP for your {askIP} IP."
                );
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
        if (seller == null || buyer == null || offeredTile == null)
        {
            Debug.LogWarning("[TradeManager] Invalid trade participants or tile.");
            return false;
        }

        if (offeredTile.tileType != TileType.CulturalBuilding)
        {
            Debug.LogWarning("[TradeManager] Only CulturalBuilding tiles can be traded.");
            return false;
        }

        if (offeredTile.ownerName != seller.playerName)
        {
            Debug.LogWarning($"[TradeManager] {seller.playerName} does not own {offeredTile.tileName}.");
            return false;
        }

        if (ipFromBuyerToSeller > 0 && buyer.currentIP < ipFromBuyerToSeller)
        {
            Debug.LogWarning($"[TradeManager] {buyer.playerName} does not have enough IP ({ipFromBuyerToSeller}).");
            return false;
        }

        if (ipFromBuyerToSeller > 0)
        {
            buyer.currentIP -= ipFromBuyerToSeller;
            seller.currentIP += ipFromBuyerToSeller;
        }

        offeredTile.SetPropertyOwner(buyer.playerName, buyer.playerColor);
        if (offeredTile.buildingLevel > 0)
        {
            offeredTile.SpawnPrefabForCurrentLevel();
        }

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(buyer.playerName, buyer.currentIP);
            GameUIManager.Instance.UpdatePlayerHUD(seller.playerName, seller.currentIP);
            GameUIManager.Instance.ShowNotification($"Traded {offeredTile.tileName}: {seller.playerName} -> {buyer.playerName}");
        }

        OnTradeStatus?.Invoke($"Accepted property trade: {offeredTile.tileName} ({seller.playerName} -> {buyer.playerName}, {ipFromBuyerToSeller} IP).", true);
        OnTradeCompleted?.Invoke();
        Debug.Log($"[TradeManager] Traded {offeredTile.tileName} from {seller.playerName} to {buyer.playerName} for {ipFromBuyerToSeller} IP.");
        return true;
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