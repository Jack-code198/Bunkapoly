using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    [Header("跟随目标 (把 idle 拖进来)")]
    public Transform target;

    [Header("视角偏移量 (调整这个就能改变视角)")]
    // X 左右偏移，Y 高度，Z 前后偏移 (负数代表在目标后面)
    public Vector3 offset = new Vector3(0f, 18f, -14f);

    [Header("平滑度")]
    public float smoothSpeed = 5f;

    void LateUpdate()
    {
        if (target == null) return;

        // 计算相机应该在的位置 (目标位置 + 偏移)
        Vector3 desiredPosition = target.position + offset;

        // 平滑移动过去，避免镜头生硬
        transform.position = Vector3.Lerp(transform.position, desiredPosition, smoothSpeed * Time.deltaTime);

        // 永远看向目标，并稍微往下压一点视线
        transform.LookAt(target.position + Vector3.up * 1f);
    }
}