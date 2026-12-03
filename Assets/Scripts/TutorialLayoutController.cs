using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

public class TutorialLayoutController : MonoBehaviour, IEndDragHandler
{
    [Header("Container References")]
    public ScrollRect scrollRect;
    public RectTransform viewportTransform;
    public RectTransform contentTransform;

    [Header("Page Inner Layout")]
    public Vector2 imageSize = new Vector2(560f, 240f);
    public float imagePosY = 55f;
    public Vector2 textSize = new Vector2(640f, 80f);
    public float textPosY = -105f;
    public float pageSpacing = 20f;
    public float snapSpeed = 12f;

    private readonly List<RectTransform> pages = new List<RectTransform>();
    private int currentIndex;
    private float targetHorizontalPos;
    private bool isSnapping;

    private void OnEnable()
    {
        EnsureMaskAndScrollSettings();
        RebuildPagesLayout();
        JumpToPage(0, true);
    }

    private void EnsureMaskAndScrollSettings()
    {
        if (viewportTransform != null)
        {
            if (viewportTransform.GetComponent<Image>() == null)
            {
                var img = viewportTransform.gameObject.AddComponent<Image>();
                img.color = new Color(1f, 1f, 1f, 0f); // 透明仅作遮罩
            }

            if (viewportTransform.GetComponent<RectMask2D>() == null)
            {
                viewportTransform.gameObject.AddComponent<RectMask2D>();
            }
        }

        if (scrollRect != null)
        {
            scrollRect.horizontal = true;
            scrollRect.vertical = false;
            if (viewportTransform != null) scrollRect.viewport = viewportTransform;
            if (contentTransform != null) scrollRect.content = contentTransform;
        }
    }

    [ContextMenu("Rebuild Pages Layout Now")]
    public void RebuildPagesLayout()
    {
        pages.Clear();
        if (contentTransform == null || viewportTransform == null) return;

        float pageWidth = Mathf.Max(100f, viewportTransform.rect.width);
        float pageHeight = Mathf.Max(100f, viewportTransform.rect.height);

        var hLayout = contentTransform.GetComponent<HorizontalLayoutGroup>();
        if (hLayout != null)
        {
            hLayout.spacing = pageSpacing;
            hLayout.childAlignment = TextAnchor.MiddleCenter;
            hLayout.childControlWidth = false;
            hLayout.childControlHeight = false;
            hLayout.childForceExpandWidth = false;
            hLayout.childForceExpandHeight = false;
        }

        for (int i = 0; i < contentTransform.childCount; i++)
        {
            if (contentTransform.GetChild(i) is RectTransform page)
            {
                pages.Add(page);
                page.sizeDelta = new Vector2(pageWidth, pageHeight);

                var le = page.GetComponent<LayoutElement>();
                if (le != null)
                {
                    le.preferredWidth = pageWidth;
                    le.preferredHeight = pageHeight;
                }

                // 统一对齐页面内的 Image 和 Text
                foreach (Transform child in page)
                {
                    var rt = child as RectTransform;
                    if (rt == null) continue;

                    if (child.GetComponent<Image>() != null && child.name.ToLower().Contains("image"))
                    {
                        rt.anchorMin = new Vector2(0.5f, 0.5f);
                        rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.sizeDelta = imageSize;
                        rt.anchoredPosition = new Vector2(0f, imagePosY);
                    }
                    else if (child.name.ToLower().Contains("text"))
                    {
                        rt.anchorMin = new Vector2(0.5f, 0.5f);
                        rt.anchorMax = new Vector2(0.5f, 0.5f);
                        rt.pivot = new Vector2(0.5f, 0.5f);
                        rt.sizeDelta = textSize;
                        rt.anchoredPosition = new Vector2(0f, textPosY);
                    }
                }
            }
        }

        float totalWidth = pages.Count > 0
            ? pages.Count * pageWidth + Mathf.Max(0, pages.Count - 1) * pageSpacing
            : 0f;

        contentTransform.pivot = new Vector2(0f, 0.5f);
        contentTransform.sizeDelta = new Vector2(totalWidth, pageHeight);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (scrollRect == null || pages.Count <= 1) return;
        float pos = Mathf.Clamp01(scrollRect.horizontalNormalizedPosition);
        int nearest = Mathf.RoundToInt(pos * (pages.Count - 1));
        JumpToPage(nearest, false);
    }

    public void JumpToPage(int index, bool instant)
    {
        if (pages.Count <= 1)
        {
            currentIndex = 0;
            targetHorizontalPos = 0f;
        }
        else
        {
            currentIndex = Mathf.Clamp(index, 0, pages.Count - 1);
            targetHorizontalPos = (float)currentIndex / (pages.Count - 1);
        }

        if (scrollRect != null && instant)
        {
            scrollRect.horizontalNormalizedPosition = targetHorizontalPos;
            isSnapping = false;
        }
        else
        {
            isSnapping = true;
        }
    }

    private void Update()
    {
        if (!isSnapping || scrollRect == null) return;

        scrollRect.horizontalNormalizedPosition = Mathf.Lerp(
            scrollRect.horizontalNormalizedPosition,
            targetHorizontalPos,
            Time.unscaledDeltaTime * snapSpeed
        );

        if (Mathf.Abs(scrollRect.horizontalNormalizedPosition - targetHorizontalPos) < 0.001f)
        {
            scrollRect.horizontalNormalizedPosition = targetHorizontalPos;
            isSnapping = false;
        }
    }
}