using System.Collections.Generic;
using Unity.Cinemachine;
using UnityEngine;

/// <summary>
/// Keeps a board camera OUT of buildings without any colliders: it uses the buildings' own mesh boxes (Renderer.bounds).
///  - If the camera would be inside a building (pagoda, torii, house, TileBuilding_ ...), it is pulled along its line
///    towards what it looks at until it is just outside that building.
///  - A big "room" box that contains the board (the house the table stands in) is kept AROUND the camera instead:
///    the camera never goes through its walls.
/// BoardCameraController adds one to the main, dice and player-follow cameras by itself.
/// </summary>
[ExecuteAlways]
[AddComponentMenu("")]   // added by BoardCameraController
public class BoardCameraGuard : CinemachineExtension
{
    [Tooltip("What the camera looks at (main: the orbit pivot, dice: the dice pivot). Empty = the camera's Look At / Tracking Target.")]
    public Transform pivot;
    private bool hasFirst;
    private float smooth = 1f;
    private Vector3 firstCam;

    // ---- shared building list (one per scene, rebuilt now and then so new TileBuilding_ show up) ----
    // open things (torii gates, lanterns, trees) are NOT here: their box is mostly empty air and would push the camera into the player's face
    public static string[] BuildingWords = { "pagoda", "house", "shrine", "temple", "tower", "castle", "palace", "building", "tilebuilding_" };
    [Tooltip("The camera is never pulled closer than this part of its normal distance. If a building would need more, the camera is left where it is.")]
    public static float MinKeep = 0.6f;
    public static string[] RoomWords = { "house", "room" };
    public static float Padding = 0.25f;

    private static readonly List<Bounds> solids = new List<Bounds>();
    private static readonly List<Bounds> rooms = new List<Bounds>();
    private static float nextRefresh = -1f;
    private static int builtFrame = -1;

    protected override void PostPipelineStageCallback(CinemachineVirtualCameraBase vcam, CinemachineCore.Stage stage, ref CameraState state, float deltaTime)
    {
        if (stage != CinemachineCore.Stage.Body || !Application.isPlaying) return;
        Transform pt = pivot != null ? pivot : (vcam.LookAt != null ? vcam.LookAt : vcam.Follow);
        if (pt == null) return;
        Refresh();

        Vector3 p = pt.position;
        Vector3 cam = state.RawPosition;
        Vector3 toCam = cam - p;
        float dist = toCam.magnitude;
        if (dist < 0.01f) return;
        Vector3 dir = toCam / dist;
        float keep = dist;
        bool roomLimited = false;

        // rooms around the board: stay inside their walls (only a room the camera started in, so a big outdoor
        // "house" box never squeezes a camera that was meant to be outside)
        if (!hasFirst) { hasFirst = true; firstCam = cam; }
        foreach (Bounds r in rooms)
        {
            if (!r.Contains(p) || !r.Contains(firstCam)) continue;
            Bounds inner = r; inner.Expand(-Padding * 2f);
            float exit = ExitDistance(inner, p, dir);
            if (exit < keep) keep = Mathf.Max(0.05f * dist, exit);
            roomLimited = true;
        }

        // buildings: if the camera point is inside one, come closer until it is outside
        for (int guard = 0; guard < 6; guard++)
        {
            Vector3 at = p + dir * keep;
            bool moved = false;
            foreach (Bounds b0 in solids)
            {
                Bounds b = b0; b.Expand(Padding * 2f);
                if (!b.Contains(at) || b.Contains(p)) continue;   // a building around the pivot itself is ignored
                // walk from the camera towards the pivot: where does the line enter this box?
                if (b.IntersectRay(new Ray(p, dir), out float enter) && enter < keep)
                {
                    keep = Mathf.Max(0.05f * dist, enter - 0.01f);
                    moved = true;
                }
            }
            if (!moved) break;
        }

        if (keep < dist * MinKeep) keep = roomLimited ? dist * MinKeep : dist;   // never right up close
        // glide instead of jumping in / out
        float want = keep / dist;
        smooth = deltaTime < 0f ? want : Mathf.MoveTowards(smooth, want, Mathf.Max(0.01f, deltaTime) * (want < smooth ? 3f : 1.5f));
        if (smooth < 0.999f) state.RawPosition = p + dir * (dist * smooth);
    }

    /// <summary>Distance along dir from a point INSIDE box b to where the line leaves it.</summary>
    private static float ExitDistance(Bounds b, Vector3 o, Vector3 d)
    {
        float t = float.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            if (Mathf.Abs(d[i]) < 1e-6f) continue;
            float edge = d[i] > 0f ? b.max[i] : b.min[i];
            float ti = (edge - o[i]) / d[i];
            if (ti >= 0f && ti < t) t = ti;
        }
        return t;
    }

    private static void Refresh()
    {
        if (builtFrame == Time.frameCount) return;
        if (Time.unscaledTime < nextRefresh && builtFrame >= 0) return;
        builtFrame = Time.frameCount;
        nextRefresh = Time.unscaledTime + 2f;
        solids.Clear(); rooms.Clear();

        foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer || r is LineRenderer || r is TrailRenderer) continue;
            if (r.gameObject.name == "SnowOverlay") continue;
            if (r.GetComponentInParent<TileData>() != null && !InBuilding(r.transform)) continue;   // board tiles
            if (r.GetComponentInParent<PlayerController>() != null || r.GetComponentInParent<PlayerControl>() != null) continue;   // pawns
            bool room = HasWord(r.transform, RoomWords);
            if (!room && !InBuilding(r.transform)) continue;
            Bounds b = r.bounds;
            if (b.size.y < 0.02f * Mathf.Max(b.size.x, b.size.z)) continue;   // flat things (floors, mats, signs lying down)
            if (room) rooms.Add(b);
            solids.Add(b);   // a room part that does not contain the board (a single wall) is a normal obstacle
        }
    }

    private static bool InBuilding(Transform t) => HasWord(t, BuildingWords);

    private static bool HasWord(Transform t, string[] words)
    {
        for (int depth = 0; t != null && depth < 12; t = t.parent, depth++)
        {
            string n = t.name.ToLowerInvariant();
            if (n.Contains("dice")) return false;
            foreach (string w in words) if (n.Contains(w)) return true;
        }
        return false;
    }
}
