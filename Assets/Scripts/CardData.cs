using System;
using UnityEngine;

public enum CardDeck { Chance, Community }

public enum CardEffectType
{
    Money, MoveToTile, MoveSteps, GoToJail, GetOutOfJail, SkipTurn, CollectFromEachPlayer, PayEachPlayer, Custom
}

[Serializable]
public class CardEffect
{
    public CardEffectType type;
    public int value;
    public string customKey;
}

[CreateAssetMenu(menuName = "Board/Event Card", fileName = "Card_")]
public class CardData : ScriptableObject
{
    public CardDeck deck = CardDeck.Chance;
    public string title = "Chance";
    public Sprite cardArtwork;
    public Sprite cardBackArtwork;

    [TextArea(2, 4)]
    public string message = "You found a lucky coin! Collect 100 IP.";

    [Min(1)] public int weight = 1;
    public CardEffect[] effects;
}

public static class CardEvents
{
    public static event Action<string, PlayerController> OnCustomEffect;
    public static void RaiseCustom(string key, PlayerController p) => OnCustomEffect?.Invoke(key, p);
}