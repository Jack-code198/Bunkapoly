using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Particle-effect hook for card events. Put ONE of these in the game scene (empty GameObject "CardVfxManager").
/// Each entry maps a KEY (the text you type in CardData.vfxKey / CardEffect.customKey, e.g. "fire", "smog", "spring")
/// to a Particle System prefab. Nothing breaks if an entry or prefab is missing - the effect is just skipped.
/// </summary>
public class CardVfxManager : MonoBehaviour
{
    public enum Where
    {
        [Tooltip("Spawned at the centre of the board (average of all tiles, or 'Board Center' if assigned).")]
        BoardCenter,
        [Tooltip("Spawned on the tile the effect is aimed at (e.g. each burning building). Falls back to BoardCenter.")]
        Tile,
        [Tooltip("Spawned in front of the main camera (screen-wide effects such as smog / petals / snow).")]
        Camera
    }

    [Serializable]
    public class Entry
    {
        [Tooltip("Key typed on the card, e.g. fire, smog, spring, flood, quake, rain, snow, sandstorm, fireworks")]
        public string key;
        public ParticleSystem prefab;
        public Where where = Where.BoardCenter;
        [Tooltip("Destroy the spawned effect after this many seconds.")]
        public float lifetime = 6f;
        [Tooltip("Offset from the spawn point (world units).")]
        public Vector3 offset = Vector3.zero;
        [Tooltip("Only for 'Camera': distance in front of the camera.")]
        public float cameraDistance = 10f;
        public float scale = 1f;
    }

    public static CardVfxManager Instance { get; private set; }

    [Tooltip("Optional. If empty, the centre is calculated from all tiles.")]
    public Transform boardCenter;
    public List<Entry> entries = new List<Entry>();

    private readonly Dictionary<string, Entry> map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);

    private void Awake()
    {
        Instance = this;
        Rebuild();
    }

    private void OnDestroy() { if (Instance == this) Instance = null; }

    private void OnValidate() { Rebuild(); }

    private void Rebuild()
    {
        map.Clear();
        foreach (var e in entries)
            if (e != null && !string.IsNullOrWhiteSpace(e.key)) map[e.key.Trim()] = e;
    }

    /// <summary>Plays the effect for 'key'. tileIndex = board index or -1.</summary>
    public static void Play(string key, int tileIndex, int seat)
    {
        if (string.IsNullOrWhiteSpace(key) || Instance == null) return;
        Instance.PlayInternal(key.Trim(), tileIndex);
    }

    private void PlayInternal(string key, int tileIndex)
    {
        if (!map.TryGetValue(key, out Entry e) || e.prefab == null)
        {
            Debug.Log($"[CardVfx] No particle prefab set for key '{key}'.");
            return;
        }

        Vector3 pos;
        Where w = e.where;
        if (w == Where.Tile && !TryTilePos(tileIndex, out pos)) { w = Where.BoardCenter; }

        switch (w)
        {
            case Where.Camera:
                Camera cam = Camera.main;
                pos = cam != null ? cam.transform.position + cam.transform.forward * e.cameraDistance : BoardCentre();
                break;
            case Where.Tile:
                TryTilePos(tileIndex, out pos);
                break;
            default:
                pos = BoardCentre();
                break;
        }

        Debug.Log($"[CardVfx] '{key}' on board tile {tileIndex} at {pos + e.offset} (where={w})");
        ParticleSystem ps = Instantiate(e.prefab, pos + e.offset, e.prefab.transform.rotation);
        if (!Mathf.Approximately(e.scale, 1f)) ps.transform.localScale *= e.scale;
        if (w == Where.Camera && Camera.main != null) ps.transform.SetParent(Camera.main.transform, true);
        if (w == Where.Camera)
        {
            // Screen-wide effects (smog ...): always draw BEHIND the UI (timer, HUD) and never get clipped to a small on-screen size.
            foreach (ParticleSystemRenderer r in ps.GetComponentsInChildren<ParticleSystemRenderer>(true))
            {
                r.sortingOrder = Mathf.Min(r.sortingOrder, -1000);
                r.maxParticleSize = Mathf.Max(r.maxParticleSize, 10f);
                r.minParticleSize = 0f;
            }
        }
        ps.Play(true);
        Destroy(ps.gameObject, Mathf.Max(0.5f, e.lifetime));
    }

    private bool TryTilePos(int boardIndex, out Vector3 pos)
    {
        pos = Vector3.zero;
        if (boardIndex < 0 || NetworkGameState.Instance == null) return false;
        TileData td = NetworkGameState.Instance.TileAt(boardIndex);
        if (td == null) return false;
        // The fire burns where the BUILDING stands (same spot TileData spawns the building), not on the tile itself.
        Transform anchor = td.buildingAnchor;
        Vector3 basePos = anchor != null ? anchor.position : td.transform.TransformPoint(td.tileImageTopLocalOffset);
        pos = basePos + td.buildingPositionOffset;
        return true;
    }

    private Vector3 BoardCentre()
    {
        if (boardCenter != null) return boardCenter.position;
        TileData[] tiles = FindObjectsByType<TileData>(FindObjectsSortMode.None);
        if (tiles == null || tiles.Length == 0) return Vector3.zero;
        Vector3 sum = Vector3.zero;
        foreach (var t in tiles) sum += t.transform.position;
        return sum / tiles.Length;
    }
}