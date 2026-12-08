using UnityEngine;

/// <summary>
/// Weather that comes and goes by itself during the day: rain, thunderstorm, snow, clear sky.
/// Separate from DayNightCycle (that script is NOT changed): it only READS the day length / speed from it.
/// Add this component to any object in the game scene (for example the same object as DayNightCycle).
/// </summary>
public class WeatherCycle : MonoBehaviour
{
    [Header("Day length (read from DayNightCycle when there is one)")]
    public DayNightCycle dayNight;
    [Tooltip("Only used when there is no DayNightCycle in the scene")]
    public float fallbackDayDurationInSeconds = 300f;

    [Header("Weather Cycle")]
    public bool enableWeatherCycle = true;
    [Tooltip("The day is cut into this many parts. At the start of each part the game rolls: weather or clear sky.")]
    [Range(1, 12)] public int weatherSlotsPerDay = 4;
    [Tooltip("Chance that a part of the day gets weather (0 = never, 1 = always)")]
    [Range(0f, 1f)] public float weatherChance = 0.5f;
    [Tooltip("How likely each kind is, compared to the others. 0 = never.")]
    [Min(0f)] public float rainWeight = 3f;
    [Min(0f)] public float thunderWeight = 1f;
    [Min(0f)] public float snowWeight = 2f;
    [Tooltip("How much of its part of the day the weather lasts (0.8 = 80%, the rest is clear sky)")]
    [Range(0.2f, 1f)] public float weatherLengthOfSlot = 0.8f;
    [Tooltip("A weather never lasts less than this many real seconds (snow needs time to pile up)")]
    public float minWeatherSeconds = 25f;
    [Range(0.3f, 2f)] public float weatherIntensity = 1f;
    [Tooltip("Weather only starts after this many seconds of the game (not during loading / the first dice)")]
    public float firstWeatherAfterSeconds = 20f;

    private float cycleTime, nextSlotAt, startedAt;

    private float DayLength() { return dayNight != null ? dayNight.dayDurationInSeconds : fallbackDayDurationInSeconds; }
    private float Speed() { return dayNight != null ? Mathf.Max(0.05f, dayNight.timeSpeedMultiplier) : 1f; }
    private float SlotLength() { return Mathf.Max(1f, DayLength() / Mathf.Max(1, weatherSlotsPerDay)); }

    private void Start()
    {
        if (dayNight == null) dayNight = FindFirstObjectByType<DayNightCycle>();
        startedAt = Time.time;
        nextSlotAt = SlotLength();
    }

    [Header("Multiplayer")]
    [Tooltip("Seconds between two 'same time of day' updates the host sends to the other players.")]
    public float daySyncInterval = 4f;
    private float nextDaySync;

    private void Update()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        bool online = gs != null && gs.IsSpawned;
        if (online && gs.IsServer && dayNight != null && Time.time >= nextDaySync)
        {
            nextDaySync = Time.time + Mathf.Max(0.5f, daySyncInterval);
            gs.ServerSyncDay(dayNight.transform.rotation);   // guests copy the host's time of day
        }
        if (online && !gs.IsServer) return;                  // guests do not roll the weather, they get it from the host

        if (!enableWeatherCycle) return;
        cycleTime += Time.deltaTime * (dayNight != null ? dayNight.timeSpeedMultiplier : 1f);
        if (cycleTime < nextSlotAt) return;
        nextSlotAt += SlotLength();

        if (Time.time - startedAt < firstWeatherAfterSeconds) return;
        if (WeatherFx.IsActive) return;                       // a card weather is already running
        if (Random.value > weatherChance) return;             // clear sky this time
        StartRandomWeather();
    }

    [ContextMenu("Test: start a random weather now")]
    public void StartRandomWeather()
    {
        float total = rainWeight + thunderWeight + snowWeight;
        if (total <= 0f) return;
        float r = Random.value * total;
        WeatherKind kind; float dark;
        if (r < rainWeight) { kind = WeatherKind.Rain; dark = 0.4f; }
        else if (r < rainWeight + thunderWeight) { kind = WeatherKind.Thunderstorm; dark = 0.55f; }
        else { kind = WeatherKind.Snow; dark = 0.3f; }

        float realSlot = SlotLength() / Speed();
        float seconds = Mathf.Max(minWeatherSeconds, realSlot * weatherLengthOfSlot);

        CardVfxManager cvm = FindFirstObjectByType<CardVfxManager>();
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && gs.IsSpawned && gs.IsServer) gs.ServerBroadcastWeather((int)kind, seconds, weatherIntensity, dark);   // everybody gets it
        else WeatherFx.Play(kind, seconds, weatherIntensity, dark, true, cvm != null ? cvm.thunderClip : null);
        Debug.Log("[WeatherCycle] " + kind + " for " + seconds.ToString("0") + " s.");
    }
}