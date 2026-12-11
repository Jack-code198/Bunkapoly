using UnityEngine;

/// <summary>Added automatically to thrown snowballs by PlayerControl. Hits once, puffs, disappears.</summary>
[RequireComponent(typeof(Rigidbody))]
public class Snowball : MonoBehaviour
{
    [HideInInspector] public GameObject owner;
    [HideInInspector] public float force = 4f;
    [HideInInspector] public float damage = 8f;
    [HideInInspector] public LayerMask hitMask = ~0;
    [HideInInspector] public bool logHits = true;
    /// <summary>True for the copies other players see in multiplayer: they only puff, the thrower's own snowball does the damage.</summary>
    [HideInInspector] public bool cosmetic;

    private bool done;
    private Vector3 lastVelocity;
    private Rigidbody body;

    private void Awake()
    {
        // own physics layer: snowballs pass through each other (Project Settings > Physics > collision matrix)
        int l = LayerMask.NameToLayer("Snowball");
        if (l >= 0) gameObject.layer = l;
    }

    private void FixedUpdate()
    {
        if (body == null) body = GetComponent<Rigidbody>();
        if (body != null) lastVelocity = body.linearVelocity;
    }

    /// <summary>A rolling player dodges: the ball goes straight through.</summary>
    private static bool Dodging(Collider col)
    {
        BrawlPlayer bp = col.GetComponentInParent<BrawlPlayer>();
        if (bp != null) return bp.IsRollingNow;
        PlayerControl pc = col.GetComponentInParent<PlayerControl>();
        return pc != null && pc.IsRolling && pc.rollDodges;
    }

    private void OnCollisionEnter(Collision c)
    {
        if (done) return;
        if (owner != null && c.transform.IsChildOf(owner.transform)) return;
        if (Dodging(c.collider))
        {
            Collider mine = GetComponent<Collider>();
            if (mine != null) Physics.IgnoreCollision(mine, c.collider);
            if (body == null) body = GetComponent<Rigidbody>();
            if (body != null) body.linearVelocity = lastVelocity;   // undo the bounce, keep flying
            return;
        }
        done = true;

        Vector3 point = c.contactCount > 0 ? c.GetContact(0).point : transform.position;
        if (!cosmetic && (hitMask.value & (1 << c.gameObject.layer)) != 0)
        {
            Rigidbody rb = GetComponent<Rigidbody>();
            Vector3 dir = rb != null && rb.linearVelocity.sqrMagnitude > 0.01f ? rb.linearVelocity.normalized : transform.forward;
            dir.y = 0f; dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : Vector3.forward;
            PlayerControl.ApplyHit(c.collider, new CombatHit { attacker = owner, attack = "Snowball", point = point, direction = dir, force = force, damage = damage }, logHits);
        }
        bool hitBody = c.collider.GetComponentInParent<ICombatHittable>() != null;
        Sfx.At(hitBody ? Sfx.B?.snowballHit : Sfx.B?.snowballImpact, point);
        Puff(point);
        Destroy(gameObject);
    }

    private static void Puff(Vector3 at)
    {
        GameObject go = new GameObject("SnowPuff");
        go.transform.position = at;
        ParticleSystem ps = go.AddComponent<ParticleSystem>();
        ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        var main = ps.main;
        main.duration = 0.3f; main.loop = false;
        main.startLifetime = new ParticleSystem.MinMaxCurve(0.3f, 0.6f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(1.5f, 3.5f);
        main.startSize = new ParticleSystem.MinMaxCurve(0.04f, 0.1f);
        main.gravityModifier = 1.2f;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        var em = ps.emission; em.rateOverTime = 0f;
        em.SetBursts(new[] { new ParticleSystem.Burst(0f, 16) });
        var sh = ps.shape; sh.shapeType = ParticleSystemShapeType.Sphere; sh.radius = 0.05f;
        var r = go.GetComponent<ParticleSystemRenderer>();
        r.renderMode = ParticleSystemRenderMode.Mesh;
        GameObject tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        r.mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
        Object.Destroy(tmp);
        r.sharedMaterial = PlayerControl.SnowMaterial();
        ps.Play();
        Object.Destroy(go, 1.5f);
    }
}
