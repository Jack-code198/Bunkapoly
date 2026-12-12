using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.EventSystems;
using UnityEngine.Playables;
using UnityEngine.UI;

/// <summary>
/// Character-selection scene (between the lobby and the match). Put this on ONE empty GameObject in an empty scene named "CharacterSelect".
/// Everything (UI, 3D preview, light, camera) is built by this script. It does NOT touch any of your other scenes.
///   - every player picks a gender / character (duplicates are fine) and a colour (a colour can only be locked by ONE player)
///   - drag the preview to turn the character in every direction, it plays its Idle animation
///   - READY locks the colour + character; the list on the left shows who locked what; locked colours are greyed out for the others
///   - when everybody is ready the Host presses START GAME and the real map scene loads
/// </summary>
public class CharacterSelectUI : MonoBehaviour
{
    [Header("Scenes")]
    [Tooltip("Only used when this scene is played on its own (no map was chosen in the menu): the map scene to load at the end.")]
    public string fallbackGameScene = "";
    [Tooltip("Play this scene on its own for testing: starts a local host when no network session is running.")]
    public bool startLocalHostIfNone = true;

    [Header("Menu")]
    [Tooltip("The scene the BACK button returns to (your map menu).")]
    public string menuSceneName = "MapSelection";

    [Header("Time limit")]
    [Tooltip("Seconds every player has to pick a colour and a character. When the time is up, players who did not press READY are locked in with what they have selected. 0 = no time limit.")]
    public float selectSeconds = 90f;

    [Header("Start")]
    [Tooltip("ON: when every player is READY the game starts by itself after the delay below (playing alone with bots = the game starts right after you press READY). The host can also press START NOW.")]
    public bool autoStartWhenAllReady = true;
    public float autoStartDelay = 5f;

    [Header("Preview")]
    [Tooltip("Where the preview character stands (far away from everything else).")]
    public Vector3 previewOrigin = new Vector3(5000f, 0f, 0f);
    public Color previewBackground = new Color(0.10f, 0.12f, 0.19f, 1f);
    [Range(15f, 50f)] public float previewFieldOfView = 28f;
    [Tooltip("1 = the character fills the picture, bigger = further away.")]
    public float previewDistanceFactor = 1.3f;
    [Tooltip("Degrees per dragged pixel.")]
    public float dragSensitivity = 0.4f;
    [Tooltip("Turning speed (degrees per second) while A / D (or the left / right arrow keys) are held.")]
    public float keyRotateSpeed = 130f;

    [Header("Look")]
    public Color backgroundColor = new Color(0.06f, 0.08f, 0.13f, 1f);
    public Color panelColor = new Color(0.11f, 0.14f, 0.22f, 0.96f);
    public Color accentColor = new Color(1f, 0.82f, 0.28f, 1f);
    [Range(0.05f, 0.6f)] public float takenColorAlpha = 0.22f;

    // ---------------- state ----------------
    private CharacterLibrary lib;
    private readonly List<int> maleList = new List<int>();
    private readonly List<int> femaleList = new List<int>();
    private CharacterLibrary.Gender gender = CharacterLibrary.Gender.Male;
    private int variant;
    private int selColor = -1;
    private bool loading;
    private float allReadySince = -1f;
    private float timerStart = -1f;
    private float lastAutoLock = -10f;
    private Text timerText;
    private bool requestedLock;
    private float requestTime;
    private string message = "";
    private string fatalMessage = "";   // stays on screen (a problem that stops the game from starting)
    private float messageUntil;

    // ---------------- UI ----------------
    private Font font;
    private Text nameText, statusText, charNameText, colorTitle, playersTitle, botsText, mainBtnText;
    private Button maleBtn, femaleBtn, prevBtn, nextBtn, mainBtn, changeBtn;
    private Image maleImg, femaleImg, mainBtnImg;
    private RawImage previewImage;
    private class Swatch { public Button button; public Image color; public Image frame; public Text label; }
    private readonly List<Swatch> swatches = new List<Swatch>();
    private class Row { public GameObject root; public Image chip; public Text name; public Text status; }
    private readonly List<Row> rows = new List<Row>();

    // ---------------- preview ----------------
    private GameObject rig;
    private Camera previewCam;
    private RenderTexture previewRT;
    private Transform pivot;
    private GameObject model;
    private PlayableGraph idleGraph;
    private AnimationClipPlayable idlePlayable;
    private AnimationClip idleClip;
    private float nextSnapshot;

    // =====================================================================
    private void Start()
    {
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        lib = CharacterLibrary.Load();
        if (lib != null && lib.characters != null)
            for (int i = 0; i < lib.characters.Count; i++)
            {
                var e = lib.characters[i];
                if (e == null) continue;
                (e.gender == CharacterLibrary.Gender.Male ? maleList : femaleList).Add(i);
            }

        EnsureEventSystem();
        BuildUI();
        BuildPreviewRig();
        ShowModel();
        StartCoroutine(InitNetwork());
    }

    private void OnDestroy()
    {
        CharacterPicks.End();
        if (idleGraph.IsValid()) idleGraph.Destroy();
        if (previewRT != null) { previewRT.Release(); Destroy(previewRT); }
        if (rig != null) Destroy(rig);
    }

    private static void EnsureEventSystem()
    {
        if (FindAnyObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem");
        go.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
        go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
        go.AddComponent<StandaloneInputModule>();
#endif
    }

    private IEnumerator InitNetwork()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null) { Flash("No NetworkManager found (start from the menu)."); yield break; }
        while (nm.ShutdownInProgress) yield return null;   // Training: the menu's room may still be closing
        if (!nm.IsListening && startLocalHostIfNone)
        {
            nm.NetworkConfig.ConnectionApproval = false;
            // an online room earlier in this session leaves the transport set to Relay: go back to a plain local host
            var transport = nm.GetComponent<Unity.Netcode.Transports.UTP.UnityTransport>();
            if (transport != null) transport.SetConnectionData("127.0.0.1", 7777);
            if (!nm.StartHost())
            {
                Flash("Could not start the local game. Go BACK and try again.");
                Debug.LogError("[CharacterSelect] StartHost failed. " + Diagnose());
                yield break;
            }
        }

        CharacterPicks.Begin(MatchSessionData.PlayerName);

        float t = 0f;
        while (!HaveMe && t < 20f)
        {
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        if (!HaveMe)
        {
            Debug.LogError("[CharacterSelect] No answer from the host. " + Diagnose());
            yield break;
        }

        // new screen: everybody starts un-ready
        CharacterPicks.Submit(MatchSessionData.PlayerName, -1, CurrentChar(), false);
        timerStart = Time.unscaledTime;
    }

    private ulong MyId { get { NetworkManager nm = NetworkManager.Singleton; return nm != null ? nm.LocalClientId : 0UL; } }

    private bool TryMe(out PickEntry e)
    {
        ulong id = MyId;
        foreach (PickEntry p in CharacterPicks.Entries)
            if (p.id == id) { e = p; return true; }
        e = default;
        return false;
    }

    private bool HaveMe { get { return TryMe(out _); } }

    private string Diagnose()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null) return "no NetworkManager";
        return "listening=" + nm.IsListening + ", host=" + nm.IsHost + ", connected=" + nm.IsConnectedClient
             + ", localId=" + nm.LocalClientId + ", entries=" + CharacterPicks.Entries.Count + ", gotState=" + CharacterPicks.GotState;
    }

    // =====================================================================
    //  Update
    // =====================================================================
    private void Update()
    {
        TickIdle();
        TickKeyRotate();
        if (Time.unscaledTime >= nextSnapshot)
        {
            nextSnapshot = Time.unscaledTime + 0.1f;
            Snapshot();
            RefreshUI();
        }
    }

    private void TickKeyRotate()
    {
        if (pivot == null) return;
        float dir = 0f;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null)
        {
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) dir += 1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) dir -= 1f;
        }
#else
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) dir += 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) dir -= 1f;
#endif
        if (dir != 0f) pivot.rotation = Quaternion.AngleAxis(dir * keyRotateSpeed * Time.unscaledDeltaTime, Vector3.up) * pivot.rotation;
    }

    private float TimeLeft() { return selectSeconds <= 0f || timerStart < 0f ? 999f : Mathf.Max(0f, selectSeconds - (Time.unscaledTime - timerStart)); }

    private bool MeLocked { get { return TryMe(out PickEntry e) && e.ready; } }

    private bool IsColorTakenByOther(int c)
    {
        ulong id = MyId;
        foreach (PickEntry p in CharacterPicks.Entries)
            if (p.id != id && p.ready && p.color == c) return true;
        return false;
    }

    private void Snapshot()
    {
        if (TryMe(out PickEntry mine))
        {
            if (mine.ready) requestedLock = false;
            else if (requestedLock && Time.unscaledTime > requestTime + 1.2f)
            {
                requestedLock = false;
                Flash("That colour was just taken by another player. Pick another colour.");
            }
        }

        // time is up: lock in whatever this player has selected (retry when somebody took the colour first)
        if (selectSeconds > 0f && timerStart >= 0f && !loading && HaveMe && !MeLocked && TimeLeft() <= 0f && Time.unscaledTime - lastAutoLock > 1.5f)
        {
            lastAutoLock = Time.unscaledTime;
            if (selColor >= 0)
            {
                requestedLock = true;
                requestTime = Time.unscaledTime;
                CharacterPicks.Submit(MatchSessionData.PlayerName, selColor, CurrentChar(), true);
            }
        }

        // everybody ready -> the host starts the game after a short countdown (anybody can still press CHANGE)
        if (AmHost && autoStartWhenAllReady && !loading && AllReady())
        {
            if (allReadySince < 0f) allReadySince = Time.unscaledTime;
            if (Time.unscaledTime - allReadySince >= autoStartDelay) LoadGame();
        }
        else allReadySince = -1f;

        // my colour: first free one when I have none, or when somebody locked mine
        int n = CharacterLibrary.PaletteLength;
        if (!MeLocked && (selColor < 0 || selColor >= n || IsColorTakenByOther(selColor)))
        {
            int order = 0;
            for (int q = 0; q < CharacterPicks.Entries.Count; q++) if (CharacterPicks.Entries[q].id == MyId) order = q;
            selColor = -1;
            for (int k = 0; k < n; k++)
            {
                int c = (order + k) % n;
                if (!IsColorTakenByOther(c)) { selColor = c; break; }
            }
        }
    }

    // =====================================================================
    //  Choices
    // =====================================================================
    private List<int> CurrentList()
    {
        List<int> l = gender == CharacterLibrary.Gender.Male ? maleList : femaleList;
        if (l.Count == 0) l = gender == CharacterLibrary.Gender.Male ? femaleList : maleList;
        return l;
    }

    private int CurrentChar()
    {
        List<int> l = CurrentList();
        if (l.Count == 0) return 0;
        return l[((variant % l.Count) + l.Count) % l.Count];
    }

    private void SetGender(CharacterLibrary.Gender g)
    {
        if (MeLocked) return;
        gender = g; variant = 0;
        ShowModel();
    }

    private void StepVariant(int d)
    {
        if (MeLocked) return;
        List<int> l = CurrentList();
        if (l.Count < 2) return;
        variant = ((variant + d) % l.Count + l.Count) % l.Count;
        ShowModel();
    }

    private void PickColor(int c)
    {
        if (MeLocked || IsColorTakenByOther(c)) return;
        selColor = c;
        ApplyPreviewColor();
    }

    private void OnMainButton()
    {
        if (!HaveMe)
        {
            // not in the list yet: say so (instead of a button that does nothing) and ask again
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) { Flash("Not connected - go BACK and start again."); return; }
            Flash("Connecting... press READY again in a moment.");
            if (nm.IsServer && CharacterPicks.Entries.Count == 0) CharacterPicks.Begin(MatchSessionData.PlayerName);
            CharacterPicks.Submit(MatchSessionData.PlayerName, -1, CurrentChar(), false);
            return;
        }
        if (!MeLocked)
        {
            if (selColor < 0) { Flash("No free colour left."); return; }
            requestedLock = true;
            requestTime = Time.unscaledTime;
            CharacterPicks.Submit(MatchSessionData.PlayerName, selColor, CurrentChar(), true);
            return;
        }
        if (AmHost && AllReady()) LoadGame();
    }

    private void OnChangeButton()
    {
        if (!HaveMe) return;
        requestedLock = false;
        CharacterPicks.Submit(MatchSessionData.PlayerName, -1, CurrentChar(), false);
    }

    private bool AmHost { get { NetworkManager nm = NetworkManager.Singleton; return nm != null && nm.IsListening && nm.IsServer; } }

    private bool AllReady()
    {
        NetworkManager nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return false;
        if (CharacterPicks.Entries.Count == 0 || CharacterPicks.Entries.Count < nm.ConnectedClientsIds.Count) return false;
        foreach (PickEntry p in CharacterPicks.Entries) if (!p.ready) return false;
        return true;
    }

    private void LoadGame()
    {
        if (loading) return;
        string scene = !string.IsNullOrWhiteSpace(MatchSessionData.PendingGameScene) ? MatchSessionData.PendingGameScene : fallbackGameScene;
        if (string.IsNullOrWhiteSpace(scene))
        {
            fatalMessage = "No map scene known. Start from the menu (pick a map there), or fill 'Fallback Game Scene' on Character Select UI.";
            Debug.LogError("[CharacterSelect] " + fatalMessage);
            return;
        }
        if (!Application.CanStreamedLevelBeLoaded(scene))
        {
            fatalMessage = "Scene '" + scene + "' is not in File > Build Profiles > Scene List (or the name is wrong).";
            Debug.LogError("[CharacterSelect] " + fatalMessage);
            return;
        }

        loading = true;
        fatalMessage = "";
        Debug.Log("[CharacterSelect] Everybody is ready: loading '" + scene + "'.");
        NetworkManager nm = NetworkManager.Singleton;
        if (MatchSessionData.IsTraining)
        {
            // Training is offline: remember the pick, close the little local session, load the map normally
            MatchSessionData.TrainingModel = CurrentChar();
            MatchSessionData.TrainingColor = selColor;
            if (nm != null && nm.IsListening) nm.Shutdown();
            UnityEngine.SceneManagement.SceneManager.LoadScene(scene);
            return;
        }
        if (nm != null && nm.IsListening && nm.IsServer && nm.SceneManager != null)
        {
            var status = nm.SceneManager.LoadScene(scene, UnityEngine.SceneManagement.LoadSceneMode.Single);
            if (status != SceneEventProgressStatus.Started)
            {
                loading = false;
                fatalMessage = "Could not load '" + scene + "' (" + status + "). Press BACK and try again.";
                Debug.LogError("[CharacterSelect] " + fatalMessage);
            }
        }
        else UnityEngine.SceneManagement.SceneManager.LoadScene(scene);
    }

    private void OnBackButton()
    {
        NetworkGameState.LeaveMatchToMenu(menuSceneName);
    }

    private void Flash(string m) { message = m; messageUntil = Time.unscaledTime + 3.5f; }

    // =====================================================================
    //  UI refresh
    // =====================================================================
    private void RefreshUI()
    {
        bool locked = MeLocked;
        nameText.text = TryMe(out PickEntry myEntry) && !string.IsNullOrWhiteSpace(myEntry.name) ? myEntry.name : MatchSessionData.PlayerName;

        maleImg.color = gender == CharacterLibrary.Gender.Male ? accentColor : new Color(1f, 1f, 1f, 0.12f);
        femaleImg.color = gender == CharacterLibrary.Gender.Female ? accentColor : new Color(1f, 1f, 1f, 0.12f);
        maleBtn.interactable = femaleBtn.interactable = !locked;
        int count = CurrentList().Count;
        prevBtn.interactable = nextBtn.interactable = !locked && count > 1;
        prevBtn.gameObject.SetActive(count > 1);
        nextBtn.gameObject.SetActive(count > 1);

        string cn = "";
        if (lib != null && lib.characters != null && CurrentChar() < lib.characters.Count && lib.characters[CurrentChar()] != null) cn = lib.characters[CurrentChar()].displayName;
        charNameText.text = lib == null ? "CharacterLibrary not found" : cn;

        // colours
        for (int i = 0; i < swatches.Count; i++)
        {
            Swatch s = swatches[i];
            bool taken = IsColorTakenByOther(i);
            bool mine = i == selColor;
            Color c = CharacterLibrary.ColorAt(i);
            c.a = taken ? takenColorAlpha : 1f;
            s.color.color = c;
            s.button.interactable = !locked && !taken;
            s.frame.color = mine ? Color.white : new Color(1f, 1f, 1f, 0f);
            string lbl = "";
            if (taken) lbl = "NOT\nAVAILABLE";
            else if (mine && locked) lbl = "LOCKED";
            s.label.text = lbl;
        }

        // players list
        int humans = CharacterPicks.Entries.Count;
        for (int r = 0; r < rows.Count; r++)
        {
            Row row = rows[r];
            if (r >= humans) { row.root.SetActive(false); continue; }
            row.root.SetActive(true);
            PickEntry p = CharacterPicks.Entries[r];
            string pn = string.IsNullOrWhiteSpace(p.name) ? "Player " + (r + 1) : p.name;
            if (p.id == MyId) pn += "  (you)";
            row.name.text = pn;
            if (p.ready && p.color >= 0) { row.chip.color = CharacterLibrary.ColorAt(p.color); row.status.text = "LOCKED IN"; row.status.color = new Color(0.5f, 1f, 0.55f); }
            else { row.chip.color = new Color(1f, 1f, 1f, 0.12f); row.status.text = "choosing..."; row.status.color = new Color(1f, 1f, 1f, 0.6f); }
        }
        int bots = MatchSessionData.IsTraining ? 0 : Mathf.Max(0, MatchSessionData.BotCount);   // already capped by the mode (4 or 5 players)
        botsText.text = bots > 0 ? bots + " bot(s) join with a free colour and a random character" : "";

        // countdown
        if (selectSeconds > 0f && timerStart >= 0f && !locked && !loading)
        {
            float left = TimeLeft();
            timerText.text = left > 0f ? "Time left  " + Mathf.CeilToInt(left) + "s" : "Time is up";
            timerText.color = left <= 10f ? new Color(1f, 0.4f, 0.4f, 1f) : Color.white;
        }
        else timerText.text = "";

        // main button
        bool all = AllReady();
        bool host = AmHost;
        mainBtnImg.color = new Color(0.2f, 0.72f, 0.35f, 1f);
        bool mainOn = true;
        if (!locked) mainBtnText.text = "READY";
        else if (host && all) mainBtnText.text = "START NOW";
        else
        {
            mainBtnText.text = host ? "WAITING FOR PLAYERS..." : (all ? "WAITING FOR HOST..." : "LOCKED IN - WAITING...");
            mainBtnImg.color = new Color(0.32f, 0.36f, 0.46f, 1f);
            mainOn = false;
        }
        mainBtn.interactable = mainOn;
        changeBtn.gameObject.SetActive(locked);

        if (!string.IsNullOrEmpty(fatalMessage)) statusText.text = fatalMessage;
        else if (loading) statusText.text = "Loading the map...";
        else if (Time.unscaledTime < messageUntil) statusText.text = message;
        else if (NetworkManager.Singleton == null) statusText.text = "No NetworkManager here. Start from the menu (MapSelection scene), not from this scene.";
        else if (!HaveMe) statusText.text = "Connecting...  [" + Diagnose() + "]";
        else if (allReadySince >= 0f && !loading) statusText.text = "Starting in " + Mathf.Max(1, Mathf.CeilToInt(autoStartDelay - (Time.unscaledTime - allReadySince))) + "...  (press CHANGE to cancel)";
        else if (!locked) statusText.text = "Pick a character and a colour, then press READY";
        else if (host) statusText.text = all ? "Everybody is ready" : "Waiting for the other players to press READY";
        else statusText.text = "Waiting for the host to start the game";
    }

    // =====================================================================
    //  Preview
    // =====================================================================
    private void BuildPreviewRig()
    {
        rig = new GameObject("CharacterPreviewRig");
        rig.transform.position = previewOrigin;

        previewRT = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
        previewRT.antiAliasing = 4;
        previewRT.Create();
        previewImage.texture = previewRT;

        var camGo = new GameObject("PreviewCamera");
        camGo.transform.SetParent(rig.transform, false);
        previewCam = camGo.AddComponent<Camera>();
        previewCam.clearFlags = CameraClearFlags.SolidColor;
        previewCam.backgroundColor = previewBackground;
        previewCam.fieldOfView = previewFieldOfView;
        previewCam.nearClipPlane = 0.05f;
        previewCam.farClipPlane = 200f;
        previewCam.targetTexture = previewRT;
        previewCam.depth = -10f;

        var lightGo = new GameObject("PreviewLight");
        lightGo.transform.SetParent(rig.transform, false);
        lightGo.transform.rotation = Quaternion.Euler(35f, 200f, 0f);
        var l = lightGo.AddComponent<Light>();
        l.type = LightType.Directional;
        l.intensity = 1.3f;
        l.color = Color.white;

        var fillGo = new GameObject("PreviewFill");
        fillGo.transform.SetParent(rig.transform, false);
        fillGo.transform.rotation = Quaternion.Euler(-20f, 20f, 0f);
        var f = fillGo.AddComponent<Light>();
        f.type = LightType.Directional;
        f.intensity = 0.55f;

        // a camera that draws to the screen, so Unity does not show "No cameras rendering" (the UI is drawn on top of it)
        bool hasScreenCam = false;
        foreach (Camera c in Camera.allCameras) if (c.targetTexture == null && c != previewCam) hasScreenCam = true;
        if (!hasScreenCam)
        {
            var bg = new GameObject("BackdropCamera");
            bg.transform.SetParent(rig.transform, false);
            var bc = bg.AddComponent<Camera>();
            bc.clearFlags = CameraClearFlags.SolidColor;
            bc.backgroundColor = backgroundColor;
            bc.cullingMask = 0;
            bc.depth = -100f;
        }
    }

    private void ShowModel()
    {
        if (idleGraph.IsValid()) idleGraph.Destroy();
        idleClip = null;
        if (model != null) { Destroy(model); model = null; }
        if (pivot != null) { Destroy(pivot.gameObject); pivot = null; }

        CharacterLibrary.Entry entry = null;
        int idx = CurrentChar();
        if (lib != null && lib.characters != null && idx >= 0 && idx < lib.characters.Count) entry = lib.characters[idx];
        if (entry == null || entry.prefab == null) return;

        model = Instantiate(entry.prefab, previewOrigin, entry.prefab.transform.rotation, rig.transform);
        model.name = "PreviewModel";
        model.SetActive(true);

        // size / centre
        Bounds b = new Bounds(previewOrigin + Vector3.up * 0.9f, Vector3.zero);
        bool first = true;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(false))
        {
            if (r is ParticleSystemRenderer || r is LineRenderer) continue;
            if (first) { b = r.bounds; first = false; } else b.Encapsulate(r.bounds);
        }
        if (first) b = new Bounds(previewOrigin + Vector3.up * 0.9f, new Vector3(0.8f, 1.8f, 0.8f));

        pivot = new GameObject("PreviewPivot").transform;
        pivot.SetParent(rig.transform, false);
        pivot.position = b.center;
        model.transform.SetParent(pivot, true);

        float h = Mathf.Max(b.size.y, b.size.x, 0.1f);
        float dist = h * 0.5f / Mathf.Tan(previewFieldOfView * 0.5f * Mathf.Deg2Rad) * Mathf.Max(0.5f, previewDistanceFactor);
        previewCam.transform.position = b.center + new Vector3(0f, 0f, dist);
        previewCam.transform.rotation = Quaternion.LookRotation(Vector3.back, Vector3.up);

        ApplyPreviewColor();

        // Idle animation
        Animator an = model.GetComponentInChildren<Animator>(true);
        if (an != null)
        {
            an.enabled = true;
            an.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            an.applyRootMotion = false;
            RuntimeAnimatorController baseCtrl = an.runtimeAnimatorController;
            if (entry.idleClip != null && baseCtrl != null)
            {
                // keep the character's own Animator Controller (so the BLINK layer keeps working) and only swap the clip of its idle state
                an.Rebind();
                an.Update(0f);
                AnimationClip orig = null;
                var infos = an.GetCurrentAnimatorClipInfo(0);
                if (infos != null && infos.Length > 0) orig = infos[0].clip;

                var oc = new AnimatorOverrideController(baseCtrl);
                var ov = new List<KeyValuePair<AnimationClip, AnimationClip>>();
                oc.GetOverrides(ov);
                bool replaced = false;
                for (int k = 0; k < ov.Count; k++)
                {
                    AnimationClip key = ov[k].Key;
                    if (key == null) continue;
                    bool hit = key == orig;
                    if (orig == null) { string nm = key.name.ToLowerInvariant(); hit = nm.Contains("idle") && !nm.Contains("blink"); }
                    if (hit) { ov[k] = new KeyValuePair<AnimationClip, AnimationClip>(key, entry.idleClip); replaced = true; }
                }
                if (replaced)
                {
                    oc.ApplyOverrides(ov);
                    an.runtimeAnimatorController = oc;
                    an.Rebind();
                }
                else Debug.LogWarning("[CharacterSelect] Could not find the idle state of '" + baseCtrl.name + "', so the Idle Clip was not used (the controller's own animation plays).");
            }
            else if (entry.idleClip != null)
            {
                // no controller on the prefab: play the clip directly (no blinking possible)
                idleGraph = PlayableGraph.Create("CharacterSelectIdle");
                idleGraph.SetTimeUpdateMode(DirectorUpdateMode.UnscaledGameTime);
                var output = AnimationPlayableOutput.Create(idleGraph, "Idle", an);
                idleClip = entry.idleClip;
                idlePlayable = AnimationClipPlayable.Create(idleGraph, idleClip);
                output.SetSourcePlayable(idlePlayable);
                idleGraph.Play();
            }
        }
    }

    private void TickIdle()
    {
        if (idleGraph.IsValid() && idleClip != null && idlePlayable.IsValid() && idlePlayable.GetTime() >= idleClip.length)
            idlePlayable.SetTime(0.0);
    }

    private void ApplyPreviewColor()
    {
        if (model == null || selColor < 0) return;
        Color c = CharacterLibrary.ColorAt(selColor);
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer || r is LineRenderer) continue;
            Material[] ms = r.materials;
            for (int i = 0; i < ms.Length; i++)
            {
                Material m = ms[i];
                if (m == null || !m.name.ToLowerInvariant().Contains("outline")) continue;
                foreach (string prop in new[] { "_BaseColor", "_Color", "_OutlineColor", "_Outline_Color", "_EdgeColor" })
                    if (m.HasProperty(prop)) m.SetColor(prop, c);
                if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c); }
            }
        }
    }

    private void OnDrag(PointerEventData e)
    {
        if (pivot == null) return;
        pivot.rotation = Quaternion.AngleAxis(-e.delta.x * dragSensitivity, Vector3.up) * pivot.rotation;   // only left / right, the character always stands upright
    }

    private void ResetView() { if (pivot != null) pivot.rotation = Quaternion.identity; }

    // =====================================================================
    //  Build the UI by code
    // =====================================================================
    private static void Place(RectTransform rt, Vector2 anchor, Vector2 pivotP, Vector2 pos, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = anchor;
        rt.pivot = pivotP;
        rt.anchoredPosition = pos;
        rt.sizeDelta = size;
    }

    private Image MakeImage(Transform parent, string n, Color col)
    {
        var go = new GameObject(n, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = col;
        return img;
    }

    private Text MakeText(Transform parent, string n, string s, int size, Color col, TextAnchor al)
    {
        var go = new GameObject(n, typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = font; t.text = s; t.fontSize = size; t.color = col; t.alignment = al;
        t.fontStyle = FontStyle.Bold;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private Button MakeButton(Transform parent, string n, string label, int fontSize, Color col, out Image img, out Text txt)
    {
        img = MakeImage(parent, n, col);
        var b = img.gameObject.AddComponent<Button>();
        b.targetGraphic = img;
        var cb = b.colors;
        cb.highlightedColor = new Color(1f, 1f, 1f, 1f);
        cb.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
        cb.disabledColor = new Color(1f, 1f, 1f, 0.55f);
        b.colors = cb;
        txt = MakeText(img.transform, "Label", label, fontSize, Color.white, TextAnchor.MiddleCenter);
        var rt = txt.rectTransform; rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero;
        return b;
    }

    private void BuildUI()
    {
        var canvasGo = new GameObject("CharacterSelectCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 10;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        Transform root = canvasGo.transform;

        // background
        var bg = MakeImage(root, "Background", backgroundColor);
        bg.rectTransform.anchorMin = Vector2.zero; bg.rectTransform.anchorMax = Vector2.one;
        bg.rectTransform.offsetMin = bg.rectTransform.offsetMax = Vector2.zero;
        bg.raycastTarget = false;

        // name
        nameText = MakeText(root, "Name", MatchSessionData.PlayerName, 64, Color.white, TextAnchor.MiddleCenter);
        Place(nameText.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -30), new Vector2(1000, 90));

        // back to the map menu
        Button backBtn = MakeButton(root, "BackButton", "< BACK TO MAP MENU", 24, new Color(0.35f, 0.38f, 0.5f, 0.95f), out Image bi, out Text bt);
        Place(bi.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(30, -30), new Vector2(330, 62));
        backBtn.onClick.AddListener(OnBackButton);

        // countdown (top right)
        timerText = MakeText(root, "Timer", "", 44, Color.white, TextAnchor.MiddleRight);
        Place(timerText.rectTransform, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-40, -30), new Vector2(420, 70));

        // gender buttons
        maleBtn = MakeButton(root, "MaleButton", "MALE", 34, Color.white, out maleImg, out Text mt);
        femaleBtn = MakeButton(root, "FemaleButton", "FEMALE", 34, Color.white, out femaleImg, out Text ft);
        mt.color = ft.color = Color.black;
        Place(maleImg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-130, -135), new Vector2(230, 76));
        Place(femaleImg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(130, -135), new Vector2(230, 76));
        maleBtn.onClick.AddListener(() => SetGender(CharacterLibrary.Gender.Male));
        femaleBtn.onClick.AddListener(() => SetGender(CharacterLibrary.Gender.Female));

        // preview picture (drag to turn)
        var prevGo = new GameObject("Preview", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
        prevGo.transform.SetParent(root, false);
        previewImage = prevGo.GetComponent<RawImage>();
        previewImage.color = Color.white;
        Place(previewImage.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, 55), new Vector2(500, 500));
        var trig = prevGo.AddComponent<EventTrigger>();
        var drag = new EventTrigger.Entry { eventID = EventTriggerType.Drag };
        drag.callback.AddListener(d => OnDrag((PointerEventData)d));
        trig.triggers.Add(drag);
        var dbl = new EventTrigger.Entry { eventID = EventTriggerType.PointerClick };
        dbl.callback.AddListener(d => { if (((PointerEventData)d).clickCount >= 2) ResetView(); });
        trig.triggers.Add(dbl);
        var hint = MakeText(prevGo.transform, "Hint", "Drag or press A / D to turn  -  double click to reset", 20, new Color(1f, 1f, 1f, 0.55f), TextAnchor.LowerCenter);
        var hr = hint.rectTransform; hr.anchorMin = Vector2.zero; hr.anchorMax = new Vector2(1, 0); hr.pivot = new Vector2(0.5f, 0); hr.anchoredPosition = new Vector2(0, 8); hr.sizeDelta = new Vector2(0, 30);

        // variant arrows + character name
        prevBtn = MakeButton(root, "PrevButton", "<", 44, new Color(1f, 1f, 1f, 0.18f), out Image pi, out Text pt);
        nextBtn = MakeButton(root, "NextButton", ">", 44, new Color(1f, 1f, 1f, 0.18f), out Image ni, out Text nt);
        Place(pi.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-170, -247), new Vector2(90, 66));
        Place(ni.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(170, -247), new Vector2(90, 66));
        prevBtn.onClick.AddListener(() => StepVariant(-1));
        nextBtn.onClick.AddListener(() => StepVariant(1));
        charNameText = MakeText(root, "CharacterName", "", 34, Color.white, TextAnchor.MiddleCenter);
        Place(charNameText.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0, -247), new Vector2(240, 66));

        // main button + change button + status
        mainBtn = MakeButton(root, "ReadyButton", "READY", 42, new Color(0.2f, 0.72f, 0.35f, 1f), out mainBtnImg, out mainBtnText);
        Place(mainBtnImg.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 55), new Vector2(560, 90));
        mainBtn.onClick.AddListener(OnMainButton);
        changeBtn = MakeButton(root, "ChangeButton", "CHANGE", 28, new Color(0.75f, 0.3f, 0.3f, 1f), out Image ci, out Text ct);
        Place(ci.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 0f), new Vector2(300, 55), new Vector2(190, 90));
        changeBtn.onClick.AddListener(OnChangeButton);
        statusText = MakeText(root, "Status", "", 28, new Color(1f, 1f, 1f, 0.85f), TextAnchor.MiddleCenter);
        statusText.horizontalOverflow = HorizontalWrapMode.Wrap; statusText.verticalOverflow = VerticalWrapMode.Truncate;
        statusText.resizeTextForBestFit = true; statusText.resizeTextMinSize = 13; statusText.resizeTextMaxSize = 28;
        Place(statusText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 152), new Vector2(1300, 70));

        // colour panel (right)
        var cp = MakeImage(root, "ColorPanel", panelColor);
        Place(cp.rectTransform, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(-50, -10), new Vector2(520, 640));
        colorTitle = MakeText(cp.transform, "Title", "COLOR", 38, accentColor, TextAnchor.MiddleCenter);
        Place(colorTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -20), new Vector2(400, 60));
        int n = CharacterLibrary.PaletteLength;

        // scroll view: more colours than fit -> scroll with the mouse wheel / drag / the bar on the right
        var viewGo = new GameObject("Scroll", typeof(RectTransform), typeof(RectMask2D), typeof(ScrollRect), typeof(Image));
        viewGo.transform.SetParent(cp.transform, false);
        viewGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0f);
        Place((RectTransform)viewGo.transform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-8, 20), new Vector2(460, 520));
        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewGo.transform, false);
        var content = (RectTransform)contentGo.transform;
        int rowsNeeded = (n + 2) / 3;
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = new Vector2(1f, 1f); content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = new Vector2(0f, rowsNeeded * 150f + 10f);
        var sr = viewGo.GetComponent<ScrollRect>();
        sr.content = content; sr.viewport = (RectTransform)viewGo.transform;
        sr.horizontal = false; sr.vertical = true;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.scrollSensitivity = 40f;

        var barImg = MakeImage(cp.transform, "ScrollBar", new Color(1f, 1f, 1f, 0.08f));
        Place(barImg.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-14, 20), new Vector2(12, 520));
        var handle = MakeImage(barImg.transform, "Handle", new Color(1f, 1f, 1f, 0.45f));
        handle.rectTransform.anchorMin = Vector2.zero; handle.rectTransform.anchorMax = Vector2.one;
        handle.rectTransform.offsetMin = handle.rectTransform.offsetMax = Vector2.zero;
        var bar = barImg.gameObject.AddComponent<Scrollbar>();
        bar.handleRect = handle.rectTransform;
        bar.targetGraphic = handle;
        bar.direction = Scrollbar.Direction.BottomToTop;
        sr.verticalScrollbar = bar;
        sr.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        barImg.gameObject.SetActive(rowsNeeded * 150 > 520);

        for (int i = 0; i < n; i++)
        {
            int col = i % 3, row = i / 3;
            var frame = MakeImage(content, "Swatch" + i, new Color(1f, 1f, 1f, 0f));
            Place(frame.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(8 + col * 150, -8 - row * 150), new Vector2(136, 136));
            frame.raycastTarget = false;
            var fill = MakeImage(frame.transform, "Fill", CharacterLibrary.ColorAt(i));
            fill.rectTransform.anchorMin = Vector2.zero; fill.rectTransform.anchorMax = Vector2.one;
            fill.rectTransform.offsetMin = new Vector2(8, 8); fill.rectTransform.offsetMax = new Vector2(-8, -8);
            var b = fill.gameObject.AddComponent<Button>();
            b.targetGraphic = fill;
            var cb = b.colors; cb.disabledColor = Color.white; cb.highlightedColor = new Color(1.1f, 1.1f, 1.1f, 1f); b.colors = cb;
            int idx = i;
            b.onClick.AddListener(() => PickColor(idx));
            var lbl = MakeText(fill.transform, "Label", "", 18, Color.white, TextAnchor.MiddleCenter);
            var lr = lbl.rectTransform; lr.anchorMin = Vector2.zero; lr.anchorMax = Vector2.one; lr.offsetMin = lr.offsetMax = Vector2.zero;
            var ol = lbl.gameObject.AddComponent<Outline>(); ol.effectColor = new Color(0, 0, 0, 0.9f); ol.effectDistance = new Vector2(2, -2);
            swatches.Add(new Swatch { button = b, color = fill, frame = frame, label = lbl });
        }

        // players list (left)
        var pp = MakeImage(root, "PlayersPanel", panelColor);
        Place(pp.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(50, -10), new Vector2(520, 640));
        playersTitle = MakeText(pp.transform, "Title", "PLAYERS", 38, accentColor, TextAnchor.MiddleCenter);
        Place(playersTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -20), new Vector2(400, 60));
        for (int r = 0; r < MatchSessionData.MaxBrawlPlayers; r++)   // 5 rows: Brawl fits 5 players
        {
            var rowGo = new GameObject("Row" + r, typeof(RectTransform));
            rowGo.transform.SetParent(pp.transform, false);
            Place((RectTransform)rowGo.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0, -100 - r * 100), new Vector2(470, 92));   // 5 rows fit above the bot note
            var chip = MakeImage(rowGo.transform, "Chip", new Color(1, 1, 1, 0.12f));
            Place(chip.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(10, 0), new Vector2(70, 70));
            var nm = MakeText(rowGo.transform, "Name", "", 26, Color.white, TextAnchor.MiddleLeft);
            nm.horizontalOverflow = HorizontalWrapMode.Wrap; nm.verticalOverflow = VerticalWrapMode.Truncate;
            nm.resizeTextForBestFit = true; nm.resizeTextMinSize = 14; nm.resizeTextMaxSize = 26;
            Place(nm.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(95, 17), new Vector2(365, 38));
            var st = MakeText(rowGo.transform, "Status", "", 20, Color.white, TextAnchor.MiddleLeft);
            Place(st.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(95, -20), new Vector2(365, 30));
            rowGo.SetActive(false);
            rows.Add(new Row { root = rowGo, chip = chip, name = nm, status = st });
        }
        botsText = MakeText(pp.transform, "Bots", "", 18, new Color(1f, 1f, 1f, 0.55f), TextAnchor.MiddleCenter);
        botsText.horizontalOverflow = HorizontalWrapMode.Wrap; botsText.verticalOverflow = VerticalWrapMode.Truncate;
        Place(botsText.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0, 14), new Vector2(460, 56));
    }
}