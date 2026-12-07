using System.Collections.Generic;
using UnityEngine;

public class CardDeckManager : MonoBehaviour
{
    public static CardDeckManager Instance { get; private set; }

    [Header("Assign CardData assets here")]
    public CardData[] chanceCards;
    [UnityEngine.Serialization.FormerlySerializedAs("communityCards")]
    public CardData[] eventCards;

    [Header("Shuffle")]
    [Tooltip("ON = cards come in random order (normal play). OFF = fixed list order (used by the test controller).")]
    public bool shuffleDeck = true;

    [Header("Temporary test")]
    [Tooltip("ON = the Event deck only draws the 3 disaster cards (Fire, Earthquake, Smog). Turn OFF for normal play.")]
    public bool onlyDisasterEvents = false;

    private List<CardData> chanceSource = new List<CardData>();
    private List<CardData> eventSource = new List<CardData>();

    private readonly Dictionary<CardDeck, List<CardData>> drawPile = new();
    private readonly Dictionary<CardDeck, List<CardData>> discardPile = new();

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        // Each card goes to the deck written on the CARD ITSELF (CardData.deck), no matter which list
        // it was dropped into, so a card in the wrong list can no longer end up in the wrong deck.
        var all = new List<CardData>();
        if (chanceCards != null) all.AddRange(chanceCards);
        if (eventCards != null) all.AddRange(eventCards);
        var chanceList = new List<CardData>();
        var eventList = new List<CardData>();
        var seen = new HashSet<CardData>();
        foreach (var c in all)
        {
            if (c == null || !seen.Add(c)) continue;
            if (c.deck == CardDeck.Chance) chanceList.Add(c); else eventList.Add(c);
        }
        chanceSource = chanceList;
        eventSource = eventList;
        RebuildPiles();
    }

    private void RebuildPiles()
    {
        drawPile[CardDeck.Chance] = BuildWeighted(chanceSource.ToArray());
        var evSrc = eventSource;
        if (onlyDisasterEvents)
        {
            var only = evSrc.FindAll(IsDisaster);
            if (only.Count > 0) evSrc = only;
        }
        drawPile[CardDeck.Event] = BuildWeighted(evSrc.ToArray());
        discardPile[CardDeck.Chance] = new List<CardData>();
        discardPile[CardDeck.Event] = new List<CardData>();
        if (shuffleDeck)
        {
            Shuffle(drawPile[CardDeck.Chance]);
            Shuffle(drawPile[CardDeck.Event]);
        }
    }

    /// <summary>Turn random shuffling on / off and restart both decks. Testing only.</summary>
    public void SetShuffle(bool on)
    {
        if (shuffleDeck == on) return;
        shuffleDeck = on;
        RebuildPiles();
        Debug.Log("[CardDeck] Shuffle " + (on ? "ON (random order)" : "OFF (list order, testing)"));
    }

    /// <summary>Finds a card by deck + title (used to replay a bot's card on every client).</summary>
    public CardData FindCard(CardDeck deck, string title)
    {
        foreach (var list in new[] { chanceCards, eventCards })
        {
            if (list == null) continue;
            foreach (var c in list)
                if (c != null && c.deck == deck && c.title == title) return c;
        }
        return null;
    }

    /// <summary>All cards in a stable order (chance list, then event list). Used by the dev test keys.</summary>
    public int CardCount
    {
        get
        {
            int n = 0;
            if (chanceCards != null) foreach (var c in chanceCards) if (c != null) n++;
            if (eventCards != null) foreach (var c in eventCards) if (c != null) n++;
            return n;
        }
    }

    public CardData GetCardByIndex(int index)
    {
        int n = 0;
        foreach (var list in new[] { chanceCards, eventCards })
        {
            if (list == null) continue;
            foreach (var c in list)
            {
                if (c == null) continue;
                if (n == index) return c;
                n++;
            }
        }
        return null;
    }

    public CardData Draw(CardDeck deck)
    {
        if (!drawPile.ContainsKey(deck) || drawPile[deck].Count == 0)
        {
            if (discardPile.ContainsKey(deck) && discardPile[deck].Count > 0)
            {
                drawPile[deck].AddRange(discardPile[deck]);
                discardPile[deck].Clear();
                if (shuffleDeck) Shuffle(drawPile[deck]);
            }
            else return null;
        }

        // shuffled: take from the end. not shuffled: take from the front so cards come in list order.
        int pick = shuffleDeck ? drawPile[deck].Count - 1 : 0;
        CardData card = drawPile[deck][pick];
        drawPile[deck].RemoveAt(pick);
        discardPile[deck].Add(card);
        return card;
    }

    private static bool IsDisaster(CardData c)
    {
        if (c == null || c.effects == null) return false;
        foreach (var e in c.effects)
            if (e != null && (e.type == CardEffectType.DisasterOthers || e.type == CardEffectType.DisasterAll || e.type == CardEffectType.StealTiles || e.type == CardEffectType.TyphoonStrike)) return true;
        return false;
    }

    private static List<CardData> BuildWeighted(CardData[] source)
    {
        var list = new List<CardData>();
        if (source == null) return list;
        foreach (var c in source)
        {
            if (c == null) continue;
            int w = Mathf.Max(1, c.weight);
            for (int i = 0; i < w; i++) list.Add(c);
        }
        return list;
    }

    private static void Shuffle(List<CardData> list)
    {
        for (int i = list.Count - 1; i > 0; i--)
        {
            int j = Random.Range(0, i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}