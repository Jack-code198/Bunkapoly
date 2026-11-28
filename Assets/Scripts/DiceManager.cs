using UnityEngine;
using UnityEngine.InputSystem;
using System.Collections;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Camera Controller")]
    public BoardCameraController cameraController;

    [Header("Action UI To Hide Outside Main Camera")]
    public PlayerActionsAndTabUI playerActionsAndTabUI;

    [Header("Players")]
    public PlayerController[] allPlayers;
    private int currentPlayerIndex = 0;

    [Header("Audio")]
    public AudioClip diceRollSound;
    private AudioSource audioSource;

    [Header("Dice Drop Settings")]
    public float dropHeight = 15f;
    public float dropDownForce = 25f;

    [Header("Roll Dice Timer")]
    public TimeScript rollTime;
    public float rollTimeLimit = 60f;

    private bool isWaitingForInput = true;
    private bool isRolling = false;
    private bool isProcessingResult = false;
    private float diceRollElapsed = 0f;
    private Coroutine activeTurnRoutine;

    [HideInInspector] public PlayerController playerController;

    void Start()
    {
        if (cameraController == null)
        {
            cameraController = GetComponent<BoardCameraController>();
        }

        if (playerActionsAndTabUI == null)
        {
            playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();
        }

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();

        if (diceRigidbodies != null && diceRigidbodies.Length > 0)
        {
            for (int i = 0; i < diceRigidbodies.Length; i++)
            {
                if (diceRigidbodies[i] != null)
                {
                    diceRigidbodies[i].isKinematic = true;
                    diceRigidbodies[i].collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                }
            }
        }

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.onClick.RemoveAllListeners();
            GameUIManager.Instance.rollDiceButton.onClick.AddListener(OnRollDiceButtonClicked);
        }

        if (rollTime != null)
        {
            rollTime.OnTimeOut -= HandleRollTimeOut;
            rollTime.OnTimeOut += HandleRollTimeOut;
        }

        if (allPlayers != null && allPlayers.Length > 0)
        {
            currentPlayerIndex = 0;
            if (GameUIManager.Instance != null && allPlayers[0] != null)
            {
                GameUIManager.Instance.UpdateMyHUD(allPlayers[0].playerName, allPlayers[0].currentIP);
            }
            StartTurn();
        }
    }

    void Update()
    {
        if (playerController == null) return;

        if (isWaitingForInput && !isProcessingResult && !playerController.isBot && Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            if (playerController.IsMoving) return;
            StartTurnRoutine(RollSequence());
        }

        if (isRolling)
        {
            diceRollElapsed += Time.deltaTime;
            bool allStopped = true;
            foreach (var rb in diceRigidbodies)
            {
                if (rb != null && (rb.linearVelocity.magnitude > 0.1f || rb.angularVelocity.magnitude > 0.1f))
                {
                    allStopped = false;
                    break;
                }
            }

            if (allStopped || diceRollElapsed > 5f)
            {
                isRolling = false;
                isProcessingResult = true;
                StartTurnRoutine(ProcessResultsAndMoveSequence());
            }
        }
    }

    private void StartTurnRoutine(IEnumerator routine)
    {
        if (activeTurnRoutine != null)
        {
            StopCoroutine(activeTurnRoutine);
            activeTurnRoutine = null;
        }
        activeTurnRoutine = StartCoroutine(routine);
    }

    public void StartTurn()
    {
        if (allPlayers == null || allPlayers.Length == 0) return;

        isRolling = false;
        isProcessingResult = false;
        diceRollElapsed = 0f;

        playerController = allPlayers[currentPlayerIndex];
        if (playerController == null)
        {
            ReadyForNextTurn();
            return;
        }

        if (playerController.skipNextTurn)
        {
            playerController.skipNextTurn = false;
            if (GameUIManager.Instance != null)
                GameUIManager.Instance.ShowNotification($"{playerController.playerName} skips a turn.");

            Invoke(nameof(ReadyForNextTurn), 1.5f);
            return;
        }

        if (GameUIManager.Instance != null)
        {
            SetRollButtonVisible(!playerController.isBot);
        }

        isWaitingForInput = true;
        ApplyTurnStartCameraAndUI();

        if (rollTime != null && playerController != null && !playerController.isBot)
        {
            rollTime.StartTimer(rollTimeLimit);
        }
        else if (rollTime != null)
        {
            rollTime.HideTimer();
        }
    }

    private void ApplyCameraModeAndUI(string mode)
    {
        if (cameraController != null)
        {
            cameraController.SetCameraMode(mode, currentPlayerIndex);
        }

        bool isMainCamera = mode == "Main";
        bool showPlayerActionButtons = isMainCamera && playerController != null && !playerController.isBot;

        SetActionButtonsVisible(showPlayerActionButtons);

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.SetMainCameraMode(isMainCamera);

            if (isMainCamera && playerController != null)
            {
                if (playerController.isBot)
                {
                    GameUIManager.Instance.SetCenterTurnMessage($"Turn: {playerController.playerName} (AI)");
                }
                else
                {
                    GameUIManager.Instance.SetCenterTurnMessage($"Your Turn ({playerController.playerName})");
                }
                GameUIManager.Instance.ShowOtherPlayersIPPanel(allPlayers);
            }
            else
            {
                GameUIManager.Instance.HideCenterTurnMessage();
                GameUIManager.Instance.HideOtherPlayersIPPanel();
                GameUIManager.Instance.HideEventCard();
                GameUIManager.Instance.HideUpgradePanel();
            }
        }
    }

    private void SetActionButtonsVisible(bool visible)
    {
        if (playerActionsAndTabUI == null)
        {
            playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();
        }

        if (playerActionsAndTabUI == null) return;

        if (playerActionsAndTabUI.propertiesButton != null)
        {
            playerActionsAndTabUI.propertiesButton.gameObject.SetActive(visible);
        }

        if (playerActionsAndTabUI.tradeButton != null)
        {
            playerActionsAndTabUI.tradeButton.gameObject.SetActive(visible);
        }

        if (!visible)
        {
            if (playerActionsAndTabUI.myPropertiesPanel != null)
            {
                playerActionsAndTabUI.myPropertiesPanel.SetActive(false);
            }

            if (playerActionsAndTabUI.tradePanel != null)
            {
                playerActionsAndTabUI.tradePanel.SetActive(false);
            }
        }
    }

    private void ApplyTurnStartCameraAndUI()
    {
        ApplyCameraModeAndUI("Main");

        if (playerController != null && playerController.isBot)
        {
            StartTurnRoutine(BotAutoPlayRoutine());
        }
    }

    private IEnumerator BotAutoPlayRoutine()
    {
        yield return new WaitForSeconds(1.5f);
        if (playerController != null && playerController.isBot && isWaitingForInput && !isProcessingResult)
        {
            StartTurnRoutine(RollSequence());
        }
    }

    public void OnRollDiceButtonClicked()
    {
        if (isWaitingForInput && !isProcessingResult && playerController != null && !playerController.isBot)
        {
            if (playerController.IsMoving) return;
            StartTurnRoutine(RollSequence());
        }
    }

    private IEnumerator RollSequence()
    {
        isWaitingForInput = false;
        isRolling = false;
        isProcessingResult = false;
        diceRollElapsed = 0f;

        if (rollTime != null)
        {
            rollTime.HideTimer();
        }

        SetRollButtonVisible(false);
        ApplyCameraModeAndUI("Dice");

        yield return null;

        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null)
            {
                diceRigidbodies[i].isKinematic = true;

                float xOffset = i == 0 ? -0.8f : 0.8f;
                Vector3 targetSpawnPos = (spawnPoint != null)
                    ? new Vector3(spawnPoint.position.x + xOffset, dropHeight, spawnPoint.position.z)
                    : new Vector3(xOffset, dropHeight, 0);

                diceRigidbodies[i].transform.position = targetSpawnPos;
                diceRigidbodies[i].transform.rotation = Random.rotation;

                diceRigidbodies[i].isKinematic = false;
                diceRigidbodies[i].linearVelocity = Vector3.down * dropDownForce;
                diceRigidbodies[i].angularVelocity = Vector3.zero;

                diceRigidbodies[i].AddTorque(new Vector3(Random.Range(-10f, 10f), Random.Range(-10f, 10f), Random.Range(-10f, 10f)), ForceMode.Impulse);
            }
        }

        if (audioSource != null && diceRollSound != null) audioSource.PlayOneShot(diceRollSound);

        yield return new WaitForSeconds(0.5f);
        isRolling = true;
    }

    private IEnumerator ProcessResultsAndMoveSequence()
    {
        yield return new WaitForSeconds(0.5f);

        int totalStepCount = 0;
        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null) totalStepCount += GetDiceValue(diceRigidbodies[i].transform);
        }

        ApplyCameraModeAndUI("PlayerFollow");

        yield return null;

        if (playerController != null)
        {
            playerController.MoveSteps(totalStepCount);
            while (playerController.IsMoving) yield return null;
        }

        yield return new WaitForSeconds(0.2f);
        isProcessingResult = false;
    }

    public void ReadyForNextTurn()
    {
        CancelInvoke(nameof(ReadyForNextTurn));
        if (activeTurnRoutine != null)
        {
            StopCoroutine(activeTurnRoutine);
            activeTurnRoutine = null;
        }
        currentPlayerIndex = (currentPlayerIndex + 1) % allPlayers.Length;
        StartTurn();
    }

    private void SetRollButtonVisible(bool visible)
    {
        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(visible);
            GameUIManager.Instance.SetRollButtonInteractable(visible);
        }
    }

    private int GetDiceValue(Transform diceTransform)
    {
        FaceMap[] faces = new FaceMap[]
        {
            new FaceMap { dir = Vector3.up, val = 2 }, new FaceMap { dir = Vector3.down, val = 5 },
            new FaceMap { dir = Vector3.forward, val = 1 }, new FaceMap { dir = Vector3.back, val = 6 },
            new FaceMap { dir = Vector3.right, val = 4 }, new FaceMap { dir = Vector3.left, val = 3 }
        };

        int bestValue = 2;
        float maxDot = -999f;
        foreach (var face in faces)
        {
            float dot = Vector3.Dot(diceTransform.TransformDirection(face.dir), Vector3.up);
            if (dot > maxDot) { maxDot = dot; bestValue = face.val; }
        }
        return bestValue;
    }

    void OnDestroy()
    {
        if (rollTime != null)
        {
            rollTime.OnTimeOut -= HandleRollTimeOut;
        }
    }

    private void HandleRollTimeOut()
    {
        if (!isWaitingForInput || isRolling || isProcessingResult) return;
        if (playerController == null || playerController.isBot) return;

        isWaitingForInput = false;
        SetRollButtonVisible(false);
        SetActionButtonsVisible(false);

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.ShowNotification($"{playerController.playerName} ran out of time! Turn passed.");
        }

        StartTurnRoutine(TimeOutPassTurnRoutine());
    }

    private IEnumerator TimeOutPassTurnRoutine()
    {
        yield return new WaitForSeconds(1.5f);
        ReadyForNextTurn();
    }

    private struct FaceMap { public Vector3 dir; public int val; }
}