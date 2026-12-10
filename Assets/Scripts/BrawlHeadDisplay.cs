using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The card floating above another player's head in the brawl: profile picture (framed in the player's colour),
/// name and HP bar. Created by BrawlPlayer for the other players and the bots (your own HP is at the bottom left).
/// </summary>
public class BrawlHeadDisplay : MonoBehaviour
{
    private BrawlPlayer owner;
    private Image frame, avatar, hpFill;
    private RectTransform fillRt;
    private Text nameText;
    private CanvasGroup group;
    private float shownHp = 1f, avatarRetry;
    private const float W = 240f, H = 76f, BarW = 150f;

    private static Font font;
    private static Sprite whiteSprite;

    public static BrawlHeadDisplay Create(BrawlPlayer p)
    {
        GameObject go = new GameObject("HeadDisplay (" + p.name + ")");
        BrawlHeadDisplay d = go.AddComponent<BrawlHeadDisplay>();
        d.Build(p);
        return d;
    }

    private static Sprite White()
    {
        if (whiteSprite == null)
            whiteSprite = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, Texture2D.whiteTexture.width, Texture2D.whiteTexture.height), new Vector2(0.5f, 0.5f));
        return whiteSprite;
    }

    private void Build(BrawlPlayer p)
    {
        owner = p;
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 10;
        group = gameObject.AddComponent<CanvasGroup>();
        group.interactable = false; group.blocksRaycasts = false;
        RectTransform root = (RectTransform)transform;
        root.sizeDelta = new Vector2(W, H);
        float worldWidth = Mathf.Max(0.4f, p.characterHeight * 1.0f);
        transform.localScale = Vector3.one * (worldWidth / W);

        // background plate
        Image plate = MakeImage(transform, "Plate", new Color(0f, 0f, 0f, 0.45f));
        Place(plate.rectTransform, new Vector2(0, 0), new Vector2(W, H));

        // avatar with a frame in the player's colour
        frame = MakeImage(transform, "Frame", p.DisplayColor);
        Place(frame.rectTransform, new Vector2(-W * 0.5f + 38f, 0f), new Vector2(66f, 66f));
        avatar = MakeImage(frame.transform, "Avatar", Color.white);
        Place(avatar.rectTransform, Vector2.zero, new Vector2(58f, 58f));
        avatar.preserveAspect = true;

        // name
        GameObject ng = new GameObject("Name", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        ng.transform.SetParent(transform, false);
        nameText = ng.GetComponent<Text>();
        nameText.font = font; nameText.fontSize = 26; nameText.fontStyle = FontStyle.Bold;
        nameText.alignment = TextAnchor.MiddleLeft; nameText.color = Color.white;
        nameText.horizontalOverflow = HorizontalWrapMode.Overflow;
        nameText.raycastTarget = false;
        Outline ol = ng.AddComponent<Outline>(); ol.effectColor = new Color(0, 0, 0, 0.9f); ol.effectDistance = new Vector2(2, -2);
        Place(nameText.rectTransform, new Vector2(-W * 0.5f + 80f + BarW * 0.5f, 14f), new Vector2(BarW + 10f, 32f));

        // HP bar
        Image bg = MakeImage(transform, "HpBack", new Color(0.1f, 0.1f, 0.1f, 0.85f));
        Place(bg.rectTransform, new Vector2(-W * 0.5f + 80f + BarW * 0.5f, -18f), new Vector2(BarW, 16f));
        hpFill = MakeImage(bg.transform, "HpFill", Color.green);
        fillRt = hpFill.rectTransform;
        fillRt.anchorMin = new Vector2(0f, 0f); fillRt.anchorMax = new Vector2(0f, 1f); fillRt.pivot = new Vector2(0f, 0.5f);
        fillRt.anchoredPosition = new Vector2(2f, 0f);
        fillRt.sizeDelta = new Vector2(BarW - 4f, -4f);

        Refresh();
    }

    private static Image MakeImage(Transform parent, string n, Color c)
    {
        GameObject g = new GameObject(n, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        g.transform.SetParent(parent, false);
        Image img = g.GetComponent<Image>();
        img.sprite = White();
        img.color = c;
        img.raycastTarget = false;
        return img;
    }

    private static void Place(RectTransform rt, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    /// <summary>Name, colour, avatar and K.O. look (HP itself animates every frame).</summary>
    public void Refresh()
    {
        if (owner == null) return;
        nameText.text = owner.DisplayName;
        frame.color = owner.Alive.Value ? owner.DisplayColor : new Color(0.4f, 0.4f, 0.4f);
        Sprite s = owner.AvatarSprite();
        if (s != null) { avatar.sprite = s; avatar.color = owner.Alive.Value ? Color.white : new Color(0.5f, 0.5f, 0.5f); }
        else { avatar.sprite = White(); avatar.color = owner.DisplayColor * 0.6f; }
        if (!owner.Alive.Value) nameText.text = owner.DisplayName + "  K.O.";
    }

    private void LateUpdate()
    {
        if (owner == null || !owner.IsSpawned) { Destroy(gameObject); return; }
        bool show = !BrawlPlayer.HideHud && !PauseMenuScript.Paused;
        group.alpha = show ? 1f : 0f;
        if (!show) return;

        transform.position = owner.transform.position + Vector3.up * (owner.characterHeight + 0.35f);
        Camera c = Camera.main;
        if (c != null) transform.rotation = c.transform.rotation;   // always faces the screen

        float hp = Mathf.Clamp01(owner.Health.Value / Mathf.Max(1f, owner.maxHealth));
        shownHp = Mathf.MoveTowards(shownHp, hp, Time.deltaTime * 1.5f);
        fillRt.sizeDelta = new Vector2((BarW - 4f) * shownHp, -4f);
        hpFill.color = Color.Lerp(new Color(0.9f, 0.2f, 0.2f), new Color(0.3f, 0.9f, 0.4f), shownHp);

        // profile pictures can arrive a moment after the match starts
        avatarRetry -= Time.deltaTime;
        if (avatarRetry <= 0f) { avatarRetry = 1f; Refresh(); }
    }
}
