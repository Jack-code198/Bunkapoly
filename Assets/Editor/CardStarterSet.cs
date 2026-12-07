using UnityEditor;
using UnityEngine;

public static class CardStarterSet
{
    [MenuItem("Board/Create Starter Card Set")]
    public static void CreateStarterSet()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Cards"))
            AssetDatabase.CreateFolder("Assets", "Cards");

        // ---------------- Chance cards ----------------
        Make("Bank Dividend", CardDeck.Chance, "The bank pays you a dividend.",
            new CardEffect { type = CardEffectType.Money, value = 50 });

        Make("Speeding Fine", CardDeck.Chance, "Pay a speeding fine.",
            new CardEffect { type = CardEffectType.Money, value = -15 });

        Make("Advance to START", CardDeck.Chance, "Advance to START and collect 200 IP.",
            new CardEffect { type = CardEffectType.MoveToTile, value = 0 });

        Make("Heritage Inspection", CardDeck.Chance, "Your site is under review! Go directly to Heritage Inspection. Do not pass START.",
            new CardEffect { type = CardEffectType.HeritageInspection, value = 0 });

        Make("Inspection Pass", CardDeck.Chance, "Keep this card. It lets you skip one Heritage Inspection.",
            new CardEffect { type = CardEffectType.InspectionPass, value = 1 });

        Make("Move Back 3", CardDeck.Chance, "Go back 3 spaces.",
            new CardEffect { type = CardEffectType.MoveSteps, value = -3 });

        Make("Move Forward 3", CardDeck.Chance, "Move forward 3 spaces.",
            new CardEffect { type = CardEffectType.MoveSteps, value = 3 });

        // ---------------- Event cards ----------------
        Make("Property Interest", CardDeck.Event, "Your property earns interest.",
            new CardEffect { type = CardEffectType.Money, value = 100 });

        Make("School Fees", CardDeck.Event, "Pay school fees.",
            new CardEffect { type = CardEffectType.Money, value = -50 });

        Make("Collect From All", CardDeck.Event, "It is your birthday! Collect 25 IP from every player.",
            new CardEffect { type = CardEffectType.CollectFromEachPlayer, value = 25 });

        Make("Pay All Players", CardDeck.Event, "You host a feast. Pay 25 IP to every player.",
            new CardEffect { type = CardEffectType.PayEachPlayer, value = 25 });

        Make("Rest a While", CardDeck.Event, "Take a rest. Skip your next turn.",
            new CardEffect { type = CardEffectType.SkipTurn, value = 0 });

        // ---------------- Disaster / special events (hook particle keys in CardVfxManager) ----------------
        Make("Fire", CardDeck.Event, "A fire breaks out! Every other player's buildings drop 1 level. Players with no buildings pay 300 IP.",
            "fire_alarm",
            new CardEffect { type = CardEffectType.DisasterOthers, value = 300, value2 = 0, customKey = "fire" });

        Make("Smog", CardDeck.Event, "Thick smog covers the board! Choose up to 2 heritages of other players and take them over with their buildings. Only one per zone.",
            "",
            new CardEffect { type = CardEffectType.StealTiles, value = 2, customKey = "smog" });

        Make("Spring Festival", CardDeck.Event, "Spring arrives! Collect 150 IP.",
            "spring",
            new CardEffect { type = CardEffectType.Money, value = 150 });

        Make("Earthquake", CardDeck.Event, "An earthquake hits! Every other player's buildings drop 1 level. Players with no buildings pay 300 IP.",
            "",
            new CardEffect { type = CardEffectType.DisasterAll, value = 300, value2 = 0, customKey = "quake" });

        Make("Restoration Fund", CardDeck.Event, "Pay 50 IP for each of your buildings.",
            new CardEffect { type = CardEffectType.RepairFee, value = 50 });

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Starter card set created in Assets/Cards/");
    }

    [MenuItem("Board/Assign All Cards To Deck Manager")]
    public static void AssignAllCards()
    {
        var mgr = Object.FindFirstObjectByType<CardDeckManager>();
        if (mgr == null) { Debug.LogWarning("No CardDeckManager in the open scene."); return; }

        var chance = new System.Collections.Generic.List<CardData>();
        var evt = new System.Collections.Generic.List<CardData>();
        foreach (string guid in AssetDatabase.FindAssets("t:CardData"))
        {
            var c = AssetDatabase.LoadAssetAtPath<CardData>(AssetDatabase.GUIDToAssetPath(guid));
            if (c == null) continue;
            if (c.deck == CardDeck.Chance) chance.Add(c); else evt.Add(c);
        }

        Undo.RecordObject(mgr, "Assign cards");
        mgr.chanceCards = chance.ToArray();
        mgr.eventCards = evt.ToArray();
        EditorUtility.SetDirty(mgr);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(mgr.gameObject.scene);
        Debug.Log($"CardDeckManager: {chance.Count} chance cards, {evt.Count} event cards assigned.");
    }

    private static void Make(string name, CardDeck deck, string message, params CardEffect[] effects)
    {
        Make(name, deck, message, "", effects);
    }

    private static void Make(string name, CardDeck deck, string message, string vfxKey, params CardEffect[] effects)
    {
        var card = ScriptableObject.CreateInstance<CardData>();
        card.deck = deck;
        card.title = name;
        card.message = message;
        card.vfxKey = vfxKey;
        card.effects = effects;
        AssetDatabase.CreateAsset(card, $"Assets/Cards/Card_{name.Replace(" ", "")}.asset");
    }
}