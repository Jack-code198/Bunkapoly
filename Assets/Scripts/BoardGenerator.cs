using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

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
    public Material matStart;
    public Material matEvent;
    public Material matPlatform;
    public Material matRetreat;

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
        if (matBlack == null) matBlack = new Material(Shader.Find("Universal Render Pipeline/Unlit")) { color = Color.black };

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

        // 2. Center platform
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Quad);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.04f, 0);
        centerPlatform.transform.rotation = Quaternion.Euler(90, 0, 0);
        centerPlatform.transform.localScale = new Vector3(innerSize, innerSize, 1);
        centerPlatform.transform.SetParent(transform);

        if (matPlatform != null) centerPlatform.GetComponent<Renderer>().material = matPlatform;
        else centerPlatform.GetComponent<Renderer>().sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.95f, 0.95f, 0.9f) };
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
                Vector3 localSpawnPos = Vector3.zero;
                Vector3 tileScale = Vector3.one;
                string tName = "";
                TileType tType = TileType.CulturalBuilding;

                if (i == 0)
                {
                    tileScale = new Vector3(cornerSize, cornerSize, 1);
                    if (side == 0) { localSpawnPos = new Vector3(-cornerCenterOffset, 0, -cornerCenterOffset); tName = "START"; tType = TileType.CornerSpecial; }
                    else if (side == 1) { localSpawnPos = new Vector3(cornerCenterOffset, 0, -cornerCenterOffset); tName = "JAIL"; tType = TileType.CornerSpecial; }
                    else if (side == 2) { localSpawnPos = new Vector3(cornerCenterOffset, 0, cornerCenterOffset); tName = "FREE"; tType = TileType.CornerSpecial; }
                    else if (side == 3) { localSpawnPos = new Vector3(-cornerCenterOffset, 0, cornerCenterOffset); tName = "GO TO JAIL"; tType = TileType.CornerSpecial; }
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

                TileData tileData = newTile.AddComponent<TileData>();
                tileData.tileIndex = k;
                tileData.tileType = tType;
                tileData.tileName = tName;
                tileData.RefreshTileUI();

                Renderer tileRenderer = newTile.GetComponent<Renderer>();
                if (tileRenderer != null)
                {
                    if (k == 0 && matStart != null) tileRenderer.material = matStart;
                    else if (k == 10 && matRetreat != null) tileRenderer.material = matRetreat;
                    else if (k % 5 == 0 && matEvent != null) tileRenderer.material = matEvent;
                    else if (matBuilding != null) tileRenderer.material = matBuilding;
                    else tileRenderer.sharedMaterial = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = new Color(0.5f, 0.8f, 0.5f) };
                }
            }
        }
        Debug.Log("Board generated with ultra-high air walls.");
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