using UnityEngine;
using System.Collections.Generic;
#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteInEditMode]
public class BoardGenerator : MonoBehaviour
{
    public GameObject tilePrefab;

    [Header("Board Settings")]
    [Range(4, 20)]
    public int tilesPerSide = 10;
    public float tileSize = 2.0f;
    public float spacing = 0.4f;
    public float platformPadding = 1.0f;

    [Header("Material Settings")]
    public Material matBuilding;
    public Material matStart;
    public Material matEvent;
    public Material matPlatform;
    public Material matRetreat;

    [Header("Generated Data")]
    public Transform[] generatedTiles;

    void Start()
    {
        if (generatedTiles == null || generatedTiles.Length == 0 || generatedTiles[0] == null)
        {
            GenerateBoard();
        }
    }

    public void GenerateBoard()
    {
        // 1. Clear old child objects
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            Transform child = transform.GetChild(i);
            if (child != null)
            {
#if UNITY_EDITOR
                DestroyImmediate(child.gameObject);
#else
                Destroy(child.gameObject);
#endif
            }
        }

        if (tilePrefab == null)
        {
            Debug.LogWarning("Please assign the Tile Prefab first!");
            return;
        }

        int totalTiles = tilesPerSide * 4; // 40 tiles
        generatedTiles = new Transform[totalTiles];

        float outerLength = (tilesPerSide * tileSize) + ((tilesPerSide - 1) * spacing);
        float halfLength = outerLength / 2.0f;

        // 2. Generate large center platform
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Cube);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.05f, 0);

        float platformSize = outerLength + (platformPadding * 2f);
        centerPlatform.transform.localScale = new Vector3(platformSize, 0.1f, platformSize);
        centerPlatform.transform.SetParent(transform);

        Renderer platformRenderer = centerPlatform.GetComponent<Renderer>();
        if (platformRenderer != null)
        {
            if (matPlatform != null)
            {
                platformRenderer.material = matPlatform;
            }
            else
            {
                platformRenderer.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.95f, 0.95f, 0.9f) };
            }
        }

        // 🌟 3. 自动在中央平台四周生成“隐形围墙”（有碰撞体但看不见），彻底防止骰子飞出去！
        float wallHeight = 3.0f;
        float wallThickness = 1.0f;
        float halfPlatform = platformSize / 2f;

        string[] wallNames = { "Wall_North", "Wall_South", "Wall_East", "Wall_West" };
        Vector3[] wallPositions = {
            new Vector3(0, wallHeight / 2f, halfPlatform),   // 北墙
            new Vector3(0, wallHeight / 2f, -halfPlatform),  // 南墙
            new Vector3(halfPlatform, wallHeight / 2f, 0),   // 东墙
            new Vector3(-halfPlatform, wallHeight / 2f, 0)   // 西墙
        };
        Vector3[] wallScales = {
            new Vector3(platformSize, wallHeight, wallThickness), // 北墙尺寸
            new Vector3(platformSize, wallHeight, wallThickness), // 南墙尺寸
            new Vector3(wallThickness, wallHeight, platformSize), // 东墙尺寸
            new Vector3(wallThickness, wallHeight, platformSize)  // 西墙尺寸
        };

        for (int w = 0; w < 4; w++)
        {
            GameObject invisibleWall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            invisibleWall.name = wallNames[w];
            invisibleWall.transform.position = transform.position + wallPositions[w];
            invisibleWall.transform.localScale = wallScales[w];
            invisibleWall.transform.SetParent(centerPlatform.transform);

            // 关掉 MeshRenderer（让墙变成完全透明隐形的），但保留 BoxCollider 物理碰撞！
            Renderer wallRend = invisibleWall.GetComponent<Renderer>();
            if (wallRend != null)
            {
                wallRend.enabled = false;
            }
        }

        // 4. Generate tiles continuously along the square perimeter
        for (int k = 0; k < totalTiles; k++)
        {
            float p = (float)k / totalTiles;
            Vector3 localSpawnPos = Vector3.zero;
            float targetZRotation = 0f;

            if (p < 0.25f) // Bottom side (0 to 9)
            {
                float x = Mathf.Lerp(-halfLength, halfLength, p * 4f);
                localSpawnPos = new Vector3(x, 0.05f, -halfLength);
                targetZRotation = 0f;
            }
            else if (p < 0.5f) // Right side (10 to 19)
            {
                float z = Mathf.Lerp(-halfLength, halfLength, (p - 0.25f) * 4f);
                localSpawnPos = new Vector3(halfLength, 0.05f, z);
                targetZRotation = 90f;
            }
            else if (p < 0.75f) // Top side (20 to 29)
            {
                float x = Mathf.Lerp(halfLength, -halfLength, (p - 0.5f) * 4f);
                localSpawnPos = new Vector3(x, 0.05f, halfLength);
                targetZRotation = 180f;
            }
            else // Left side (30 to 39)
            {
                float z = Mathf.Lerp(halfLength, -halfLength, (p - 0.75f) * 4f);
                localSpawnPos = new Vector3(-halfLength, 0.05f, z);
                targetZRotation = 270f;
            }

            GameObject newTile = Instantiate(tilePrefab, transform.position + localSpawnPos, Quaternion.identity, transform);
            newTile.transform.localScale = new Vector3(tileSize, 0.2f, tileSize);
            newTile.name = "Tile_" + k;

            generatedTiles[k] = newTile.transform;

            Canvas tileCanvas = newTile.GetComponentInChildren<Canvas>();
            if (tileCanvas != null)
            {
                tileCanvas.transform.localRotation = Quaternion.Euler(90f, 0f, targetZRotation);
            }

            TileData tileData = newTile.GetComponent<TileData>();
            if (tileData != null)
            {
                tileData.tileIndex = k;
                if (k == 0)
                {
                    tileData.tileName = "Start / Origin";
                    tileData.tileType = TileType.CornerSpecial;
                }
                else if (k == 10)
                {
                    tileData.tileName = "Expedition Retreat";
                    tileData.tileType = TileType.CornerSpecial;
                }
                else if (k % 5 == 0)
                {
                    tileData.tileName = "Chance & Event";
                    tileData.tileType = TileType.ChanceOrCommunity;
                }
                else
                {
                    tileData.tileName = "Tile " + k;
                    tileData.tileType = TileType.CulturalBuilding;
                }
                tileData.RefreshTileUI();
            }

            Renderer tileRenderer = newTile.GetComponent<Renderer>();
            if (tileRenderer != null)
            {
                if (k == 0 && matStart != null)
                    tileRenderer.material = matStart;
                else if (k == 10 && matRetreat != null)
                    tileRenderer.material = matRetreat;
                else if (k % 5 == 0 && matEvent != null)
                    tileRenderer.material = matEvent;
                else if (matBuilding != null)
                    tileRenderer.material = matBuilding;
            }
        }

        Debug.Log("Board generated successfully with wrapping platform and invisible boundary walls!");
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