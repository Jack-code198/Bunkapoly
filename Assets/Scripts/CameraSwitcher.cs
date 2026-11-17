using UnityEngine;
using UnityEngine.InputSystem; // Import the new Input System

public class CameraSwitcher : MonoBehaviour
{
    [Header("Camera References")]
    public Camera mainCamera; // Main view (overview)
    public Camera diceCamera; // Dice view

    [Header("Rotation Settings")]
    public float rotateSpeed = 50f; // Rotation speed

    private bool isDiceView = false;

    void Start()
    {
        // Default to the overview view at game start
        SetView(false);
    }

    void Update()
    {
        // If there is no keyboard, return immediately
        if (Keyboard.current == null) return;

        // Switch view (C key)
        if (Keyboard.current.cKey.wasPressedThisFrame)
        {
            isDiceView = !isDiceView;
            SetView(isDiceView);
        }

        // Only allow rotating around in the overview view
        if (!isDiceView && mainCamera != null)
        {
            // Hold right mouse button and drag to rotate
            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                float h = Mouse.current.delta.x.ReadValue() * rotateSpeed * 0.1f * Time.deltaTime;
                mainCamera.transform.RotateAround(new Vector3(0, 0, 0), Vector3.up, -h);
            }

            // Rotate with A and D keys
            if (Keyboard.current.aKey.isPressed)
            {
                mainCamera.transform.RotateAround(new Vector3(0, 0, 0), Vector3.up, rotateSpeed * Time.deltaTime);
            }
            if (Keyboard.current.dKey.isPressed)
            {
                mainCamera.transform.RotateAround(new Vector3(0, 0, 0), Vector3.up, -rotateSpeed * Time.deltaTime);
            }
        }
    }

    public void SetView(bool diceView)
    {
        if (mainCamera != null) mainCamera.gameObject.SetActive(!diceView);
        if (diceCamera != null) diceCamera.gameObject.SetActive(diceView);
    }
}