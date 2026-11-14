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
    public Material matBuilding; // Normal property
    public Material matStart;    // Start tile
    public Material matEvent;    // Opportunity / Event tile
    public Material matPlatform; // Center platform
    public Material matRetreat;  // ★ New: Expedition retreat tile

    public void GenerateBoard()
    {
        // 1. Clean up old child objects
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

        // 3. Generate the large center platform
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Cube);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.05f, 0);

        float platformSize = outerLength + (platformMargin * 2f);
        centerPlatform.transform.localScale = new Vector3(platformSize, 0.2f, platformSize);
        centerPlatform.transform.SetParent(transform);

        if (matPlatform != null) centerPlatform.GetComponent<Renderer>().material = matPlatform;

        int currentTileIndex = 0;
        float edgePosition = halfLength - (tileSize / 2.0f);

        // 4. Generate tiles along the 4 sides
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < tilesPerSide; j++)
            {
                Vector3 localSpawnPos = Vector3.zero;
                float currentCoord = -halfLength + (tileSize / 2.0f) + (j * step);

                if (i == 0) localSpawnPos = new Vector3(currentCoord, 0.1f, -edgePosition);
                else if (i == 1) localSpawnPos = new Vector3(edgePosition, 0.1f, currentCoord);
                else if (i == 2) localSpawnPos = new Vector3(-currentCoord, 0.1f, edgePosition);
                else if (i == 3) localSpawnPos = new Vector3(-edgePosition, 0.1f, -currentCoord);

                GameObject newTile = Instantiate(tilePrefab, transform.position + localSpawnPos, Quaternion.identity, transform);
                newTile.transform.localScale = new Vector3(tileSize, 0.2f, tileSize);
                newTile.name = "Tile_" + currentTileIndex;

                // === Logic for assigning different color materials to tiles ===
                if (currentTileIndex == 0) // Start tile
                {
                    if (matStart != null) newTile.GetComponent<Renderer>().material = matStart;
                }
                else if (currentTileIndex == 10) // ★ Expedition retreat tile
                {
                    if (matRetreat != null) newTile.GetComponent<Renderer>().material = matRetreat;
                }
                else if (currentTileIndex % 5 == 0) // Every 5th tile is an event tile
                {
                    if (matEvent != null) newTile.GetComponent<Renderer>().material = matEvent;
                }
                else // Default to normal building property
                {
                    if (matBuilding != null) newTile.GetComponent<Renderer>().material = matBuilding;
                }

                currentTileIndex++;
            }
        }

        Debug.Log("Board generated successfully with all materials assigned!");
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
        if (GUILayout.Button("Generate & Color Board", GUILayout.Height(40)))
        {
            generator.GenerateBoard();
        }
    }
}
#endif