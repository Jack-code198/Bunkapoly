using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Handles the player surrender button flow, resets player resources,
/// logs/notifies the event, and triggers the lose/bankruptcy sequence.
/// </summary>
public class PlayerSurrenderController : MonoBehaviour
{
    [Tooltip("UI Button that triggers the surrender action when clicked.")]
    public Button surrenderButton;

    private void Awake()
    {
        // Fallback to a Button component on the same GameObject if not assigned in the Inspector
        if (surrenderButton == null)
        {
            surrenderButton = GetComponent<Button>();
        }

        // Prevent duplicate listeners and bind the click handler
        if (surrenderButton != null)
        {
            surrenderButton.onClick.RemoveAllListeners();
            surrenderButton.onClick.AddListener(OnSurrenderClicked);
        }
    }

    /// <summary>
    /// Executes surrender logic for the local human player.
    /// </summary>
    public void OnSurrenderClicked()
    {
        PlayerController me = FindLocalPlayer();
        if (me == null) return;

        // Zero out the surrendering player's Inspiration Points (IP)
        me.currentIP = 0;

        // Refresh HUD and show an on-screen surrender notification
        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(me.playerName, 0);
            GameUIManager.Instance.ShowNotification($"{me.playerName} surrendered!");
        }

        // Append the surrender event to the bottom-right event feed
        BottomRightEventLogUI.Log($"{me.playerName} surrendered.", EventFeedCategory.General);

        // Trigger the Lose condition (clear owned properties and show the YOU LOSE summary card)
        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.SurrenderPlayer(me);
        }
        else
        {
            // Fallback directly to bankruptcy check if the action/tab UI controller is absent
            me.CheckBankruptcy();
        }
    }

    /// <summary>
    /// Resolves the local human player ("Me" or first non-bot player), falling back to the first player found.
    /// </summary>
    private PlayerController FindLocalPlayer()
    {
        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>();

        // Prefer the player explicitly named "Me"
        foreach (PlayerController p in allPlayers)
        {
            if (p != null && string.Equals(p.playerName, "Me", System.StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }

        // Otherwise pick the first non-bot player
        foreach (PlayerController p in allPlayers)
        {
            if (p != null && !p.isBot)
            {
                return p;
            }
        }

        // Last-resort fallback if only bots or unnamed entries exist
        return allPlayers.Length > 0 ? allPlayers[0] : null;
    }
}