using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;

public class MainMenu : MonoBehaviour
{
    [Header("Scene")]
    public string mapSelectionSceneName = "MapSelection";
    public float cutsceneDuration = 3f;

    [Header("Cutscene & UI")]
    public GameObject mainMenuPanel;
    public Animator cutsceneAnimator;
    public string knockStateName = "DoorKnockCutscene";

    [Header("Knock Sound Sequence")]
    public AudioSource knockAudioSource;   
    public AudioClip knockClip;            
    public float firstKnockDelay = 0.35f;  
    public float knockInterval = 0.28f;    
    public int knockCount = 3;             

    private bool isStarting = false;

    public void Play()
    {
        if (isStarting) return;
        isStarting = true;

        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(false);

        if (cutsceneAnimator != null)
        {
            cutsceneAnimator.gameObject.SetActive(true);
            cutsceneAnimator.Play(knockStateName, 0, 0f);
        }

        StartCoroutine(PlayKnockSequence());
        StartCoroutine(WaitAndLoad());
    }

    public void Quit()
    {
        Application.Quit();
    }

    IEnumerator PlayKnockSequence()
    {
        if (firstKnockDelay > 0f)
            yield return new WaitForSeconds(firstKnockDelay);

        for (int i = 0; i < knockCount; i++)
        {
            if (knockAudioSource != null && knockClip != null)
                knockAudioSource.PlayOneShot(knockClip);

            if (i < knockCount - 1 && knockInterval > 0f)
                yield return new WaitForSeconds(knockInterval);
        }
    }

    IEnumerator WaitAndLoad()
    {
        yield return new WaitForSeconds(cutsceneDuration);
        SceneManager.LoadScene(mapSelectionSceneName);
    }
}