using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Smog: covers the 3D board with a thick fog layer for the affected players.
/// It is auto-created (no setup). It sits BEHIND the normal UI (HUD, chat, buttons stay usable),
/// but in front of the game camera, so the board and tokens cannot be seen.
/// Optional: tune colour/strength in the Inspector of the "BoardFogOverlay" object at runtime, or edit defaults below.
/// </summary>
public class BoardFogOverlay : MonoBehaviour
{
    private static BoardFogOverlay instance;

    public Color fogColor = new Color(0.55f, 0.55f, 0.52f, 1f);
    [Range(0f, 1f)] public float opacity = 1f;
    public int sortingOrder = -50;   // below the HUD canvases (they use 0 and up)

    private Canvas canvas;
    private Image image;
    private Text label;
    private float target;
    private float current;

    /// <summary>Show / hide the fog. turnsLeft is shown in the text.</summary>
    public static void Set(bool on, int turnsLeft)
    {
        if (instance == null)
        {
            if (!on) return;
            var go = new GameObject("BoardFogOverlay");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<BoardFogOverlay>();
            instance.Build();
        }
        instance.target = on ? instance.opacity : 0f;
        if (instance.label != null)
            instance.label.text = on ? $"Thick smog... you cannot see the board.\n({Mathf.Max(0, turnsLeft)} turn(s) left)" : "";
    }

    private void Build()
    {
        canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = sortingOrder;

        var imgGo = new GameObject("Fog", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imgGo.transform.SetParent(transform, false);
        var rt = (RectTransform)imgGo.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        image = imgGo.GetComponent<Image>();
        image.raycastTarget = false;
        image.color = new Color(fogColor.r, fogColor.g, fogColor.b, 0f);
        imgGo.AddComponent<KeepSquareUI>();   // stop RoundedUIStyler from rounding the full-screen fog

        var txtGo = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        txtGo.transform.SetParent(transform, false);
        var trt = (RectTransform)txtGo.transform;
        trt.anchorMin = new Vector2(0.2f, 0.4f); trt.anchorMax = new Vector2(0.8f, 0.6f);
        trt.offsetMin = trt.offsetMax = Vector2.zero;
        label = txtGo.GetComponent<Text>();
        label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        label.alignment = TextAnchor.MiddleCenter;
        label.fontSize = 34;
        label.color = new Color(1f, 1f, 1f, 0.9f);
        label.raycastTarget = false;
    }

    private void Update()
    {
        if (image == null) return;
        current = Mathf.MoveTowards(current, target, Time.unscaledDeltaTime * 1.2f);
        float wobble = current > 0.01f ? Mathf.Sin(Time.unscaledTime * 0.8f) * 0.03f : 0f;
        var c = fogColor; c.a = Mathf.Clamp01(current + wobble);
        image.color = c;
        if (label != null)
        {
            var lc = label.color; lc.a = Mathf.Clamp01(current) * 0.9f; label.color = lc;
        }
        image.enabled = current > 0.001f;
        if (label != null) label.enabled = current > 0.001f;
    }
}