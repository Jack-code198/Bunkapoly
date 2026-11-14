using UnityEngine;
using System.Collections;

public class PlayerController : MonoBehaviour
{
    [Header("Board References")]
    public BoardGenerator boardGenerator;
    public int currentTileIndex = 0;

    [Header("Movement Settings")]
    public float moveSpeed = 50f;
    public float rotationSpeed = 35f;
    public float yOffset = 0.0f;

    private Animator animator;
    private Transform[] boardTiles;
    private bool isMoving = false;

    public bool IsMoving => isMoving;

    void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null)
        {
            animator = GetComponentInChildren<Animator>();
        }

        InitializeBoardPath();
    }

    public void InitializeBoardPath()
    {
        if (boardGenerator == null)
        {
            boardGenerator = FindObjectOfType<BoardGenerator>();
        }

        if (boardGenerator != null && boardGenerator.generatedTiles != null && boardGenerator.generatedTiles.Length > 0)
        {
            // 直接引用 BoardGenerator 生成好的精准数组，告别 GameObject.Find 的混乱
            boardTiles = boardGenerator.generatedTiles;

            Debug.Log("Player successfully linked " + boardTiles.Length + " tiles from BoardGenerator.");

            if (boardTiles[0] != null)
            {
                transform.position = GetTileTopPosition(boardTiles[0]);
                currentTileIndex = 0;
            }
        }
        else
        {
            Debug.LogError("BoardGenerator or generatedTiles is missing! Please click 'Generate Colored Board' first.");
        }
    }

    private Vector3 GetTileTopPosition(Transform tile)
    {
        Vector3 targetPos = tile.position;
        Renderer tileRenderer = tile.GetComponent<Renderer>();
        if (tileRenderer != null)
        {
            targetPos.y = tileRenderer.bounds.max.y + yOffset;
        }
        return targetPos;
    }

    public void MoveSteps(int stepCount)
    {
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null)
        {
            InitializeBoardPath();
        }

        if (boardTiles == null || boardTiles.Length == 0)
        {
            Debug.LogError("Cannot move: Board tiles are missing!");
            return;
        }

        if (!isMoving)
        {
            StartCoroutine(MoveMultipleStepsCoroutine(stepCount));
        }
        else
        {
            Debug.LogWarning("Player is already moving! Ignored duplicate move request.");
        }
    }

    private IEnumerator MoveMultipleStepsCoroutine(int stepCount)
    {
        isMoving = true;
        Debug.Log($"<color=green>[Player Move]</color> Starting exact steps: <b>{stepCount}</b> from Tile Index: {currentTileIndex}");

        for (int step = 0; step < stepCount; step++)
        {
            yield return StartCoroutine(MoveSingleStepCoroutine());
            yield return new WaitForSeconds(0.03f);
        }

        isMoving = false;
        Debug.Log($"<color=green>[Player Move]</color> Finished all steps. Final Tile Index: <b>{currentTileIndex}</b>");
    }

    private IEnumerator MoveSingleStepCoroutine()
    {
        int totalTiles = boardTiles.Length;

        if (animator != null)
        {
            animator.SetBool("IsWalking", true);
        }

        int nextTileIndex = (currentTileIndex + 1) % totalTiles;
        Transform targetTile = boardTiles[nextTileIndex];

        if (targetTile == null)
        {
            Debug.LogWarning("Tile_" + nextTileIndex + " is missing, skipping step.");
            currentTileIndex = nextTileIndex;
            if (animator != null) animator.SetBool("IsWalking", false);
            yield break;
        }

        Vector3 startPos = transform.position;
        Vector3 targetPos = GetTileTopPosition(targetTile);
        targetPos.y = startPos.y;

        Vector3 direction = (targetPos - startPos);
        direction.y = 0;

        Quaternion targetRotation = startPos != targetPos ? Quaternion.LookRotation(direction.normalized) : transform.rotation;

        float journeyLength = Vector3.Distance(startPos, targetPos);
        float distanceCovered = 0f;

        while (distanceCovered < journeyLength)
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

        if (animator != null)
        {
            animator.SetBool("IsWalking", false);
        }
    }
}