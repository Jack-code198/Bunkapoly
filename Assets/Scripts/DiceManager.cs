using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using System.Collections;

/// <summary>
/// Local presentation of the turn flow. The server (NetworkGameState) owns turn order, timers,
/// movement and rules. The server picks the two dice values; EVERY client (roller, observers, bots' turns) plays the same scripted
/// tumbling animation that lands exactly on those values, so nobody sees dice snapping to a number.
/// </summary>
public class DiceManager : MonoBehaviour
{
    public static DiceManager Instance { get; private set; }

    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Camera Controller")]
    public BoardCameraController cameraController;

    [Header("Action UI To Hide Outside Main Camera")]
    public PlayerActionsAndTabUI playerActionsAndTabUI;

    [Header("Players (auto-filled by seat, kept for inspector compatibility)")]
    public PlayerController[] allPlayers;

    [Header("Audio")]
    public AudioClip diceRollSound;
    public AudioSource audioSource;
    public UnityEngine.Audio.AudioMixerGroup sfxMixerGroup;

    [Header("Dice Drop Settings")]
    public float dropHeight = 15f;
    public float dropDownForce = 25f;

    [Header("Roll Dice Timer (display only; server enforces the limit)")]
    public TimeScript rollTime;
    public float rollTimeLimit = 60f;

    [Header("Dice Result Sprite Display")]
    public Sprite[] diceFaceSprites;
    public Image[] diceResultImages;

    private int lastTimerTurn = -1;
    private bool localRollRequested = false;
    private Coroutine animRoutine;
    private Coroutine resultRoutine;

    [HideInInspector] public PlayerController playerController;

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        NetworkGameState.OnTurnStateChanged += HandleTurnState;
        NetworkGameState.OnRollStarted += HandleRollStarted;
        NetworkGameState.OnRollAnimation += HandleRollAnimation;
        NetworkGameState.OnDiceRolled += HandleDiceRolled;
        NetworkGameState.OnMoveStarted += HandleMoveStarted;
        NetworkGameState.OnGameFinished += HandleGameFinished;
    }

    private void OnDisable()
    {
        NetworkGameState.OnTurnStateChanged -= HandleTurnState;
        NetworkGameState.OnRollStarted -= HandleRollStarted;
        NetworkGameState.OnRollAnimation -= HandleRollAnimation;
        NetworkGameState.OnDiceRolled -= HandleDiceRolled;
        NetworkGameState.OnMoveStarted -= HandleMoveStarted;
        NetworkGameState.OnGameFinished -= HandleGameFinished;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (cameraController == null) cameraController = GetComponent<BoardCameraController>();
        if (playerActionsAndTabUI == null) playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();
        if (sfxMixerGroup != null) audioSource.outputAudioMixerGroup = sfxMixerGroup;

        if (diceRigidbodies != null)
        {
            for (int i = 0; i < diceRigidbodies.Length; i++)
            {
                if (diceRigidbodies[i] == null) continue;
                diceRigidbodies[i].isKinematic = true;
                diceRigidbodies[i].collisionDetectionMode = CollisionDetectionMode.Discrete;
                // own physics layer: the dice only collide with the board, the walls and each other
                int diceLayer = LayerMask.NameToLayer("Dice");
                if (diceLayer >= 0)
                    foreach (Transform t in diceRigidbodies[i].GetComponentsInChildren<Transform>(true)) t.gameObject.layer = diceLayer;
            }
        }

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.onClick.RemoveAllListeners();
            GameUIManager.Instance.rollDiceButton.onClick.AddListener(OnRollDiceButtonClicked);
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);
        }

        if (rollTime != null) rollTime.HideTimer();
        HideDiceResults();
    }

    private void Update()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame && CanLocalRoll())
            BeginLocalRoll();
    }

    // ------------------------------------------------------------------
    //  Local rolling (only asks the server; the server picks the numbers)
    // ------------------------------------------------------------------
    private bool CanLocalRoll()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.GameEnded) return false;
        if (!gs.IsMyTurn || gs.Phase != NetworkGameState.PhaseWaitRoll) return false;
        if (localRollRequested) return false;
        PlayerController pc = PlayerController.Local;
        return pc != null && !pc.IsMoving && !pc.isBot;
    }

    public void OnRollDiceButtonClicked()
    {
        if (CanLocalRoll()) BeginLocalRoll();
    }

    private void BeginLocalRoll()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        localRollRequested = true;
        gs.RequestRollStart();
        SetRollButtonVisible(false);
        if (rollTime != null) rollTime.HideTimer();
    }

    // ------------------------------------------------------------------
    //  Server-driven events (run on every peer)
    // ------------------------------------------------------------------
    private void HandleTurnState(int seat, int phase)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        playerController = gs.GetPlayer(seat);
        SyncAllPlayersArray(gs);

        if (phase == NetworkGameState.PhaseWaitRoll)
        {
            localRollRequested = false;

            ApplyCameraModeAndUI("Main");
            SetRollButtonVisible(gs.IsMyTurn);

            if (rollTime != null)
            {
                if (lastTimerTurn != gs.TurnCounter)
                {
                    lastTimerTurn = gs.TurnCounter;
                    if (playerController != null && !playerController.isBot)
                        rollTime.StartTimer(gs.RollLimit > 0 ? gs.RollLimit : rollTimeLimit);
                    else
                        rollTime.HideTimer();
                }
            }
        }
        else
        {
            SetRollButtonVisible(false);
            if (rollTime != null) rollTime.HideTimer();

            // Keep showing whose round it is while they move / land / buy (the "is rolling..." text has its own event).
            if (GameUIManager.Instance != null && seat >= 0 && phase != NetworkGameState.PhaseRolling && phase != NetworkGameState.PhaseGameOver)
                GameUIManager.Instance.SetCenterTurnMessage(TurnLabel(gs, seat));
        }
    }

    private void SyncAllPlayersArray(NetworkGameState gs)
    {
        if (allPlayers == null || allPlayers.Length != NetworkGameState.MaxSeats)
            allPlayers = new PlayerController[NetworkGameState.MaxSeats];
        for (int i = 0; i < NetworkGameState.MaxSeats; i++) allPlayers[i] = gs.GetPlayer(i);
    }

    private void HandleRollStarted(int seat)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.IsMyTurn) return;

        if (GameUIManager.Instance != null)
            GameUIManager.Instance.SetCenterTurnMessage($"{gs.GetSeatName(seat)} is rolling...");
    }

    private void HandleDiceRolled(int seat, int d1, int d2)
    {
        if (resultRoutine != null) StopCoroutine(resultRoutine);
        resultRoutine = StartCoroutine(ShowDiceResultsRoutine(d1, d2));
    }

    private IEnumerator ShowDiceResultsRoutine(int d1, int d2)
    {
        DisplayDiceResults(new int[] { d1, d2 });
        yield return new WaitForSeconds(1.2f);
        HideDiceResults();
        resultRoutine = null;
    }

    // ------------------------------------------------------------------
    //  The shared dice animation (identical on every peer: same values, same seed)
    // ------------------------------------------------------------------
    private void HandleRollAnimation(int seat, int d1, int d2, int seed)
    {
        if (animRoutine != null) StopCoroutine(animRoutine);
        animRoutine = StartCoroutine(PlayRollAnimation(d1, d2, seed));
    }

    // ---- Real physics, pre-simulated -----------------------------------------------------------
    // Both dice are really thrown in a hidden physics world (gravity, bounces, friction, they collide with each
    // other and with a tray, so they can never overlap). The recording is then played back on the real dice.
    // The server's number is matched WITHOUT any twisting: the die is symmetric, so we only choose which pips
    // are printed on the face that the simulation happened to leave on top (a constant visual offset applied
    // from the very first frame). Every peer simulates from the same seed, and every peer shows the server value.
    private const float SimStep = 1f / 60f;
    private const float GravityScale = 2.2f;      // a little snappier than real life
    private const float MaxSimSeconds = 2.3f;

    private static PhysicsScene simPhysics;
    private static UnityEngine.SceneManagement.Scene simScene;
    private static bool simSceneReady;

    private static bool EnsureSimScene()
    {
        if (simSceneReady && simScene.IsValid()) return true;
        simScene = UnityEngine.SceneManagement.SceneManager.CreateScene("DiceSimulation",
            new UnityEngine.SceneManagement.CreateSceneParameters(UnityEngine.SceneManagement.LocalPhysicsMode.Physics3D));
        if (!simScene.IsValid()) return false;
        simPhysics = simScene.GetPhysicsScene();
        simSceneReady = true;
        return true;
    }

    private IEnumerator PlayRollAnimation(int d1, int d2, int seed)
    {
        NetworkGameState g0 = NetworkGameState.Instance;
        bool myRoll = g0 != null && g0.IsMyTurn;
        // "Always follow me": every roll (mine or somebody else's) still cuts to the dice camera, then goes back to following me
        bool toDice = myRoll || (Setting.AlwaysFollowMe && g0 != null && g0.LocalSeat >= 0);
        ApplyCameraModeAndUI(toDice ? "Dice" : "Main");
        yield return null;

        if (diceRigidbodies == null || diceRigidbodies.Length == 0) yield break;
        int n = Mathf.Min(2, diceRigidbodies.Length);
        int[] values = { d1, d2 };
        System.Random rng = new System.Random(seed);

        float edge = 1f;
        {
            Rigidbody r0 = diceRigidbodies[0];
            if (r0 != null)
            {
                Collider col = r0.GetComponentInChildren<Collider>();
                if (col is BoxCollider bc) edge = bc.size.y * Mathf.Abs(r0.transform.lossyScale.y);
                else if (col != null) edge = col.bounds.size.y;
            }
            edge = Mathf.Max(0.2f, edge);
        }
        float half = edge * 0.5f;

        float baseX = spawnPoint != null ? spawnPoint.position.x : 0f;
        float baseZ = spawnPoint != null ? spawnPoint.position.z : 0f;
        float groundY = FindGroundY(baseX, baseZ, null);
        Vector3 origin = new Vector3(baseX, groundY, baseZ);

        for (int i = 0; i < n; i++)
            if (diceRigidbodies[i] != null) diceRigidbodies[i].isKinematic = true;

        // ---------- hidden simulation ----------
        Vector3[][] pos = new Vector3[n][];
        Quaternion[][] rot = new Quaternion[n][];
        Quaternion[] visualOffset = new Quaternion[n];
        int frames = 0;

        bool simOk = EnsureSimScene();
        System.Collections.Generic.List<GameObject> temp = new System.Collections.Generic.List<GameObject>();
        if (simOk)
        {
            PhysicsMaterial mat = new PhysicsMaterial("DiceSim")
            {
                bounciness = 0.35f,
                dynamicFriction = 0.5f,
                staticFriction = 0.6f,
                bounceCombine = PhysicsMaterialCombine.Maximum,
                frictionCombine = PhysicsMaterialCombine.Average
            };

            float trayX = edge * 3.4f, trayZ = edge * 2.6f, wallH = edge * 40f;
            GameObject Box(string nm, Vector3 c, Vector3 size)
            {
                GameObject g = new GameObject(nm);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(g, simScene);
                g.transform.position = c;
                BoxCollider b = g.AddComponent<BoxCollider>();
                b.size = size;
                b.sharedMaterial = mat;
                temp.Add(g);
                return g;
            }
            Box("Floor", new Vector3(0, -1f, 0), new Vector3(trayX * 2f + 4f, 2f, trayZ * 2f + 4f));
            Box("WallL", new Vector3(-trayX - 0.5f, wallH * 0.5f, 0), new Vector3(1f, wallH, trayZ * 2f + 4f));
            Box("WallR", new Vector3(trayX + 0.5f, wallH * 0.5f, 0), new Vector3(1f, wallH, trayZ * 2f + 4f));
            Box("WallB", new Vector3(0, wallH * 0.5f, -trayZ - 0.5f), new Vector3(trayX * 2f + 4f, wallH, 1f));
            Box("WallF", new Vector3(0, wallH * 0.5f, trayZ + 0.5f), new Vector3(trayX * 2f + 4f, wallH, 1f));

            Rigidbody[] sim = new Rigidbody[n];
            float drop = Mathf.Clamp(dropHeight - groundY, edge * 4f, edge * 7f);
            for (int i = 0; i < n; i++)
            {
                GameObject g = new GameObject("SimDie" + i);
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(g, simScene);
                float sx = (i == 0 ? -1f : 1f) * edge * (1.1f + (float)rng.NextDouble() * 0.5f);
                float sz = ((float)rng.NextDouble() - 0.5f) * edge * 1.6f;
                g.transform.position = new Vector3(sx, drop + i * edge * 0.2f, sz);
                Quaternion q = new Quaternion((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f,
                                              (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f);
                if (q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w < 0.001f) q = Quaternion.identity;
                g.transform.rotation = Quaternion.Normalize(q);

                BoxCollider bc = g.AddComponent<BoxCollider>();
                bc.size = Vector3.one * edge;
                bc.sharedMaterial = mat;
                Rigidbody rb = g.AddComponent<Rigidbody>();
                rb.useGravity = false;
                rb.mass = 1f;
                rb.linearDamping = 0.05f;
                rb.angularDamping = 0.5f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                rb.interpolation = RigidbodyInterpolation.Interpolate;   // smooth tumbling between physics steps (looks only, same result)
                // a toss: a bit of sideways speed towards the middle and a lot of tumbling
                Vector3 toward = new Vector3(-sx, 0f, -sz).normalized;
                rb.linearVelocity = toward * (1.5f + (float)rng.NextDouble() * 2.5f) * edge
                                    + new Vector3(((float)rng.NextDouble() - 0.5f) * edge, 0f, ((float)rng.NextDouble() - 0.5f) * edge * 2f);
                rb.angularVelocity = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f).normalized
                                     * (14f + (float)rng.NextDouble() * 12f);
                sim[i] = rb;
                temp.Add(g);
                pos[i] = new Vector3[Mathf.CeilToInt(MaxSimSeconds / SimStep) + 2];
                rot[i] = new Quaternion[pos[i].Length];
            }

            int maxFrames = pos[0].Length;
            int calm = 0;
            for (int f = 0; f < maxFrames; f++)
            {
                for (int i = 0; i < n; i++) { pos[i][f] = sim[i].position; rot[i][f] = sim[i].rotation; }
                frames = f + 1;

                bool still = true;
                for (int i = 0; i < n; i++)
                {
                    if (sim[i].linearVelocity.sqrMagnitude > 0.01f * edge * edge || sim[i].angularVelocity.sqrMagnitude > 0.08f) still = false;
                }
                calm = still ? calm + 1 : 0;
                if (calm >= 10 && f > 20) break;

                for (int i = 0; i < n; i++)
                    sim[i].AddForce(Vector3.down * 9.81f * GravityScale, ForceMode.Acceleration);
                simPhysics.Simulate(SimStep);
            }

            // Which local axis of the simulated cube ended up pointing up? Print the server's number on that face.
            for (int i = 0; i < n; i++)
            {
                Quaternion fin = rot[i][frames - 1];
                Vector3[] axes = { Vector3.up, Vector3.down, Vector3.forward, Vector3.back, Vector3.right, Vector3.left };
                Vector3 best = Vector3.up; float bd = -2f;
                foreach (Vector3 a in axes)
                {
                    float d = Vector3.Dot(fin * a, Vector3.up);
                    if (d > bd) { bd = d; best = a; }
                }
                visualOffset[i] = Quaternion.FromToRotation(FaceDirForValue(Mathf.Clamp(values[i], 1, 6)), best);

                // If the simulation was cut short while still leaning, straighten the final pose slightly.
                if (bd < 0.999f)
                {
                    Quaternion fix = Quaternion.FromToRotation(fin * best, Vector3.up);
                    rot[i][frames - 1] = fix * fin;
                    Vector3 p = pos[i][frames - 1]; p.y = half; pos[i][frames - 1] = p;
                }
            }

            foreach (GameObject g in temp) if (g != null) Destroy(g);
        }
        else
        {
            // No hidden world available: fall back to a plain drop that already faces the right way.
            frames = 2;
            for (int i = 0; i < n; i++)
            {
                pos[i] = new Vector3[] { new Vector3((i == 0 ? -1f : 1f) * edge * 1.2f, edge * 5f, 0f), new Vector3((i == 0 ? -1f : 1f) * edge * 1.2f, half, 0f) };
                rot[i] = new Quaternion[] { Quaternion.identity, Quaternion.identity };
                visualOffset[i] = Quaternion.FromToRotation(FaceDirForValue(Mathf.Clamp(values[i], 1, 6)), Vector3.up);
            }
        }

        if (audioSource != null && diceRollSound != null) audioSource.PlayOneShot(diceRollSound);

        // ---------- playback on the real dice ----------
        float t = 0f;
        float length = (frames - 1) * SimStep;
        while (t < length)
        {
            t += Time.deltaTime;
            float ft = Mathf.Min(t, length) / SimStep;
            int f0 = Mathf.Clamp(Mathf.FloorToInt(ft), 0, frames - 1);
            int f1 = Mathf.Min(f0 + 1, frames - 1);
            float k = ft - f0;
            for (int i = 0; i < n; i++)
            {
                Rigidbody rb = diceRigidbodies[i];
                if (rb == null) continue;
                Vector3 p = Vector3.Lerp(pos[i][f0], pos[i][f1], k);
                Quaternion r = Quaternion.Slerp(rot[i][f0], rot[i][f1], k);
                rb.transform.SetPositionAndRotation(origin + p, r * visualOffset[i]);
            }
            yield return null;
        }
        for (int i = 0; i < n; i++)
        {
            Rigidbody rb = diceRigidbodies[i];
            if (rb == null) continue;
            rb.transform.SetPositionAndRotation(origin + pos[i][frames - 1], rot[i][frames - 1] * visualOffset[i]);
        }

        animRoutine = null;
    }

    /// <summary>Top of the first collider that is not a die, straight below (x, z) starting from the drop height.</summary>
    private float FindGroundY(float x, float z, Rigidbody self)
    {
        float fromY = dropHeight;
        RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, fromY, z), Vector3.down, fromY + 100f, ~0, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        float y = spawnPoint != null ? spawnPoint.position.y : 0f;
        foreach (RaycastHit h in hits)
        {
            if (h.rigidbody != null && System.Array.IndexOf(diceRigidbodies, h.rigidbody) >= 0) continue;
            if (h.distance < best) { best = h.distance; y = h.point.y; }
        }
        return y;
    }

    /// <summary>Local direction of the die face that shows `value`.</summary>
    private static Vector3 FaceDirForValue(int value)
    {
        switch (value)
        {
            case 2: return Vector3.up;
            case 5: return Vector3.down;
            case 1: return Vector3.forward;
            case 6: return Vector3.back;
            case 4: return Vector3.right;
            default: return Vector3.left; // 3
        }
    }

    private void HandleMoveStarted(int seat, int steps)
    {
        ApplyCameraModeAndUI("PlayerFollow", seat);
    }

    private void HandleGameFinished(int winner, string reason)
    {
        SetRollButtonVisible(false);
        if (rollTime != null) rollTime.HideTimer();
    }

    // ------------------------------------------------------------------
    //  Camera + UI
    // ------------------------------------------------------------------
    /// <summary>"Your Turn (Jack)" on my turn, "Turn: Bot 1 (AI)" / "Turn: Friend" on everybody else's. Always built from the seat list.</summary>
    private static string TurnLabel(NetworkGameState gs, int seat)
    {
        string name = gs.GetSeatName(seat);
        if (gs.IsMyTurn) return $"Your Turn ({name})";
        return gs.IsBot(seat) ? $"Turn: {name} (AI)" : $"Turn: {name}";
    }

    /// <summary>Puts the camera in Main view (free to switch with the camera key afterwards). Used when a window needs the board, e.g. picking tiles to steal.</summary>
    public void ForceMainCamera()
    {
        ApplyCameraModeAndUI("Main", -1, true);
    }

    /// <param name="forced">The whole board must be seen (picking tiles to steal, tsunami / typhoon): the camera settings do not change it.</param>
    private void ApplyCameraModeAndUI(string mode, int followSeat = -1, bool forced = false)
    {
        string originalMode = mode;
        NetworkGameState gs = NetworkGameState.Instance;

        if (forced) { /* keep Main */ }
        else if (Setting.AlwaysFollowMe && gs != null && gs.LocalSeat >= 0)
        {
            if (mode == "PlayerFollow" || mode == "Main")
            {
                mode = "PlayerFollow";
                followSeat = gs.LocalSeat;
            }
        }

        else if (!Setting.AutoCamera && (mode == "Dice" || mode == "PlayerFollow"))
        {
            mode = "Main";
        }

        int seat = followSeat >= 0 ? followSeat : (gs != null ? gs.CurrentSeat : 0);
        if (seat < 0) seat = 0;

        if (cameraController != null) cameraController.SetCameraMode(mode, seat);

        bool isMainCamera = originalMode == "Main";
        PlayerController local = PlayerController.Local;
        // Trade / Properties stay available while the dice roll and while pieces move (any camera mode): rolling must not
        // close or hide them. They are only hidden for bots, eliminated players or before the local player exists.
        bool showButtons = local != null && !local.isBot && !local.isBankrupt;
        SetActionButtonsVisible(showButtons);

        if (GameUIManager.Instance == null) return;
        GameUIManager.Instance.SetMainCameraMode(isMainCamera);

        if (isMainCamera && gs != null)
        {
            // the label names whose turn it is - NOT the seat the camera follows ("Always follow me" makes that my own seat)
            GameUIManager.Instance.SetCenterTurnMessage(TurnLabel(gs, gs.CurrentSeat >= 0 ? gs.CurrentSeat : seat));
            GameUIManager.Instance.ShowOtherPlayersIPPanel(allPlayers);
        }
        else if (!isMainCamera)
        {
            GameUIManager.Instance.HideCenterTurnMessage();
            GameUIManager.Instance.HideOtherPlayersIPPanel();
            GameUIManager.Instance.HideUpgradePanel();
        }
    }

    private void SetActionButtonsVisible(bool visible)
    {
        if (playerActionsAndTabUI == null) playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();
        if (playerActionsAndTabUI == null) return;

        if (playerActionsAndTabUI.propertiesButton != null)
            playerActionsAndTabUI.propertiesButton.gameObject.SetActive(visible);
        if (playerActionsAndTabUI.tradeButton != null)
            playerActionsAndTabUI.tradeButton.gameObject.SetActive(visible);

        if (!visible)
        {
            if (playerActionsAndTabUI.myPropertiesPanel != null) playerActionsAndTabUI.myPropertiesPanel.SetActive(false);
            if (playerActionsAndTabUI.tradePanel != null) playerActionsAndTabUI.tradePanel.SetActive(false);
        }
    }

    private void SetRollButtonVisible(bool visible)
    {
        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(visible);
            GameUIManager.Instance.SetRollButtonInteractable(visible);
        }
    }

    private void DisplayDiceResults(int[] diceValues)
    {
        if (diceResultImages == null || diceFaceSprites == null || diceFaceSprites.Length < 6) return;

        for (int i = 0; i < diceResultImages.Length; i++)
        {
            if (diceResultImages[i] == null) continue;
            if (i < diceValues.Length && diceValues[i] >= 1 && diceValues[i] <= 6)
            {
                diceResultImages[i].sprite = diceFaceSprites[diceValues[i] - 1];
                diceResultImages[i].gameObject.SetActive(true);
            }
            else
            {
                diceResultImages[i].gameObject.SetActive(false);
            }
        }
    }

    private void HideDiceResults()
    {
        if (diceResultImages == null) return;
        for (int i = 0; i < diceResultImages.Length; i++)
            if (diceResultImages[i] != null) diceResultImages[i].gameObject.SetActive(false);
    }

    /// <summary>Compatibility: turn order is server-driven now. Does nothing on clients.</summary>
    public void ReadyForNextTurn() { }

    /// <summary>Compatibility with old call sites.</summary>
    public void StartTurn() { }
}