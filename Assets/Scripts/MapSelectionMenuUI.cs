using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using Unity.Netcode;
using System.Text;

public class MapSelectionMenuUI : MonoBehaviour
{
    [Header("Top Left: Player Info & Avatar")]
    public Button playerProfileOpenButton;
    public Image topLeftAvatarImage;
    public TextMeshProUGUI topLeftPlayerNameText;
    public Sprite defaultAvatarSprite;

    [Header("Top Right: Tutorial & Host")]
    public Button tutorialGuideOpenButton;
    public Button hostSettingOpenButton;

    [Header("Map Cards (Japan & China)")]
    public string japanSceneName = "MainGame";
    public string chinaSceneName = "MainGame";
    public Button japanPlayButton;
    public Button chinaPlayButton;
    public Image japanPreviewImage;
    public Image chinaPreviewImage;

    [Header("Popups")]
    public GameObject playerProfilePopup;
    public GameObject tutorialGuidePopup;
    public GameObject hostSettingPopup;

    [Header("Player Profile Popup Controls")]
    public TMP_InputField nameInputField;
    public Button uploadImageButton;
    public Image popupAvatarPreviewImage;
    public TextMeshProUGUI profileHintText;
    public Button closeProfileButton;

    [Header("Tutorial Guide Popup Controls")]
    public Button closeTutorialButton;

    [Header("Host Setting Popup Controls")]
    public TMP_InputField startingIPInput;
    public Slider rollTimeSlider;
    public TextMeshProUGUI rollTimeText;
    public TMP_Dropdown botCountDropdown;
    [Tooltip("Optional: number of human players (1-4). Index 0 = 1 player.")]
    public TMP_Dropdown humanCountDropdown;
    [Tooltip("Optional: game mode dropdown. Option 1 = Board Game (the current game), option 2 = 3D (third person). Duplicate your Bot Count dropdown, put it where you want and drag it here.")]
    public TMP_Dropdown modeDropdown;
    public Button closeHostButton;

    [Header("Host Setting look (same font as the main menu)")]
    [Tooltip("Font for the Host Setting labels and dropdowns. Empty = Anton SDF (the main menu button font).")]
    public TMP_FontAsset hostPanelFont;
    [Tooltip("Text colour on the white boxes (dropdowns, input fields).")]
    public Color hostBoxTextColor = new Color(0.10f, 0.31f, 0.66f, 1f);
    [Tooltip("Text colour of the labels on the dark panel (Game Mode, Players + Bots, Roll Time...).")]
    public Color hostLabelColor = new Color(0.49f, 0.77f, 1f, 1f);
    [Tooltip("Font size of the rows in an opened dropdown list.")]
    public float dropdownItemFontSize = 24f;
    [Tooltip("Height of one row in an opened dropdown list.")]
    public float dropdownItemHeight = 40f;

    [Header("Optional: Player list text in menu")]
    public TextMeshProUGUI playerListText;

    private void Start()
    {
        Time.timeScale = 1f;
        MatchSessionData.defaultAvatarSprite = defaultAvatarSprite;

        if (japanPreviewImage != null && japanPreviewImage.sprite != null)
            japanPreviewImage.preserveAspect = true;

        if (chinaPreviewImage != null && chinaPreviewImage.sprite != null)
            chinaPreviewImage.preserveAspect = true;

        if (playerProfileOpenButton != null)
            playerProfileOpenButton.onClick.AddListener(() => OpenPopup(playerProfilePopup));

        if (tutorialGuideOpenButton != null)
            tutorialGuideOpenButton.onClick.AddListener(() => OpenPopup(tutorialGuidePopup));

        if (hostSettingOpenButton != null)
            hostSettingOpenButton.onClick.AddListener(() => OpenPopup(hostSettingPopup));

        if (japanPlayButton != null)
            japanPlayButton.onClick.AddListener(() => LaunchMap("Japan", japanSceneName));

        if (chinaPlayButton != null)
            chinaPlayButton.onClick.AddListener(() => LaunchMap("China", chinaSceneName));

        if (closeProfileButton != null)
            closeProfileButton.onClick.AddListener(CloseAllPopups);

        if (closeTutorialButton != null)
            closeTutorialButton.onClick.AddListener(CloseAllPopups);

        if (closeHostButton != null)
            closeHostButton.onClick.AddListener(() =>
            {
                // Starting IP below the minimum: show the warning in the status text and keep the popup open.
                if (!CheckStartingIp()) return;
                SaveHostSettings();
                CloseAllPopups();
            });

        if (nameInputField != null)
        {
            nameInputField.text = MatchSessionData.PlayerName;
            nameInputField.onEndEdit.AddListener(OnNameEdited);
        }

        if (uploadImageButton != null)
            uploadImageButton.onClick.AddListener(OnUploadAvatarClicked);

        InitHostInputs();
        CloseAllPopups();
        RefreshPlayerHeaderAndAvatar();
        RefreshPlayerListUI();
    }

    private void OnEnable()
    {
        MatchSessionData.OnProfileUpdated += RefreshPlayerHeaderAndAvatar;
        RoomPlayerState.OnAnyPlayerStateUpdated += RefreshPlayerListUI;
    }

    private void OnDisable()
    {
        MatchSessionData.OnProfileUpdated -= RefreshPlayerHeaderAndAvatar;
        RoomPlayerState.OnAnyPlayerStateUpdated -= RefreshPlayerListUI;
    }

    /// <summary>Called by HostSettingManager whenever the room membership changes.</summary>
    public void RefreshPlayerListUI()
    {
        if (playerListText == null) return;

        RoomPlayerState[] states = FindObjectsByType<RoomPlayerState>();
        System.Array.Sort(states, (a, b) => a.OwnerClientId.CompareTo(b.OwnerClientId));

        StringBuilder sb = new StringBuilder();
        foreach (RoomPlayerState s in states)
        {
            if (s == null || !s.IsSpawned) continue;
            sb.AppendLine(s.NetworkPlayerName.Value.ToString());
        }
        playerListText.text = sb.ToString();
    }

    private void OpenPopup(GameObject targetPopup)
    {
        // pressing the button of a popup that is already open closes it (like its Close button does)
        if (targetPopup != null && targetPopup.activeSelf)
        {
            if (targetPopup == hostSettingPopup)
            {
                if (!CheckStartingIp()) return;   // same rule as the Close button: keep it open and show the warning
                SaveHostSettings();
            }
            CloseAllPopups();
            return;
        }

        CloseAllPopups();
        if (targetPopup != null)
        {
            targetPopup.SetActive(true);
            targetPopup.transform.SetAsLastSibling();
        }
        RefreshPlayerHeaderAndAvatar();
    }

    public void CloseAllPopups()
    {
        if (playerProfilePopup != null) playerProfilePopup.SetActive(false);
        if (tutorialGuidePopup != null) tutorialGuidePopup.SetActive(false);
        if (hostSettingPopup != null) hostSettingPopup.SetActive(false);
    }

    private void OnNameEdited(string newName)
    {
        MatchSessionData.PlayerName = newName;
        if (nameInputField != null)
            nameInputField.text = MatchSessionData.PlayerName;

        RefreshPlayerHeaderAndAvatar();
        if (profileHintText != null)
            profileHintText.text = "Name updated.";
    }

    private void OnUploadAvatarClicked()
    {
#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
        string selectedPath = WindowsAvatarFileDialog.PickImageFile();
        if (!string.IsNullOrEmpty(selectedPath))
        {
            MatchSessionData.AvatarFilePath = selectedPath;
            RefreshPlayerHeaderAndAvatar();
            if (profileHintText != null)
                profileHintText.text = "Avatar updated!";
        }
        else if (profileHintText != null)
        {
            profileHintText.text = "No image selected.";
        }
#else
        if (profileHintText != null)
            profileHintText.text = "Image upload is only configured for Windows.";
#endif
    }

    [Header("Top-left name box")]
    [Tooltip("The name box grows to the right for long names, up to this width.")]
    public float nameMaxWidth = 700f;

    private float nameBaseTextW = -1f;
    private float nameBaseParentW;

    /// <summary>Keeps the name on ONE line and stretches the grey box to the right when the name is long.</summary>
    private void FitNameWidth()
    {
        TextMeshProUGUI t = topLeftPlayerNameText;
        if (t == null) return;

        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;

        RectTransform tr = t.rectTransform;
        RectTransform pr = tr.parent as RectTransform;
        bool parentIsBox = pr != null && pr.GetComponent<Image>() != null;

        if (nameBaseTextW < 0f)
        {
            nameBaseTextW = Mathf.Max(1f, tr.rect.width);
            nameBaseParentW = pr != null ? pr.rect.width : 0f;
        }

        float need = t.GetPreferredValues(t.text).x + 8f;
        float extra = Mathf.Clamp(need - nameBaseTextW, 0f, Mathf.Max(0f, nameMaxWidth - nameBaseTextW));

        bool stretch = !Mathf.Approximately(tr.anchorMin.x, tr.anchorMax.x);
        if (!stretch)
        {
            float wantText = nameBaseTextW + extra;
            float d = wantText - tr.rect.width;
            if (Mathf.Abs(d) > 0.5f)
            {
                tr.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, wantText);
                tr.anchoredPosition += new Vector2(d * tr.pivot.x, 0f);
            }
        }

        if (parentIsBox)
        {
            float wantParent = nameBaseParentW + extra;
            float pd = wantParent - pr.rect.width;
            if (Mathf.Abs(pd) > 0.5f)
            {
                pr.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, wantParent);
                pr.anchoredPosition += new Vector2(pd * pr.pivot.x, 0f);
            }
        }
    }

    public void RefreshPlayerHeaderAndAvatar()
    {
        string currentName = MatchSessionData.PlayerName;
        Sprite avatar = MatchSessionData.GetAvatarSprite();

        if (topLeftPlayerNameText != null)
        {
            topLeftPlayerNameText.text = currentName;
            FitNameWidth();
        }

        if (topLeftAvatarImage != null && avatar != null)
        {
            topLeftAvatarImage.sprite = avatar;
            topLeftAvatarImage.color = Color.white;
        }

        if (popupAvatarPreviewImage != null && avatar != null)
        {
            popupAvatarPreviewImage.sprite = avatar;
            popupAvatarPreviewImage.color = Color.white;
        }
    }

    // Dropdowns saved in the scene sometimes come back with Unity's default "Option A/B/C".
    // Rebuild them in code so the choices are always correct.
    /// <summary>"1 Player + 3 Bots" ... "4 Players + 0 Bots" (Board Game) or up to "5 Players + 0 Bots" (Brawl).</summary>
    private static string[] CountLabels(int total)
    {
        var l = new string[total];
        for (int i = 0; i < total; i++)
        {
            int humans = i + 1, bots = total - humans;
            l[i] = humans + (humans == 1 ? " Player + " : " Players + ") + bots + (bots == 1 ? " Bot" : " Bots");
        }
        return l;
    }

    private static string[] NumberLabels(int from, int to, string one, string many)
    {
        var l = new string[to - from + 1];
        for (int i = from; i <= to; i++) l[i - from] = i + " " + (i == 1 ? one : many);
        return l;
    }

    /// <summary>True when only one dropdown is assigned: it then controls humans AND bots together.</summary>
    private bool UseCombinedModeDropdown =>
        botCountDropdown != null && (humanCountDropdown == null || humanCountDropdown == botCountDropdown);

    private static void EnsureOptions(TMP_Dropdown dd, string[] labels)
    {
        if (dd == null) return;

        bool ok = dd.options != null && dd.options.Count == labels.Length;
        if (ok)
        {
            for (int i = 0; i < labels.Length; i++)
            {
                if (dd.options[i].text != labels[i]) { ok = false; break; }
            }
        }
        if (ok) return;

        dd.ClearOptions();
        dd.AddOptions(new System.Collections.Generic.List<string>(labels));
    }

    private bool modeRowArranged;

    /// <summary>
    /// The Mode dropdown and the "players + bots" dropdown sit on the same spot in the Host Setting panel:
    /// put them side by side (Game Mode left, Players + Bots right), each with its own label.
    /// The players + bots choice is shared: Board Game and Brawl both use it.
    /// </summary>
    private void ArrangeModeAndCountRow()
    {
        if (modeRowArranged || modeDropdown == null || botCountDropdown == null || modeDropdown == botCountDropdown) return;
        RectTransform mr = modeDropdown.transform as RectTransform, br = botCountDropdown.transform as RectTransform;
        if (mr == null || br == null || mr.parent != br.parent) return;
        if (Vector2.Distance(mr.anchoredPosition, br.anchoredPosition) > 5f) { modeRowArranged = true; return; }   // already laid out by hand
        modeRowArranged = true;

        float w = br.sizeDelta.x, gap = 20f, half = (w - gap) * 0.5f;
        Vector2 p = br.anchoredPosition;
        mr.sizeDelta = new Vector2(half, br.sizeDelta.y);
        br.sizeDelta = new Vector2(half, br.sizeDelta.y);
        mr.anchoredPosition = new Vector2(p.x - (half + gap) * 0.5f, p.y);
        br.anchoredPosition = new Vector2(p.x + (half + gap) * 0.5f, p.y);

        Transform label = br.parent.Find("Label_BotCount");
        if (label is RectTransform lr)
        {
            Vector2 lp = lr.anchoredPosition;
            RectTransform modeLabel = Instantiate(lr.gameObject, lr.parent).transform as RectTransform;
            modeLabel.name = "Label_Mode";
            modeLabel.sizeDelta = new Vector2(half, lr.sizeDelta.y);
            modeLabel.anchoredPosition = new Vector2(lp.x - (half + gap) * 0.5f, lp.y);
            lr.sizeDelta = new Vector2(half, lr.sizeDelta.y);
            lr.anchoredPosition = new Vector2(lp.x + (half + gap) * 0.5f, lp.y);
            TMP_Text mt = modeLabel.GetComponent<TMP_Text>(); if (mt != null) mt.text = "Game Mode";
            TMP_Text bt = lr.GetComponent<TMP_Text>(); if (bt != null) bt.text = "Players + Bots";
        }
        // smaller caption text so "1 Player + 3 Bots" fits the narrower box
        foreach (TMP_Dropdown dd in new[] { modeDropdown, botCountDropdown })
            if (dd.captionText != null) { dd.captionText.enableAutoSizing = true; dd.captionText.fontSizeMin = 12; dd.captionText.fontSizeMax = Mathf.Max(18, dd.captionText.fontSize); }
    }

    private bool hostPanelStyled;
    /// <summary>Host Setting panel: main menu font, blue text, bigger dropdown captions and lists. Buttons keep their own look.</summary>
    private void StyleHostPanel()
    {
        if (hostPanelStyled || botCountDropdown == null) return;
        hostPanelStyled = true;
        TMP_FontAsset font = hostPanelFont != null ? hostPanelFont : Resources.Load<TMP_FontAsset>("Fonts & Materials/Anton SDF");
        Transform panel = botCountDropdown.transform.parent;
        if (panel == null) return;

        foreach (TMP_Text t in panel.GetComponentsInChildren<TMP_Text>(true))
        {
            if (t.GetComponentInParent<Button>(true) != null) continue;   // buttons keep their style
            bool onBox = t.GetComponentInParent<TMP_Dropdown>(true) != null || t.GetComponentInParent<TMP_InputField>(true) != null;
            if (font != null) t.font = font;
            Color c = onBox ? hostBoxTextColor : hostLabelColor;
            if (t.name == "Placeholder") c.a = 0.5f;
            t.color = c;
            t.enableVertexGradient = false;
        }

        foreach (TMP_Dropdown dd in new[] { modeDropdown, botCountDropdown, humanCountDropdown })
        {
            if (dd == null) continue;
            if (dd.captionText != null)
            {
                dd.captionText.enableAutoSizing = true;
                dd.captionText.fontSizeMin = 16;
                dd.captionText.fontSizeMax = 30;
                dd.captionText.textWrappingMode = TextWrappingModes.NoWrap;
            }
            if (dd.itemText != null)
            {
                // one line per option: a long one ("2 Players + 3 Bots") gets a bit smaller instead of breaking in two
                dd.itemText.textWrappingMode = TextWrappingModes.NoWrap;
                dd.itemText.enableAutoSizing = true;
                dd.itemText.fontSizeMin = 14;
                dd.itemText.fontSizeMax = dropdownItemFontSize;
                RectTransform item = dd.itemText.transform.parent as RectTransform;   // "Item"
                if (item != null)
                {
                    item.sizeDelta = new Vector2(item.sizeDelta.x, dropdownItemHeight);
                    if (item.parent is RectTransform content) content.sizeDelta = new Vector2(content.sizeDelta.x, dropdownItemHeight);
                }
            }
        }
    }

    /// <summary>Every option on screen at once: list exactly as tall as its rows, no scrollbar. Call after the options change.</summary>
    private void FitDropdownLists()
    {
        foreach (TMP_Dropdown dd in new[] { modeDropdown, botCountDropdown, humanCountDropdown })
        {
            if (dd == null || dd.template == null) continue;
            int n = Mathf.Max(1, dd.options.Count);
            dd.template.sizeDelta = new Vector2(dd.template.sizeDelta.x, dropdownItemHeight * n + 12f);
            ScrollRect sr = dd.template.GetComponent<ScrollRect>();
            if (sr != null)
            {
                if (sr.verticalScrollbar != null) { sr.verticalScrollbar.gameObject.SetActive(false); sr.verticalScrollbar = null; }
                if (sr.viewport != null) sr.viewport.offsetMax = new Vector2(0f, sr.viewport.offsetMax.y);   // use the scrollbar's width for the text
            }
        }
    }

    /// <summary>The Players + Bots choices of a mode. Training is played alone: just "None".</summary>
    private static string[] CountLabelsFor(int mode) =>
        mode == MatchSessionData.ModeTraining ? new[] { "None" } : CountLabels(MatchSessionData.MaxPlayersFor(mode));

    private void InitHostInputs()
    {
        ArrangeModeAndCountRow();
        StyleHostPanel();
        if (UseCombinedModeDropdown)
        {
            // ONE dropdown decides both numbers: "1 Player + 3 Bots" ... (4 in total for Board Game, 5 for Brawl)
            EnsureOptions(botCountDropdown, CountLabelsFor(MatchSessionData.GameMode));
        }
        else
        {
            EnsureOptions(botCountDropdown, MatchSessionData.IsTraining ? new[] { "None" } : NumberLabels(0, MatchSessionData.MaxPlayers - 1, "Bot", "Bots"));
            EnsureOptions(humanCountDropdown, MatchSessionData.IsTraining ? new[] { "None" } : NumberLabels(1, MatchSessionData.MaxPlayers, "Player", "Players"));
        }

        if (modeDropdown != null)
        {
            EnsureOptions(modeDropdown, new[] { "Board Game", "Brawl (3D)", "Training (3D)" });
            modeDropdown.SetValueWithoutNotify(Mathf.Clamp(MatchSessionData.GameMode, 0, 2));
            modeDropdown.RefreshShownValue();
            modeDropdown.onValueChanged.RemoveAllListeners();
            modeDropdown.onValueChanged.AddListener(OnModeChanged);   // applies at once (and changes how many players fit)
        }

        if (startingIPInput != null)
            startingIPInput.text = MatchSessionData.StartingIP.ToString();

        if (rollTimeSlider != null)
        {
            rollTimeSlider.value = MatchSessionData.RollTimeLimit;
            rollTimeSlider.onValueChanged.AddListener(v =>
            {
                if (rollTimeText != null)
                    rollTimeText.text = $"{Mathf.RoundToInt(v)}s";
            });

            if (rollTimeText != null)
                rollTimeText.text = $"{Mathf.RoundToInt(rollTimeSlider.value)}s";
        }

        if (UseCombinedModeDropdown)
        {
            botCountDropdown.SetValueWithoutNotify(Mathf.Clamp(MatchSessionData.TargetHumanCount - 1, 0, MatchSessionData.MaxPlayers - 1));
            botCountDropdown.RefreshShownValue();
        }
        else if (botCountDropdown != null)
        {
            botCountDropdown.SetValueWithoutNotify(Mathf.Clamp(MatchSessionData.BotCount, 0, MatchSessionData.MaxPlayers - 1));
            botCountDropdown.RefreshShownValue();
        }

        if (humanCountDropdown != null && !UseCombinedModeDropdown)
        {
            humanCountDropdown.SetValueWithoutNotify(Mathf.Clamp(MatchSessionData.TargetHumanCount - 1, 0, MatchSessionData.MaxPlayers - 1));
            humanCountDropdown.RefreshShownValue();
        }

        // the player / bot count applies at once (no need to press Save & Close for it)
        if (countsChangedAction == null) countsChangedAction = _ => ApplyCountsLive();
        if (botCountDropdown != null) { botCountDropdown.onValueChanged.RemoveListener(countsChangedAction); botCountDropdown.onValueChanged.AddListener(countsChangedAction); }
        if (humanCountDropdown != null && humanCountDropdown != botCountDropdown) { humanCountDropdown.onValueChanged.RemoveListener(countsChangedAction); humanCountDropdown.onValueChanged.AddListener(countsChangedAction); }
        FitDropdownLists();
    }

    private UnityEngine.Events.UnityAction<int> countsChangedAction;

    /// <summary>
    /// Game mode changed: Board Game fits 4 players, Brawl fits 5. Rebuild the Players + Bots list for the new mode,
    /// keep the number of humans (if it still fits) and fill the rest with bots. The lobby follows straight away.
    /// </summary>
    private void OnModeChanged(int v)
    {
        int newMax = MatchSessionData.MaxPlayersFor(v);
        var nm = NetworkManager.Singleton;
        int inRoom = nm != null && nm.IsListening && nm.IsServer ? nm.ConnectedClientsIds.Count : 1;
        if (inRoom > newMax)
        {
            // more people in the room than the new mode allows: stay in the old mode
            if (modeDropdown != null) { modeDropdown.SetValueWithoutNotify(MatchSessionData.GameMode); modeDropdown.RefreshShownValue(); }
            if (HostSettingManager.Instance != null)
                HostSettingManager.Instance.SetStatus(inRoom + " players are in the room - " + (v == MatchSessionData.ModeBoardGame ? "Board Game" : "this mode") + " allows " + newMax + ".");
            return;
        }

        int humans = MatchSessionData.TargetHumanCount;   // read before the mode changes the limit
        MatchSessionData.GameMode = v;
        humans = Mathf.Clamp(humans, 1, newMax);
        MatchSessionData.TargetHumanCount = humans;
        MatchSessionData.BotCount = newMax - humans;

        if (UseCombinedModeDropdown)
        {
            EnsureOptions(botCountDropdown, CountLabelsFor(v));
            botCountDropdown.SetValueWithoutNotify(humans - 1);
            botCountDropdown.RefreshShownValue();
        }
        else
        {
            bool training = v == MatchSessionData.ModeTraining;
            if (botCountDropdown != null)
            {
                EnsureOptions(botCountDropdown, training ? new[] { "None" } : NumberLabels(0, newMax - 1, "Bot", "Bots"));
                botCountDropdown.SetValueWithoutNotify(MatchSessionData.BotCount);
                botCountDropdown.RefreshShownValue();
            }
            if (humanCountDropdown != null)
            {
                EnsureOptions(humanCountDropdown, training ? new[] { "None" } : NumberLabels(1, newMax, "Player", "Players"));
                humanCountDropdown.SetValueWithoutNotify(humans - 1);
                humanCountDropdown.RefreshShownValue();
            }
        }
        FitDropdownLists();   // the list fits the new number of options
        if (HostSettingManager.Instance != null) HostSettingManager.Instance.OnPlayerCountChanged();
    }

    /// <summary>Player / bot count changed in the host panel: store it now and refresh the room status, so "Host Active (xP + yB)" is always right.</summary>
    private void ApplyCountsLive()
    {
        if (UseCombinedModeDropdown)
        {
            int max = MatchSessionData.MaxPlayers;
            int humans = Mathf.Clamp(botCountDropdown.value + 1, 1, max);
            MatchSessionData.TargetHumanCount = humans;
            MatchSessionData.BotCount = max - humans;
        }
        else
        {
            if (botCountDropdown != null) MatchSessionData.BotCount = botCountDropdown.value;
            if (humanCountDropdown != null) MatchSessionData.TargetHumanCount = humanCountDropdown.value + 1;
        }
        if (HostSettingManager.Instance != null) HostSettingManager.Instance.OnPlayerCountChanged();
    }

    /// <summary>True when Starting IP is a number >= MinStartingIP. Otherwise shows the warning in the status text.</summary>
    private bool CheckStartingIp()
    {
        TMP_InputField field = startingIPInput;
        if (field == null && HostSettingManager.Instance != null) field = HostSettingManager.Instance.startingIpInput;
        if (field == null) return true;

        if (int.TryParse(field.text.Trim(), out int ip) && ip >= MatchSessionData.MinStartingIP)
        {
            if (HostSettingManager.Instance != null) HostSettingManager.Instance.ClearStartingIpErrorIfValid();
            return true;
        }

        string msg = $"Starting IP too low, need at least {MatchSessionData.MinStartingIP} IP";
        if (HostSettingManager.Instance != null) HostSettingManager.Instance.ShowMessage(msg);
        else Debug.LogWarning("[MapSelection] " + msg);
        return false;
    }

    public void SaveHostSettings()
    {
        if (startingIPInput != null)
        {
            if (int.TryParse(startingIPInput.text.Trim(), out int ip) && ip >= MatchSessionData.MinStartingIP)
                MatchSessionData.StartingIP = ip;
            else
                startingIPInput.SetTextWithoutNotify(MatchSessionData.StartingIP.ToString());   // keep the last valid value
        }

        if (rollTimeSlider != null)
            MatchSessionData.RollTimeLimit = rollTimeSlider.value;

        if (modeDropdown != null) MatchSessionData.GameMode = modeDropdown.value;

        if (UseCombinedModeDropdown)
        {
            int max = MatchSessionData.MaxPlayers;
            int humans = Mathf.Clamp(botCountDropdown.value + 1, 1, max);
            MatchSessionData.TargetHumanCount = humans;
            MatchSessionData.BotCount = max - humans;
        }
        else
        {
            if (botCountDropdown != null)
                MatchSessionData.BotCount = botCountDropdown.value;

            if (humanCountDropdown != null)
                MatchSessionData.TargetHumanCount = humanCountDropdown.value + 1;
        }

        if (HostSettingManager.Instance != null)
            HostSettingManager.Instance.ReadAllSettings();
    }

    private void LaunchMap(string mapId, string sceneName)
    {
        SaveHostSettings();
        MatchSessionData.SelectedMapId = mapId;
        Time.timeScale = 1f;

        if (string.IsNullOrWhiteSpace(sceneName)) return;

        HostSettingManager hsm = HostSettingManager.Instance;
        if (hsm != null)
        {
            // Online: host picks the map and sees the lobby, then presses Start. Offline: starts a local match.
            hsm.OnMapChosen(sceneName);
            return;
        }

        SceneManager.LoadScene(sceneName);
    }
}

public static class MatchSessionData
{
    private const string KeyPlayerName = "Bunkapoly_PlayerName";
    private const string KeyAvatarPath = "Bunkapoly_AvatarPath";
    private const string KeySelectedMap = "Bunkapoly_SelectedMap";
    private const string KeyStartingIP = "Bunkapoly_StartingIP";
    private const string KeyRollTimeLimit = "Bunkapoly_RollTimeLimit";
    private const string KeyBotCount = "Bunkapoly_BotCount";
    private const string KeyHumanCount = "Bunkapoly_TargetHumans";
    private const string KeyGameMode = "Bunkapoly_GameMode";

    public const int ModeBoardGame = 0;
    public const int ModeThirdPerson = 1;   // multiplayer brawl
    public const int ModeTraining = 2;      // single player practice with sandbags + guide

    /// <summary>0 = Board Game (the normal game), 1 = 3D third-person mode. Chosen by the host in the Host Setting panel.</summary>
    public static int GameMode
    {
        get => PlayerPrefs.GetInt(KeyGameMode, ModeBoardGame);
        set { PlayerPrefs.SetInt(KeyGameMode, Mathf.Clamp(value, 0, 2)); PlayerPrefs.Save(); }
    }
    public static bool IsThirdPerson => GameMode == ModeThirdPerson;
    public static bool IsTraining => GameMode == ModeTraining;

    /// <summary>The real game scene. Set by HostSettingManager when the character-selection scene is loaded first; that scene loads this one when everybody is ready.</summary>
    public static string PendingGameScene = "";
    /// <summary>Training mode: the character (CharacterLibrary index) and colour picked on the selection screen. -1 = keep the scene's own character.</summary>
    public static int TrainingModel = -1;
    public static int TrainingColor = -1;

    public static event Action OnProfileUpdated;

    public static string PlayerName
    {
        get => PlayerPrefs.GetString(KeyPlayerName, "Me");
        set
        {
            string clean = string.IsNullOrWhiteSpace(value) ? "Me" : value.Trim();
            PlayerPrefs.SetString(KeyPlayerName, clean);
            PlayerPrefs.Save();
            OnProfileUpdated?.Invoke();
        }
    }

    public static string AvatarFilePath
    {
        get => PlayerPrefs.GetString(KeyAvatarPath, "");
        set
        {
            PlayerPrefs.SetString(KeyAvatarPath, value ?? "");
            PlayerPrefs.Save();
            cachedAvatarSprite = null;
            OnProfileUpdated?.Invoke();
        }
    }

    public static string SelectedMapId
    {
        get => PlayerPrefs.GetString(KeySelectedMap, "Japan");
        set
        {
            PlayerPrefs.SetString(KeySelectedMap, string.IsNullOrEmpty(value) ? "Japan" : value);
            PlayerPrefs.Save();
        }
    }

    /// <summary>Starting IP can never be set below this value.</summary>
    public const int MinStartingIP = 2050;

    public static int StartingIP
    {
        get => Mathf.Max(MinStartingIP, PlayerPrefs.GetInt(KeyStartingIP, MinStartingIP));
        set
        {
            PlayerPrefs.SetInt(KeyStartingIP, Mathf.Max(MinStartingIP, value));
            PlayerPrefs.Save();
        }
    }

    public static float RollTimeLimit
    {
        get => PlayerPrefs.GetFloat(KeyRollTimeLimit, 60f);
        set
        {
            PlayerPrefs.SetFloat(KeyRollTimeLimit, Mathf.Clamp(value, 10f, 300f));
            PlayerPrefs.Save();
        }
    }

    /// <summary>Players in one match (humans + bots): Board Game 4, Brawl 5.</summary>
    public const int MaxBoardPlayers = 4;
    public const int MaxBrawlPlayers = 5;
    public static int MaxPlayersFor(int mode) => mode == ModeThirdPerson ? MaxBrawlPlayers : mode == ModeTraining ? 1 : MaxBoardPlayers;   // training: just you
    /// <summary>Players that fit in the mode chosen right now.</summary>
    public static int MaxPlayers => MaxPlayersFor(GameMode);

    /// <summary>Bots in the match. Never more than the free seats of the current mode.</summary>
    public static int BotCount
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt(KeyBotCount, 3), 0, Mathf.Max(0, MaxPlayers - TargetHumanCount));
        set
        {
            PlayerPrefs.SetInt(KeyBotCount, Mathf.Clamp(value, 0, MaxBrawlPlayers - 1));
            PlayerPrefs.Save();
        }
    }

    /// <summary>How many human players the room accepts (1..4 Board Game, 1..5 Brawl).</summary>
    public static int TargetHumanCount
    {
        get => Mathf.Clamp(PlayerPrefs.GetInt(KeyHumanCount, 4), 1, MaxPlayers);
        set
        {
            PlayerPrefs.SetInt(KeyHumanCount, Mathf.Clamp(value, 1, MaxBrawlPlayers));
            PlayerPrefs.Save();
        }
    }

    private static Sprite cachedAvatarSprite;
    public static Sprite defaultAvatarSprite;

    public static Sprite GetAvatarSprite()
    {
        if (cachedAvatarSprite != null) return cachedAvatarSprite;

        string path = AvatarFilePath;
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (tex.LoadImage(bytes))
                {
                    cachedAvatarSprite = Sprite.Create(
                        tex,
                        new Rect(0, 0, tex.width, tex.height),
                        new Vector2(0.5f, 0.5f),
                        100f
                    );
                    return cachedAvatarSprite;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MatchSessionData] Failed to load avatar image: {e.Message}");
            }
        }

        return defaultAvatarSprite;
    }
}

#if UNITY_EDITOR_WIN || UNITY_STANDALONE_WIN
internal static class WindowsAvatarFileDialog
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct OpenFileName
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public string lpstrFilter;
        public string lpstrCustomFilter;
        public int nMaxCustFilter;
        public int nFilterIndex;
        public string lpstrFile;
        public int nMaxFile;
        public string lpstrFileTitle;
        public int nMaxFileTitle;
        public string lpstrInitialDir;
        public string lpstrTitle;
        public int Flags;
        public short nFileOffset;
        public short nFileExtension;
        public string lpstrDefExt;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public string lpTemplateName;
        public IntPtr pvReserved;
        public int dwReserved;
        public int FlagsEx;
    }

    [DllImport("Comdlg32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool GetOpenFileName(ref OpenFileName lpofn);

    public static string PickImageFile()
    {
        OpenFileName ofn = new OpenFileName();
        ofn.lStructSize = Marshal.SizeOf(ofn);
        ofn.lpstrFilter = "Image Files (*.png;*.jpg;*.jpeg)\0*.png;*.jpg;*.jpeg\0All Files (*.*)\0*.*\0";
        ofn.lpstrFile = new string(new char[260]);
        ofn.nMaxFile = ofn.lpstrFile.Length;
        ofn.lpstrFileTitle = new string(new char[64]);
        ofn.nMaxFileTitle = ofn.lpstrFileTitle.Length;
        ofn.lpstrTitle = "Select Avatar Image";
        ofn.Flags = 0x00080000 | 0x00001000 | 0x00000800;

        return GetOpenFileName(ref ofn) ? ofn.lpstrFile.TrimEnd('\0') : null;
    }
}
#endif