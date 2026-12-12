using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Simple AI for a bot in the multiplayer brawl. Runs only on the host, on BrawlPlayers marked as bots.
/// It "presses buttons" through PlayerControl.BotInput, so bots use exactly the same moves, animations,
/// damage and network sync as human players:
///  - walks to the nearest living player and punches (sometimes a knee or a combo),
///  - from medium range aims and throws snowballs,
///  - out of snowballs: walks to a snow pile and makes more,
///  - gets unstuck by side-stepping / jumping when something blocks it.
/// Added automatically by BrawlPlayer - nothing to set up.
/// </summary>
[DefaultExecutionOrder(-80)]   // fills the input before PlayerControl reads it
public class BrawlBot : MonoBehaviour
{
    public enum Difficulty { Easy, Normal, Hard }
    public Difficulty difficulty = Difficulty.Normal;

    private BrawlPlayer me;
    private PlayerControl pc;
    private PlayerControl.BotInput input;

    private BrawlPlayer target;
    private float retargetTimer, attackCooldown, comboWindow, aimTimer, thinkTimer;
    private bool wantCombo, aimingThrow;
    private Vector3 lastPos; private float stuckTimer, sidestepTimer; private Vector3 sidestepDir;
    private SnowPile goingToPile;
    private float aimError;

    // tuning per difficulty
    private float AttackDelay => difficulty == Difficulty.Easy ? 1.3f : difficulty == Difficulty.Normal ? 0.8f : 0.45f;
    private float ReactionJitter => difficulty == Difficulty.Easy ? 0.5f : difficulty == Difficulty.Normal ? 0.3f : 0.12f;
    private float AimSpread => difficulty == Difficulty.Easy ? 1.2f : difficulty == Difficulty.Normal ? 0.6f : 0.25f;
    private float ThrowChance => difficulty == Difficulty.Easy ? 0.25f : difficulty == Difficulty.Normal ? 0.45f : 0.6f;

    public void Init(BrawlPlayer owner, PlayerControl control, Difficulty diff)
    {
        me = owner; pc = control; difficulty = diff;
        input = new PlayerControl.BotInput();
        pc.BeginBotControl(input);
        lastPos = transform.position;
        attackCooldown = Random.Range(0.5f, 1.5f);
    }

    private void Update()
    {
        if (me == null || pc == null || input == null) return;

        // one-frame buttons
        input.attack = false; input.jump = false;
        input.move = Vector2.zero; input.run = false; input.gather = false; input.kneeHeld = false;
        input.kick = false; input.flipKick = false; input.roll = false;

        if (!me.Alive.Value || !BrawlMatchManager.AllowFighting) { input.aimHeld = false; return; }

        float dt = Time.deltaTime;
        attackCooldown -= dt; retargetTimer -= dt; comboWindow -= dt; thinkTimer -= dt;

        if (retargetTimer <= 0f || target == null || !target.IsSpawned || !target.Alive.Value)
        {
            target = NearestEnemy();
            retargetTimer = Random.Range(0.8f, 1.6f);
        }

        // 1) out of snowballs and nobody right next to us: go make some
        float distT = target != null ? Flat(target.transform.position - transform.position).magnitude : 999f;
        if (pc.limitSnowballs && pc.Snowballs == 0 && distT > 3.5f)
        {
            if (goingToPile != null && goingToPile.IsEmpty) goingToPile = null;
            if (goingToPile == null) goingToPile = NearestPile();
            if (goingToPile != null && GatherAt(goingToPile)) return;
        }
        if (pc.Snowballs >= Mathf.Min(3, pc.maxSnowballs) || distT < 3f || (goingToPile != null && goingToPile.IsEmpty)) goingToPile = null;
        if (goingToPile != null && GatherAt(goingToPile)) return;

        if (target == null) { Wander(); return; }

        Vector3 to = Flat(target.transform.position - transform.position);
        float yawTo = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
        float melee = Mathf.Max(0.8f, pc.punch.range + pc.punch.radius * 0.8f);

        // 2) finishing a combo
        if (wantCombo && comboWindow > 0f && pc.IsAttacking)
        {
            input.yaw = yawTo;
            if (Random.value < 0.25f) input.attack = true;   // keep clicking
            return;
        }
        wantCombo = false;

        // 3) aiming a throw
        if (aimingThrow)
        {
            input.aimHeld = true;
            input.yaw = yawTo;
            input.hasAimPoint = true;
            Vector3 chest = target.transform.position + Vector3.up * (target.characterHeight * 0.6f);
            Vector3 lead = (target.transform.position - lastTargetPos) / Mathf.Max(0.0001f, dt) * Mathf.Clamp(distT / Mathf.Max(1f, Mathf.Max(pc.snowballSpeed, pc.snowballMinSpeed)), 0f, 1f);
            input.aimPoint = chest + Flat(lead) * 0.8f + Random.insideUnitSphere * aimError;
            aimTimer -= dt;
            if (aimTimer <= 0f && pc.Snowballs > 0) { input.attack = true; aimingThrow = false; attackCooldown = AttackDelay + Random.Range(0.3f, 0.9f); }
            if (distT < melee) aimingThrow = false;
            lastTargetPos = target.transform.position;
            return;
        }
        input.aimHeld = false;
        lastTargetPos = target.transform.position;

        // 4) close: fight
        if (distT <= melee)
        {
            input.yaw = yawTo;
            if (attackCooldown <= 0f && !pc.IsAttacking && !pc.IsStaggered)
            {
                float r = Random.value;
                bool clicked = true;
                if (r < 0.15f) input.kneeHeld = true;                                    // knee
                else if (r < 0.35f && pc.enableKicks) { input.kick = true; clicked = false; }      // MMA kick
                else if (r < 0.45f && pc.enableKicks) { input.flipKick = true; clicked = false; }  // flip kick
                else if (r < 0.52f && pc.enableRoll) { input.roll = true; clicked = false; }       // dodge roll
                else if (r < 0.75f && pc.enableCombo) { wantCombo = true; comboWindow = 1.5f; }   // combo: keep clicking
                input.attack = clicked;
                attackCooldown = AttackDelay + Random.Range(0f, ReactionJitter);
            }
            else if (distT < melee * 0.5f) input.move = new Vector2(Random.value < 0.5f ? -0.6f : 0.6f, -0.5f);   // too close: step back a bit
            return;
        }

        // 5) medium range with snowballs: maybe throw
        if (distT > 4f && distT < 14f && pc.Snowballs > 0 && attackCooldown <= 0f && thinkTimer <= 0f)
        {
            thinkTimer = 0.6f;
            if (Random.value < ThrowChance && HasLineOfSight(target))
            {
                aimingThrow = true;
                aimTimer = 0.35f + Random.Range(0f, ReactionJitter);
                aimError = AimSpread * Mathf.Clamp(distT / 10f, 0.4f, 1.3f);
                return;
            }
        }

        // 6) walk / run there
        MoveTowards(target.transform.position, distT > 6f);
    }

    private Vector3 lastTargetPos;

    private bool GatherAt(SnowPile pile)
    {
        Vector3 to = Flat(pile.transform.position - transform.position);
        if (to.magnitude > pile.radius * 0.6f) { MoveTowards(pile.transform.position, to.magnitude > 6f); return true; }
        if (pc.Snowballs >= pc.maxSnowballs) { goingToPile = null; return false; }
        input.gather = true;   // stand and hold "E"
        return true;
    }

    private void Wander()
    {
        if (thinkTimer <= 0f) { thinkTimer = Random.Range(1.5f, 3f); sidestepDir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward; }
        MoveDir(sidestepDir, false);
    }

    private void MoveTowards(Vector3 worldPos, bool run)
    {
        Vector3 to = Flat(worldPos - transform.position);
        if (to.sqrMagnitude < 0.01f) return;

        // stuck? (wanted to move but barely moved) -> side-step / jump
        float moved = Flat(transform.position - lastPos).magnitude;
        lastPos = transform.position;
        if (sidestepTimer > 0f)
        {
            sidestepTimer -= Time.deltaTime;
            MoveDir((to.normalized + sidestepDir).normalized, false);
            return;
        }
        if (moved < 0.2f * Time.deltaTime && !pc.IsAttacking && !pc.IsStaggered) stuckTimer += Time.deltaTime; else stuckTimer = 0f;
        if (stuckTimer > 0.6f)
        {
            stuckTimer = 0f;
            sidestepTimer = Random.Range(0.5f, 1.0f);
            sidestepDir = Vector3.Cross(Vector3.up, to.normalized) * (Random.value < 0.5f ? 1f : -1f);
            if (Random.value < 0.4f) input.jump = true;
        }
        MoveDir(to.normalized, run);
    }

    private void MoveDir(Vector3 dir, bool run)
    {
        dir = Flat(dir);
        if (dir.sqrMagnitude < 0.0001f) return;
        input.yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        input.move = new Vector2(0f, 1f);   // forward along yaw
        input.run = run;
    }

    private bool HasLineOfSight(BrawlPlayer t)
    {
        Vector3 a = transform.position + Vector3.up * (me.characterHeight * 0.7f);
        Vector3 b = t.transform.position + Vector3.up * (t.characterHeight * 0.6f);
        foreach (RaycastHit h in Physics.RaycastAll(a, (b - a).normalized, Vector3.Distance(a, b), ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.transform.IsChildOf(transform) || h.transform.IsChildOf(t.transform)) continue;
            return false;
        }
        return true;
    }

    private BrawlPlayer NearestEnemy()
    {
        BrawlPlayer best = null; float bestD = float.MaxValue;
        foreach (BrawlPlayer p in BrawlPlayer.All)
        {
            if (p == null || p == me || !p.IsSpawned || !p.Alive.Value) continue;
            float d = Flat(p.transform.position - transform.position).sqrMagnitude;
            if (p.IsBot) d *= 1.5f;   // prefer chasing humans a little
            if (d < bestD) { bestD = d; best = p; }
        }
        return best;
    }

    private SnowPile NearestPile() => SnowPile.Nearest(transform.position);

    private static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
}
