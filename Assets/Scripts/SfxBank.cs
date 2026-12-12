using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Every sound effect of the 3D modes (brawl / training) in ONE asset: Assets/Resources/SfxBank.asset.
/// Swap or add clips there in the Inspector (several clips in one slot = a random one each time).
/// Start / Max Length cut a piece out of a longer file (e.g. a 25 s snow crunch recording).
/// The SFX volume of the pause menu (PlayerPrefs "SFXVolume") is applied to all of them.
/// </summary>
[CreateAssetMenu(fileName = "SfxBank", menuName = "Bunkapoly/Sfx Bank")]
public class SfxBank : ScriptableObject
{
    [System.Serializable]
    public class Sound
    {
        public AudioClip[] clips = new AudioClip[0];
        [Tooltip("Above 1 = louder than the file: extra copies are layered on top (2 = two copies, 3 = three).")]
        [Range(0f, 3f)] public float volume = 1f;
        [Tooltip("Seconds into the file where the sound starts.")]
        public float start = 0f;
        [Tooltip("Stop after this many seconds (0 = play to the end).")]
        public float maxLength = 0f;
        [Tooltip("ON: start at a random point of the file (long loops such as snow crunching).")]
        public bool randomStart = false;
        [Tooltip("Random pitch change so repeated hits don't sound identical.")]
        [Range(0f, 0.3f)] public float pitchJitter = 0.06f;
        [System.NonSerialized] public float lastPlayed = -10f;
    }

    [Header("Fighting")]
    public Sound punchWhoosh = new Sound();
    public Sound punchHit = new Sound();
    public Sound heavyHit = new Sound();
    [Tooltip("Kicks swinging through the air. Empty = Punch Whoosh.")]
    public Sound kickWhoosh = new Sound();
    [Tooltip("A kick landing. Empty = Punch Hit / Heavy Hit.")]
    public Sound kickHit = new Sound();
    [Tooltip("The flying knee swinging. Empty = Punch Whoosh.")]
    public Sound kneeWhoosh = new Sound();
    [Tooltip("The flying knee landing (louder than a punch). Empty = Heavy Hit.")]
    public Sound kneeHit = new Sound();
    public Sound bodyFall = new Sound();
    public Sound maleHurt = new Sound();
    public Sound femaleHurt = new Sound();
    public Sound maleDeath = new Sound();
    public Sound femaleDeath = new Sound();
    public Sound bagHit = new Sound();

    [Header("Snow")]
    public Sound throwWhoosh = new Sound();
    public Sound snowballHit = new Sound();
    public Sound snowballImpact = new Sound();
    public Sound snowCrunch = new Sound();
    public Sound snowReady = new Sound();
    public Sound noAmmo = new Sound();
    public Sound pileRefill = new Sound();

    [Header("Moving")]
    public Sound footstep = new Sound();
    public Sound jump = new Sound();
    public Sound land = new Sound();
    public Sound crouch = new Sound();

    [Header("Match / UI")]
    [Tooltip("The file holds the whole 3-2-1-GO (beeps 1 s apart); it is timed so the last beep is the start of the fight.")]
    public Sound countdown = new Sound();
    public Sound fightBell = new Sound();
    public Sound knockOut = new Sound();
    public Sound victory = new Sound();
    public Sound defeat = new Sound();
    public Sound rematchPopup = new Sound();

    [Header("Training")]
    public Sound stepDone = new Sound();
    public Sound trainingDone = new Sound();

    [Header("3D sound")]
    [Tooltip("Full volume up to this distance (metres).")]
    public float minDistance = 4f;
    public float maxDistance = 45f;
    [Tooltip("0 = same volume everywhere, 1 = fully 3D (left / right, quieter far away).")]
    [Range(0f, 1f)] public float spatialBlend = 0.75f;
}

/// <summary>Plays the SfxBank sounds: Sfx.At(Sfx.B.punchHit, position) or Sfx.Ui(Sfx.B.victory).</summary>
public static class Sfx
{
    private static SfxBank bank;
    private static bool tried;
    private static readonly List<AudioSource> pool = new List<AudioSource>();
    private static SfxRunner runner;

    /// <summary>The sound bank (Resources/SfxBank). Null when there is none: every call then does nothing.</summary>
    public static SfxBank B
    {
        get
        {
            if (bank == null && !tried) { tried = true; bank = Resources.Load<SfxBank>("SfxBank"); }
            return bank;
        }
    }

    private static float SfxVolume => PlayerPrefs.GetFloat("SFXVolume", 1f);

    /// <summary>a if it has clips, otherwise b (e.g. kick sound, falling back to the punch sound).</summary>
    public static SfxBank.Sound Or(SfxBank.Sound a, SfxBank.Sound b) => a != null && a.clips != null && a.clips.Length > 0 ? a : b;

    /// <summary>A sound in the world (heard from the camera, quieter far away).</summary>
    public static AudioSource At(SfxBank.Sound s, Vector3 pos, float volume = 1f) => Play(s, pos, true, volume);

    /// <summary>A flat sound (menus, countdown, fanfare).</summary>
    public static AudioSource Ui(SfxBank.Sound s, float volume = 1f) => Play(s, Vector3.zero, false, volume);

    public static void AtLater(SfxBank.Sound s, Vector3 pos, float delay, float volume = 1f)
    {
        if (s == null || s.clips == null || s.clips.Length == 0) return;
        Runner().StartCoroutine(Later(() => At(s, pos, volume), delay));
    }

    public static void UiLater(SfxBank.Sound s, float delay, float volume = 1f)
    {
        if (s == null || s.clips == null || s.clips.Length == 0) return;
        Runner().StartCoroutine(Later(() => Ui(s, volume), delay));
    }

    private static IEnumerator Later(System.Action a, float delay)
    {
        if (delay > 0f) yield return new WaitForSecondsRealtime(delay);
        a();
    }

    private static AudioSource Play(SfxBank.Sound s, Vector3 pos, bool world, float volume)
    {
        if (s == null || s.clips == null || s.clips.Length == 0) return null;
        // Enter Play Mode without domain reload keeps lastPlayed from the previous play session while the
        // clock starts again at 0: that silenced the most-used sounds (punches) for minutes. Reset it.
        if (s.lastPlayed > Time.unscaledTime) s.lastPlayed = -10f;
        if (Time.unscaledTime - s.lastPlayed < 0.03f) return null;   // the same sound twice in one moment = once
        AudioClip clip = s.clips[Random.Range(0, s.clips.Length)];
        if (clip == null) return null;
        s.lastPlayed = Time.unscaledTime;

        AudioSource src = FreeSource();
        SfxBank b = B;
        src.transform.position = pos;
        src.clip = clip;
        float want = Mathf.Max(0f, s.volume * volume * SfxVolume);
        src.volume = Mathf.Clamp01(want);
        src.pitch = 1f + Random.Range(-s.pitchJitter, s.pitchJitter);
        src.spatialBlend = world ? (b != null ? b.spatialBlend : 0.75f) : 0f;
        src.minDistance = b != null ? b.minDistance : 4f;
        src.maxDistance = b != null ? b.maxDistance : 45f;

        float len = s.maxLength > 0f ? s.maxLength : clip.length;
        float start = s.start;
        if (s.randomStart) start = Random.Range(0f, Mathf.Max(0f, clip.length - len - 0.05f));
        start = Mathf.Clamp(start, 0f, Mathf.Max(0f, clip.length - 0.02f));
        src.time = start;
        src.Play();
        // ALWAYS set the end time: a pooled AudioSource keeps the scheduled end of the sound it played before, and a
        // stale end time in the past stopped the next sound at once (countdown, bell, victory... randomly silent)
        float playLen = Mathf.Max(0.02f, s.maxLength > 0f ? Mathf.Min(s.maxLength, clip.length - start) : clip.length - start);
        src.SetScheduledEndTime(AudioSettings.dspTime + playLen / Mathf.Max(0.1f, src.pitch) + 0.05);

        // louder than 1: an AudioSource cannot go above 1, so identical copies play on top (up to 2 extra)
        for (int layer = 1; layer <= 2 && want > layer + 0.01f; layer++)
        {
            AudioSource extra = FreeSource();
            if (extra != src)
            {
                extra.transform.position = pos;
                extra.clip = clip;
                extra.volume = Mathf.Clamp01(want - layer);
                extra.pitch = src.pitch;
                extra.spatialBlend = src.spatialBlend;
                extra.minDistance = src.minDistance;
                extra.maxDistance = src.maxDistance;
                extra.time = start;
                extra.Play();
                extra.SetScheduledEndTime(AudioSettings.dspTime + playLen / Mathf.Max(0.1f, extra.pitch) + 0.05);
            }
        }
        return src;
    }

    private static AudioSource FreeSource()
    {
        for (int i = pool.Count - 1; i >= 0; i--) if (pool[i] == null) pool.RemoveAt(i);
        foreach (AudioSource a in pool) if (!a.isPlaying) return a;
        if (pool.Count >= 24) { AudioSource oldest = pool[0]; pool.RemoveAt(0); pool.Add(oldest); oldest.Stop(); return oldest; }
        GameObject go = new GameObject("Sfx " + pool.Count);
        go.transform.SetParent(Runner().transform, false);
        AudioSource src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.rolloffMode = AudioRolloffMode.Logarithmic;
        src.dopplerLevel = 0f;
        pool.Add(src);
        return src;
    }

    private static SfxRunner Runner()
    {
        if (runner == null)
        {
            GameObject go = new GameObject("Sfx");
            Object.DontDestroyOnLoad(go);
            runner = go.AddComponent<SfxRunner>();
        }
        return runner;
    }

    /// <summary>
    /// Footsteps in time with the animation: a step sounds when a foot comes down (the foot bones of the humanoid rig),
    /// so walking and running both match what you see. Characters without a humanoid rig fall back to "every stride metres".
    /// </summary>
    public class Steps
    {
        private Vector3 last; private bool has; private float dist;
        private readonly bool[] rising = new bool[2];
        private readonly float[] peak = new float[2];
        private readonly float[] valley = new float[2];
        private float cooldown, sinceStep;

        public void Tick(Transform t, bool grounded, float stride, float volume = 0.45f, Animator anim = null)
        {
            Vector3 p = t.position;
            if (!has) { last = p; has = true; return; }
            Vector3 d = p - last; d.y = 0f; last = p;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            float speed = d.magnitude / dt;
            cooldown -= dt;
            if (!grounded || d.magnitude > 2f) { dist = 0f; rising[0] = rising[1] = false; return; }   // in the air / teleported
            bool moving = speed > 0.25f;

            if (anim != null && anim.isHuman)
            {
                // Heel strike = the moment a foot is furthest IN FRONT of the body (along the walking direction) and starts
                // coming back. Measured relative to the body, so it works for walk and run, in-place clips and foot sliding.
                if (!moving) { rising[0] = rising[1] = false; return; }
                Vector3 dir = d.normalized;
                float h = Mathf.Max(0.2f, stride / 0.55f);   // character height
                float eps = 0.012f * h;
                for (int i = 0; i < 2; i++)
                {
                    Transform foot = anim.GetBoneTransform(i == 0 ? HumanBodyBones.LeftFoot : HumanBodyBones.RightFoot);
                    if (foot == null) continue;
                    float f = Vector3.Dot(foot.position - p, dir);   // how far ahead of the body
                    if (rising[i])
                    {
                        if (f > peak[i]) peak[i] = f;
                        else if (f < peak[i] - eps)                  // passed the front-most point: foot is down
                        {
                            rising[i] = false; valley[i] = f;
                            if (cooldown <= 0f)
                            {
                                cooldown = 0.12f; sinceStep = 0f; dist = 0f;
                                SfxBank b = B;
                                if (b != null) At(b.footstep, foot.position, volume * Mathf.Lerp(0.8f, 1.2f, Mathf.InverseLerp(1f, 6f, speed)));
                            }
                        }
                    }
                    else
                    {
                        if (f < valley[i]) valley[i] = f;
                        else if (f > valley[i] + eps) { rising[i] = true; peak[i] = f; }   // swinging forward again
                    }
                }
                // safety net: moving but no foot strike found for a while (odd clip) -> step by distance
                sinceStep += dt;
                if (sinceStep > 0.7f)
                {
                    dist += d.magnitude;
                    if (dist >= Mathf.Max(0.15f, stride)) { dist = 0f; sinceStep = 0.35f; SfxBank b = B; if (b != null) At(b.footstep, p, volume); }
                }
                return;
            }

            if (!moving) return;
            dist += d.magnitude;
            if (dist >= Mathf.Max(0.15f, stride)) { dist = 0f; SfxBank b = B; if (b != null) At(b.footstep, p, volume); }
        }
    }
}

/// <summary>Holds the Sfx audio sources (one hidden object that survives scene changes).</summary>
public class SfxRunner : MonoBehaviour { }
