using UnityEngine;
using UnityEngine.UI;

public class PlayerSurrenderController : MonoBehaviour
{
    public Button surrenderButton;

    private void Awake()
    {
        if (surrenderButton == null)
        {
            surrenderButton = GetComponent<Button>();
        }

        if (surrenderButton != null)
        {
            surrenderButton.onClick.RemoveAllListeners();
            surrenderButton.onClick.AddListener(OnSurrenderClicked);
        }
    }

    public void OnSurrenderClicked()
    {
        PlayerController me = FindLocalPlayer();
        if (me == null) return;

        me.currentIP = 0;

        if (GameUIManager.Instance != null)
        {
            GameUIManager.Instance.UpdatePlayerHUD(me.playerName, 0);
            GameUIManager.Instance.ShowNotification($"{me.playerName} surrendered!");
        }

        BottomRightEventLogUI.Log($"{me.playerName} surrendered.", EventFeedCategory.General);

        // 触发 Lose Condition（清空名下建筑并弹出 YOU LOSE 结算卡）
        if (PlayerActionsAndTabUI.Instance != null)
        {
            PlayerActionsAndTabUI.Instance.SurrenderPlayer(me);
        }
        else
        {
            me.CheckBankruptcy();
        }
    }

    private PlayerController FindLocalPlayer()
    {
        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>();
        foreach (PlayerController p in allPlayers)
        {
            if (p != null && string.Equals(p.playerName, "Me", System.StringComparison.OrdinalIgnoreCase))
            {
                return p;
            }
        }

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && !p.isBot)
            {
                return p;
            }
        }

        return allPlayers.Length > 0 ? allPlayers[0] : null;
    }
}