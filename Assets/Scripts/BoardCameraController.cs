using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Cinemachine;

public class BoardCameraController : MonoBehaviour
{
    [Header("Cinemachine Cameras")]
    public CinemachineCamera vcamMain;
    public CinemachineCamera vcamDice;
    public CinemachineCamera[] vcamPlayers;

    [Header("Overview Orbit Settings")]
    public Transform orbitPivot;
    public float rotateSpeed = 50f;
    public Key toggleDiceViewKey = Key.C;

    private bool allowOrbit = true;
    private bool isManualDiceView = false;

    void Update()
    {
        if (!allowOrbit || vcamMain == null || Keyboard.current == null) return;

        if (Keyboard.current[toggleDiceViewKey].wasPressedThisFrame)
        {
            isManualDiceView = !isManualDiceView;
            SetCameraMode(isManualDiceView ? "Dice" : "Main", -1);
            return;
        }

        Vector3 pivotPos = orbitPivot != null ? orbitPivot.position : Vector3.zero;

        if (Mouse.current != null && Mouse.current.rightButton.isPressed)
        {
            float deltaX = Mouse.current.delta.x.ReadValue() * rotateSpeed * 0.1f * Time.deltaTime;
            vcamMain.transform.RotateAround(pivotPos, Vector3.up, -deltaX);
        }

        if (Keyboard.current.aKey.isPressed)
        {
            vcamMain.transform.RotateAround(pivotPos, Vector3.up, rotateSpeed * Time.deltaTime);
        }

        if (Keyboard.current.dKey.isPressed)
        {
            vcamMain.transform.RotateAround(pivotPos, Vector3.up, -rotateSpeed * Time.deltaTime);
        }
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
            allowOrbit = false;
            if (vcamDice != null) vcamDice.Priority = 20;
        }
        else if (mode == "PlayerFollow")
        {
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