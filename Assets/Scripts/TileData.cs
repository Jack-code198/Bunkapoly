using System.Collections.Generic;
using UnityEngine;
using TMPro;

public enum TileType
{
    Start,
    CulturalBuilding,
    ChanceCard,
    CommunityChest,
    ChanceOrCommunity,
    TaxOrRest,
    CornerEvent,
    CornerSpecial
}

public enum CornerSpecialType
{
    None,
    Start,
    HeritageInspection,
    HeritageCourier,
    CulturalFestival,
    GrandRetreat,
    ExpeditionRetreat,
    ChanceOrCommunity
}

public class TileData : MonoBehaviour
{
    /// <summary>All live TileData objects (avoids FindObjectsByType every call).</summary>
    public static readonly List<TileData> All = new List<TileData>();

    [Header("Tile Identity")]
    public int tileIndex;
    /// <summary>Index inside BoardGenerator.generatedTiles. Assigned at runtime by NetworkGameState (network key).</summary>
    [HideInInspector] public int boardIndex = -1;
    public string tileName = "Cultural Tile";
    public TileType tileType = TileType.CulturalBuilding;
    public CornerSpecialType cornerType = CornerSpecialType.None;

    [Header("Zone / Color Group (1-11)")]
    public int zoneID = 1;
    public string colorGroup = "Zone_1";

    [Header("Economy & Special Values")]
    public int purchaseCost = 200;
    public int baseRent = 50;
    public int inspectionPenaltyIP = 100;
    public int retreatRewardIP = 150;

    [Header("Tiered Upgrade Costs")]
    public int upgradeCostLv1 = 150;
    public int upgradeCostLv2 = 300;
    public int upgradeCostLv3 = 500;

    [Header("Ownership & Building Level")]
    public string ownerName = "";
    public int buildingLevel = 0; // 0 = No building, 1..3 = Building levels after buying building/upgrade

    [Header("Visual / Anchor References")]
    public Renderer tileRenderer;
    public Renderer borderRenderer;
    public Renderer outlineRenderer;
    public TextMeshProUGUI labelText;
    public Transform buildingAnchor;

    [Header("Building Prefabs Per Level (Lv.1 - Lv.3)")]
    public GameObject buildingLv1Prefab;
    public GameObject buildingLv2Prefab;
    public GameObject buildingLv3Prefab;
    public float[] buildingScalePerLevel = new float[] { 0.05f, 0.06f, 0.07f };

    [Header("Building Transform Tuning")]
    public Vector3 tileImageTopLocalOffset = new Vector3(0f, 0.25f, -0.04f);
    public Vector3 buildingPositionOffset = Vector3.zero;
    public Vector3 buildingRotationOffset = Vector3.zero;

    [Header("Border Color Settings")]
    public Color defaultBorderColor = Color.white;
    public bool tintBorderByOwner = true;

    private GameObject ownBuildingInstance;
    private Color lastOwnerColor = Color.white;
    private bool isHoverHighlighted = false;

    private MaterialPropertyBlock sharedPropBlock;
    private int baseColorId = -1;
    private int colorId = -1;

    private void Awake()
    {
        if (tileRenderer == null) tileRenderer = GetComponentInChildren<Renderer>();
        if (outlineRenderer == null && borderRenderer != null) outlineRenderer = borderRenderer;
        if (labelText == null) labelText = GetComponentInChildren<TextMeshProUGUI>(true);

        if (buildingAnchor == null)
        {
            foreach (Transform child in GetComponentsInChildren<Transform>(true))
            {
                if (child != transform && child.name.StartsWith("Building Anchor"))
                {
                    buildingAnchor = child;
                    break;
                }
            }
            if (buildingAnchor == null) buildingAnchor = transform;
        }

        SyncZoneKey();
        if (string.IsNullOrEmpty(ownerName))
        {
            buildingLevel = 0;
        }

        if (buildingLevel <= 0 || string.IsNullOrEmpty(ownerName))
        {
            buildingLevel = 0;
            ClearOwnBuilding();
        }
        else
        {
            SpawnOwnBuildingForCurrentLevel();
        }

        RefreshTileUI();
    }

    private void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    private void OnValidate()
    {
        SyncZoneKey();
    }

    /// <summary>
    /// The ONLY way ownership / level should change during a match: called on every peer when the
    /// server-replicated tile state changes. Colour comes from the owner's seat colour, so every
    /// player sees the same border colour.
    /// </summary>
    public void ApplyReplicatedState(string newOwner, Color ownerColor, int level)
    {
        newOwner = newOwner ?? "";
        level = string.IsNullOrEmpty(newOwner) ? 0 : Mathf.Clamp(level, 0, 3);

        bool ownerChanged = !string.Equals(ownerName, newOwner, System.StringComparison.Ordinal);
        bool levelChanged = buildingLevel != level;
        bool colorChanged = lastOwnerColor != ownerColor;

        ownerName = newOwner;
        buildingLevel = level;
        lastOwnerColor = string.IsNullOrEmpty(newOwner) ? defaultBorderColor : ownerColor;

        if (ownerChanged || levelChanged || ownBuildingInstance == null)
        {
            if (level > 0) SpawnOwnBuildingForCurrentLevel();
            else ClearOwnBuilding();
        }

        if (ownerChanged || levelChanged || colorChanged) ApplyOwnerVisual(lastOwnerColor);
        RefreshTileUI();
    }

    public string GetZoneKey()
    {
        if (zoneID >= 1 && zoneID <= 11) return $"Zone_{zoneID}";
        if (!string.IsNullOrWhiteSpace(colorGroup)) return colorGroup.Trim();
        return "";
    }

    public string GetDistrictKey() => GetZoneKey();

    private void SyncZoneKey()
    {
        string key = GetZoneKey();
        if (!string.IsNullOrEmpty(key) &&
            (string.IsNullOrWhiteSpace(colorGroup) ||
             colorGroup.StartsWith("District_") ||
             colorGroup.StartsWith("Zone_") ||
             colorGroup.StartsWith("Area_")))
        {
            colorGroup = key;
        }
    }

    public int GetNextUpgradeCost()
    {
        switch (buildingLevel)
        {
            case 0: return upgradeCostLv1;
            case 1: return upgradeCostLv2;
            case 2: return upgradeCostLv3;
            default: return 0;
        }
    }

    public bool IsZoneCompletedByOwner(string targetOwner = null)
    {
        if (tileType != TileType.CulturalBuilding) return false;

        string ownerToCheck = !string.IsNullOrEmpty(targetOwner) ? targetOwner : ownerName;
        if (string.IsNullOrEmpty(ownerToCheck)) return false;

        string zoneKey = GetZoneKey();
        if (string.IsNullOrEmpty(zoneKey)) return false;

        bool foundAny = false;

        foreach (TileData t in All)
        {
            if (t == null || t.tileType != TileType.CulturalBuilding) continue;
            if (t.GetZoneKey() == zoneKey)
            {
                foundAny = true;
                if (t.ownerName != ownerToCheck) return false;
            }
        }

        return foundAny;
    }

    public bool IsDistrictCompletedByOwner(string targetOwner = null) => IsZoneCompletedByOwner(targetOwner);

    /// <summary>
    /// LOCAL VIEW ONLY. During a match ownership is decided by the server (see ApplyReplicatedState).
    /// </summary>
    public void SetPropertyOwner(string newOwnerName, Color ownerColor, int initialBuildingLevel = 0)
    {
        ownerName = newOwnerName ?? "";
        lastOwnerColor = string.IsNullOrEmpty(ownerName) ? defaultBorderColor : ownerColor;

        if (string.IsNullOrEmpty(ownerName))
        {
            buildingLevel = 0;
            ClearOwnBuilding();
        }
        else
        {
            buildingLevel = Mathf.Clamp(initialBuildingLevel, 0, 3);
            if (buildingLevel > 0)
            {
                SpawnOwnBuildingForCurrentLevel();
            }
            else
            {
                ClearOwnBuilding();
            }
        }

        ApplyOwnerVisual(lastOwnerColor);
        RefreshTileUI();
    }

    public void ClearPropertyOwner()
    {
        ownerName = "";
        buildingLevel = 0;
        lastOwnerColor = defaultBorderColor;
        ClearOwnBuilding();
        ApplyOwnerVisual(defaultBorderColor);
        RefreshTileUI();
    }

    public bool UnlockLevelOneBuilding()
    {
        return UnlockLevelOneBuilding(lastOwnerColor);
    }

    public bool UnlockLevelOneBuilding(Color ownerColor)
    {
        // LOCAL VIEW ONLY (server decides during a match)
        if (tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(ownerName)) return false;
        if (buildingLevel > 0) return false;

        lastOwnerColor = ownerColor;
        buildingLevel = 1;
        SpawnOwnBuildingForCurrentLevel();
        ApplyOwnerVisual(ownerColor);
        RefreshTileUI();
        return true;
    }

    /// <summary>Asks the server to build / upgrade this tile for the local player. Returns true if a request was sent.</summary>
    public bool PurchaseBuildingAfterZoneCompleted()
    {
        if (NetworkGameState.Instance == null || boardIndex < 0) return false;
        NetworkGameState.Instance.RequestBuild(this);
        return true;
    }

    public bool PurchaseBuildingAfterZoneCompleted(PlayerController buyer)
    {
        return PurchaseBuildingAfterZoneCompleted();
    }

    public bool PurchaseBuildingAfterDistrictCompleted() => PurchaseBuildingAfterZoneCompleted();
    public bool PurchaseBuildingAfterDistrictCompleted(PlayerController buyer) => PurchaseBuildingAfterZoneCompleted(buyer);

    public void UpgradeBuilding(Color ownerColor)
    {
        // LOCAL VIEW ONLY (server decides during a match)
        if (tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(ownerName)) return;
        if (buildingLevel >= 3) return;

        lastOwnerColor = ownerColor;
        buildingLevel = Mathf.Clamp(buildingLevel + 1, 1, 3);

        SpawnOwnBuildingForCurrentLevel();
        ApplyOwnerVisual(ownerColor);
        RefreshTileUI();
    }

    public void SpawnPrefabForCurrentLevel()
    {
        SpawnOwnBuildingForCurrentLevel();
    }

    public void SpawnOwnBuildingForCurrentLevel()
    {
        if (tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(ownerName) || buildingLevel <= 0)
        {
            ClearOwnBuilding();
            return;
        }

        ClearOwnBuilding();

        Transform anchor = buildingAnchor != null ? buildingAnchor : transform;
        Vector3 baseWorldPos = buildingAnchor != null
            ? buildingAnchor.position
            : transform.TransformPoint(tileImageTopLocalOffset);

        Vector3 finalPos = baseWorldPos + buildingPositionOffset;
        Quaternion finalRot = anchor.rotation * Quaternion.Euler(buildingRotationOffset);

        GameObject prefabToSpawn = GetPrefabForLevel(buildingLevel);
        if (prefabToSpawn != null)
        {
            ownBuildingInstance = Instantiate(prefabToSpawn, finalPos, finalRot);
            ownBuildingInstance.name = $"TileBuilding_{tileIndex}_{tileName}_Lv{buildingLevel}";

            float scale = 0.05f;
            if (buildingScalePerLevel != null && buildingScalePerLevel.Length >= buildingLevel)
            {
                scale = buildingScalePerLevel[buildingLevel - 1];
            }
            ownBuildingInstance.transform.localScale = Vector3.one * scale * MapScaleFactor();
        }
        else
        {
            ownBuildingInstance = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ownBuildingInstance.name = $"TileBuilding_{tileIndex}_{tileName}_Lv{buildingLevel}";
            ownBuildingInstance.transform.SetPositionAndRotation(finalPos, Quaternion.identity);
            float h = 0.6f * buildingLevel;
            ownBuildingInstance.transform.localScale = new Vector3(0.8f, h, 0.8f);
        }
    }

    /// <summary>The map can sit under a scaled "MapScale" object (Bunkapoly > Scale Board Map): bought buildings grow with it.</summary>
    private float MapScaleFactor()
    {
        for (Transform p = transform; p != null; p = p.parent)
            if (p.name == "MapScale") return Mathf.Max(0.01f, p.localScale.x);
        return 1f;
    }

    public void ClearOwnBuilding()
    {
        if (ownBuildingInstance != null)
        {
            if (Application.isPlaying) Destroy(ownBuildingInstance);
            else DestroyImmediate(ownBuildingInstance);
            ownBuildingInstance = null;
        }
    }

    private GameObject GetPrefabForLevel(int level)
    {
        switch (level)
        {
            case 1: return buildingLv1Prefab;
            case 2: return buildingLv2Prefab;
            case 3: return buildingLv3Prefab;
            default: return null;
        }
    }

    private void TintSingleRenderer(Renderer rend, Color col)
    {
        if (rend == null) return;

        if (sharedPropBlock == null) sharedPropBlock = new MaterialPropertyBlock();
        if (baseColorId == -1) baseColorId = Shader.PropertyToID("_BaseColor");
        if (colorId == -1) colorId = Shader.PropertyToID("_Color");

        rend.GetPropertyBlock(sharedPropBlock);
        sharedPropBlock.SetColor(baseColorId, col);
        sharedPropBlock.SetColor(colorId, col);
        rend.SetPropertyBlock(sharedPropBlock);

        if (Application.isPlaying && rend.material != null)
        {
            if (rend.material.HasProperty(baseColorId)) rend.material.SetColor(baseColorId, col);
            if (rend.material.HasProperty(colorId)) rend.material.SetColor(colorId, col);
        }
    }

    private void ApplyBorderColor(Color col)
    {
        Transform borderGroup = transform.Find("TileBorderGroup");
        if (borderGroup != null)
        {
            Renderer[] groupRenderers = borderGroup.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer r in groupRenderers)
            {
                TintSingleRenderer(r, col);
            }
            return;
        }

        if (borderRenderer != null) TintSingleRenderer(borderRenderer, col);
        if (outlineRenderer != null && outlineRenderer != tileRenderer) TintSingleRenderer(outlineRenderer, col);
    }

    private void ApplyOwnerVisual(Color ownerColor)
    {
        if (isHoverHighlighted) return;

        Color appliedColor = (!string.IsNullOrEmpty(ownerName) && tintBorderByOwner) ? ownerColor : defaultBorderColor;
        ApplyBorderColor(appliedColor);
    }

    public void SetHoverHighlight(bool active, Color hoverColor)
    {
        isHoverHighlighted = active;

        if (active)
        {
            ApplyBorderColor(hoverColor);
        }
        else
        {
            Color restoredColor = (!string.IsNullOrEmpty(ownerName) && tintBorderByOwner) ? lastOwnerColor : defaultBorderColor;
            ApplyBorderColor(restoredColor);
        }
    }

    public void RefreshTileUI()
    {
        if (labelText == null) return;

        string zoneLabel = GetZoneKey();
        if (tileType == TileType.CulturalBuilding)
        {
            string lvText = (!string.IsNullOrEmpty(ownerName) && buildingLevel > 0) ? $" Lv.{buildingLevel}" : "";
            string ownerPart = string.IsNullOrEmpty(ownerName) ? "" : $"\n[{ownerName}{lvText}]";
            labelText.text = string.IsNullOrEmpty(zoneLabel)
                ? $"{tileName}{ownerPart}"
                : $"{tileName} ({zoneLabel}){ownerPart}";
        }
        else
        {
            labelText.text = tileName;
        }
    }

    public int GetCurrentRent()
    {
        if (tileType != TileType.CulturalBuilding || string.IsNullOrEmpty(ownerName)) return 0;

        float multiplier = 1f;
        if (buildingLevel == 1) multiplier = 1.5f;
        else if (buildingLevel == 2) multiplier = 3.0f;
        else if (buildingLevel >= 3) multiplier = 6.0f;

        if (IsZoneCompletedByOwner())
        {
            multiplier *= 1.5f;
        }

        return Mathf.RoundToInt(baseRent * multiplier);
    }
}