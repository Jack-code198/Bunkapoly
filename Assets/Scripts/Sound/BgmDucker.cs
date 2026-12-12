using UnityEngine;

public class BgmDucker : MonoBehaviour
{
    public static BgmDucker Instance { get; private set; }

    public AudioSource bgm;
    [Range(0f, 1f)] public float duckedMultiplier = 0.3f;  // The volume multiplier when ducked 
    public float fadeSpeed = 2f;                 // The speed at which the volume fades in and out           

    private int duckCount = 0;       // Number of active ducking requests
    private float mult = 1f;
    
    
    private void Awake()
    {
        Instance = this;
        if (bgm == null) bgm = GetComponent<AudioSource>();
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    public static void Duck()   { if (Instance != null) Instance.duckCount++; }
    public static void Unduck() { if (Instance != null) Instance.duckCount = Mathf.Max(0, Instance.duckCount - 1); }

    //reset the ducking state, useful when changing scenes or resetting settings
    public static void ResetDuck()
    {
        if (Instance == null) return;
        Instance.duckCount = 0;
        Instance.mult = 1f;
        if (Instance.bgm != null) Instance.bgm.volume = 1f;
    }

    private void LateUpdate()
    {
        if (bgm == null) return;
        float target = duckCount > 0 ? duckedMultiplier : 1f;
        mult = Mathf.MoveTowards(mult, target, fadeSpeed * Time.unscaledDeltaTime);
        // Set the volume based on the current multiplier and the saved BGM volume preference
        bgm.volume =  mult;
    }
}
