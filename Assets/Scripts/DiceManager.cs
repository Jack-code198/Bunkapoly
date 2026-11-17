using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Cameras")]
    public Camera mainCamera;
    public Camera diceCamera;
    public Camera[] playerCameras;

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
        if (mainCamera != null) mainCamera.gameObject.SetActive(false);
        if (diceCamera != null) diceCamera.gameObject.SetActive(false);
        if (playerCameras != null)
        {
            foreach (var cam in playerCameras)
            {
                if (cam != null) cam.gameObject.SetActive(false);
            }
        }

        // 1. Only show the center turn message and all players IP panel when the Main Camera is active
        if (mode == "Main")
        {
            if (mainCamera != null) mainCamera.gameObject.SetActive(true);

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

                // Display the panel containing all players IP balances
                GameUIManager.Instance.ShowOtherPlayersIPPanel(allPlayers);
            }

            if (playerController.isBot)
            {
                StopAllCoroutines();
                StartCoroutine(BotAutoPlayRoutine());
            }
        }
        // 2. Automatically hide the center turn message and IP panel when switching to DiceCamera or PlayerFollow
        else
        {
            if (mode == "Dice")
            {
                if (diceCamera != null) diceCamera.gameObject.SetActive(true);
            }
            else if (mode == "PlayerFollow")
            {
                if (playerCameras != null && playerIdx >= 0 && playerIdx < playerCameras.Length && playerCameras[playerIdx] != null)
                {
                    playerCameras[playerIdx].gameObject.SetActive(true);
                }
                else
                {
                    if (mainCamera != null) mainCamera.gameObject.SetActive(true);
                }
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