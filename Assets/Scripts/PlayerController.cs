using UnityEngine;
using System.Collections;

public class PlayerController : MonoBehaviour
{
    [Header("Player Setup")]
    public bool isBot = false;
    public string playerName = "Player 1";
    public int playerID = 0;

    [Header("Board & Movement")]
    public BoardGenerator boardGenerator;
    public int currentTileIndex = 0;
    public float moveSpeed = 10f;
    public float rotationSpeed = 10f;
    public float yOffset = 0.0f;

    [Header("Player Econ & Visual")]
    public int currentIP = 2050;
    public Color playerColor = new Color(0.2f, 0.6f, 1f);
    public Renderer playerMeshRenderer;

    [Header("Current State")]
    public TileData currentLandedTile;

    private Animator animator;
    private Transform[] boardTiles;
    private bool isMoving = false;

    public bool IsMoving => isMoving;

    void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null) animator = GetComponentInChildren<Animator>();

        InitializeBoardPath();
        SetPlayerColor(playerColor);

        if (!isBot && GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
        }
    }

    public void SetPlayerColor(Color newColor)
    {
        if (playerMeshRenderer == null) playerMeshRenderer = GetComponentInChildren<Renderer>();
        if (playerMeshRenderer != null) playerMeshRenderer.material.color = newColor;
    }

    public void InitializeBoardPath()
    {
        if (boardGenerator == null) boardGenerator = Object.FindAnyObjectByType<BoardGenerator>();

        if (boardGenerator != null && boardGenerator.generatedTiles != null && boardGenerator.generatedTiles.Length > 0)
        {
            boardTiles = boardGenerator.generatedTiles;
            if (boardTiles[0] != null)
            {
                transform.position = GetTileTopPosition(boardTiles[0]);
                currentTileIndex = 0;
            }
        }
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

        targetPos += offset;
        return targetPos;
    }

    public void MoveSteps(int stepCount)
    {
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (!isMoving) StartCoroutine(MoveMultipleStepsCoroutine(stepCount));
    }

    private IEnumerator MoveMultipleStepsCoroutine(int stepCount)
    {
        isMoving = true;
        for (int step = 0; step < stepCount; step++)
        {
            yield return StartCoroutine(MoveSingleStepCoroutine());
            yield return new WaitForSeconds(0.1f);
        }
        isMoving = false;
        TriggerCurrentTileEvent();
    }

    private IEnumerator MoveSingleStepCoroutine()
    {
        int totalTiles = boardTiles.Length;
        if (animator != null) animator.SetBool("IsWalking", true);

        int nextTileIndex = (currentTileIndex + 1) % totalTiles;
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

        Vector3 direction = (targetPos - startPos);
        direction.y = 0;
        Quaternion targetRotation = startPos != targetPos ? Quaternion.LookRotation(direction.normalized) : transform.rotation;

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

        if (animator != null) animator.SetBool("IsWalking", false);
    }

    public bool PlayerHasMonopoly(string groupName)
    {
        TileData[] allTiles = Object.FindObjectsByType<TileData>(FindObjectsInactive.Exclude);
        int totalInGroup = 0;
        int ownedByPlayer = 0;

        foreach (var tile in allTiles)
        {
            if (tile.colorGroup == groupName)
            {
                totalInGroup++;
                if (tile.ownerName == playerName) ownedByPlayer++;
            }
        }
        return totalInGroup > 0 && totalInGroup == ownedByPlayer;
    }

    private void TriggerCurrentTileEvent()
    {
        if (boardTiles == null || boardTiles.Length == 0) return;
        Transform currentTileTransform = boardTiles[currentTileIndex];
        if (currentTileTransform == null) return;

        TileData tileData = currentTileTransform.GetComponent<TileData>();
        currentLandedTile = tileData;

        if (tileData == null)
        {
            FinishTurnDirectly();
            return;
        }

        // Bot automated logic: auto evaluation, purchasing, coloring, and rent deduction
        if (isBot)
        {
            Debug.Log($"[AI Bot] {playerName} landed on {tileData.tileName}");

            if (tileData.tileType == TileType.CulturalBuilding)
            {
                if (string.IsNullOrEmpty(tileData.ownerName))
                {
                    if (currentIP >= tileData.purchaseCost)
                    {
                        currentIP -= tileData.purchaseCost;
                        tileData.SetPropertyOwner(playerName, playerColor);
                        Debug.Log($"[AI Purchase] {playerName} automatically bought {tileData.tileName} for {tileData.purchaseCost} IP.");
                    }
                }
                else if (tileData.ownerName != playerName)
                {
                    currentIP -= tileData.baseRent;
                    if (currentIP < 0) currentIP = 0;
                    Debug.Log($"[AI Rent] {playerName} paid rent {tileData.baseRent} to {tileData.ownerName}.");
                }
            }
            else if (tileData.tileType == TileType.ChanceOrCommunity)
            {
                currentIP += 150;
            }

            // Wait 1.5 seconds after AI action before passing the turn to the next player
            Invoke("FinishTurnDirectly", 1.5f);
            return;
        }

        // Human player logic: prompt corresponding UI action cards
        if (GameUIManager.Instance != null)
        {
            switch (tileData.tileType)
            {
                case TileType.CulturalBuilding:
                    if (string.IsNullOrEmpty(tileData.ownerName))
                    {
                        GameUIManager.Instance.ShowEventCard(tileData.tileName, $"Cultural Building\nPurchase Cost: {tileData.purchaseCost} IP", true, false);
                    }
                    else if (tileData.ownerName == playerName)
                    {
                        bool hasMonopoly = PlayerHasMonopoly(tileData.colorGroup);
                        if (hasMonopoly && tileData.buildingLevel < 3)
                        {
                            GameUIManager.Instance.ShowEventCard(tileData.tileName, $"Your Property (Monopoly)\nUpgrade Cost: {tileData.upgradeCost} IP", false, true);
                        }
                        else
                        {
                            GameUIManager.Instance.ShowEventCard(tileData.tileName, "Your own property.", false, false);
                        }
                    }
                    else
                    {
                        GameUIManager.Instance.ShowEventCard(tileData.tileName, $"Owned by {tileData.ownerName}\nPay Rent: {tileData.baseRent} IP", false, false);
                        currentIP -= tileData.baseRent;
                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                        CheckBankruptcy();
                    }
                    break;

                case TileType.ChanceOrCommunity:
                    GameUIManager.Instance.ShowEventCard("Celestial Fate", "Gain 150 Inspiration Points!", false, false);
                    currentIP += 150;
                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    CheckVictory();
                    break;

                case TileType.CornerSpecial:
                    if (GameUIManager.Instance != null)
                    {
                        GameUIManager.Instance.ShowEventCard(tileData.tileName, "Special Corner Zone.", false, false);
                    }
                    Invoke("FinishTurnDirectly", 1.5f);
                    break;
            }
        }
    }

    private void FinishTurnDirectly()
    {
        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null) diceManager.ReadyForNextTurn();
    }

    private void CheckBankruptcy()
    {
        if (currentIP < 0)
        {
            currentIP = 0;
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
            GameUIManager.Instance.ShowNotification("Game Over: You are bankrupt");
            Time.timeScale = 0f;
        }
    }

    private void CheckVictory()
    {
        if (currentIP >= 3000)
        {
            GameUIManager.Instance.ShowNotification("You Win: Reached 3000 IP");
            Time.timeScale = 0f;
        }
    }
}