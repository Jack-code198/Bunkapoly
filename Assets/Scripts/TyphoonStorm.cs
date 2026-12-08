using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Typhoon: a real storm built from Particle Systems that are created by code (nothing to build or import):
///   - slanted heavy RAIN over the whole board
///   - long white WIND STREAKS racing across the board
///   - flying DEBRIS (pink petals and green leaves) tumbling in the wind
///   - dark, fast-moving STORM CLOUDS above the board
///   - the scene gets DARK (sun light dimmed) and LIGHTNING flashes now and then.
/// CardVfxManager starts it for entries that have "Storm Seconds" above 0. Combine it with the screen sway (Shake Frequency 3).
/// </summary>
public class TyphoonStorm : MonoBehaviour
{
    private static TyphoonStorm inst;
    private static Texture2D softTex;

    private float total, elapsed, darkness, baseIntensity;
    private bool lightning;
    private Light sun;
    private bool dayNight;
    private float pendingMult = 1f;

    private void LateUpdate()
    {
        if (dayNight && lightFound && sun != null) sun.intensity *= pendingMult;
    }
    private Color baseColor;
    private bool lightFound;
    private float nextFlash, flashLeft;
    private int flashStep;
    private AnimationCurve envelope;

    public static void Play(float seconds, float intensity, float darkness, bool lightning)
    {
        if (seconds <= 0f) return;
        if (inst != null) Destroy(inst.gameObject);

        bool any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        foreach (TileData t in TileData.All)
        {
            if (t == null) continue;
            Vector3 p = t.transform.position;
            if (!any) { min = max = p; any = true; }
            min = Vector3.Min(min, p); max = Vector3.Max(max, p);
        }
        if (!any) { Debug.LogWarning("[TyphoonStorm] No tiles found - storm skipped."); return; }

        var go = new GameObject("TyphoonStorm");
        inst = go.AddComponent<TyphoonStorm>();
        inst.Build((min + max) * 0.5f, Mathf.Max(max.x - min.x, max.z - min.z), seconds, Mathf.Max(0.1f, intensity), Mathf.Clamp01(darkness), lightning);
    }

    private void Build(Vector3 center, float S, float seconds, float k, float dark, bool lightningOn)
    {
        total = Mathf.Max(3f, seconds);
        darkness = dark;
        lightning = lightningOn;
        envelope = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.14f, 1f), new Keyframe(0.82f, 1f), new Keyframe(1f, 0f));

        if (softTex == null) softTex = MakeSoftTexture();
        var mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = softTex };

        // wind blows from the right of the screen to the left
        Vector3 right = Vector3.right;
        Camera cam = Camera.main;
        if (cam != null) right = cam.transform.right;
        right.y = 0f;
        if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
        Vector3 wind = -right.normalized;
        Quaternion windRot = Quaternion.LookRotation(wind, Vector3.up);
        Vector3 upwind = center - wind * (S * 0.95f);

        // ---------------- RAIN ----------------
        {
            float fall = S * 1.7f, drift = S * 0.55f;
            float height = S * 1.0f;
            float life = height * 1.25f / fall;
            var ps = NewSystem("Rain", mat, transform);
            ps.transform.position = center + Vector3.up * height - wind * (drift * life * 0.5f);
            ps.transform.rotation = Quaternion.identity;
            var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
            main.startLifetime = life; main.startSpeed = 0f; main.maxParticles = 6000;
            main.startSize = new ParticleSystem.MinMaxCurve(S * 0.0022f, S * 0.0040f);
            main.startColor = new Color(0.78f, 0.88f, 1f, 0.55f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 2.1f, 0.05f, S * 2.1f);
            Velocity(ps, wind * drift + Vector3.down * fall, wind * drift + Vector3.down * fall * 1.15f);
            Rate(ps, 1400f * k);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.035f; r.lengthScale = 1f; r.cameraVelocityScale = 0f;
        }

        // ---------------- WIND STREAKS ----------------
        {
            float speed = S * 2.2f;
            var ps = NewSystem("WindStreaks", mat, transform);
            ps.transform.position = upwind + Vector3.up * (S * 0.25f);
            ps.transform.rotation = windRot;
            var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
            main.startLifetime = (S * 2.1f) / speed; main.startSpeed = 0f; main.maxParticles = 1500;
            main.startSize = new ParticleSystem.MinMaxCurve(S * 0.0018f, S * 0.0035f);
            main.startColor = new Color(1f, 1f, 1f, 0.22f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 1.9f, S * 0.5f, S * 0.1f);
            Velocity(ps, wind * speed * 0.9f, wind * speed * 1.25f);
            Rate(ps, 110f * k);
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.09f; r.lengthScale = 1f; r.cameraVelocityScale = 0f;
        }

        // ---------------- FLYING DEBRIS (petals / leaves) ----------------
        {
            float speed = S * 0.95f;
            var ps = NewSystem("Debris", mat, transform);
            ps.transform.position = upwind + Vector3.up * (S * 0.22f);
            ps.transform.rotation = windRot;
            var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
            main.startLifetime = (S * 2.0f) / speed; main.startSpeed = 0f; main.maxParticles = 900;
            main.startSize = new ParticleSystem.MinMaxCurve(S * 0.007f, S * 0.016f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.74f, 0.82f, 1f), new Color(0.46f, 0.6f, 0.26f, 1f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 1.9f, S * 0.45f, S * 0.15f);
            Velocity(ps, wind * speed * 0.7f + Vector3.up * (S * 0.03f), wind * speed * 1.2f + Vector3.up * (S * 0.12f));
            Rate(ps, 75f * k);
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-9f, 9f);
            var noise = ps.noise; noise.enabled = true; noise.strength = S * 0.06f; noise.frequency = 0.35f; noise.scrollSpeed = 0.8f;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
        }

        // ---------------- STORM CLOUDS ----------------
        {
            float speed = S * 0.30f;
            var ps = NewSystem("StormClouds", mat, transform);
            ps.transform.position = upwind + Vector3.up * (S * 0.55f);
            ps.transform.rotation = windRot;
            var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
            main.startLifetime = (S * 2.2f) / speed; main.startSpeed = 0f; main.maxParticles = 160;
            main.startSize = new ParticleSystem.MinMaxCurve(S * 0.35f, S * 0.7f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.22f, 0.25f, 0.30f, 0.34f), new Color(0.42f, 0.45f, 0.5f, 0.28f));
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 2.0f, S * 0.15f, S * 0.3f);
            Velocity(ps, wind * speed, wind * speed * 1.6f);
            Rate(ps, 7f * k);
            var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
            var col = ps.colorOverLifetime; col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                      new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.sortingOrder = 40;
        }

        // ---------------- dark sky + lightning ----------------
        sun = RenderSettings.sun;
        if (sun == null)
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l != null && l.type == LightType.Directional) { sun = l; break; }
        if (sun != null) { lightFound = true; baseIntensity = sun.intensity; baseColor = sun.color; }
        dayNight = Object.FindFirstObjectByType<DayNightCycle>() != null;
        nextFlash = Random.Range(1.2f, 2.5f);
    }

    private static ParticleSystem NewSystem(string name, Material mat, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);   // it auto-plays when added: stop it before changing Duration
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.sortingOrder = 55;
        return ps;
    }

    private static void Velocity(ParticleSystem ps, Vector3 a, Vector3 b)
    {
        var v = ps.velocityOverLifetime;
        v.enabled = true;
        v.space = ParticleSystemSimulationSpace.World;
        v.x = new ParticleSystem.MinMaxCurve(Mathf.Min(a.x, b.x), Mathf.Max(a.x, b.x));
        v.y = new ParticleSystem.MinMaxCurve(Mathf.Min(a.y, b.y), Mathf.Max(a.y, b.y));
        v.z = new ParticleSystem.MinMaxCurve(Mathf.Min(a.z, b.z), Mathf.Max(a.z, b.z));
    }

    private void Rate(ParticleSystem ps, float perSecond)
    {
        var e = ps.emission;
        e.enabled = true;
        e.rateOverTime = new ParticleSystem.MinMaxCurve(perSecond, envelope);   // ramps in, stays, ramps out
    }

    private void Start()
    {
        foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>(true)) ps.Play(true);
    }

    private void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(elapsed / total);
        float env = envelope.Evaluate(t);

        if (lightFound && sun != null)
        {
            float dim = Mathf.Lerp(1f, 1f - 0.65f * darkness, env);
            Color tint = Color.Lerp(baseColor, new Color(0.62f, 0.7f, 0.85f, 1f), env * darkness);
            float mult = 1f;

            if (lightning && env > 0.6f)
            {
                nextFlash -= Time.unscaledDeltaTime;
                if (flashLeft > 0f)
                {
                    flashLeft -= Time.unscaledDeltaTime;
                    mult = (flashStep % 2 == 0) ? 3.2f : 1.0f;      // flash - gap - flash
                    if (flashLeft <= 0f && flashStep < 2) { flashStep++; flashLeft = 0.06f; }
                }
                else if (nextFlash <= 0f)
                {
                    flashStep = 0; flashLeft = 0.07f;
                    nextFlash = Random.Range(2.0f, 4.5f);
                }
            }
            if (dayNight) { pendingMult = dim * mult; sun.color = tint; }
            else { sun.intensity = baseIntensity * dim * mult; sun.color = tint; }
        }

        if (elapsed >= total + 6f) Destroy(gameObject);
    }

    private void OnDestroy()
    {
        if (lightFound && sun != null) { if (!dayNight) sun.intensity = baseIntensity; sun.color = baseColor; }
        if (inst == this) inst = null;
    }

    private static Texture2D MakeSoftTexture()
    {
        const int T = 64;
        var tex = new Texture2D(T, T, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[T * T];
        for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                float dx = (x + 0.5f) / T * 2f - 1f, dy = (y + 0.5f) / T * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - d);
                a = a * a * (3f - 2f * a);
                px[y * T + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        tex.SetPixels32(px);
        tex.Apply(true);
        return tex;
    }
}