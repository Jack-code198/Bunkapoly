using UnityEngine;

public class SimpleTreeSway : MonoBehaviour
{
    [Header("Sway Amplitude (Degrees)")]
    [SerializeField] private float maxAngleX = 0.8f;
    [SerializeField] private float maxAngleZ = 0.8f;

    [Header("Sway Speed & Phase")]
    [SerializeField] private float swaySpeed = 1.2f;
    [SerializeField] private float phaseOffset = 0f;

    private Quaternion initialLocalRotation;

    private void Awake()
    {
        // Store the initial local rotation so swaying stays relative to the tree's placed orientation
        initialLocalRotation = transform.localRotation;

        // Generate a subtle phase offset from world position if left at 0 so nearby trees don't sway in lockstep
        if (Mathf.Approximately(phaseOffset, 0f))
        {
            phaseOffset = transform.position.x * 0.37f + transform.position.z * 0.53f;
        }
    }

    private void Update()
    {
        // Compute gentle pitch (X) and roll (Z) oscillation over time
        float t = Time.time * swaySpeed + phaseOffset;
        float angleX = Mathf.Sin(t) * maxAngleX;
        float angleZ = Mathf.Cos(t * 0.85f) * maxAngleZ;

        // Apply rotation relative to initial local rotation without shifting the base position
        Quaternion swayRotation = Quaternion.Euler(angleX, 0f, angleZ);
        transform.localRotation = initialLocalRotation * swayRotation;
    }
}