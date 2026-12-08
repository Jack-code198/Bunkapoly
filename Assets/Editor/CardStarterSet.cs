using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// The 10 Chance + 10 Event card set.
///   Board > Create Starter Card Set        : creates every card that does not exist yet (existing cards are NOT overwritten, so their artwork stays), fixes texts and sets the weights
///   Board > Apply Card Artwork             : reads the pictures from Assets/Cards/Art/ and puts them on the cards
///   Board > Assign All Cards To Deck Manager : puts exactly the 10 Chance + 10 Event cards into the CardDeckManager of the open scene
///
/// Pictures go in Assets/Cards/Art/ and are named after the card WITHOUT spaces (BankDividend.png, Fire.png ...).
/// Card backs: Back_Chance.png and Back_Event.png (png or jpg).
/// </summary>
public static class CardStarterSet
{
    private const string CardFolder = "Assets/Cards";
    private const string ArtFolder = "Assets/Cards/Art";

    // ---- the final decks ----
    private static readonly string[] ChanceTitles =
    {
        "Bank Dividend", "Speeding Fine", "Advance to START", "Heritage Inspection", "Inspection Pass",
        "Move Back 3", "Move Forward 3", "Lucky Find", "Pickpocket", "Tax Audit"
    };

    // title -> draw weight (Event deck: 5 disasters = 40%, 5 others = 60%)
    private static readonly KeyValuePair<string, int>[] EventWeights =
    {
        new KeyValuePair<string, int>("Fire", 8),
        new KeyValuePair<string, int>("Earthquake", 8),
        new KeyValuePair<string, int>("Smog", 8),
        new KeyValuePair<string, int>("Tsunami", 8),
        new KeyValuePair<string, int>("Typhoon", 8),
        new KeyValuePair<string, int>("Property Interest", 12),
        new KeyValuePair<string, int>("Collect From All", 12),
        new KeyValuePair<string, int>("Pay All Players", 12),
        new KeyValuePair<string, int>("Spring Festival", 12),
        new KeyValuePair<string, int>("Restoration Fund", 12),
    };

    // =================================================================
    [MenuItem("Board/Create Starter Card Set")]
    public static void CreateStarterSet()
    {
        EnsureFolder(CardFolder);

        // ---------------- Chance cards (10) ----------------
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

        Make("Lucky Find", CardDeck.Chance, "You find a lucky coin purse. Collect 100 IP.",
            new CardEffect { type = CardEffectType.Money, value = 100 });

        Make("Pickpocket", CardDeck.Chance, "You pick a rival's pocket. Take 100 IP from one other player.",
            new CardEffect { type = CardEffectType.StealIP, value = 100 });

        Make("Tax Audit", CardDeck.Chance, "The tax office audits you. Pay 100 IP.",
            new CardEffect { type = CardEffectType.Money, value = -100 });

        // ---------------- Event cards (10) ----------------
        Make("Property Interest", CardDeck.Event, "Your property earns interest.",
            new CardEffect { type = CardEffectType.Money, value = 100 });

        Make("Collect From All", CardDeck.Event, "It is your birthday! Collect 25 IP from every player.",
            new CardEffect { type = CardEffectType.CollectFromEachPlayer, value = 25 });

        Make("Pay All Players", CardDeck.Event, "You host a feast. Pay 25 IP to every player.",
            new CardEffect { type = CardEffectType.PayEachPlayer, value = 25 });

        Make("Spring Festival", CardDeck.Event, "Spring arrives! Collect 150 IP.",
            "spring",
            new CardEffect { type = CardEffectType.Money, value = 150 });

        Make("Restoration Fund", CardDeck.Event, "Pay 50 IP for each of your buildings.",
            new CardEffect { type = CardEffectType.RepairFee, value = 50 });

        // ---------------- Disaster / special events (hook particle keys in CardVfxManager) ----------------
        Make("Fire", CardDeck.Event, "A fire breaks out! Every other player's buildings drop 1 level. Players with no buildings pay 300 IP.",
            "fire_alarm",
            new CardEffect { type = CardEffectType.DisasterOthers, value = 300, value2 = 0, customKey = "fire" });

        Make("Smog", CardDeck.Event, "Thick smog covers the board! Choose up to 2 heritages of other players and take them over with their buildings. Only one per zone.",
            "",
            new CardEffect { type = CardEffectType.StealTiles, value = 2, customKey = "smog" });

        Make("Earthquake", CardDeck.Event, "An earthquake hits! Every player's buildings drop 1 level. Players with no buildings pay 300 IP.",
            "",
            new CardEffect { type = CardEffectType.DisasterAll, value = 300, value2 = 0, customKey = "quake" });

        Make("Tsunami", CardDeck.Event, "A giant wave crashes over the coast! Every other player's buildings drop 1 level. Players with no buildings pay 150 IP.",
            "tsunami_big",
            new CardEffect { type = CardEffectType.DisasterOthers, value = 150, value2 = 0, customKey = "tsunami" });

        Make("Typhoon", CardDeck.Event, "A typhoon smashes one building of EVERY other player (completed zones first): it drops 2 levels. A Lv.1 building simply disappears. Players with no buildings pay 100 IP.",
            "typhoon_big",
            new CardEffect { type = CardEffectType.TyphoonStrike, value = 100, value2 = 2, customKey = "typhoon" });

        // the Earthquake hits EVERY player: make sure an older card does not say "other"
        CardData quake = FindByTitle("Earthquake");
        if (quake != null)
        {
            quake.message = "An earthquake hits! Every player's buildings drop 1 level. Players with no buildings pay 300 IP.";
            EditorUtility.SetDirty(quake);
        }

        // ---------------- weights ----------------
        foreach (string t in ChanceTitles)
        {
            CardData c = FindByTitle(t);
            if (c != null) { c.weight = 1; EditorUtility.SetDirty(c); }
        }
        foreach (var kv in EventWeights)
        {
            CardData c = FindByTitle(kv.Key);
            if (c != null) { c.weight = kv.Value; EditorUtility.SetDirty(c); }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("Card set ready in Assets/Cards/ (10 Chance + 10 Event, weights set). Next: Board > Apply Card Artwork, then Board > Assign All Cards To Deck Manager.");
    }

    // =================================================================
    [MenuItem("Board/Apply Card Artwork")]
    public static void ApplyArtwork()
    {
        EnsureFolder(ArtFolder);

        Sprite backChance = LoadSprite("Back_Chance");
        Sprite backEvent = LoadSprite("Back_Event");

        int art = 0, missing = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:CardData"))
        {
            CardData c = AssetDatabase.LoadAssetAtPath<CardData>(AssetDatabase.GUIDToAssetPath(guid));
            if (c == null) continue;

            Sprite s = LoadSprite(c.title.Replace(" ", ""));
            if (s != null) { c.cardArtwork = s; art++; }
            else if (IsInFinalSet(c.title)) { missing++; Debug.Log($"[Cards] No picture for '{c.title}' (expected {ArtFolder}/{c.title.Replace(" ", "")}.png)"); }

            Sprite back = c.deck == CardDeck.Chance ? backChance : backEvent;
            if (back != null) c.cardBackArtwork = back;
            EditorUtility.SetDirty(c);
        }

        AssetDatabase.SaveAssets();
        Debug.Log($"[Cards] Artwork applied to {art} cards. Cards without a picture: {missing}. Back Chance: {(backChance != null ? "ok" : "not found")}, Back Event: {(backEvent != null ? "ok" : "not found")}.");
    }

    // =================================================================
    [MenuItem("Board/Assign All Cards To Deck Manager")]
    public static void AssignAllCards()
    {
        var mgr = Object.FindFirstObjectByType<CardDeckManager>();
        if (mgr == null) { Debug.LogWarning("No CardDeckManager in the open scene."); return; }

        var chance = new List<CardData>();
        var evt = new List<CardData>();
        foreach (string t in ChanceTitles) { CardData c = FindByTitle(t); if (c != null) chance.Add(c); else Debug.LogWarning($"[Cards] Chance card '{t}' not found (run Board > Create Starter Card Set)."); }
        foreach (var kv in EventWeights) { CardData c = FindByTitle(kv.Key); if (c != null) evt.Add(c); else Debug.LogWarning($"[Cards] Event card '{kv.Key}' not found (run Board > Create Starter Card Set)."); }

        Undo.RecordObject(mgr, "Assign cards");
        mgr.chanceCards = chance.ToArray();
        mgr.eventCards = evt.ToArray();
        EditorUtility.SetDirty(mgr);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(mgr.gameObject.scene);
        Debug.Log($"CardDeckManager: {chance.Count} chance cards, {evt.Count} event cards assigned. Save the scene.");
    }

    // =================================================================
    //  helpers
    // =================================================================
    private static bool IsInFinalSet(string title)
    {
        foreach (string t in ChanceTitles) if (t == title) return true;
        foreach (var kv in EventWeights) if (kv.Key == title) return true;
        return false;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace("\\", "/");
        string leaf = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, leaf);
    }

    private static CardData FindByTitle(string title)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:CardData"))
        {
            CardData c = AssetDatabase.LoadAssetAtPath<CardData>(AssetDatabase.GUIDToAssetPath(guid));
            if (c != null && c.title == title) return c;
        }
        return null;
    }

    private static void Make(string name, CardDeck deck, string message, params CardEffect[] effects)
    {
        Make(name, deck, message, "", effects);
    }

    /// <summary>Creates the card only if it does not exist yet, so existing cards (and their pictures) are never overwritten.</summary>
    private static void Make(string name, CardDeck deck, string message, string vfxKey, params CardEffect[] effects)
    {
        if (FindByTitle(name) != null) return;

        var card = ScriptableObject.CreateInstance<CardData>();
        card.deck = deck;
        card.title = name;
        card.message = message;
        card.vfxKey = vfxKey;
        card.effects = effects;
        AssetDatabase.CreateAsset(card, $"{CardFolder}/Card_{name.Replace(" ", "")}.asset");
        Debug.Log($"[Cards] Created '{name}'.");
    }

    /// <summary>Loads Assets/Cards/Art/{name}.png|jpg|jpeg and makes sure it is imported as a Sprite.</summary>
    private static Sprite LoadSprite(string name)
    {
        foreach (string ext in new[] { ".png", ".jpg", ".jpeg", ".PNG", ".JPG" })
        {
            string path = $"{ArtFolder}/{name}{ext}";
            if (!File.Exists(path)) continue;

            var imp = AssetImporter.GetAtPath(path) as TextureImporter;
            if (imp != null && imp.textureType != TextureImporterType.Sprite)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.alphaIsTransparency = true;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }
        return null;
    }
}