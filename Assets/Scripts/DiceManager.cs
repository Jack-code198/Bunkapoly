using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;

    [Header("Spawn Settings")]
    public Transform spawnPoint;

    [Header("Camera References")]
    public Camera mainCamera;
    public Camera diceCamera;

    [Header("Audio Clips")]
    public AudioClip diceRollSound;
    public AudioClip bounceSound;
    private AudioSource audioSource;

    [Header("UI & Character References")]
    public TextMeshProUGUI promptText;
    public PlayerController playerController;

    private bool isWaitingForInput = true;
    private bool isRolling = false;
    private bool isProcessingResult = false;
    private Vector3[] fallbackPositions;

    public struct FaceMap
    {
        public Vector3 dir;
        public int val;
        public string dirName;
    }

    void Start()
    {
        audioSource = GetComponent<AudioSource>();
        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }

        if (diceRigidbodies != null && diceRigidbodies.Length > 0)
        {
            fallbackPositions = new Vector3[diceRigidbodies.Length];
            for (int i = 0; i < diceRigidbodies.Length; i++)
            {
                if (diceRigidbodies[i] != null)
                {
                    fallbackPositions[i] = diceRigidbodies[i].transform.position;
                    diceRigidbodies[i].isKinematic = true;
                }
            }
        }

        SetCameraState(isDiceView: true);
        if (promptText != null) promptText.gameObject.SetActive(true);
    }

    void Update()
    {
        if (isWaitingForInput && !isProcessingResult && Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            if (playerController != null && playerController.IsMoving) return;
            StartCoroutine(RollSequence());
        }

        if (isRolling)
        {
            bool allStopped = true;
            foreach (var rb in diceRigidbodies)
            {
                if (rb != null && (rb.linearVelocity.magnitude > 0.03f || rb.angularVelocity.magnitude > 0.03f))
                {
                    allStopped = false;
                    break;
                }
            }

            if (allStopped)
            {
                isRolling = false;
                isProcessingResult = true;
                StartCoroutine(ProcessResultsAndMoveSequence());
            }
        }
    }

    private IEnumerator RollSequence()
    {
        isWaitingForInput = false;
        isRolling = false;
        isProcessingResult = false;

        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null)
            {
                diceRigidbodies[i].isKinematic = true;

                Vector3 targetSpawnPos = (spawnPoint != null) ? spawnPoint.position + new Vector3(i * 0.6f, 0, 0) : fallbackPositions[i];

                diceRigidbodies[i].transform.position = targetSpawnPos;
                diceRigidbodies[i].transform.rotation = Random.rotation;

                diceRigidbodies[i].isKinematic = false;
                diceRigidbodies[i].linearVelocity = Vector3.zero;
                diceRigidbodies[i].angularVelocity = Vector3.zero;

                Vector3 randomForce = new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(2.0f, 3.5f), Random.Range(-0.4f, 0.4f));
                diceRigidbodies[i].AddForce(randomForce, ForceMode.Impulse);

                Vector3 randomTorque = new Vector3(Random.Range(30f, 60f), Random.Range(30f, 60f), Random.Range(30f, 60f));
                diceRigidbodies[i].AddTorque(randomTorque, ForceMode.Impulse);
            }
        }

        if (audioSource != null && diceRollSound != null)
        {
            audioSource.PlayOneShot(diceRollSound);
        }

        if (promptText != null) promptText.gameObject.SetActive(false);
        SetCameraState(isDiceView: true);

        yield return new WaitForSeconds(0.6f);
        isRolling = true;
    }

    private IEnumerator ProcessResultsAndMoveSequence()
    {
        yield return new WaitForSeconds(0.4f);

        int totalStepCount = 0;

        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null)
            {
                int dieValue = GetDiceValue(diceRigidbodies[i].transform, diceRigidbodies[i].gameObject.name);
                totalStepCount += dieValue;
            }
        }

        Debug.Log($"<color=yellow>[Dice Manager]</color> Total Combined Steps to Walk: <b>{totalStepCount}</b>");

        // ⚡ 优化：将原本的 2.5 秒缩短到 1.0 秒，让游戏节奏更快更爽快
        yield return new WaitForSeconds(1.0f);

        SetCameraState(isDiceView: false);
        if (promptText != null) promptText.gameObject.SetActive(false);

        if (playerController != null)
        {
            playerController.MoveSteps(totalStepCount);

            while (playerController.IsMoving)
            {
                yield return null;
            }
        }
        else
        {
            Debug.LogError("DiceManager: PlayerController reference is missing!");
        }

        yield return new WaitForSeconds(0.3f);

        SetCameraState(isDiceView: true);
        if (promptText != null) promptText.gameObject.SetActive(true);

        isProcessingResult = false;
        isWaitingForInput = true;
    }

    private int GetDiceValue(Transform diceTransform, string diceName)
    {
        // 已经换上了你刚刚调好的精准 FaceMap 映射
        FaceMap[] faces = new FaceMap[]
        {
            new FaceMap { dir = Vector3.up,    val = 2, dirName = "Up (+Y)" },
            new FaceMap { dir = Vector3.down,  val = 5, dirName = "Down (-Y)" },
            new FaceMap { dir = Vector3.forward, val = 1, dirName = "Forward (+Z)" },
            new FaceMap { dir = Vector3.back,    val = 6, dirName = "Back (-Z)" },
            new FaceMap { dir = Vector3.right,   val = 4, dirName = "Right (+X)" },
            new FaceMap { dir = Vector3.left,    val = 3, dirName = "Left (-X)" }
        };

        int bestValue = 2;
        string bestDirName = "";
        float maxDot = -999f;

        foreach (var face in faces)
        {
            Vector3 worldDir = diceTransform.TransformDirection(face.dir);
            float dot = Vector3.Dot(worldDir, Vector3.up);

            if (dot > maxDot)
            {
                maxDot = dot;
                bestValue = face.val;
                bestDirName = face.dirName;
            }
        }

        Debug.Log($"<color=cyan>[Dice Calibration]</color> {diceName} -> Winning Axis: <b>{bestDirName}</b> assigned Value: <b>{bestValue}</b>");
        return bestValue;
    }

    private void SetCameraState(bool isDiceView)
    {
        if (diceCamera != null) diceCamera.gameObject.SetActive(isDiceView);
        if (mainCamera != null) mainCamera.gameObject.SetActive(!isDiceView);
    }
}