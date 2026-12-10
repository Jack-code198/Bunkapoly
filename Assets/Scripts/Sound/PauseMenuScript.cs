using UnityEngine;
using System.Collections.Generic;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.InputSystem;
using TMPro;

public class PauseMenuScript : MonoBehaviour
{
    [Header("Pause Panels")]
    public GameObject pauseMenuContainer;
    public GameObject pauseMainButton;
    public GameObject settingPanel;
    [Tooltip("Optional dark background behind the pause menu. Empty = none.")]
    public GameObject pauseBackground;

    [Header("Menu Scene Name")]
    public string mainMenuSceneName = "Menu";

    [Header("Return to Map Menu button")]
    [Tooltip("ON: a 'Return to Map Menu' button is added under 'Return to Main Menu' (a copy of it, same look and sounds).")]
    public bool addMapMenuButton = true;
    public string mapMenuSceneName = "MapSelection";
    public string mapMenuButtonText = "RETURN TO MAP MENU";

    [Header("Audio")]
    public AudioSource bgmSource;

    [Header("Hide While Paused")]
    public GameObject[] hideWhilePaused;

    /// <summary>True while the pause menu is open (the 3D HUD hides itself: HP, snowballs, name tags, players left ...).</summary>
    public static bool Paused { get; private set; }

    // every panel is optional: a scene that has no background (e.g. Japan3D) just skips it
    private static void Show(GameObject go, bool on) { if (go != null) go.SetActive(on); }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        Show(pauseMenuContainer, false);
        Show(pauseMainButton, true);
        Show(settingPanel, false);
        Show(pauseBackground, false);
        Time.timeScale = 1f;
        if (addMapMenuButton) MakeMapMenuButton();
    }

    /// <summary>Copies the "Return to Main Menu" button, puts it right under it and makes it go to the map menu.</summary>
    private void MakeMapMenuButton()
    {
        Transform root = pauseMenuContainer != null ? pauseMenuContainer.transform : transform;
        Button main = null, above = null;
        foreach (Button b in root.GetComponentsInChildren<Button>(true))
        {
            for (int i = 0; i < b.onClick.GetPersistentEventCount(); i++)
            {
                string m = b.onClick.GetPersistentMethodName(i);
                if (m == "ReturnToMainMenu") main = b;
                else if (m == "OpenSettings") above = b;
            }
            if (b.name == "ReturnToMapMenuButton") return;   // already there
        }
        if (main == null) { Debug.LogWarning("[PauseMenu] No 'Return to Main Menu' button found to copy for the map menu button."); return; }

        GameObject copy = Instantiate(main.gameObject, main.transform.parent);
        copy.name = "ReturnToMapMenuButton";
        copy.transform.SetSiblingIndex(main.transform.GetSiblingIndex() + 1);
        Button nb = copy.GetComponent<Button>();
        nb.onClick = new Button.ButtonClickedEvent();   // drop the copied "Return to Main Menu" call
        nb.onClick.AddListener(ReturnToMapMenu);
        foreach (TMP_Text t in copy.GetComponentsInChildren<TMP_Text>(true)) t.text = mapMenuButtonText;
        foreach (Text t in copy.GetComponentsInChildren<Text>(true)) t.text = mapMenuButtonText;

        // no layout group: place it one step below, same spacing as Setting -> Return to Main Menu
        if (main.transform.parent.GetComponent<LayoutGroup>() == null)
        {
            RectTransform mr = (RectTransform)main.transform, cr = (RectTransform)copy.transform;
            Vector2 step = above != null && above.transform.parent == main.transform.parent
                ? mr.anchoredPosition - ((RectTransform)above.transform).anchoredPosition
                : new Vector2(0f, -mr.rect.height * 1.25f);
            if (step.sqrMagnitude < 1f) step = new Vector2(0f, -mr.rect.height * 1.25f);
            cr.anchoredPosition = mr.anchoredPosition + step;
        }
    }

    public void ReturnToMapMenu()
    {
        if (returning) return;
        string menu = Application.CanStreamedLevelBeLoaded(mapMenuSceneName) ? mapMenuSceneName : "MapSelection";
        if (BrawlMatchManager.AskHostBeforeLeaving(() => LeaveTo(menu))) return;
        LeaveTo(menu);
    }

    // Update is called once per frame
    void Update()
    {
        //new input system
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (pauseMenuContainer != null && pauseMenuContainer.activeSelf)
                ResumeGame();
            else
                OpenPause();
        }
    }

    private bool IsMultiplayer()
    {
        var nm = Unity.Netcode.NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return false;
        if (nm.IsServer) return nm.ConnectedClientsIds.Count > 1;
        return true;
    }

    public void OpenPause()
    {
        if (CardEventUI.Instance != null && CardEventUI.Instance.IsOpen)
        {
            CardEventUI.Instance.Dismiss();
        }

        Show(pauseMenuContainer, true);
        Show(pauseMainButton, true);
        Show(settingPanel, false);
        Show(pauseBackground, true);
        if (!IsMultiplayer())
        {
            Time.timeScale = 0f;
            if (bgmSource != null) bgmSource.Pause();
        }

        SetHidden(true);
        Paused = true;

        // 3D modes: stop the player / camera and free the mouse so the buttons can be clicked
        PlayerControl.UiOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDestroy() { PlayerControl.UiOpen = false; Paused = false; }

    public void ResumeGame()
    {
        Show(pauseMenuContainer, false);
        Show(settingPanel, false);
        Show(pauseBackground, false);
        Show(pauseMainButton, true);
        Time.timeScale = 1f;
        if (bgmSource != null) bgmSource.UnPause();
        SetHidden(false);
        Paused = false;

        PlayerControl.UiOpen = false;
        PlayerControl.RelockLocalCursor();   // 3D modes: hide / lock the mouse again
    }

    private void SetHidden(bool hidden)
    {
        if (hideWhilePaused != null)
            foreach (var go in hideWhilePaused)
                if (go != null) go.SetActive(!hidden);

        // Hide the BottomRightEventLogUI panel if it exists
        if (BottomRightEventLogUI.Instance != null && !BottomRightEventLogUI.HiddenIn3D &&
            BottomRightEventLogUI.Instance.panelRoot != null)
        {
            BottomRightEventLogUI.Instance.panelRoot.gameObject.SetActive(!hidden);
        }
    }

    public void OpenSettings()
    {
        Show(pauseMainButton, false);
        Show(settingPanel, true);
    }

    public void CloseSettings()
    {
        Show(settingPanel, false);
        Show(pauseMainButton, true);
        PlayerPrefs.Save();
    }

    public void ReturnToMainMenu()
    {
        if (returning) return;
        // Brawl host: leaving closes the room for everybody, so ask first (clients can leave freely, the others play on)
        if (BrawlMatchManager.AskHostBeforeLeaving(LeaveAfterConfirm)) return;
        LeaveAfterConfirm();
    }

    private void LeaveAfterConfirm()
    {
        LeaveTo(Application.CanStreamedLevelBeLoaded(mainMenuSceneName) ? mainMenuSceneName : "MapSelection");
    }

    private void LeaveTo(string menu)
    {
        if (returning) return;
        returning = true;
        Time.timeScale = 1f;
        PlayerControl.UiOpen = false;
        Paused = false;
        Debug.Log("[PauseMenu] Return to main menu -> '" + menu + "'");

        // every step on its own: if one fails, the next ones still run
        try
        {
            NetworkGameState gs = NetworkGameState.Instance;
            if (IsMultiplayer() && gs != null && gs.IsSpawned && !gs.GameEnded
                && gs.LocalSeat >= 0 && !gs.IsBankrupt(gs.LocalSeat))
            {
                gs.RequestSurrender();
            }
        }
        catch (System.Exception e) { Debug.LogException(e); }

        try { NetworkGameState.LeaveMatchToMenu(menu); }
        catch (System.Exception e) { Debug.LogException(e); }

        StartCoroutine(ForceLoadMenu(menu));   // still here a moment later? leave the hard way
    }

    private bool returning;

    private System.Collections.IEnumerator ForceLoadMenu(string menu)
    {
        yield return new WaitForSecondsRealtime(0.6f);
        Debug.LogWarning("[PauseMenu] Still in the match scene: disconnecting and loading '" + menu + "' directly.");
        var nm = Unity.Netcode.NetworkManager.Singleton;
        try { if (nm != null && nm.IsListening) nm.Shutdown(); } catch (System.Exception e) { Debug.LogException(e); }
        Time.timeScale = 1f;
        SceneManager.LoadScene(menu);
    }
}
