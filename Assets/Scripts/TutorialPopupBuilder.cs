using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using TMPro;

public class TutorialPopupBuilder : MonoBehaviour
{
    [Serializable]
    public struct TutorialPageData
    {
        public Sprite image;
        [TextArea(2, 5)]
        public string description;
    }

    [Header("Target & Trigger")]
    public Canvas targetCanvas;
    public Button tutorialGuideButton;
    public bool startHidden = true;
    public Vector2 popupSize = new Vector2(980f, 680f);
    public bool hideExistingPopupNamed = true;
    public string existingPopupName = "TutorialGuide_Popup";
    public List<TutorialPageData> pagesData = new List<TutorialPageData>();

    [Header("Inner Layout")]
    public Vector2 imageSize = new Vector2(820f, 390f);
    public float imagePosY = 95f;
    public Vector2 textSize = new Vector2(860f, 90f);
    public float textPosY = -225f;

    private GameObject popupRoot;
    private ScrollRect scrollRect;
    private RectTransform contentRt;

    // Snapping support.
    private int pageCount;
    private Coroutine snapCoroutine;

    private void Start()
    {
        BuildPopup();
        BindOpenButton();
    }

    private void BindOpenButton()
    {
        if (tutorialGuideButton == null)
        {
            GameObject btnObj = GameObject.Find("TutorialGuide_Button");
            if (btnObj != null)
                tutorialGuideButton = btnObj.GetComponent<Button>();
        }

        if (tutorialGuideButton != null)
        {
            tutorialGuideButton.onClick.RemoveListener(OpenPopup);
            tutorialGuideButton.onClick.AddListener(OpenPopup);
        }
    }

    public void OpenPopup()
    {
        // the Tutorial Guide button works as a toggle: pressed again while open = close
        if (popupRoot != null && popupRoot.activeSelf)
        {
            ClosePopup();
            return;
        }

        if (popupRoot == null)
            BuildPopup();

        if (popupRoot != null)
        {
            popupRoot.SetActive(true);
            if (scrollRect != null)
                scrollRect.horizontalNormalizedPosition = 0f;
        }
    }

    public void ClosePopup()
    {
        // Stop any running snap animation before hiding the popup.
        if (snapCoroutine != null)
        {
            StopCoroutine(snapCoroutine);
            snapCoroutine = null;
        }

        if (scrollRect != null)
            scrollRect.inertia = true;

        if (popupRoot != null)
            popupRoot.SetActive(false);
    }

    [ContextMenu("Build Tutorial Popup Now")]
    public void BuildPopup()
    {
        // Stop any snap coroutine from a previous build.
        if (snapCoroutine != null)
        {
            StopCoroutine(snapCoroutine);
            snapCoroutine = null;
        }

        EnsureEventSystem();

        if (targetCanvas == null)
            targetCanvas = GetComponentInParent<Canvas>() ?? FindFirstObjectByType<Canvas>();

        if (targetCanvas == null)
        {
            Debug.LogWarning("TutorialPopupBuilder: Target Canvas not found.");
            return;
        }

        if (hideExistingPopupNamed && !string.IsNullOrEmpty(existingPopupName))
        {
            Transform oldPopup = targetCanvas.transform.Find(existingPopupName);
            if (oldPopup != null && oldPopup.gameObject != popupRoot)
                oldPopup.gameObject.SetActive(false);
        }

        if (popupRoot != null)
            Destroy(popupRoot);

        // 1. Popup root
        popupRoot = new GameObject("Generated_TutorialPopup", typeof(RectTransform), typeof(Image));
        popupRoot.transform.SetParent(targetCanvas.transform, false);

        RectTransform rootRt = popupRoot.GetComponent<RectTransform>();
        rootRt.anchorMin = new Vector2(0.5f, 0.5f);
        rootRt.anchorMax = new Vector2(0.5f, 0.5f);
        rootRt.pivot = new Vector2(0.5f, 0.5f);
        rootRt.anchoredPosition = Vector2.zero;
        rootRt.sizeDelta = popupSize;

        Image rootBg = popupRoot.GetComponent<Image>();
        rootBg.color = new Color(0.11f, 0.13f, 0.19f, 0.96f);

        // 2. ScrollView
        float scrollHeight = Mathf.Max(200f, popupSize.y - 115f);
        float scrollWidth = Mathf.Max(240f, popupSize.x - 40f);

        GameObject scrollGo = new GameObject("ScrollView", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(popupRoot.transform, false);

        RectTransform scrollRt = scrollGo.GetComponent<RectTransform>();
        scrollRt.anchorMin = new Vector2(0.5f, 0.5f);
        scrollRt.anchorMax = new Vector2(0.5f, 0.5f);
        scrollRt.pivot = new Vector2(0.5f, 0.5f);
        scrollRt.anchoredPosition = new Vector2(0f, 18f);
        scrollRt.sizeDelta = new Vector2(scrollWidth, scrollHeight);

        Image scrollRayImg = scrollGo.GetComponent<Image>();
        scrollRayImg.color = new Color(1f, 1f, 1f, 0f);

        scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.horizontal = true;
        scrollRect.vertical = false;
        scrollRect.movementType = ScrollRect.MovementType.Elastic;
        scrollRect.elasticity = 0.1f;
        scrollRect.inertia = true;
        scrollRect.decelerationRate = 0.135f;
        scrollRect.scrollSensitivity = 25f;

        // Add a helper component to receive drag begin/end events.
        // ScrollRect does not expose onBeginDrag/onEndDrag UnityEvents, so we use a custom handler.
        TutorialScrollSnapHandler snapHandler = scrollGo.AddComponent<TutorialScrollSnapHandler>();
        snapHandler.builder = this;

        // 3. Viewport + RectMask2D
        GameObject viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D));
        viewportGo.transform.SetParent(scrollGo.transform, false);

        RectTransform viewportRt = viewportGo.GetComponent<RectTransform>();
        viewportRt.anchorMin = Vector2.zero;
        viewportRt.anchorMax = Vector2.one;
        viewportRt.pivot = new Vector2(0f, 1f);
        viewportRt.offsetMin = Vector2.zero;
        viewportRt.offsetMax = Vector2.zero;

        Image viewportImg = viewportGo.GetComponent<Image>();
        viewportImg.color = new Color(1f, 1f, 1f, 0f);
        scrollRect.viewport = viewportRt;

        // 4. Content + HorizontalLayoutGroup
        GameObject contentGo = new GameObject("Content", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        contentGo.transform.SetParent(viewportGo.transform, false);

        contentRt = contentGo.GetComponent<RectTransform>();
        contentRt.anchorMin = new Vector2(0f, 0.5f);
        contentRt.anchorMax = new Vector2(0f, 0.5f);
        contentRt.pivot = new Vector2(0f, 0.5f);
        contentRt.anchoredPosition = Vector2.zero;

        HorizontalLayoutGroup hLayout = contentGo.GetComponent<HorizontalLayoutGroup>();
        hLayout.spacing = 0f;
        hLayout.childAlignment = TextAnchor.MiddleCenter;
        hLayout.childControlWidth = false;
        hLayout.childControlHeight = false;
        hLayout.childForceExpandWidth = false;
        hLayout.childForceExpandHeight = false;

        scrollRect.content = contentRt;

        // 5. Pages
        int count = Mathf.Max(1, pagesData.Count);
        for (int i = 0; i < count; i++)
        {
            TutorialPageData data = i < pagesData.Count ? pagesData[i] : default;
            CreatePage(i + 1, data, scrollWidth, scrollHeight);
        }

        contentRt.sizeDelta = new Vector2(count * scrollWidth, scrollHeight);

        // Store page count for snapping.
        pageCount = count;

        // 6. Close button
        CreateCloseButton(popupRoot.transform);

        scrollRect.horizontalNormalizedPosition = 0f;

        if (startHidden && Application.isPlaying)
            popupRoot.SetActive(false);
    }

    private void CreatePage(int index, TutorialPageData data, float width, float height)
    {
        GameObject pageGo = new GameObject($"Page_{index}", typeof(RectTransform));
        pageGo.transform.SetParent(contentRt, false);

        RectTransform pageRt = pageGo.GetComponent<RectTransform>();
        pageRt.sizeDelta = new Vector2(width, height);

        // Image
        GameObject imgGo = new GameObject("Tutorial_Image", typeof(RectTransform), typeof(Image));
        imgGo.transform.SetParent(pageGo.transform, false);

        RectTransform imgRt = imgGo.GetComponent<RectTransform>();
        imgRt.anchorMin = new Vector2(0.5f, 0.5f);
        imgRt.anchorMax = new Vector2(0.5f, 0.5f);
        imgRt.pivot = new Vector2(0.5f, 0.5f);
        imgRt.anchoredPosition = new Vector2(0f, imagePosY);
        imgRt.sizeDelta = new Vector2(Mathf.Min(imageSize.x, width - 40f), imageSize.y);

        Image img = imgGo.GetComponent<Image>();
        img.sprite = data.image;
        img.preserveAspect = true;
        img.color = data.image != null ? Color.white : new Color(1f, 1f, 1f, 0.12f);

        // Text
        GameObject textGo = new GameObject("TutorialBody_Text", typeof(RectTransform), typeof(TextMeshProUGUI));
        textGo.transform.SetParent(pageGo.transform, false);

        RectTransform textRt = textGo.GetComponent<RectTransform>();
        textRt.anchorMin = new Vector2(0.5f, 0.5f);
        textRt.anchorMax = new Vector2(0.5f, 0.5f);
        textRt.pivot = new Vector2(0.5f, 0.5f);
        textRt.anchoredPosition = new Vector2(0f, textPosY);
        textRt.sizeDelta = new Vector2(Mathf.Min(textSize.x, width - 40f), textSize.y);

        TextMeshProUGUI tmp = textGo.GetComponent<TextMeshProUGUI>();
        tmp.text = string.IsNullOrEmpty(data.description) ? $"Page {index} Tutorial" : data.description;
        tmp.fontSize = 24f;
        tmp.color = Color.white;
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.textWrappingMode = TextWrappingModes.Normal;
    }

    private void CreateCloseButton(Transform parent)
    {
        GameObject btnGo = new GameObject("CloseTutorial_Button", typeof(RectTransform), typeof(Image), typeof(Button));
        btnGo.transform.SetParent(parent, false);

        RectTransform btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = new Vector2(0.5f, 0f);
        btnRt.anchorMax = new Vector2(0.5f, 0f);
        btnRt.pivot = new Vector2(0.5f, 0f);
        btnRt.anchoredPosition = new Vector2(0f, 18f);
        btnRt.sizeDelta = new Vector2(140f, 40f);

        Image btnImg = btnGo.GetComponent<Image>();
        btnImg.color = Color.white;

        Button btn = btnGo.GetComponent<Button>();
        btn.onClick.AddListener(ClosePopup);

        GameObject labelGo = new GameObject("Text (TMP)", typeof(RectTransform), typeof(TextMeshProUGUI));
        labelGo.transform.SetParent(btnGo.transform, false);

        RectTransform labelRt = labelGo.GetComponent<RectTransform>();
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = Vector2.zero;
        labelRt.offsetMax = Vector2.zero;

        TextMeshProUGUI labelTmp = labelGo.GetComponent<TextMeshProUGUI>();
        labelTmp.text = "Close";
        labelTmp.fontSize = 20f;
        labelTmp.color = new Color(0.1f, 0.12f, 0.18f, 1f);
        labelTmp.alignment = TextAlignmentOptions.Center;
    }

    // Called by TutorialScrollSnapHandler when the user starts dragging.
    public void OnScrollBeginDrag(PointerEventData eventData)
    {
        // Cancel any running snap when the user starts dragging again.
        if (snapCoroutine != null)
        {
            StopCoroutine(snapCoroutine);
            snapCoroutine = null;
        }

        if (scrollRect != null)
            scrollRect.inertia = true;
    }

    // Called by TutorialScrollSnapHandler when the user releases the drag.
    public void OnScrollEndDrag(PointerEventData eventData)
    {
        // Start snapping only when there is more than one page.
        if (scrollRect == null || pageCount <= 1)
            return;

        if (snapCoroutine != null)
            StopCoroutine(snapCoroutine);

        snapCoroutine = StartCoroutine(SnapToNearestPage());
    }

    private IEnumerator SnapToNearestPage()
    {
        // Disable inertia so ScrollRect does not keep sliding while we animate.
        bool oldInertia = scrollRect.inertia;
        scrollRect.inertia = false;

        float startPos = scrollRect.horizontalNormalizedPosition;

        // Convert normalized position to nearest page index.
        int nearestPage = Mathf.RoundToInt(startPos * (pageCount - 1));
        nearestPage = Mathf.Clamp(nearestPage, 0, pageCount - 1);

        // Convert page index back to normalized position.
        float targetPos = pageCount > 1 ? (float)nearestPage / (pageCount - 1) : 0f;

        const float duration = 0.18f;
        float elapsed = 0f;

        while (elapsed < duration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // SmoothStep gives a soft ease-in/ease-out snap.
            scrollRect.horizontalNormalizedPosition = Mathf.SmoothStep(startPos, targetPos, t);
            yield return null;
        }

        scrollRect.horizontalNormalizedPosition = targetPos;
        scrollRect.inertia = oldInertia;
        snapCoroutine = null;
    }

    private static void EnsureEventSystem()
    {
        if (FindFirstObjectByType<EventSystem>() == null)
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }
    }
}

// Helper component that forwards drag begin/end events to TutorialPopupBuilder.
// ScrollRect does not expose public onBeginDrag/onEndDrag UnityEvents, so this is required.
public class TutorialScrollSnapHandler : MonoBehaviour, IBeginDragHandler, IEndDragHandler
{
    public TutorialPopupBuilder builder;

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (builder != null)
            builder.OnScrollBeginDrag(eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (builder != null)
            builder.OnScrollEndDrag(eventData);
    }
}