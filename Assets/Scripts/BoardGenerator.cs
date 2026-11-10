using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteInEditMode]
public class BoardGenerator : MonoBehaviour
{
    public GameObject tilePrefab;

    [Header("棋盘设置")]
    [Range(4, 20)]
    public int tilesPerSide = 10;
    public float tileSize = 2.0f;
    public float spacing = 0.4f;
    public float platformMargin = 0.5f;

    [Header("材质设置")]
    public Material matBuilding; // 普通地产
    public Material matStart;    // 起点
    public Material matEvent;    // 机会/事件
    public Material matPlatform; // 中间平台
    public Material matRetreat;  // ★ 新增：远征撤退格

    public void GenerateBoard()
    {
        // 1. 清理旧的物体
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
            Debug.LogWarning("请先拖入 Tile Prefab！");
            return;
        }

        // 2. 核心数学计算
        float step = tileSize + spacing;
        float outerLength = (tilesPerSide * tileSize) + ((tilesPerSide - 1) * spacing);
        float halfLength = outerLength / 2.0f;

        // 3. 生成中间的大平台
        GameObject centerPlatform = GameObject.CreatePrimitive(PrimitiveType.Cube);
        centerPlatform.name = "CenterPlatform";
        centerPlatform.transform.position = transform.position + new Vector3(0, -0.05f, 0);

        float platformSize = outerLength + (platformMargin * 2f);
        centerPlatform.transform.localScale = new Vector3(platformSize, 0.2f, platformSize);
        centerPlatform.transform.SetParent(transform);

        if (matPlatform != null) centerPlatform.GetComponent<Renderer>().material = matPlatform;

        int currentTileIndex = 0;
        float edgePosition = halfLength - (tileSize / 2.0f);

        // 4. 生成四条边的格子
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

                // === 给格子赋不同颜色材质的逻辑 ===
                if (currentTileIndex == 0) // 起点 (Start)
                {
                    if (matStart != null) newTile.GetComponent<Renderer>().material = matStart;
                }
                else if (currentTileIndex == 10) // ★ 远征撤退格 (Retreat)
                {
                    if (matRetreat != null) newTile.GetComponent<Renderer>().material = matRetreat;
                }
                else if (currentTileIndex % 5 == 0) // 每 5 格一个事件/机会 (Event)
                {
                    if (matEvent != null) newTile.GetComponent<Renderer>().material = matEvent;
                }
                else // 其他是普通建筑地产 (Building)
                {
                    if (matBuilding != null) newTile.GetComponent<Renderer>().material = matBuilding;
                }

                currentTileIndex++;
            }
        }

        Debug.Log("棋盘生成成功，并已分配所有特殊材质！");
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
        if (GUILayout.Button("一键生成上色棋盘", GUILayout.Height(40)))
        {
            generator.GenerateBoard();
        }
    }
}
#endif