using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;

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
    public Button closeHostButton;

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
    }

    private void OpenPopup(GameObject targetPopup)
    {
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

    public void RefreshPlayerHeaderAndAvatar()
    {
        string currentName = MatchSessionData.PlayerName;
        Sprite avatar = MatchSessionData.GetAvatarSprite();

        if (topLeftPlayerNameText != null)
            topLeftPlayerNameText.text = currentName;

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

    private void InitHostInputs()
    {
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

        if (botCountDropdown != null)
            botCountDropdown.value = Mathf.Clamp(MatchSessionData.BotCount, 0, 3);
    }

    public void SaveHostSettings()
    {
        if (startingIPInput != null && int.TryParse(startingIPInput.text.Trim(), out int ip))
            MatchSessionData.StartingIP = ip;

        if (rollTimeSlider != null)
            MatchSessionData.RollTimeLimit = rollTimeSlider.value;

        if (botCountDropdown != null)
            MatchSessionData.BotCount = botCountDropdown.value;
    }

    private void LaunchMap(string mapId, string sceneName)
    {
        SaveHostSettings();
        MatchSessionData.SelectedMapId = mapId;
        Time.timeScale = 1f;

        if (!string.IsNullOrWhiteSpace(sceneName))
        {
            SceneManager.LoadScene(sceneName);
        }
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

    public static int StartingIP
    {
        get => PlayerPrefs.GetInt(KeyStartingIP, 2050);
        set
        {
            PlayerPrefs.SetInt(KeyStartingIP, Mathf.Max(100, value));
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

    public static int BotCount
    {
        get => PlayerPrefs.GetInt(KeyBotCount, 3);
        set
        {
            PlayerPrefs.SetInt(KeyBotCount, Mathf.Clamp(value, 0, 3));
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