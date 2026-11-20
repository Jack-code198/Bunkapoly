using System;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[Serializable]
public struct TilePropPlacement
{
    public int tileIndex;
    public GameObject prefab;
    public Vector3 localOffset;
    public Vector3 localEulerAngles;
    public Vector3 localScale;
}

[ExecuteInEditMode]
public class BoardGenerator : MonoBehaviour
{
    [Header("Board Settings")]
    public int totalTiles = 40;

    [Header("Tile Dimensions")]
    public float tileDepth = 2.2f;
    public float cornerSize = 2.2f;
    public float sideWidth = 1.4f;
    public float spacing = 0.04f;

    [Header("Material Settings")]
    public Material matBuilding;
    public Material matStartTile;          // Tile 0: Mat_StartTile
    public Material matHeritageInspection; // Tile 10: Mat_HeritageInspection
    public Material matHeritageCourier;    // Tile 20: Mat_HeritageCourier
    public Material matExpeditionRetreat;  // Tile 30: Mat_ExpeditionRetreat
    public Material matEvent;
    public Material matPlatform;           // CenterPlatform material (unchanged)

    [Header("District Materials (District 1 - District 11)")]
    [Tooltip("Index 0 = Mat_District1, Index 1 = Mat_District2, ..., Index 10 = Mat_District11")]
    public Material[] districtMaterials = new Material[11];

    [Header("Outline Settings")]
    public float outlineScaleMultiplier = 1.08f;
    public Color defaultOutlineColor = new Color(0.3f, 0.3f, 0.3f, 0.5f);

    [Header("Building & Sakura Placement")]
    public GameObject defaultCulturalBuildingPrefab;
    public GameObject defaultSakuraTreePrefab;
    public Vector3 defaultBuildingScale = new Vector3(0.25f, 0.25f, 0.25f);
    public Vector3 defaultSakuraScale = new Vector3(0.25f, 0.25f, 0.25f);
    public TilePropPlacement[] customTilePlacements;

    [Header("Center Platform Landmarks")]
    public GameObject[] centerPlatformPrefabs;
    public Vector3 centerPlatformPropScale = new Vector3(0.3f, 0.3f, 0.3f);
    public float centerRadius = 4.0f;

    [Header("Generated Data")]
    public Transform[] generatedTiles;

    private Material matBlack;

    void Start()
    {
        if (generatedTiles == null || generatedTiles.Length == 0 || generatedTiles[0] == null)
        {
            GenerateBoard();
        }
    }

    public void GenerateBoard()
    {
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child != null) DestroyImmediate(child.gameObject);
        }

        generatedTiles = new Transform[totalTiles];
        if (matBlack == null)
        {
            Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlitShader == null) unlitShader = Shader.Find("Unlit/Color");
            matBlack = new Material(unlitShader) { color = Color.black };
        }

        int midTilesCount = 9;
        float sideTotalLength = (cornerSize * 2) + (midTilesCount * sideWidth) + ((midTilesCount + 1) * spacing);
        float halfBoard = sideTotalLength / 2f;

        float innerSize = sideTotalLength - (tileDepth * 2f) - (spacing * 2f);
        float innerHalfBoard = innerSize / 2f;

        // 1. Large black base plate
        GameObject blackBase = GameObject.CreatePrimitive(PrimitiveType.Quad);
        blackBase.name = "BlackBase";
        blackBase.transform.position = transform.position + new Vector3(0, -0.05f, 0);
        blackBase.transform.rotation = Quaternion.Euler(90, 0, 0);
        blackBase.transform.localScale = new Vector3(sideTotalLength + 0.1f, sideTotalLength + 0.1f, 1);
        blackBase.transform.SetParent(transform);
        blackBase.GetComponent<Renderer>().material = matBlack;
        DestroyImmediate(blackBase.GetComponent<Collider>());

        // 2. Center platform (keeps matPlatform)
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Quad);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.04f, 0);
        centerPlatform.transform.rotation = Quaternion.Euler(90, 0, 0);
        centerPlatform.transform.localScale = new Vector3(innerSize, innerSize, 1);
        centerPlatform.transform.SetParent(transform);

        if (matPlatform != null)
        {
            centerPlatform.GetComponent<Renderer>().material = matPlatform;
        }
        else
        {
            Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            centerPlatform.GetComponent<Renderer>().sharedMaterial = new Material(litShader) { color = new Color(0.95f, 0.95f, 0.9f) };
        }
        DestroyImmediate(centerPlatform.GetComponent<Collider>());

        // 3. Generate four ultra-high invisible walls
        float wallHeight = 20f;
        float wallThickness = 2f;
        float wallPos = innerHalfBoard - 0.1f;

        CreateInvisibleWall("AirWall_Bottom", new Vector3(0, 0, -wallPos), new Vector3(innerSize + 4f, wallHeight, wallThickness), wallHeight);
        CreateInvisibleWall("AirWall_Top", new Vector3(0, 0, wallPos), new Vector3(innerSize + 4f, wallHeight, wallThickness), wallHeight);
        CreateInvisibleWall("AirWall_Left", new Vector3(-wallPos, 0, 0), new Vector3(wallThickness, wallHeight, innerSize + 4f), wallHeight);
        CreateInvisibleWall("AirWall_Right", new Vector3(wallPos, 0, 0), new Vector3(wallThickness, wallHeight, innerSize + 4f), wallHeight);

        // 4. Transparent floor (to catch the dice)
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "DiceFloor";
        floor.transform.position = transform.position + new Vector3(0, -0.1f, 0);
        floor.transform.localScale = new Vector3(innerSize, 0.2f, innerSize);
        floor.transform.SetParent(transform);
        DestroyImmediate(floor.GetComponent<Renderer>());

        // 5. Generate tiles
        float cornerCenterOffset = halfBoard - cornerSize / 2f;
        float tileCenterOffset = halfBoard - tileDepth / 2f;

        for (int side = 0; side < 4; side++)
        {
            for (int i = 0; i < 10; i++)
            {
                int k = side * 10 + i;
                if (k >= totalTiles) break;

                Vector3 localSpawnPos = Vector3.zero;
                Vector3 tileScale = Vector3.one;
                string tName = "";
                TileType tType = TileType.CulturalBuilding;
                CornerSpecialType cType = CornerSpecialType.None;

                if (i == 0)
                {
                    tileScale = new Vector3(cornerSize, cornerSize, 1);
                    tType = TileType.CornerSpecial;

                    if (side == 0)
                    {
                        localSpawnPos = new Vector3(-cornerCenterOffset, 0, -cornerCenterOffset);
                        tName = "START";
                        cType = CornerSpecialType.Start;
                    }
                    else if (side == 1)
                    {
                        localSpawnPos = new Vector3(cornerCenterOffset, 0, -cornerCenterOffset);
                        tName = "Heritage Inspection";
                        cType = CornerSpecialType.HeritageInspection;
                    }
                    else if (side == 2)
                    {
                        localSpawnPos = new Vector3(cornerCenterOffset, 0, cornerCenterOffset);
                        tName = "Heritage Courier";
                        cType = CornerSpecialType.HeritageCourier;
                    }
                    else if (side == 3)
                    {
                        localSpawnPos = new Vector3(-cornerCenterOffset, 0, cornerCenterOffset);
                        tName = "Expedition Retreat";
                        cType = CornerSpecialType.ExpeditionRetreat;
                    }
                }
                else
                {
                    tileScale = new Vector3(sideWidth, tileDepth, 1);
                    float offsetAlongEdge = (i - 1) * (sideWidth + spacing) + sideWidth / 2f + spacing;

                    if (side == 0) localSpawnPos = new Vector3(-cornerCenterOffset + cornerSize / 2f + offsetAlongEdge, 0, -tileCenterOffset);
                    else if (side == 1) { tileScale = new Vector3(tileDepth, sideWidth, 1); localSpawnPos = new Vector3(tileCenterOffset, 0, -cornerCenterOffset + cornerSize / 2f + offsetAlongEdge); }
                    else if (side == 2) localSpawnPos = new Vector3(cornerCenterOffset - cornerSize / 2f - offsetAlongEdge, 0, tileCenterOffset);
                    else if (side == 3) { tileScale = new Vector3(tileDepth, sideWidth, 1); localSpawnPos = new Vector3(-tileCenterOffset, 0, cornerCenterOffset - cornerSize / 2f - offsetAlongEdge); }

                    tName = (k % 5 == 0) ? "CHANCE" : "District " + k;
                    tType = (k % 5 == 0) ? TileType.ChanceOrCommunity : TileType.CulturalBuilding;
                }

                GameObject newTile = GameObject.CreatePrimitive(PrimitiveType.Quad);
                newTile.name = "Tile_" + k;
                newTile.transform.position = transform.position + localSpawnPos;
                newTile.transform.rotation = Quaternion.Euler(90, 0, 0);
                newTile.transform.localScale = new Vector3(tileScale.x, tileScale.y, 1);
                newTile.transform.SetParent(transform);
                generatedTiles[k] = newTile.transform;

                int dID = GetDistrictID(k);
                Material districtMat = GetDistrictMaterial(dID);

                Renderer tileRenderer = newTile.GetComponent<Renderer>();
                if (tileRenderer != null)
                {
                    if (k == 0 && matStartTile != null) tileRenderer.material = matStartTile;
                    else if (k == 10 && matHeritageInspection != null) tileRenderer.material = matHeritageInspection;
                    else if (k == 20 && matHeritageCourier != null) tileRenderer.material = matHeritageCourier;
                    else if (k == 30 && matExpeditionRetreat != null) tileRenderer.material = matExpeditionRetreat;
                    else if (k % 5 == 0 && matEvent != null) tileRenderer.material = matEvent;
                    else if (districtMat != null) tileRenderer.material = districtMat;
                    else if (matBuilding != null) tileRenderer.material = matBuilding;
                    else
                    {
                        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
                        if (litShader == null) litShader = Shader.Find("Standard");
                        tileRenderer.sharedMaterial = new Material(litShader) { color = new Color(0.5f, 0.8f, 0.5f) };
                    }
                }

                // Generate Outline border around the tile quad
                GameObject outlineObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                outlineObj.name = "TileOutline";
                outlineObj.transform.SetParent(newTile.transform);
                outlineObj.transform.localPosition = new Vector3(0, 0, 0.002f);
                outlineObj.transform.localRotation = Quaternion.identity;
                outlineObj.transform.localScale = new Vector3(outlineScaleMultiplier, outlineScaleMultiplier, 1f);
                DestroyImmediate(outlineObj.GetComponent<Collider>());

                Renderer outRend = outlineObj.GetComponent<Renderer>();
                if (outRend != null)
                {
                    Shader unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
                    if (unlitShader == null) unlitShader = Shader.Find("Unlit/Color");
                    Material outMat = new Material(unlitShader) { color = defaultOutlineColor };
                    outRend.material = outMat;
                }

                TileData tileData = newTile.AddComponent<TileData>();
                tileData.tileIndex = k;
                tileData.tileType = tType;
                tileData.cornerType = cType;
                tileData.tileName = tName;
                tileData.districtID = dID;
                tileData.colorGroup = dID > 0 ? "District_" + dID : "Corner_" + k;
                tileData.tileRenderer = tileRenderer;
                tileData.outlineRenderer = outRend;
                tileData.RefreshTileUI();

                SpawnTileProp(newTile.transform, tileData);
            }
        }

        SpawnCenterPlatformProps(centerPlatform.transform);
        Debug.Log("Board generated with corner materials (0, 10, 20, 30), district materials, outlines, and props.");
    }

    private int GetDistrictID(int index)
    {
        if (index >= 1 && index <= 4) return 1;
        if (index >= 6 && index <= 9) return 2;
        if (index >= 11 && index <= 12) return 3;
        if (index >= 13 && index <= 14) return 4;
        if (index >= 16 && index <= 19) return 5;
        if (index >= 21 && index <= 22) return 6;
        if (index >= 23 && index <= 24) return 7;
        if (index >= 26 && index <= 27) return 8;
        if (index >= 28 && index <= 29) return 9;
        if (index >= 31 && index <= 34) return 10;
        if (index >= 36 && index <= 39) return 11;
        return 0;
    }

    private Material GetDistrictMaterial(int districtId)
    {
        if (districtId >= 1 && districtId <= 11 && districtMaterials != null)
        {
            int idx = districtId - 1;
            if (idx < districtMaterials.Length && districtMaterials[idx] != null)
            {
                return districtMaterials[idx];
            }
        }
        return null;
    }

    private void SpawnTileProp(Transform tileTransform, TileData tileData)
    {
        GameObject prefabToSpawn = null;
        Vector3 localOffset = new Vector3(0f, 0f, -0.35f);
        Vector3 localRot = new Vector3(-90f, 0f, 0f);
        Vector3 scaleToUse = defaultBuildingScale;

        if (customTilePlacements != null)
        {
            foreach (var item in customTilePlacements)
            {
                if (item.tileIndex == tileData.tileIndex && item.prefab != null)
                {
                    prefabToSpawn = item.prefab;
                    if (item.localOffset != Vector3.zero) localOffset = item.localOffset;
                    localRot = item.localEulerAngles;
                    scaleToUse = item.localScale != Vector3.zero ? item.localScale : defaultBuildingScale;
                    break;
                }
            }
        }

        if (prefabToSpawn == null)
        {
            if (tileData.tileType == TileType.CulturalBuilding && defaultCulturalBuildingPrefab != null)
            {
                prefabToSpawn = defaultCulturalBuildingPrefab;
                scaleToUse = defaultBuildingScale;
            }
            else if (tileData.tileType == TileType.CornerSpecial && defaultSakuraTreePrefab != null)
            {
                prefabToSpawn = defaultSakuraTreePrefab;
                scaleToUse = defaultSakuraScale;
            }
        }

        if (prefabToSpawn == null) return;

        GameObject prop = InstantiateProp(prefabToSpawn, tileTransform);
        prop.name = $"Prop_{tileData.tileName}_{tileData.tileIndex}";
        prop.transform.localPosition = localOffset;
        prop.transform.localRotation = Quaternion.Euler(localRot);
        prop.transform.localScale = scaleToUse;
    }

    private void SpawnCenterPlatformProps(Transform centerTransform)
    {
        if (centerPlatformPrefabs == null || centerPlatformPrefabs.Length == 0) return;

        int count = centerPlatformPrefabs.Length;
        for (int i = 0; i < count; i++)
        {
            GameObject prefab = centerPlatformPrefabs[i];
            if (prefab == null) continue;

            float angle = (Mathf.PI * 2f / count) * i;
            Vector3 offset = new Vector3(Mathf.Cos(angle) * centerRadius, Mathf.Sin(angle) * centerRadius, -0.2f);

            GameObject prop = InstantiateProp(prefab, centerTransform);
            prop.name = $"CenterLandmark_{i}";
            prop.transform.localPosition = offset;
            prop.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            prop.transform.localScale = centerPlatformPropScale;
        }
    }

    private GameObject InstantiateProp(GameObject prefab, Transform parent)
    {
#if UNITY_EDITOR
        if (!Application.isPlaying)
        {
            GameObject editorObj = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            editorObj.transform.SetParent(parent);
            return editorObj;
        }
#endif
        return Instantiate(prefab, parent);
    }

    private void CreateInvisibleWall(string name, Vector3 localPos, Vector3 scale, float height)
    {
        GameObject wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
        wall.name = name;
        wall.transform.position = transform.position + localPos + new Vector3(0, height / 2f, 0);
        wall.transform.localScale = scale;
        wall.transform.SetParent(transform);
        Renderer wallRend = wall.GetComponent<Renderer>();
        if (wallRend != null) wallRend.enabled = false;
    }
}

#if UNITY_EDITOR
[CustomEditor(typeof(BoardGenerator))]
public class BoardGeneratorEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        BoardGenerator generator = (BoardGenerator)target;
        GUILayout.Space(10);
        GUI.backgroundColor = Color.green;
        if (GUILayout.Button("Generate Colored Board", GUILayout.Height(40)))
        {
            generator.GenerateBoard();
        }
    }
}
#endif