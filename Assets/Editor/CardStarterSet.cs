#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class CardStarterSet
{
    [MenuItem("Board/Create Starter Card Set")]
    public static void CreateStarterSet()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Cards"))
            AssetDatabase.CreateFolder("Assets", "Cards");

        Make("Bank Dividend", CardDeck.Chance, "The bank pays you a dividend.",
            new CardEffect { type = CardEffectType.Money, value = 50 });

        Make("Speeding Fine", CardDeck.Chance, "Pay a speeding fine.",
            new CardEffect { type = CardEffectType.Money, value = -15 });

        Make("Advance to START", CardDeck.Chance, "Advance to START and collect 200 IP.",
            new CardEffect { type = CardEffectType.MoveToTile, value = 0 });

        Make("Go to Jail", CardDeck.Chance, "You have been caught! Go directly to Jail. Do not pass START.",
            new CardEffect { type = CardEffectType.GoToJail, value = 0 });

        Make("Get Out of Jail Free", CardDeck.Chance, "Keep this card. It can be used to leave Jail.",
            new CardEffect { type = CardEffectType.GetOutOfJail, value = 1 });

        Make("Move Back 3", CardDeck.Chance, "Go back 3 spaces.",
            new CardEffect { type = CardEffectType.MoveSteps, value = -3 });

        Make("Move Forward 3", CardDeck.Chance, "Move forward 3 spaces.",
            new CardEffect { type = CardEffectType.MoveSteps, value = 3 });

        Make("Property Interest", CardDeck.Community, "Your property earns interest.",
            new CardEffect { type = CardEffectType.Money, value = 100 });

        Make("School Fees", CardDeck.Community, "Pay school fees.",
            new CardEffect { type = CardEffectType.Money, value = -50 });

        Make("Collect From All", CardDeck.Community, "It is your birthday! Collect 25 IP from every player.",
            new CardEffect { type = CardEffectType.CollectFromEachPlayer, value = 25 });

        Make("Pay All Players", CardDeck.Community, "You host a feast. Pay 25 IP to every player.",
            new CardEffect { type = CardEffectType.PayEachPlayer, value = 25 });

        Make("Rest a While", CardDeck.Community, "Take a rest. Skip your next turn.",
            new CardEffect { type = CardEffectType.SkipTurn, value = 0 });

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Starter card set created in Assets/Cards/");
    }

    private static void Make(string name, CardDeck deck, string message, params CardEffect[] effects)
    {
        var card = ScriptableObject.CreateInstance<CardData>();
        card.deck = deck;
        card.title = deck == CardDeck.Chance ? "Chance" : "Community Chest";
        card.message = message;
        card.effects = effects;
        AssetDatabase.CreateAsset(card, $"Assets/Cards/Card_{name.Replace(" ", "")}.asset");
    }
}
#endif