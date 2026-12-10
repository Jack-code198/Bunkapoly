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

    [Header("Dice View Orbit")]
    public Transform diceOrbitPivot;

    [Header("Follow Camera Adjust")]
    public float followRotateSpeed = 25f;
    public float followPitchSpeed = 15f;
    public float followMouseSensX = 0.05f;
    public float followMouseSensY = 0.04f;
    public float followMinPitch = 25f;
    public float followMaxPitch = 55f;
    public float followMinDist = 5f;
    public float followMaxDist = 9f;

    [Header("Overview Orbit & Pitch Settings")]
    public Transform orbitPivot;
    public float rotateSpeed = 60f;
    public float pitchSpeed = 45f;
    public float minPitchAngle = 15f;
    public float maxPitchAngle = 80f;

    [Header("Mouse Look Settings")]
    public float mouseSensitivityX = 0.15f;
    public float mouseSensitivityY = 0.12f;

    [Header("Stay out of buildings (no colliders needed)")]
    [Tooltip("ON: every view (main, dice, player follow) is kept out of pagodas, torii, houses and the players' buildings, using their mesh boxes. Nothing to set up.")]
    public bool keepOutOfBuildings = true;
    [Tooltip("Gap kept between the camera and a building (metres).")]
    public float buildingPadding = 0.25f;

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

    private string currentMode = "Main";
    private int currentPlayerIndex = -1;
    private Vector3 followYawPitch = new Vector3(0, 0, 0);

    private void Awake()
    {
        SaveInitialMainTransform();
    }

    private void Start()
    {
        if (keepOutOfBuildings)
        {
            BoardCameraGuard.Padding = buildingPadding;
            AddGuard(vcamMain, orbitPivot);
            AddGuard(vcamDice, diceOrbitPivot);
            if (vcamPlayers != null) foreach (CinemachineCamera c in vcamPlayers) AddGuard(c, null);
        }
        SaveInitialMainTransform();
        SyncAnglesFromCurrentCamera();
        SetCameraMode("Main", -1);
    }

    private static void AddGuard(CinemachineCamera cam, Transform pivot)
    {
        if (cam == null) return;
        BoardCameraGuard g = cam.GetComponent<BoardCameraGuard>();
        if (g == null) g = cam.gameObject.AddComponent<BoardCameraGuard>();
        g.pivot = pivot;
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

        if (currentMode == "PlayerFollow" || currentMode == "Dice")
        {
            AdjustActiveVcamByInput();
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
        currentMode = mode;
        currentPlayerIndex = playerIndex;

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

    private void AdjustActiveVcamByInput()
    {
        bool isDice = currentMode == "Dice";
        float rs = isDice ? rotateSpeed : followRotateSpeed;
        float ps = isDice ? pitchSpeed : followPitchSpeed;
        float sx = isDice ? mouseSensitivityX : followMouseSensX;
        float sy = isDice ? mouseSensitivityY : followMouseSensY;
        float minP = isDice ? minPitchAngle : followMinPitch;
        float maxP = isDice ? maxPitchAngle : followMaxPitch;

        float yawDelta = 0f, pitchDelta = 0f;
        if (Keyboard.current.aKey.isPressed) yawDelta += rs * Time.deltaTime;
        if (Keyboard.current.dKey.isPressed) yawDelta -= rs * Time.deltaTime;
        if (Keyboard.current.wKey.isPressed) pitchDelta += ps * Time.deltaTime;
        if (Keyboard.current.sKey.isPressed) pitchDelta -= ps * Time.deltaTime;
        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            Vector2 d = Mouse.current.delta.ReadValue();
            yawDelta -= d.x * sx;
            pitchDelta -= d.y * sy;
        }
        if (Mathf.Abs(yawDelta) < 0.0001f && Mathf.Abs(pitchDelta) < 0.0001f) return;

        if (isDice)
        {
            if (vcamDice == null || diceOrbitPivot == null) return;
            Vector3 pivot = diceOrbitPivot.position;
            Vector3 off = vcamDice.transform.position - pivot;
            float dist = off.magnitude;
            float yaw = Mathf.Atan2(off.x, off.z) * Mathf.Rad2Deg + yawDelta;
            float horiz = new Vector2(off.x, off.z).magnitude;
            float pitch = Mathf.Atan2(off.y, Mathf.Max(0.0001f, horiz)) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch + pitchDelta, minP, maxP);
            float pr = pitch * Mathf.Deg2Rad, yr = yaw * Mathf.Deg2Rad;
            vcamDice.transform.position = pivot + new Vector3(
                dist * Mathf.Cos(pr) * Mathf.Sin(yr),
                dist * Mathf.Sin(pr),
                dist * Mathf.Cos(pr) * Mathf.Cos(yr));
            vcamDice.transform.LookAt(pivot, Vector3.up);
            return;
        }

        CinemachineCamera cam = (vcamPlayers != null && currentPlayerIndex >= 0 && currentPlayerIndex < vcamPlayers.Length)
            ? vcamPlayers[currentPlayerIndex] : null;
        if (cam == null) return;
        var follow = cam.GetComponent<CinemachineFollow>();
        if (follow == null) return;

        Vector3 o = follow.FollowOffset;
        float dd = Mathf.Clamp(o.magnitude, followMinDist, followMaxDist);
        float yw = Mathf.Atan2(o.x, o.z) * Mathf.Rad2Deg + yawDelta;
        float hz = new Vector2(o.x, o.z).magnitude;
        float pt = Mathf.Atan2(o.y, Mathf.Max(0.0001f, hz)) * Mathf.Rad2Deg;
        pt = Mathf.Clamp(pt + pitchDelta, minP, maxP);
        float p2 = pt * Mathf.Deg2Rad, y2 = yw * Mathf.Deg2Rad;
        follow.FollowOffset = new Vector3(dd * Mathf.Cos(p2) * Mathf.Sin(y2), dd * Mathf.Sin(p2), dd * Mathf.Cos(p2) * Mathf.Cos(y2));
    }
}