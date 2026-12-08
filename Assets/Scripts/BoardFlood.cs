using UnityEngine;

/// <summary>
/// Tsunami: a real wave of water rolls over the WHOLE board AND the area around it, floods everything, rocks for a while and drains away.
/// Nothing to place in the scene: CardVfxManager starts it for entries that have "Flood Seconds" above 0.
/// The sea surface is a mesh animated by code (wave front, crest foam, swell) with a generated, scrolling water texture (two layers),
/// so there is no model or texture to import. The entry's Particle System prefab (optional) is used as SPLASH along the wave front.
/// The wave comes from the far side of the screen and rolls towards the camera.
/// </summary>
public class BoardFlood : MonoBehaviour
{
    private static BoardFlood inst;
    private static Texture2D waterTex;

    private const int N = 110;                // grid cells per side
    private Mesh mesh, mesh2;
    private Transform layer2;
    private Vector3[] verts;
    private Vector2[] uv1, uv2;
    private Color[] cols, cols2;
    private Vector2 dirU, dirV;               // wave travel direction and the side direction (world X,Z)
    private Vector3 center;
    private float half, size, depth, total, surfaceY, elapsed, W;
    private Color baseCol;
    private ParticleSystem[] splashes;
    private bool useShader;

    /// <param name="seconds">How long everything lasts (wave in, flood, drain).</param>
    /// <param name="depthFrac">Water depth as a share of the board width. 0.03 = shallow, 0.06 = deep.</param>
    /// <param name="heightOffset">Raise / lower the water in world units.</param>
    /// <param name="areaScale">How far the water reaches: 1 = just the board, 3 = the board and a lot of land around it.</param>
    public static void Play(float seconds, float depthFrac, float heightOffset, Color color,
                            float areaScale = 3f, ParticleSystem splashPrefab = null, int splashCount = 14, float splashScale = 1f,
                            Material waterMaterial = null)
    {
        if (seconds <= 0f) return;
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
        if (!any) { Debug.LogWarning("[BoardFlood] No tiles found - flood skipped."); return; }

        var go = new GameObject("BoardFlood");
        inst = go.AddComponent<BoardFlood>();
        inst.Init(min, max, sumY / n, seconds, depthFrac, heightOffset, color, Mathf.Max(1.2f, areaScale), splashPrefab, splashCount, splashScale, waterMaterial);
    }

    private void Init(Vector3 min, Vector3 max, float avgY, float seconds, float depthFrac, float heightOffset, Color color,
                      float areaScale, ParticleSystem splashPrefab, int splashCount, float splashScale, Material waterMaterial)
    {
        center = (min + max) * 0.5f;
        size = Mathf.Max(max.x - min.x, max.z - min.z);
        half = size * 0.5f * areaScale;
        W = Mathf.Min(1f, 1.45f / areaScale);       // keeps the wave front the same thickness in the world, however big the area
        depth = Mathf.Max(0.001f, depthFrac) * size;
        surfaceY = avgY + heightOffset + size * 0.004f;
        total = Mathf.Max(2f, seconds);
        baseCol = color.a <= 0f ? new Color(0.12f, 0.5f, 0.8f, 0.85f) : color;

        Vector3 f = Vector3.forward;
        Camera cam = Camera.main;
        if (cam != null) f = cam.transform.forward;
        f.y = 0f;
        if (f.sqrMagnitude < 0.0001f) f = Vector3.forward;
        f.Normalize();
        dirU = new Vector2(-f.x, -f.z);              // far side -> towards the camera
        dirV = new Vector2(-dirU.y, dirU.x);

        transform.position = new Vector3(center.x, surfaceY, center.z);

        int vc = (N + 1) * (N + 1);
        verts = new Vector3[vc];
        cols = new Color[vc]; cols2 = new Color[vc];
        uv1 = new Vector2[vc]; uv2 = new Vector2[vc];
        var tris = new int[N * N * 6];
        int ti = 0;
        for (int z = 0; z <= N; z++)
            for (int x = 0; x <= N; x++)
            {
                int i = z * (N + 1) + x;
                if (x < N && z < N)
                {
                    int a = i, b = i + 1, c = i + (N + 1), d = i + (N + 1) + 1;
                    tris[ti++] = a; tris[ti++] = c; tris[ti++] = b;
                    tris[ti++] = b; tris[ti++] = c; tris[ti++] = d;
                }
            }

        if (waterTex == null) waterTex = MakeWaterTexture();

        // the realistic water shader (Bunkapoly/FloodWater) if it is there, otherwise the simple generated water
        Material shaderMat = null;
        if (waterMaterial != null && waterMaterial.shader != null && waterMaterial.shader.isSupported) shaderMat = new Material(waterMaterial);
        else
        {
            Shader sh = Shader.Find("Bunkapoly/FloodWater");
            if (sh != null && sh.isSupported) shaderMat = new Material(sh);
        }
        useShader = shaderMat != null;
        if (useShader) SetupShaderMaterial(shaderMat);

        mesh = NewMesh(tris);
        MakeRenderer(gameObject, mesh, 50, useShader ? shaderMat : MakeSpriteMat());
        if (!useShader)
        {
            mesh2 = NewMesh(tris);
            var l2 = new GameObject("Layer2");
            l2.transform.SetParent(transform, false);
            l2.transform.localPosition = new Vector3(0f, size * 0.0016f, 0f);
            layer2 = l2.transform;
            MakeRenderer(l2, mesh2, 51, MakeSpriteMat());
        }

        // splash particles along the crest
        if (splashPrefab != null && splashCount > 0)
        {
            splashes = new ParticleSystem[splashCount];
            for (int j = 0; j < splashCount; j++)
            {
                ParticleSystem ps = Instantiate(splashPrefab, transform);
                ps.transform.localScale *= Mathf.Max(0.01f, splashScale);
                var main = ps.main; main.loop = true;
                ps.Play(true);
                var em = ps.emission; em.enabled = false;
                splashes[j] = ps;
            }
        }
        Step(0f);
    }

    private Mesh NewMesh(int[] tris)
    {
        var m = new Mesh { name = "FloodMesh" };
        m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        m.vertices = verts;
        m.uv = new Vector2[verts.Length];
        m.triangles = tris;
        m.MarkDynamic();
        return m;
    }

    private static void SetupShaderMaterial(Material m)
    {
        var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
        bool opaque = urp != null && urp.supportsCameraOpaqueTexture;
        bool depthTex = urp != null && urp.supportsCameraDepthTexture;
        m.SetFloat("_UseRefraction", opaque ? 1f : 0f);
        m.SetFloat("_UseDepth", depthTex ? 1f : 0f);
        if (!opaque || !depthTex)
            Debug.LogWarning("[BoardFlood] For the best water turn ON 'Depth Texture' and 'Opaque Texture' in your URP Asset (Project Settings > Graphics). Using a simpler look for now.");
    }

    private static Material MakeSpriteMat()
    {
        var mat = new Material(Shader.Find("Sprites/Default"));   // unlit + transparent + vertex colours, always available
        mat.mainTexture = waterTex;
        return mat;
    }

    private void MakeRenderer(GameObject go, Mesh m, int order, Material mat)
    {
        var mf = go.AddComponent<MeshFilter>(); mf.sharedMesh = m;
        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.sharedMaterial = mat;
        mr.sortingOrder = order;
    }

    /// <summary>Tileable water texture: bright, thin, moving-looking "caustic" lines on a soft blue-white base.</summary>
    private static Texture2D MakeWaterTexture()
    {
        const int T = 256;
        var tex = new Texture2D(T, T, TextureFormat.RGBA32, true);
        tex.wrapMode = TextureWrapMode.Repeat;
        tex.filterMode = FilterMode.Bilinear;
        var px = new Color32[T * T];
        float tau = Mathf.PI * 2f;
        for (int y = 0; y < T; y++)
            for (int x = 0; x < T; x++)
            {
                float fx = x / (float)T, fy = y / (float)T;
                float a = Mathf.Sin(tau * (3 * fx + 2 * fy) + 1.3f);
                float b = Mathf.Sin(tau * (-2 * fx + 4 * fy) + 0.4f);
                float c = Mathf.Sin(tau * (5 * fx - 3 * fy) + 2.1f);
                float d = Mathf.Sin(tau * (1 * fx + 6 * fy) + 4.2f);
                float r = (R(a + b) + R(b + c) + R(c + d) + R(d + a)) * 0.25f;   // ridges of 4 crossing wave systems
                float line = Mathf.Pow(r, 4f);                                     // thin bright lines
                float soft = 0.5f + 0.25f * Mathf.Sin(tau * (2 * fx + fy)) * Mathf.Sin(tau * (fx - 2 * fy));
                float v = Mathf.Clamp01(0.55f + soft * 0.25f + line * 0.7f);
                byte g = (byte)(v * 255f);
                px[y * T + x] = new Color32(g, g, 255, 255);
            }
        tex.SetPixels32(px);
        tex.Apply(true);
        return tex;
    }
    private static float R(float s) { return 1f - Mathf.Abs(Mathf.Sin(s)); }

    private void Update()
    {
        elapsed += Time.unscaledDeltaTime;
        if (elapsed >= total) { Destroy(gameObject); return; }
        Step(elapsed);
    }

    private static float S(float x) { x = Mathf.Clamp01(x); return x * x * (3f - 2f * x); }

    private void Step(float time)
    {
        float t = time / total;
        float front = Mathf.Lerp(-1.3f, 1.35f, S(t / 0.4f));             // wave front crosses the whole area
        float env = t < 0.72f ? 1f : 1f - S((t - 0.72f) / 0.28f);        // stays, then drains away
        float rise = S(t / 0.08f);
        float tile = size * 0.22f;
        float k = 1f / W;                                                 // ripple frequency compensation for a bigger area

        for (int z = 0; z <= N; z++)
            for (int x = 0; x <= N; x++)
            {
                int i = z * (N + 1) + x;
                float u = (x / (float)N) * 2f - 1f;
                float v = (z / (float)N) * 2f - 1f;
                float lx = u * half, lz = v * half;
                float wu = u * dirU.x + v * dirU.y;                     // distance along the wave direction
                float wv = u * dirV.x + v * dirV.y;                     // distance across it

                float s = front - wu;                                   // > 0 = behind the front (water is here)
                float body = S(s / (0.3f * W));
                float cr = (s - 0.07f * W) / (0.11f * W);
                float crest = Mathf.Exp(-cr * cr) * (1f - S((front - 1.15f) / 0.2f));
                float ripple = Mathf.Sin(wu * 14f * k + time * 3.1f) * Mathf.Sin(wv * 11f * k - time * 2.3f) + 0.5f * Mathf.Sin(wv * 20f * k + time * 4f);
                float surge = 0.07f * Mathf.Sin(time * 1.4f) * body;

                float y = depth * (body * (0.62f + 0.16f * ripple + surge) + crest * 2.4f);
                y *= env;
                y -= (1f - env) * depth * 0.4f;
                verts[i] = new Vector3(lx, y, lz);

                float edge = 1f - S((Mathf.Max(Mathf.Abs(u), Mathf.Abs(v)) - 0.86f) / 0.14f);   // soft outer edge of the sea
                float a = baseCol.a * S((s + 0.04f * W) / (0.12f * W)) * S(env * 3f) * rise * edge;
                float foam = Mathf.Clamp01(crest * 1.3f + Mathf.Max(0f, ripple) * 0.1f);
                Color c = Color.Lerp(baseCol, Color.white, foam);
                c.a = Mathf.Clamp01(a + foam * 0.15f * S(s / (0.1f * W)) * edge);
                if (useShader) cols[i] = new Color(foam, 0f, 0f, Mathf.Clamp01(a + foam * 0.1f * edge));   // red = crest foam, alpha = visibility
                else cols[i] = c;
                if (!useShader) cols2[i] = new Color(1f, 1f, 1f, c.a * 0.38f);

                uv1[i] = new Vector2(lx / tile + time * 0.035f, lz / tile + time * 0.022f);
                uv2[i] = new Vector2(lx / (tile * 0.62f) - time * 0.03f + 0.37f, lz / (tile * 0.62f) + time * 0.045f + 0.11f);
            }

        mesh.vertices = verts; mesh.colors = cols;
        if (useShader) { mesh.RecalculateNormals(); }
        else { mesh.uv = uv1; }
        mesh.RecalculateBounds();
        if (!useShader && mesh2 != null) { mesh2.vertices = verts; mesh2.colors = cols2; mesh2.uv = uv2; mesh2.RecalculateBounds(); }

        if (splashes != null)
        {
            bool active = t < 0.44f && front > -1.05f && front < 1.2f;
            int cnt = splashes.Length;
            for (int j = 0; j < cnt; j++)
            {
                if (splashes[j] == null) continue;
                float vv = cnt > 1 ? (j / (float)(cnt - 1)) * 2f - 1f : 0f;
                Vector2 xz = dirU * (front * half) + dirV * (vv * half * 0.9f);
                splashes[j].transform.position = new Vector3(center.x + xz.x, surfaceY + depth * 2.2f, center.z + xz.y);
                var em = splashes[j].emission; em.enabled = active;
            }
        }
    }

    private void OnDestroy()
    {
        if (inst == this) inst = null;
        if (mesh != null) Destroy(mesh);
        if (mesh2 != null) Destroy(mesh2);
    }
}