using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class EventCardData
{
    public string cardId;
    public string title;
    [TextArea(2, 5)]
    public string description;
    public EventCardEffectType effectType;
    public int ipDelta;
    public int moveSteps;
    public bool skipNextTurn;
    public string targetDistrictKey;
    public bool affectAllOtherPlayers;
}

public enum EventCardEffectType
{
    GainOrLoseIP,
    MoveSteps,
    SkipNextTurn,
    CollectFromAllPlayers,
    PayAllPlayers,
    DistrictBonusIP
}

[CreateAssetMenu(fileName = "BunkapolyEventDeck", menuName = "Bunkapoly/Event Card Deck", order = 1)]
public class EventCardDeck : ScriptableObject
{
    public string deckTitle = "Heritage Event";
    public List<EventCardData> cards = new List<EventCardData>();

    private readonly List<int> drawBag = new List<int>();

    public EventCardData DrawCard()
    {
        if (cards == null || cards.Count == 0) return CreateFallbackCard();

        if (drawBag.Count == 0) RefillAndShuffle();

        int nextIdx = drawBag[0];
        drawBag.RemoveAt(0);
        return cards[Mathf.Clamp(nextIdx, 0, cards.Count - 1)];
    }

    private void RefillAndShuffle()
    {
        drawBag.Clear();
        for (int i = 0; i < cards.Count; i++) drawBag.Add(i);

        for (int i = drawBag.Count - 1; i > 0; i--)
        {
            int j = UnityEngine.Random.Range(0, i + 1);
            int tmp = drawBag[i];
            drawBag[i] = drawBag[j];
            drawBag[j] = tmp;
        }
    }

    private EventCardData CreateFallbackCard()
    {
        return new EventCardData
        {
            cardId = "FALLBACK_FESTIVAL",
            title = "Lantern Festival Blessing",
            description = "Celebrate local heritage and receive 120 IP.",
            effectType = EventCardEffectType.GainOrLoseIP,
            ipDelta = 120
        };
    }

    /// <summary>
    /// SERVER ONLY. Applies IP-type effects through the authoritative NetworkGameState.
    /// Movement-type effects are not driven from here any more (the server owns movement).
    /// </summary>
    public static void ApplyCardEffect(EventCardData card, PlayerController player, Action onComplete = null)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (card == null || player == null || gs == null || !gs.IsServer)
        {
            onComplete?.Invoke();
            return;
        }

        int seat = player.playerID;

        switch (card.effectType)
        {
            case EventCardEffectType.GainOrLoseIP:
                gs.ServerAddIP(seat, card.ipDelta);
                break;

            case EventCardEffectType.MoveSteps:
                Debug.LogWarning("[EventCardDeck] MoveSteps cards are not supported in networked matches; use the CardDeck 'MoveSteps' effect.");
                break;

            case EventCardEffectType.SkipNextTurn:
                Debug.LogWarning("[EventCardDeck] SkipNextTurn cards: use the CardDeck 'SkipTurn' effect in networked matches.");
                break;

            case EventCardEffectType.CollectFromAllPlayers:
                {
                    int collected = 0;
                    for (int s = 0; s < gs.SeatCount; s++)
                    {
                        if (s == seat || gs.IsBankrupt(s)) continue;
                        int amt = Mathf.Min(gs.GetIP(s), Mathf.Max(1, card.ipDelta));
                        gs.ServerAddIP(s, -amt);
                        collected += amt;
                    }
                    if (collected > 0) gs.ServerAddIP(seat, collected);
                }
                break;

            case EventCardEffectType.PayAllPlayers:
                {
                    int eachPay = Mathf.Max(1, card.ipDelta);
                    for (int s = 0; s < gs.SeatCount; s++)
                    {
                        if (s == seat || gs.IsBankrupt(s)) continue;
                        int payAmt = Mathf.Min(gs.GetIP(seat), eachPay);
                        if (payAmt > 0)
                        {
                            gs.ServerAddIP(seat, -payAmt);
                            gs.ServerAddIP(s, payAmt);
                        }
                    }
                }
                break;

            case EventCardEffectType.DistrictBonusIP:
                if (player.PlayerHasMonopoly(card.targetDistrictKey)) gs.ServerAddIP(seat, card.ipDelta);
                break;
        }

        gs.ServerCheckStatus();
        onComplete?.Invoke();
    }
}
