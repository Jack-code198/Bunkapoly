using UnityEngine;
using UnityEngine.InputSystem; // 🌟 引入新版输入系统

public class CameraSwitcher : MonoBehaviour
{
    [Header("Camera References")]
    public Camera mainCamera; // 主视角（全景）
    public Camera diceCamera; // 骰子视角

    [Header("Rotation Settings")]
    public float rotateSpeed = 50f; // 旋转速度

    private bool isDiceView = false;

    void Start()
    {
        // 游戏开始时，默认显示全景视角
        SetView(false);
    }

    void Update()
    {
        // 如果没有键盘，直接返回
        if (Keyboard.current == null) return;

        // 切换视角 (C键)
        if (Keyboard.current.cKey.wasPressedThisFrame)
        {
            isDiceView = !isDiceView;
            SetView(isDiceView);
        }

        // 只在全景视角时，允许旋转看四周
        if (!isDiceView && mainCamera != null)
        {
            // 按住鼠标右键拖拽旋转
            if (Mouse.current != null && Mouse.current.rightButton.isPressed)
            {
                float h = Mouse.current.delta.x.ReadValue() * rotateSpeed * 0.1f * Time.deltaTime;
                mainCamera.transform.RotateAround(new Vector3(0, 0, 0), Vector3.up, -h);
            }

            // 按 A 和 D 键旋转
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