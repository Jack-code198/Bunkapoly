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

    public void OpenPause()
    {
        pauseMenuContainer.SetActive(true);
        pauseMainButton.SetActive(true);
        settingPanel.SetActive(false);
        Time.timeScale = 0f;// Pause the game
        if (bgmSource != null) bgmSource.Pause();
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
        SceneManager.LoadScene(mainMenuSceneName);
    }


}
