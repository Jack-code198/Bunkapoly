using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Avatar in the HUD row: hover / click to list that seat's properties and highlight its tiles.
/// The seat is resolved from the HUD row slot (0 = local player, 1..3 = other seats), so it works
/// with any player names.
/// </summary>
public class PlayerAvatarHoverTooltip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
{
    [Header("Target Player")]
    public PlayerController targetPlayer;
    [Tooltip("Optional override. Leave empty: the HUD slot (row order) decides which seat this avatar shows.")]
    public string expectedPlayerName = "";
    [Tooltip("HUD slot: 0 = local player, 1..3 = other seats in seat order. -1 = auto-detect from the name in the same row.")]
    public int slotIndex = -1;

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
        if (avatarImage == null) avatarImage = GetComponent<Image>();
        Graphic g = GetComponent<Graphic>();
        if (g != null) g.raycastTarget = true;
    }

    private void Start()
    {
        if (tooltipPanel != null) tooltipPanel.SetActive(false);
        EnsureTargetPlayer();
        ApplyAvatarVisualIfAssigned();
    }

    private void OnEnable() { NetworkGameState.OnStateChanged += HandleStateChanged; }

    private void OnDisable()
    {
        NetworkGameState.OnStateChanged -= HandleStateChanged;
        isPinnedByClick = false;
        HighlightPlayerTiles(false);
        if (tooltipPanel != null) tooltipPanel.SetActive(false);
    }

    private void HandleStateChanged()
    {
        if (tooltipPanel != null && tooltipPanel.activeSelf)
        {
            RefreshTooltipContent();
            if (isPinnedByClick) HighlightPlayerTiles(true);
        }
    }

    public void SetAvatarSprite(Sprite sprite)
    {
        if (avatarImage == null) avatarImage = GetComponent<Image>();
        if (avatarImage != null && sprite != null)
        {
            avatarImage.sprite = sprite;
            avatarImage.color = Color.white;
            avatarImage.preserveAspect = true;
        }
    }

    public Sprite GetAvatarSprite()
    {
        if (avatarImage == null) avatarImage = GetComponent<Image>();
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

    public void OnPointerEnter(PointerEventData eventData) { ActivateHighlightAndTooltip(); }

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
        EnsureTargetPlayer();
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
        if (tooltipPanel != null) tooltipPanel.SetActive(false);
        HighlightPlayerTiles(false);
    }

    // ------------------------------------------------------------------
    //  Slot / name inference (kept for TradeManager / TradePanelUI)
    // ------------------------------------------------------------------
    private static string SlotLabel(int slot)
    {
        return slot == 0 ? "Me" : $"Player {slot}";
    }

    public int ResolveSlotIndex()
    {
        if (slotIndex >= 0) return slotIndex;

        Transform current = transform;
        while (current != null)
        {
            string n = current.name;
            if (n.Contains("P0") || string.Equals(n, "Me", System.StringComparison.OrdinalIgnoreCase) || n.StartsWith("Me_") || n.StartsWith("Me ")) return 0;
            if (n.Contains("P1") || n.Contains("Player 1") || n.Contains("Player1")) return 1;
            if (n.Contains("P2") || n.Contains("Player 2") || n.Contains("Player2")) return 2;
            if (n.Contains("P3") || n.Contains("Player 3") || n.Contains("Player3")) return 3;
            current = current.parent;
        }

        // Fall back to the row index in the HUD list
        if (GameUIManager.Instance != null)
        {
            Transform rowRoot = transform.parent != null ? transform.parent : transform;
            for (int i = 0; i < GameUIManager.Instance.rowPlayerIPTexts.Count; i++)
            {
                TextMeshProUGUI t = GameUIManager.Instance.rowPlayerIPTexts[i];
                if (t != null && t.transform.parent == rowRoot) return i;
            }
        }
        return -1;
    }

    /// <summary>Name of the seat this avatar represents (live, from the network state).</summary>
    public string InferExpectedPlayerName()
    {
        if (!string.IsNullOrWhiteSpace(expectedPlayerName)) return expectedPlayerName.Trim();

        int slot = ResolveSlotIndex();
        if (slot >= 0 && GameUIManager.Instance != null)
        {
            PlayerController pc = GameUIManager.Instance.GetPlayerForSlot(slot);
            if (pc != null) return pc.playerName;
        }
        return slot >= 0 ? SlotLabel(slot) : "";
    }

    private void EnsureTargetPlayer()
    {
        if (!string.IsNullOrWhiteSpace(expectedPlayerName) && NetworkGameState.Instance != null)
        {
            int seat = NetworkGameState.Instance.SeatByName(expectedPlayerName);
            if (seat >= 0) { targetPlayer = NetworkGameState.Instance.GetPlayer(seat); return; }
        }

        int slot = ResolveSlotIndex();
        if (slot >= 0 && GameUIManager.Instance != null)
        {
            PlayerController pc = GameUIManager.Instance.GetPlayerForSlot(slot);
            if (pc != null) { targetPlayer = pc; return; }
        }

        if (targetPlayer == null) targetPlayer = PlayerController.Local;
    }

    public void RefreshTooltipContent()
    {
        EnsureTargetPlayer();
        if (tooltipText == null || targetPlayer == null) return;

        NetworkGameState gs = NetworkGameState.Instance;
        int seat = targetPlayer.playerID;

        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"<b>{targetPlayer.playerName}</b> Properties");

        int count = 0;
        foreach (TileData tile in TileData.All)
        {
            if (tile == null || tile.tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(tile.ownerName)) continue;
            if (!string.Equals(tile.ownerName, targetPlayer.playerName, System.StringComparison.OrdinalIgnoreCase)) continue;

            count++;
            bool monopoly = gs != null ? gs.ZoneCompletedBySeat(seat, tile) : tile.IsDistrictCompletedByOwner(targetPlayer.playerName);
            string status = monopoly ? "<color=red>[Monopoly]</color>" : "[Owned]";
            sb.AppendLine($"• {tile.tileName} (Lv.{tile.buildingLevel}) {status}");
        }

        if (count == 0) sb.AppendLine("No properties owned.");
        tooltipText.text = sb.ToString();
    }

    private void HighlightPlayerTiles(bool enable)
    {
        for (int i = 0; i < highlightedTiles.Count; i++)
            if (highlightedTiles[i] != null) highlightedTiles[i].SetHoverHighlight(false, highlightBorderColor);
        highlightedTiles.Clear();

        if (!enable) return;

        EnsureTargetPlayer();
        if (targetPlayer == null) return;

        foreach (TileData tile in TileData.All)
        {
            if (tile != null && !string.IsNullOrEmpty(tile.ownerName) &&
                string.Equals(tile.ownerName, targetPlayer.playerName, System.StringComparison.OrdinalIgnoreCase))
            {
                tile.SetHoverHighlight(true, highlightBorderColor);
                highlightedTiles.Add(tile);
            }
        }
    }
}
