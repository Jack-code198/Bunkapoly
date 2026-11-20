using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CardEventUI : MonoBehaviour
{
    public static CardEventUI Instance { get; private set; }

    private GameObject canvasObj;
    private GameObject panelObj;
    private TextMeshProUGUI titleText;
    private TextMeshProUGUI bodyText;

    private System.Action onClosed;
    private bool isOpen;

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        CreateUI();
    }

    private void CreateUI()
    {
        // 1. Create Canvas
        canvasObj = new GameObject("AutoCardCanvas");
        var canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 999;
        canvasObj.AddComponent<CanvasScaler>().uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        canvasObj.AddComponent<GraphicRaycaster>();

        // 2. Create Panel Background
        panelObj = new GameObject("AutoCardPanel");
        panelObj.transform.SetParent(canvasObj.transform, false);
        var panelImg = panelObj.AddComponent<Image>();
        panelImg.color = new Color(0.1f, 0.1f, 0.1f, 0.95f); // Dark semi-transparent background
        var panelRt = panelObj.GetComponent<RectTransform>();
        panelRt.anchorMin = new Vector2(0.5f, 0.5f);
        panelRt.anchorMax = new Vector2(0.5f, 0.5f);
        panelRt.pivot = new Vector2(0.5f, 0.5f);
        panelRt.sizeDelta = new Vector2(800, 500);

        // 3. Title Text
        var titleObj = new GameObject("TitleText");
        titleObj.transform.SetParent(panelObj.transform, false);
        titleText = titleObj.AddComponent<TextMeshProUGUI>();
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.fontSize = 48;
        titleText.fontStyle = FontStyles.Bold;
        titleText.color = Color.yellow;
        var titleRt = titleObj.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0, 0.8f);
        titleRt.anchorMax = new Vector2(1, 1f);
        titleRt.offsetMin = Vector2.zero;
        titleRt.offsetMax = Vector2.zero;

        // 4. Body Text
        var bodyObj = new GameObject("BodyText");
        bodyObj.transform.SetParent(panelObj.transform, false);
        bodyText = bodyObj.AddComponent<TextMeshProUGUI>();
        bodyText.alignment = TextAlignmentOptions.Center;
        bodyText.fontSize = 36;
        bodyText.color = Color.white;
        var bodyRt = bodyObj.GetComponent<RectTransform>();
        bodyRt.anchorMin = new Vector2(0, 0.3f);
        bodyRt.anchorMax = new Vector2(1, 0.8f);
        bodyRt.offsetMin = new Vector2(20, 0);
        bodyRt.offsetMax = new Vector2(-20, 0);

        // 5. OK Button
        var buttonObj = new GameObject("OKButton");
        buttonObj.transform.SetParent(panelObj.transform, false);
        var buttonImg = buttonObj.AddComponent<Image>();
        buttonImg.color = new Color(0.2f, 0.7f, 0.2f, 1f);
        var okButton = buttonObj.AddComponent<Button>();
        okButton.onClick.AddListener(CloseCard);
        var buttonRt = buttonObj.GetComponent<RectTransform>();
        buttonRt.anchorMin = new Vector2(0.5f, 0f);
        buttonRt.anchorMax = new Vector2(0.5f, 0f);
        buttonRt.pivot = new Vector2(0.5f, 0f);
        buttonRt.anchoredPosition = new Vector2(0, 40);
        buttonRt.sizeDelta = new Vector2(200, 60);

        // 6. Button Text
        var btnTextObj = new GameObject("Text");
        btnTextObj.transform.SetParent(buttonObj.transform, false);
        var btnText = btnTextObj.AddComponent<TextMeshProUGUI>();
        btnText.alignment = TextAlignmentOptions.Center;
        btnText.fontSize = 32;
        btnText.fontStyle = FontStyles.Bold;
        btnText.color = Color.white;
        btnText.text = "OK";
        var btnTextRt = btnTextObj.GetComponent<RectTransform>();
        btnTextRt.anchorMin = Vector2.zero;
        btnTextRt.anchorMax = Vector2.one;
        btnTextRt.offsetMin = Vector2.zero;
        btnTextRt.offsetMax = Vector2.zero;

        panelObj.SetActive(false); // Hide by default
    }

    public void ShowCard(CardData card, System.Action onClose, float autoCloseAfter = -1f)
    {
        if (card == null) { onClose?.Invoke(); return; }

        isOpen = true;
        onClosed = onClose;

        titleText.text = card.title;
        bodyText.text = card.message;
        panelObj.SetActive(true);

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);

        if (autoCloseAfter > 0f) StartCoroutine(AutoCloseCoroutine(autoCloseAfter));
    }

    public void CloseCard()
    {
        if (!isOpen) return;
        isOpen = false;
        panelObj.SetActive(false);

        var cb = onClosed;
        onClosed = null;
        cb?.Invoke();
    }

    private IEnumerator AutoCloseCoroutine(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        if (isOpen) CloseCard();
    }
}