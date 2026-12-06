using UnityEngine;
using UnityEngine.UI;

/// <summary>Surrender button. Sends a request; the server eliminates the seat, clears its tiles and ends the match if needed.</summary>
public class PlayerSurrenderController : MonoBehaviour
{
    [Tooltip("UI Button that triggers the surrender action when clicked.")]
    public Button surrenderButton;

    private void Awake()
    {
        if (surrenderButton == null) surrenderButton = GetComponent<Button>();

        if (surrenderButton != null)
        {
            surrenderButton.onClick.RemoveAllListeners();
            surrenderButton.onClick.AddListener(OnSurrenderClicked);
        }
    }

    public void OnSurrenderClicked()
    {
        NetworkGameState gs = NetworkGameState.Instance;
        if (gs == null || gs.GameEnded || gs.LocalSeat < 0 || gs.IsBankrupt(gs.LocalSeat)) return;
        gs.RequestSurrender();
    }
}
