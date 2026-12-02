using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class Setting : MonoBehaviour
{
    [Header("Sliders (Min 0, Max 1)")]
    public Slider sfxSlider;
    public Slider bgmSlider;

    [Header("0-100 Display Texts")]
    public TextMeshProUGUI sfxValueText;
    public TextMeshProUGUI bgmValueText;

    [Header("Audio Sources")]
    public AudioSource sfxAudioSource;
    public AudioSource bgmAudioSource;

    private const string SFX_PREF_KEY = "SFXVolume";
    private const string BGM_PREF_KEY = "BGMVolume";

    void Start()
    {
        float savedSfx = PlayerPrefs.GetFloat(SFX_PREF_KEY, 1f);
        float savedBgm = PlayerPrefs.GetFloat(BGM_PREF_KEY, 1f);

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

        OnSfxVolumeChanged(savedSfx);
        OnBgmVolumeChanged(savedBgm);
    }

    public void OnSfxVolumeChanged(float value)
    {
        if (sfxAudioSource != null)
            sfxAudioSource.volume = value;

        if (sfxValueText != null)
            sfxValueText.text = Mathf.RoundToInt(value * 100f).ToString();

        PlayerPrefs.SetFloat(SFX_PREF_KEY, value);
    }

    public void OnBgmVolumeChanged(float value)
    {
        if (bgmAudioSource != null)
            bgmAudioSource.volume = value;

        if (bgmValueText != null)
            bgmValueText.text = Mathf.RoundToInt(value * 100f).ToString();

        PlayerPrefs.SetFloat(BGM_PREF_KEY, value);
    }
}
