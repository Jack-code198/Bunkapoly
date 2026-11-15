using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;
using System.Collections;

public class DiceManager : MonoBehaviour
{
    [Header("Dice References")]
    public Rigidbody[] diceRigidbodies;
    public Transform spawnPoint;

    [Header("Camera References (请拖入三个相机)")]
    public Camera mainCamera;    // 看全图
    public Camera diceCamera;    // 看骰子
    public Camera followCamera;  // 看小人 (idle的视角)

    [Header("Audio")]
    public AudioClip diceRollSound;
    private AudioSource audioSource;

    [Header("UI & Player")]
    public TextMeshProUGUI promptText;
    public PlayerController playerController;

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
                if (diceRigidbodies[i] != null) diceRigidbodies[i].isKinematic = true;
            }
        }

        // 游戏开始，默认开启全景相机，其余关闭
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

        // 🚨 切到骰子特写
        SwitchCamera("Dice");

        // 等待一帧，确保相机激活
        yield return null;

        for (int i = 0; i < diceRigidbodies.Length; i++)
        {
            if (diceRigidbodies[i] != null)
            {
                diceRigidbodies[i].isKinematic = true;
                // 骰子生成点强制加到中心附近，防止在墙外
                Vector3 targetSpawnPos = (spawnPoint != null) ? spawnPoint.position + new Vector3(i * 0.6f, 0, 0) : new Vector3(i * 0.6f, 2, 0);
                diceRigidbodies[i].transform.position = targetSpawnPos;
                diceRigidbodies[i].transform.rotation = Random.rotation;
                diceRigidbodies[i].isKinematic = false;

                // 清除速度
                diceRigidbodies[i].linearVelocity = Vector3.zero;
                diceRigidbodies[i].angularVelocity = Vector3.zero;

                // 给力（稍微减弱一点，防止冲破天花板）
                diceRigidbodies[i].AddForce(new Vector3(Random.Range(-0.5f, 0.5f), Random.Range(1.5f, 3f), Random.Range(-0.5f, 0.5f)), ForceMode.Impulse);
                diceRigidbodies[i].AddTorque(new Vector3(Random.Range(30f, 70f), Random.Range(30f, 70f), Random.Range(30f, 70f)), ForceMode.Impulse);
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

        // 🚨 骰子停下，小人开始走，切到跟随相机
        SwitchCamera("Follow");
        yield return null; // 等待一帧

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

        // 🚨 回合结束，切回全图主相机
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

    // 🌟 终极切换逻辑（带强行激活）
    private void SwitchCamera(string camType)
    {
        Debug.Log("📷 切换到: " + camType);

        // 先全部关掉
        if (mainCamera != null) mainCamera.enabled = false;
        if (diceCamera != null) diceCamera.enabled = false;
        if (followCamera != null) followCamera.enabled = false;

        // 开启需要的那个
        if (camType == "Main" && mainCamera != null) mainCamera.enabled = true;
        if (camType == "Dice" && diceCamera != null) diceCamera.enabled = true;
        if (camType == "Follow" && followCamera != null) followCamera.enabled = true;
    }

    private struct FaceMap { public Vector3 dir; public int val; }
}