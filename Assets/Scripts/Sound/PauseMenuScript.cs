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

    // If the server is running, check if there are more than one connected clients (including the server itself)
    if (nm.IsServer) return nm.ConnectedClientsIds.Count > 1;

    return true;
    }

    public void OpenPause()
    {
        Debug.Log($"[Pause] TargetHumanCount={MatchSessionData.TargetHumanCount}, Bots={MatchSessionData.BotCount}");
        pauseMenuContainer.SetActive(true);
        pauseMainButton.SetActive(true);
        settingPanel.SetActive(false);
        
        if (!IsMultiplayer())
        {
        Time.timeScale = 0f;
        if (bgmSource != null) bgmSource.Pause();
        
        }
        SetHidden(true);
    }

    public void ResumeGame()
    {
        pauseMenuContainer.SetActive(false);
        settingPanel.SetActive(false);
        pauseMainButton.SetActive(true);
        Time.timeScale = 1f;
        if (bgmSource != null) bgmSource.UnPause();
        SetHidden(false);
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
    Time.timeScale = 1f;

    NetworkGameState gs = NetworkGameState.Instance;
    if (IsMultiplayer() && gs != null && !gs.GameEnded
        && gs.LocalSeat >= 0 && !gs.IsBankrupt(gs.LocalSeat))
    {
        gs.RequestSurrender(); 
    }

    NetworkGameState.LeaveMatchToMenu(mainMenuSceneName);
}


}
