using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CardEventUI : MonoBehaviour
{
    public static CardEventUI Instance { get; private set; }

    [Header("UI References")]
    public GameObject panelRoot;
    public Image cardBackground;
    public TextMeshProUGUI deckLabelText;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI descriptionText;
    public Image artworkImage;
    public Button okButton;
    public TextMeshProUGUI okButtonLabel;

    [Header("Deck Styling")]
    public Color chanceColor = new Color(1.0f, 0.78f, 0.25f, 1f);
    public Color communityColor = new Color(0.35f, 0.75f, 1.0f, 1f);

    [Header("Pop Animation")]
    public float popDuration = 0.28f;

    private Action onDismissed;
    private Coroutine autoCloseRoutine;
    private Coroutine popRoutine;
    private bool isOpen;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        EnsureUIReady();

        if (okButton != null)
        {
            okButton.onClick.RemoveAllListeners();
            okButton.onClick.AddListener(Dismiss);
        }

        if (panelRoot != null)
        {
            panelRoot.SetActive(false);
        }
    }

    private void EnsureUIReady()
    {
        bool hasManualSetup =
            panelRoot != null &&
            panelRoot != gameObject &&
            titleText != null &&
            descriptionText != null &&
            okButton != null;

        if (hasManualSetup) return;

        var canvasGo = new GameObject("CardEventCanvas_Auto");
        var canvas = canvasGo.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 999;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        canvasGo.AddComponent<GraphicRaycaster>();

        var overlayGo = new GameObject("CardOverlay");
        overlayGo.transform.SetParent(canvasGo.transform, false);
        var overlayImg = overlayGo.AddComponent<Image>();
        overlayImg.color = new Color(0f, 0f, 0f, 0.55f);
        var overlayRt = overlayGo.GetComponent<RectTransform>();
        overlayRt.anchorMin = Vector2.zero;
        overlayRt.anchorMax = Vector2.one;
        overlayRt.offsetMin = Vector2.zero;
        overlayRt.offsetMax = Vector2.zero;

        var cardGo = new GameObject("CardPopup");
        cardGo.transform.SetParent(overlayGo.transform, false);
        cardBackground = cardGo.AddComponent<Image>();
        cardBackground.color = chanceColor;
        var cardRt = cardGo.GetComponent<RectTransform>();
        cardRt.anchorMin = new Vector2(0.5f, 0.5f);
        cardRt.anchorMax = new Vector2(0.5f, 0.5f);
        cardRt.pivot = new Vector2(0.5f, 0.5f);
        cardRt.sizeDelta = new Vector2(460, 620);

        var deckGo = new GameObject("DeckLabel");
        deckGo.transform.SetParent(cardGo.transform, false);
        deckLabelText = deckGo.AddComponent<TextMeshProUGUI>();
        deckLabelText.alignment = TextAlignmentOptions.Center;
        deckLabelText.fontSize = 26;
        deckLabelText.fontStyle = FontStyles.Bold;
        deckLabelText.color = new Color(0.12f, 0.12f, 0.12f, 1f);
        var deckRt = deckGo.GetComponent<RectTransform>();
        deckRt.anchorMin = new Vector2(0.08f, 0.86f);
        deckRt.anchorMax = new Vector2(0.92f, 0.96f);
        deckRt.offsetMin = Vector2.zero;
        deckRt.offsetMax = Vector2.zero;

        var titleGo = new GameObject("TitleText");
        titleGo.transform.SetParent(cardGo.transform, false);
        titleText = titleGo.AddComponent<TextMeshProUGUI>();
        titleText.alignment = TextAlignmentOptions.Center;
        titleText.fontSize = 36;
        titleText.fontStyle = FontStyles.Bold;
        titleText.color = Color.black;
        var titleRt = titleGo.GetComponent<RectTransform>();
        titleRt.anchorMin = new Vector2(0.08f, 0.72f);
        titleRt.anchorMax = new Vector2(0.92f, 0.86f);
        titleRt.offsetMin = Vector2.zero;
        titleRt.offsetMax = Vector2.zero;

        var artGo = new GameObject("ArtworkImage");
        artGo.transform.SetParent(cardGo.transform, false);
        artworkImage = artGo.AddComponent<Image>();
        artworkImage.preserveAspect = true;
        var artRt = artGo.GetComponent<RectTransform>();
        artRt.anchorMin = new Vector2(0.14f, 0.36f);
        artRt.anchorMax = new Vector2(0.86f, 0.70f);
        artRt.offsetMin = Vector2.zero;
        artRt.offsetMax = Vector2.zero;

        var descGo = new GameObject("DescriptionText");
        descGo.transform.SetParent(cardGo.transform, false);
        descriptionText = descGo.AddComponent<TextMeshProUGUI>();
        descriptionText.alignment = TextAlignmentOptions.Center;
        descriptionText.fontSize = 26;
        descriptionText.color = new Color(0.1f, 0.1f, 0.1f, 1f);
        var descRt = descGo.GetComponent<RectTransform>();
        descRt.anchorMin = new Vector2(0.08f, 0.14f);
        descRt.anchorMax = new Vector2(0.92f, 0.35f);
        descRt.offsetMin = Vector2.zero;
        descRt.offsetMax = Vector2.zero;

        var btnGo = new GameObject("OKButton");
        btnGo.transform.SetParent(cardGo.transform, false);
        var btnImg = btnGo.AddComponent<Image>();
        btnImg.color = new Color(0.15f, 0.65f, 0.25f, 1f);
        okButton = btnGo.AddComponent<Button>();
        var btnRt = btnGo.GetComponent<RectTransform>();
        btnRt.anchorMin = new Vector2(0.5f, 0.03f);
        btnRt.anchorMax = new Vector2(0.5f, 0.03f);
        btnRt.pivot = new Vector2(0.5f, 0f);
        btnRt.anchoredPosition = new Vector2(0f, 12f);
        btnRt.sizeDelta = new Vector2(180, 54);

        var btnLabelGo = new GameObject("Label");
        btnLabelGo.transform.SetParent(btnGo.transform, false);
        okButtonLabel = btnLabelGo.AddComponent<TextMeshProUGUI>();
        okButtonLabel.alignment = TextAlignmentOptions.Center;
        okButtonLabel.fontSize = 28;
        okButtonLabel.fontStyle = FontStyles.Bold;
        okButtonLabel.color = Color.white;
        okButtonLabel.text = "OK";
        var btnLabelRt = btnLabelGo.GetComponent<RectTransform>();
        btnLabelRt.anchorMin = Vector2.zero;
        btnLabelRt.anchorMax = Vector2.one;
        btnLabelRt.offsetMin = Vector2.zero;
        btnLabelRt.offsetMax = Vector2.zero;

        panelRoot = overlayGo;
    }

    public void ShowCard(CardData card, Action onComplete, float autoCloseSeconds = -1f)
    {
        if (card == null)
        {
            onComplete?.Invoke();
            return;
        }

        EnsureUIReady();

        if (autoCloseRoutine != null)
        {
            StopCoroutine(autoCloseRoutine);
            autoCloseRoutine = null;
        }

        if (popRoutine != null)
        {
            StopCoroutine(popRoutine);
            popRoutine = null;
        }

        isOpen = true;
        onDismissed = onComplete;

        string deckName = card.deck == CardDeck.Chance ? "CHANCE" : "COMMUNITY";
        string cardTitle = string.IsNullOrEmpty(card.title) ? "Event Card" : card.title;
        string cardDesc = string.IsNullOrEmpty(card.message) ? "" : card.message;

        if (deckLabelText != null)
            deckLabelText.text = deckName;

        if (titleText != null)
            titleText.text = cardTitle;

        if (descriptionText != null)
            descriptionText.text = cardDesc;

        if (artworkImage != null)
        {
            artworkImage.sprite = card.cardArtwork;
            artworkImage.gameObject.SetActive(card.cardArtwork != null);
        }

        if (cardBackground != null)
            cardBackground.color = card.deck == CardDeck.Chance ? chanceColor : communityColor;

        if (okButtonLabel != null)
            okButtonLabel.text = autoCloseSeconds > 0f ? "Auto..." : "OK";

        if (okButton != null)
        {
            okButton.onClick.RemoveAllListeners();
            okButton.onClick.AddListener(Dismiss);
            okButton.interactable = autoCloseSeconds <= 0f;
        }

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);

        if (panelRoot != null)
        {
            panelRoot.SetActive(true);
            panelRoot.transform.SetAsLastSibling();
            popRoutine = StartCoroutine(PopCardRoutine());
        }

        string detailLog = string.IsNullOrWhiteSpace(cardDesc)
            ? $"[{deckName}] {cardTitle}"
            : $"[{deckName}] {cardTitle} — {cardDesc.Replace("\r\n", " | ").Replace("\n", " | ").Trim()}";
        BottomRightEventLogUI.LogCardDrawn(detailLog);

        if (autoCloseSeconds > 0f)
            autoCloseRoutine = StartCoroutine(AutoDismissAfter(autoCloseSeconds));
    }

    private IEnumerator PopCardRoutine()
    {
        RectTransform targetRt = null;
        if (cardBackground != null)
            targetRt = cardBackground.rectTransform;
        else if (panelRoot != null)
            targetRt = panelRoot.GetComponent<RectTransform>();

        if (targetRt == null) yield break;

        targetRt.localScale = Vector3.one * 0.25f;
        targetRt.localRotation = Quaternion.Euler(0f, 70f, -5f);

        float elapsed = 0f;
        while (elapsed < popDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / popDuration);
            float easeOut = 1f - Mathf.Pow(1f - t, 3f);
            float bounce = Mathf.Sin(t * Mathf.PI) * 0.08f;

            targetRt.localScale = Vector3.one * (Mathf.Lerp(0.25f, 1f, easeOut) + bounce);
            targetRt.localRotation = Quaternion.Euler(
                0f,
                Mathf.Lerp(70f, 0f, easeOut),
                Mathf.Lerp(-5f, 0f, easeOut)
            );
            yield return null;
        }

        targetRt.localScale = Vector3.one;
        targetRt.localRotation = Quaternion.identity;
        popRoutine = null;
    }

    private IEnumerator AutoDismissAfter(float seconds)
    {
        yield return new WaitForSeconds(seconds);
        autoCloseRoutine = null;
        Dismiss();
    }

    public void Dismiss()
    {
        if (!isOpen && panelRoot != null && !panelRoot.activeSelf) return;

        isOpen = false;

        if (autoCloseRoutine != null)
        {
            StopCoroutine(autoCloseRoutine);
            autoCloseRoutine = null;
        }

        if (popRoutine != null)
        {
            StopCoroutine(popRoutine);
            popRoutine = null;
        }

        if (panelRoot != null)
            panelRoot.SetActive(false);

        Action cb = onDismissed;
        onDismissed = null;

        if (cb != null)
        {
            cb.Invoke();
        }
        else
        {
            var players = UnityEngine.Object.FindObjectsByType<PlayerController>();
            bool anyMoving = false;
            foreach (var p in players)
            {
                if (p != null && p.IsMoving) { anyMoving = true; break; }
            }
            if (!anyMoving)
            {
                var dm = UnityEngine.Object.FindAnyObjectByType<DiceManager>();
                if (dm != null) dm.ReadyForNextTurn();
            }
        }
    }
}