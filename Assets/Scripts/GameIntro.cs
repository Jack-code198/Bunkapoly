using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Studio intro after Unity's splash screen: the IDK Studio picture full screen (fade in, hold, fade out),
/// then the main menu. Shown once per game start, only when the game starts in the main menu.
/// Any key / click skips it. Needs Resources/IDK_Intro (a Sprite). Starts by itself - nothing to put in a scene.
/// </summary>
public class GameIntro : MonoBehaviour
{
    const string MenuScene = "Menu";
    const string ImagePath = "IDK_Intro";
    const float FadeIn = 0.8f, Hold = 2.5f, FadeOut = 0.8f;

    static bool shown;

    // Enter Play Mode without domain reload: show it again on every Play
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetFlag() { shown = false; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (shown || SceneManager.GetActiveScene().name != MenuScene) return;
        Sprite img = Resources.Load<Sprite>(ImagePath);
        if (img == null) { Debug.LogWarning("[GameIntro] Resources/" + ImagePath + " not found (must be a Sprite)."); return; }
        shown = true;
        new GameObject("GameIntro").AddComponent<GameIntro>().Run(img);
    }

    CanvasGroup group;
    bool skip;

    void Run(Sprite img)
    {
        var canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32000;                       // above every menu
        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();      // blocks clicks on the menu underneath
        group = gameObject.AddComponent<CanvasGroup>();
        group.alpha = 1f;

        // black behind the picture (the screen is black between the splash and the picture)
        Image black = NewImage("Black", null);
        black.color = Color.black;

        // the picture: fills the screen, keeps its shape (16:9 fits exactly; other screens crop the edges)
        Image pic = NewImage("Picture", img);
        pic.preserveAspect = false;
        var fitter = pic.gameObject.AddComponent<AspectRatioFitter>();
        fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
        fitter.aspectRatio = img.rect.width / Mathf.Max(1f, img.rect.height);

        StartCoroutine(Play(pic));
    }

    Image NewImage(string n, Sprite s)
    {
        var go = new GameObject(n, typeof(RectTransform));
        go.transform.SetParent(transform, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var im = go.AddComponent<Image>();
        im.sprite = s;
        im.raycastTarget = true;
        return im;
    }

    void Update()
    {
        if (Input_AnyPressed()) skip = true;
    }

    static bool Input_AnyPressed()
    {
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        var m = UnityEngine.InputSystem.Mouse.current;
        return (k != null && k.anyKey.wasPressedThisFrame) || (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame));
#else
        return Input.anyKeyDown;
#endif
    }

    IEnumerator Play(Image pic)
    {
        // fade the picture in over black, hold, then fade everything out to the menu (unscaled time: works when paused too)
        pic.canvasRenderer.SetAlpha(0f);
        for (float t = 0f; t < FadeIn && !skip; t += Time.unscaledDeltaTime) { pic.canvasRenderer.SetAlpha(t / FadeIn); yield return null; }
        pic.canvasRenderer.SetAlpha(1f);
        for (float t = 0f; t < Hold && !skip; t += Time.unscaledDeltaTime) yield return null;
        float from = group.alpha;
        for (float t = 0f; t < FadeOut; t += Time.unscaledDeltaTime) { group.alpha = Mathf.Lerp(from, 0f, t / FadeOut); yield return null; }
        Destroy(gameObject);
    }
}
