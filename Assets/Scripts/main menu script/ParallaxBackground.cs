using UnityEngine;
using UnityEngine.InputSystem;

public class ParallaxBackground : MonoBehaviour
{
    // The amount of movement for the parallax effect
    public float moveModifier = 30f;

    // The speed at which the background moves towards the target position
    public float smoothSpeed = 5f;

    private Vector2 startPos;
    private RectTransform rectTransform;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        // Get the RectTransform component attached to this GameObject
        rectTransform = GetComponent<RectTransform>();
        startPos = rectTransform.anchoredPosition;
    }

    // Update is called once per frame
    void Update()
    {
        // Get the current mouse position in screen coordinates
        Vector2 mousePos = Mouse.current != null ? Mouse.current.position.ReadValue() : Vector2.zero;

        // Calculate the offset based on the mouse position relative to the screen size
        float offsetX = (mousePos.x / Screen.width) - 0.5f;
        float offsetY = (mousePos.y / Screen.height) - 0.5f;

        // Calculate the target position for the parallax effect
        Vector2 targetPos = startPos - new Vector2(offsetX * moveModifier, offsetY * moveModifier);
        rectTransform.anchoredPosition = Vector2.Lerp(rectTransform.anchoredPosition, targetPos, smoothSpeed * Time.deltaTime);
    }
}
