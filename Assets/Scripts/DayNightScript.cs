using UnityEngine;

public class DayNightCycle : MonoBehaviour
{
    [Header("Time Setting")]
    [Tooltip("full day duration in seconds")]
    public float dayDurationInSeconds = 120f;

    [Header("Sunlight Setting")]
    public Light directionalLight;
    public float maxIntensity = 2f;

    [Header("Night Light Setting")]
    [Tooltip("when the sun's elevation is below this value, it is considered night (0 is the horizon, recommend setting to around 0.1 to turn on lights early)")]
    public float nightThreshold = 0.1f;

    private Light[] nightLights;
    private bool isNight = false;

    void Start()
    {
        if (directionalLight == null)
        {
            directionalLight = GetComponent<Light>();
        }

        // automatically find all night lights in the scene with the "NightLight" tag
        GameObject[] lightObjects = GameObject.FindGameObjectsWithTag("NightLight");
        nightLights = new Light[lightObjects.Length];
        for (int i = 0; i < lightObjects.Length; i++)
        {
            nightLights[i] = lightObjects[i].GetComponent<Light>();
        }

        // automatically initialize the night light states based on the current sun position when the game starts
        float initialDot = Vector3.Dot(transform.forward, Vector3.down);
        SetNightLights(initialDot < nightThreshold);
    }

    void Update()
    {
        float rotationSpeed = 360f / dayDurationInSeconds;
        transform.Rotate(Vector3.right * rotationSpeed * Time.deltaTime);

        UpdateLightAndDayNight();
    }

    void UpdateLightAndDayNight()
    {
        if (directionalLight == null) return;

        // calculate the dot product between the sun's forward direction and the downward direction to determine its elevation
        float dot = Vector3.Dot(transform.forward, Vector3.down);
        directionalLight.intensity = Mathf.Clamp01(dot) * maxIntensity;

        // determine if it should be night (only change light states when the condition changes)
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
