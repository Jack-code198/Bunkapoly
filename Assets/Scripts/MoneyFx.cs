using UnityEngine;
using UnityEngine.Audio;

public class MoneyFx : MonoBehaviour
{
    public static MoneyFx Instance;

    [Header("Prefabs")]
    public ParticleSystem coinPrefab;
    public ParticleSystem bloodPrefab;

    [Header("Sound")]
    public AudioMixerGroup sfxGroup;
    public AudioClip[] coinClips;      
    public AudioClip[] bloodClips;     
    [Range(0f, 1f)] public float coinVolume = 0.8f;
    [Range(0f, 1f)] public float bloodVolume = 0.7f;
    [Range(0f, 1f)] public float spatialBlend = 0.3f;
    public float maxDistance = 200f;

    void Awake() { Instance = this; }

    public void CoinBurst(Vector3 pos, int amount)
    {
        if (coinPrefab != null)
        {
            int count = Mathf.Clamp(amount / 20, 5, 40);
            var ps = Instantiate(coinPrefab, pos + Vector3.up * 0.5f, coinPrefab.transform.rotation);
            ps.Play();
            ps.Emit(count);
            Destroy(ps.gameObject, 5f);
        }

        // Play coin sound effects with different volumes and delays based on the amount
        PlaySfx(coinClips, pos, coinVolume, 0f);
        if (amount >= 100) PlaySfx(coinClips, pos, coinVolume * 0.7f, 0.12f);
        if (amount >= 300) PlaySfx(coinClips, pos, coinVolume * 0.5f, 0.25f);
    }

    public void HitBlood(Vector3 pos, Vector3 dir)
    {
        if (bloodPrefab != null)
        {
            if (dir.sqrMagnitude < 0.001f) dir = Vector3.up;
            var ps = Instantiate(bloodPrefab, pos, Quaternion.LookRotation(dir));
            ps.Play();
            Destroy(ps.gameObject, 3f);
        }
        PlaySfx(bloodClips, pos, bloodVolume, 0f);
    }

    void PlaySfx(AudioClip[] clips, Vector3 pos, float vol, float delay)
    {
        if (clips == null || clips.Length == 0) return;
        AudioClip clip = clips[Random.Range(0, clips.Length)];
        if (clip == null) return;

        var go = new GameObject("SfxOneShot");
        go.transform.position = pos;
        var src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.outputAudioMixerGroup = sfxGroup;
        src.spatialBlend = spatialBlend;
        src.maxDistance = maxDistance;
        src.rolloffMode = AudioRolloffMode.Linear;
        src.pitch = Random.Range(0.92f, 1.08f);  // slight pitch variation for more natural sound 
        // sound volume is affected by the SFXVolume setting in PlayerPrefs
        src.volume = sfxGroup != null ? vol : vol * PlayerPrefs.GetFloat("SFXVolume", 1f);
        src.PlayDelayed(delay);
        Destroy(go, delay + clip.length / src.pitch + 0.2f);
    }
}