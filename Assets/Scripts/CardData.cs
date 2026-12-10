using System;
using UnityEngine;

public enum CardDeck { Chance, Event }

public enum CardEffectType
{
    Money, MoveToTile, MoveSteps, HeritageInspection, InspectionPass, SkipTurn, CollectFromEachPlayer, PayEachPlayer, Custom,

    // ---- disasters / events (always add new ones at the END so existing card assets keep their meaning) ----
    /// <summary>Fire, flood ... : every OTHER player's buildings lose 1 level (Lv.1 disappears). Players with no building pay 'value' IP.
    /// value2 = max buildings hit per player (0 = all). customKey = particle key played on each damaged tile.</summary>
    DisasterOthers,
    /// <summary>Earthquake ... : same as DisasterOthers but it hits EVERY player including the one who drew the card.</summary>
    DisasterAll,
    /// <summary>Smog / fog: all OTHER players cannot see the board for 'value' turns. customKey = particle key (played for them only).</summary>
    FogOthers,
    /// <summary>The player who drew the card rolls again right after this turn.</summary>
    ExtraTurn,
    /// <summary>Take 'value' IP from one random other player.</summary>
    StealIP,
    /// <summary>One of your buildings (full district owned, level below 3) is upgraded 1 level for free. customKey = particle key.</summary>
    FreeUpgrade,
    /// <summary>Pay 'value' IP for every building you own (restoration fund).</summary>
    RepairFee,
    /// <summary>Smog: the player who drew the card picks up to 'value' (default 2) heritages of OTHER players and takes them over
    /// with their building level. Only ONE tile per zone. customKey = particle key (e.g. smog). Bots / timeouts pick automatically.</summary>
    StealTiles,
    /// <summary>Typhoon: EVERY other player loses ONE building: a random building (inside a completed zone if the player has one) drops
    /// 'value2' levels (2 = Lv.3 -> Lv.1; a Lv.1 or Lv.2 building simply disappears, no fee). A player with no building pays 'value' IP.
    /// customKey = particle key played on the hit tile. The player who drew the card is spared.</summary>
    TyphoonStrike
}

[Serializable]
public class CardEffect
{
    public CardEffectType type;
    public int value;
    [Tooltip("Second number, used by some effects (e.g. DisasterOthers: max buildings hit per player, 0 = all).")]
    public int value2;
    [Tooltip("Custom effect key, or the particle-effect key for disaster / fog / upgrade effects (see CardVfxManager).")]
    public string customKey;
}

[CreateAssetMenu(menuName = "Board/Event Card", fileName = "Card_")]
public class CardData : ScriptableObject
{
    public CardDeck deck = CardDeck.Chance;
    public string title = "Chance";
    public Sprite cardArtwork;
    public Sprite cardBackArtwork;

    [Tooltip("Optional particle-effect key (see CardVfxManager) played once on the board centre for everyone when this card is resolved.")]
    public string vfxKey = "";

    [Tooltip("Optional dedicated sound effect for this specific card. If empty, CardEventUI will fall back to the effect-type or default SFX.")]
    public AudioClip sfxClip;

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