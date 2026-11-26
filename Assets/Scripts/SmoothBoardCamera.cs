using UnityEngine;

public class SmoothBoardCamera : MonoBehaviour
{
    public Transform targetPlayer;
    public Transform[] playerTargets;
    public Vector3 offset = new Vector3(0f, 12f, -8f);
    public float smoothTime = 0.25f;
    public Vector3 lookAtOffset = Vector3.zero;
    public bool lookAtTarget = true;

    private Vector3 currentVelocity;
    private int currentIndex = 0;

    private void Awake()
    {
        if (targetPlayer == null && playerTargets != null && playerTargets.Length > 0)
        {
            targetPlayer = playerTargets[0];
        }
    }

    private void LateUpdate()
    {
        Transform activeTarget = GetCurrentTarget();
        if (activeTarget == null) return;

        Vector3 desiredPosition = activeTarget.position + offset;
        transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref currentVelocity, smoothTime);

        if (lookAtTarget)
        {
            transform.LookAt(activeTarget.position + lookAtOffset);
        }
    }

    private Transform GetCurrentTarget()
    {
        if (targetPlayer != null) return targetPlayer;
        if (playerTargets != null && playerTargets.Length > 0)
        {
            currentIndex = Mathf.Clamp(currentIndex, 0, playerTargets.Length - 1);
            return playerTargets[currentIndex];
        }
        return null;
    }

    public void SetTarget(Transform newTarget)
    {
        targetPlayer = newTarget;
        if (playerTargets != null)
        {
            for (int i = 0; i < playerTargets.Length; i++)
            {
                if (playerTargets[i] == newTarget)
                {
                    currentIndex = i;
                    break;
                }
            }
        }
    }

    public void SetTargetByIndex(int index)
    {
        if (playerTargets == null || playerTargets.Length == 0) return;
        currentIndex = ((index % playerTargets.Length) + playerTargets.Length) % playerTargets.Length;
        targetPlayer = playerTargets[currentIndex];
    }

    public void CycleNextTarget()
    {
        if (playerTargets == null || playerTargets.Length == 0) return;
        currentIndex = (currentIndex + 1) % playerTargets.Length;
        targetPlayer = playerTargets[currentIndex];
    }
}