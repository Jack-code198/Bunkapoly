using System.Collections.Generic;
using Unity.Collections;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Runs one multiplayer brawl round in the 3D scene: last player standing wins.
/// Host: when everybody has loaded the scene, spawns one BrawlPlayer per connected player (with the character they picked),
/// counts down 3-2-1, lets them fight, and declares the winner when only one is left.
/// Everyone: shows the countdown, players left, the winner and a "Back to Map Menu" button.
/// Not connected (pressing Play straight in this scene) = does nothing, the test player in the scene works as before.
/// Made by Bunkapoly > Setup Brawl Mode In This Scene.
/// </summary>
public class BrawlMatchManager : NetworkBehaviour
{
    public enum Phase { Waiting = 0, Countdown = 1, Fighting = 2, Finished = 3 }

    public static BrawlMatchManager Instance { get; private set; }

    /// <summary>True while players may move and attack. Always true when there is no brawl running (single-player testing).</summary>
    public static bool AllowFighting => Instance == null || !Instance.IsSpawned || Instance.CurrentPhase == Phase.Fighting;

    [Header("Players")]
    [Tooltip("The BrawlPlayer prefab (must also be in DefaultNetworkPrefabs).")]
    public GameObject brawlPlayerPrefab;
    [Tooltip("Where players start (player 1 = first point ...). Empty = a ring around this object.")]
    public Transform[] spawnPoints;
    public float spawnRadius = 4f;
    [Tooltip("The single-player test character in the scene. Hidden during a network match.")]
    public GameObject offlinePlayer;

    [Header("Rules")]
    public float countdownSeconds = 3f;
    [Tooltip("A winner is only declared if the round started with at least this many players (1 player = practice).")]
    public int minPlayersForWin = 2;
    [Tooltip("Spawn anyway after this many seconds if some player is slow to load.")]
    public float waitForPlayersTimeout = 10f;
    public string menuScene = "MapSelection";
    [Tooltip("How hard the bots fight. The number of bots is the host's Bot Count setting (humans + bots = 4 at most).")]
    public BrawlBot.Difficulty botDifficulty = BrawlBot.Difficulty.Normal;

    [Header("Snow piles (random every round)")]
    [Tooltip("ON: at the start of every round the host moves all snow piles to new random spots (everyone sees the same spots).")]
    public bool randomizeSnowPiles = true;
    [Tooltip("Piles are placed inside this radius around this object. 0 = 2.5 x Spawn Radius.")]
    public float pileAreaRadius = 0f;
    [Tooltip("Minimum distance between two piles.")]
    public float minDistanceBetweenPiles = 3f;
    [Tooltip("Minimum distance from any player's start point.")]
    public float minDistanceFromSpawns = 2f;
    [Tooltip("Piles never go where the ground is more than this much higher / lower than this object (keeps them off roofs, steps and out of holes).")]
    public float maxHeightDifference = 1.0f;
    [Tooltip("How many snowballs one pile holds. When it is empty it disappears...")]
    public int snowPerPile = 6;
    [Tooltip("...and comes back after a random time between these two (seconds).")]
    public float pileRespawnMin = 10f;
    public float pileRespawnMax = 20f;
    [Tooltip("ON: an emptied pile comes back somewhere else. OFF: in the same spot.")]
    public bool respawnAtNewSpot = true;

    private NetworkVariable<int> phase = new NetworkVariable<int>((int)Phase.Waiting);
    private NetworkVariable<double> phaseEndTime = new NetworkVariable<double>(0);
    private NetworkVariable<int> startedWith = new NetworkVariable<int>(0);
    private NetworkVariable<FixedString64Bytes> winnerName = new NetworkVariable<FixedString64Bytes>(new FixedString64Bytes(""));
    private NetworkVariable<ulong> winnerClient = new NetworkVariable<ulong>(ulong.MaxValue);
    // the winner's NetworkObjectId: bots are owned by the host, so the owner id alone cannot tell the host from a bot
    private NetworkVariable<ulong> winnerObject = new NetworkVariable<ulong>(ulong.MaxValue);

    private bool IsWinner(BrawlPlayer p) => p != null && p.IsSpawned && winnerObject.Value != ulong.MaxValue && p.NetworkObjectId == winnerObject.Value;
    private BrawlPlayer WinnerPlayer { get { foreach (BrawlPlayer p in BrawlPlayer.All) if (IsWinner(p)) return p; return null; } }
    private NetworkList<Vector3> pilePositions;
    private NetworkList<int> pileStock;

    // ---- rematch: the winner asks, every other human must accept ----
    private NetworkVariable<bool> rematchOpen = new NetworkVariable<bool>(false);
    private NetworkVariable<FixedString64Bytes> rematchFrom = new NetworkVariable<FixedString64Bytes>(new FixedString64Bytes(""));
    private NetworkList<ulong> rematchAccepted;
    private NetworkVariable<ulong> rematchAsker = new NetworkVariable<ulong>(ulong.MaxValue);   // who may ask (clients cannot read the connection list)
    private NetworkVariable<int> rematchNeed = new NetworkVariable<int>(0);                     // humans still connected
    private bool rematchStarting;
    private string rematchNotice = ""; private float rematchNoticeUntil;
    private bool iAnswered;
    private bool popupSounded;

    /// <summary>Who played last round (host only, survives the scene reload) so the rematch keeps the same names, characters and colours.</summary>
    private struct RosterEntry { public ulong client; public bool bot; public string name; public int model, color; }
    private static List<RosterEntry> rematchRoster;
    private float[] pileRespawnAt = new float[0];
    private readonly List<SnowPile> piles = new List<SnowPile>();

    public Phase CurrentPhase => (Phase)phase.Value;
    private bool spawnedPlayers;
    private float waitStart;
    private double fightStartedAt = -1;

    [Header("Arena walls")]
    [Tooltip("The table the map stands on. Empty = the object named Table Object Name. Invisible walls are put along its edges.")]
    public GameObject tableObject;
    public string tableObjectName = "table";
    [Tooltip("Not used any more (the old AirWall objects stay switched off).")]
    public string airWallPrefix = "AirWall";
    [Tooltip("How high the table edge walls go above this object (metres), so jumping off a pagoda cannot clear them.")]
    public float airWallHeight = 60f;
    [Tooltip("Thickness of the table edge walls (metres).")]
    public float edgeWallThickness = 1f;
    [Tooltip("ON: nobody can ever get past the air walls, however high they jump (their position is kept inside the walls every frame).")]
    public bool hardArenaLimit = true;

    [Header("Weather")]
    [Tooltip("Chance that a rain / thunderstorm / snow starts as soon as the round begins (the normal weather cycle carries on after).")]
    [Range(0f, 1f)] public float weatherOnStartChance = 0.75f;
    [Tooltip("Width of the area where it rains / snows (metres). 0 = from the snow pile area.")]
    public float weatherAreaSize = 0f;

    [Tooltip("Seconds to wait after the players are spawned (and the frame rate is smooth) before the 3-2-1 starts, so loading hitches do not eat the countdown and its sound.")]
    public float countdownSettleSeconds = 1.5f;

    /// <summary>Not connected (Training mode, or Play pressed in this scene): show the training guide.</summary>
    private void Start()
    {
        StatueSummitAchievement.ResetMatchState();   // clear the hidden buff at the start of every match
        float area = weatherAreaSize > 0f ? weatherAreaSize : Mathf.Max(30f, (pileAreaRadius > 0f ? pileAreaRadius : spawnRadius * 2.5f) * 3f);
        WeatherFx.SetArea(transform.position, area);
        ActivateScenePauseMenu();
        EnsureAudioListener();
        RaiseAirWalls();

        var nm = NetworkManager.Singleton;
        if (nm != null)
        {
            hookedNm = nm;
            nm.OnClientStopped += OnLocalClientStopped;
            nm.OnClientDisconnectCallback += OnSomebodyLeft;
        }
        if (nm == null || !nm.IsListening)
        {
            TrainingGuide.Ensure();
            if (Random.value < weatherOnStartChance) Invoke(nameof(StartWeatherNow), 4f);
        }
    }

    /// <summary>Training: swap the scene's character for the one picked on the selection screen (same height, no outline colour).</summary>
    private void ApplyTrainingCharacter()
    {
        int idx = MatchSessionData.TrainingModel;
        if (offlinePlayer == null || idx < 0) return;
        CharacterLibrary lib = CharacterLibrary.Load();
        if (lib == null || lib.characters == null || idx >= lib.characters.Count || lib.characters[idx] == null || lib.characters[idx].prefab == null) return;
        PlayerControl ctl = offlinePlayer.GetComponent<PlayerControl>();
        Animator oldAnim = ctl != null && ctl.animator != null ? ctl.animator : offlinePlayer.GetComponentInChildren<Animator>();
        if (oldAnim == null || oldAnim.gameObject == offlinePlayer) { Debug.LogWarning("[Training] The player's model is not a child object, cannot swap it."); return; }

        Transform old = oldAnim.transform;
        float height = PlayerControl.TrueModelBounds(old.gameObject, out Bounds ob) ? ob.size.y : 1.1f;
        CharacterLibrary.Entry e = lib.characters[idx];

        GameObject m = Instantiate(e.prefab, old.parent);
        m.name = "Model (" + e.displayName + ")";
        m.SetActive(true);
        m.transform.localPosition = old.localPosition;
        m.transform.localRotation = old.localRotation;
        foreach (Collider c in m.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
        Animator a = m.GetComponentInChildren<Animator>(true);
        if (a != null)
        {
            a.runtimeAnimatorController = e.controller3D != null ? e.controller3D : oldAnim.runtimeAnimatorController;
            a.applyRootMotion = oldAnim.applyRootMotion;
            a.updateMode = oldAnim.updateMode;
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }
        if (PlayerControl.TrueModelBounds(m, out Bounds nb) && nb.size.y > 0.01f)
        {
            m.transform.localScale *= height / nb.size.y;
            if (PlayerControl.TrueModelBounds(m, out nb)) m.transform.position += Vector3.up * (ob.min.y - nb.min.y);
        }
        old.gameObject.SetActive(false);
        Destroy(old.gameObject);
        if (ctl != null && a != null) ctl.SetAnimator(a);
        float newH = PlayerControl.TrueModelBounds(m, out Bounds fb) ? fb.size.y : -1f;
        Debug.Log("[Training] Playing as " + e.displayName + " (old model " + height.ToString("F2") + " m tall, new model " + newH.ToString("F2") + " m, scale " + m.transform.localScale.ToString("F3") + ").");
    }

    /// <summary>Training: the test player's CharacterController is much bigger than the chibi body, so fists could not reach. Make it hug the body.</summary>
    private void FitOfflinePlayerCollider()
    {
        if (offlinePlayer == null) return;
        CharacterController c = offlinePlayer.GetComponent<CharacterController>();
        if (c == null) return;
        Bounds b = new Bounds(); bool any = false;
        foreach (Renderer r in offlinePlayer.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled || r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any || b.size.y < 0.2f) return;
        float s = Mathf.Max(0.0001f, offlinePlayer.transform.lossyScale.y);
        float h = b.size.y / s, r2 = b.size.y * 0.17f / s;
        if (h >= c.height * 0.95f) return;   // already about the body size
        float bottom = c.center.y - c.height * 0.5f;
        c.height = Mathf.Max(h, r2 * 2f + 0.01f);
        c.radius = r2;
        c.center = new Vector3(c.center.x, bottom + c.height * 0.5f, c.center.z);
        c.stepOffset = Mathf.Min(c.stepOffset, c.height * 0.3f);
    }

    /// <summary>
    /// The 3D scene switched off DiceManager, which carried the only active AudioListener, so nothing could be heard
    /// (no BGM, no sound). Turn one on, on the camera that renders the game.
    /// </summary>
    private static void EnsureAudioListener()
    {
        foreach (AudioListener l in FindObjectsByType<AudioListener>())
            if (l.isActiveAndEnabled) return;
        Camera cam = Camera.main != null ? Camera.main : FindAnyObjectByType<Camera>();
        if (cam == null) return;
        AudioListener al = cam.GetComponent<AudioListener>();
        if (al == null) al = cam.gameObject.AddComponent<AudioListener>();
        al.enabled = true;
        Debug.Log("[Brawl] No active AudioListener in this scene - turned one on on '" + cam.name + "' so the BGM / sounds can be heard.");
    }

    private void StartWeatherNow()
    {
        WeatherCycle wc = FindAnyObjectByType<WeatherCycle>();
        if (wc != null && !WeatherFx.IsActive) wc.StartRandomWeather();
    }

    /// <summary>
    /// The scene's own pause menu (PauseMenuScript, same as the board game) lives under GameCanvas, which is switched off in the
    /// 3D scene because it holds the board UI. Move just the pause menu onto its own canvas and switch it on.
    /// </summary>
    private static void ActivateScenePauseMenu()
    {
        PauseMenuScript pm = FindAnyObjectByType<PauseMenuScript>(FindObjectsInactive.Include);
        if (pm == null || pm.gameObject.activeInHierarchy) return;
        Canvas src = pm.GetComponentInParent<Canvas>(true);

        GameObject cgo = new GameObject("PauseMenuCanvas (3D)");
        Canvas c = cgo.AddComponent<Canvas>();
        c.renderMode = RenderMode.ScreenSpaceOverlay;
        c.sortingOrder = src != null ? Mathf.Max(src.sortingOrder, 100) : 100;
        UnityEngine.UI.CanvasScaler cs = cgo.AddComponent<UnityEngine.UI.CanvasScaler>();
        UnityEngine.UI.CanvasScaler scs = src != null ? src.GetComponent<UnityEngine.UI.CanvasScaler>() : null;
        if (scs != null)
        {
            cs.uiScaleMode = scs.uiScaleMode; cs.referenceResolution = scs.referenceResolution;
            cs.screenMatchMode = scs.screenMatchMode; cs.matchWidthOrHeight = scs.matchWidthOrHeight;
        }
        else { cs.uiScaleMode = UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize; cs.referenceResolution = new Vector2(1920, 1080); }
        cgo.AddComponent<UnityEngine.UI.GraphicRaycaster>();

        pm.transform.SetParent(cgo.transform, false);
        pm.gameObject.SetActive(true);

        if (FindAnyObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            GameObject es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
#if ENABLE_INPUT_SYSTEM
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            es.AddComponent<UnityEngine.EventSystems.StandaloneInputModule>();
#endif
        }
    }

    private void Awake()
    {
        Instance = this;
        // before PlayerControl.Start remembers the standing height (crouch), so it keeps the new size
        var nmA = NetworkManager.Singleton;
        if (nmA == null || !nmA.IsListening) { ApplyTrainingCharacter(); FitOfflinePlayerCollider(); }
        pilePositions = new NetworkList<Vector3>();
        pileStock = new NetworkList<int>();
        rematchAccepted = new NetworkList<ulong>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        Instance = this;
        if (offlinePlayer != null) offlinePlayer.SetActive(false);   // network match: the scene's test player is not used
        // sandbags / straw dummies are for Training mode only
        foreach (TrainingDummy d in FindObjectsByType<TrainingDummy>(FindObjectsInactive.Exclude))
            d.gameObject.SetActive(false);
        phase.OnValueChanged += OnPhaseChanged;
        CollectPiles();
        pilePositions.OnListChanged += OnPilesChanged;
        ApplyPilePositions();
        pileStock.OnListChanged += OnStockChanged;
        ApplyPileStock();
        SnowPile.Taken += OnPileTaken;
        if (IsServer)
        {
            waitStart = Time.time;
            if (NetworkManager.SceneManager != null) NetworkManager.SceneManager.OnLoadEventCompleted += OnLoadEventCompleted;
        }
    }

    public override void OnNetworkDespawn()
    {
        BrawlPlayer.HideHud = false;
        phase.OnValueChanged -= OnPhaseChanged;
        pilePositions.OnListChanged -= OnPilesChanged;
        pileStock.OnListChanged -= OnStockChanged;
        SnowPile.Taken -= OnPileTaken;
        if (IsServer && NetworkManager != null && NetworkManager.SceneManager != null)
            NetworkManager.SceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;
        if (Instance == this) Instance = null;
        base.OnNetworkDespawn();
    }

    public override void OnDestroy()
    {
        if (hookedNm != null)
        {
            hookedNm.OnClientStopped -= OnLocalClientStopped;
            hookedNm.OnClientDisconnectCallback -= OnSomebodyLeft;
            hookedNm = null;
        }
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    private void OnPhaseChanged(int a, int b)
    {
        Debug.Log($"[Brawl] phase {(Phase)a} -> {(Phase)b} | server={IsServer} countdownSeconds={countdownSeconds} paused={PauseMenuScript.Paused} hideHud={BrawlPlayer.HideHud}");
        if (b == (int)Phase.Countdown)
            Debug.Log("[Brawl] countdown clip: bank=" + (Sfx.B != null) + " hasClip=" + (Sfx.B != null && Sfx.B.countdown.clips.Length > 0));
        if (b == (int)Phase.Countdown) StartCoroutine(CountdownSound());
        if (b == (int)Phase.Fighting) Sfx.UiLater(Sfx.B?.fightBell, 0.05f);
        if (b == (int)Phase.Fighting) fightStartedAt = Now;
        if (b == (int)Phase.Finished)
        {
            // stop the local player's camera / input so the mouse can press "Back to Map Menu"
            if (BrawlPlayer.Local != null)
            {
                PlayerControl lpc = BrawlPlayer.Local.GetComponent<PlayerControl>();
                if (lpc != null) lpc.enabled = false;
            }
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            StartCoroutine(CelebrateSoon());
        }
    }

    private bool celebrating;

    /// <summary>The countdown file is 4 beeps 1 s apart (3, 2, 1, GO): start it so GO is the moment the fight begins.</summary>
    private System.Collections.IEnumerator CountdownSound()
    {
        yield return null;   // phaseEndTime arrives with the phase
        double left = phaseEndTime.Value - Now;
        Debug.Log($"[Brawl] CountdownSound left={left:F2} delay={(left - 3.0):F2}");
        float delay = (float)(left - 3.0);
        if (delay < -0.5f) yield break;   // joined late
        Sfx.UiLater(Sfx.B?.countdown, Mathf.Max(0f, delay));
    }

    /// <summary>The stage centre on the real ground (same on every computer).</summary>
    private Vector3 CelebrationGround()
    {
        Vector3 c = transform.position;
        float best = float.MaxValue;
        foreach (RaycastHit hit in Physics.RaycastAll(c + Vector3.up * 5f, Vector3.down, 30f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider.GetComponentInParent<BrawlPlayer>() != null) continue;   // not on somebody's head
            if (hit.distance < best) { best = hit.distance; c.y = hit.point.y; }
        }
        return c;
    }

    /// <summary>Same win screen as the board game (WinCelebration): winner in the middle, the others beside, fireworks, Back to Map Menu.</summary>
    private System.Collections.IEnumerator CelebrateSoon()
    {
        yield return null;   // the winner variables arrive in the same update as the phase: read them a frame later
        yield return null;
        WinCelebration wc = WinCelebration.Instance;
        if (wc == null || !wc.isActiveAndEnabled) yield break;   // no celebration in this scene: the simple banner is drawn instead

        BrawlPlayer winner = null;
        List<GameObject> others = new List<GameObject>();
        foreach (BrawlPlayer p in BrawlPlayer.All)
        {
            if (p == null || !p.IsSpawned) continue;
            if (IsWinner(p)) winner = p; else others.Add(p.gameObject);
        }
        if (winner == null) yield break;   // draw: simple banner

        celebrating = true;
        BrawlPlayer.HideHud = true;
        bool tookPart = BrawlPlayer.Local != null;
        bool iWon = tookPart && BrawlPlayer.Local == winner;
        string myName = tookPart ? BrawlPlayer.Local.DisplayName : "";
        foreach (BrawlPlayer p in BrawlPlayer.All)
            if (p != null && p.IsSpawned) wc.SetCardInfo(p.gameObject, p.DisplayName, p.AvatarSprite(), p.DisplayColor);
        // same stage everywhere: centre = this object, camera looks along this object's forward (turn BrawlMatch to choose the view)
        Vector3 view = transform.forward; view.y = 0f;
        if (view.sqrMagnitude < 0.001f) view = Vector3.forward;
        wc.PlayForCharacters(winner.gameObject, others, winner.DisplayName, iWon, tookPart, myName, CelebrationGround(), winner.characterHeight, view.normalized);
        Sfx.UiLater(iWon || !tookPart ? Sfx.B?.victory : (Sfx.B != null && Sfx.B.defeat.clips.Length > 0 ? Sfx.B.defeat : Sfx.B?.victory), 0.4f);
    }

    private void OnLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> done, List<ulong> timedOut)
    {
        if (sceneName == gameObject.scene.name) ServerSpawnPlayers();
    }

    private double Now => NetworkManager != null ? NetworkManager.ServerTime.Time : Time.timeAsDouble;

    // ================================================================
    //  Host
    // ================================================================
    private void Update()
    {
        if (!IsSpawned || !IsServer) return;

        if (!spawnedPlayers)
        {
            if (Time.time - waitStart > waitForPlayersTimeout) ServerSpawnPlayers();
            return;
        }

        ServerRespawnPiles();
        if (CurrentPhase == Phase.Finished && !rematchStarting)
        {
            rematchAsker.Value = ServerRematchAsker;
            rematchNeed.Value = NetworkManager.ConnectedClientsIds.Count;
            if (rematchOpen.Value) ServerCheckRematch();   // somebody left: maybe everyone left has said yes
        }

        switch (CurrentPhase)
        {
            case Phase.Countdown:
                if (Now >= phaseEndTime.Value)
                {
                    phase.Value = (int)Phase.Fighting;
                    if (Random.value < weatherOnStartChance) StartWeatherNow();   // host rolls, everyone gets it
                }
                break;
            case Phase.Fighting:
                if (startedWith.Value < minPlayersForWin) break;   // practice round
                BrawlPlayer last = null; int alive = 0;
                foreach (BrawlPlayer p in BrawlPlayer.All)
                    if (p != null && p.IsSpawned && p.Alive.Value) { alive++; last = p; }
                if (alive <= 1) ServerFinish(alive == 1 ? last : null);
                break;
        }
    }

    private void ServerSpawnPlayers()
    {
        Debug.Log("[Brawl] ServerSpawnPlayers START");
        if (spawnedPlayers) return;
        spawnedPlayers = true;
        if (brawlPlayerPrefab == null) { Debug.LogError("[Brawl] No BrawlPlayer prefab set on " + name + ". Run Bunkapoly > Setup Brawl Mode In This Scene."); return; }

        if (randomizeSnowPiles) ServerRandomizePiles();   // before the players exist, so they are not in the way
        ServerFillPiles();

        List<ulong> ids = new List<ulong>(NetworkManager.ConnectedClientsIds);
        ids.Sort();
        if (ids.Remove(NetworkManager.ServerClientId)) ids.Insert(0, NetworkManager.ServerClientId);   // host first

        int bots = Mathf.Clamp(MatchSessionData.BotCount, 0, Mathf.Max(0, MatchSessionData.MaxBrawlPlayers - ids.Count));   // brawl: up to 5 fighters
        int total = ids.Count + bots;
        List<int> usedColors = new List<int>();

        RoomPlayerState[] rooms = FindObjectsByType<RoomPlayerState>();
        for (int i = 0; i < ids.Count; i++)
        {
            ulong cid = ids[i];
            string n = ""; int model = -1, color = -1;
            foreach (RoomPlayerState r in rooms)
                if (r != null && r.IsSpawned && r.OwnerClientId == cid)
                { n = r.NetworkPlayerName.Value.ToString(); model = r.NetworkModelIndex.Value; color = r.NetworkColorIndex.Value; break; }
            if (string.IsNullOrWhiteSpace(n) || n.Trim() == "Player") n = RoomPlayerState.GetKnownName(cid);
            if (string.IsNullOrWhiteSpace(n) && cid == NetworkManager.LocalClientId) n = MatchSessionData.PlayerName;
            if (string.IsNullOrWhiteSpace(n)) n = "Player " + (i + 1);
            if (CharacterPicks.Server.TryGetValue(cid, out PickEntry pick) && pick.ready) { model = pick.model; color = pick.color; }
            if (rematchRoster != null)
                foreach (RosterEntry e in rematchRoster)
                    if (!e.bot && e.client == cid) { if (!string.IsNullOrWhiteSpace(e.name)) n = e.name; model = e.model; color = e.color; break; }

            SpawnPose(i, total, out Vector3 pos, out Quaternion rot);
            if (color >= 0) usedColors.Add(color);
            GameObject go = Instantiate(brawlPlayerPrefab, pos, rot);
            go.name = "BrawlPlayer " + n;
            BrawlPlayer bp = go.GetComponent<BrawlPlayer>();
            if (bp != null) bp.ServerInit(n, model, color);
            go.GetComponent<NetworkObject>().SpawnWithOwnership(cid, true);
        }
        CharacterPicks.Server.Clear();   // used up

        // bots: random character, a colour nobody uses, owned (and driven) by the host
        int libCount = Mathf.Max(1, CharacterLibrary.Count);
        List<RosterEntry> oldBots = new List<RosterEntry>();
        if (rematchRoster != null) foreach (RosterEntry e in rematchRoster) if (e.bot) oldBots.Add(e);
        for (int b = 0; b < bots; b++)
        {
            int color = -1;
            string botName = "Bot " + (b + 1);
            int botModel = Random.Range(0, libCount);
            if (b < oldBots.Count && (oldBots[b].color < 0 || !usedColors.Contains(oldBots[b].color)))
            { color = oldBots[b].color; botModel = oldBots[b].model; botName = oldBots[b].name; }   // rematch: same bot again
            if (color < 0)
                for (int c = 0; c < CharacterLibrary.PaletteLength; c++) if (!usedColors.Contains(c)) { color = c; break; }
            if (color >= 0) usedColors.Add(color);
            SpawnPose(ids.Count + b, total, out Vector3 pos, out Quaternion rot);
            GameObject go = Instantiate(brawlPlayerPrefab, pos, rot);
            go.name = "BrawlPlayer " + botName;
            BrawlPlayer bp = go.GetComponent<BrawlPlayer>();
            if (bp != null) bp.ServerInit(botName, botModel, color, true);
            go.GetComponent<NetworkObject>().Spawn(true);
        }
        Debug.Log("[Brawl] ServerSpawnPlayers DONE");
        rematchRoster = null;   // used up
        startedWith.Value = total;
        StartCoroutine(ServerStartCountdownWhenSettled());
        Debug.Log("[Brawl] Spawned " + ids.Count + " players + " + bots + " bots, countdown started.");
    }

    private System.Collections.IEnumerator ServerStartCountdownWhenSettled()
    {
        float start = Time.unscaledTime;
        int smooth = 0;
        while (true)
        {
            yield return null;
            smooth = Time.unscaledDeltaTime < 0.06f ? smooth + 1 : 0; 
            float el = Time.unscaledTime - start;  
            if ((el >= countdownSettleSeconds && smooth >= 8) || el > 6f) break;   
        }
        phaseEndTime.Value = Now + countdownSeconds + 0.5f;
        phase.Value = (int)Phase.Countdown;
    }

    private void SpawnPose(int i, int count, out Vector3 pos, out Quaternion rot)
    {
        // the scene has 4 spawn points: with more fighters than points, everybody goes on an even circle instead
        bool enoughPoints = spawnPoints != null && count <= spawnPoints.Length;
        if (enoughPoints && i < spawnPoints.Length && spawnPoints[i] != null)
        {
            pos = spawnPoints[i].position; rot = spawnPoints[i].rotation;
            return;
        }
        float a = (count > 0 ? i / (float)count : 0f) * Mathf.PI * 2f;
        Vector3 c = transform.position;
        float radius = spawnRadius;
        if (spawnPoints != null)
        {
            // same distance from the centre as the hand-placed points
            float sum = 0f; int n = 0;
            foreach (Transform sp in spawnPoints) if (sp != null) { Vector3 d = sp.position - c; d.y = 0f; sum += d.magnitude; n++; }
            if (n > 0 && sum > 0.1f) radius = sum / n;
        }
        pos = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * radius;
        if (Physics.Raycast(pos + Vector3.up * 5f, Vector3.down, out RaycastHit hit, 30f, ~0, QueryTriggerInteraction.Ignore)) pos.y = hit.point.y;
        Vector3 toCentre = c - pos; toCentre.y = 0f;
        rot = toCentre.sqrMagnitude > 0.001f ? Quaternion.LookRotation(toCentre) : Quaternion.identity;
    }

    // ================================================================
    //  Snow piles
    // ================================================================
    /// <summary>All snow piles in the scene, in the same order on every computer (by their saved position).</summary>
    private void CollectPiles()
    {
        piles.Clear();
        piles.AddRange(FindObjectsByType<SnowPile>(FindObjectsInactive.Include));
        piles.Sort((a, b) =>
        {
            Vector3 pa = a.transform.position, pb = b.transform.position;
            int c = pa.x.CompareTo(pb.x);
            return c != 0 ? c : pa.z.CompareTo(pb.z);
        });
    }

    private void OnPilesChanged(NetworkListEvent<Vector3> e) { ApplyPilePositions(); }

    private void ApplyPilePositions()
    {
        if (pilePositions == null) return;
        for (int i = 0; i < piles.Count && i < pilePositions.Count; i++)
            if (piles[i] != null) piles[i].transform.position = pilePositions[i];
    }

    private void ServerRandomizePiles()
    {
        if (piles.Count == 0) CollectPiles();
        if (piles.Count == 0) return;

        Vector3 c = transform.position;
        float area = pileAreaRadius > 0f ? pileAreaRadius : spawnRadius * 2.5f;
        List<Vector3> starts = new List<Vector3>();
        for (int i = 0; i < 4; i++) { SpawnPose(i, 4, out Vector3 p, out _); starts.Add(p); }
        for (int i = 0; i < MatchSessionData.MaxBrawlPlayers; i++) { SpawnPose(i, MatchSessionData.MaxBrawlPlayers, out Vector3 p, out _); starts.Add(p); }   // 5-player starts too

        List<Vector3> chosen = new List<Vector3>();
        System.Random rng = new System.Random(System.Environment.TickCount);
        foreach (SnowPile pile in piles)
        {
            Vector3 pick = pile.transform.position;   // fallback: stay where it is
            float minGap = minDistanceBetweenPiles;
            for (int attempt = 0; attempt < 80; attempt++)
            {
                if (attempt == 50) minGap *= 0.5f;   // crowded map: accept closer piles
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float r = Mathf.Sqrt((float)rng.NextDouble()) * area;
                Vector3 p = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r;
                if (!FindFreeGround(p, c.y, pile.radius, out Vector3 g)) continue;
                bool ok = true;
                foreach (Vector3 q in chosen) if (Flat(q, g) < minGap) { ok = false; break; }
                if (ok) foreach (Vector3 s in starts) if (Flat(s, g) < minDistanceFromSpawns) { ok = false; break; }
                if (!ok) continue;
                pick = g;
                break;
            }
            chosen.Add(pick);
        }

        pilePositions.Clear();
        foreach (Vector3 p in chosen) pilePositions.Add(p);
        ApplyPilePositions();
    }

    // ================================================================
    //  Weather + time of day (WeatherCycle calls these on the host)
    // ================================================================
    public void ServerBroadcastWeather(int kind, float seconds, float intensity, float darkness)
    {
        if (!IsServer || !IsSpawned) return;
        WeatherRpc(kind, seconds, intensity, darkness);
    }

    [Rpc(SendTo.Everyone)]
    private void WeatherRpc(int kind, float seconds, float intensity, float darkness)
    {
        CardVfxManager cvm = FindAnyObjectByType<CardVfxManager>(FindObjectsInactive.Include);
        WeatherFx.Play((WeatherKind)kind, seconds, intensity, darkness, true, cvm != null ? cvm.thunderClip : null);
    }

    public void ServerSyncDay(Quaternion sunRotation)
    {
        if (!IsServer || !IsSpawned) return;
        DaySyncRpc(sunRotation);
    }

    [Rpc(SendTo.NotServer)]
    private void DaySyncRpc(Quaternion sunRotation)
    {
        DayNightCycle dn = FindAnyObjectByType<DayNightCycle>();
        if (dn != null) dn.SyncTo(sunRotation);   // glide to the host's time (a jump made the light flash)
    }

    private static float Flat(Vector3 a, Vector3 b) { a.y = 0f; b.y = 0f; return Vector3.Distance(a, b); }

    // ---------------- snowballs left in each pile ----------------
    private void OnStockChanged(NetworkListEvent<int> e) { ApplyPileStock(); }

    private void ApplyPileStock()
    {
        if (pileStock == null) return;
        for (int i = 0; i < piles.Count; i++)
            if (piles[i] != null) piles[i].SetStock(i < pileStock.Count ? pileStock[i] : -1);
    }

    /// <summary>Every pile full at the start of the round.</summary>
    private void ServerFillPiles()
    {
        if (piles.Count == 0) CollectPiles();
        if (pilePositions.Count < piles.Count)
        {
            pilePositions.Clear();
            foreach (SnowPile p in piles) pilePositions.Add(p.transform.position);
        }
        pileStock.Clear();
        foreach (SnowPile p in piles) pileStock.Add(Mathf.Max(1, snowPerPile));
        pileRespawnAt = new float[piles.Count];
        ApplyPileStock();
    }

    private void OnPileTaken(SnowPile pile)
    {
        if (!IsSpawned) return;
        int i = piles.IndexOf(pile);
        if (i >= 0) TakeSnowRpc(i);
    }

    /// <summary>A player made a snowball at pile i (the host keeps the real count).</summary>
    [Rpc(SendTo.Server)]
    private void TakeSnowRpc(int i)
    {
        if (i < 0 || i >= pileStock.Count || pileStock[i] <= 0) return;
        pileStock[i] = pileStock[i] - 1;
        if (pileStock[i] == 0 && i < pileRespawnAt.Length)
            pileRespawnAt[i] = Time.time + Random.Range(Mathf.Min(pileRespawnMin, pileRespawnMax), Mathf.Max(pileRespawnMin, pileRespawnMax));
    }

    /// <summary>Empty piles come back after their wait (somewhere new if Respawn At New Spot).</summary>
    private void ServerRespawnPiles()
    {
        for (int i = 0; i < pileRespawnAt.Length && i < pileStock.Count; i++)
        {
            if (pileStock[i] != 0 || pileRespawnAt[i] <= 0f || Time.time < pileRespawnAt[i]) continue;
            pileRespawnAt[i] = 0f;
            if (respawnAtNewSpot && i < pilePositions.Count && i < piles.Count && PickPileSpot(piles[i], i, out Vector3 spot))
                pilePositions[i] = spot;
            pileStock[i] = Mathf.Max(1, snowPerPile);
        }
    }

    /// <summary>A free random spot for one pile: away from the other piles and from the players.</summary>
    private bool PickPileSpot(SnowPile pile, int self, out Vector3 spot)
    {
        spot = pile.transform.position;
        Vector3 c = transform.position;
        float area = pileAreaRadius > 0f ? pileAreaRadius : spawnRadius * 2.5f;
        for (int attempt = 0; attempt < 60; attempt++)
        {
            float a = Random.value * Mathf.PI * 2f;
            float r = Mathf.Sqrt(Random.value) * area;
            Vector3 p = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r;
            if (!FindFreeGround(p, c.y, pile.radius, out Vector3 g)) continue;
            bool ok = true;
            for (int k = 0; k < pilePositions.Count && ok; k++) if (k != self && Flat(pilePositions[k], g) < minDistanceBetweenPiles * (attempt < 40 ? 1f : 0.5f)) ok = false;
            foreach (BrawlPlayer bp in BrawlPlayer.All) if (ok && bp != null && bp.IsSpawned && Flat(bp.transform.position, g) < 2f) ok = false;
            if (!ok) continue;
            spot = g;
            return true;
        }
        return false;
    }

    /// <summary>Open, flat ground at this spot: not on a roof / wall top, not inside a tree trunk, lantern or building.</summary>
    private bool FindFreeGround(Vector3 p, float groundY, float pileRadius, out Vector3 ground)
    {
        ground = p;
        if (!Physics.Raycast(p + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore)) return false;
        if (hit.normal.y < 0.85f) return false;                                  // slope / side of something
        if (Mathf.Abs(hit.point.y - groundY) > maxHeightDifference) return false;   // roof, steps, hole
        ground = hit.point;

        // nothing standing there (trunk colliders, lanterns, buildings ...)
        float r = Mathf.Max(0.3f, pileRadius * 0.4f);
        Vector3 bottom = ground + Vector3.up * (r + 0.05f);
        Vector3 top = ground + Vector3.up * 1.6f;
        foreach (Collider col in Physics.OverlapCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore))
        {
            if (col == hit.collider) continue;
            if (offlinePlayer != null && col.transform.IsChildOf(offlinePlayer.transform)) continue;
            return false;
        }
        return true;
    }

    /// <summary>Called by BrawlPlayer on the host when somebody's Health reaches 0.</summary>
    public void ServerOnKnockedOut(BrawlPlayer who, BrawlPlayer by)
    {
        if (!IsServer) return;
        KnockOutRpc(new FixedString64Bytes(who != null ? who.DisplayName : "?"), new FixedString64Bytes(by != null ? by.DisplayName : ""));
    }

    private void ServerFinish(BrawlPlayer winner)
    {
        winnerName.Value = new FixedString64Bytes(winner != null ? winner.DisplayName : "");
        winnerClient.Value = winner != null ? winner.OwnerClientId : ulong.MaxValue;
        winnerObject.Value = winner != null ? winner.NetworkObjectId : ulong.MaxValue;
        phase.Value = (int)Phase.Finished;
        Debug.Log("[Brawl] Round over. Winner: " + (winner != null ? winner.DisplayName : "nobody (draw)"));
    }

    // ================================================================
    //  Leaving
    // ================================================================
    private NetworkManager hookedNm;

    /// <summary>
    /// Invisible walls along the TABLE EDGE (the object named Table Object Name), from the table up to Air Wall Height,
    /// so nobody can walk or jump off the table - not even from the top of a pagoda.
    /// The old AirWall objects in the scene are left as they are (switched off).
    /// </summary>
    private void RaiseAirWalls()
    {
        hasArena = false;
        if (!FindTableBounds(out Bounds t))
        {
            Debug.LogWarning("[Brawl] No table found (object named '" + tableObjectName + "'): no edge walls. Set Table Object on BrawlMatch.");
            return;
        }
        float bottom = t.min.y;
        float top = Mathf.Max(t.max.y, transform.position.y) + Mathf.Max(1f, airWallHeight);
        float th = Mathf.Max(0.1f, edgeWallThickness);
        float h = top - bottom, cy = (bottom + top) * 0.5f;
        GameObject parent = new GameObject("TableEdgeWalls");
        MakeEdgeWall(parent.transform, "Left",  new Vector3(t.min.x - th * 0.5f, cy, t.center.z), new Vector3(th, h, t.size.z + th * 2f));
        MakeEdgeWall(parent.transform, "Right", new Vector3(t.max.x + th * 0.5f, cy, t.center.z), new Vector3(th, h, t.size.z + th * 2f));
        MakeEdgeWall(parent.transform, "Back",  new Vector3(t.center.x, cy, t.min.z - th * 0.5f), new Vector3(t.size.x + th * 2f, h, th));
        MakeEdgeWall(parent.transform, "Front", new Vector3(t.center.x, cy, t.max.z + th * 0.5f), new Vector3(t.size.x + th * 2f, h, th));
        Physics.SyncTransforms();

        // hard limit = the table top
        arenaMinX = t.min.x; arenaMaxX = t.max.x; arenaMinZ = t.min.z; arenaMaxZ = t.max.z;
        hasArena = arenaMaxX > arenaMinX && arenaMaxZ > arenaMinZ;
        Debug.Log("[Brawl] Table edge walls up to " + top.ToString("F0") + " m.  Arena X " + arenaMinX.ToString("F2") + " .. " + arenaMaxX.ToString("F2")
                  + ",  Z " + arenaMinZ.ToString("F2") + " .. " + arenaMaxZ.ToString("F2"));
    }

    private static void MakeEdgeWall(Transform parent, string n, Vector3 centre, Vector3 size)
    {
        GameObject g = new GameObject("TableEdgeWall_" + n);
        g.transform.SetParent(parent, false);
        g.transform.position = centre;
        g.AddComponent<BoxCollider>().size = size;
    }

    /// <summary>World box of the table (Table Object if set, else the object named Table Object Name).</summary>
    private bool FindTableBounds(out Bounds b)
    {
        b = new Bounds();
        GameObject tg = tableObject != null ? tableObject : GameObject.Find(tableObjectName);
        if (tg == null) return false;
        bool any = false;
        foreach (Renderer r in tg.GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        if (!any)
            foreach (Collider c in tg.GetComponentsInChildren<Collider>())
            {
                if (!any) { b = c.bounds; any = true; } else b.Encapsulate(c.bounds);
            }
        return any && b.size.x > 1f && b.size.z > 1f;
    }

    // ---- hard limit: the inside of the 4 air walls ----
    private bool hasArena;
    private float arenaMinX, arenaMaxX, arenaMinZ, arenaMaxZ;
    private PlayerControl[] arenaPlayers = new PlayerControl[0];
    private float arenaRefresh;

    /// <summary>Every character this computer moves (me, the training player, the host's bots) stays inside the walls.</summary>
    private void LateUpdate()
    {
        if (!hardArenaLimit || !hasArena) return;
        if (Time.time >= arenaRefresh) { arenaRefresh = Time.time + 1f; arenaPlayers = FindObjectsByType<PlayerControl>(); }
        foreach (PlayerControl p in arenaPlayers)
        {
            if (p == null || !p.isActiveAndEnabled) continue;   // other players' copies are moved by their owner
            CharacterController body = p.GetComponent<CharacterController>();
            float r = body != null ? body.radius * Mathf.Max(p.transform.lossyScale.x, p.transform.lossyScale.z) : 0.2f;
            Vector3 pos = p.transform.position;
            float x = Mathf.Clamp(pos.x, arenaMinX + r, Mathf.Max(arenaMinX + r, arenaMaxX - r));
            float z = Mathf.Clamp(pos.z, arenaMinZ + r, Mathf.Max(arenaMinZ + r, arenaMaxZ - r));
            if (Mathf.Approximately(x, pos.x) && Mathf.Approximately(z, pos.z)) continue;
            bool was = body != null && body.enabled;
            if (body != null) body.enabled = false;
            p.transform.position = new Vector3(x, pos.y, z);
            if (body != null) body.enabled = was;
        }
    }

    /// <summary>A client whose connection ended without pressing Leave (the host quit): back to the menu with a message instead of a frozen screen.</summary>
    private void OnLocalClientStopped(bool wasHost)
    {
        if (wasHost || NetworkGameState.LeavingNow || rematchStarting) return;
        if (this == null || !gameObject.scene.isLoaded) return;
        NetworkGameState.PendingMenuMessage = "The host left, so the brawl ended.";
        NetworkGameState.LeaveMatchToMenu(Application.CanStreamedLevelBeLoaded(menuScene) ? menuScene : "MapSelection");
    }

    /// <summary>Host: somebody left the match. Their fighter disappears; everybody else plays on.</summary>
    private void OnSomebodyLeft(ulong clientId)
    {
        if (!IsSpawned || !IsServer || clientId == NetworkManager.ServerClientId) return;
        string n = RoomPlayerState.GetKnownName(clientId);
        if (string.IsNullOrWhiteSpace(n)) n = "A player";
        KnockOutRpc(new FixedString64Bytes(n + " left the match"), new FixedString64Bytes(""));
    }

    private static System.Action pendingHostLeave;
    private static float hostLeaveAskedAt;

    /// <summary>Pause menu "Return to main menu": the brawl host would close the room for everyone still fighting,
    /// so show a Stay / Leave dialog first. Returns true when the dialog is shown (the caller waits).</summary>
    public static bool AskHostBeforeLeaving(System.Action leave)
    {
        BrawlMatchManager m = Instance;
        if (m == null || !m.IsSpawned || !m.IsServer || m.NetworkManager == null) return false;
        if (m.CurrentPhase == Phase.Finished) return false;
        if (m.NetworkManager.ConnectedClientsIds.Count <= 1) return false;   // nobody else is here
        if (pendingHostLeave != null && Time.unscaledTime - hostLeaveAskedAt < 0.3f) return true;
        pendingHostLeave = leave;
        hostLeaveAskedAt = Time.unscaledTime;
        return true;
    }

    private void DrawHostLeaveGui(float w, float h)
    {
        if (pendingHostLeave == null) return;
        float k = h / 1080f;
        DrawRematchGui(-1f, h);   // makes the styles
        rmTitle.fontSize = Mathf.RoundToInt(32 * k); rmText.fontSize = Mathf.RoundToInt(24 * k); rmButton.fontSize = Mathf.RoundToInt(30 * k);
        GUI.depth = -1000;
        Rect box = new Rect(w * 0.5f - 340 * k, h * 0.36f, 680 * k, 250 * k);
        GUI.Box(box, GUIContent.none, rmPanel);
        Shadow(new Rect(box.x + 10 * k, box.y + 12 * k, box.width - 20 * k, 50 * k), "You are the host", rmTitle, new Color(1f, 0.88f, 0.4f));
        Shadow(new Rect(box.x + 10 * k, box.y + 66 * k, box.width - 20 * k, 60 * k), "If you leave now the brawl ends for everybody.", rmText, Color.white);
        if (GUI.Button(new Rect(box.x + 30 * k, box.y + 150 * k, 290 * k, 76 * k), "Stay and watch", rmButton)) pendingHostLeave = null;
        if (GUI.Button(new Rect(box.xMax - 320 * k, box.y + 150 * k, 290 * k, 76 * k), "Leave anyway", rmButton))
        {
            System.Action go = pendingHostLeave; pendingHostLeave = null;
            go?.Invoke();
        }
    }

    // ================================================================
    //  Rematch
    // ================================================================
    /// <summary>The client allowed to ask for a rematch: the winner, or the host when a bot won / draw / the winner left.</summary>
    private ulong ServerRematchAsker
    {
        get
        {
            if (NetworkManager == null) return ulong.MaxValue;
            BrawlPlayer wp = WinnerPlayer;
            if (wp != null && !wp.IsBot && IsConnected(wp.OwnerClientId)) return wp.OwnerClientId;
            return NetworkManager.ServerClientId;
        }
    }

    private bool IsConnected(ulong id)
    {
        foreach (ulong c in NetworkManager.ConnectedClientsIds) if (c == id) return true;
        return false;
    }

    private bool LocalCanAskRematch => NetworkManager != null && NetworkManager.LocalClientId == rematchAsker.Value;

    private bool LocalAccepted
    {
        get
        {
            if (NetworkManager == null) return false;
            foreach (ulong id in rematchAccepted) if (id == NetworkManager.LocalClientId) return true;
            return false;
        }
    }

    [Rpc(SendTo.Server)]
    private void RequestRematchRpc(RpcParams rpcParams = default)
    {
        ulong from = rpcParams.Receive.SenderClientId;
        if (CurrentPhase != Phase.Finished || rematchOpen.Value || rematchStarting) return;
        if (from != ServerRematchAsker) return;
        rematchAccepted.Clear();
        rematchAccepted.Add(from);
        rematchFrom.Value = new FixedString64Bytes(NameOfClient(from));
        rematchOpen.Value = true;
        Debug.Log("[Brawl] " + NameOfClient(from) + " asked for a rematch.");
        ServerCheckRematch();   // alone with bots: starts at once
    }

    [Rpc(SendTo.Server)]
    private void AnswerRematchRpc(bool yes, RpcParams rpcParams = default)
    {
        ulong from = rpcParams.Receive.SenderClientId;
        if (!rematchOpen.Value || rematchStarting) return;
        if (!yes)
        {
            rematchOpen.Value = false;
            rematchAccepted.Clear();
            RematchDeclinedRpc(new FixedString64Bytes(NameOfClient(from)));
            return;
        }
        if (!rematchAccepted.Contains(from)) rematchAccepted.Add(from);
        ServerCheckRematch();
    }

    [Rpc(SendTo.Everyone)]
    private void RematchDeclinedRpc(FixedString64Bytes who)
    {
        iAnswered = false;
        rematchNotice = who.ToString() + " declined the rematch.";
        rematchNoticeUntil = Time.unscaledTime + 4f;
    }

    /// <summary>Host: everybody still connected said yes -> play again.</summary>
    private void ServerCheckRematch()
    {
        if (!rematchOpen.Value || rematchStarting) return;
        rematchNeed.Value = NetworkManager.ConnectedClientsIds.Count;
        foreach (ulong id in NetworkManager.ConnectedClientsIds)
            if (!rematchAccepted.Contains(id)) return;
        ServerStartRematch();
    }

    private void ServerStartRematch()
    {
        rematchStarting = true;
        rematchRoster = new List<RosterEntry>();
        foreach (BrawlPlayer p in BrawlPlayer.All)
        {
            if (p == null || !p.IsSpawned) continue;
            rematchRoster.Add(new RosterEntry { client = p.OwnerClientId, bot = p.IsBot, name = p.DisplayName, model = p.ModelIndex.Value, color = p.ColorIndex.Value });
        }
        Debug.Log("[Brawl] Everybody accepted: rematch!");
        Time.timeScale = 1f;
        string sceneName = gameObject.scene.name;
        if (NetworkManager.SceneManager != null) NetworkManager.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
        else { rematchStarting = false; Debug.LogError("[Brawl] Rematch needs Enable Scene Management on the NetworkManager."); }
    }

    private string NameOfClient(ulong id)
    {
        foreach (BrawlPlayer p in BrawlPlayer.All)
            if (p != null && p.IsSpawned && !p.IsBot && p.OwnerClientId == id) return p.DisplayName;
        string n = RoomPlayerState.GetKnownName(id);
        return string.IsNullOrWhiteSpace(n) ? "Player" : n;
    }

    private static GUIStyle rmTitle, rmButton, rmText, rmPanel;

    // Same look as WinCelebration's "Back to Map Menu" button: dark navy, gold bold text.
    private static readonly Color BtnNavy = new Color(0.12f, 0.14f, 0.22f, 0.92f);
    private static readonly Color BtnGold = new Color(1f, 0.88f, 0.4f, 1f);

    private static Texture2D RoundTex(Color c, Color edge)
    {
        const int n = 32, r = 9;
        var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = Mathf.Max(0f, Mathf.Max(r - x - 0.5f, x + 0.5f - (n - r))), dy = Mathf.Max(0f, Mathf.Max(r - y - 0.5f, y + 0.5f - (n - r)));
                float d = Mathf.Sqrt(dx * dx + dy * dy);            // distance outside the inner square
                float a = Mathf.Clamp01(r - d + 0.5f);              // soft rounded corner
                bool rim = d > r - 2.2f || x < 2 || y < 2 || x > n - 3 || y > n - 3;
                Color col = rim && edge.a > 0f ? edge : c;
                t.SetPixel(x, y, new Color(col.r, col.g, col.b, col.a * a));
            }
        t.Apply();
        return t;
    }

    private static void MakeRematchStyles()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        rmTitle = new GUIStyle(GUI.skin.label) { font = f, fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
        rmText = new GUIStyle(GUI.skin.label) { font = f, fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        rmButton = new GUIStyle(GUI.skin.button) { font = f, fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, border = new RectOffset(10, 10, 10, 10) };
        rmButton.normal.background = RoundTex(BtnNavy, Color.clear);
        rmButton.hover.background = RoundTex(new Color(0.2f, 0.23f, 0.36f, 0.95f), new Color(1f, 0.85f, 0.4f, 0.9f));
        rmButton.active.background = RoundTex(new Color(0.8f, 0.65f, 0.2f, 1f), Color.clear);
        rmButton.focused.background = rmButton.normal.background;
        rmButton.normal.textColor = rmButton.focused.textColor = BtnGold;
        rmButton.hover.textColor = new Color(1f, 0.95f, 0.7f, 1f);
        rmButton.active.textColor = new Color(0.12f, 0.14f, 0.22f, 1f);
        rmPanel = new GUIStyle(GUI.skin.box) { border = new RectOffset(10, 10, 10, 10) };
        rmPanel.normal.background = RoundTex(new Color(0.08f, 0.09f, 0.15f, 0.94f), new Color(1f, 0.85f, 0.4f, 0.55f));
    }

    private void DrawRematchGui(float w, float h)
    {
        // (re)make the styles; textures can be gone after leaving play mode without a domain reload
        if (rmTitle == null || rmButton == null || rmButton.normal.background == null || rmPanel == null || rmPanel.normal.background == null)
            MakeRematchStyles();
        if (w < 0f) return;   // only making the styles
        float k = h / 1080f;   // same scale as the Back to Map Menu button (1920x1080 reference)
        rmTitle.fontSize = Mathf.RoundToInt(32 * k); rmText.fontSize = Mathf.RoundToInt(24 * k); rmButton.fontSize = Mathf.RoundToInt(30 * k);
        if (NetworkManager == null) return;
        int need = rematchNeed.Value;
        int got = rematchAccepted.Count;

        if (!rematchOpen.Value)
        {
            popupSounded = false;
            if (rematchStarting) return;
            // the winner (or host) gets a Rematch button just above Back to Map Menu
            if (LocalCanAskRematch)
            {
                Rect r = new Rect(w * 0.5f - 190 * k, h - (50 + 76 + 16 + 76) * k, 380 * k, 76 * k);   // same size, just above Back to Map Menu
                if (GUI.Button(r, "Rematch", rmButton)) { iAnswered = true; RequestRematchRpc(); }
            }
        }
        else
        {
            string from = rematchFrom.Value.ToString();
            if (!LocalAccepted && !iAnswered)
            {
                if (!popupSounded) { popupSounded = true; Sfx.Ui(Sfx.B?.rematchPopup); }
                // pop-up for everybody else
                Rect box = new Rect(w * 0.5f - 320 * k, h * 0.38f, 640 * k, 236 * k);
                GUI.Box(box, GUIContent.none, rmPanel);
                Shadow(new Rect(box.x + 10 * k, box.y + 14 * k, box.width - 20 * k, 80 * k), from + " wants a rematch!", rmTitle, new Color(1f, 0.88f, 0.4f));
                Shadow(new Rect(box.x, box.y + 88 * k, box.width, 30 * k), "Ready: " + got + " / " + need, rmText, Color.white);
                if (GUI.Button(new Rect(box.x + 30 * k, box.y + 140 * k, 270 * k, 76 * k), "Accept", rmButton)) { iAnswered = true; AnswerRematchRpc(true); }
                if (GUI.Button(new Rect(box.xMax - 300 * k, box.y + 140 * k, 270 * k, 76 * k), "Decline", rmButton)) { iAnswered = true; AnswerRematchRpc(false); }
            }
            else
            {
                Shadow(new Rect(0, h - (50 + 76 + 18 + 50) * k, w, 40 * k), "Rematch: waiting for players  " + got + " / " + need, rmText, new Color(1f, 0.88f, 0.4f));
            }
        }
        if (Time.unscaledTime < rematchNoticeUntil)
            Shadow(new Rect(0, h * 0.34f, w, 50 * k), rematchNotice, rmTitle, new Color(1f, 0.5f, 0.45f));
    }

    // ================================================================
    //  Everyone: kill feed + HUD
    // ================================================================
    private readonly List<(string text, float until)> feed = new List<(string, float)>();

    [Rpc(SendTo.Everyone)]
    private void KnockOutRpc(FixedString64Bytes who, FixedString64Bytes by)
    {
        string b = by.ToString();
        if (!who.ToString().EndsWith(" left the match")) Sfx.Ui(Sfx.B?.knockOut);
        feed.Add(((string.IsNullOrEmpty(b) ? "" : b + "  KO  ") + who.ToString(), Time.time + 5f));
        if (feed.Count > 4) feed.RemoveAt(0);
    }

    public void BroadcastHitFx(Vector3 point, Vector3 dir)
    {
        if (!IsSpawned) return;
        HitFxRpc(point, dir);
    }

    [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Everyone)]
    private void HitFxRpc(Vector3 point, Vector3 dir)
    {
        if (MoneyFx.Instance != null) MoneyFx.Instance.HitBlood(point, dir);
    }

    private static GUIStyle huge, mid, small;
    private void OnGUI()
    {
        if (!IsSpawned) return;
        if (huge == null)
        {
            huge = new GUIStyle(GUI.skin.label) { fontSize = 96, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            mid = new GUIStyle(GUI.skin.label) { fontSize = 30, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            small = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
        }
        float w = Screen.width, h = Screen.height;
        DrawHostLeaveGui(w, h);
        if (PauseMenuScript.Paused) return;   // paused: no players left / countdown / kill feed (the host's leave question above stays)

        int alive = 0;
        foreach (BrawlPlayer p in BrawlPlayer.All) if (p != null && p.IsSpawned && p.Alive.Value) alive++;

        switch (CurrentPhase)
        {
            case Phase.Waiting:
                Shadow(new Rect(0, h * 0.15f, w, 50), "Waiting for players...", mid, Color.white);
                break;
            case Phase.Countdown:
                int n = Mathf.Clamp(Mathf.CeilToInt((float)(phaseEndTime.Value - Now)), 1, Mathf.CeilToInt(countdownSeconds));
                Shadow(new Rect(0, h * 0.3f, w, 140), n.ToString(), huge, new Color(1f, 0.9f, 0.4f));
                Shadow(new Rect(0, h * 0.3f + 130, w, 50), "Last one standing wins!", mid, Color.white);
                break;
            case Phase.Fighting:
                if (fightStartedAt >= 0 && Now - fightStartedAt < 1.0)
                    Shadow(new Rect(0, h * 0.3f, w, 140), "FIGHT!", huge, new Color(1f, 0.45f, 0.3f));
                string top = startedWith.Value >= minPlayersForWin ? "Players left: " + alive + " / " + startedWith.Value : "Practice - needs " + minPlayersForWin + "+ players to win";
                Shadow(new Rect(0, 20, w, 44), top, mid, Color.white);
                break;
            case Phase.Finished:
                DrawRematchGui(w, h);
                if (celebrating) break;   // WinCelebration draws everything
                bool me = BrawlPlayer.Local != null && IsWinner(BrawlPlayer.Local);
                string wn = winnerName.Value.ToString();
                string banner = string.IsNullOrEmpty(wn) ? "DRAW!" : (me ? "YOU WIN!" : wn + " WINS!");
                Shadow(new Rect(0, h * 0.28f, w, 140), banner, huge, me ? new Color(1f, 0.85f, 0.2f) : Color.white);
                float kb = h / 1080f;
                if (GUI.Button(new Rect(w * 0.5f - 190 * kb, h - (50 + 76) * kb, 380 * kb, 76 * kb), "Back to Map Menu", rmButton))
                {
                    string menu = Application.CanStreamedLevelBeLoaded(menuScene) ? menuScene : "MapSelection";
                    NetworkGameState.LeaveMatchToMenu(menu);
                }
                break;
        }

        // kill feed (top right)
        float y = 70;
        for (int i = feed.Count - 1; i >= 0; i--)
        {
            if (Time.time > feed[i].until) { feed.RemoveAt(i); continue; }
            Shadow(new Rect(w - 520, y, 500, 28), feed[i].text, small, new Color(1f, 0.85f, 0.7f));
            y += 30;
        }
    }

    private static void Shadow(Rect r, string text, GUIStyle st, Color c)
    {
        Color old = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.75f); GUI.Label(new Rect(r.x + 3, r.y + 3, r.width, r.height), text, st);
        GUI.color = c; GUI.Label(r, text, st);
        GUI.color = old;
    }
}