using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Cinemachine;

/// <summary>
/// Controls smooth spherical orbit/pitch, free right-click look, dice view toggle, and camera reset.
/// </summary>
public class BoardCameraController : MonoBehaviour
{
    [Header("Cinemachine Cameras")]
    public CinemachineCamera vcamMain;
    public CinemachineCamera vcamDice;
    public CinemachineCamera[] vcamPlayers;

    [Header("Overview Orbit & Pitch Settings")]
    public Transform orbitPivot;
    public float rotateSpeed = 60f;
    public float pitchSpeed = 45f;
    public float minPitchAngle = 15f;
    public float maxPitchAngle = 80f;

    [Header("Mouse Look Settings")]
    public float mouseSensitivityX = 0.15f;
    public float mouseSensitivityY = 0.12f;

    [Header("Hotkeys")]
    public Key toggleDiceViewKey = Key.C;
    public Key resetCameraKey = Key.R;

    private bool allowOrbit = true;
    private bool isManualDiceView = false;

    private Vector3 initialMainPos;
    private Quaternion initialMainRot;
    private bool hasSavedInitialMain = false;

    private float orbitDistance = 20f;
    private float currentYaw = 0f;
    private float currentPitch = 45f;
    private bool hasInitializedAngles = false;

    private void Awake()
    {
        SaveInitialMainTransform();
    }

    private void Start()
    {
        SaveInitialMainTransform();
        SyncAnglesFromCurrentCamera();
        SetCameraMode("Main", -1);
    }

    private void SaveInitialMainTransform()
    {
        if (vcamMain != null && !hasSavedInitialMain)
        {
            initialMainPos = vcamMain.transform.position;
            initialMainRot = vcamMain.transform.rotation;
            hasSavedInitialMain = true;
        }
    }

    private void SyncAnglesFromCurrentCamera()
    {
        if (vcamMain == null) return;

        Vector3 pivotPos = orbitPivot != null ? orbitPivot.position : Vector3.zero;
        Vector3 offset = vcamMain.transform.position - pivotPos;
        if (offset.sqrMagnitude < 0.0001f)
        {
            offset = new Vector3(0f, 15f, -15f);
        }

        orbitDistance = offset.magnitude;
        currentYaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;

        float horizontalDist = new Vector2(offset.x, offset.z).magnitude;
        currentPitch = Mathf.Clamp(
            Mathf.Atan2(offset.y, Mathf.Max(0.0001f, horizontalDist)) * Mathf.Rad2Deg,
            minPitchAngle,
            maxPitchAngle
        );

        hasInitializedAngles = true;
    }

    private void Update()
    {
        if (Keyboard.current == null) return;

        // Toggle between Main view and Dice view with C key
        if (Keyboard.current[toggleDiceViewKey].wasPressedThisFrame)
        {
            isManualDiceView = !isManualDiceView;
            SetCameraMode(isManualDiceView ? "Dice" : "Main", -1);
            return;
        }

        // Reset camera back to initial position and rotation
        if (Keyboard.current[resetCameraKey].wasPressedThisFrame)
        {
            ResetCameraView();
            return;
        }

        // Allow orbit and tilt only when Main view is active
        if (!allowOrbit || isManualDiceView || vcamMain == null) return;

        if (!hasInitializedAngles)
        {
            SyncAnglesFromCurrentCamera();
        }

        float yawDelta = 0f;
        float pitchDelta = 0f;

        // Keyboard A / D for horizontal orbit around pivot
        if (Keyboard.current.aKey.isPressed)
        {
            yawDelta += rotateSpeed * Time.deltaTime;
        }
        if (Keyboard.current.dKey.isPressed)
        {
            yawDelta -= rotateSpeed * Time.deltaTime;
        }

        // Keyboard W / S for smooth vertical pitch (up/down view angle)
        if (Keyboard.current.wKey.isPressed)
        {
            pitchDelta += pitchSpeed * Time.deltaTime;
        }
        if (Keyboard.current.sKey.isPressed)
        {
            pitchDelta -= pitchSpeed * Time.deltaTime;
        }

        // Right mouse button drag for free horizontal & vertical look
        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            Vector2 delta = Mouse.current.delta.ReadValue();
            yawDelta -= delta.x * mouseSensitivityX;
            pitchDelta -= delta.y * mouseSensitivityY;
        }

        if (Mathf.Abs(yawDelta) > 0.0001f || Mathf.Abs(pitchDelta) > 0.0001f)
        {
            currentYaw += yawDelta;
            currentPitch = Mathf.Clamp(currentPitch + pitchDelta, minPitchAngle, maxPitchAngle);
            ApplySphericalCameraPose();
        }
    }

    private void ApplySphericalCameraPose()
    {
        if (vcamMain == null) return;

        Vector3 pivotPos = orbitPivot != null ? orbitPivot.position : Vector3.zero;
        float pitchRad = currentPitch * Mathf.Deg2Rad;
        float yawRad = currentYaw * Mathf.Deg2Rad;

        float cosPitch = Mathf.Cos(pitchRad);
        float sinPitch = Mathf.Sin(pitchRad);
        float sinYaw = Mathf.Sin(yawRad);
        float cosYaw = Mathf.Cos(yawRad);

        Vector3 offset = new Vector3(
            orbitDistance * cosPitch * sinYaw,
            orbitDistance * sinPitch,
            orbitDistance * cosPitch * cosYaw
        );

        // Keep world up locked so pitching up/down never causes roll or spinning
        vcamMain.transform.position = pivotPos + offset;
        vcamMain.transform.LookAt(pivotPos, Vector3.up);
    }

    /// <summary>
    /// Resets the main camera back to its saved initial transform and returns to Main mode.
    /// </summary>
    public void ResetCameraView()
    {
        SaveInitialMainTransform();

        if (vcamMain != null && hasSavedInitialMain)
        {
            vcamMain.transform.SetPositionAndRotation(initialMainPos, initialMainRot);
        }

        SyncAnglesFromCurrentCamera();
        isManualDiceView = false;
        SetCameraMode("Main", -1);
    }

    public void SetCameraMode(string mode, int playerIndex)
    {
        if (vcamMain != null) vcamMain.Priority = 10;
        if (vcamDice != null) vcamDice.Priority = 10;

        if (vcamPlayers != null)
        {
            foreach (var cam in vcamPlayers)
            {
                if (cam != null) cam.Priority = 10;
            }
        }

        if (mode == "Main")
        {
            isManualDiceView = false;
            allowOrbit = true;
            if (vcamMain != null) vcamMain.Priority = 20;
        }
        else if (mode == "Dice")
        {
            isManualDiceView = true;
            allowOrbit = false;
            if (vcamDice != null) vcamDice.Priority = 20;
        }
        else if (mode == "PlayerFollow")
        {
            isManualDiceView = false;
            allowOrbit = false;
            if (vcamPlayers != null && playerIndex >= 0 && playerIndex < vcamPlayers.Length && vcamPlayers[playerIndex] != null)
            {
                vcamPlayers[playerIndex].Priority = 20;
            }
            else if (vcamMain != null)
            {
                vcamMain.Priority = 20;
            }
        }
    }
}