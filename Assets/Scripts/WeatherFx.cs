using System.Collections.Generic;
using UnityEngine;

public enum WeatherKind { None = 0, Rain = 1, Thunderstorm = 2, Snow = 3 }

/// <summary>
/// Rain / Thunderstorm / Snow, all built by code from Particle Systems (nothing to build or import):
///   RAIN          falling rain with little splashes where it hits, rain clouds, drops dripping off every building
///   THUNDERSTORM  heavy slanted rain, flashes of light, a real lightning bolt, thunder sound + rumble
///   SNOW          soft snowflakes swirling down, and SNOW slowly piles up on the roofs of the buildings, then melts
/// CardVfxManager starts it for entries whose "Weather" is not None. Press 6 / 7 / 8 (stop = 9) in the dev build to test.
/// </summary>
public class WeatherFx : MonoBehaviour
{
    private static WeatherFx inst;

    /// <summary>True while a weather is playing (so a weather cycle does not start another one on top).</summary>
    public static bool IsActive { get { return inst != null; } }
    private bool dayNight;            // a DayNightCycle sets the sun every frame: then we dim it AFTER it (LateUpdate) instead of fighting
    private float pendingMult = 1f;
    private static Texture2D softTex;

    private WeatherKind kind;
    private float total, elapsed, darkness, S, groundY;
    private Vector3 center;
    private AnimationCurve env;
    private Light sun;
    private bool lightFound;
    private float baseIntensity;
    private Color baseColor, tintColor;

    // lightning / thunder
    private bool thunder;
    private AudioClip clip;
    private float nextBolt, flashLeft, boltLeft, thunderIn = -1f;
    private int flashStep;
    private LineRenderer bolt;

    private AudioSource ambience;
    private float ambienceTarget = 0.6f;
    private float SfxScale() { return PlayerPrefs.GetFloat("SFXVolume", 1f); }

    // building effects
    private readonly List<GameObject> overlays = new List<GameObject>();       // snow copies of the roof meshes
    private readonly List<LODGroup> forcedLods = new List<LODGroup>();
    private class SnowMat { public Material m; public float off; }
    private readonly List<SnowMat> snowMats = new List<SnowMat>();

    // how the snow piles up (fractions of the weather's duration)
    public static float SnowStart = 0.06f;         // snow starts after this much of the time (flakes have been falling a while)
    public static float SnowGrow = 0.6f;           // time it takes one building to get fully covered
    public static float SnowStagger = 0.22f;       // each building starts a little earlier/later than the others (0 = all together)
    public static string[] GroundNames = { "table", "centerplatform" };   // flat things that get a lighter, patchy snow (the logo stays readable)
    public static float GroundCoverageScale = 0.6f;                       // ground gets this much of the roof snow
    public static float GroundPatchiness = 0.85f;
    public static string[] GroundSkipNames = { "quad" };                 // parts of the ground that never get snow (the Bunkapoly logo is a Quad)
    public static bool AutoThickness = true;                              // thickness follows the size of each object, so it looks right whatever the scene scale
    public static float SnowThickness = 0.006f;
    public static float CharacterSnowThickness = 0.012f;                  // players: a bit thicker so it shows on small characters                           // roof snow thickness as a fraction of the building height (0.006 = natural)
    public static float GroundThicknessOfBoard = 0.0004f;                 // ground snow thickness as a fraction of the board size                           // snow on flat ground is this fraction as thick as on roofs
    public static float SnowMeltStart = 0.9f;      // melting starts at this fraction of the weather time...
    public static float SnowMeltSeconds = 35f;     // ...and takes this many real seconds (it keeps melting after the snowfall has ended)
    private class Drip { public GameObject building; public ParticleSystem ps; }
    private readonly List<Drip> drips = new List<Drip>();
    private Material capMat;

    public static void Stop() { if (inst != null) Destroy(inst.gameObject); }

    /// <summary>Scenes without board tiles (the 3D Brawl / Training scene) set the weather area here: centre, width, ground height.</summary>
    public static bool HasArea;
    public static Vector3 AreaCenter;
    public static float AreaSize = 40f;

    public static void SetArea(Vector3 centre, float size) { HasArea = true; AreaCenter = centre; AreaSize = Mathf.Max(5f, size); }

    public static void Play(WeatherKind kind, float seconds, float intensity, float darkness, bool buildingFx, AudioClip thunderClip)
    {
        if (kind == WeatherKind.None || seconds <= 0f) return;
        if (inst != null) Destroy(inst.gameObject);

        bool any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        float sumY = 0f; int n = 0;
        foreach (TileData t in TileData.All)
        {
            if (t == null) continue;
            Vector3 p = t.transform.position;
            if (!any) { min = max = p; any = true; }
            min = Vector3.Min(min, p); max = Vector3.Max(max, p);
            sumY += p.y; n++;
        }
        if (!any)
        {
            // no board: use the area the 3D scene gave us (or around the camera)
            Vector3 c = HasArea ? AreaCenter : (Camera.main != null ? Camera.main.transform.position : Vector3.zero);
            float half = (HasArea ? AreaSize : 40f) * 0.5f;
            min = c - new Vector3(half, 0f, half); max = c + new Vector3(half, 0f, half);
            sumY = c.y; n = 1; any = true;
        }

        var go = new GameObject("Weather_" + kind);
        inst = go.AddComponent<WeatherFx>();
        inst.Build(kind, (min + max) * 0.5f, Mathf.Max(max.x - min.x, max.z - min.z), sumY / n, seconds, Mathf.Max(0.1f, intensity), Mathf.Clamp01(darkness), buildingFx, thunderClip);
    }

    // ------------------------------------------------------------------ build
    private void Build(WeatherKind k, Vector3 c, float size, float gy, float seconds, float inten, float dark, bool buildingFx, AudioClip thunderClip)
    {
        kind = k; center = c; S = size; groundY = gy;
        total = Mathf.Max(4f, seconds);
        darkness = dark;
        thunder = k == WeatherKind.Thunderstorm;
        clip = thunderClip;
        env = new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.14f, 1f), new Keyframe(0.82f, 1f), new Keyframe(1f, 0f));
        if (softTex == null) softTex = MakeSoftTexture();
        var mat = new Material(Shader.Find("Sprites/Default")) { mainTexture = softTex };

        Vector3 right = Vector3.right;
        Camera cam = Camera.main;
        if (cam != null) right = cam.transform.right;
        right.y = 0f;
        if (right.sqrMagnitude < 0.0001f) right = Vector3.right;
        Vector3 wind = -right.normalized;

        if (k == WeatherKind.Snow)
        {
            BuildSnow(mat, inten, wind);
            tintColor = new Color(0.86f, 0.92f, 1f, 1f);
        }
        else
        {
            BuildRain(mat, inten * (thunder ? 1.6f : 1f), thunder ? S * 0.32f : S * 0.10f, wind);
            tintColor = thunder ? new Color(0.52f, 0.6f, 0.8f, 1f) : new Color(0.66f, 0.74f, 0.86f, 1f);
        }

        if (buildingFx) BuildBuildingEffects(mat, inten);

        sun = RenderSettings.sun;
        if (sun == null)
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l != null && l.type == LightType.Directional) { sun = l; break; }
        if (sun != null) { lightFound = true; baseIntensity = sun.intensity; baseColor = sun.color; }
        dayNight = Object.FindFirstObjectByType<DayNightCycle>() != null;
        nextBolt = Random.Range(1.0f, 2.2f);

        if (thunder)
        {
            var bg = new GameObject("Bolt");
            bg.transform.SetParent(transform, false);
            bolt = bg.AddComponent<LineRenderer>();
            bolt.useWorldSpace = true;
            bolt.positionCount = 0;
            bolt.numCapVertices = 2; bolt.numCornerVertices = 2;
            bolt.sharedMaterial = new Material(Shader.Find("Sprites/Default"));
            bolt.sortingOrder = 70;
            bolt.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            bolt.receiveShadows = false;
        }

        // rain / storm / snow ambience (the 3D scene keeps a switched-off CardVfxManager just for its settings: look there too)
        CardVfxManager cv = Object.FindFirstObjectByType<CardVfxManager>(FindObjectsInactive.Include);
        if (cv != null)
        {
            AudioClip loop = k == WeatherKind.Snow ? cv.snowLoop
                        : (thunder && cv.thunderstormLoop != null ? cv.thunderstormLoop : cv.rainLoop);
            if (loop != null)
            {
                ambience = gameObject.AddComponent<AudioSource>();
                ambience.clip = loop;
                ambience.loop = true;
                ambience.spatialBlend = 0f;
                ambience.volume = 0f;
                ambienceTarget = cv.weatherVolume * inten;
                ambience.Play();
            }
        }

        BgmDucker.Duck();
    }

    private void BuildRain(Material mat, float k, float drift, Vector3 wind)
    {
        float fall = S * 1.6f, height = S * 0.95f;
        float life = height * 1.25f / fall;
        var ps = NewSystem("Rain", mat, 55);
        ps.transform.position = center + Vector3.up * height - wind * (drift * life * 0.5f);
        var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
        main.startLifetime = life; main.startSpeed = 0f; main.maxParticles = 7000;
        main.startSize = new ParticleSystem.MinMaxCurve(S * 0.0016f, S * 0.0030f);
        main.startColor = new Color(0.8f, 0.9f, 1f, 0.5f);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 1.7f, 0.05f, S * 1.7f);
        Velocity(ps, wind * drift + Vector3.down * fall, wind * drift + Vector3.down * fall * 1.12f);
        Rate(ps, 1100f * k);
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.03f; r.lengthScale = 1f; r.cameraVelocityScale = 0f;

        // little splashes where the rain hits the roofs and the board
        var splash = NewSystem("Splash", mat, 56);
        splash.transform.SetParent(ps.transform, false);
        splash.transform.rotation = Quaternion.Euler(-90f, 0f, 0f);
        var sm = splash.main; sm.duration = 0.5f; sm.loop = false; sm.playOnAwake = false;
        sm.startLifetime = new ParticleSystem.MinMaxCurve(0.18f, 0.34f);
        sm.startSpeed = new ParticleSystem.MinMaxCurve(S * 0.05f, S * 0.12f);
        sm.startSize = new ParticleSystem.MinMaxCurve(S * 0.0030f, S * 0.0055f);
        sm.startColor = new Color(0.9f, 0.95f, 1f, 0.7f);
        sm.gravityModifier = Mathf.Max(0.5f, S * 0.05f);
        sm.maxParticles = 4000;
        sm.simulationSpace = ParticleSystemSimulationSpace.World;
        var ssh = splash.shape; ssh.enabled = true; ssh.shapeType = ParticleSystemShapeType.Cone; ssh.angle = 38f; ssh.radius = S * 0.0015f;
        var se = splash.emission; se.enabled = true; se.rateOverTime = 0f;
        se.SetBursts(new[] { new ParticleSystem.Burst(0f, 2, 3) });
        // splash droplets: bright white at the impact, then clear blue and gone
        var scol = splash.colorOverLifetime; scol.enabled = true;
        scol.color = Fade(new Color(1f, 1f, 1f), new Color(0.7f, 0.85f, 1f), 0.9f);

        // raindrops: fade in high up, full in the middle, a little paler just before they land
        var rcol = ps.colorOverLifetime; rcol.enabled = true;
        var rg = new Gradient();
        rg.SetKeys(
            new[] { new GradientColorKey(new Color(0.85f, 0.92f, 1f), 0f), new GradientColorKey(new Color(0.75f, 0.85f, 1f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.15f), new GradientAlphaKey(1f, 0.8f), new GradientAlphaKey(0.6f, 1f) });
        rcol.color = rg;

        var col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = ParticleSystemCollisionQuality.Low;
        col.dampen = 1f; col.bounce = 0f; col.lifetimeLoss = 1f;
        col.radiusScale = 0.3f;
        col.enableDynamicColliders = true;    // also players / moving characters
        col.maxCollisionShapes = 256;
        col.collidesWith = ~0;
        var subs = ps.subEmitters;
        subs.enabled = true;
        subs.AddSubEmitter(splash, ParticleSystemSubEmitterType.Collision, ParticleSystemSubEmitterProperties.InheritNothing);

        // rain clouds
        Clouds(mat, wind, new Color(0.3f, 0.34f, 0.4f, 0.26f), new Color(0.46f, 0.5f, 0.56f, 0.22f), thunder ? 9f : 6f, k);
    }

    private void BuildSnow(Material mat, float k, Vector3 wind)
    {
        float fall = S * 0.14f, height = S * 0.8f;
        float life = height * 1.3f / fall;
        var ps = NewSystem("Snowflakes", mat, 55);
        ps.transform.position = center + Vector3.up * height;
        var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
        main.startLifetime = life; main.startSpeed = 0f; main.maxParticles = 6000;
        main.startSize = new ParticleSystem.MinMaxCurve(S * 0.0035f, S * 0.0085f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 1f, 1f, 0.95f), new Color(0.85f, 0.92f, 1f, 0.8f));
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 1.7f, 0.05f, S * 1.7f);
        Velocity(ps, wind * (S * 0.02f) + Vector3.down * fall * 0.7f, wind * (S * 0.07f) + Vector3.down * fall * 1.3f);
        Rate(ps, 750f * k);
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-1.5f, 1.5f);
        var noise = ps.noise; noise.enabled = true; noise.strength = S * 0.05f; noise.frequency = 0.28f; noise.scrollSpeed = 0.5f;
        var r = ps.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Billboard;

        // flakes stop on whatever they land on (statues, roofs, ground) instead of falling through it
        var col = ps.collision;
        col.enabled = true;
        col.type = ParticleSystemCollisionType.World;
        col.mode = ParticleSystemCollisionMode.Collision3D;
        col.quality = ParticleSystemCollisionQuality.Low;
        col.dampen = 1f; col.bounce = 0f; col.lifetimeLoss = 1f;
        col.radiusScale = 0.5f;
        col.enableDynamicColliders = true;    // also players / moving characters
        col.maxCollisionShapes = 256;
        col.collidesWith = ~0;

        // flakes: fade in when they appear, stay white, fade out at the end of their life
        var fcol = ps.colorOverLifetime; fcol.enabled = true;
        var fg = new Gradient();
        fg.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(0.9f, 0.95f, 1f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.1f), new GradientAlphaKey(1f, 0.85f), new GradientAlphaKey(0f, 1f) });
        fcol.color = fg;

        // sub-emitter: a tiny powder puff where a flake lands (roofs, statues, players, ground)
        var puff = NewSystem("SnowPuff", mat, 56);
        puff.transform.SetParent(ps.transform, false);
        var pm = puff.main; pm.duration = 0.5f; pm.loop = false; pm.playOnAwake = false;
        pm.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
        pm.startSpeed = new ParticleSystem.MinMaxCurve(S * 0.01f, S * 0.03f);
        pm.startSize = new ParticleSystem.MinMaxCurve(S * 0.002f, S * 0.0045f);
        pm.startColor = new Color(1f, 1f, 1f, 0.8f);
        pm.gravityModifier = 0.15f;
        pm.maxParticles = 3000;
        pm.simulationSpace = ParticleSystemSimulationSpace.World;
        var psh = puff.shape; psh.enabled = true; psh.shapeType = ParticleSystemShapeType.Hemisphere; psh.radius = S * 0.002f;
        var pe = puff.emission; pe.enabled = true; pe.rateOverTime = 0f;
        pe.SetBursts(new[] { new ParticleSystem.Burst(0f, 2, 4) });
        var pcol = puff.colorOverLifetime; pcol.enabled = true;
        pcol.color = Fade(Color.white, new Color(0.85f, 0.92f, 1f), 0.8f);
        var fsubs = ps.subEmitters;
        fsubs.enabled = true;
        fsubs.AddSubEmitter(puff, ParticleSystemSubEmitterType.Collision, ParticleSystemSubEmitterProperties.InheritNothing);

        Clouds(mat, wind, new Color(0.78f, 0.82f, 0.88f, 0.2f), new Color(0.9f, 0.93f, 0.97f, 0.16f), 4f, k * 0.8f);
    }

    /// <summary>Colour from 'from' to 'to' while fading from 'startAlpha' to fully clear.</summary>
    private static Gradient Fade(Color from, Color to, float startAlpha)
    {
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(from, 0f), new GradientColorKey(to, 1f) },
                  new[] { new GradientAlphaKey(startAlpha, 0f), new GradientAlphaKey(0f, 1f) });
        return g;
    }

    private void Clouds(Material mat, Vector3 wind, Color a, Color b, float rate, float k)
    {
        float speed = S * 0.22f;
        var ps = NewSystem("Clouds", mat, 40);
        ps.transform.position = center - wind * (S * 0.95f) + Vector3.up * (S * 0.55f);
        ps.transform.rotation = Quaternion.LookRotation(wind, Vector3.up);
        var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
        main.startLifetime = (S * 2.2f) / speed; main.startSpeed = 0f; main.maxParticles = 140;
        main.startSize = new ParticleSystem.MinMaxCurve(S * 0.35f, S * 0.7f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new ParticleSystem.MinMaxGradient(a, b);
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Box; sh.scale = new Vector3(S * 2.0f, S * 0.15f, S * 0.3f);
        Velocity(ps, wind * speed, wind * speed * 1.5f);
        Rate(ps, rate * k);
        var rot = ps.rotationOverLifetime; rot.enabled = true; rot.z = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);
        var colL = ps.colorOverLifetime; colL.enabled = true;
        var g = new Gradient();
        g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                  new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) });
        colL.color = g;
    }

    // ------------------------------------------------------------------ buildings: drips (rain) / snow caps (snow)
    private void BuildBuildingEffects(Material particleMat, float k)
    {
        var buildings = new List<GameObject>();
        int tileCount = 0;
        foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
        {
            if (root == null) continue;
            if (root.name.StartsWith("TileBuilding_")) { buildings.Add(root); tileCount++; }
            else CollectDecor(root.transform, 0, buildings);
        }
        Debug.Log("[WeatherFx] building effects: " + tileCount + " player buildings (TileBuilding_*) + " + (buildings.Count - tileCount) + " scenery buildings (name contains " + string.Join("/", DecorNames) + ").");

        var grounds = new List<Transform>();
        if (kind == WeatherKind.Snow)
            foreach (GameObject root in UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects())
                if (root != null) CollectGround(root.transform, 0, grounds);

        if (kind == WeatherKind.Snow)
        {
            // the look is set on a material (Mat_Snow, shader Bunkapoly/SnowOverlay) assigned to CardVfxManager > Snow Material
            // the 3D scene keeps a switched-off CardVfxManager just for its settings: look there too
            CardVfxManager cvm = Object.FindFirstObjectByType<CardVfxManager>(FindObjectsInactive.Include);
            Material given = cvm != null ? cvm.snowMaterial : null;
            if (given != null) capMat = new Material(given);       // a copy, so the asset itself is never changed
            else
            {
                Shader sh = Shader.Find("Bunkapoly/SnowOverlay");
                if (sh == null) Debug.LogWarning("[WeatherFx] Shader 'Bunkapoly/SnowOverlay' not found - put Shaders/SnowOverlay.shader in the project. No snow on buildings.");
                else
                {
                    capMat = new Material(sh);
                    capMat.SetFloat("_Inflate", Mathf.Max(0.002f, S * 0.0012f));
                    Debug.Log("[WeatherFx] No Snow Material assigned on CardVfxManager - using defaults. Make a Material with shader Bunkapoly/SnowOverlay and drag it into Snow Material to adjust the snow.");
                }
            }
            if (capMat != null) capMat.SetFloat("_Amount", 0f);
        }

        if (kind == WeatherKind.Snow) foreach (Transform g in grounds) AddGroundSnow(g);

        foreach (GameObject b in buildings)
        {
            var rends = new List<Renderer>();
            foreach (Renderer r in b.GetComponentsInChildren<Renderer>())
                if (r != null && !(r is ParticleSystemRenderer) && !(r is LineRenderer)) rends.Add(r);
            if (rends.Count == 0) continue;

            Bounds all = rends[0].bounds;
            foreach (Renderer r in rends) all.Encapsulate(r.bounds);

            if (kind == WeatherKind.Snow)
            {
                AddSnowTo(b, rends);
            }
            else
            {
                // drops dripping from the eaves
                var ps = NewSystem("Drip", particleMat, 56);
                ps.transform.position = new Vector3(all.center.x, all.min.y + all.size.y * 0.55f, all.center.z);
                ps.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
                main.startLifetime = 0.7f; main.startSpeed = 0f; main.maxParticles = 80;
                main.startSize = new ParticleSystem.MinMaxCurve(S * 0.0025f, S * 0.0042f);
                main.startColor = new Color(0.78f, 0.9f, 1f, 0.85f);
                main.gravityModifier = Mathf.Max(0.5f, S * 0.05f);
                main.simulationSpace = ParticleSystemSimulationSpace.World;
                var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Rectangle;
                sh.scale = new Vector3(all.size.x * 0.85f, all.size.z * 0.85f, 1f);
                Rate(ps, 6f * k);
                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.02f; r.lengthScale = 1f; r.cameraVelocityScale = 0f;
                drips.Add(new Drip { building = b, ps = ps });
            }
        }

        AddCharacterEffects(particleMat, k);
    }

    // ------------------------------------------------------------------ players: snow piles on them / rain drips off them
    private void AddCharacterEffects(Material particleMat, float k)
    {
        var roots = new HashSet<GameObject>();
        foreach (var c in Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None)) if (c != null) roots.Add(c.gameObject);
        foreach (var c in Object.FindObjectsByType<PlayerControl>(FindObjectsSortMode.None)) if (c != null) roots.Add(c.gameObject);
        foreach (var c in Object.FindObjectsByType<BrawlPlayer>(FindObjectsSortMode.None)) if (c != null) roots.Add(c.gameObject);
        foreach (var c in Object.FindObjectsByType<TrainingDummy>(FindObjectsSortMode.None)) if (c != null) roots.Add(c.gameObject);

        int n = 0;
        foreach (GameObject p in roots)
        {
            var rends = new List<Renderer>();
            foreach (Renderer r in p.GetComponentsInChildren<Renderer>())
                if (r != null && r.enabled && (r is SkinnedMeshRenderer || r is MeshRenderer) && r.gameObject.name != "SnowOverlay") rends.Add(r);
            if (rends.Count == 0) continue;
            Bounds all = rends[0].bounds;
            foreach (Renderer r in rends) all.Encapsulate(r.bounds);

            if (kind == WeatherKind.Snow)
            {
                AddSnowTo(p, rends, CharacterSnowThickness);
            }
            else
            {
                // a few drops running off the head and shoulders, following the player around
                var ps = NewSystem("PlayerDrip", particleMat, 56);
                ps.transform.SetParent(p.transform, false);
                ps.transform.position = new Vector3(all.center.x, all.max.y - all.size.y * 0.15f, all.center.z);
                ps.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                var main = ps.main; main.duration = total; main.loop = false; main.playOnAwake = false;
                main.startLifetime = 0.5f; main.startSpeed = 0f; main.maxParticles = 40;
                float sz = Mathf.Max(0.004f, all.size.y * 0.012f);
                main.startSize = new ParticleSystem.MinMaxCurve(sz * 0.6f, sz);
                main.startColor = new Color(0.78f, 0.9f, 1f, 0.85f);
                main.gravityModifier = 1f;
                main.simulationSpace = ParticleSystemSimulationSpace.World;   // drops stay behind when the player runs
                var sh = ps.shape; sh.enabled = true; sh.shapeType = ParticleSystemShapeType.Rectangle;
                sh.scale = new Vector3(all.size.x * 0.6f, all.size.z * 0.6f, 1f);
                Rate(ps, 8f * k);
                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.Stretch; r.velocityScale = 0.02f; r.lengthScale = 1f; r.cameraVelocityScale = 0f;
                drips.Add(new Drip { building = p, ps = ps });
            }
            n++;
        }
        Debug.Log("[WeatherFx] " + (kind == WeatherKind.Snow ? "snow on " : "rain drips on ") + n + " players.");
    }



    private bool IsGroundName(string n)
    {
        n = n.ToLowerInvariant();
        foreach (string w in GroundNames) if (!string.IsNullOrEmpty(w) && n.Contains(w)) return true;
        return false;
    }

    private bool IsDecorName(string n)
    {
        if (IsGroundName(n)) return false;
        n = n.ToLowerInvariant();
        foreach (string w in DecorNames) if (!string.IsNullOrEmpty(w) && n.Contains(w)) return true;
        return false;
    }

    private void CollectGround(Transform t, int depth, List<Transform> outList)
    {
        string n = t.name.ToLowerInvariant();
        foreach (string w in GroundNames)
            if (!string.IsNullOrEmpty(w) && n.Contains(w)) { outList.Add(t); break; }
        if (depth >= 6) return;
        for (int i = 0; i < t.childCount; i++) CollectGround(t.GetChild(i), depth + 1, outList);
    }

    private bool SkipGround(string n)
    {
        n = n.ToLowerInvariant();
        foreach (string w in GroundSkipNames) if (!string.IsNullOrEmpty(w) && n.StartsWith(w)) return true;
        return false;
    }

    private bool UnderDecor(Transform r, Transform stopAt)
    {
        for (Transform t = r; t != null && t != stopAt; t = t.parent)
            if (IsDecorName(t.name) || t.name.StartsWith("TileBuilding_")) return true;
        return false;
    }

    private void AddGroundSnow(Transform g)
    {
        if (capMat == null) return;
        var bm = new Material(capMat);
        if (bm.HasProperty("_Coverage")) bm.SetFloat("_Coverage", bm.GetFloat("_Coverage") * GroundCoverageScale);
        if (bm.HasProperty("_Patchiness")) bm.SetFloat("_Patchiness", Mathf.Max(bm.GetFloat("_Patchiness"), GroundPatchiness));
        if (bm.HasProperty("_Inflate")) { if (AutoThickness) bm.SetFloat("_Inflate", Mathf.Max(0.0004f, S * GroundThicknessOfBoard)); bm.SetFloat("_NoiseScale", 6f / Mathf.Max(0.01f, S)); }
        snowMats.Add(new SnowMat { m = bm, off = Random.value * SnowStagger * 0.5f });
        int n = 0;
        foreach (MeshRenderer r in g.GetComponentsInChildren<MeshRenderer>())
        {
            if (r == null || !r.enabled || r.gameObject.name == "SnowOverlay" || UnderDecor(r.transform, g) || SkipGround(r.gameObject.name)) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var go = new GameObject("SnowOverlay");
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var omr = go.AddComponent<MeshRenderer>();
            var mats = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
            for (int mi = 0; mi < mats.Length; mi++) mats[mi] = bm;
            omr.sharedMaterials = mats;
            omr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            omr.receiveShadows = false;
            overlays.Add(go);
            n++;
        }
        Debug.Log("[WeatherFx] ground snow on '" + g.name + "': " + n + " meshes.");
    }


    // snow overlay copies for the given renderers; the whole object gets its own snow amount
    private void AddSnowTo(GameObject b, List<Renderer> rends, float thickness = -1f)
    {
        if (thickness < 0f) thickness = SnowThickness;
        if (capMat == null) return;
        // keep the nearest level of detail visible so the snow always sits on what you see
        foreach (LODGroup lg in b.GetComponentsInChildren<LODGroup>())
            if (lg != null) { lg.ForceLOD(0); forcedLods.Add(lg); }
        var bm = new Material(capMat);                       // every building has its own snow amount
        if (AutoThickness && rends.Count > 0)
        {
            Bounds bb = rends[0].bounds; foreach (Renderer rr in rends) bb.Encapsulate(rr.bounds);
            float h = Mathf.Max(bb.size.y, 0.01f), wide = Mathf.Max(bb.size.x, bb.size.z, 0.01f);
            bm.SetFloat("_Inflate", Mathf.Max(0.0004f, h * thickness));
            bm.SetFloat("_NoiseScale", 5f / wide);                 // lumps are a fraction of the building size
        }
        snowMats.Add(new SnowMat { m = bm, off = Random.value * SnowStagger });
        var skip = new HashSet<Renderer>();
        foreach (LODGroup lg in b.GetComponentsInChildren<LODGroup>())
        {
            LOD[] lods = lg.GetLODs();
            for (int li = 1; li < lods.Length; li++)
                foreach (Renderer lr in lods[li].renderers) if (lr != null) skip.Add(lr);
        }
        foreach (Renderer r in rends)
        {
            if (r is SkinnedMeshRenderer smr)
            {
                // animated characters: a second skinned copy on the same bones, so the snow moves with the body
                if (smr.sharedMesh == null || skip.Contains(r)) continue;
                var sgo = new GameObject("SnowOverlay");
                sgo.transform.SetParent(smr.transform, false);
                var osmr = sgo.AddComponent<SkinnedMeshRenderer>();
                osmr.sharedMesh = smr.sharedMesh;
                osmr.bones = smr.bones;
                osmr.rootBone = smr.rootBone;
                osmr.localBounds = smr.localBounds;
                var smats = new Material[Mathf.Max(1, smr.sharedMesh.subMeshCount)];
                for (int mi = 0; mi < smats.Length; mi++) smats[mi] = bm;
                osmr.sharedMaterials = smats;
                osmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                osmr.receiveShadows = false;
                sgo.AddComponent<SnowOverlaySync>().source = smr;   // hidden when the body is hidden
                overlays.Add(sgo);
                continue;
            }
            var mr = r as MeshRenderer;
            if (mr == null || skip.Contains(r)) continue;
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;
            var go = new GameObject("SnowOverlay");
            go.transform.SetParent(r.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
            var omr = go.AddComponent<MeshRenderer>();
            var mats = new Material[Mathf.Max(1, mf.sharedMesh.subMeshCount)];
            for (int mi = 0; mi < mats.Length; mi++) mats[mi] = bm;
            omr.sharedMaterials = mats;
            omr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            omr.receiveShadows = false;
            overlays.Add(go);
        }
    }

    /// <summary>Scenery buildings (the pagodas, temples...) are found by a word in their name. Add your own words here.</summary>
    public static string[] DecorNames = { "pagoda", "torii", "lantern", "platform", "house", "shrine", "temple", "tower", "castle", "palace",
                                          "statue", "gobujokyo", "konpira", "misshakukongo", "naraen",
                                          "kneelsoldier", "hz026", "hz046", "kf006", "guardianlion" };   // China: kneeling soldiers, storehouses, towers

    private void CollectDecor(Transform t, int depth, List<GameObject> outList)
    {
        string n = t.name.ToLowerInvariant();
        if (t.GetComponent<ParticleSystem>() == null && !n.StartsWith("tilebuilding_") && !IsGroundName(n))
        {
            foreach (string w in DecorNames)
            {
                if (string.IsNullOrEmpty(w) || !n.Contains(w)) continue;
                Renderer[] rs = t.GetComponentsInChildren<Renderer>();
                if (rs.Length == 0) break;
                Bounds b = rs[0].bounds; foreach (Renderer r in rs) b.Encapsulate(r.bounds);
                if (b.size.x < S * 0.35f && b.size.z < S * 0.35f) { outList.Add(t.gameObject); return; }   // a building, not the whole level
                break;
            }
        }
        if (depth >= 6) return;
        for (int i = 0; i < t.childCount; i++) CollectDecor(t.GetChild(i), depth + 1, outList);
    }

    // ------------------------------------------------------------------ helpers
    private ParticleSystem NewSystem(string name, Material mat, int order)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);   // it auto-plays when added: stop it before changing Duration
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.sharedMaterial = mat;
        r.sortingOrder = order;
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
        e.rateOverTime = new ParticleSystem.MinMaxCurve(perSecond, env);   // ramps in, stays, ramps out
    }

    private void Start()
    {
        foreach (ParticleSystem ps in GetComponentsInChildren<ParticleSystem>(true))
        {
            if (ps.name == "Splash") continue;      // sub emitters are started by the rain
            ps.Play(true);
        }
    }

    // ------------------------------------------------------------------ run
    private void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(elapsed / total);
        float e = env.Evaluate(t);

        UpdateLight(e);
        if (ambience != null)
        {
            ambience.volume = Mathf.Clamp01(ambienceTarget * e) * SfxScale();
        }
        UpdateBuildings(t);
        if (thunder && e > 0.5f) UpdateLightning();

        if (elapsed >= total + 6f + (kind == WeatherKind.Snow && snowMats.Count > 0 ? SnowMeltSeconds : 0f)) Destroy(gameObject);
    }

    private void LateUpdate()
    {
        // runs after DayNightCycle.Update has set the sun for this frame
        if (dayNight && lightFound && sun != null) sun.intensity *= pendingMult;
    }

    private float flashMult = 1f;

    private void UpdateLight(float e)
    {
        if (!lightFound) return;
        float dim = Mathf.Lerp(1f, 1f - 0.6f * darkness, e);
        if (kind == WeatherKind.Snow) dim = Mathf.Lerp(1f, 1f - 0.3f * darkness, e);   // snow stays bright
        if (sun == null) return;
        if (dayNight) { pendingMult = dim * flashMult; sun.color = Color.Lerp(baseColor, tintColor, e * Mathf.Clamp01(darkness + 0.3f)); return; }
        sun.intensity = baseIntensity * dim * flashMult;
        sun.color = Color.Lerp(baseColor, tintColor, e * Mathf.Clamp01(darkness + 0.3f));
    }

    private void UpdateBuildings(float t)
    {
        // snow: starts late, piles up slowly (slow at first, then more), each building at its own pace, melts at the end
        foreach (SnowMat sm in snowMats)
        {
            if (sm.m == null) continue;
            float g = Mathf.Clamp01((t - SnowStart - sm.off) / Mathf.Max(0.05f, SnowGrow));
            g = g * g * (3f - 2f * g);
            g = Mathf.Pow(g, 1.6f);                                   // slow start
            float melt = 1f - Mathf.Clamp01((elapsed - total * SnowMeltStart - sm.off * total * 0.3f) / Mathf.Max(1f, SnowMeltSeconds));   // slow, even melting
            sm.m.SetFloat("_Amount", g * melt);
        }
        for (int i = drips.Count - 1; i >= 0; i--)
        {
            Drip d = drips[i];
            if (d.building == null || d.ps == null)
            {
                if (d.ps != null) Destroy(d.ps.gameObject);
                drips.RemoveAt(i);
            }
        }
    }

    private void UpdateLightning()
    {
        // flash of light: flash - gap - flash
        flashMult = 1f;
        if (flashLeft > 0f)
        {
            flashLeft -= Time.unscaledDeltaTime;
            flashMult = (flashStep % 2 == 0) ? 3.6f : 1f;
            if (flashLeft <= 0f && flashStep < 2) { flashStep++; flashLeft = 0.06f; }
        }
        else
        {
            nextBolt -= Time.unscaledDeltaTime;
            if (nextBolt <= 0f)
            {
                flashStep = 0; flashLeft = 0.07f;
                nextBolt = Random.Range(2.2f, 5.0f);
                ShowBolt();
                thunderIn = Random.Range(0.3f, 1.1f);     // thunder follows the flash
            }
        }

        // the bolt itself
        if (bolt != null)
        {
            if (boltLeft > 0f)
            {
                boltLeft -= Time.unscaledDeltaTime;
                float a = Mathf.Clamp01(boltLeft / 0.22f);
                Color c = new Color(0.85f, 0.92f, 1f, a);
                bolt.startColor = c; bolt.endColor = c;
                if (boltLeft <= 0f) bolt.positionCount = 0;
            }
        }

        if (thunderIn >= 0f)
        {
            thunderIn -= Time.unscaledDeltaTime;
            if (thunderIn < 0f)
            {
                thunderIn = -1f;
                if (clip != null)
                {
                    Vector3 at = Camera.main != null ? Camera.main.transform.position : center;
                    AudioSource.PlayClipAtPoint(clip, at, SfxScale());
                }
                ScreenShake.Play(0.3f, 0.5f, 18f);       // a short rumble
            }
        }
    }

    private void ShowBolt()
    {
        if (bolt == null) return;
        Vector3 top = center + new Vector3(Random.Range(-0.7f, 0.7f) * S, S * 1.15f, Random.Range(-0.7f, 0.7f) * S);
        Vector3 bottom = new Vector3(top.x + Random.Range(-0.15f, 0.15f) * S, groundY, top.z + Random.Range(-0.15f, 0.15f) * S);
        int n = 16;
        bolt.positionCount = n + 1;
        for (int i = 0; i <= n; i++)
        {
            float u = i / (float)n;
            Vector3 p = Vector3.Lerp(top, bottom, u);
            if (i > 0 && i < n) p += new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)) * (S * 0.035f);
            bolt.SetPosition(i, p);
        }
        bolt.startWidth = S * 0.012f; bolt.endWidth = S * 0.004f;
        boltLeft = 0.22f;
    }

    private void OnDestroy()
    {
        if (lightFound && sun != null) { if (!dayNight) sun.intensity = baseIntensity; sun.color = baseColor; }
        foreach (GameObject o in overlays) if (o != null) Destroy(o);
        foreach (Drip d in drips) if (d.ps != null) Destroy(d.ps.gameObject);   // player drips live on the players, not under this object
        foreach (LODGroup lg in forcedLods) if (lg != null) lg.ForceLOD(-1);
        foreach (SnowMat sm in snowMats) if (sm.m != null) Destroy(sm.m);
        if (capMat != null) Destroy(capMat);
        if (inst == this) inst = null;
        BgmDucker.Unduck();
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

/// <summary>Keeps a snow overlay hidden whenever the renderer it copies is hidden (knocked-out or swapped players).</summary>
public class SnowOverlaySync : MonoBehaviour
{
    public Renderer source;
    private Renderer me;
    private void Awake() { me = GetComponent<Renderer>(); }
    private void LateUpdate()
    {
        if (me == null) return;
        bool show = source != null && source.enabled && source.gameObject.activeInHierarchy;
        if (me.enabled != show) me.enabled = show;
    }
}
