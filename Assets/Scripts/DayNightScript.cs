using UnityEngine;

public class DayNightCycle : MonoBehaviour
{
    [Header("Time Setting")]
    [Tooltip("Full day duration in seconds (larger = slower cycle)")]
    public float dayDurationInSeconds = 300f;

    [Tooltip("Speed multiplier: 1 = normal, 0.5 = half speed, 0.25 = quarter speed")]
    [Min(0f)]
    public float timeSpeedMultiplier = 1f;

    [Header("Sunlight Setting")]
    public Light directionalLight;
    public float maxIntensity = 2f;

    [Header("Night Light Setting")]
    [Tooltip("When the sun's elevation is below this value, it is considered night (0 is the horizon, recommend around 0.1 to turn on lights early)")]
    public float nightThreshold = 0.1f;

    [Header("Smooth transitions (no flashing)")]
    [Tooltip("How wide the dusk / dawn band is (in sun elevation). The night lights fade in / out across it instead of switching on in one frame.")]
    [Range(0.01f, 0.4f)] public float nightFadeBand = 0.12f;
    [Tooltip("Below this sun elevation the sun's shadows fade out (very low sun = very long shadows that flicker).")]
    [Range(0f, 0.5f)] public float shadowFadeBelow = 0.18f;
    [Tooltip("Guests: how fast the sun moves to the host's time when the host sends it (instead of jumping).")]
    public float syncSmoothing = 2f;

    private Light[] nightLights;
    private float[] nightBaseIntensity;
    private float baseShadowStrength = 1f;
    private bool isNight = false;
    private bool hasSyncTarget;
    private Quaternion syncTarget;

    void Start()
    {
        if (directionalLight == null)
        {
            directionalLight = GetComponent<Light>();
        }
        if (directionalLight != null) baseShadowStrength = directionalLight.shadowStrength;

        GameObject[] lightObjects = GameObject.FindGameObjectsWithTag("NightLight");
        nightLights = new Light[lightObjects.Length];
        nightBaseIntensity = new float[lightObjects.Length];
        for (int i = 0; i < lightObjects.Length; i++)
        {
            nightLights[i] = lightObjects[i].GetComponent<Light>();
            nightBaseIntensity[i] = nightLights[i] != null ? nightLights[i].intensity : 0f;
        }

        UpdateLightAndDayNight();
    }

    void Update()
    {
        if (dayDurationInSeconds <= 0.01f) return;

        float rotationSpeed = (360f / dayDurationInSeconds) * timeSpeedMultiplier;
        transform.Rotate(Vector3.right * rotationSpeed * Time.deltaTime);

        // guests: glide to the host's sun instead of snapping (a jump makes the light / shadows flash)
        if (hasSyncTarget)
        {
            syncTarget = syncTarget * Quaternion.AngleAxis(rotationSpeed * Time.deltaTime, Vector3.right);   // the host's sun keeps moving too
            transform.rotation = Quaternion.Slerp(transform.rotation, syncTarget, 1f - Mathf.Exp(-syncSmoothing * Time.deltaTime));
            if (Quaternion.Angle(transform.rotation, syncTarget) < 0.05f) hasSyncTarget = false;
        }

        UpdateLightAndDayNight();
    }

    /// <summary>Host's time of day arrived (guests). Big differences (just joined) jump, small ones glide.</summary>
    public void SyncTo(Quaternion hostSun)
    {
        if (Quaternion.Angle(transform.rotation, hostSun) > 30f) { transform.rotation = hostSun; hasSyncTarget = false; UpdateLightAndDayNight(); return; }
        syncTarget = hostSun;
        hasSyncTarget = true;
    }

    void UpdateLightAndDayNight()
    {
        if (directionalLight == null) return;

        float dot = Vector3.Dot(transform.forward, Vector3.down);
        float intensity = Mathf.Clamp01(dot) * maxIntensity;
        directionalLight.intensity = intensity;
        // low sun: fade the shadows out (the sun stays enabled - the sky reads it, switching it off would make the sky jump)
        directionalLight.shadowStrength = baseShadowStrength * Mathf.Clamp01(shadowFadeBelow > 0f ? dot / shadowFadeBelow : 1f);

        // night lights: 0 at day .. 1 at night, faded across the dusk / dawn band
        float half = nightFadeBand * 0.5f;
        float night = Mathf.Clamp01(Mathf.InverseLerp(nightThreshold + half, nightThreshold - half, dot));
        night = night * night * (3f - 2f * night);   // smooth step
        isNight = night > 0.5f;
        SetNightLights(night);
    }

    void SetNightLights(float amount)
    {
        if (nightLights == null) return;
        for (int i = 0; i < nightLights.Length; i++)
        {
            Light l = nightLights[i];
            if (l == null) continue;
            bool on = amount > 0.001f;
            if (l.enabled != on) l.enabled = on;
            if (on) l.intensity = nightBaseIntensity[i] * amount;
        }
    }

    /// <summary>True while it is night (night lights more than half on).</summary>
    public bool IsNight => isNight;
}
