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
    public int salaryOnPassingStart = 200;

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

    public void SetPlayerColor(Color newColor)
    {
        playerColor = newColor;
        if (playerMeshRenderer == null) playerMeshRenderer = GetComponentInChildren<Renderer>();
        if (playerMeshRenderer != null) playerMeshRenderer.material.color = newColor;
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
        if (playerID == 0) offset = new Vector3(-0.15f, 0, -0.15f);
        else if (playerID == 1) offset = new Vector3(0.15f, 0, -0.15f);
        else if (playerID == 2) offset = new Vector3(-0.15f, 0, 0.15f);
        else if (playerID == 3) offset = new Vector3(0.15f, 0, 0.15f);

        return targetPos + offset;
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
                bool isLastStep = (step == steps - 1);   // CHANGED

                yield return MoveSingleStepCoroutine(direction, !isLastStep);

                if (!isLastStep)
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

    private IEnumerator MoveSingleStepCoroutine(int direction , bool playSound)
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

        // if (playSound) PlayStepSound();
        if (animator != null) animator.SetBool("IsWalking", false);
    }

    private void PlayStepSound()
    {
        if (audioSource == null || stepClip == null) return;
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