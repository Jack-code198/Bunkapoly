using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Builds 4 invisible walls around the edge of the table so a walking player cannot fall off.
/// Put this on the Table object (or any object) - it does NOT change anything else in the scene.
/// Walls are created as children named "TableEdgeWalls_Generated". They sit on the Ignore Raycast layer,
/// so tile clicking / camera raycasts are never blocked by them (a CharacterController still collides).
/// </summary>
[DisallowMultipleComponent]
public class TableEdgeWalls : MonoBehaviour
{
    [Header("Where is the table edge?")]
    [Tooltip("Leave empty = use every Renderer under THIS object to measure the table. Or drag only the table-top renderer(s) here.")]
    public Renderer[] tableRenderers;
    [Tooltip("Tick to type the table area yourself (world space) instead of measuring it.")]
    public bool useManualBounds = false;
    public Vector3 manualCenter = Vector3.zero;
    public Vector3 manualSize = new Vector3(20f, 0f, 20f);

    [Header("Wall shape")]
    [Tooltip("+ = move walls outwards, - = move them inwards (metres) from the measured edge.")]
    public float edgeOffset = 0f;
    public float wallHeight = 3f;
    public float wallThickness = 0.6f;
    [Tooltip("Wall starts this far below the table top, so nobody slips under it.")]
    public float wallDepthBelow = 1f;

    [Header("Options")]
    public bool buildOnStart = true;
    public bool showGizmo = true;

    private const string RootName = "TableEdgeWalls_Generated";
    private Transform root;

    private void Start() { if (buildOnStart) Build(); }

    /// <summary>Turn the walls on/off (e.g. only while in walking mode).</summary>
    public void SetWallsActive(bool on)
    {
        if (root == null) { if (on) Build(); return; }
        root.gameObject.SetActive(on);
    }

    [ContextMenu("Generate walls now")]
    public void Build()
    {
        Remove();
        Bounds b = GetBounds();
        float top = b.max.y;
        float h = wallHeight + wallDepthBelow;
        float cy = top + wallHeight * 0.5f - wallDepthBelow * 0.5f;
        float t = Mathf.Max(0.05f, wallThickness);
        float hx = b.extents.x + edgeOffset, hz = b.extents.z + edgeOffset;
        if (hx < 0.2f || hz < 0.2f) { Debug.LogWarning("[TableEdgeWalls] Table area is too small - check edgeOffset / bounds."); return; }

        GameObject go = new GameObject(RootName);
        go.layer = 2;   // Ignore Raycast
        root = go.transform;
        root.SetParent(transform, true);
        root.position = Vector3.zero;
        root.rotation = Quaternion.identity;
        root.localScale = Vector3.one;

        Vector3 c = new Vector3(b.center.x, cy, b.center.z);
        AddWall("Wall_N", c + new Vector3(0, 0, hz + t * 0.5f), new Vector3(hx * 2f + t * 2f, h, t));
        AddWall("Wall_S", c - new Vector3(0, 0, hz + t * 0.5f), new Vector3(hx * 2f + t * 2f, h, t));
        AddWall("Wall_E", c + new Vector3(hx + t * 0.5f, 0, 0), new Vector3(t, h, hz * 2f));
        AddWall("Wall_W", c - new Vector3(hx + t * 0.5f, 0, 0), new Vector3(t, h, hz * 2f));
    }

    [ContextMenu("Remove generated walls")]
    public void Remove()
    {
        Transform old = transform.Find(RootName);
        while (old != null)
        {
            if (Application.isPlaying) Destroy(old.gameObject); else DestroyImmediate(old.gameObject);
            old = null;
            if (!Application.isPlaying) old = transform.Find(RootName);
        }
        root = null;
    }

    private void AddWall(string n, Vector3 worldPos, Vector3 size)
    {
        GameObject w = new GameObject(n);
        w.layer = 2;
        w.transform.SetParent(root, true);
        w.transform.position = worldPos;
        BoxCollider bc = w.AddComponent<BoxCollider>();
        bc.size = size;
    }

    private Bounds GetBounds()
    {
        if (useManualBounds)
            return new Bounds(manualCenter, new Vector3(manualSize.x, Mathf.Max(0.01f, manualSize.y), manualSize.z));

        List<Renderer> list = new List<Renderer>();
        if (tableRenderers != null && tableRenderers.Length > 0) list.AddRange(tableRenderers);
        else
        {
            Transform gen = transform.Find(RootName);
            foreach (Renderer r in GetComponentsInChildren<Renderer>())
            {
                if (r == null) continue;
                if (gen != null && r.transform.IsChildOf(gen)) continue;
                list.Add(r);
            }
        }
        bool has = false; Bounds b = new Bounds(transform.position, Vector3.zero);
        foreach (Renderer r in list)
        {
            if (r == null || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
        }
        if (!has) b = new Bounds(transform.position, new Vector3(20f, 0.1f, 20f));
        return b;
    }

    private void OnDrawGizmos()
    {
        if (!showGizmo) return;
        Bounds b = GetBounds();
        float hx = b.extents.x + edgeOffset, hz = b.extents.z + edgeOffset;
        Gizmos.color = new Color(1f, 0.3f, 0.1f, 0.9f);
        Vector3 c = new Vector3(b.center.x, b.max.y + wallHeight * 0.5f, b.center.z);
        Gizmos.DrawWireCube(c, new Vector3(hx * 2f, wallHeight, hz * 2f));
    }
}