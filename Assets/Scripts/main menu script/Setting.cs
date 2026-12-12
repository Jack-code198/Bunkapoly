using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using UnityEngine.Audio;

public class Setting : MonoBehaviour
{
    [Header("Sliders (0 - 1)")]
    public Slider sfxSlider;
    public Slider bgmSlider;
    [Tooltip("Optional: assign a scene slider for 3D camera mouse sensitivity.")]
    public Slider sensitivitySlider;

    [Header("0-100 Display Texts (Optional)")]
    public TextMeshProUGUI sfxValueText;
    public TextMeshProUGUI bgmValueText;
    public TextMeshProUGUI sensitivityValueText;

    [Header("Audio Sources")]
    public AudioSource bgmAudioSource;
    public AudioSource[] sfxAudioSources;

    [Header("FPS & Resolution (Optional)")]
    public TMP_Dropdown fpsDropdown;
    public TMP_Dropdown resolutionDropdown;
    public Toggle fullscreenToggle;

    [Header("Camera (Optional)")]
    public Toggle autoCameraToggle;
    public Toggle alwaysFollowMeToggle;

    [Header("Audio Mixer (Cross-Scene)")]
    public AudioMixer audioMixer;
    public string bgmParam = "BgmVolume";
    public string sfxParam = "SfxVolume";

    private const string SFX_KEY = "SFXVolume";
    private const string BGM_KEY = "BGMVolume";
    private const string FPS_KEY = "TargetFPS";
    private const string RES_KEY = "ResolutionIndex";
    private const string FULLSCREEN_KEY = "Fullscreen";
    private const string AUTOCAM_KEY = "AutoCamera";
    private const string ALWAYSFOLLOW_KEY = "AlwaysFollowMe";

    public static bool AutoCamera => PlayerPrefs.GetInt(AUTOCAM_KEY, 1) == 1;
    public static bool AlwaysFollowMe => PlayerPrefs.GetInt(ALWAYSFOLLOW_KEY, 0) == 1;
    private int[] fpsValues = { 30, 60, 120 };
    private Vector2Int[] resolutions =
    {
        new Vector2Int(1920, 1080),
        new Vector2Int(1600, 900),
        new Vector2Int(1280, 720)
    };

    void Start()
    {
        SetupSensitivitySlider();
        InitDropdowns();

        float savedSfx = PlayerPrefs.GetFloat(SFX_KEY, 1f);
        float savedBgm = PlayerPrefs.GetFloat(BGM_KEY, 1f);
        int savedFps = PlayerPrefs.GetInt(FPS_KEY, 1);
        int savedRes = PlayerPrefs.GetInt(RES_KEY, 0);
        bool savedFs = PlayerPrefs.GetInt(FULLSCREEN_KEY, Screen.fullScreen ? 1 : 0) == 1;
        bool savedAutoCam = PlayerPrefs.GetInt(AUTOCAM_KEY, 1) == 1;
        bool savedAlways = PlayerPrefs.GetInt(ALWAYSFOLLOW_KEY, 0) == 1;
        // "Follow camera" (follows whoever is moving) and "Follow yourself" (only ever your own piece) contradict
        // each other: when both were saved on, keep Follow yourself and switch Follow camera off.
        if (savedAutoCam && savedAlways)
        {
            savedAutoCam = false;
            PlayerPrefs.SetInt(AUTOCAM_KEY, 0);
            PlayerPrefs.Save();
        }

        if (sfxSlider != null)
        {
            sfxSlider.minValue = 0f;
            sfxSlider.maxValue = 1f;
            sfxSlider.value = savedSfx;
            sfxSlider.onValueChanged.AddListener(OnSfxVolumeChanged);
        }

        if (bgmSlider != null)
        {
            bgmSlider.minValue = 0f;
            bgmSlider.maxValue = 1f;
            bgmSlider.value = savedBgm;
            bgmSlider.onValueChanged.AddListener(OnBgmVolumeChanged);
        }

        if (fpsDropdown != null)
        {
            fpsDropdown.value = Mathf.Clamp(savedFps, 0, fpsValues.Length - 1);
            fpsDropdown.onValueChanged.AddListener(OnFpsChanged);
        }

        if (resolutionDropdown != null)
        {
            resolutionDropdown.value = Mathf.Clamp(savedRes, 0, resolutions.Length - 1);
            resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);
        }

        if (fullscreenToggle != null)
        {
            fullscreenToggle.isOn = savedFs;
            fullscreenToggle.onValueChanged.AddListener(OnFullscreenChanged);
        }

        if (autoCameraToggle != null)
        {
            autoCameraToggle.isOn = savedAutoCam;
            autoCameraToggle.onValueChanged.AddListener(OnAutoCameraChanged);
        }

        if (alwaysFollowMeToggle != null)
        {
            alwaysFollowMeToggle.isOn = savedAlways;
            alwaysFollowMeToggle.onValueChanged.AddListener(OnAlwaysFollowChanged);
        }

        // Brawl / Training (3D): you are always behind your own character, so the board-camera options mean nothing there
        if (FindAnyObjectByType<BrawlMatchManager>(FindObjectsInactive.Include) != null)
        {
            if (alwaysFollowMeToggle != null) alwaysFollowMeToggle.gameObject.SetActive(false);
            if (autoCameraToggle != null) autoCameraToggle.gameObject.SetActive(false);
        }
        OnSfxVolumeChanged(savedSfx);
        OnBgmVolumeChanged(savedBgm);
        OnFpsChanged(savedFps);
        OnResolutionChanged(savedRes);
        OnFullscreenChanged(savedFs);
    }

    private void InitDropdowns()
    {
        if (fpsDropdown != null)
        {
            fpsDropdown.ClearOptions();
            fpsDropdown.AddOptions(new List<string> { "30", "60", "120" });
        }

        if (resolutionDropdown != null)
        {
            resolutionDropdown.ClearOptions();
            List<string> labels = new List<string>();
            for (int i = 0; i < resolutions.Length; i++)
            {
                labels.Add(resolutions[i].x + " x " + resolutions[i].y);
            }
            resolutionDropdown.AddOptions(labels);
        }
    }

    public void OnSfxVolumeChanged(float value)
    {
        for (int i = 0; i < sfxAudioSources.Length; i++)
        {
            if (sfxAudioSources[i] != null)
                sfxAudioSources[i].volume = value;
        }

        if (sfxValueText != null)
            sfxValueText.text = Mathf.RoundToInt(value * 100f).ToString();

        ApplyMixerVolume(sfxParam, value);
        PlayerPrefs.SetFloat(SFX_KEY, value);
        PlayerPrefs.Save();
    }

    public void OnBgmVolumeChanged(float value)
    {
        if (bgmAudioSource != null)
            bgmAudioSource.volume = value;

        if (bgmValueText != null)
            bgmValueText.text = Mathf.RoundToInt(value * 100f).ToString();

        ApplyMixerVolume(bgmParam, value);
        PlayerPrefs.SetFloat(BGM_KEY, value);
        PlayerPrefs.Save();
    }

    private void SetupSensitivitySlider()
    {
        if (sensitivitySlider == null)
        {
            foreach (Slider s in GetComponentsInChildren<Slider>(true))
            {
                if (s == sfxSlider || s == bgmSlider) continue;
                if (s.name.ToLower().Contains("sens"))
                {
                    sensitivitySlider = s;
                    break;
                }
            }
        }

        if (sensitivitySlider == null) return;

        if (sensitivityValueText == null)
        {
            foreach (TextMeshProUGUI t in sensitivitySlider.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                string lower = t.name.ToLower();
                if (lower.Contains("value") || lower.Contains("total") || t.text.Contains("X") || t.text.Contains("x"))
                {
                    sensitivityValueText = t;
                    break;
                }
            }
        }

        sensitivitySlider.minValue = 0.2f;
        sensitivitySlider.maxValue = 2f;
        sensitivitySlider.wholeNumbers = false;

        float current = Mathf.Clamp(PlayerControl.SensitivityMultiplier, sensitivitySlider.minValue, sensitivitySlider.maxValue);
        sensitivitySlider.SetValueWithoutNotify(current);
        UpdateSensitivityText(current);

        sensitivitySlider.onValueChanged.RemoveAllListeners();
        sensitivitySlider.onValueChanged.AddListener(v =>
        {
            PlayerControl.SensitivityMultiplier = v;
            UpdateSensitivityText(v);
        });
    }

    private void UpdateSensitivityText(float value)
    {
        if (sensitivityValueText != null)
            sensitivityValueText.text = value.ToString("0.0") + "x";
    }

    public void OnFpsChanged(int index)
    {
        QualitySettings.vSyncCount = 0;
        int safeIndex = Mathf.Clamp(index, 0, fpsValues.Length - 1);
        Application.targetFrameRate = fpsValues[safeIndex];

        PlayerPrefs.SetInt(FPS_KEY, safeIndex);
        PlayerPrefs.Save();
    }

    public void OnResolutionChanged(int index)
    {
        int safeIndex = Mathf.Clamp(index, 0, resolutions.Length - 1);
        Vector2Int res = resolutions[safeIndex];
        bool fs = fullscreenToggle != null ? fullscreenToggle.isOn : Screen.fullScreen;

        Screen.SetResolution(res.x, res.y, fs);
        PlayerPrefs.SetInt(RES_KEY, safeIndex);
        PlayerPrefs.Save();
    }

    public void OnFullscreenChanged(bool isFullscreen)
    {
        int safeIndex = resolutionDropdown != null
            ? Mathf.Clamp(resolutionDropdown.value, 0, resolutions.Length - 1)
            : 0;
        Vector2Int res = resolutions[safeIndex];

        Screen.SetResolution(res.x, res.y, isFullscreen);
        PlayerPrefs.SetInt(FULLSCREEN_KEY, isFullscreen ? 1 : 0);
        PlayerPrefs.Save();
    }

    public void OnAutoCameraChanged(bool isOn)
    {
        PlayerPrefs.SetInt(AUTOCAM_KEY, isOn ? 1 : 0);
        // only one of the two camera modes can be on
        if (isOn)
        {
            PlayerPrefs.SetInt(ALWAYSFOLLOW_KEY, 0);
            if (alwaysFollowMeToggle != null && alwaysFollowMeToggle.isOn) alwaysFollowMeToggle.SetIsOnWithoutNotify(false);
        }
        PlayerPrefs.Save();
    }

    public void OnAlwaysFollowChanged(bool isOn)
    {
        PlayerPrefs.SetInt(ALWAYSFOLLOW_KEY, isOn ? 1 : 0);
        if (isOn)
        {
            PlayerPrefs.SetInt(AUTOCAM_KEY, 0);
            if (autoCameraToggle != null && autoCameraToggle.isOn) autoCameraToggle.SetIsOnWithoutNotify(false);
        }
        PlayerPrefs.Save();
    }

    private void ApplyMixerVolume(string param, float linear01)
    {
        if (audioMixer == null || string.IsNullOrEmpty(param)) return;
        float clamped = Mathf.Clamp(linear01, 0.0001f, 1f);
        float dB = Mathf.Log10(clamped) * 20f; // 1 -> 0dB, 0.5 -> ~-6dB, 0.0001 -> -80dB
        audioMixer.SetFloat(param, dB);
    }
}