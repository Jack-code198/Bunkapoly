using UnityEngine;
using System.Collections;

public class PlayerController : MonoBehaviour
{
    [Header("Board References")]
    public BoardGenerator boardGenerator;
    public int currentTileIndex = 0;

    [Header("Movement Settings")]
    public float moveSpeed = 5f;
    public float rotationSpeed = 15f;     // Speed at which the character turns around corners smoothly
    public float yOffset = 0.0f;          // Fine-tuning height to keep the character's feet on the tiles

    private Animator animator;
    private Transform[] boardTiles;
    private bool isMoving = false;        // Prevents spamming space while the character is already moving

    void Start()
    {
        // Cache the Animator component from self or children
        animator = GetComponent<Animator>();
        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>();
        }

        // Wait for one frame to ensure the BoardGenerator finishes spawning tiles
        StartCoroutine(DelayedInitialization());
    }

    private IEnumerator DelayedInitialization()
    {
        yield return null;
        InitializeBoardPath();
    }

    public void InitializeBoardPath()
    {
        // Fallback: automatically locate the BoardGenerator in the scene if unassigned
        if (boardGenerator == null)
        {
            boardGenerator = FindObjectOfType<BoardGenerator>();
        }

        if (boardGenerator != null)
        {
            int totalTiles = boardGenerator.tilesPerSide * 4;
            boardTiles = new Transform[totalTiles];

            int foundCount = 0;
            for (int i = 0; i < totalTiles; i++)
            {
                GameObject tile = GameObject.Find("Tile_" + i);
                if (tile != null)
                {
                    boardTiles[i] = tile.transform;
                    foundCount++;
                }
                else
                {
                    Debug.LogWarning("Could not find: Tile_" + i);
                }
            }

            Debug.Log("Successfully loaded " + foundCount + " tiles for movement.");

            // Place the character on the starting tile (Tile_0) immediately upon start
            if (boardTiles.Length > 0 && boardTiles[0] != null)
            {
                transform.position = GetTileTopPosition(boardTiles[0]);
            }
        }
        else
        {
            Debug.LogError("BoardGenerator not assigned or found in the scene!");
        }
    }

    private Vector3 GetTileTopPosition(Transform tile)
    {
        Vector3 targetPos = tile.position;
        Renderer tileRenderer = tile.GetComponent<Renderer>();
        if (tileRenderer != null)
        {
            // Align the character's vertical position to the top surface of the tile
            targetPos.y = tileRenderer.bounds.max.y + yOffset;
        }
        return targetPos;
    }

    // Move forward by 1 single step (automatically handles corner turning smoothly)
    public void MoveSingleStep()
    {
        if (!isMoving)
        {
            StartCoroutine(MoveStepCoroutine());
        }
    }

    private IEnumerator MoveStepCoroutine()
    {
        if (boardTiles == null || boardTiles.Length == 0)
        {
            Debug.LogError("Board tiles are not initialized!");
            yield break;
        }

        isMoving = true;
        int totalTiles = boardTiles.Length;

        // Trigger the walking animation
        if (animator != null)
        {
            animator.SetBool("IsWalking", true);
        }

        // Calculate the next tile index
        int nextTileIndex = (currentTileIndex + 1) % totalTiles;
        Transform targetTile = boardTiles[nextTileIndex];

        if (targetTile != null)
        {
            Vector3 targetPos = GetTileTopPosition(targetTile);

            // Calculate the target direction to ensure smooth corner rotation right from the start of the step
            Vector3 direction = (targetPos - transform.position);
            direction.y = 0;
            Quaternion targetRotation = transform.rotation;
            if (direction != Vector3.zero)
            {
                targetRotation = Quaternion.LookRotation(direction.normalized);
            }

            // Move towards the target tile while smoothly rotating towards the new corner direction
            while (Vector3.Distance(transform.position, targetPos) > 0.01f)
            {
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);

                Vector3 currentTarget = targetPos;
                currentTarget.y = targetPos.y;

                transform.position = Vector3.MoveTowards(transform.position, currentTarget, moveSpeed * Time.deltaTime);
                yield return null;
            }

            // Snap precisely to the target position and rotation upon reaching the tile
            transform.position = targetPos;
            transform.rotation = targetRotation;

            currentTileIndex = nextTileIndex;
        }

        // Stop walking and return to idle animation
        if (animator != null)
        {
            animator.SetBool("IsWalking", false);
        }

        isMoving = false;
        Debug.Log("Arrived at Tile: " + currentTileIndex);
    }

    void Update()
    {
        // Press the Spacebar once to take exactly 1 step forward (safe and easy to test corners)
        if (UnityEngine.InputSystem.Keyboard.current != null &&
            UnityEngine.InputSystem.Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            MoveSingleStep();
        }
    }
}