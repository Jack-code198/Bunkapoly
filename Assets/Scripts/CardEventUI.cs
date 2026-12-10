using System;
using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class CardEventUI : MonoBehaviour
{
    public static CardEventUI Instance { get; private set; }

    [Serializable]
    public struct EffectTypeSfx
    {
        public CardEffectType effectType;
        public AudioClip clip;
    }

    [Header("UI References")]
    public GameObject panelRoot;
    public Image cardBackground;
    public TextMeshProUGUI deckLabelText;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI descriptionText;
    public Image artworkImage;
    public Button okButton;
    public TextMeshProUGUI okButtonLabel;
    public bool IsOpen => isOpen;

    [Header("Deck Styling")]
    [Header("Deck label (text at the top of the card)")]
    [Tooltip("Leave empty to hide the label completely.")]
    public string chanceLabel = "CHANCE CARD";
    [UnityEngine.Serialization.FormerlySerializedAs("communityLabel")]
    public string eventLabel = "EVENT CARD";

    public Color chanceColor = new Color(1.0f, 0.78f, 0.25f, 1f);
    [UnityEngine.Serialization.FormerlySerializedAs("communityColor")]
    public Color eventColor = new Color(0.35f, 0.75f, 1.0f, 1f);

    [Header("Card Layout (art area is a share of the card: 0 = left/bottom, 1 = right/top)")]
    public Vector2 cardSize = new Vector2(500f, 700f);
    [Tooltip("The card-back picture has some empty margin, so it looks smaller than the full panel. After the flip the front face is shrunk by this share of the card " +
             "(x = left+right each, y = top+bottom each) so it matches the size of the visible card back. 0 = off. Raise it if the front is still bigger than the back, lower it if it is smaller.")]
    public Vector2 frontInset = new Vector2(0.09f, 0.03f);
    public Vector2 artAnchorMin = new Vector2(0.06f, 0.28f);
    public Vector2 artAnchorMax = new Vector2(0.94f, 0.82f);

    [Header("Card size / art size (used EVERY time a card is shown, so they work with a hand-made card UI too)")]
    [Tooltip("ON = the picture area below is applied to the Artwork Image each time a card opens (overrides what is set in the scene).")]
    public bool applyArtLayout = true;
    [Tooltip("Where the picture sits on the card (0 = left/bottom, 1 = right/top). Wider = bigger picture.")]
    public Vector2 artAreaMin = new Vector2(0.03f, 0.27f);
    public Vector2 artAreaMax = new Vector2(0.97f, 0.83f);
    [Tooltip("Makes the WHOLE card bigger (1 = old size). Try 1.2 - 1.4.")]
    public float cardScale = 1.25f;

    [Header("Pop Animation")]
    public float popDuration = 0.28f;

    [Header("Flip Animation (card appears face-down, then flips)")]
    public bool useFlip = true;
    [Tooltip("Seconds the card stays face-down before it flips by itself. The player can also click the card to flip it at once.")]
    public float flipDelay = 0.8f;
    public float flipDuration = 0.45f;
    [Tooltip("Text on the face-down card when the card has no Card Back Artwork.")]
    public string backText = "?";

    [Header("Sound Effects")]
    public AudioSource sfxSource;
    public AudioClip flipSfx;
    public AudioClip defaultCardSfx;
    [Tooltip("Fallback SFX per CardEffectType when a CardData has no dedicated sfxClip assigned.")]
    public EffectTypeSfx[] effectTypeSounds;

    private Image backCover;
    private Button backCoverButton;
    private TextMeshProUGUI backCoverLabel;
    private bool flipRequested;

    private CardData currentCard;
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
        cardRt.sizeDelta = cardSize;

        var deckGo = new GameObject("DeckLabel");
        deckGo.transform.SetParent(cardGo.transform, false);
        deckLabelText = deckGo.AddComponent<TextMeshProUGUI>();
        deckLabelText.alignment = TextAlignmentOptions.Center;
        deckLabelText.fontSize = 26;
        deckLabelText.fontStyle = FontStyles.Bold;
        deckLabelText.color = new Color(0.12f, 0.12f, 0.12f, 1f);
        var deckRt = deckGo.GetComponent<RectTransform>();
        deckRt.anchorMin = new Vector2(0.08f, 0.91f);
        deckRt.anchorMax = new Vector2(0.92f, 0.98f);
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
        titleRt.anchorMin = new Vector2(0.08f, 0.83f);
        titleRt.anchorMax = new Vector2(0.92f, 0.91f);
        titleRt.offsetMin = Vector2.zero;
        titleRt.offsetMax = Vector2.zero;

        var artGo = new GameObject("ArtworkImage");
        artGo.transform.SetParent(cardGo.transform, false);
        artworkImage = artGo.AddComponent<Image>();
        artworkImage.preserveAspect = true;
        var artRt = artGo.GetComponent<RectTransform>();
        artRt.anchorMin = artAnchorMin;
        artRt.anchorMax = artAnchorMax;
        artRt.offsetMin = Vector2.zero;
        artRt.offsetMax = Vector2.zero;

        var descGo = new GameObject("DescriptionText");
        descGo.transform.SetParent(cardGo.transform, false);
        descriptionText = descGo.AddComponent<TextMeshProUGUI>();
        descriptionText.alignment = TextAlignmentOptions.Center;
        descriptionText.fontSize = 26;
        descriptionText.enableAutoSizing = true;   // long descriptions shrink instead of overflowing
        descriptionText.fontSizeMin = 16;
        descriptionText.fontSizeMax = 26;
        descriptionText.color = new Color(0.1f, 0.1f, 0.1f, 1f);
        var descRt = descGo.GetComponent<RectTransform>();
        descRt.anchorMin = new Vector2(0.08f, 0.135f);
        descRt.anchorMax = new Vector2(0.92f, 0.275f);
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

    private AudioClip ResolveCardSfx(CardData card)
    {
        if (card == null) return defaultCardSfx;

        if (card.sfxClip != null) return card.sfxClip;

        if (card.effects != null && effectTypeSounds != null)
        {
            foreach (var eff in card.effects)
            {
                if (eff == null) continue;
                foreach (var entry in effectTypeSounds)
                {
                    if (entry.effectType == eff.type && entry.clip != null)
                        return entry.clip;
                }
            }
        }

        return defaultCardSfx;
    }

    private void PlaySfx(AudioClip clip)
    {
        if (clip == null) return;

        if (sfxSource != null)
        {
            sfxSource.PlayOneShot(clip);
        }
        else if (Camera.main != null)
        {
            AudioSource.PlayClipAtPoint(clip, Camera.main.transform.position);
        }
    }

    public void ShowCard(CardData card, Action onComplete, float autoCloseSeconds = -1f, bool hideRollButton = true)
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
        currentCard = card;
        onDismissed = onComplete;

        string deckName = card.deck == CardDeck.Chance ? chanceLabel : eventLabel;
        string cardTitle = string.IsNullOrEmpty(card.title) ? "Event Card" : card.title;
        string cardDesc = string.IsNullOrEmpty(card.message) ? "" : card.message;

        if (deckLabelText != null)
        {
            deckLabelText.text = deckName;
            deckLabelText.gameObject.SetActive(!string.IsNullOrEmpty(deckName));
        }

        if (titleText != null)
            titleText.text = cardTitle;

        if (descriptionText != null)
            descriptionText.text = cardDesc;

        if (artworkImage != null)
        {
            artworkImage.sprite = card.cardArtwork;
            artworkImage.gameObject.SetActive(card.cardArtwork != null);
            if (applyArtLayout)
            {
                RectTransform art = artworkImage.rectTransform;
                art.anchorMin = artAreaMin;
                art.anchorMax = artAreaMax;
                art.offsetMin = Vector2.zero;
                art.offsetMax = Vector2.zero;
                artworkImage.preserveAspect = true;
            }
        }

        if (cardBackground != null)
            cardBackground.color = card.deck == CardDeck.Chance ? chanceColor : eventColor;

        if (okButtonLabel != null)
            okButtonLabel.text = "OK";

        if (okButton != null)
        {
            okButton.onClick.RemoveAllListeners();
            okButton.onClick.AddListener(Dismiss);
            okButton.interactable = autoCloseSeconds <= 0f && !useFlip;   // enabled after the flip
            // a card that closes by itself has NO OK button (nobody has to press anything)
            okButton.gameObject.SetActive(autoCloseSeconds <= 0f);
        }

        if (useFlip) SetupBackCover(card);
        else { if (backCover != null) backCover.gameObject.SetActive(false); ApplyPanelSize(false); }

        if (hideRollButton && GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);

        if (panelRoot != null)
        {
            panelRoot.SetActive(true);
            panelRoot.transform.SetAsLastSibling();
            popRoutine = StartCoroutine(ShowSequenceRoutine(autoCloseSeconds > 0f));
        }

        if (!useFlip)
        {
            PlaySfx(ResolveCardSfx(card));
        }

        string detailLog = string.IsNullOrWhiteSpace(cardDesc)
            ? $"[{deckName}] {cardTitle}"
            : $"[{deckName}] {cardTitle} — {cardDesc.Replace("\r\n", " | ").Replace("\n", " | ").Trim()}";
        BottomRightEventLogUI.LogCardDrawn(detailLog);

        if (autoCloseSeconds > 0f)
            autoCloseRoutine = StartCoroutine(AutoDismissAfter(autoCloseSeconds));
    }

    private void EnsureBackCover()
    {
        if (backCover != null || cardBackground == null) return;

        var go = new GameObject("CardBackCover");
        go.transform.SetParent(cardBackground.transform, false);
        backCover = go.AddComponent<Image>();
        backCover.preserveAspect = false;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        go.AddComponent<KeepSquareUI>();

        backCoverButton = go.AddComponent<Button>();
        backCoverButton.transition = Selectable.Transition.None;
        backCoverButton.onClick.AddListener(() => flipRequested = true);

        var lblGo = new GameObject("Label");
        lblGo.transform.SetParent(go.transform, false);
        backCoverLabel = lblGo.AddComponent<TextMeshProUGUI>();
        backCoverLabel.alignment = TextAlignmentOptions.Center;
        backCoverLabel.fontSize = 180;
        backCoverLabel.fontStyle = FontStyles.Bold;
        backCoverLabel.color = new Color(1f, 1f, 1f, 0.85f);
        backCoverLabel.raycastTarget = false;
        var lrt = lblGo.GetComponent<RectTransform>();
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one;
        lrt.offsetMin = Vector2.zero; lrt.offsetMax = Vector2.zero;

        go.SetActive(false);
    }

    private Vector2 fullPanelSize;
    private bool fullPanelSizeKnown;

    private void ApplyPanelSize(bool front)
    {
        if (cardBackground == null) return;
        RectTransform rt = cardBackground.rectTransform;
        if (rt.anchorMin != rt.anchorMax) return;           // stretched panels are left alone
        if (!fullPanelSizeKnown) { fullPanelSize = rt.sizeDelta; fullPanelSizeKnown = true; }
        Vector2 k = front ? new Vector2(1f - 2f * Mathf.Clamp(frontInset.x, 0f, 0.4f), 1f - 2f * Mathf.Clamp(frontInset.y, 0f, 0.4f)) : Vector2.one;
        rt.sizeDelta = new Vector2(fullPanelSize.x * k.x, fullPanelSize.y * k.y);
    }

    private void RestorePanelColor()
    {
        if (cardBackground == null) return;
        Color c = cardBackground.color;
        if (c.a > 0.01f) return;
        cardBackground.color = (currentCardDeck == CardDeck.Chance) ? chanceColor : eventColor;
    }

    private CardDeck currentCardDeck = CardDeck.Chance;
    private bool currentBackHasArt;

    private void SetupBackCover(CardData card)
    {
        EnsureBackCover();
        if (backCover == null) return;
        currentCardDeck = card.deck;
        currentBackHasArt = card.cardBackArtwork != null;
        ApplyPanelSize(false);                            // face-down: full size

        backCover.transform.SetAsLastSibling();
        if (card.cardBackArtwork != null)
        {
            backCover.sprite = card.cardBackArtwork;
            backCover.color = Color.white;
            backCover.preserveAspect = false;
            // Face-down: show ONLY the card-back art, no coloured panel (yellow border) around it.
            if (cardBackground != null) cardBackground.color = new Color(1f, 1f, 1f, 0f);
            if (backCoverLabel != null) backCoverLabel.gameObject.SetActive(false);
        }
        else
        {
            Color baseCol = card.deck == CardDeck.Chance ? chanceColor : eventColor;
            backCover.sprite = null;
            backCover.color = new Color(baseCol.r * 0.55f, baseCol.g * 0.55f, baseCol.b * 0.55f, 1f);
            if (backCoverLabel != null)
            {
                backCoverLabel.text = backText;
                backCoverLabel.gameObject.SetActive(!string.IsNullOrEmpty(backText));
            }
        }
        backCover.gameObject.SetActive(true);
    }

    private IEnumerator ShowSequenceRoutine(bool autoMode)
    {
        yield return PopCardRoutine();

        RectTransform rt = cardBackground != null ? cardBackground.rectTransform : null;
        if (useFlip && rt != null && backCover != null && backCover.gameObject.activeSelf)
        {
            // wait face-down (click to flip sooner)
            float w = 0f;
            flipRequested = autoMode;   // auto-closing cards (bots' cards) flip right away
            while (!flipRequested && w < flipDelay) { w += Time.unscaledDeltaTime; yield return null; }

            float half = Mathf.Max(0.05f, flipDuration * 0.5f);
            float e = 0f;
            while (e < half)
            {
                e += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(e / half);
                rt.localRotation = Quaternion.Euler(0f, Mathf.Lerp(0f, 90f, t * t), 0f);
                yield return null;
            }

            backCover.gameObject.SetActive(false);   // now the front is visible
            RestorePanelColor();                      // the yellow panel comes back behind the front face
            if (currentBackHasArt) ApplyPanelSize(true);   // front = same size as the visible card back
            PlaySfx(flipSfx);
            PlaySfx(ResolveCardSfx(currentCard));

            e = 0f;
            while (e < half)
            {
                e += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(e / half);
                float ease = 1f - (1f - t) * (1f - t);
                rt.localRotation = Quaternion.Euler(0f, Mathf.Lerp(-90f, 0f, ease), 0f);
                yield return null;
            }
            rt.localRotation = Quaternion.identity;
        }

        if (okButton != null) okButton.interactable = true;   // OK works in auto mode too (the card also closes by itself)
        popRoutine = null;
    }

    private IEnumerator PopCardRoutine()
    {
        RectTransform targetRt = null;
        if (cardBackground != null)
            targetRt = cardBackground.rectTransform;
        else if (panelRoot != null)
            targetRt = panelRoot.GetComponent<RectTransform>();

        if (targetRt == null) yield break;

        float startY = (useFlip && backCover != null && backCover.gameObject.activeSelf) ? 0f : 70f;
        float ks = Mathf.Max(0.2f, cardScale);
        targetRt.localScale = Vector3.one * 0.25f * ks;
        targetRt.localRotation = Quaternion.Euler(0f, startY, -5f);

        float elapsed = 0f;
        while (elapsed < popDuration)
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / popDuration);
            float easeOut = 1f - Mathf.Pow(1f - t, 3f);
            float bounce = Mathf.Sin(t * Mathf.PI) * 0.08f;

            targetRt.localScale = Vector3.one * (Mathf.Lerp(0.25f, 1f, easeOut) + bounce) * ks;
            targetRt.localRotation = Quaternion.Euler(
                0f,
                Mathf.Lerp(startY, 0f, easeOut),
                Mathf.Lerp(-5f, 0f, easeOut)
            );
            yield return null;
        }

        targetRt.localScale = Vector3.one * ks;
        targetRt.localRotation = Quaternion.identity;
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
        currentCard = null;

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