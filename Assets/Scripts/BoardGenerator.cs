using UnityEngine;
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
    public float platformMargin = 0.5f;

    [Header("Material Settings")]
    public Material matBuilding;
    public Material matStart;
    public Material matEvent;
    public Material matPlatform;
    public Material matRetreat;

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

        // 2. Core math calculations
        float step = tileSize + spacing;
        float outerLength = (tilesPerSide * tileSize) + ((tilesPerSide - 1) * spacing);
        float halfLength = outerLength / 2.0f;

        // 3. Generate central platform
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Cube);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.05f, 0);

        float platformSize = outerLength + (platformMargin * 2f);
        centerPlatform.transform.localScale = new Vector3(platformSize, 0.2f, platformSize);
        centerPlatform.transform.SetParent(transform);

        if (matPlatform != null) centerPlatform.GetComponent<Renderer>().material = matPlatform;

        int totalTiles = tilesPerSide * 4; // Standard 40 tiles for 10 per side
        float edgePosition = halfLength - (tileSize / 2.0f);

        int currentTileIndex = 0;

        // 4. Generate four sides of tiles (Continuous loop without skipping)
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < tilesPerSide; j++)
            {
                Vector3 localSpawnPos = Vector3.zero;
                float currentCoord = -halfLength + (tileSize / 2.0f) + (j * step);

                // Calculate positions for 4 sides forming a closed loop
                if (i == 0) localSpawnPos = new Vector3(currentCoord, 0.1f, -edgePosition); // Bottom side
                else if (i == 1) localSpawnPos = new Vector3(edgePosition, 0.1f, currentCoord);     // Right side
                else if (i == 2) localSpawnPos = new Vector3(-currentCoord, 0.1f, edgePosition);   // Top side
                else if (i == 3) localSpawnPos = new Vector3(-edgePosition, 0.1f, -currentCoord);  // Left side

                GameObject newTile = Instantiate(tilePrefab, transform.position + localSpawnPos, Quaternion.identity, transform);
                newTile.transform.localScale = new Vector3(tileSize, 0.2f, tileSize);
                newTile.name = "Tile_" + currentTileIndex;

                // === Auto adjust text rotation per side so text faces outward/upward correctly ===
                Canvas tileCanvas = newTile.GetComponentInChildren<Canvas>();
                if (tileCanvas != null)
                {
                    float targetZRotation = 0f;
                    if (i == 0) targetZRotation = 0f;      // Bottom row
                    else if (i == 1) targetZRotation = 90f;  // Right row
                    else if (i == 2) targetZRotation = 180f; // Top row
                    else if (i == 3) targetZRotation = 270f;   // Left row

                    // Keep X at 90 for flat layout, adjust Z based on side
                    tileCanvas.transform.localRotation = Quaternion.Euler(90f, 0f, targetZRotation);
                }

                // Configure tile data and names
                TileData tileData = newTile.GetComponent<TileData>();
                if (tileData != null)
                {
                    tileData.tileIndex = currentTileIndex;

                    if (currentTileIndex == 0)
                    {
                        tileData.tileName = "Start / Origin";
                        tileData.tileType = TileType.CornerSpecial;
                    }
                    else if (currentTileIndex == 10)
                    {
                        tileData.tileName = "Expedition Retreat";
                        tileData.tileType = TileType.CornerSpecial;
                    }
                    else if (currentTileIndex % 5 == 0)
                    {
                        tileData.tileName = "Chance & Event";
                        tileData.tileType = TileType.ChanceOrCommunity;
                    }
                    else
                    {
                        tileData.tileName = "Tile " + currentTileIndex;
                        tileData.tileType = TileType.CulturalBuilding;
                    }

                    tileData.RefreshTileUI();
                }

                // Apply materials
                Renderer tileRenderer = newTile.GetComponent<Renderer>();
                if (tileRenderer != null)
                {
                    if (currentTileIndex == 0 && matStart != null)
                        tileRenderer.material = matStart;
                    else if (currentTileIndex == 10 && matRetreat != null)
                        tileRenderer.material = matRetreat;
                    else if (currentTileIndex % 5 == 0 && matEvent != null)
                        tileRenderer.material = matEvent;
                    else if (matBuilding != null)
                        tileRenderer.material = matBuilding;
                }

                currentTileIndex++;
            }
        }

        Debug.Log("Board generated successfully with continuous numbering and aligned text!");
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