using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Particle-effect hook for card events. Put ONE of these in the game scene (empty GameObject "CardVfxManager").
/// Each entry maps a KEY (the text you type in CardData.vfxKey / CardEffect.customKey, e.g. "fire", "smog", "spring")
/// to a Particle System prefab. Nothing breaks if an entry or prefab is missing - the effect is just skipped.
/// </summary>
public class CardVfxManager : MonoBehaviour
{
    public enum Where
    {
        [Tooltip("Spawned at the centre of the board (average of all tiles, or 'Board Center' if assigned).")]
        BoardCenter,
        [Tooltip("Spawned on the tile the effect is aimed at (e.g. each burning building). Falls back to BoardCenter.")]
        Tile,
        [Tooltip("Spawned in front of the main camera (screen-wide effects such as smog / petals / snow).")]
        Camera
    }

    [Serializable]
    public class Entry
    {
        [Tooltip("Key typed on the card, e.g. fire, smog, spring, flood, quake, rain, snow, sandstorm, fireworks")]
        public string key;
        public ParticleSystem prefab;
        public Where where = Where.BoardCenter;
        [Tooltip("Destroy the spawned effect after this many seconds.")]
        public float lifetime = 6f;
        [Tooltip("Offset from the spawn point (world units).")]
        public Vector3 offset = Vector3.zero;
        [Tooltip("Only for 'Camera': distance in front of the camera.")]
        public float cameraDistance = 10f;
        public float scale = 1f;

        [Header("Screen shake (optional - works even with NO prefab)")]
        [Tooltip("0 = no shake. 1 = normal rumble, 2 = very strong. Used for earthquake / tsunami / typhoon.")]
        public float shakeStrength = 0f;
        [Tooltip("Seconds the screen shakes.")]
        public float shakeSeconds = 3f;
        [Tooltip("0 = fast rumble (earthquake). 2 - 4 = slow, unsteady sway side to side (typhoon).")]
        public float shakeFrequency = 0f;

        [Header("Board flood (tsunami): real water sweeping over the whole board - works with NO prefab")]
        [Tooltip("0 = off. Seconds the whole flood lasts (wave comes in, floods, drains away). Try 9.")]
        public float floodSeconds = 0f;
        [Tooltip("Water depth as a share of the board width. 0.03 = shallow, 0.045 = covers small buildings, 0.07 = deep.")]
        public float floodDepth = 0.045f;
        [Tooltip("Raise (+) or lower (-) the water in world units if it floats too high / sinks into the board.")]
        public float floodHeightOffset = 0f;
        public Color floodColor = new Color(0.12f, 0.5f, 0.8f, 0.85f);
        [Tooltip("How far the water reaches: 1 = only the board, 3 = the board and the land around it, 5 = very far.")]
        public float floodAreaScale = 3f;
        [Tooltip("Number of splash Particle Systems spread along the wave front (the entry's Prefab is used for them). 0 = none.")]
        public int splashCount = 14;

        [Header("Typhoon storm: rain, wind streaks, flying petals, dark clouds, lightning - works with NO prefab")]
        [Tooltip("0 = off. Seconds the storm lasts. Try 9.")]
        public float stormSeconds = 0f;
        [Tooltip("How heavy the storm is. 1 = normal, 2 = very heavy, 0.5 = light.")]
        public float stormIntensity = 1f;
        [Tooltip("How much the daylight is dimmed during the storm (0 = not at all, 1 = very dark).")]
        [Range(0f, 1f)] public float stormDarkness = 0.55f;
        [Tooltip("Lightning flashes now and then.")]
        public bool stormLightning = true;

        [Header("Weather: Rain / Thunderstorm / Snow - works with NO prefab")]
        [Tooltip("None = off. Rain = drizzle with drops dripping off buildings. Thunderstorm = heavy rain + lightning + thunder. Snow = snowfall and snow piling up on the roofs.")]
        public WeatherKind weather = WeatherKind.None;
        [Tooltip("How long the weather lasts (seconds). Try 12.")]
        public float weatherSeconds = 12f;
        [Tooltip("1 = normal, 2 = very heavy, 0.5 = light.")]
        public float weatherIntensity = 1f;
        [Tooltip("How much the daylight is dimmed (0 = not at all).")]
        [Range(0f, 1f)] public float weatherDarkness = 0.4f;
        [Tooltip("Rain: drops dripping off every building. Snow: snow piling up on the roofs.")]
        public bool weatherBuildingEffects = true;
    }

    public static CardVfxManager Instance { get; private set; }

    [Tooltip("Optional. If empty, the centre is calculated from all tiles.")]
    public Transform boardCenter;

    [Header("Tsunami water")]
    [Tooltip("Optional: a Material that uses the shader 'Bunkapoly/FloodWater' (Create > Material, pick the shader). Putting it here also makes sure the shader is included in builds.")]
    public Material floodWaterMaterial;
    [Tooltip("Material using the shader Bunkapoly/SnowOverlay: set how much snow, how thick, how patchy.")]
    public Material snowMaterial;

    [Header("Weather sound")]
    [Tooltip("Optional: a thunder sound played after each lightning flash of a Thunderstorm.")]
    public AudioClip thunderClip;
    [Tooltip("Looping ambience while it rains (needs a clip that loops seamlessly).")]
    public AudioClip rainLoop;
    [Tooltip("Looping ambience for a Thunderstorm. Empty = uses Rain Loop.")]
    public AudioClip thunderstormLoop;
    [Tooltip("Looping wind for snow. Empty = silent snow.")]
    public AudioClip snowLoop;
    [Range(0f, 1f)] public float weatherVolume = 0.6f;
    public List<Entry> entries = new List<Entry>();

    private readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    private void Awake()
    {
        Instance = this;
        Rebuild();
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void OnValidate() { Rebuild(); }

    private void Rebuild()
    {
        map.Clear();
        foreach (var e in entries)
            if (e != null && !string.IsNullOrWhiteSpace(e.key)) map[e.key.Trim()] = e;
    }

    /// <summary>Plays the effect for 'key'. tileIndex = board index or -1.</summary>
    public static void Play(string key, int tileIndex, int seat)
    {
        if (string.IsNullOrWhiteSpace(key) || Instance == null) return;
        Instance.PlayInternal(key.Trim(), tileIndex);
    }

    private void PlayInternal(string key, int tileIndex)
    {
        if (!map.TryGetValue(key, out Entry e))
        {
            Debug.Log($"[CardVfx] No entry for key '{key}'.");
            return;
        }

        // Tsunami / typhoon: everybody's camera goes to the wide main view so the whole board can be seen.
        if ((e.floodSeconds > 0f || e.stormSeconds > 0f) && DiceManager.Instance != null)
            DiceManager.Instance.ForceMainCamera();

        if (e.shakeStrength > 0f && e.shakeSeconds > 0f)
        {
            ScreenShake.Play(e.shakeStrength, e.shakeSeconds, e.shakeFrequency);
            Debug.Log($"[CardVfx] '{key}' shakes the screen (strength {e.shakeStrength}, {e.shakeSeconds}s).");
        }

        if (e.weather != WeatherKind.None)
        {
            WeatherFx.Play(e.weather, e.weatherSeconds, e.weatherIntensity, e.weatherDarkness, e.weatherBuildingEffects, thunderClip);
            Debug.Log($"[CardVfx] '{key}' starts weather {e.weather} ({e.weatherSeconds}s).");
        }

        if (e.stormSeconds > 0f)
        {
            TyphoonStorm.Play(e.stormSeconds, e.stormIntensity, e.stormDarkness, e.stormLightning);
            Debug.Log($"[CardVfx] '{key}' starts a typhoon storm ({e.stormSeconds}s, intensity {e.stormIntensity}).");
        }

        if (e.floodSeconds > 0f)
        {
            BoardFlood.Play(e.floodSeconds, e.floodDepth, e.floodHeightOffset, e.floodColor, e.floodAreaScale, e.prefab, e.splashCount, e.scale, floodWaterMaterial);
            Debug.Log($"[CardVfx] '{key}' floods the board ({e.floodSeconds}s, depth {e.floodDepth}).");
        }

        if (e.floodSeconds > 0f) return;   // with a flood the prefab is the SPLASH along the wave front (handled by BoardFlood)

        if (e.prefab == null)
        {
            if (e.shakeStrength <= 0f && e.floodSeconds <= 0f && e.stormSeconds <= 0f && e.weather == WeatherKind.None) Debug.Log($"[CardVfx] No particle prefab set for key '{key}'.");
            return;
        }

        Vector3 pos;
        Where w = e.where;
        if (w == Where.Tile && !TryTilePos(tileIndex, out pos)) { w = Where.BoardCenter; }

        switch (w)
        {
            case Where.Camera:
                Camera cam = Camera.main;
                pos = cam != null ? cam.transform.position + cam.transform.forward * e.cameraDistance : BoardCentre();
                break;
            case Where.Tile:
                TryTilePos(tileIndex, out pos);
                break;
            default:
                pos = BoardCentre();
                break;
        }

        Debug.Log($"[CardVfx] '{key}' on board tile {tileIndex} at {pos + e.offset} (where={w})");
        ParticleSystem ps = Instantiate(e.prefab, pos + e.offset, e.prefab.transform.rotation);
        if (!Mathf.Approximately(e.scale, 1f)) ps.transform.localScale *= e.scale;
        if (w == Where.Camera && Camera.main != null) ps.transform.SetParent(Camera.main.transform, true);
        if (w == Where.Camera)
        {
            // Screen-wide effects (smog ...): always draw BEHIND the UI (timer, HUD) and never get clipped to a small on-screen size.
            foreach (ParticleSystemRenderer r in ps.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                r.sortingOrder = Mathf.Min(r.sortingOrder, -1000);
                r.maxParticleSize = Mathf.Max(r.maxParticleSize, 10f);
                r.minParticleSize = 0f;
            }
        }
        ps.Play(true);
        Destroy(ps.gameObject, Mathf.Max(0.5f, e.lifetime));
    }

    private bool TryTilePos(int boardIndex, out Vector3 pos)
    {
        pos = Vector3.zero;
        if (boardIndex < 0 || NetworkGameState.Instance == null) return false;
        TileData td = NetworkGameState.Instance.TileAt(boardIndex);
        if (td == null) return false;
        // The fire burns where the BUILDING stands (same spot TileData spawns the building), not on the tile itself.
        Transform anchor = td.buildingAnchor;
        Vector3 basePos = anchor != null ? anchor.position : td.transform.TransformPoint(td.tileImageTopLocalOffset);
        pos = basePos + td.buildingPositionOffset;
        return true;
    }

    private Vector3 BoardCentre()
    {
        if (boardCenter != null) return boardCenter.position;
        TileData[] tiles = FindObjectsByType<TileData>(FindObjectsSortMode.None);
        if (tiles == null || tiles.Length == 0) return Vector3.zero;
        Vector3 sum = Vector3.zero;
        foreach (var t in tiles) sum += t.transform.position;
        return sum / tiles.Length;
    }
}