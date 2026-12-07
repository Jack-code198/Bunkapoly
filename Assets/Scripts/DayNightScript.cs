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
    public float minIntensity = 0.3f;

    [Header("Night Light Setting")]
    [Tooltip("When the sun's elevation is below this value, it is considered night (0 is the horizon, recommend around 0.1 to turn on lights early)")]
    public float nightThreshold = 0.1f;

    private Light[] nightLights;
    private bool isNight = false;

    void Start()
    {
        if (directionalLight == null)
        {
            directionalLight = GetComponent<Light>();
        }

        GameObject[] lightObjects = GameObject.FindGameObjectsWithTag("NightLight");
        nightLights = new Light[lightObjects.Length];
        for (int i = 0; i < lightObjects.Length; i++)
        {
            nightLights[i] = lightObjects[i].GetComponent<Light>();
        }

        float initialDot = Vector3.Dot(transform.forward, Vector3.down);
        SetNightLights(initialDot < nightThreshold);
    }

    void Update()
    {
        if (dayDurationInSeconds <= 0.01f) return;

        float rotationSpeed = (360f / dayDurationInSeconds) * timeSpeedMultiplier;
        transform.Rotate(Vector3.right * rotationSpeed * Time.deltaTime);

        UpdateLightAndDayNight();
    }

    void UpdateLightAndDayNight()
    {
        if (directionalLight == null) return;

        float dot = Vector3.Dot(transform.forward, Vector3.down);   // ← 加回这行
        float t = Mathf.Clamp01(dot);
        directionalLight.intensity = (dot < nightThreshold) ? 0f : Mathf.Lerp(minIntensity, maxIntensity, t);

        bool shouldBeNight = dot < nightThreshold;
        if (shouldBeNight != isNight)
        {
            SetNightLights(shouldBeNight);
        }
    }

    void SetNightLights(bool turnOn)
    {
        isNight = turnOn;
        foreach (Light light in nightLights)
        {
            if (light != null)
            {
                light.enabled = turnOn;
            }
        }
    }
}