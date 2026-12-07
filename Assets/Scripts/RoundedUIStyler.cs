using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Gives every rectangular UI panel / button rounded corners, in every scene, with no setup.
/// It builds one rounded 9-slice sprite in code and applies it to flat-coloured Images
/// (Images without a sprite, or with Unity's default "Background" / "UISprite").
/// Panels that are created later at runtime (trade rows, end card ...) are picked up automatically.
///
/// Optional: add this component to any object in a scene to change the settings for that scene.
/// To keep one Image square, add the component "KeepSquareUI" (below) to it.
/// </summary>
[DefaultExecutionOrder(32000)]
public class RoundedUIStyler : MonoBehaviour
{
    [Header("Corner Radius (pixels at the 1920x1080 reference size)")]
    public int cornerRadius = 18;
    [Tooltip("Ignore Images smaller than this (thin lines, borders, dots).")]
    public float minSize = 36f;
    [Tooltip("Skip Images that cover almost the whole screen (dim overlays).")]
    public bool skipFullScreenOverlays = true;

    private static RoundedUIStyler instance;
    private static readonly Dictionary<int, Sprite> spriteCache = new Dictionary<int, Sprite>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoCreate()
    {
        if (instance != null) return;
        RoundedUIStyler existing = FindAnyObjectByType<RoundedUIStyler>();
        if (existing != null) { instance = existing; return; }

        GameObject go = new GameObject("RoundedUIStyler (auto)");
        DontDestroyOnLoad(go);
        instance = go.AddComponent<RoundedUIStyler>();
    }

    private void Awake()
    {
        if (instance != null && instance != this)
        {
            // a scene-placed one wins over the auto-created one
            if (instance.name.Contains("(auto)")) Destroy(instance.gameObject);
            else { Destroy(gameObject); return; }
        }
        instance = this;
    }

    // Runs in LateUpdate with the LAST execution order: after every other script has created / switched on its
    // panels this frame, but before the canvas is rebuilt and drawn. So no panel is ever drawn with sharp
    // corners for even one frame (that was the flicker; the old version only scanned twice per second).
    private void LateUpdate()
    {
        ScanAll();
    }

    private void OnEnable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
    }

    private void OnDisable()
    {
        UnityEngine.SceneManagement.SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
    {
        ScanAll();
    }

    public void ScanAll()
    {
        Sprite rounded = GetRoundedSprite(cornerRadius);
        Image[] images = FindObjectsByType<Image>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        foreach (Image img in images)
        {
            if (!ShouldRound(img, rounded)) continue;
            Apply(img, rounded);
        }
    }

    private bool ShouldRound(Image img, Sprite rounded)
    {
        if (img == null || img.sprite == rounded) return false;
        if (img.GetComponent<KeepSquareUI>() != null) return false;

        // only flat colour rectangles
        Sprite sp = img.sprite;
        bool flat = sp == null || sp.name == "Background" || sp.name == "UISprite";
        if (!flat) return false;
        if (img.type != Image.Type.Simple && img.type != Image.Type.Sliced) return false;
        if (img.color.a < 0.02f) return false;

        // not parts of sliders / scrollbars / toggles / dropdown arrows
        if (img.GetComponentInParent<Slider>() != null) return false;
        if (img.GetComponentInParent<Scrollbar>() != null) return false;
        if (img.GetComponentInParent<Toggle>() != null && img.GetComponent<Button>() == null) return false;

        RectTransform rt = img.rectTransform;
        Rect r = rt.rect;
        if (r.width < minSize || r.height < minSize) return false;

        if (skipFullScreenOverlays)
        {
            Canvas c = img.canvas;
            if (c != null)
            {
                RectTransform crt = c.rootCanvas.transform as RectTransform;
                if (crt != null && r.width >= crt.rect.width * 0.92f && r.height >= crt.rect.height * 0.92f) return false;
            }
        }
        return true;
    }

    private static void Apply(Image img, Sprite rounded)
    {
        img.sprite = rounded;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1f;
    }

    // ------------------------------------------------------------------
    //  Rounded 9-slice sprite, generated once per radius
    // ------------------------------------------------------------------
    public static Sprite GetRoundedSprite(int radius)
    {
        radius = Mathf.Clamp(radius, 2, 64);
        if (spriteCache.TryGetValue(radius, out Sprite cached) && cached != null) return cached;

        int size = radius * 2 + 4;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color32[] px = new Color32[size * size];
        float r = radius;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                // distance from the nearest inner corner point
                float cx = Mathf.Clamp(x + 0.5f, r, size - r);
                float cy = Mathf.Clamp(y + 0.5f, r, size - r);
                float d = Mathf.Sqrt((x + 0.5f - cx) * (x + 0.5f - cx) + (y + 0.5f - cy) * (y + 0.5f - cy));
                float a = Mathf.Clamp01(r - d + 0.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply();

        Sprite sp = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        sp.name = "RoundedUI_" + radius;
        spriteCache[radius] = sp;
        return sp;
    }
}

/// <summary>Put this on an Image that must stay a sharp rectangle.</summary>
public class KeepSquareUI : MonoBehaviour { }