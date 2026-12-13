using UnityEngine;
using UnityEngine.SceneManagement;

public class HitchLogger : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Create()
    {
        if (!(Application.isEditor || Debug.isDebugBuild)) return;
        if (FindAnyObjectByType<HitchLogger>() != null) return;
        var go = new GameObject("HitchLogger");
        DontDestroyOnLoad(go);
        go.AddComponent<HitchLogger>();
    }

    void Update()
    {
        float dt = Time.unscaledDeltaTime;
        if (dt > 0.25f)
            Debug.Log($"[Hitch] {dt * 1000f:F0} ms frame, scene '{SceneManager.GetActiveScene().name}', t={Time.realtimeSinceStartup:F1}s");
    }
}