using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Header("Follow Target (drag in the idle object)")]
    public Transform target;

    [Header("View Offset (adjust this to change the angle)")]
    // X is left/right offset, Y is height, Z is front/back offset (negative means behind the target)
    public Vector3 offset = new Vector3(0f, 18f, -14f);

    [Header("Smoothness")]
    public float smoothSpeed = 5f;

    void LateUpdate()
    {
        if (target == null) return;

        // Calculate where the camera should be (target position + offset)
        Vector3 desiredPosition = target.position + offset;

        // Smoothly move there to avoid a jerky camera
        transform.position = Vector3.Lerp(transform.position, desiredPosition, smoothSpeed * Time.deltaTime);

        // Always look at the target, tilting the view down slightly
        transform.LookAt(target.position + Vector3.up * 1f);
    }
}