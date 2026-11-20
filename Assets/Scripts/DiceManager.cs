using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;
using Unity.Cinemachine;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Cinemachine Virtual Cameras")]
    public CinemachineCamera vcamMain;
    public CinemachineCamera vcamDice;
    public CinemachineCamera[] vcamPlayers;

    [Header("Players")]
    public PlayerController[] allPlayers;
    private int currentPlayerIndex = 0;

    [Header("Audio")]
    public AudioClip diceRollSound;
    private AudioSource audioSource;

    [Header("Dice Drop Settings")]
    public float dropHeight = 15f;
    public float dropDownForce = 25f;

    private bool isWaitingForInput = true;
    private bool isRolling = false;
    private bool isProcessingResult = false;
    private float rollTimer = 0f;

    [HideInInspector] public PlayerController playerController;

    void Start()
    {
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
            GameUIManager.Instance.rollDiceButton.onClick.AddListener(OnRollDiceButtonClicked);
        }

        if (allPlayers != null && allPlayers.Length > 0)
        {
            currentPlayerIndex = 0;
            if (GameUIManager.Instance != null)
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
            StartCoroutine(RollSequence());
        }

        if (isRolling)
        {
            rollTimer += Time.deltaTime;
            bool allStopped = true;
            foreach (var rb in diceRigidbodies)
            {
                if (rb != null && (rb.linearVelocity.magnitude > 0.1f || rb.angularVelocity.magnitude > 0.1f))
                {
                    allStopped = false;
                    break;
                }
            }

            if (allStopped || rollTimer > 5f)
            {
                isRolling = false;
                isProcessingResult = true;
                StartCoroutine(ProcessResultsAndMoveSequence());
            }
        }
    }

    public void StartTurn()
    {
        if (allPlayers.Length == 0) return;

        playerController = allPlayers[currentPlayerIndex];

        // =========================================================
        // INTEGRATED LOGIC: Skip turn if the player has the flag set
        // =========================================================
        if (playerController.skipNextTurn)
        {
            playerController.skipNextTurn = false;
            if (GameUIManager.Instance != null)
                GameUIManager.Instance.ShowNotification($"{playerController.playerName} skips a turn.");

            Invoke(nameof(ReadyForNextTurn), 1.5f);
            return;
        }
        // =========================================================

        if (GameUIManager.Instance != null)
        {
            if (playerController.isBot)
            {
                SetRollButtonVisible(false);
            }
            else
            {
                SetRollButtonVisible(true);
            }
        }

        isWaitingForInput = true;
        SwitchCamera("Main", currentPlayerIndex);
    }

    private IEnumerator BotAutoPlayRoutine()
    {
        yield return new WaitForSeconds(1.5f);
        if (playerController.isBot && isWaitingForInput)
        {
            StartCoroutine(RollSequence());
        }
    }

    public void OnRollDiceButtonClicked()
    {
        if (isWaitingForInput && !isProcessingResult && !playerController.isBot)
        {
            if (playerController != null && playerController.IsMoving) return;
            StartCoroutine(RollSequence());
        }
    }

    private IEnumerator RollSequence()
    {
        isWaitingForInput = false;
        isRolling = false;
        isProcessingResult = false;
        rollTimer = 0f;

        SetRollButtonVisible(false);
        SwitchCamera("Dice", currentPlayerIndex);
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

        SwitchCamera("PlayerFollow", currentPlayerIndex);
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
        // =========================================================
        // INTEGRATED LOGIC: Cancel pending invokes to prevent turn glitches
        // =========================================================
        CancelInvoke(nameof(ReadyForNextTurn));
        // =========================================================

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

        int bestValue = 2; float maxDot = -999f;
        foreach (var face in faces)
        {
            float dot = Vector3.Dot(diceTransform.TransformDirection(face.dir), Vector3.up);
            if (dot > maxDot) { maxDot = dot; bestValue = face.val; }
        }
        return bestValue;
    }

    private void SwitchCamera(string mode, int playerIdx)
    {
        // Reset all virtual camera priorities to a low baseline value
        if (vcamMain != null) vcamMain.Priority = 10;
        if (vcamDice != null) vcamDice.Priority = 10;
        if (vcamPlayers != null)
        {
            foreach (var cam in vcamPlayers)
            {
                if (cam != null) cam.Priority = 10;
            }
        }

        // Set the active camera priority higher (20) and manage UI state
        if (mode == "Main")
        {
            if (vcamMain != null) vcamMain.Priority = 20;

            if (GameUIManager.Instance != null)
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

            if (playerController.isBot)
            {
                StopAllCoroutines();
                StartCoroutine(BotAutoPlayRoutine());
            }
        }
        else if (mode == "Dice")
        {
            if (vcamDice != null) vcamDice.Priority = 20;

            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.HideCenterTurnMessage();
                GameUIManager.Instance.HideOtherPlayersIPPanel();
            }
        }
        else if (mode == "PlayerFollow")
        {
            if (vcamPlayers != null && playerIdx >= 0 && playerIdx < vcamPlayers.Length && vcamPlayers[playerIdx] != null)
            {
                vcamPlayers[playerIdx].Priority = 20;
            }
            else if (vcamMain != null)
            {
                vcamMain.Priority = 20;
            }

            if (GameUIManager.Instance != null)
            {
                GameUIManager.Instance.HideCenterTurnMessage();
                GameUIManager.Instance.HideOtherPlayersIPPanel();
            }
        }
    }

    private struct FaceMap { public Vector3 dir; public int val; }
}