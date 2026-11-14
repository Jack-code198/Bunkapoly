using UnityEngine;
using UnityEngine.InputSystem;
using TMPro;

public class DiceRoller : MonoBehaviour
{
    private Rigidbody rb;
    private AudioSource audioSource;

    public Camera mainCamera;
    public Camera diceCamera;

    public AudioClip diceRollSound;
    public AudioClip bounceSound;

    public TextMeshProUGUI promptText;

    private bool isRolling = false;

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        rb = GetComponent<Rigidbody>();
        audioSource = GetComponent<AudioSource>();

        if (audioSource == null)
        {
            audioSource = gameObject.AddComponent<AudioSource>();
        }

        rb.isKinematic = true;

        if (promptText != null)
        {
            promptText.gameObject.SetActive(true);
        }

        //if (mainCamera != null) mainCamera.gameObject.SetActive(true);
        //if (diceCamera != null) diceCamera.gameObject.SetActive(false);
    }

    // Update is called once per frame
    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
        {
            ThrowDice();
        }
    }

    public void ThrowDice()
    {
        rb.isKinematic = false;
        rb.rotation = Random.rotation;

        Vector3 randomForce = new Vector3(Random.Range(-1f, 1f), Random.Range(5f, 8f), Random.Range(-1f, 1f));
        rb.AddForce(randomForce, ForceMode.Impulse);

        Vector3 randomTorque = new Vector3(Random.Range(50f, 200f), Random.Range(50f, 200f), Random.Range(50f, 200f));
        rb.AddTorque(randomTorque, ForceMode.Impulse);

        if (diceRollSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(diceRollSound);
        }

        if (promptText != null)
        {
            promptText.gameObject.SetActive(false);
        }

        if (mainCamera != null) mainCamera.gameObject.SetActive(false);
        if (diceCamera != null) diceCamera.gameObject.SetActive(true);
    }

    void OnCollisionEnter(Collision collision)
    {
        if (bounceSound != null && audioSource != null && collision.relativeVelocity.magnitude > 1.5f)
        {
           audioSource.PlayOneShot(bounceSound);
        }
    }
}
