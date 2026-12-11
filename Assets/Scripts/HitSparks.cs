using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Impact sparks for punches and kicks (brawl + training). Built by code, pooled (no Instantiate/Destroy per hit).
///   - Main burst: bright streaks thrown away from the attacker (cone along the hit direction)
///   - Color over Lifetime: white -> yellow -> orange -> fades out
///   - Collision Module: the sparks bounce off the floor and walls
///   - Sub-Emitter: every spark that dies leaves a small glowing ember that drifts and fades
/// Call: HitSparks.Spawn(point, hitDirection, heavy)
/// </summary>
public static class HitSparks
{
    private const int PoolSize = 8;
    private static readonly List<ParticleSystem> pool = new List<ParticleSystem>();
    private static int next;
    private static Material mat;
    private static Transform root;

    public static void Spawn(Vector3 point, Vector3 direction, bool heavy)
    {
        ParticleSystem ps = Get();
        if (ps == null) return;

        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        ps.transform.position = point;
        direction.y = Mathf.Max(direction.y, 0.15f);   // a little upwards so they arc
        ps.transform.rotation = direction.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(direction.normalized) : Quaternion.identity;

        var main = ps.main;
        main.startSpeed = heavy ? new ParticleSystem.MinMaxCurve(5f, 11f) : new ParticleSystem.MinMaxCurve(3.5f, 8f);
        main.startSize = heavy ? new ParticleSystem.MinMaxCurve(0.04f, 0.09f) : new ParticleSystem.MinMaxCurve(0.03f, 0.06f);
        var em = ps.emission;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)(heavy ? 26 : 14)) });
        var sh = ps.shape;
        sh.angle = heavy ? 55f : 40f;

        ps.Play(true);
    }

    private static ParticleSystem Get()
    {
        for (int i = pool.Count - 1; i >= 0; i--) if (pool[i] == null) pool.RemoveAt(i);   // scene changes
        if (pool.Count < PoolSize) { ParticleSystem made = Build(); pool.Add(made); return made; }
        next = (next + 1) % pool.Count;
        return pool[next];
    }

    private static ParticleSystem Build()
    {
        if (root == null)
        {
            root = new GameObject("HitSparks Pool").transform;
            Object.DontDestroyOnLoad(root.gameObject);
        }

        // ---------- the sparks ----------
        var go = new GameObject("HitSparks");
        go.transform.SetParent(root, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

        var main = ps.main;
        main.duration = 0.2f; main.loop = false; main.playOnAwake = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
        main.startColor = Color.white;
        main.gravityModifier = 1.6f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = 64;

        var em = ps.emission; em.rateOverTime = 0f;

        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Cone; sh.angle = 40f; sh.radius = 0.05f;

        var col = ps.colorOverLifetime; col.enabled = true;
        var g = new Gradient();
        g.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.85f, 0.3f), 0.2f), new GradientColorKey(new Color(1f, 0.4f, 0.05f), 0.65f), new GradientColorKey(new Color(0.8f, 0.15f, 0f), 1f) },
            new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });
        col.color = g;

        var size = ps.sizeOverLifetime; size.enabled = true;
        size.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.3f)));

        var hit = ps.collision;
        hit.enabled = true;
        hit.type = ParticleSystemCollisionType.World;
        hit.mode = ParticleSystemCollisionMode.Collision3D;
        hit.quality = ParticleSystemCollisionQuality.Medium;
        hit.dampen = 0.35f; hit.bounce = 0.35f; hit.lifetimeLoss = 0.25f;
        hit.radiusScale = 0.5f;
        hit.enableDynamicColliders = false;
        hit.collidesWith = ~0;

        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.04f; r.lengthScale = 1.6f; r.cameraVelocityScale = 0f;
        r.sharedMaterial = SparkMat();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        // ---------- sub-emitter: embers left behind where a spark dies ----------
        var ego = new GameObject("Embers");
        ego.transform.SetParent(go.transform, false);
        var embers = ego.AddComponent<ParticleSystem>();
        embers.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var em2 = embers.main;
        em2.duration = 0.5f; em2.loop = false; em2.playOnAwake = false;
        em2.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
        em2.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.6f);
        em2.startSize = new ParticleSystem.MinMaxCurve(0.02f, 0.045f);
        em2.startColor = new Color(1f, 0.55f, 0.1f);
        em2.gravityModifier = -0.05f;   // drift up a little, like glowing dust
        em2.simulationSpace = ParticleSystemSimulationSpace.World;
        em2.maxParticles = 128;
        var ee = embers.emission; ee.rateOverTime = 0f;
        ee.SetBursts(new[] { new ParticleSystem.Burst(0f, 1) });
        var esh = embers.shape; esh.enabled = true; esh.shapeType = ParticleSystemShapeType.Sphere; esh.radius = 0.01f;
        var ecol = embers.colorOverLifetime; ecol.enabled = true;
        var eg = new Gradient();
        eg.SetKeys(
            new[] { new GradientColorKey(new Color(1f, 0.6f, 0.15f), 0f), new GradientColorKey(new Color(0.7f, 0.1f, 0f), 1f) },
            new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
        ecol.color = eg;
        var er = ego.GetComponent<ParticleSystemRenderer>();
        er.renderMode = ParticleSystemRenderMode.Billboard;
        er.sharedMaterial = SparkMat();
        er.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

        var subs = ps.subEmitters;
        subs.enabled = true;
        subs.AddSubEmitter(embers, ParticleSystemSubEmitterType.Death, ParticleSystemSubEmitterProperties.InheritNothing);

        return ps;
    }

    /// <summary>A soft round glow dot (made once).</summary>
    private static Material SparkMat()
    {
        if (mat != null) return mat;
        const int N = 32;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(N / 2f - 0.5f, N / 2f - 0.5f)) / (N / 2f);
                float a = Mathf.Clamp01(1f - d); a *= a;
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = tex, hideFlags = HideFlags.HideAndDontSave };
        return mat;
    }
}
