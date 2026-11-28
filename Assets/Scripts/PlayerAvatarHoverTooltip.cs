using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

public class PlayerAvatarHoverTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    [Header("Target Player")]
    public PlayerController targetPlayer;
    [Tooltip("Can be Me / Player 1 / Player 2 / Player 3; leave empty to auto-read the player name from the same row")]
    public string expectedPlayerName = "";

    [Header("Avatar Image (Optional - Auto-finds on this GameObject if empty)")]
    public Image avatarImage;

    [Header("Hover Tooltip UI")]
    public GameObject tooltipPanel;
    public TextMeshProUGUI tooltipText;

    [Header("Tile Border Highlight Settings")]
    public Color highlightBorderColor = new Color(1f, 0.92f, 0.25f, 1f);
    public bool toggleOnClick = true;

    private readonly List<TileData> highlightedTiles = new List<TileData>();
    private bool isPinnedByClick = false;

    private void Awake()
    {
        if (avatarImage == null)
        {
            avatarImage = GetComponent<Image>();
        }

        Graphic g = GetComponent<Graphic>();
        if (g != null)
        {
            g.raycastTarget = true;
        }
    }

    private void Start()
    {
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }

        EnsureTargetPlayer(true);
        ApplyAvatarVisualIfAssigned();
    }

    public void SetAvatarSprite(Sprite sprite)
    {
        if (avatarImage == null)
        {
            avatarImage = GetComponent<Image>();
        }

        if (avatarImage != null && sprite != null)
        {
            avatarImage.sprite = sprite;
            avatarImage.color = Color.white;
            avatarImage.preserveAspect = true;
        }

        if (TradePanelUI.Instance != null)
        {
            TradePanelUI.Instance.RefreshAllPlayerAvatars();
        }
    }

    public Sprite GetAvatarSprite()
    {
        if (avatarImage == null)
        {
            avatarImage = GetComponent<Image>();
        }
        return avatarImage != null ? avatarImage.sprite : null;
    }

    private void ApplyAvatarVisualIfAssigned()
    {
        if (avatarImage != null && avatarImage.sprite != null)
        {
            avatarImage.color = Color.white;
            avatarImage.preserveAspect = true;
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        ActivateHighlightAndTooltip();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (isPinnedByClick) return;
        DeactivateHighlightAndTooltip();
    }

    public void OnPointerClick(PointerEventData eventData)
    {
        if (!toggleOnClick) return;

        if (isPinnedByClick)
        {
            isPinnedByClick = false;
            DeactivateHighlightAndTooltip();
        }
        else
        {
            isPinnedByClick = true;
            ActivateHighlightAndTooltip();
        }
    }

    private void ActivateHighlightAndTooltip()
    {
        EnsureTargetPlayer(true);
        if (targetPlayer == null) return;

        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(true);
            RefreshTooltipContent();
        }

        HighlightPlayerTiles(true);
    }

    private void DeactivateHighlightAndTooltip()
    {
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }

        HighlightPlayerTiles(false);
    }

    private void OnDisable()
    {
        isPinnedByClick = false;
        HighlightPlayerTiles(false);
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }
    }

    public string InferExpectedPlayerName()
    {
        if (!string.IsNullOrWhiteSpace(expectedPlayerName))
        {
            return expectedPlayerName.Trim();
        }

        Transform rowRoot = transform.parent != null ? transform.parent : transform;
        TextMeshProUGUI[] rowTexts = rowRoot.GetComponentsInChildren<TextMeshProUGUI>(true);
        foreach (TextMeshProUGUI t in rowTexts)
        {
            if (t == null || string.IsNullOrWhiteSpace(t.text)) continue;
            string raw = t.text;
            int colonIdx = raw.IndexOf(':');
            string prefix = colonIdx > 0 ? raw.Substring(0, colonIdx).Trim() : raw.Trim();

            if (string.Equals(prefix, "Me", System.StringComparison.OrdinalIgnoreCase)) return "Me";
            if (string.Equals(prefix, "Player 1", System.StringComparison.OrdinalIgnoreCase) || string.Equals(prefix, "Player1", System.StringComparison.OrdinalIgnoreCase)) return "Player 1";
            if (string.Equals(prefix, "Player 2", System.StringComparison.OrdinalIgnoreCase) || string.Equals(prefix, "Player2", System.StringComparison.OrdinalIgnoreCase)) return "Player 2";
            if (string.Equals(prefix, "Player 3", System.StringComparison.OrdinalIgnoreCase) || string.Equals(prefix, "Player3", System.StringComparison.OrdinalIgnoreCase)) return "Player 3";
        }

        Transform current = transform;
        while (current != null)
        {
            string n = current.name;
            if (n.Contains("P0") || string.Equals(n, "Me", System.StringComparison.OrdinalIgnoreCase) || n.StartsWith("Me_") || n.StartsWith("Me "))
                return "Me";
            if (n.Contains("P1") || n.Contains("Player 1") || n.Contains("Player1"))
                return "Player 1";
            if (n.Contains("P2") || n.Contains("Player 2") || n.Contains("Player2"))
                return "Player 2";
            if (n.Contains("P3") || n.Contains("Player 3") || n.Contains("Player3"))
                return "Player 3";
            current = current.parent;
        }

        return "";
    }

    private void EnsureTargetPlayer(bool preferInferredName = false)
    {
        PlayerController[] allPlayers = Object.FindObjectsByType<PlayerController>();
        if (allPlayers == null || allPlayers.Length == 0) return;

        string inferredName = InferExpectedPlayerName();
        if (!string.IsNullOrEmpty(inferredName))
        {
            foreach (PlayerController p in allPlayers)
            {
                if (p != null && string.Equals(p.playerName, inferredName, System.StringComparison.OrdinalIgnoreCase))
                {
                    targetPlayer = p;
                    return;
                }
            }
        }

        if (!preferInferredName && targetPlayer != null) return;
        if (targetPlayer != null) return;

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && string.Equals(p.playerName, "Me", System.StringComparison.OrdinalIgnoreCase))
            {
                targetPlayer = p;
                return;
            }
        }

        foreach (PlayerController p in allPlayers)
        {
            if (p != null && !p.isBot)
            {
                targetPlayer = p;
                return;
            }
        }

        targetPlayer = allPlayers[0];
    }

    public void RefreshTooltipContent()
    {
        EnsureTargetPlayer(true);
        if (tooltipText == null || targetPlayer == null) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        StringBuilder sb = new StringBuilder();

        sb.AppendLine($"<b>{targetPlayer.playerName}</b> Properties");

        int count = 0;
        foreach (TileData tile in allTiles)
        {
            if (tile != null && !string.IsNullOrEmpty(tile.ownerName) &&
                string.Equals(tile.ownerName, targetPlayer.playerName, System.StringComparison.OrdinalIgnoreCase))
            {
                count++;
                bool isMonopoly = tile.IsDistrictCompletedByOwner(targetPlayer.playerName);
                string status = isMonopoly ? "<color=red>[Monopoly]</color>" : "[Owned]";
                sb.AppendLine($"• {tile.tileName} (Lv.{tile.buildingLevel}) {status}");
            }
        }

        if (count == 0)
        {
            sb.AppendLine("No properties owned.");
        }

        tooltipText.text = sb.ToString();
    }

    private void HighlightPlayerTiles(bool enable)
    {
        if (!enable)
        {
            for (int i = 0; i < highlightedTiles.Count; i++)
            {
                if (highlightedTiles[i] != null)
                {
                    highlightedTiles[i].SetHoverHighlight(false, highlightBorderColor);
                }
            }
            highlightedTiles.Clear();
            return;
        }

        HighlightPlayerTiles(false);
        EnsureTargetPlayer(true);
        if (targetPlayer == null) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>();
        foreach (TileData tile in allTiles)
        {
            if (tile != null && string.Equals(tile.ownerName, targetPlayer.playerName, System.StringComparison.OrdinalIgnoreCase))
            {
                tile.SetHoverHighlight(true, highlightBorderColor);
                highlightedTiles.Add(tile);
            }
        }
    }
}