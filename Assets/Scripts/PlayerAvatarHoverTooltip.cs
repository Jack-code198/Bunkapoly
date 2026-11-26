using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using TMPro;

public class PlayerAvatarHoverTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    [Header("Target Player")]
    public PlayerController targetPlayer;

    [Header("Hover Tooltip UI")]
    public GameObject tooltipPanel;
    public TextMeshProUGUI tooltipText;

    [Header("Tile Border Highlight Settings")]
    public Color highlightBorderColor = new Color(1f, 0.92f, 0.25f, 1f);

    private readonly List<TileData> highlightedTiles = new List<TileData>();

    private void Start()
    {
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (targetPlayer == null) return;

        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(true);
            RefreshTooltipContent();
        }

        HighlightPlayerTiles(true);
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }

        HighlightPlayerTiles(false);
    }

    private void OnDisable()
    {
        HighlightPlayerTiles(false);
        if (tooltipPanel != null)
        {
            tooltipPanel.SetActive(false);
        }
    }

    public void RefreshTooltipContent()
    {
        if (tooltipText == null || targetPlayer == null) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        StringBuilder sb = new StringBuilder();

        sb.AppendLine($"<b>{targetPlayer.playerName}</b> Properties");

        int count = 0;
        foreach (var tile in allTiles)
        {
            if (tile != null && tile.ownerName == targetPlayer.playerName)
            {
                count++;
                bool isMonopoly = targetPlayer.PlayerHasMonopoly(tile.colorGroup);
                string status = isMonopoly ? "<color=red>[Monopoly]</color>" : "[Tradeable]";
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
        if (targetPlayer == null) return;

        TileData[] allTiles = Object.FindObjectsByType<TileData>(FindObjectsSortMode.None);
        foreach (var tile in allTiles)
        {
            if (tile != null && tile.ownerName == targetPlayer.playerName)
            {
                tile.SetHoverHighlight(true, highlightBorderColor);
                highlightedTiles.Add(tile);
            }
        }
    }
}