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
    public int salaryOnPassingStart = 200;

    [Header("Player Econ & Visual")]
    public int currentIP = 2050;
    public Color playerColor = new Color(0.2f, 0.6f, 1f);
    public Renderer playerMeshRenderer;

    [Header("Current State")]
    public TileData currentLandedTile;

    [Header("Card / Status State")]
    [HideInInspector] public bool skipNextTurn = false;
    [HideInInspector] public int getOutOfJailCards = 0;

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
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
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
        if (isMoving || stepCount == 0) return;
        StartCoroutine(MoveMultipleStepsCoroutine(stepCount));
    }

    public bool MoveToTile(int targetIndex)
    {
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (boardTiles == null || boardTiles.Length == 0) return false;
        int steps = (targetIndex - currentTileIndex + boardTiles.Length) % boardTiles.Length;
        if (steps == 0) return false;
        MoveSteps(steps);
        return true;
    }

    public void TeleportToTile(int targetIndex)
    {
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (boardTiles == null || targetIndex < 0 || targetIndex >= boardTiles.Length) return;

        currentTileIndex = targetIndex;
        transform.position = GetTileTopPosition(boardTiles[targetIndex]);
        TriggerCurrentTileEvent();
    }

    private IEnumerator MoveMultipleStepsCoroutine(int stepCount)
    {
        isMoving = true;
        int direction = stepCount >= 0 ? 1 : -1;
        int steps = Mathf.Abs(stepCount);

        for (int step = 0; step < steps; step++)
        {
            yield return StartCoroutine(MoveSingleStepCoroutine(direction));
            yield return new WaitForSeconds(0.1f);
        }
        isMoving = false;
        TriggerCurrentTileEvent();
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

        Vector3 directionVec = (targetPos - startPos);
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

        if (direction > 0 && currentTileIndex == 0)
        {
            currentIP += salaryOnPassingStart;
            if (!isBot && GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                GameUIManager.Instance.ShowNotification($"Passed START: +{salaryOnPassingStart} IP");
            }
        }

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
                        Debug.Log($"[AI Purchase] {playerName} bought {tileData.tileName} for {tileData.purchaseCost} IP.");
                    }
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                else if (tileData.ownerName != playerName)
                {
                    currentIP -= tileData.baseRent;
                    if (currentIP < 0) currentIP = 0;
                    Debug.Log($"[AI Rent] {playerName} paid rent {tileData.baseRent} to {tileData.ownerName}.");
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                else
                {
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                return;
            }
            else if (tileData.tileType == TileType.ChanceOrCommunity)
            {
                TriggerCardForBot();
                return;
            }
            else if (tileData.tileType == TileType.CornerSpecial)
            {
                HandleCornerTileEffect(tileData, true);
                return;
            }

            Invoke(nameof(FinishTurnDirectly), 1.5f);
            return;
        }

        if (GameUIManager.Instance != null)
        {
            switch (tileData.tileType)
            {
                case TileType.CulturalBuilding:
                    if (string.IsNullOrEmpty(tileData.ownerName))
                    {
                        GameUIManager.Instance.ShowEventCard(tileData.tileName,
                            $"Cultural Building\nPurchase Cost: {tileData.purchaseCost} IP", true, false);
                    }
                    else if (tileData.ownerName == playerName)
                    {
                        bool hasMonopoly = PlayerHasMonopoly(tileData.colorGroup);
                        if (hasMonopoly && tileData.buildingLevel < 3)
                        {
                            GameUIManager.Instance.ShowEventCard(tileData.tileName,
                                $"Your Property (Monopoly)\nUpgrade Cost: {tileData.upgradeCost} IP", false, true);
                        }
                        else
                        {
                            GameUIManager.Instance.ShowEventCard(tileData.tileName, "Your own property.", false, false);
                        }
                    }
                    else
                    {
                        GameUIManager.Instance.ShowEventCard(tileData.tileName,
                            $"Owned by {tileData.ownerName}\nPay Rent: {tileData.baseRent} IP", false, false);
                        currentIP -= tileData.baseRent;
                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                        CheckBankruptcy();
                    }
                    break;

                case TileType.ChanceOrCommunity:
                    TriggerCardForHuman();
                    break;

                case TileType.CornerSpecial:
                    HandleCornerTileEffect(tileData, false);
                    break;
            }
        }
    }

    private void HandleCornerTileEffect(TileData tileData, bool botMode)
    {
        switch (tileData.cornerType)
        {
            case CornerSpecialType.Start:
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.ShowEventCard("START", "Starting point of the heritage board.", false, false);
                }
                else
                {
                    Invoke(nameof(FinishTurnDirectly), 1.0f);
                }
                break;

            case CornerSpecialType.HeritageInspection:
                currentIP -= tileData.inspectionPenaltyIP;
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    GameUIManager.Instance.ShowEventCard(
                        "HERITAGE INSPECTION",
                        $"Evaluation / Fine Zone\n-{tileData.inspectionPenaltyIP} IP",
                        false, false);
                    CheckBankruptcy();
                }
                else
                {
                    if (currentIP < 0) currentIP = 0;
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                break;

            case CornerSpecialType.HeritageCourier:
                if (botMode)
                {
                    TriggerCardForBot();
                }
                else
                {
                    TriggerCardForHuman();
                }
                break;

            case CornerSpecialType.ExpeditionRetreat:
                currentIP += tileData.retreatRewardIP;
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    GameUIManager.Instance.ShowEventCard(
                        "EXPEDITION RETREAT",
                        $"Study & Rest Zone\n+{tileData.retreatRewardIP} IP / turn",
                        false, false);
                    CheckVictory();
                }
                else
                {
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                break;

            default:
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.ShowEventCard(tileData.tileName, "Special Corner Zone.", false, false);
                }
                else
                {
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                break;
        }
    }

    private CardDeck DeckForTile(int tileIndex) =>
        ((tileIndex / 10) % 2 == 0) ? CardDeck.Chance : CardDeck.Community;

    private void TriggerCardForHuman()
    {
        if (CardDeckManager.Instance == null || CardEventUI.Instance == null)
        {
            currentIP += 150;
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                GameUIManager.Instance.ShowNotification("Fate smiles: +150 IP");
            }
            FinishTurnDirectly();
            return;
        }

        CardData card = CardDeckManager.Instance.Draw(DeckForTile(currentTileIndex));
        if (card == null) { FinishTurnDirectly(); return; }

        CardEventUI.Instance.ShowCard(card, () =>
        {
            bool moved = ApplyCardEffects(card);
            if (!moved)
            {
                CheckBankruptcy();
                CheckVictory();
                FinishTurnDirectly();
            }
        });
    }

    private void TriggerCardForBot()
    {
        if (CardDeckManager.Instance == null || CardEventUI.Instance == null)
        {
            Invoke(nameof(FinishTurnDirectly), 1.5f);
            return;
        }

        CardData card = CardDeckManager.Instance.Draw(DeckForTile(currentTileIndex));
        if (card == null) { Invoke(nameof(FinishTurnDirectly), 1.5f); return; }

        CardEventUI.Instance.ShowCard(card, () =>
        {
            bool moved = ApplyCardEffects(card);
            if (!moved) Invoke(nameof(FinishTurnDirectly), 1.5f);
        }, 1.5f);
    }

    private bool ApplyCardEffects(CardData card)
    {
        if (card == null || card.effects == null) return false;

        bool willMove = false;
        bool useMoveTarget = false;
        int moveSteps = 0;
        int moveTarget = -1;
        bool isJailMove = false;

        foreach (var eff in card.effects)
        {
            if (eff == null) continue;
            switch (eff.type)
            {
                case CardEffectType.Money:
                    currentIP += eff.value;
                    break;
                case CardEffectType.MoveSteps:
                    willMove = true;
                    moveSteps = eff.value;
                    break;
                case CardEffectType.MoveToTile:
                    willMove = true;
                    useMoveTarget = true;
                    moveTarget = eff.value;
                    break;
                case CardEffectType.GoToJail:
                    willMove = true;
                    useMoveTarget = true;
                    moveTarget = 10;
                    isJailMove = true;
                    break;
                case CardEffectType.GetOutOfJail:
                    getOutOfJailCards++;
                    break;
                case CardEffectType.SkipTurn:
                    skipNextTurn = true;
                    break;
                case CardEffectType.CollectFromEachPlayer:
                    CollectFromOthers(eff.value);
                    break;
                case CardEffectType.PayEachPlayer:
                    PayOthers(eff.value);
                    break;
                case CardEffectType.Custom:
                    CardEvents.RaiseCustom(eff.customKey, this);
                    break;
            }
        }

        if (GameUIManager.Instance != null)
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);

        if (willMove)
        {
            if (useMoveTarget)
            {
                if (isJailMove)
                {
                    if (getOutOfJailCards > 0) getOutOfJailCards--;
                    else skipNextTurn = true;
                    TeleportToTile(moveTarget);
                    return true;
                }
                return MoveToTile(moveTarget);
            }
            if (moveSteps != 0)
            {
                MoveSteps(moveSteps);
                return true;
            }
        }
        return false;
    }

    private void CollectFromOthers(int amount)
    {
        var all = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        foreach (var p in all)
        {
            if (p == null || p == this) continue;
            p.currentIP = Mathf.Max(0, p.currentIP - amount);
            currentIP += amount;
        }
        if (GameUIManager.Instance != null)
            GameUIManager.Instance.ShowNotification($"{playerName} collected {amount} IP from each player");
    }

    private void PayOthers(int amount)
    {
        var all = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        foreach (var p in all)
        {
            if (p == null || p == this) continue;
            p.currentIP += amount;
            currentIP -= amount;
        }
        if (currentIP < 0) currentIP = 0;
        if (GameUIManager.Instance != null)
            GameUIManager.Instance.ShowNotification($"{playerName} paid {amount} IP to each player");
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