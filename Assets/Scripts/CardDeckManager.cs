using System.Collections.Generic;
using UnityEngine;

public class CardDeckManager : MonoBehaviour
{
    public static CardDeckManager Instance { get; private set; }

    [Header("Assign CardData assets here")]
    public CardData[] chanceCards;
    public CardData[] communityCards;

    private readonly Dictionary<CardDeck, List<CardData>> drawPile = new();
    private readonly Dictionary<CardDeck, List<CardData>> discardPile = new();

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        drawPile[CardDeck.Chance] = BuildWeighted(chanceCards);
        drawPile[CardDeck.Community] = BuildWeighted(communityCards);
        discardPile[CardDeck.Chance] = new List<CardData>();
        discardPile[CardDeck.Community] = new List<CardData>();
        Shuffle(drawPile[CardDeck.Chance]);
        Shuffle(drawPile[CardDeck.Community]);
    }

    public CardData Draw(CardDeck deck)
    {
        if (!drawPile.ContainsKey(deck) || drawPile[deck].Count == 0)
        {
            if (discardPile.ContainsKey(deck) && discardPile[deck].Count > 0)
            {
                drawPile[deck].AddRange(discardPile[deck]);
                discardPile[deck].Clear();
                Shuffle(drawPile[deck]);
            }
            else return null;
        }

        int last = drawPile[deck].Count - 1;
        CardData card = drawPile[deck][last];
        drawPile[deck].RemoveAt(last);
        discardPile[deck].Add(card);
        return card;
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