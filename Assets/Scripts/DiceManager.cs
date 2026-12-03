using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using System.Collections;

/// <summary>
/// Local presentation of the turn flow. The server (NetworkGameState) owns turn order, timers,
/// movement and rules. The player whose turn it is rolls the physics dice locally and reports the
/// two values; every client shows the result sprites and follows the moving piece.
/// </summary>
public class DiceManager : MonoBehaviour
{
    public static DiceManager Instance { get; private set; }

    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Camera Controller")]
    public BoardCameraController cameraController;

    [Header("Action UI To Hide Outside Main Camera")]
    public PlayerActionsAndTabUI playerActionsAndTabUI;

    [Header("Players (auto-filled by seat, kept for inspector compatibility)")]
    public PlayerController[] allPlayers;

    [Header("Audio")]
    public AudioClip diceRollSound;
    private AudioSource audioSource;

    [Header("Dice Drop Settings")]
    public float dropHeight = 15f;
    public float dropDownForce = 25f;

    [Header("Roll Dice Timer (display only; server enforces the limit)")]
    public TimeScript rollTime;
    public float rollTimeLimit = 60f;

    [Header("Dice Result Sprite Display")]
    public Sprite[] diceFaceSprites;
    public Image[] diceResultImages;

    private bool isRolling = false;
    private bool resultSent = false;
    private float diceRollElapsed = 0f;
    private int lastTimerTurn = -1;
    private Coroutine rollRoutine;
    private Coroutine resultRoutine;

    [HideInInspector] public PlayerController playerController;

    private struct FaceMap { public Vector3 dir; public int val; }

    private void Awake()
    {
        Instance = this;
    }

    private void OnEnable()
    {
        NetworkGameState.OnTurnStateChanged += HandleTurnState;
        NetworkGameState.OnRollStarted += HandleRollStarted;
        NetworkGameState.OnDiceRolled += HandleDiceRolled;
        NetworkGameState.OnMoveStarted += HandleMoveStarted;
        NetworkGameState.OnGameFinished += HandleGameFinished;
    }

    private void OnDisable()
    {
        NetworkGameState.OnTurnStateChanged -= HandleTurnState;
        NetworkGameState.OnRollStarted -= HandleRollStarted;
        NetworkGameState.OnDiceRolled -= HandleDiceRolled;
        NetworkGameState.OnMoveStarted -= HandleMoveStarted;
        NetworkGameState.OnGameFinished -= HandleGameFinished;
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        if (cameraController == null) cameraController = GetComponent<BoardCameraController>();
        if (playerActionsAndTabUI == null) playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();

        audioSource = GetComponent<AudioSource>();
        if (audioSource == null) audioSource = gameObject.AddComponent<AudioSource>();

        if (diceRigidbodies != null)
        {
            for (int i = 0; i < diceRigidbodies.Length; i++)
            {
                if (diceRigidbodies[i] == null) continue;
                diceRigidbodies[i].isKinematic = true;
                diceRigidbodies[i].collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            }
        }

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.onClick.RemoveAllListeners();
            GameUIManager.Instance.rollDiceButton.onClick.AddListener(OnRollDiceButtonClicked);
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(false);
        }

        if (rollTime != null) rollTime.HideTimer();
        HideDiceResults();
    }

    private void Update()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame && CanLocalRoll())
        {
            BeginLocalRoll();
        }

        if (isRolling && !resultSent)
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
                resultSent = true;
                StartCoroutine(ReadAndSubmitResult());
            }
        }
    }

    // ------------------------------------------------------------------
    //  Local rolling
    // ------------------------------------------------------------------
    private bool CanLocalRoll()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.GameEnded) return false;
        if (!gs.IsMyTurn || gs.Phase != NetworkGameState.PhaseWaitRoll) return false;
        if (isRolling || resultSent) return false;
        PlayerController pc = PlayerController.Local;
        return pc != null && !pc.IsMoving && !pc.isBot;
    }

    public void OnRollDiceButtonClicked()
    {
        if (CanLocalRoll()) BeginLocalRoll();
    }

    private void BeginLocalRoll()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        resultSent = false;
        isRolling = false;
        diceRollElapsed = 0f;

        gs.RequestRollStart();
        SetRollButtonVisible(false);
        if (rollTime != null) rollTime.HideTimer();

        if (rollRoutine != null) StopCoroutine(rollRoutine);
        rollRoutine = StartCoroutine(RollSequence());
    }

    private IEnumerator RollSequence()
    {
        ApplyCameraModeAndUI("Dice");
        yield return null;

        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] == null) continue;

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

        if (audioSource != null && diceRollSound != null) audioSource.PlayOneShot(diceRollSound);

        yield return new WaitForSeconds(0.5f);
        isRolling = true;
        rollRoutine = null;
    }

    private IEnumerator ReadAndSubmitResult()
    {
        yield return new WaitForSeconds(0.5f);

        int[] values = new int[2] { 1, 1 };
        for (int i = 0; i < 2 && diceRigidbodies != null && i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null) values[i] = GetDiceValue(diceRigidbodies[i].transform);
        }

        NetworkGameState gs = NetworkGameState.Instance;
        if (gs != null) gs.SubmitRoll(values[0], values[1]);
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

    // ------------------------------------------------------------------
    //  Server-driven events (run on every peer)
    // ------------------------------------------------------------------
    private void HandleTurnState(int seat, int phase)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null) return;

        playerController = gs.GetPlayer(seat);
        SyncAllPlayersArray(gs);

        if (phase == NetworkGameState.PhaseWaitRoll)
        {
            isRolling = false;
            resultSent = false;
            diceRollElapsed = 0f;
            if (rollRoutine != null) { StopCoroutine(rollRoutine); rollRoutine = null; }

            ApplyCameraModeAndUI("Main");
            SetRollButtonVisible(gs.IsMyTurn);

            if (rollTime != null)
            {
                if (lastTimerTurn != gs.TurnCounter)
                {
                    lastTimerTurn = gs.TurnCounter;
                    if (playerController != null && !playerController.isBot)
                        rollTime.StartTimer(gs.RollLimit > 0 ? gs.RollLimit : rollTimeLimit);
                    else
                        rollTime.HideTimer();
                }
            }
        }
        else
        {
            SetRollButtonVisible(false);
            if (rollTime != null) rollTime.HideTimer();
        }
    }

    private void SyncAllPlayersArray(NetworkGameState gs)
    {
        if (allPlayers == null || allPlayers.Length != NetworkGameState.MaxSeats)
            allPlayers = new PlayerController[NetworkGameState.MaxSeats];
        for (int i = 0; i < NetworkGameState.MaxSeats; i++) allPlayers[i] = gs.GetPlayer(i);
    }

    private void HandleRollStarted(int seat)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.IsMyTurn) return;

        if (GameUIManager.Instance != null)
            GameUIManager.Instance.SetCenterTurnMessage($"{gs.GetSeatName(seat)} is rolling...");
    }

    private void HandleDiceRolled(int seat, int d1, int d2)
    {
        isRolling = false;
        if (resultRoutine != null) StopCoroutine(resultRoutine);
        resultRoutine = StartCoroutine(ShowDiceResultsRoutine(d1, d2));
    }

    private IEnumerator ShowDiceResultsRoutine(int d1, int d2)
    {
        DisplayDiceResults(new int[] { d1, d2 });
        yield return new WaitForSeconds(1.2f);
        HideDiceResults();
        resultRoutine = null;
    }

    private void HandleMoveStarted(int seat, int steps)
    {
        ApplyCameraModeAndUI("PlayerFollow", seat);
    }

    private void HandleGameFinished(int winner, string reason)
    {
        SetRollButtonVisible(false);
        if (rollTime != null) rollTime.HideTimer();
    }

    // ------------------------------------------------------------------
    //  Camera + UI
    // ------------------------------------------------------------------
    private void ApplyCameraModeAndUI(string mode, int followSeat = -1)
    {
        NetworkGameState gs = NetworkGameState.Instance;
        int seat = followSeat >= 0 ? followSeat : (gs != null ? gs.CurrentSeat : 0);
        if (seat < 0) seat = 0;

        if (cameraController != null) cameraController.SetCameraMode(mode, seat);

        bool isMainCamera = mode == "Main";
        PlayerController local = PlayerController.Local;
        bool showButtons = isMainCamera && local != null && !local.isBot && !local.isBankrupt;
        SetActionButtonsVisible(showButtons);

        if (GameUIManager.Instance == null) return;
        GameUIManager.Instance.SetMainCameraMode(isMainCamera);

        if (isMainCamera && gs != null && playerController != null)
        {
            string label = gs.IsMyTurn
                ? $"Your Turn ({playerController.playerName})"
                : (playerController.isBot ? $"Turn: {playerController.playerName} (AI)" : $"Turn: {playerController.playerName}");
            GameUIManager.Instance.SetCenterTurnMessage(label);
            GameUIManager.Instance.ShowOtherPlayersIPPanel(allPlayers);
        }
        else if (!isMainCamera)
        {
            GameUIManager.Instance.HideCenterTurnMessage();
            GameUIManager.Instance.HideOtherPlayersIPPanel();
            GameUIManager.Instance.HideUpgradePanel();
        }
    }

    private void SetActionButtonsVisible(bool visible)
    {
        if (playerActionsAndTabUI == null) playerActionsAndTabUI = Object.FindAnyObjectByType<PlayerActionsAndTabUI>();
        if (playerActionsAndTabUI == null) return;

        if (playerActionsAndTabUI.propertiesButton != null)
            playerActionsAndTabUI.propertiesButton.gameObject.SetActive(visible);
        if (playerActionsAndTabUI.tradeButton != null)
            playerActionsAndTabUI.tradeButton.gameObject.SetActive(visible);

        if (!visible)
        {
            if (playerActionsAndTabUI.myPropertiesPanel != null) playerActionsAndTabUI.myPropertiesPanel.SetActive(false);
            if (playerActionsAndTabUI.tradePanel != null) playerActionsAndTabUI.tradePanel.SetActive(false);
        }
    }

    private void SetRollButtonVisible(bool visible)
    {
        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.gameObject.SetActive(visible);
            GameUIManager.Instance.SetRollButtonInteractable(visible);
        }
    }

    private void DisplayDiceResults(int[] diceValues)
    {
        if (diceResultImages == null || diceFaceSprites == null || diceFaceSprites.Length < 6) return;

        for (int i = 0; i < diceResultImages.Length; i++)
        {
            if (diceResultImages[i] == null) continue;
            if (i < diceValues.Length && diceValues[i] >= 1 && diceValues[i] <= 6)
            {
                diceResultImages[i].sprite = diceFaceSprites[diceValues[i] - 1];
                diceResultImages[i].gameObject.SetActive(true);
            }
            else
            {
                diceResultImages[i].gameObject.SetActive(false);
            }
        }
    }

    private void HideDiceResults()
    {
        if (diceResultImages == null) return;
        for (int i = 0; i < diceResultImages.Length; i++)
            if (diceResultImages[i] != null) diceResultImages[i].gameObject.SetActive(false);
    }

    /// <summary>Compatibility: turn order is server-driven now. Does nothing on clients.</summary>
    public void ReadyForNextTurn() { }

    /// <summary>Compatibility with old call sites.</summary>
    public void StartTurn() { }
}
