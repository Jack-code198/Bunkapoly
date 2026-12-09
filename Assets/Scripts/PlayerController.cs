using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Visual / local representation of one seat (playerID == seat index).
/// ALL rules (IP, buying, rent, cards, bankruptcy, win/lose) now live on the server inside NetworkGameState.
/// This component only: stores the replicated values, animates movement and exposes read helpers.
/// </summary>
public class PlayerController : MonoBehaviour
{
    public static PlayerController Local { get; private set; }

    [Header("Player Setup")]
    public bool isBot = false;
    public string playerName = "Player 1";
    [Tooltip("Seat index 0..3. Must be unique per player object in the scene.")]
    public int playerID = 0;

    [Header("Board & Movement")]
    public BoardGenerator boardGenerator;
    public int currentTileIndex = 0;
    public float moveSpeed = 10f;
    public float rotationSpeed = 10f;
    public float yOffset = 0.0f;
    [Tooltip("How far each player stands from the middle of a tile, PER 1 UNIT OF THIS OBJECT'S SCALE. The distance grows by itself when you make the character bigger (scale 7 x 0.07 = 0.49). Bigger number = wider apart.")]
    public float seatSpreadPerScale = 0.07f;
    [Tooltip("Players are pushed away from gates (objects named Torii...) standing on the tile, so a character never stands inside a gate pillar.")]
    public bool avoidTorii = true;
    [Tooltip("Free space kept around a gate, PER 1 UNIT OF SCALE (scale 7 x 0.06 = 0.42).")]
    public float toriiClearancePerScale = 0.06f;
    public int salaryOnPassingStart = 200;

    [Header("Character size on the board")]
    [Tooltip("Height of the character model in world units (metres). 0 = use the model's own size. Set by Bunkapoly > Board Character Size.")]
    public float characterHeight = 0f;

    [Header("Player Econ & Visual (replicated from server)")]
    public int currentIP = 2050;
    public Color playerColor = new Color(0.2f, 0.6f, 1f);
    public Renderer playerMeshRenderer;

    [Header("Current State")]
    public TileData currentLandedTile;

    [Header("Card / Status State (replicated from server)")]
    [HideInInspector] public bool skipNextTurn = false;
    [HideInInspector] public int getOutOfJailCards = 0;
    [HideInInspector] public bool isBankrupt = false;

    [Header("Audio")]
    public AudioSource audioSource;
    public AudioClip stepClip;

    private Animator animator;
    private Transform[] boardTiles;
    private bool isMoving = false;
    private readonly Queue<int> moveQueue = new Queue<int>();
    private Coroutine moveRoutine;

    public bool IsMoving => isMoving || moveQueue.Count > 0;
    public int Seat => playerID;
    public bool isLocalHuman { get; private set; }

    internal static void SetLocalPlayer(PlayerController p) { Local = p; }

    private void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        // the walk animation sends an Animation Event "PlayStepSound" to the object that has the Animator: pass it on to this script
        if (animator != null && animator.gameObject != gameObject && animator.GetComponent<StepSoundRelay>() == null)
            animator.gameObject.AddComponent<StepSoundRelay>();

        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = GetComponentInChildren<AudioSource>();

        InitializeBoardPath();
        SetPlayerColor(playerColor);
    }

    private void OnDestroy()
    {
        if (Local == this) Local = null;
    }

    // ------------------------------------------------------------------
    //  Seat binding (called by NetworkGameState on every peer)
    // ------------------------------------------------------------------
    public void BindSeat(int seat, string displayName, bool bot, Color color, bool isLocal)
    {
        playerID = seat;
        playerName = displayName;
        isBot = bot;
        isLocalHuman = isLocal;
        playerColor = color;
        SetPlayerColor(color);

        if (isLocal) Local = this;
        else if (Local == this) Local = null;
    }

    [Header("Player colour")]
    [Tooltip("ON = the whole model is tinted with the seat colour (old plain pawns). OFF = keep the character's own look (use this for the kimono characters).")]
    public bool tintModel = false;
    public void SetPlayerColor(Color newColor)
    {
        playerColor = newColor;
        if (tintModel)
        {
            if (playerMeshRenderer == null) playerMeshRenderer = GetComponentInChildren<Renderer>();
            if (playerMeshRenderer != null) playerMeshRenderer.material.color = newColor;
        }
        else ApplyOutlineColor(newColor);
    }

    // The characters have a second material "OH_Outline_Material" (the black rim around them): colour it with the seat colour.
    private System.Collections.Generic.List<Material> outlineMats;
    private bool outlineWarned;

    private void ApplyOutlineColor(Color c)
    {
        if (outlineMats == null)
        {
            outlineMats = new System.Collections.Generic.List<Material>();
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r is LineRenderer) continue;
                Material[] ms = r.materials;                    // instances: only this player's outline changes
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i] != null && ms[i].name.ToLowerInvariant().Contains("outline")) outlineMats.Add(ms[i]);
            }
        }
        if (outlineMats.Count == 0)
        {
            if (!outlineWarned) { outlineWarned = true; Debug.LogWarning("[PlayerController] '" + name + "': no material with 'outline' in its name found, so no outline colour."); }
            return;
        }
        foreach (Material m in outlineMats)
        {
            if (m == null) continue;
            bool any = false;
            foreach (string prop in new[] { "_BaseColor", "_Color", "_OutlineColor", "_Outline_Color", "_EdgeColor" })
                if (m.HasProperty(prop)) { m.SetColor(prop, c); any = true; }
            if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c); any = true; }   // flat colour, not shaded
            if (!any && !outlineWarned) { outlineWarned = true; Debug.LogWarning("[PlayerController] Outline material '" + m.name + "' (shader " + m.shader.name + ") has no colour property I know."); }
        }
    }

    // ------------------------------------------------------------------
    //  Board / movement (visual only)
    // ------------------------------------------------------------------
    public void InitializeBoardPath()
    {
        if (boardGenerator == null) boardGenerator = Object.FindAnyObjectByType<BoardGenerator>();

        if (boardGenerator != null && boardGenerator.generatedTiles != null && boardGenerator.generatedTiles.Length > 0)
        {
            boardTiles = boardGenerator.generatedTiles;
            if (boardTiles[0] != null && currentTileIndex >= 0 && currentTileIndex < boardTiles.Length && boardTiles[currentTileIndex] != null)
            {
                transform.position = GetTileTopPosition(boardTiles[currentTileIndex]);
            }
        }
    }

    private bool EnsureBoard()
    {
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        return boardTiles != null && boardTiles.Length > 0;
    }

    private Vector3 GetTileTopPosition(Transform tile)
    {
        Vector3 targetPos = tile.position;
        Renderer tileRenderer = tile.GetComponent<Renderer>();
        if (tileRenderer != null) targetPos.y = tileRenderer.bounds.max.y + yOffset;

        Vector3 offset = Vector3.zero;
        float d = seatSpreadPerScale * Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.x));
        if (playerID == 0) offset = new Vector3(-d, 0, -d);
        else if (playerID == 1) offset = new Vector3(d, 0, -d);
        else if (playerID == 2) offset = new Vector3(-d, 0, d);
        else if (playerID == 3) offset = new Vector3(d, 0, d);

        Vector3 result = targetPos + offset;
        if (avoidTorii) result = PushAwayFromTorii(result, targetPos);
        return result;
    }

    private static System.Collections.Generic.List<Bounds> toriiBounds;
    private static UnityEngine.SceneManagement.Scene toriiScene;
    private static bool toriiScanned;

    private static void FindToriiBounds()
    {
        toriiBounds = new System.Collections.Generic.List<Bounds>();
        toriiScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        toriiScanned = true;
        foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (!t.name.ToLowerInvariant().StartsWith("torii")) continue;
            if (t.parent != null && t.parent.name.ToLowerInvariant().StartsWith("torii")) continue;   // only the top object of a gate
            Renderer[] rs = t.GetComponentsInChildren<Renderer>();
            if (rs.Length == 0) continue;
            Bounds b = rs[0].bounds;
            foreach (Renderer r in rs) b.Encapsulate(r.bounds);
            toriiBounds.Add(b);
        }
    }

    // keeps the character out of the gate (its footprint + some free space); moves it toward the middle of the tile
    private Vector3 PushAwayFromTorii(Vector3 p, Vector3 tileCenter)
    {
        if (!toriiScanned || toriiBounds == null || toriiScene != UnityEngine.SceneManagement.SceneManager.GetActiveScene()) FindToriiBounds();
        float clear = toriiClearancePerScale * Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.x));
        for (int pass = 0; pass < 2; pass++)
        {
            foreach (Bounds b in toriiBounds)
            {
                float minX = b.min.x - clear, maxX = b.max.x + clear, minZ = b.min.z - clear, maxZ = b.max.z + clear;
                if (p.x < minX || p.x > maxX || p.z < minZ || p.z > maxZ) continue;
                if (p.y > b.max.y + 0.5f || p.y < b.min.y - 2f) continue;
                // four ways out; take the smallest one that does not move the character away from the tile middle
                Vector3[] cand = {
                    new Vector3(minX, p.y, p.z), new Vector3(maxX, p.y, p.z),
                    new Vector3(p.x, p.y, minZ), new Vector3(p.x, p.y, maxZ) };
                float best = float.MaxValue; Vector3 pick = p;
                float dMid = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(tileCenter.x, tileCenter.z));
                foreach (Vector3 c in cand)
                {
                    float move = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(p.x, p.z));
                    float dm = Vector2.Distance(new Vector2(c.x, c.z), new Vector2(tileCenter.x, tileCenter.z));
                    if (dm > dMid + 0.001f) continue;
                    if (move < best) { best = move; pick = c; }
                }
                p = pick;
            }
        }
        return p;
    }

    /// <summary>Instantly place the piece on a tile (no animation).</summary>
    public void SnapToTile(int index)
    {
        currentTileIndex = index;
        if (!EnsureBoard()) return;
        if (index < 0 || index >= boardTiles.Length || boardTiles[index] == null) return;

        transform.position = GetTileTopPosition(boardTiles[index]);
        TileData td = boardTiles[index].GetComponent<TileData>();
        currentLandedTile = td;
    }

    /// <summary>Animate N steps (negative = backwards). Queued if a move is already running.</summary>
    public void PlayAnimatedMove(int stepCount)
    {
        if (stepCount == 0) return;
        moveQueue.Enqueue(stepCount);
        if (moveRoutine == null) moveRoutine = StartCoroutine(MoveQueueRoutine());
    }

    private IEnumerator MoveQueueRoutine()
    {
        while (moveQueue.Count > 0)
        {
            int stepCount = moveQueue.Dequeue();
            isMoving = true;

            if (!EnsureBoard())
            {
                isMoving = false;
                continue;
            }

            int direction = stepCount >= 0 ? 1 : -1;
            int steps = Mathf.Abs(stepCount);
            for (int step = 0; step < steps; step++)
            {
                yield return MoveSingleStepCoroutine(direction);
                yield return new WaitForSeconds(0.1f);
            }

            isMoving = false;
        }

        moveRoutine = null;

        TileData td = (boardTiles != null && currentTileIndex >= 0 && currentTileIndex < boardTiles.Length && boardTiles[currentTileIndex] != null)
            ? boardTiles[currentTileIndex].GetComponent<TileData>()
            : null;
        currentLandedTile = td;

        // The server only writes the final tile AFTER the animation finished (+0.25s). If we resynced right now we
        // would read the OLD tile and snap the piece (and the follow camera) back. Wait for the new value first.
        StartCoroutine(DelayedResync());
    }

    private IEnumerator DelayedResync()
    {
        yield return new WaitForSeconds(0.8f);
        if (!IsMoving && NetworkGameState.Instance != null) NetworkGameState.Instance.ResyncSeat(playerID);
    }

    private IEnumerator MoveSingleStepCoroutine(int direction)
    {
        int totalTiles = boardTiles.Length;
        if (animator != null) animator.SetBool("IsWalking", true);

        int nextTileIndex = (currentTileIndex + direction + totalTiles) % totalTiles;
        Transform targetTile = boardTiles[nextTileIndex];

        if (targetTile == null)
        {
            currentTileIndex = nextTileIndex;
            if (animator != null) animator.SetBool("IsWalking", false);
            yield break;
        }

        Vector3 startPos = transform.position;
        Vector3 targetPos = GetTileTopPosition(targetTile);
        targetPos.y = startPos.y;

        Vector3 directionVec = targetPos - startPos;
        directionVec.y = 0;
        Quaternion targetRotation = directionVec.sqrMagnitude > 0.001f
            ? Quaternion.LookRotation(directionVec.normalized)
            : transform.rotation;

        float journeyLength = Vector3.Distance(startPos, targetPos);
        float distanceCovered = 0f;

        while (journeyLength > 0 && distanceCovered < journeyLength)
        {
            float stepDistance = moveSpeed * Time.deltaTime;
            distanceCovered += stepDistance;
            transform.position = Vector3.MoveTowards(transform.position, targetPos, stepDistance);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
            yield return null;
        }

        transform.position = targetPos;
        transform.rotation = targetRotation;
        currentTileIndex = nextTileIndex;

        // the walk animation already plays the step sound with each foot; only when it did not (no event), play one at the tile
        if (Time.time - lastAnimStepTime > 0.6f) PlayStepSound();
        if (animator != null) animator.SetBool("IsWalking", false);
    }

    [Tooltip("Two step sounds are never closer than this many seconds (stops the overlapping 'horse hoof' sound).")]
    public float minStepInterval = 0.28f;
    private float lastAnimStepTime = -10f;
    private float lastStepPlayed = -10f;

    /// <summary>Called by StepSoundRelay when the walk animation fires its PlayStepSound event.</summary>
    public void PlayStepSoundFromAnimation()
    {
        lastAnimStepTime = Time.time;
        PlayStepSound();
    }

    private void PlayStepSound()
    {
        if (audioSource == null || stepClip == null) return;
        if (Time.time - lastStepPlayed < minStepInterval) return;
        lastStepPlayed = Time.time;
        audioSource.PlayOneShot(stepClip);
    }

    // ------------------------------------------------------------------
    //  Read helpers (use replicated tile owner names)
    // ------------------------------------------------------------------
    public bool PlayerHasMonopoly(string groupName)
    {
        if (string.IsNullOrEmpty(groupName)) return false;

        int total = 0, owned = 0;
        foreach (TileData tile in TileData.All)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;
            if (tile.colorGroup == groupName)
            {
                total++;
                if (tile.ownerName == playerName) owned++;
            }
        }
        return total > 0 && total == owned;
    }

    // ------------------------------------------------------------------
    //  Compatibility shims (old call sites). Rules run on the server now.
    // ------------------------------------------------------------------
    /// <summary>Server only: add/remove IP through the authoritative state.</summary>
    public void ModifyIP(int delta)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || !gs.IsServer) return;
        gs.ServerAddIP(playerID, delta);
        gs.ServerCheckStatus();
    }

    // ------------------------------------------------------------------
    //  Character picked on the selection screen
    // ------------------------------------------------------------------
    private int appliedCharacter = -999;
    private GameObject characterInstance;

    /// <summary>Shows the character with this index of the CharacterLibrary (Resources/CharacterLibrary) on this pawn.
    /// No library / no prefab for that index = the model already standing in the scene stays.</summary>
    public void ApplyCharacter(int index)
    {
        if (index == appliedCharacter) return;
        CharacterLibrary lib = CharacterLibrary.Load();
        if (lib == null || lib.characters == null || index < 0 || index >= lib.characters.Count || lib.characters[index] == null || lib.characters[index].prefab == null) return;
        appliedCharacter = index;

        // hide the character models that are already under this pawn in the scene
        foreach (Transform child in transform)
        {
            if (characterInstance != null && child.gameObject == characterInstance) continue;
            if (child.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) child.gameObject.SetActive(false);
        }
        if (characterInstance != null) Destroy(characterInstance);

        characterInstance = Instantiate(lib.characters[index].prefab, transform, false);
        characterInstance.name = "CharacterInstance";
        characterInstance.SetActive(true);
        FitCharacterModel(characterInstance.transform, transform, characterHeight);

        animator = characterInstance.GetComponentInChildren<Animator>(true);
        if (animator != null && animator.gameObject != gameObject && animator.GetComponent<StepSoundRelay>() == null)
            animator.gameObject.AddComponent<StepSoundRelay>();
        playerMeshRenderer = null;
        outlineMats = null;
        SetPlayerColor(playerColor);
    }

    /// <summary>
    /// Scales a character model so it is <paramref name="height"/> tall (world units), stands its feet on the pawn's position
    /// and centres it on the pawn (so every model, whatever its import size, looks the same size on the board).
    /// height 0 = do nothing. Also used by the editor tool Bunkapoly > Board Character Size.
    /// </summary>
    public static void FitCharacterModel(Transform model, Transform pawn, float height)
    {
        if (model == null || pawn == null || height <= 0f) return;
        if (!ModelBounds(model, out Bounds b) || b.size.y < 1e-5f) return;
        model.localScale *= height / b.size.y;
        if (!ModelBounds(model, out b)) return;
        Vector3 want = new Vector3(pawn.position.x, pawn.position.y, pawn.position.z);
        Vector3 have = new Vector3(b.center.x, b.min.y, b.center.z);
        model.position += want - have;
    }

    private static bool ModelBounds(Transform model, out Bounds b)
    {
        b = new Bounds(); bool any = false;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    // ------------------------------------------------------------------
    //  Player is out: the character spins, shrinks and disappears
    // ------------------------------------------------------------------
    [Header("Player out")]
    [Tooltip("Seconds the character spins and shrinks away when its player is out.")]
    public float outDuration = 1.2f;
    private bool bankruptSynced;
    private Coroutine outRoutine;

    /// <summary>Called by NetworkGameState with the replicated 'bankrupt' flag.</summary>
    public void SetBankrupt(bool bankrupt)
    {
        bool first = !bankruptSynced;
        bankruptSynced = true;
        if (bankrupt == isBankrupt && !first) return;
        isBankrupt = bankrupt;

        if (bankrupt)
        {
            if (outRoutine != null) StopCoroutine(outRoutine);
            if (first) SetModelVisible(false);                       // already out when I joined / the match was restored
            else if (gameObject.activeInHierarchy) outRoutine = StartCoroutine(OutRoutine());
            else SetModelVisible(false);
        }
        else
        {
            if (outRoutine != null) { StopCoroutine(outRoutine); outRoutine = null; }
            SetModelVisible(true);
        }
    }

    private IEnumerator OutRoutine()
    {
        Vector3 s0 = transform.localScale;
        Quaternion r0 = transform.rotation;
        float dur = Mathf.Max(0.2f, outDuration);
        float t = 0f;
        while (t < dur)
        {
            t += Time.deltaTime;
            float k = Mathf.Clamp01(t / dur);
            transform.localScale = s0 * Mathf.Max(0.001f, 1f - k * k);
            transform.rotation = r0 * Quaternion.Euler(0f, k * 540f, 0f);
            yield return null;
        }
        transform.localScale = s0;
        transform.rotation = r0;
        SetModelVisible(false);
        outRoutine = null;
    }

    private void SetModelVisible(bool visible)
    {
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r is ParticleSystemRenderer || r is LineRenderer) continue;
            r.enabled = visible;
        }
    }

    /// <summary>Switches the pawn and all its renderers back on (a player who left is replaced by a bot, the pawn must stay).</summary>
    public void EnsureVisible()
    {
        if (!gameObject.activeSelf) gameObject.SetActive(true);
        if (characterInstance != null && !characterInstance.activeSelf) characterInstance.SetActive(true);
        Transform root = characterInstance != null ? characterInstance.transform : transform;
        foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            if (r != null && !r.enabled && !(r is ParticleSystemRenderer) && !(r is LineRenderer)) r.enabled = true;
    }

    public void CheckBankruptcy()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && gs.IsServer) gs.ServerCheckStatus();
    }

    public void CheckVictory()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null && gs.IsServer) gs.ServerCheckStatus();
    }

    public void MoveSteps(int stepCount)
    {
        Debug.LogWarning("[PlayerController] MoveSteps is driven by NetworkGameState now; call ignored.");
    }

    public bool MoveToTile(int targetIndex)
    {
        Debug.LogWarning("[PlayerController] MoveToTile is driven by NetworkGameState now; call ignored.");
        return false;
    }

    public void TeleportToTile(int targetIndex)
    {
        SnapToTile(targetIndex);
    }

    public void UnlockDistrictLevelOne(string groupName)
    {
        // Buildings are now bought explicitly after a zone is completed (server validated).
    }
}