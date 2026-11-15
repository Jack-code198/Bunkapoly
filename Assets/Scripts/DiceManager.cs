using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Camera References (拖入三个相机)")]
    public Camera mainCamera;
    public Camera diceCamera;
    public Camera followCamera;

    [Header("Audio")]
    public AudioClip diceRollSound;
    private AudioSource audioSource;

    [Header("UI & Player")]
    public TextMeshProUGUI promptText;
    public PlayerController playerController;

    [Header("Dice Drop Settings")]
    public float dropHeight = 15f;    // 下落高度
    public float maxHeightLimit = 20f;
    public float dropDownForce = 25f; // 高速砸下

    private bool isWaitingForInput = true;
    private bool isRolling = false;
    private bool isProcessingResult = false;
    private float rollTimer = 0f;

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
                    diceRigidbodies[i].interpolation = RigidbodyInterpolation.None;
                }
            }
        }

        SwitchCamera("Main");

        if (promptText != null) promptText.gameObject.SetActive(true);

        if (GameUIManager.Instance != null && GameUIManager.Instance.rollDiceButton != null)
        {
            GameUIManager.Instance.rollDiceButton.onClick.AddListener(OnRollDiceButtonClicked);
        }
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

        if (diceRigidbodies != null)
        {
            foreach (var rb in diceRigidbodies)
            {
                if (rb != null && rb.transform.position.y > maxHeightLimit)
                {
                    rb.transform.position = new Vector3(rb.transform.position.x, maxHeightLimit, rb.transform.position.z);
                    rb.linearVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
                }
            }
        }
    }

    public void OnRollDiceButtonClicked()
    {
        if (isWaitingForInput && !isProcessingResult)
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
        if (promptText != null) promptText.gameObject.SetActive(false);

        SwitchCamera("Dice");
        yield return null;

        // 🌟 核心：完全同步的重力落体，不再做任何物理叠加
        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null)
            {
                diceRigidbodies[i].isKinematic = true;

                // 让它们保持一点点距离，防止刚出生就物理爆炸
                float xOffset = i == 0 ? -0.8f : 0.8f;
                Vector3 targetSpawnPos = (spawnPoint != null)
                    ? new Vector3(spawnPoint.position.x + xOffset, dropHeight, spawnPoint.position.z)
                    : new Vector3(xOffset, dropHeight, 0);

                diceRigidbodies[i].transform.position = targetSpawnPos;
                diceRigidbodies[i].transform.rotation = Random.rotation;

                diceRigidbodies[i].isKinematic = false;

                // 给所有骰子赋予完全相同的向下速度，保证同步！
                diceRigidbodies[i].linearVelocity = Vector3.down * dropDownForce;

                // 🌟 关键：取消所有初始旋转，让它们直直地砸下去，落地后才开始翻滚
                diceRigidbodies[i].angularVelocity = Vector3.zero;

                // 落地时才给旋转力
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

        SwitchCamera("Follow");
        yield return null;

        if (playerController != null)
        {
            playerController.MoveSteps(totalStepCount);
            while (playerController.IsMoving) yield return null;
        }

        yield return new WaitForSeconds(0.2f);

        isProcessingResult = false;
        SetRollButtonVisible(false);
    }

    public void ReadyForNextTurn()
    {
        isWaitingForInput = true;
        isProcessingResult = false;
        SetRollButtonVisible(true);
        if (promptText != null) promptText.gameObject.SetActive(true);
        SwitchCamera("Main");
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

    private void SwitchCamera(string camType)
    {
        if (mainCamera != null) mainCamera.enabled = false;
        if (diceCamera != null) diceCamera.enabled = false;
        if (followCamera != null) followCamera.enabled = false;

        if (camType == "Main" && mainCamera != null) mainCamera.enabled = true;
        if (camType == "Dice" && diceCamera != null) diceCamera.enabled = true;
        if (camType == "Follow" && followCamera != null) followCamera.enabled = true;
    }

    private struct FaceMap { public Vector3 dir; public int val; }
}