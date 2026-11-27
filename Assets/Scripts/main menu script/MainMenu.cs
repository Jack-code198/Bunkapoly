using UnityEngine;
using System.Collections;
using UnityEngine.SceneManagement;


public class MainMenu : MonoBehaviour
{
    private string levelToLoad;
    
    public void Play()
    {
        levelToLoad = "MainGame";
        StartCoroutine(Wait());
    }

    public void Quit()
    {
        Application.Quit();
    }

    IEnumerator Wait()
    {
        yield return new WaitForSeconds(3);
        SceneManager.LoadScene(levelToLoad);
    }
}
