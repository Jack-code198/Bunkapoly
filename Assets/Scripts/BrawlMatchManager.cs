using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Runs one multiplayer brawl round (共斗模式) in the 3D scene: last player standing wins.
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
    private NetworkList<Vector3> pilePositions;
    private NetworkList<int> pileStock;
    private float[] pileRespawnAt = new float[0];
    private readonly List<SnowPile> piles = new List<SnowPile>();

    public Phase CurrentPhase => (Phase)phase.Value;
    private bool spawnedPlayers;
    private float waitStart;
    private double fightStartedAt = -1;

    [Header("Weather")]
    [Tooltip("Chance that a rain / thunderstorm / snow starts as soon as the round begins (the normal weather cycle carries on after).")]
    [Range(0f, 1f)] public float weatherOnStartChance = 0.75f;
    [Tooltip("Width of the area where it rains / snows (metres). 0 = from the snow pile area.")]
    public float weatherAreaSize = 0f;

    /// <summary>Not connected (Training mode, or Play pressed in this scene): show the training guide.</summary>
    private void Start()
    {
        float area = weatherAreaSize > 0f ? weatherAreaSize : Mathf.Max(30f, (pileAreaRadius > 0f ? pileAreaRadius : spawnRadius * 2.5f) * 3f);
        WeatherFx.SetArea(transform.position, area);
        ActivateScenePauseMenu();
        EnsureAudioListener();

        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening)
        {
            TrainingGuide.Ensure();
            if (Random.value < weatherOnStartChance) Invoke(nameof(StartWeatherNow), 4f);
        }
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
        foreach (AudioListener l in FindObjectsByType<AudioListener>(FindObjectsSortMode.None))
            if (l.isActiveAndEnabled) return;
        Camera cam = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        if (cam == null) return;
        AudioListener al = cam.GetComponent<AudioListener>();
        if (al == null) al = cam.gameObject.AddComponent<AudioListener>();
        al.enabled = true;
        Debug.Log("[Brawl] No active AudioListener in this scene - turned one on on '" + cam.name + "' so the BGM / sounds can be heard.");
    }

    private void StartWeatherNow()
    {
        WeatherCycle wc = FindFirstObjectByType<WeatherCycle>();
        if (wc != null && !WeatherFx.IsActive) wc.StartRandomWeather();
    }

    /// <summary>
    /// The scene's own pause menu (PauseMenuScript, same as the board game) lives under GameCanvas, which is switched off in the
    /// 3D scene because it holds the board UI. Move just the pause menu onto its own canvas and switch it on.
    /// </summary>
    private static void ActivateScenePauseMenu()
    {
        PauseMenuScript pm = FindFirstObjectByType<PauseMenuScript>(FindObjectsInactive.Include);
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

        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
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
        if (nmA == null || !nmA.IsListening) FitOfflinePlayerCollider();
        pilePositions = new NetworkList<Vector3>();
        pileStock = new NetworkList<int>();
    }

    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        Instance = this;
        if (offlinePlayer != null) offlinePlayer.SetActive(false);   // network match: the scene's test player is not used
        // sandbags / straw dummies are for Training mode only
        foreach (TrainingDummy d in FindObjectsByType<TrainingDummy>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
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
        if (Instance == this) Instance = null;
        base.OnDestroy();
    }

    private void OnPhaseChanged(int a, int b)
    {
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
            if (p.OwnerClientId == winnerClient.Value) winner = p; else others.Add(p.gameObject);
        }
        if (winner == null) yield break;   // draw: simple banner

        celebrating = true;
        BrawlPlayer.HideHud = true;
        bool tookPart = BrawlPlayer.Local != null;
        bool iWon = tookPart && BrawlPlayer.Local == winner;
        string myName = tookPart ? BrawlPlayer.Local.DisplayName : "";
        foreach (BrawlPlayer p in BrawlPlayer.All)
            if (p != null && p.IsSpawned) wc.SetCardInfo(p.gameObject, p.DisplayName, p.AvatarSprite(), p.DisplayColor);
        wc.PlayForCharacters(winner.gameObject, others, winner.DisplayName, iWon, tookPart, myName, transform.position, winner.characterHeight);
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
        if (spawnedPlayers) return;
        spawnedPlayers = true;
        if (brawlPlayerPrefab == null) { Debug.LogError("[Brawl] No BrawlPlayer prefab set on " + name + ". Run Bunkapoly > Setup Brawl Mode In This Scene."); return; }

        if (randomizeSnowPiles) ServerRandomizePiles();   // before the players exist, so they are not in the way
        ServerFillPiles();

        List<ulong> ids = new List<ulong>(NetworkManager.ConnectedClientsIds);
        ids.Sort();
        if (ids.Remove(NetworkManager.ServerClientId)) ids.Insert(0, NetworkManager.ServerClientId);   // host first

        int bots = Mathf.Clamp(MatchSessionData.BotCount, 0, Mathf.Max(0, 4 - ids.Count));
        int total = ids.Count + bots;
        List<int> usedColors = new List<int>();

        RoomPlayerState[] rooms = FindObjectsByType<RoomPlayerState>(FindObjectsSortMode.None);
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
        for (int b = 0; b < bots; b++)
        {
            int color = -1;
            for (int c = 0; c < CharacterLibrary.PaletteLength; c++) if (!usedColors.Contains(c)) { color = c; break; }
            if (color >= 0) usedColors.Add(color);
            SpawnPose(ids.Count + b, total, out Vector3 pos, out Quaternion rot);
            GameObject go = Instantiate(brawlPlayerPrefab, pos, rot);
            go.name = "BrawlPlayer Bot " + (b + 1);
            BrawlPlayer bp = go.GetComponent<BrawlPlayer>();
            if (bp != null) bp.ServerInit("Bot " + (b + 1), Random.Range(0, libCount), color, true);
            go.GetComponent<NetworkObject>().Spawn(true);
        }

        startedWith.Value = total;
        phaseEndTime.Value = Now + countdownSeconds + 0.5f;
        phase.Value = (int)Phase.Countdown;
        Debug.Log("[Brawl] Spawned " + ids.Count + " players + " + bots + " bots, countdown started.");
    }

    private void SpawnPose(int i, int count, out Vector3 pos, out Quaternion rot)
    {
        if (spawnPoints != null && i < spawnPoints.Length && spawnPoints[i] != null)
        {
            pos = spawnPoints[i].position; rot = spawnPoints[i].rotation;
            return;
        }
        float a = (count > 0 ? i / (float)count : 0f) * Mathf.PI * 2f;
        Vector3 c = transform.position;
        pos = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * spawnRadius;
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
        piles.AddRange(FindObjectsByType<SnowPile>(FindObjectsInactive.Include, FindObjectsSortMode.None));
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
        CardVfxManager cvm = FindFirstObjectByType<CardVfxManager>(FindObjectsInactive.Include);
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
        DayNightCycle dn = FindFirstObjectByType<DayNightCycle>();
        if (dn != null) dn.transform.rotation = sunRotation;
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
        phase.Value = (int)Phase.Finished;
        Debug.Log("[Brawl] Round over. Winner: " + (winner != null ? winner.DisplayName : "nobody (draw)"));
    }

    // ================================================================
    //  Everyone: kill feed + HUD
    // ================================================================
    private readonly List<(string text, float until)> feed = new List<(string, float)>();

    [Rpc(SendTo.Everyone)]
    private void KnockOutRpc(FixedString64Bytes who, FixedString64Bytes by)
    {
        string b = by.ToString();
        feed.Add(((string.IsNullOrEmpty(b) ? "" : b + "  KO  ") + who.ToString(), Time.time + 5f));
        if (feed.Count > 4) feed.RemoveAt(0);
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

        int alive = 0;
        foreach (BrawlPlayer p in BrawlPlayer.All) if (p != null && p.IsSpawned && p.Alive.Value) alive++;

        switch (CurrentPhase)
        {
            case Phase.Waiting:
                Shadow(new Rect(0, h * 0.15f, w, 50), "Waiting for players...", mid, Color.white);
                break;
            case Phase.Countdown:
                int n = Mathf.Max(1, Mathf.CeilToInt((float)(phaseEndTime.Value - Now)));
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
                if (celebrating) break;   // WinCelebration draws everything
                bool me = NetworkManager != null && winnerClient.Value == NetworkManager.LocalClientId;
                string wn = winnerName.Value.ToString();
                string banner = string.IsNullOrEmpty(wn) ? "DRAW!" : (me ? "YOU WIN!" : wn + " WINS!");
                Shadow(new Rect(0, h * 0.28f, w, 140), banner, huge, me ? new Color(1f, 0.85f, 0.2f) : Color.white);
                if (GUI.Button(new Rect(w * 0.5f - 140, h * 0.62f, 280, 56), "Back to Map Menu"))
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
