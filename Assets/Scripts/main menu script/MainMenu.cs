using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;

public class MainMenu : MonoBehaviour
{
    [Header("Scene")]
    public string mapSelectionSceneName = "MapSelection";
    public float cutsceneDuration = 2.5f;

    [Header("Cutscene & UI")]
    public GameObject mainMenuPanel;
    public GameObject doorTransitionRoot;   
    public Animator cutsceneAnimator;        
    public string openDoorStateName = "DoorOpenCutscene";

    [Header("Optional Code Door Animation")]
    public bool useCodeDoorAnimation = true;
    public RectTransform leftDoor;         
    public RectTransform rightDoor;        
    public RectTransform doorZoomRoot;     
    public CanvasGroup fadeCanvasGroup;   
    public float doorOpenDelay = 0.25f;
    public float doorOpenDuration = 1.1f;
    public float maxOpenAngle = 80f;
    public float zoomStartDelay = 0.7f;
    public float zoomDuration = 1.2f;
    public float targetZoomScale = 2.2f;

    [Header("Door Sound")]
    public AudioSource doorAudioSource;
    public AudioClip openDoorClip;         
    public float soundDelay = 0.15f;

    [Header("Particles")]
    public ParticleSystem cherryBlossomParticles;
    public bool clearExistingParticles = false;

    private bool isStarting = false;

    public void Play()
    {
        if (isStarting) return;
        isStarting = true;

        if (mainMenuPanel != null)
            mainMenuPanel.SetActive(false);

        if (doorTransitionRoot != null)
            doorTransitionRoot.SetActive(true);

        if (cutsceneAnimator != null && !string.IsNullOrEmpty(openDoorStateName))
        {
            cutsceneAnimator.gameObject.SetActive(true);
            cutsceneAnimator.Play(openDoorStateName, 0, 0f);
        }

        StartCoroutine(PlayOpenDoorSound());

        if (useCodeDoorAnimation)
        {
            StartCoroutine(AnimateDoorsOpen());
            if (doorZoomRoot != null)
                StartCoroutine(AnimateZoomIn());
            if (fadeCanvasGroup != null)
                StartCoroutine(AnimateFadeOut());
        }

        if (cherryBlossomParticles != null)
        {
            var main = cherryBlossomParticles.main;
            main.loop = false;

            if (clearExistingParticles)
                cherryBlossomParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            else
                cherryBlossomParticles.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }

        StartCoroutine(WaitAndLoad());

    }

    public void Quit()
    {
        Application.Quit();
    }

    IEnumerator PlayOpenDoorSound()
    {
        if (soundDelay > 0f)
            yield return new WaitForSeconds(soundDelay);

        if (doorAudioSource != null && openDoorClip != null)
            doorAudioSource.PlayOneShot(openDoorClip);
    }

    IEnumerator AnimateDoorsOpen()
    {
        if (doorOpenDelay > 0f)
            yield return new WaitForSeconds(doorOpenDelay);

        float elapsed = 0f;

        Quaternion leftStart = leftDoor != null ? leftDoor.localRotation : Quaternion.identity;
        Quaternion rightStart = rightDoor != null ? rightDoor.localRotation : Quaternion.identity;

        
        Quaternion leftTarget = Quaternion.Euler(0f, maxOpenAngle, 0f);
        Quaternion rightTarget = Quaternion.Euler(0f, -maxOpenAngle, 0f);

        while (elapsed < doorOpenDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / doorOpenDuration));

            if (leftDoor != null)
                leftDoor.localRotation = Quaternion.Lerp(leftStart, leftTarget, t);

            if (rightDoor != null)
                rightDoor.localRotation = Quaternion.Lerp(rightStart, rightTarget, t);

            yield return null;
        }

        if (leftDoor != null) leftDoor.localRotation = leftTarget;
        if (rightDoor != null) rightDoor.localRotation = rightTarget;
    }

    IEnumerator AnimateZoomIn()
    {
        if (zoomStartDelay > 0f)
            yield return new WaitForSeconds(zoomStartDelay);

        float elapsed = 0f;
        Vector3 startScale = doorZoomRoot.localScale;
        Vector3 endScale = Vector3.one * targetZoomScale;

        while (elapsed < zoomDuration)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / zoomDuration));
            doorZoomRoot.localScale = Vector3.Lerp(startScale, endScale, t);
            yield return null;
        }

        doorZoomRoot.localScale = endScale;
    }

    IEnumerator AnimateFadeOut()
    {
        float fadeStartDelay = Mathf.Max(0f, cutsceneDuration - 0.5f);
        if (fadeStartDelay > 0f)
            yield return new WaitForSeconds(fadeStartDelay);

        float fadeDuration = 0.5f;
        float elapsed = 0f;
        fadeCanvasGroup.alpha = 0f;

        while (elapsed < fadeDuration)
        {
            elapsed += Time.deltaTime;
            fadeCanvasGroup.alpha = Mathf.Clamp01(elapsed / fadeDuration);
            yield return null;
        }

        fadeCanvasGroup.alpha = 1f;
    }

    IEnumerator WaitAndLoad()
    {
        yield return new WaitForSeconds(cutsceneDuration);
        SceneManager.LoadScene(mapSelectionSceneName);
    }
}