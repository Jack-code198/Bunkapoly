using UnityEngine;

public class SceneVolumeApplier : MonoBehaviour
{
    public const string SFX_PREF_KEY = "SFXVolume";
    public const string BGM_PREF_KEY = "BGMVolume";

    public AudioSource[] sfxSources;
    public AudioSource[] bgmSources;

    void Start()
    {
        ApplySavedVolumes();
    }

    void OnEnable() { ApplySavedVolumes(); }

    public void ApplySavedVolumes()
    {
        float sfxVol = PlayerPrefs.GetFloat(SFX_PREF_KEY, 1f);
        float bgmVol = PlayerPrefs.GetFloat(BGM_PREF_KEY, 1f);

        if (sfxSources != null)
        {
            foreach (var src in sfxSources)
            {
                if (src != null) src.volume = sfxVol;
            }
        }

        if (bgmSources != null)
        {
            foreach (var src in bgmSources)
            {
                if (src != null) src.volume = bgmVol;
            }
        }
    }
}