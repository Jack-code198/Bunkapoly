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

    [Header("Menu Scene Name")]
    public string mainMenuSceneName = "Menu";

    [Header("Audio")]
    public AudioSource bgmSource;

    [Header("Hide While Paused")]
    public GameObject[] hideWhilePaused;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        pauseMenuContainer.SetActive(false);
        pauseMainButton.SetActive(true);
        settingPanel.SetActive(false);
        Time.timeScale = 1f;
    }

    // Update is called once per frame
    void Update()
    {
        //old input system
        //if (Input.GetKeyDown(KeyCode.Escape))
        //{
        //    escPressed = true;
        //}

        //new input system
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            if (pauseMenuContainer.activeSelf)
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
        pauseMenuContainer.SetActive(true);
        pauseMainButton.SetActive(true);
        settingPanel.SetActive(false);

        if (!IsMultiplayer())
        {
            Time.timeScale = 0f;
            if (bgmSource != null) bgmSource.Pause();
        }

        SetHidden(true);

        // 3D modes: stop the player / camera and free the mouse so the buttons can be clicked
        PlayerControl.UiOpen = true;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDestroy() { PlayerControl.UiOpen = false; }

    public void ResumeGame()
    {
        pauseMenuContainer.SetActive(false);
        settingPanel.SetActive(false);
        pauseMainButton.SetActive(true);
        Time.timeScale = 1f;
        if (bgmSource != null) bgmSource.UnPause();
        SetHidden(false);

        PlayerControl.UiOpen = false;
        PlayerControl.RelockLocalCursor();   // 3D modes: hide / lock the mouse again
    }

    private void SetHidden(bool hidden)
    {
        foreach (var go in hideWhilePaused)
            if (go != null) go.SetActive(!hidden);

        // Hide the BottomRightEventLogUI panel if it exists
        if (BottomRightEventLogUI.Instance != null &&
            BottomRightEventLogUI.Instance.panelRoot != null)
        {
            BottomRightEventLogUI.Instance.panelRoot.gameObject.SetActive(!hidden);
        }
    }

    public void OpenSettings()
    {
        pauseMainButton.SetActive(false);
        settingPanel.SetActive(true);
    }

    public void CloseSettings()
    {
        settingPanel.SetActive(false);
        pauseMainButton.SetActive(true);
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
        if (returning) return;
        returning = true;
        Time.timeScale = 1f;
        PlayerControl.UiOpen = false;
        string menu = Application.CanStreamedLevelBeLoaded(mainMenuSceneName) ? mainMenuSceneName : "MapSelection";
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
