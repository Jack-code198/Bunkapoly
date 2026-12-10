using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The list of characters a player can pick (and the colours). ONE asset, saved as  Assets/Resources/CharacterLibrary.asset
/// (menu: Bunkapoly > Create Character Library). Both the selection scene and the match scene read it.
/// </summary>
[CreateAssetMenu(fileName = "CharacterLibrary", menuName = "Bunkapoly/Character Library")]
public class CharacterLibrary : ScriptableObject
{
    public enum Gender { Male = 0, Female = 1 }

    [Serializable]
    public class Entry
    {
        [Tooltip("Shown under the preview, e.g. Male 1")]
        public string displayName = "Character";
        public Gender gender = Gender.Male;
        [Tooltip("The character as a PREFAB (drag the character from the Hierarchy into the Project window to make one). It needs its Animator + Animator Controller (walk / blink) already set.")]
        public GameObject prefab;
        [Tooltip("The Idle animation played on the selection screen (the clip inside Idle2.fbx). The model's Rig must be Humanoid. Empty = the idle of the prefab's own Animator Controller.")]
        public AnimationClip idleClip;
        [Tooltip("Animator Controller used for this character in the 3D modes (brawl / training): walk, run, attacks, crouch, KO + this character's own blink. Empty = the BrawlPlayer's Brawl Controller. Filled by Bunkapoly > Setup Combat Animations.")]
        public RuntimeAnimatorController controller3D;
    }

    [Tooltip("Index = the number stored for the player (Male1, Male2, Female1, Female2 ...). Do not reorder after playing, it is just a list position.")]
    public List<Entry> characters = new List<Entry>();

    [Tooltip("Colours a player can pick. Leave EMPTY to use the built-in 14 colours (none too dark or too white).")]
    public Color[] colors = new Color[0];

    /// <summary>Default colours: the first four are the old seat colours (red, blue, green, yellow).</summary>
    public static readonly Color[] DefaultPalette =
    {
        new Color(0.85f, 0.12f, 0.12f, 1f), // red
        new Color(0.10f, 0.40f, 0.90f, 1f), // blue
        new Color(0.10f, 0.65f, 0.25f, 1f), // green
        new Color(0.98f, 0.78f, 0.05f, 1f), // yellow
        new Color(0.95f, 0.45f, 0.05f, 1f), // orange
        new Color(0.55f, 0.15f, 0.80f, 1f), // purple
        new Color(0.00f, 0.60f, 0.58f, 1f), // teal
        new Color(0.90f, 0.15f, 0.55f, 1f), // hot pink
        new Color(0.60f, 0.08f, 0.18f, 1f), // crimson
        new Color(0.20f, 0.20f, 0.75f, 1f), // royal blue
        new Color(0.35f, 0.55f, 0.10f, 1f), // olive green
        new Color(0.55f, 0.32f, 0.12f, 1f), // brown
        new Color(0.00f, 0.65f, 0.85f, 1f), // cyan
        new Color(0.75f, 0.10f, 0.75f, 1f), // magenta
    };

    private static CharacterLibrary cached;
    private static bool triedLoad;

    public static CharacterLibrary Load()
    {
        if (cached == null && (!triedLoad || Application.isEditor))
        {
            triedLoad = true;
            cached = Resources.Load<CharacterLibrary>("CharacterLibrary");
        }
        return cached;
    }

    public static int Count { get { CharacterLibrary l = Load(); return l != null && l.characters != null ? l.characters.Count : 0; } }

    public static Color[] Palette
    {
        get
        {
            CharacterLibrary l = Load();
            return l != null && l.colors != null && l.colors.Length >= 4 ? l.colors : DefaultPalette;
        }
    }

    public static int PaletteLength => Palette.Length;

    public static Color ColorAt(int index)
    {
        Color[] p = Palette;
        if (p.Length == 0) return Color.white;
        return p[Mathf.Clamp(index, 0, p.Length - 1)];
    }
}