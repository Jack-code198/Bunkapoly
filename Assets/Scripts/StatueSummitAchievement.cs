using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;

[AddComponentMenu("Brawl/Statue Summit Achievement")]
public class StatueSummitAchievement : MonoBehaviour
{
    public static event Action<string> Unlocked;

    // This is a static property that indicates whether the player has unlocked the infinite snowballs buff during this match. It is set to true when the achievement is unlocked and reset to false at the start of each match.
    public static bool HasInfiniteSnowballs { get; private set; }
    public static bool IsUnlocked(string id) => unlockedThisMatch.Contains(id);

    // Reset the static state for a new match. This is called automatically at the start of each match.
    public static void ResetMatchState()
    {
        HasInfiniteSnowballs = false;
        unlockedThisMatch.Clear();
        progress.Clear();
        bannerTitle = null;
        bannerText = null;
        bannerUntil = 0f;
    }

    [Header("Achievement")]
    public string achievementId = "hidden_statue_summit";
    public string title = "Top of the World";
    [TextArea] public string description = "You climbed all the way to the top of a statue.";
    public int requiredSites;
    public UnityEvent onUnlocked;

    [Header("Height")]
    [Range(0.15f, 1f)] public float heightFraction = 0.4f;
    public float holdSeconds = 0.2f;

    [Header("Sound")]
    public AudioClip unlockSound;
    [Range(0f, 1f)] public float unlockVolume = 1f;

    [Header("Banner")]
    public float bannerSeconds = 4.5f;

    private Bounds box;
    private bool hasBox;
    private float held;
    private bool siteDone;
    private bool achievementDone;
    private string siteId;
    private bool terracotta;
    private BoxCollider zone;
    private GameObject zoneGo;

    private static string bannerTitle, bannerText;
    private static float bannerUntil, bannerStart;
    private static GUIStyle titleStyle, textStyle;
    private static readonly HashSet<string> unlockedThisMatch = new HashSet<string>();
    private static readonly Dictionary<string, HashSet<string>> progress = new Dictionary<string, HashSet<string>>();
    private static int lastResetFrame = -1;

    private void Awake()
    {
        // Ensure that the match state is reset at the start of each match. This prevents achievements from carrying over between matches.
        if (lastResetFrame != Time.frameCount)
        {
            lastResetFrame = Time.frameCount;
            ResetMatchState();
        }

        ApplyMapDefaults();
        siteId = string.IsNullOrEmpty(name) ? GetEntityId().ToString() : name;
    }

    private void Start()
    {
        achievementDone = IsUnlocked(achievementId);
        HashSet<string> got = Sites(achievementId);
        siteDone = got.Contains(siteId);
        if (achievementDone) { enabled = false; return; }
        ComputeBox();
        BuildZone();
    }

    private void OnDestroy()
    {
        if (zoneGo != null) Destroy(zoneGo);
    }

    private void ApplyMapDefaults()
    {
        string n = name.ToLowerInvariant();
        terracotta = n.Contains("kneel");
        bool japanGod = n.Contains("gobujokyo") || n.Contains("konpira") || n.Contains("misshaku") || n.Contains("naraen");
        if (!terracotta && !japanGod && achievementId != "hidden_statue_summit" && requiredSites > 0)
            return;

        if (terracotta)
        {
            achievementId = "hidden_terracotta_shoulders";
            title = "Terracotta Shoulders";
            description = "Stand on the shoulders of all four kneeling warriors.";
            requiredSites = 4;
            heightFraction = 0.38f;
        }
        else
        {
            achievementId = "hidden_statue_heads";
            title = "Heads of the Kami";
            description = "Climb to the crown of all four shrine statues.";
            requiredSites = 4;
            heightFraction = 0.72f;
        }
    }

    private void ComputeBox()
    {
        hasBox = false;
        foreach (MeshCollider c in GetComponentsInChildren<MeshCollider>())
        {
            if (c == null || c.isTrigger) continue;
            if (c.GetComponentInParent<StatueSummitAchievement>() != this) continue;
            if (!hasBox) { box = c.bounds; hasBox = true; }
            else box.Encapsulate(c.bounds);
        }
        if (hasBox) return;
        foreach (Renderer r in GetComponentsInChildren<Renderer>())
        {
            if (r == null || !r.enabled) continue;
            if (r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            if (r.GetComponentInParent<Light>() != null) continue;
            if (!hasBox) { box = r.bounds; hasBox = true; }
            else box.Encapsulate(r.bounds);
        }
    }

    private void BuildZone()
    {
        zoneGo = new GameObject(name + "_SummitZone");
        Rigidbody rb = zoneGo.AddComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        zone = zoneGo.AddComponent<BoxCollider>();
        zone.isTrigger = true;
        zoneGo.AddComponent<StatueSummitZone>().owner = this;

        if (terracotta)
        {
            int up = LocalUpAxis();
            Vector3 localCenter = Vector3.zero;
            Vector3 localSize = Vector3.one;
            localCenter[up] = 6.5f;
            localSize[up] = 4.5f;
            localSize[(up + 1) % 3] = 8f;
            localSize[(up + 2) % 3] = 8f;
            zoneGo.transform.SetParent(transform, false);
            zoneGo.transform.localPosition = localCenter;
            zoneGo.transform.localRotation = Quaternion.identity;
            zoneGo.transform.localScale = Vector3.one;
            zone.size = localSize;
            return;
        }

        if (!hasBox) ComputeBox();
        if (!hasBox) { Destroy(zoneGo); zoneGo = null; return; }
        float y0 = Mathf.Lerp(box.min.y, box.max.y, heightFraction);
        Vector3 center = new Vector3(box.center.x, (y0 + box.max.y) * 0.5f, box.center.z);
        Vector3 size = new Vector3(Mathf.Max(2.2f, box.size.x * 0.45f), Mathf.Max(2.2f, box.max.y - y0 + 1.5f), Mathf.Max(2.2f, box.size.z * 0.45f));
        zoneGo.transform.SetPositionAndRotation(center, Quaternion.identity);
        zone.size = size;
    }

    private int LocalUpAxis()
    {
        Vector3[] axes = { transform.right, transform.up, transform.forward };
        int best = 1;
        float bestDot = -1f;
        for (int i = 0; i < 3; i++)
        {
            float d = Mathf.Abs(Vector3.Dot(axes[i].normalized, Vector3.up));
            if (d > bestDot) { bestDot = d; best = i; }
        }
        return best;
    }

    private void Update()
    {
        if (achievementDone || siteDone) return;
        if (!TryLocalPlayer(out CharacterController cc, out Vector3 p, out float feetY))
        {
            held = 0f;
            return;
        }
        if (!terracotta && !hasBox) ComputeBox();
        if (InsideSummit(p, feetY))
        {
            held += Time.deltaTime;
            if (held >= holdSeconds) MarkSite();
        }
        else if (held > 0f)
            held = Mathf.Max(0f, held - Time.deltaTime * 2f);
    }

    internal void NotifyLocalInside()
    {
        if (achievementDone || siteDone) return;
        held += Time.deltaTime;
        if (held >= holdSeconds) MarkSite();
    }

    private bool InsideSummit(Vector3 p, float feetY)
    {
        if (terracotta)
        {
            Vector3 local = transform.InverseTransformPoint(p);
            int up = LocalUpAxis();
            float h = local[up];
            float a = local[(up + 1) % 3];
            float b = local[(up + 2) % 3];
            return h >= 5.0f && h <= 14.0f && (a * a + b * b) <= 6.0f * 6.0f;
        }

        if (!hasBox) return false;
        float minY = Mathf.Lerp(box.min.y, box.max.y, heightFraction) - 1.2f;
        if (feetY < minY) return false;
        float rx = Mathf.Max(1.4f, box.extents.x * 0.5f);
        float rz = Mathf.Max(1.4f, box.extents.z * 0.5f);
        return Mathf.Abs(p.x - box.center.x) <= rx && Mathf.Abs(p.z - box.center.z) <= rz;
    }

    private static bool TryLocalPlayer(out CharacterController cc, out Vector3 position, out float feetY)
    {
        cc = null; position = Vector3.zero; feetY = 0f;
        BrawlPlayer me = BrawlPlayer.Local;
        if (me != null)
        {
            if (me.IsSpawned && !me.Alive.Value) return false;
            cc = me.GetComponent<CharacterController>();
            if (cc == null || !cc.enabled) return false;
            position = me.transform.position;
            feetY = cc.bounds.min.y;
            return true;
        }
        foreach (PlayerControl pc in FindObjectsByType<PlayerControl>())
        {
            if (pc == null || !pc.isActiveAndEnabled) continue;
            if (pc.GetComponent<TrainingDummy>() != null) continue;
            BrawlPlayer bp = pc.GetComponent<BrawlPlayer>();
            if (bp != null && bp.IsBot) continue;
            cc = pc.GetComponent<CharacterController>();
            if (cc == null || !cc.enabled) return false;
            position = pc.transform.position;
            feetY = cc.bounds.min.y;
            return true;
        }
        return false;
    }

    internal static bool IsLocalPlayerCollider(Collider other)
    {
        if (other == null) return false;
        BrawlPlayer bp = other.GetComponent<BrawlPlayer>() ?? other.GetComponentInParent<BrawlPlayer>();
        if (bp != null) return bp == BrawlPlayer.Local && (!bp.IsSpawned || bp.Alive.Value);
        PlayerControl pc = other.GetComponent<PlayerControl>() ?? other.GetComponentInParent<PlayerControl>();
        return pc != null && pc.GetComponent<TrainingDummy>() == null;
    }

    private void MarkSite()
    {
        siteDone = true;
        HashSet<string> got = Sites(achievementId);
        if (!got.Add(siteId)) return;
        int need = Need();
        int have = got.Count;
        if (have >= need) Unlock();
        else ShowBanner("Summit " + have + " / " + need, title + "  (any statue)");
    }

    private int Need() => requiredSites > 0 ? requiredSites : 4;

    private void Unlock()
    {
        if (IsUnlocked(achievementId)) return;
        achievementDone = true;
        unlockedThisMatch.Add(achievementId);
        HasInfiniteSnowballs = true;

        ShowBanner("Hidden buff unlocked: Infinite Snowballs!", title);
        PlayUnlockSound();
        try { onUnlocked?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        Unlocked?.Invoke(achievementId);

        foreach (StatueSummitAchievement s in FindObjectsByType<StatueSummitAchievement>())
        {
            if (s == null || s.achievementId != achievementId) continue;
            s.achievementDone = true;
            s.siteDone = true;
        }
    }

    private void ShowBanner(string heading, string body)
    {
        bannerTitle = heading;
        bannerText = body;
        bannerStart = Time.unscaledTime;
        bannerUntil = Time.unscaledTime + bannerSeconds;
    }

    private void PlayUnlockSound()
    {
        if (unlockSound == null) return;
        GameObject go = new GameObject("AchievementSound");
        AudioSource src = go.AddComponent<AudioSource>();
        src.clip = unlockSound;
        src.volume = unlockVolume * PlayerPrefs.GetFloat("SFXVolume", 1f);
        src.spatialBlend = 0f;
        src.playOnAwake = false;
        src.ignoreListenerPause = true;
        src.Play();
        Destroy(go, unlockSound.length + 0.5f);
    }

    private void OnGUI()
    {
        if (Time.unscaledTime >= bannerUntil || string.IsNullOrEmpty(bannerTitle)) return;
        if (titleStyle == null)
        {
            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter };
        }
        float t = Time.unscaledTime - bannerStart, left = bannerUntil - Time.unscaledTime;
        float a = Mathf.Clamp01(Mathf.Min(t / 0.3f, left / 0.6f));
        float w = Mathf.Min(640f, Screen.width - 40f), h = 96f;
        Rect r = new Rect((Screen.width - w) * 0.5f, 60f, w, h);
        GUI.color = new Color(0f, 0f, 0f, 0.75f * a); GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = new Color(1f, 0.82f, 0.3f, a);
        GUI.Label(new Rect(r.x, r.y + 6f, r.width, 36f), bannerTitle, titleStyle);
        GUI.color = new Color(1f, 1f, 1f, a);
        GUI.Label(new Rect(r.x, r.y + 42f, r.width, 44f), bannerText, textStyle);
        GUI.color = Color.white;
    }

    private static HashSet<string> Sites(string id)
    {
        if (progress.TryGetValue(id, out HashSet<string> set)) return set;
        set = new HashSet<string>();
        progress[id] = set;
        return set;
    }
}

public class StatueSummitZone : MonoBehaviour
{
    public StatueSummitAchievement owner;

    private void OnTriggerStay(Collider other)
    {
        if (owner == null) return;
        if (!StatueSummitAchievement.IsLocalPlayerCollider(other)) return;
        owner.NotifyLocalInside();
    }
}