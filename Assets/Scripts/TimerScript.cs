using System;
using TMPro;
using UnityEngine;

public class TimeScript : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI timerText;
    [SerializeField] private float remainingTime = 60f;

    public event Action OnTimeOut;

    private float defaultDuration;
    private bool isTimerRunning = false;
    private bool isTimeOut = false;

    void Awake()
    {
        defaultDuration = remainingTime > 0f ? remainingTime : 60f;
        HideTimer();
    }

    public void StartTimer(float duration = -1f)
    {
        remainingTime = duration > 0f ? duration : defaultDuration;
        isTimeOut = false;
        isTimerRunning = true;

        if (timerText != null)
        {
            timerText.color = Color.white;
            timerText.gameObject.SetActive(true);
        }

        UpdateTimerDisplay();
    }

    public void HideTimer()
    {
        isTimerRunning = false;
        if (timerText != null)
        {
            timerText.gameObject.SetActive(false);
        }
    }

    void Update()
    {
        if (!isTimerRunning || isTimeOut) return;

        if (remainingTime > 0f)
        {
            remainingTime -= Time.deltaTime;
            if (remainingTime < 0f) remainingTime = 0f;
            UpdateTimerDisplay();
        }
        else
        {
            remainingTime = 0f;
            isTimerRunning = false;
            isTimeOut = true;

            if (timerText != null)
            {
                timerText.color = Color.red;
            }
            UpdateTimerDisplay();

            HideTimer();
            OnTimeOut?.Invoke();
        }
    }

    private void UpdateTimerDisplay()
    {
        if (timerText == null) return;
        int minutes = Mathf.FloorToInt(remainingTime / 60f);
        int seconds = Mathf.FloorToInt(remainingTime % 60f);
        timerText.text = string.Format("{0:00}:{1:00}", minutes, seconds);
    }
}