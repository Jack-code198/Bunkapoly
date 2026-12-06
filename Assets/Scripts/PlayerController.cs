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

    [Header("Audio")]
    public AudioSource audioSource;
    public AudioClip stepClip;

    private Animator animator;
    private Transform[] boardTiles;
    private bool isMoving = false;

    public bool IsMoving => isMoving;
    private bool canPlayStepSound = false;

    void Start()
    {
        animator = GetComponent<Animator>();
        if (animator == null) animator = GetComponentInChildren<Animator>();

        InitializeBoardPath();
        SetPlayerColor(playerColor);

        if (!isBot && GameUIManager.Instance != null)
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);

        if (audioSource == null) audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = GetComponentInChildren<AudioSource>();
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
        if (Time.timeScale == 0f) return;
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (isMoving || stepCount == 0) return;
        StartCoroutine(MoveMultipleStepsCoroutine(stepCount));
    }

    public bool MoveToTile(int targetIndex)
    {
        if (Time.timeScale == 0f) return false;
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (boardTiles == null || boardTiles.Length == 0) return false;
        int steps = (targetIndex - currentTileIndex + boardTiles.Length) % boardTiles.Length;
        if (steps == 0) return false;
        MoveSteps(steps);
        return true;
    }

    public void TeleportToTile(int targetIndex)
    {
        if (Time.timeScale == 0f) return;
        if (boardTiles == null || boardTiles.Length == 0 || boardTiles[0] == null) InitializeBoardPath();
        if (boardTiles == null || targetIndex < 0 || targetIndex >= boardTiles.Length) return;

        currentTileIndex = targetIndex;
        transform.position = GetTileTopPosition(boardTiles[targetIndex]);
        TriggerCurrentTileEvent();
    }

    private IEnumerator MoveMultipleStepsCoroutine(int stepCount)
    {
        isMoving = true;
        canPlayStepSound = true;
        if (animator != null) animator.SetBool("IsWalking", true);

        int direction = stepCount >= 0 ? 1 : -1;
        int steps = Mathf.Abs(stepCount);

        for(int step = 0; step < steps; step++)
        {
            if (Time.timeScale == 0f)
            {
                canPlayStepSound = false;
                isMoving = false;
                if (animator != null) animator.SetBool("IsWalking", false);
                yield break;
            }

            yield return StartCoroutine(MoveSingleStepCoroutine(direction));

            if (step == steps - 2)
            {
                canPlayStepSound = false;
            }

            if (step < steps - 1)
            {
                yield return new WaitForSeconds(0.1f);
            }
        }

        canPlayStepSound = false;
        if (animator != null) animator.SetBool("IsWalking", false);
        isMoving = false;

        if (Time.timeScale > 0f)
        {
            TriggerCurrentTileEvent();
        }
 }

    private IEnumerator MoveSingleStepCoroutine(int direction)
    {
        int totalTiles = boardTiles.Length;
        int nextTileIndex = (currentTileIndex + direction + totalTiles) % totalTiles;
        Transform targetTile = boardTiles[nextTileIndex];

        if (targetTile == null)
        {
            currentTileIndex = nextTileIndex;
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
            BottomRightEventLogUI.Log($"{playerName} passed START (+{salaryOnPassingStart} IP)", EventFeedCategory.General);
            if (!isBot && GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                GameUIManager.Instance.ShowNotification($"Passed START: +{salaryOnPassingStart} IP");
            }
            CheckVictory();
        }
}

    public bool PlayerHasMonopoly(string groupName)
    {
        if (string.IsNullOrEmpty(groupName)) return false;

        TileData[] allTiles = Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        int totalInGroup = 0;
        int ownedByPlayer = 0;

        foreach (var tile in allTiles)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding) continue;
            if (tile.colorGroup == groupName)
            {
                totalInGroup++;
                if (tile.ownerName == playerName)
                {
                    ownedByPlayer++;
                }
            }
        }
        return totalInGroup > 0 && totalInGroup == ownedByPlayer;
    }

    public void UnlockDistrictLevelOne(string groupName)
    {
        if (string.IsNullOrEmpty(groupName)) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        foreach (var tile in allTiles)
        {
            if (tile != null &&
                tile.tileType == TileType.CulturalBuilding &&
                tile.colorGroup == groupName &&
                tile.ownerName == playerName)
            {
                tile.UnlockLevelOneBuilding();
            }
        }
    }

    private void PayRentToOwner(string ownerName, int rentAmount)
    {
        currentIP -= rentAmount;
        BottomRightEventLogUI.LogPayment(playerName, ownerName, rentAmount, "Rent");

        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>(FindObjectsSortMode.None);
        foreach (var p in allPlayers)
        {
            if (p != null && p.playerName == ownerName)
            {
                p.currentIP += rentAmount;
                p.CheckVictory();
                break;
            }
        }

        if (!isBot && GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
        }

        CheckBankruptcy();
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
                        BottomRightEventLogUI.LogBuyProperty(playerName, tileData.tileName, tileData.purchaseCost);
                        if (PlayerHasMonopoly(tileData.colorGroup))
                        {
                            UnlockDistrictLevelOne(tileData.colorGroup);
                        }
                        CheckVictory();
                    }
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                else if (tileData.ownerName != playerName)
                {
                    int rent = tileData.GetCurrentRent();
                    PayRentToOwner(tileData.ownerName, rent);
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                else
                {
                    bool hasMonopoly = PlayerHasMonopoly(tileData.colorGroup);
                    int nextCost = tileData.GetNextUpgradeCost();
                    if (hasMonopoly && tileData.buildingLevel < 3 && currentIP >= nextCost)
                    {
                        currentIP -= nextCost;
                        tileData.UpgradeBuilding(playerColor);
                        BottomRightEventLogUI.LogUpgradeProperty(playerName, tileData.tileName, tileData.buildingLevel, nextCost);
                        CheckVictory();
                    }
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                return;
            }
            else if (tileData.tileType == TileType.ChanceOrCommunity ||
                     tileData.tileType == TileType.ChanceCard ||
                     tileData.tileType == TileType.CommunityChest)
            {
                TriggerCardForBot();
                return;
            }
            else if (tileData.tileType == TileType.CornerSpecial || tileData.tileType == TileType.CornerEvent)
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
                        GameUIManager.Instance.ShowEventCard(
                            tileData.tileName,
                            $"Cultural Building\nPurchase Cost: {tileData.purchaseCost} IP",
                            true,
                            true,
                            onConfirm: () =>
                            {
                                if (currentIP >= tileData.purchaseCost)
                                {
                                    currentIP -= tileData.purchaseCost;
                                    tileData.SetPropertyOwner(playerName, playerColor);
                                    BottomRightEventLogUI.LogBuyProperty(playerName, tileData.tileName, tileData.purchaseCost);
                                    if (PlayerHasMonopoly(tileData.colorGroup))
                                    {
                                        UnlockDistrictLevelOne(tileData.colorGroup);
                                    }
                                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                                    GameUIManager.Instance.ShowNotification($"Bought {tileData.tileName}!");
                                    CheckVictory();
                                }
                                else
                                {
                                    GameUIManager.Instance.ShowNotification($"Not enough IP to buy {tileData.tileName}.");
                                }
                                FinishTurnDirectly();
                            },
                            onCancel: () =>
                            {
                                FinishTurnDirectly();
                            }
                        );
                    }
                    else if (tileData.ownerName == playerName)
                    {
                        bool hasMonopoly = PlayerHasMonopoly(tileData.colorGroup);
                        int nextCost = tileData.GetNextUpgradeCost();

                        if (hasMonopoly && tileData.buildingLevel <= 0)
                        {
                            GameUIManager.Instance.ShowEventCard(
                                tileData.tileName,
                                $"Full District Owned!\nBuild Lv.1 Cost: {nextCost} IP",
                                true,
                                true,
                                onConfirm: () =>
                                {
                                    if (currentIP >= nextCost)
                                    {
                                        tileData.PurchaseBuildingAfterDistrictCompleted(this);
                                        BottomRightEventLogUI.LogUpgradeProperty(playerName, tileData.tileName, tileData.buildingLevel, nextCost);
                                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                                        CheckVictory();
                                    }
                                    FinishTurnDirectly();
                                },
                                onCancel: () =>
                                {
                                    FinishTurnDirectly();
                                }
                            );
                        }
                        else if (hasMonopoly && tileData.buildingLevel < 3)
                        {
                            GameUIManager.Instance.ShowEventCard(
                                tileData.tileName,
                                $"Full District Owned! Upgrade to Lv.{tileData.buildingLevel + 1}\nUpgrade Cost: {nextCost} IP",
                                true,
                                true,
                                onConfirm: () =>
                                {
                                    if (currentIP >= nextCost)
                                    {
                                        currentIP -= nextCost;
                                        tileData.UpgradeBuilding(playerColor);
                                        BottomRightEventLogUI.LogUpgradeProperty(playerName, tileData.tileName, tileData.buildingLevel, nextCost);
                                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                                        CheckVictory();
                                    }
                                    FinishTurnDirectly();
                                },
                                onCancel: () =>
                                {
                                    FinishTurnDirectly();
                                }
                            );
                        }
                        else if (!hasMonopoly)
                        {
                            GameUIManager.Instance.ShowEventCard(
                                tileData.tileName,
                                $"Your Property ({tileData.colorGroup})\nOwn the full district to unlock building & upgrades.",
                                false,
                                true,
                                onCancel: () => FinishTurnDirectly()
                            );
                        }
                        else
                        {
                            GameUIManager.Instance.ShowEventCard(
                                tileData.tileName,
                                "Max building level (Lv.3) reached.",
                                false,
                                true,
                                onCancel: () => FinishTurnDirectly()
                            );
                        }
                    }
                    else
                    {
                        int rent = tileData.GetCurrentRent();
                        GameUIManager.Instance.ShowEventCard(
                            tileData.tileName,
                            $"Owned by {tileData.ownerName}\nPay Rent: {rent} IP",
                            false,
                            true,
                            onCancel: () => FinishTurnDirectly()
                        );
                        PayRentToOwner(tileData.ownerName, rent);
                    }
                    break;

                case TileType.ChanceOrCommunity:
                case TileType.ChanceCard:
                case TileType.CommunityChest:
                    TriggerCardForHuman();
                    break;

                case TileType.CornerSpecial:
                case TileType.CornerEvent:
                    HandleCornerTileEffect(tileData, false);
                    break;

                default:
                    BottomRightEventLogUI.LogEvent(playerName, string.IsNullOrEmpty(tileData.tileName) ? "Board Event" : tileData.tileName);
                    GameUIManager.Instance.ShowEventCard(
                        string.IsNullOrEmpty(tileData.tileName) ? "Board Event" : tileData.tileName,
                        "Special board tile reached.",
                        false,
                        true,
                        onCancel: () => FinishTurnDirectly()
                    );
                    break;
            }
        }
        else
        {
            FinishTurnDirectly();
        }
    }

    private void HandleCornerTileEffect(TileData tileData, bool botMode)
    {
        string cornerTitle = string.IsNullOrEmpty(tileData.tileName) ? "CORNER EVENT" : tileData.tileName;
        BottomRightEventLogUI.LogEvent(playerName, cornerTitle);

        switch (tileData.cornerType)
        {
            case CornerSpecialType.Start:
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.ShowEventCard(
                        cornerTitle,
                        "Starting point of the heritage board.",
                        false,
                        true,
                        onCancel: () => FinishTurnDirectly()
                    );
                }
                else
                {
                    Invoke(nameof(FinishTurnDirectly), 1.0f);
                }
                break;

            case CornerSpecialType.HeritageInspection:
                currentIP -= tileData.inspectionPenaltyIP;
                skipNextTurn = true;
                BottomRightEventLogUI.LogPayment(playerName, "Heritage Inspection", tileData.inspectionPenaltyIP, cornerTitle);
                BottomRightEventLogUI.Log($"{playerName} will skip the next turn due to {cornerTitle}", EventFeedCategory.General);
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    GameUIManager.Instance.ShowEventCard(
                        cornerTitle,
                        $"Evaluation / Fine Zone\n-{tileData.inspectionPenaltyIP} IP\nSkip next turn!",
                        false,
                        true,
                        onCancel: () =>
                        {
                            CheckBankruptcy();
                            FinishTurnDirectly();
                        }
                    );
                }
                else
                {
                    if (GameUIManager.Instance != null)
                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    CheckBankruptcy();
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                break;

            case CornerSpecialType.HeritageCourier:
                if (botMode) TriggerCardForBot();
                else TriggerCardForHuman();
                break;

            case CornerSpecialType.ExpeditionRetreat:
                currentIP += tileData.retreatRewardIP;
                BottomRightEventLogUI.Log($"{playerName} gained +{tileData.retreatRewardIP} IP at {cornerTitle}", EventFeedCategory.General);
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    GameUIManager.Instance.ShowEventCard(
                        cornerTitle,
                        $"Study & Rest Zone\n+{tileData.retreatRewardIP} IP",
                        false,
                        true,
                        onCancel: () =>
                        {
                            CheckVictory();
                            FinishTurnDirectly();
                        }
                    );
                }
                else
                {
                    if (GameUIManager.Instance != null)
                        GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                    CheckVictory();
                    Invoke(nameof(FinishTurnDirectly), 1.5f);
                }
                break;

            default:
                if (!botMode && GameUIManager.Instance != null)
                {
                    GameUIManager.Instance.ShowEventCard(
                        cornerTitle,
                        "Corner Event triggered!",
                        false,
                        true,
                        onCancel: () => FinishTurnDirectly()
                    );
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
            BottomRightEventLogUI.LogEvent(playerName, "Fate Card (+150 IP)");
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                GameUIManager.Instance.ShowNotification("Fate smiles: +150 IP");
            }
            CheckVictory();
            FinishTurnDirectly();
            return;
        }

        CardData card = CardDeckManager.Instance.Draw(DeckForTile(currentTileIndex));
        if (card == null) { FinishTurnDirectly(); return; }

        BottomRightEventLogUI.LogEvent(playerName, card.title);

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
            BottomRightEventLogUI.LogEvent(playerName, "Card Event");
            Invoke(nameof(FinishTurnDirectly), 1.5f);
            return;
        }

        CardData card = CardDeckManager.Instance.Draw(DeckForTile(currentTileIndex));
        if (card == null) { Invoke(nameof(FinishTurnDirectly), 1.5f); return; }

        BottomRightEventLogUI.LogEvent(playerName, card.title);

        CardEventUI.Instance.ShowCard(card, () =>
        {
            bool moved = ApplyCardEffects(card);
            if (!moved)
            {
                CheckBankruptcy();
                CheckVictory();
                Invoke(nameof(FinishTurnDirectly), 1.5f);
            }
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
                    if (eff.value < 0)
                        BottomRightEventLogUI.LogPayment(playerName, "Card Penalty", Mathf.Abs(eff.value), card.title);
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

        CheckBankruptcy();
        CheckVictory();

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
            BottomRightEventLogUI.LogPayment(p.playerName, playerName, amount, "Collected");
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
            p.CheckVictory();
            currentIP -= amount;
            BottomRightEventLogUI.LogPayment(playerName, p.playerName, amount, "Card Payment");
        }
        if (GameUIManager.Instance != null)
            GameUIManager.Instance.ShowNotification($"{playerName} paid {amount} IP to each player");
    }

    private void FinishTurnDirectly()
    {
        if (Time.timeScale == 0f) return;

        if (isBot && TradeManager.Instance != null)
        {
            TradeManager.Instance.TryBotInitiateTrade(this);
        }

        DiceManager diceManager = Object.FindAnyObjectByType<DiceManager>();
        if (diceManager != null) diceManager.ReadyForNextTurn();
    }

    public void CheckBankruptcy()
    {
        if (currentIP <= 0)
        {
            currentIP = 0;
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.UpdatePlayerHUD(playerName, currentIP);
                GameUIManager.Instance.ShowNotification($"Game Over: {playerName} is bankrupt!");
            }

            if (PlayerActionsAndTabUI.Instance != null)
            {
                PlayerActionsAndTabUI.Instance.CheckGameWinLoseConditions();
            }

            Time.timeScale = 0f;
        }
    }

    public void CheckVictory()
    {
        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.CheckGameWinLoseConditions();
        }
        else if (currentIP >= 4000)
        {
            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.ShowNotification($"{playerName} Wins: Reached 4,000 IP!");
            }
            Time.timeScale = 0f;
        }
    }

    public void PlayStepSound()
    {
        if (!canPlayStepSound) return;
        if (audioSource == null || stepClip == null) return;
        audioSource.PlayOneShot(stepClip);
    }
}
