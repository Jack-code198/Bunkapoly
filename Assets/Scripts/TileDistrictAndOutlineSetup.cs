using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

[ExecuteInEditMode]
public class TileDistrictAndOutlineSetup : MonoBehaviour
{
    [Header("Board Reference (Optional)")]
    public BoardGenerator boardGenerator;

    [Header("Outline Border Settings")]
    [Tooltip("Border thickness in local space (0.03 - 0.06 gives a clean non-overlapping edge)")]
    public float borderThickness = 0.045f;
    [Tooltip("Height offset above tile surface to prevent Z-fighting")]
    public float heightOffset = 0.015f;
    public Color defaultOutlineColor = new Color(0.35f, 0.35f, 0.35f, 0.85f);

    [Header("Corner IP Settings")]
    public int inspectionPenaltyIP = 150;
    public int retreatRewardIP = 60;

    public void ApplySetupToExistingTiles()
    {
        if (boardGenerator == null)
        {
            boardGenerator = GetComponent<BoardGenerator>();
            if (boardGenerator == null) boardGenerator = FindAnyObjectByType<BoardGenerator>();
        }

        Shader outlineShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (outlineShader == null) outlineShader = Shader.Find("Unlit/Color");

        for (int k = 0; k < 40; k++)
        {
            Transform tileTransform = null;

            if (boardGenerator != null && boardGenerator.generatedTiles != null &&
                k < boardGenerator.generatedTiles.Length && boardGenerator.generatedTiles[k] != null)
            {
                tileTransform = boardGenerator.generatedTiles[k];
            }
            else
            {
                GameObject found = GameObject.Find("Tile_" + k);
                if (found != null) tileTransform = found.transform;
            }

            if (tileTransform == null) continue;

            TileData tileData = tileTransform.GetComponent<TileData>();
            if (tileData == null)
            {
                tileData = tileTransform.gameObject.AddComponent<TileData>();
            }

            tileData.tileIndex = k;
            tileData.inspectionPenaltyIP = inspectionPenaltyIP;
            tileData.retreatRewardIP = retreatRewardIP;

            if (tileData.tileRenderer == null)
            {
                tileData.tileRenderer = tileTransform.GetComponent<Renderer>();
            }

            // Configure corner tiles (0, 10, 20, 30)
            if (k == 0)
            {
                tileData.tileType = TileType.CornerSpecial;
                tileData.cornerType = CornerSpecialType.Start;
                tileData.tileName = "START";
                tileData.districtID = 0;
                tileData.colorGroup = "Corner_0";
            }
            else if (k == 10)
            {
                tileData.tileType = TileType.CornerSpecial;
                tileData.cornerType = CornerSpecialType.HeritageInspection;
                tileData.tileName = "Heritage Inspection";
                tileData.districtID = 0;
                tileData.colorGroup = "Corner_10";
            }
            else if (k == 20)
            {
                tileData.tileType = TileType.CornerSpecial;
                tileData.cornerType = CornerSpecialType.HeritageCourier;
                tileData.tileName = "Heritage Courier";
                tileData.districtID = 0;
                tileData.colorGroup = "Corner_20";
            }
            else if (k == 30)
            {
                tileData.tileType = TileType.CornerSpecial;
                tileData.cornerType = CornerSpecialType.ExpeditionRetreat;
                tileData.tileName = "Expedition Retreat";
                tileData.districtID = 0;
                tileData.colorGroup = "Corner_30";
            }
            else if (k % 5 == 0)
            {
                tileData.tileType = TileType.ChanceOrCommunity;
                tileData.cornerType = CornerSpecialType.None;
                tileData.tileName = "CHANCE";
                tileData.districtID = 0;
                tileData.colorGroup = "Chance_" + k;
            }
            else
            {
                tileData.tileType = TileType.CulturalBuilding;
                tileData.cornerType = CornerSpecialType.None;
                tileData.tileName = "District " + k;
                int dID = GetDistrictID(k);
                tileData.districtID = dID;
                tileData.colorGroup = dID > 0 ? "District_" + dID : "DefaultGroup";
            }

            // Remove old single-quad TileOutline if present to avoid overlap/Z-fighting
            Transform oldOutline = tileTransform.Find("TileOutline");
            if (oldOutline != null)
            {
                if (Application.isPlaying) Destroy(oldOutline.gameObject);
                else DestroyImmediate(oldOutline.gameObject);
            }

            // Create clean 4-bar border group without overlapping neighboring tiles
            Renderer borderRenderer = BuildCleanBorder(tileTransform, outlineShader);
            tileData.outlineRenderer = borderRenderer;

            tileData.RefreshTileUI();
        }

        Debug.Log("Updated tiles with clean non-overlapping 4-bar borders (zero Z-fighting).");
    }

    private Renderer BuildCleanBorder(Transform tileTransform, Shader shader)
    {
        Transform existingGroup = tileTransform.Find("TileBorderGroup");
        if (existingGroup != null)
        {
            if (Application.isPlaying) Destroy(existingGroup.gameObject);
            else DestroyImmediate(existingGroup.gameObject);
        }

        GameObject groupObj = new GameObject("TileBorderGroup");
        groupObj.transform.SetParent(tileTransform);
        groupObj.transform.localPosition = Vector3.zero;
        groupObj.transform.localRotation = Quaternion.identity;
        groupObj.transform.localScale = Vector3.one;

        Material sharedBorderMat = new Material(shader) { color = defaultOutlineColor };

        // In local Quad space (after 90 deg X rotation): local X is width, local Y is height, local -Z is upward
        float zPos = -heightOffset;
        float halfSpan = 0.5f - (borderThickness * 0.5f);
        float fullSpan = 1.0f;

        CreateBorderBar("Border_Top", groupObj.transform,
            new Vector3(0f, halfSpan, zPos),
            new Vector3(fullSpan, borderThickness, 1f),
            sharedBorderMat, shader);

        CreateBorderBar("Border_Bottom", groupObj.transform,
            new Vector3(0f, -halfSpan, zPos),
            new Vector3(fullSpan, borderThickness, 1f),
            sharedBorderMat, shader);

        float innerHeight = Mathf.Max(0.05f, 1.0f - borderThickness * 2f);
        CreateBorderBar("Border_Left", groupObj.transform,
            new Vector3(-halfSpan, 0f, zPos),
            new Vector3(borderThickness, innerHeight, 1f),
            sharedBorderMat, shader);

        CreateBorderBar("Border_Right", groupObj.transform,
            new Vector3(halfSpan, 0f, zPos),
            new Vector3(borderThickness, innerHeight, 1f),
            sharedBorderMat, shader);

        // Return first bar renderer as primary outlineRenderer reference
        Transform firstBar = groupObj.transform.Find("Border_Top");
        return firstBar != null ? firstBar.GetComponent<Renderer>() : null;
    }

    private void CreateBorderBar(string barName, Transform parent, Vector3 localPos, Vector3 localScale, Material baseMat, Shader shader)
    {
        GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bar.name = barName;
        bar.transform.SetParent(parent);
        bar.transform.localPosition = localPos;
        bar.transform.localRotation = Quaternion.identity;
        bar.transform.localScale = localScale;

        Collider col = bar.GetComponent<Collider>();
        if (col != null)
        {
            if (Application.isPlaying) Destroy(col);
            else DestroyImmediate(col);
        }

        Renderer rend = bar.GetComponent<Renderer>();
        if (rend != null)
        {
            rend.material = new Material(shader) { color = baseMat.color };
        }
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
}

#if UNITY_EDITOR
[CustomEditor(typeof(TileDistrictAndOutlineSetup))]
public class TileDistrictAndOutlineSetupEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        TileDistrictAndOutlineSetup setup = (TileDistrictAndOutlineSetup)target;
        GUILayout.Space(8);
        if (GUILayout.Button("Apply District & Outline To Existing Tiles", GUILayout.Height(36)))
        {
            setup.ApplySetupToExistingTiles();
        }
    }
}
#endif