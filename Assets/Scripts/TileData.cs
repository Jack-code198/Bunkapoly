using UnityEngine;
using TMPro;

public enum TileType { CornerSpecial, CulturalBuilding, ChanceOrCommunity }

public enum CornerSpecialType
{
    None,
    Start,
    HeritageInspection,
    HeritageCourier,
    ExpeditionRetreat
}

public class TileData : MonoBehaviour
{
    // Index and identity of this tile on the board
    public int tileIndex;
    public string tileName;
    public TileType tileType;
    public CornerSpecialType cornerType = CornerSpecialType.None; // Specific corner rule type
    public string colorGroup = "DefaultGroup";
    public int districtID = 0; // District identifier (1..11) for grouped cultural tiles

    // Property economy and ownership state
    public int purchaseCost = 200;
    public int baseRent = 20;
    public int upgradeCost = 150;
    public int buildingLevel = 0;
    public string ownerName = "";

    // Corner effect settings
    public int inspectionPenaltyIP = 150; // Deducted IP on Heritage Inspection
    public int retreatRewardIP = 60;      // Reward IP per turn/visit on Expedition Retreat

    [Header("UI References")]
    public TextMeshProUGUI nameText;

    [Header("Outline & Visuals")]
    public Renderer tileRenderer;       // Main surface renderer of the tile
    public Renderer outlineRenderer;    // Border outline renderer used for owner color

    void Awake()
    {
        // Cache the main tile renderer if not already assigned
        if (tileRenderer == null) tileRenderer = GetComponent<Renderer>();
    }

    void Start()
    {
        // Sync displayed tile text on startup
        RefreshTileUI();
    }

    // Assign property ownership and tint all four border bars (or fallback outline/tile) with the owner's color
    public void SetPropertyOwner(string name, Color ownerColor)
    {
        ownerName = name;

        Transform borderGroup = transform.Find("TileBorderGroup");
        if (borderGroup != null)
        {
            Renderer[] barRenderers = borderGroup.GetComponentsInChildren<Renderer>();
            foreach (var r in barRenderers)
            {
                if (r != null) r.material.color = ownerColor;
            }
        }
        else if (outlineRenderer != null)
        {
            outlineRenderer.material.color = ownerColor;
        }
        else if (tileRenderer != null)
        {
            tileRenderer.material.color = ownerColor;
        }

        RefreshTileUI();
    }

    // Increment building level up to Lv.3 and refresh the label
    public bool UpgradeBuilding(Color ownerColor)
    {
        if (buildingLevel < 3)
        {
            buildingLevel++;
            RefreshTileUI();
            return true;
        }
        return false;
    }

    // Update tile UI label with cost/level for cultural buildings or tile name otherwise
    public void RefreshTileUI()
    {
        if (nameText != null)
        {
            nameText.text = tileType == TileType.CulturalBuilding ? $"{tileName}\n${purchaseCost} | Lv.{buildingLevel}" : tileName;
        }
    }
}