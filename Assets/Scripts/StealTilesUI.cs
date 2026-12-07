using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// "Smog" picker: the player who drew the card aims a crosshair at tiles ON THE BOARD and clicks to mark up to N heritages
/// of other players (any building level). Only ONE tile per zone. A side list (button "List") is a backup way to pick.
/// Built fully in code on its own overlay canvas, nothing to set up in the scene. The server re-checks every rule.
/// </summary>
public class StealTilesUI : MonoBehaviour
{
    private static StealTilesUI instance;
    /// <summary>True while the picker is open (other click handlers on the board must stay quiet).</summary>
    public static bool IsOpen => instance != null;

    private class Row
    {
        public TileData tile;
        public string zoneKey;
        public Button button;
        public Image image;
        public TextMeshProUGUI label;
        public string baseText;
    }

    private class Marker
    {
        public RectTransform rt;
        public Image img;
        public TextMeshProUGUI num;
    }

    private readonly Dictionary<int, TileData> eligible = new Dictionary<int, TileData>();
    private readonly List<Row> rows = new List<Row>();
    private readonly List<int> selected = new List<int>();
    private readonly Dictionary<int, Marker> markers = new Dictionary<int, Marker>();

    private int maxCount = 2;
    private float deadline;
    private bool closed;
    private float statusUntil;

    private TextMeshProUGUI counterText, timerText, statusText;
    private Button confirmButton;
    private Transform contentTr;
    private GameObject listPanel;
    private RectTransform markersRt;
    private Marker hoverMarker;
    private TextMeshProUGUI hoverLabel;

    private static readonly Color RowNormal = new Color(0.22f, 0.27f, 0.40f, 1f);
    private static readonly Color RowSelected = new Color(0.20f, 0.62f, 0.36f, 1f);
    private static readonly Color RowBlocked = new Color(0.20f, 0.21f, 0.26f, 1f);
    private static readonly Color CrossOk = new Color(0.35f, 1f, 0.45f, 1f);
    private static readonly Color CrossBad = new Color(1f, 0.45f, 0.35f, 1f);
    private static readonly Color CrossPicked = new Color(1f, 0.85f, 0.25f, 1f);

    private static Sprite crossSprite;

    public static void Open(int max)
    {
        if (instance != null) Destroy(instance.gameObject);
        GameObject go = new GameObject("StealTilesUI");
        instance = go.AddComponent<StealTilesUI>();
        instance.Build(Mathf.Max(1, max));
    }

    private void OnEnable() { NetworkGameState.OnStateChanged += HandleStateChanged; }
    private void OnDisable() { NetworkGameState.OnStateChanged -= HandleStateChanged; }
    private void OnDestroy() { if (instance == this) instance = null; }

    /// <summary>Ownership / levels changed under us (trade, disaster ...): refresh live, drop picks that are no longer valid.</summary>
    private void HandleStateChanged()
    {
        if (closed || contentTr == null) return;
        RebuildEligibleAndRows();
        selected.RemoveAll(b => !eligible.ContainsKey(b));
        RefreshVisuals();
    }

    // ------------------------------------------------------------------  build
    private void Build(int max)
    {
        maxCount = max;
        NetworkGameState gs = NetworkGameState.Instance;
        deadline = Time.unscaledTime + (gs != null ? gs.stealTimeout : 45f);

        Canvas canvas = gameObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 600;
        CanvasScaler scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;
        gameObject.AddComponent<GraphicRaycaster>();

        // marker layer (crosshairs on the board). Never blocks clicks.
        GameObject ml = NewUI("Markers", transform);
        markersRt = ml.GetComponent<RectTransform>();
        Stretch(markersRt);

        hoverMarker = MakeMarker(markersRt, 96f);
        hoverLabel = MakeLabel(markersRt, "HoverLabel", "", 20f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center,
            new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-190f, -20f), new Vector2(190f, 20f));
        hoverLabel.raycastTarget = false;
        hoverLabel.gameObject.SetActive(false);
        hoverMarker.rt.gameObject.SetActive(false);

        // top bar
        GameObject bar = NewUI("Bar", transform);
        RectTransform brt = bar.GetComponent<RectTransform>();
        brt.anchorMin = brt.anchorMax = new Vector2(0.5f, 1f);
        brt.pivot = new Vector2(0.5f, 1f);
        brt.anchoredPosition = new Vector2(0f, -16f);
        brt.sizeDelta = new Vector2(1180f, 128f);
        bar.AddComponent<Image>().color = new Color(0.08f, 0.09f, 0.16f, 0.94f);

        MakeLabel(bar.transform, "Title", "SMOG  -  click a tile to steal it", 30f, FontStyles.Bold, new Color(1f, 0.86f, 0.4f, 1f),
            TextAlignmentOptions.Left, new Vector2(0f, 1f), new Vector2(0.62f, 1f), new Vector2(24f, -50f), new Vector2(0f, -8f));
        MakeLabel(bar.transform, "Hint", $"Max {maxCount} tiles, one per zone. Buildings come with the tile.", 19f,
            FontStyles.Normal, new Color(0.78f, 0.84f, 0.95f, 1f), TextAlignmentOptions.Left,
            new Vector2(0f, 1f), new Vector2(0.55f, 1f), new Vector2(24f, -86f), new Vector2(0f, -52f));
        counterText = MakeLabel(bar.transform, "Counter", "", 22f, FontStyles.Bold, Color.white, TextAlignmentOptions.Left,
            new Vector2(0f, 0f), new Vector2(0.2f, 0f), new Vector2(24f, 10f), new Vector2(0f, 44f));
        statusText = MakeLabel(bar.transform, "Status", "", 19f, FontStyles.Bold, new Color(1f, 0.7f, 0.45f, 1f), TextAlignmentOptions.Left,
            new Vector2(0.2f, 0f), new Vector2(0.55f, 0f), new Vector2(0f, 10f), new Vector2(0f, 44f));
        timerText = MakeLabel(bar.transform, "Timer", "", 20f, FontStyles.Normal, new Color(0.95f, 0.7f, 0.5f, 1f), TextAlignmentOptions.Right,
            new Vector2(0.66f, 1f), new Vector2(1f, 1f), new Vector2(0f, -50f), new Vector2(-24f, -8f));

        confirmButton = MakeButton(bar.transform, "Confirm", "Steal!", new Color(0.20f, 0.62f, 0.36f, 1f), new Vector2(-24f, 12f), new Vector2(170f, 52f));
        confirmButton.onClick.AddListener(() => Submit(true));
        Button skip = MakeButton(bar.transform, "Skip", "Skip", new Color(0.55f, 0.20f, 0.24f, 1f), new Vector2(-210f, 12f), new Vector2(150f, 52f));
        skip.onClick.AddListener(() => Submit(false));
        Button listBtn = MakeButton(bar.transform, "List", "List", new Color(0.25f, 0.38f, 0.62f, 1f), new Vector2(-376f, 12f), new Vector2(130f, 52f));
        listBtn.onClick.AddListener(() => { if (listPanel != null) listPanel.SetActive(!listPanel.activeSelf); });

        BuildListPanel();
        RebuildEligibleAndRows();
        RefreshVisuals();
    }

    private void BuildListPanel()
    {
        listPanel = NewUI("ListPanel", transform);
        RectTransform prt = listPanel.GetComponent<RectTransform>();
        // LEFT side, below the top bar: the right side is the player list / Heritages / Trade buttons / event log, never cover those.
        prt.anchorMin = prt.anchorMax = new Vector2(0f, 0.5f);
        prt.pivot = new Vector2(0f, 0.5f);
        prt.anchoredPosition = new Vector2(20f, -90f);
        prt.sizeDelta = new Vector2(500f, 600f);
        listPanel.AddComponent<Image>().color = new Color(0.09f, 0.10f, 0.17f, 0.97f);

        MakeLabel(listPanel.transform, "Head", "Heritages you can take", 24f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center,
            new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -52f), new Vector2(-16f, -10f));

        GameObject scroll = NewUI("List", listPanel.transform);
        RectTransform srt = scroll.GetComponent<RectTransform>();
        srt.anchorMin = Vector2.zero;
        srt.anchorMax = Vector2.one;
        srt.offsetMin = new Vector2(14f, 14f);
        srt.offsetMax = new Vector2(-14f, -60f);
        scroll.AddComponent<Image>().color = new Color(0.06f, 0.07f, 0.12f, 0.9f);
        scroll.AddComponent<RectMask2D>();

        GameObject content = NewUI("Content", scroll.transform);
        RectTransform crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0f, 1f);
        crt.anchorMax = new Vector2(1f, 1f);
        crt.pivot = new Vector2(0.5f, 1f);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = Vector2.zero;
        VerticalLayoutGroup vlg = content.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(8, 8, 8, 8);
        vlg.spacing = 8f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;
        ContentSizeFitter csf = content.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        ScrollRect sr = scroll.AddComponent<ScrollRect>();
        sr.content = crt;
        sr.viewport = srt;
        sr.horizontal = false;
        sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 32f;

        contentTr = content.transform;
        listPanel.SetActive(false);   // the board itself is the main way to pick
    }

    private void RebuildEligibleAndRows()
    {
        eligible.Clear();
        NetworkGameState gs = NetworkGameState.Instance;
        List<TileData> list = new List<TileData>();
        if (gs != null)
            foreach (TileData t in TileData.All)
                if (gs.CanLocalStealTile(t)) { list.Add(t); eligible[t.boardIndex] = t; }

        for (int i = contentTr.childCount - 1; i >= 0; i--) Destroy(contentTr.GetChild(i).gameObject);
        rows.Clear();

        list.Sort((a, b) =>
        {
            int c = string.CompareOrdinal(a.ownerName, b.ownerName);
            if (c != 0) return c;
            c = a.zoneID.CompareTo(b.zoneID);
            return c != 0 ? c : a.tileIndex.CompareTo(b.tileIndex);
        });

        foreach (TileData t in list)
        {
            GameObject go = NewUI("Row_" + t.boardIndex, contentTr);
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.preferredHeight = 60f;
            le.minHeight = 60f;
            Image img = go.AddComponent<Image>();
            img.color = RowNormal;
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.None;

            string zk = t.GetZoneKey();
            string tn = string.IsNullOrEmpty(t.tileName) ? $"Tile {t.tileIndex}" : t.tileName;
            string lvTxt = t.buildingLevel > 0 ? $"Lv.{t.buildingLevel}" : "no building";
            string text = $"<b>{tn}</b>\n<size=78%><color=#A9BDE0>{zk}  |  {t.ownerName}  |  {lvTxt}</color></size>";

            TextMeshProUGUI lbl = MakeLabel(go.transform, "Label", text, 21f, FontStyles.Normal, Color.white, TextAlignmentOptions.MidlineLeft,
                Vector2.zero, Vector2.one, new Vector2(14f, 0f), new Vector2(-14f, 0f));
            lbl.raycastTarget = false;
            lbl.textWrappingMode = TextWrappingModes.NoWrap;
            lbl.overflowMode = TextOverflowModes.Ellipsis;

            rows.Add(new Row { tile = t, zoneKey = zk, button = btn, image = img, label = lbl, baseText = text });
            int idx = t.boardIndex;
            btn.onClick.AddListener(() => ShowStatus(TryToggle(idx)));
        }

        if (rows.Count == 0)
            MakeLabel(contentTr, "Empty", "Nobody owns anything to steal.", 22f, FontStyles.Normal, Color.white, TextAlignmentOptions.Center,
                Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
    }

    // ------------------------------------------------------------------  picking rules
    private bool ZoneKeyTaken(string zk, int exceptBoard)
    {
        if (string.IsNullOrEmpty(zk)) return false;
        foreach (int s in selected)
            if (s != exceptBoard && eligible.TryGetValue(s, out TileData o) && o.GetZoneKey() == zk) return true;
        return false;
    }

    /// <summary>Why this tile cannot be picked right now (null = it can, or it is already picked and a click un-picks it).</summary>
    private string BlockReason(TileData t)
    {
        if (t == null) return null;
        if (!eligible.ContainsKey(t.boardIndex))
        {
            if (string.IsNullOrEmpty(t.ownerName)) return "Nobody owns this tile";
            NetworkGameState gs = NetworkGameState.Instance;
            if (gs != null && gs.OwnerSeatOf(t.boardIndex) == gs.LocalSeat) return "That is your own tile";
            return "You can't take this tile";
        }
        if (selected.Contains(t.boardIndex)) return null;
        if (selected.Count >= maxCount) return $"You already picked {maxCount}";
        if (ZoneKeyTaken(t.GetZoneKey(), t.boardIndex)) return "Only one tile per zone";
        return null;
    }

    /// <summary>Picks / un-picks a tile. Returns an error text or null.</summary>
    private string TryToggle(int boardIndex)
    {
        if (closed) return null;
        if (!eligible.TryGetValue(boardIndex, out TileData t)) return "You can't take this tile";
        if (selected.Contains(boardIndex)) { selected.Remove(boardIndex); RefreshVisuals(); return null; }

        string reason = BlockReason(t);
        if (reason != null) return reason;
        selected.Add(boardIndex);
        RefreshVisuals();
        return null;
    }

    private void ShowStatus(string msg)
    {
        if (statusText == null) return;
        statusText.text = msg ?? "";
        statusUntil = msg == null ? 0f : Time.unscaledTime + 2.5f;
    }

    private void RefreshVisuals()
    {
        foreach (Row r in rows)
        {
            bool isSel = selected.Contains(r.tile.boardIndex);
            bool blocked = !isSel && BlockReason(r.tile) != null;
            r.image.color = isSel ? RowSelected : (blocked ? RowBlocked : RowNormal);
            r.button.interactable = isSel || !blocked;
            r.label.alpha = blocked ? 0.55f : 1f;
            r.label.text = blocked && ZoneKeyTaken(r.zoneKey, r.tile.boardIndex) ? r.baseText.Replace("</size>", "  <color=#E0A060>(zone taken)</color></size>") : r.baseText;
        }
        if (counterText != null) counterText.text = $"Selected {selected.Count} / {maxCount}";
        if (confirmButton != null) confirmButton.interactable = selected.Count >= 1;
    }

    // ------------------------------------------------------------------  per frame: aim, click, markers
    private void Update()
    {
        if (closed) return;

        float left = deadline - Time.unscaledTime;
        if (timerText != null) timerText.text = $"Time left: {Mathf.Max(0, Mathf.CeilToInt(left))}s";
        if (left <= 0f) { Close(); return; }   // the server picks the best tiles by itself when time runs out

        if (statusUntil > 0f && Time.unscaledTime > statusUntil) { statusText.text = ""; statusUntil = 0f; }

        TileData hover = RaycastTile();
        UpdateHover(hover);
        UpdateMarkers();

        Mouse mouse = Mouse.current;
        if (hover != null && mouse != null && mouse.leftButton.wasPressedThisFrame)
            ShowStatus(TryToggle(hover.boardIndex));
    }

    private TileData RaycastTile()
    {
        Camera cam = Camera.main;
        Mouse mouse = Mouse.current;
        if (cam == null || mouse == null) return null;
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return null;

        Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
        RaycastHit[] hits = Physics.RaycastAll(ray, 500f);
        if (hits == null || hits.Length == 0) return null;
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit h in hits)
        {
            TileData t = h.collider.GetComponentInParent<TileData>();
            if (t != null && t.tileType == TileType.CulturalBuilding) return t;
        }
        return null;
    }

    private static Vector3 TileWorldPos(TileData t)
    {
        Vector3 p = t.buildingAnchor != null ? t.buildingAnchor.position : t.transform.position;
        return p + t.buildingPositionOffset;
    }

    private bool ToCanvas(Vector3 world, out Vector2 local)
    {
        local = Vector2.zero;
        Camera cam = Camera.main;
        if (cam == null || markersRt == null) return false;
        Vector3 sp = cam.WorldToScreenPoint(world);
        if (sp.z <= 0f) return false;
        return RectTransformUtility.ScreenPointToLocalPointInRectangle(markersRt, sp, null, out local);
    }

    private void UpdateHover(TileData t)
    {
        if (t == null || !ToCanvas(TileWorldPos(t), out Vector2 lp))
        {
            hoverMarker.rt.gameObject.SetActive(false);
            hoverLabel.gameObject.SetActive(false);
            return;
        }

        string reason = BlockReason(t);
        bool picked = selected.Contains(t.boardIndex);

        hoverMarker.rt.gameObject.SetActive(true);
        hoverMarker.rt.anchoredPosition = lp;
        hoverMarker.img.color = reason != null ? CrossBad : (picked ? CrossPicked : CrossOk);
        hoverMarker.num.text = "";

        string tn = string.IsNullOrEmpty(t.tileName) ? $"Tile {t.tileIndex}" : t.tileName;
        string lv = t.buildingLevel > 0 ? $"Lv.{t.buildingLevel}" : "no building";
        string info = string.IsNullOrEmpty(t.ownerName) ? tn : $"{tn}  |  {t.ownerName}  |  {lv}";
        hoverLabel.gameObject.SetActive(true);
        hoverLabel.rectTransform.anchoredPosition = lp + new Vector2(0f, -78f);
        hoverLabel.text = reason != null ? $"{info}\n<color=#FF9C80>{reason}</color>" : (picked ? $"{info}\n<color=#FFE27A>click to un-pick</color>" : $"{info}\n<color=#7DFF9A>click to steal</color>");
        hoverLabel.rectTransform.sizeDelta = new Vector2(380f, 52f);
    }

    private void UpdateMarkers()
    {
        // remove markers of tiles that are no longer picked
        List<int> gone = null;
        foreach (var kv in markers)
            if (!selected.Contains(kv.Key)) { if (gone == null) gone = new List<int>(); gone.Add(kv.Key); }
        if (gone != null)
            foreach (int g in gone) { if (markers[g].rt != null) Destroy(markers[g].rt.gameObject); markers.Remove(g); }

        for (int i = 0; i < selected.Count; i++)
        {
            int b = selected[i];
            if (!eligible.TryGetValue(b, out TileData t)) continue;
            if (!markers.TryGetValue(b, out Marker m))
            {
                m = MakeMarker(markersRt, 84f);
                m.img.color = CrossPicked;
                markers[b] = m;
            }
            bool on = ToCanvas(TileWorldPos(t), out Vector2 lp);
            m.rt.gameObject.SetActive(on);
            if (on) m.rt.anchoredPosition = lp;
            m.num.text = (i + 1).ToString();
        }
    }

    // ------------------------------------------------------------------  finish
    private void Submit(bool useSelection)
    {
        if (closed) return;
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null) gs.StealSubmitRpc(useSelection ? selected.ToArray() : new int[0]);
        Close();
    }

    private void Close()
    {
        closed = true;
        Destroy(gameObject);
    }

    // ------------------------------------------------------------------  small UI helpers
    private static Sprite CrosshairSprite()
    {
        if (crossSprite != null) return crossSprite;
        const int n = 128;
        Texture2D tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        float c = (n - 1) * 0.5f;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = x - c, dy = y - c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = 0f;
                a = Mathf.Max(a, Mathf.Clamp01(3.2f - Mathf.Abs(r - 48f)));                                   // ring
                if (Mathf.Abs(dy) >= 16f && Mathf.Abs(dy) <= 62f) a = Mathf.Max(a, Mathf.Clamp01(3f - Mathf.Abs(dx)));   // vertical ticks
                if (Mathf.Abs(dx) >= 16f && Mathf.Abs(dx) <= 62f) a = Mathf.Max(a, Mathf.Clamp01(3f - Mathf.Abs(dy)));   // horizontal ticks
                a = Mathf.Max(a, Mathf.Clamp01(4.5f - r));                                                    // centre dot
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
            }
        tex.Apply();
        crossSprite = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
        return crossSprite;
    }

    private static Marker MakeMarker(RectTransform parent, float size)
    {
        GameObject go = NewUI("Cross", parent);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(size, size);
        Image img = go.AddComponent<Image>();
        img.sprite = CrosshairSprite();
        img.raycastTarget = false;

        TextMeshProUGUI num = MakeLabel(go.transform, "Num", "", 24f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center,
            new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-30f, 0f), new Vector2(30f, 32f));
        num.raycastTarget = false;
        return new Marker { rt = rt, img = img, num = num };
    }

    private static GameObject NewUI(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    private static TextMeshProUGUI MakeLabel(Transform parent, string name, string text, float size, FontStyles style, Color color,
        TextAlignmentOptions align, Vector2 aMin, Vector2 aMax, Vector2 offMin, Vector2 offMax)
    {
        GameObject go = NewUI(name, parent);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = aMin;
        rt.anchorMax = aMax;
        rt.offsetMin = offMin;
        rt.offsetMax = offMax;
        TextMeshProUGUI tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = size;
        tmp.fontStyle = style;
        tmp.color = color;
        tmp.alignment = align;
        tmp.richText = true;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        return tmp;
    }

    /// <summary>Button anchored to the bottom-right corner of its parent.</summary>
    private static Button MakeButton(Transform parent, string name, string text, Color bg, Vector2 pos, Vector2 size)
    {
        GameObject go = NewUI("Btn_" + name, parent);
        RectTransform rt = go.GetComponent<RectTransform>();
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
        Image img = go.AddComponent<Image>();
        img.color = bg;
        Button btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        ColorBlock cb = btn.colors;
        cb.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
        btn.colors = cb;

        TextMeshProUGUI tmp = MakeLabel(go.transform, "Label", text, 25f, FontStyles.Bold, Color.white, TextAlignmentOptions.Center,
            Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
        tmp.raycastTarget = false;
        return btn;
    }
}