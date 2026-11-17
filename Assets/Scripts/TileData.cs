using UnityEngine;
using TMPro;

public enum TileType { CornerSpecial, CulturalBuilding, ChanceOrCommunity }

public class TileData : MonoBehaviour
{
    public int tileIndex;
    public string tileName;
    public TileType tileType;
    public string colorGroup = "DefaultGroup";

    public int purchaseCost = 200;
    public int baseRent = 20;
    public int upgradeCost = 150;
    public int buildingLevel = 0;
    public string ownerName = "";

    [Header("Drag in the text from your prefab")]
    public TextMeshProUGUI nameText;

    private Renderer tileRenderer;

    void Awake()
    {
        tileRenderer = GetComponent<Renderer>();
    }

    void Start()
    {
        if (tileRenderer == null) tileRenderer = GetComponent<Renderer>();
        RefreshTileUI();
    }

    // Fully color the tile material to match the property owner
    public void SetPropertyOwner(string name, Color ownerColor)
    {
        ownerName = name;
        if (tileRenderer == null) tileRenderer = GetComponent<Renderer>();

        if (tileRenderer != null)
        {
            tileRenderer.material.color = ownerColor;
        }
        RefreshTileUI();
    }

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

    public void RefreshTileUI()
    {
        if (nameText != null)
        {
            nameText.text = tileType == TileType.CulturalBuilding ? $"{tileName}\n${purchaseCost} | Lv.{buildingLevel}" : tileName;
        }
    }
}