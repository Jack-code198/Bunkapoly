using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A pile of snow. A player standing within Radius can hold E to make snowballs (see PlayerControl "Combat - snowball ammo").
/// Never runs out. Make one with Bunkapoly > Create Snow Pile (or "Setup Brawl Mode" makes four).
/// </summary>
public class SnowPile : MonoBehaviour
{
    [Tooltip("How close (metres, from the pile centre) a player must stand to make snowballs.")]
    public float radius = 1.6f;
    [Tooltip("Brawl: how many snowballs this pile holds. Empty = it disappears and comes back later (BrawlMatch decides when). Training: never runs out.")]
    public int maxStock = 6;

    /// <summary>Snowballs left. -1 = endless (Training / no network).</summary>
    [System.NonSerialized] public int stock = -1;
    public bool IsEmpty => stock == 0;
    /// <summary>Somebody made a snowball here (BrawlMatchManager tells the host).</summary>
    public static event System.Action<SnowPile> Taken;
    private Vector3 baseScale;
    private bool baseScaleSet;

    private void Awake() { baseScale = transform.localScale; baseScaleSet = true; }

    /// <summary>Called when a player makes one snowball here.</summary>
    public void TakeOne()
    {
        if (stock > 0) SetStock(stock - 1);   // shown at once; the host's count follows
        Taken?.Invoke(this);
    }

    /// <summary>Snowballs left (-1 = endless). The pile shrinks as it empties and is hidden at 0.</summary>
    public void SetStock(int s)
    {
        if (stock == 0 && s != 0 && Application.isPlaying) Sfx.At(Sfx.B?.pileRefill, transform.position);   // came back
        stock = s;
        if (!baseScaleSet) { baseScale = transform.localScale; baseScaleSet = true; }
        bool show = stock != 0;
        foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) r.enabled = show;
        float k = stock < 0 ? 1f : Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(stock / (float)Mathf.Max(1, maxStock)));
        transform.localScale = baseScale * k;
    }

    private static readonly List<SnowPile> all = new List<SnowPile>();

    private void OnEnable() { if (!all.Contains(this)) all.Add(this); }
    private void OnDisable() { all.Remove(this); }

    /// <summary>The closest pile within its radius of this position, or null.</summary>
    public static SnowPile FindNear(Vector3 pos)
    {
        SnowPile best = null; float bestD = float.MaxValue;
        foreach (SnowPile p in all)
        {
            if (p == null || p.IsEmpty) continue;
            Vector3 d = p.transform.position - pos; d.y = 0f;
            float m = d.magnitude;
            if (m <= p.radius && m < bestD) { bestD = m; best = p; }
        }
        return best;
    }

    /// <summary>The closest pile anywhere (null if there is none).</summary>
    public static SnowPile Nearest(Vector3 pos)
    {
        SnowPile best = null; float bestD = float.MaxValue;
        foreach (SnowPile p in all)
        {
            if (p == null || p.IsEmpty) continue;
            Vector3 d = p.transform.position - pos; d.y = 0f;
            if (d.sqrMagnitude < bestD) { bestD = d.sqrMagnitude; best = p; }
        }
        return best;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.6f, 0.85f, 1f, 0.8f);
        Gizmos.DrawWireSphere(transform.position, radius);
    }
}
