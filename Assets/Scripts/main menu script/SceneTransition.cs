using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;


public class SceneTransition : MonoBehaviour
{
    [Header("Fade")]
    public CanvasGroup fadePanel;
    public float fadeDuration = 0.6f;

    private bool isLoading = false;
    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        {
            
            fadePanel.alpha = 1f;
            fadePanel.blocksRaycasts = true;
            StartCoroutine(Fade(1f, 0f, false));
        }
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    public void LoadScene(string sceneName)
    {
        if (isLoading) return;
        isLoading = true;
        StartCoroutine(LoadRoutine(sceneName));
    }

    private IEnumerator LoadRoutine(string sceneName)
    {
        if (fadePanel != null)
            yield return Fade(0f, 1f, true);

        // If the network manager is active and listening, we need to leave the room or shutdown the network before loading a new scene.
        var nm = Unity.Netcode.NetworkManager.Singleton;
        if (nm != null && nm.IsListening)
        {
            if (HostSettingManager.Instance != null) HostSettingManager.Instance.LeaveRoom();
            else nm.Shutdown();
        }

        SceneManager.LoadScene(sceneName);
    }

    private IEnumerator Fade(float from, float to, bool block)
    {
        fadePanel.blocksRaycasts = true;
        float t = 0f;
        while (t < fadeDuration)
        {
            t += Time.unscaledDeltaTime;
            fadePanel.alpha = Mathf.Lerp(from, to, t / fadeDuration);
            yield return null;
        }
        fadePanel.alpha = to;
        fadePanel.blocksRaycasts = block;
    }

}
