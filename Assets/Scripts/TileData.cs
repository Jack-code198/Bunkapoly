using UnityEngine;
using TMPro;

public enum TileType
{
    CornerSpecial,    // Corner/Special tiles (e.g., Start, Retreat, QTE Disaster Management)
    CulturalBuilding, // Cultural building properties
    ChanceOrCommunity // Chance & Community Chest cards
}

public class TileData : MonoBehaviour
{
    [Header("Tile Basic Info")]
    public int tileIndex;            // Tile index (0 - 39)
    public string tileName;          // Building or tile name (e.g., "Chiang Mai Wooden Temple")
    public TileType tileType;        // Tile type

    [Header("Economic Properties")]
    public int purchaseCost = 200;   // Cost to purchase in Inspiration Points
    public int baseRent = 20;        // Base toll / admission fee
    public int currentLevel = 0;     // Current building tier (Level 0-4)
    public string ownerName = "";    // Property owner

    [Header("UI References")]
    public TextMeshProUGUI nameText; // Assigned via Inspector (Text TMP component)

    // Refresh UI display
    public void RefreshTileUI()
    {
        if (nameText == null)
        {
            nameText = GetComponentInChildren<TextMeshProUGUI>();
        }

        if (nameText != null && !string.IsNullOrEmpty(tileName))
        {
            nameText.text = tileName; // Update text with tile name
        }
    }

    // Auto refresh when values change in editor
    private void OnValidate()
    {
        RefreshTileUI();
    }
}