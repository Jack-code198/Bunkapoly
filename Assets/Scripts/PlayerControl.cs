using System.Collections.Generic;
using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

/// <summary>
/// Everything the 3D player can do, in one script (single player, no network yet).
/// Put on the player character together with a CharacterController (added automatically).
/// WASD / arrows = walk, Shift = run, Space = jump, mouse = turn the camera (Esc = free the cursor, click = lock it again), wheel = zoom.
/// Left click = punch (click again while punching = punch combo), Space + left click (or left click in the air) = knee punch,
/// hold right mouse = aim, + left click = throw a snowball (limited, hold E at a snow pile for more), hold Ctrl = crouch.
/// Run "Bunkapoly > Setup Combat Animations" once so the Animator has the attack / crouch states.
/// </summary>
[RequireComponent(typeof(CharacterController))]
[DefaultExecutionOrder(-50)]
public class PlayerControl : MonoBehaviour
{
    [Header("Start position")]
    [Tooltip("On start, drop the character straight down onto the first collider below it (the table), so he starts exactly on the surface.")]
    public bool snapToGroundOnStart = true;
    [Tooltip("Raise the standing height after snapping, in metres (0 or more). Do NOT use a negative number: a capsule sunk into a collider falls through it. To stand lower, lower the collider itself.")]
    public float groundOffset = 0f;
    public float snapRayStartHeight = 5f;

    [Header("Feet on the ground (model only, not the collider)")]
    [Tooltip("A CharacterController always floats 'Skin Width' above the floor. ON: the model is lowered by that much so the feet touch the table.")]
    public bool sinkModelBySkinWidth = true;
    [Tooltip("Lower the model a bit more (metres) if the feet still float, e.g. when the table's collider is a little higher than its surface. Negative = raise.")]
    public float extraModelSink = 0f;

    /// <summary>
    /// The real size of a character model in world space, from its actual vertices in the current pose.
    /// (Renderer.bounds of a skinned mesh is often padded, so its bottom is BELOW the feet and the model ends up floating.)
    /// </summary>
    public static bool TrueModelBounds(GameObject model, out Bounds b)
    {
        b = new Bounds(); bool any = false;
        if (model == null) return false;
        Mesh tmp = null;
        foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            Bounds rb = r.bounds;   // right scale, but padded (bigger than the mesh)
            Bounds pick = rb;
            if (r is SkinnedMeshRenderer smr && smr.sharedMesh != null)
            {
                if (tmp == null) tmp = new Mesh();
                smr.BakeMesh(tmp, false);
                Vector3[] v = tmp.vertices;
                // Unity versions differ in whether the baked vertices carry the scale: try both ways and keep the one that fits
                // inside the renderer's own box (the real mesh is never bigger than that box, and not much smaller).
                Matrix4x4 m1 = smr.transform.localToWorldMatrix;
                Matrix4x4 m2 = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                Bounds b1 = VertBounds(v, m1), b2 = VertBounds(v, m2);
                bool ok1 = Fits(b1, rb), ok2 = Fits(b2, rb);
                if (ok1 && ok2) pick = b1.size.y >= b2.size.y ? b1 : b2;
                else if (ok1) pick = b1;
                else if (ok2) pick = b2;
            }
            else
            {
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable)
                {
                    Bounds b1 = VertBounds(mf.sharedMesh.vertices, r.transform.localToWorldMatrix);
                    if (Fits(b1, rb)) pick = b1;
                }
            }
            if (!any) { b = pick; any = true; } else b.Encapsulate(pick);
        }
        if (tmp != null) Object.Destroy(tmp);
        return any;
    }

    private static Bounds VertBounds(Vector3[] v, Matrix4x4 m)
    {
        if (v == null || v.Length == 0) return new Bounds();
        Bounds b = new Bounds(m.MultiplyPoint3x4(v[0]), Vector3.zero);
        for (int i = 1; i < v.Length; i++) b.Encapsulate(m.MultiplyPoint3x4(v[i]));
        return b;
    }

    /// <summary>Mesh box plausible inside the renderer box (a little slack for poses outside the authored box).</summary>
    private static bool Fits(Bounds mesh, Bounds box)
    {
        if (mesh.size.y < 1e-5f || box.size.y < 1e-5f) return false;
        float h = mesh.size.y / box.size.y;
        return h > 0.45f && h < 1.15f && Mathf.Abs(mesh.center.x - box.center.x) < box.size.y && Mathf.Abs(mesh.center.z - box.center.z) < box.size.y;
    }

    [Tooltip("Shortly after the start, while standing still, the model is moved so its soles touch the floor IN THE REAL IDLE POSE "
           + "(the idle animation can lift the body compared to the model's default pose, which made the feet float).")]
    public bool autoFitFeet = true;
    private float feetFitTimer = 0.35f;
    private bool feetFitted;
    private float crunchTimer;
    private readonly Sfx.Steps steps = new Sfx.Steps();

    /// <summary>Fit the feet again (e.g. after the model was swapped).</summary>
    public void RefitFeet() { feetFitted = false; feetFitTimer = 0.35f; }

    /// <summary>
    /// Moves <paramref name="model"/> up / down so the lowest point of its mesh, in the pose it has RIGHT NOW, is at <paramref name="floorY"/>.
    /// Call it after the Animator has posed the model (LateUpdate). Ignores silly results (more than 30% of the body height).
    /// </summary>
    public static bool FitFeetNow(Transform model, float floorY)
    {
        if (model == null || !TrueModelBounds(model.gameObject, out Bounds b) || b.size.y < 0.01f) return false;
        float d = floorY - b.min.y;
        Debug.Log("[Feet] " + model.name + ": mesh bottom " + b.min.y.ToString("F3") + ", floor " + floorY.ToString("F3")
                  + ", height " + b.size.y.ToString("F2") + " -> move " + d.ToString("F3") + (Mathf.Abs(d) > b.size.y * 0.3f ? " (too big, skipped)" : ""));
        if (Mathf.Abs(d) > b.size.y * 0.3f) return false;
        model.position += Vector3.up * d;
        return true;
    }

    /// <summary>The surface right under this character (its own colliders ignored). Falls back to <paramref name="fallback"/>.</summary>
    public static float GroundUnder(Transform who, float fallback)
    {
        float best = float.MaxValue, y = fallback;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(who.position.x, fallback + 0.5f, who.position.z), Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (h.collider.transform.IsChildOf(who) || h.collider.GetComponentInParent<CharacterController>() != null) continue;
            if (h.distance < best) { best = h.distance; y = h.point.y; }
        }
        return y;
    }

    [Tooltip("ON: if the floor's collider is a bit higher than the floor you SEE (Mesh / Box Collider not matching the mesh), the feet go down to the visible floor.")]
    public bool feetOnVisibleFloor = true;

    /// <summary>
    /// The floor you SEE under <paramref name="at"/>: the highest vertex of the floor's own mesh near this spot that is not above
    /// the collider floor (and at most 0.5 m below it). Returns <paramref name="colliderFloor"/> if nothing better is found.
    /// </summary>
    public static float VisibleFloorY(Vector3 at, float colliderFloor, Transform ignore, out string what)
    {
        what = "";
        float best = float.NegativeInfinity;
        foreach (RaycastHit h in Physics.RaycastAll(new Vector3(at.x, colliderFloor + 0.5f, at.z), Vector3.down, 1.5f, ~0, QueryTriggerInteraction.Ignore))
        {
            if (ignore != null && h.transform.IsChildOf(ignore)) continue;
            if (h.collider.GetComponentInParent<CharacterController>() != null) continue;
            Renderer r = h.collider.GetComponent<Renderer>();
            if (r == null) r = h.collider.GetComponentInParent<Renderer>();
            MeshFilter mf = r != null ? r.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
            Matrix4x4 m = r.transform.localToWorldMatrix;
            Vector3[] v = mf.sharedMesh.vertices;
            float top = float.NegativeInfinity;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = m.MultiplyPoint3x4(v[i]);
                if (Mathf.Abs(w.x - at.x) > 0.6f || Mathf.Abs(w.z - at.z) > 0.6f) continue;
                if (w.y > colliderFloor + 0.02f || w.y < colliderFloor - 0.5f) continue;
                if (w.y > top) top = w.y;
            }
            if (top > best) { best = top; what = r.name; }
        }
        return float.IsNegativeInfinity(best) ? colliderFloor : Mathf.Min(colliderFloor, best);
    }

    private void TryFitFeet()
    {
        if (!autoFitFeet || feetFitted || animator == null || animator.transform == transform || cc == null || !cc.enabled) return;
        if (GetComponent<BrawlPlayer>() != null) { feetFitted = true; return; }   // BrawlPlayer does it (for every copy)
        if (feetFitTimer > 0f) { feetFitTimer -= Time.deltaTime; return; }
        if (!cc.isGrounded || jumping || busyTimer > 0f || IsCrouching) return;   // wait for a calm standing pose
        float colliderFloor = GroundUnder(transform, transform.position.y + (cc.center.y - cc.height * 0.5f) * transform.lossyScale.y);
        string what = "";
        float floor = feetOnVisibleFloor ? VisibleFloorY(transform.position, colliderFloor, transform, out what) : colliderFloor;
        floor -= extraModelSink;
        float before = animator.transform.position.y;
        bool ok = FitFeetNow(animator.transform, floor);
        feetFitted = true;
        Debug.Log("[PlayerControl] Feet " + (ok ? "fitted" : "NOT fitted (would move too far)") + ": model moved " + ((animator.transform.position.y - before) * 100f).ToString("F1")
                  + " cm. Floor collider y=" + colliderFloor.ToString("F3") + ", visible floor y=" + (floor + extraModelSink).ToString("F3")
                  + (string.IsNullOrEmpty(what) ? " (floor mesh not readable / not found)" : " ('" + what + "' is " + ((colliderFloor - floor - extraModelSink) * 100f).ToString("F1") + " cm below its collider)"), this);
    }

    /// <summary>How far the model is drawn below the bottom of the CharacterController.</summary>
    public float ModelSink
    {
        get
        {
            CharacterController c = cc != null ? cc : GetComponent<CharacterController>();
            return (sinkModelBySkinWidth && c != null ? c.skinWidth * transform.lossyScale.y : 0f) + extraModelSink;
        }
    }

    [Header("Keep the character on the table (flat map)")]
    [Tooltip("ON: the character can never be pushed or climb higher than the floor + a small step (or a jump height while jumping). Stops 'flying into the sky' caused by overlapping colliders.")]
    public bool flatMapClamp = true;
    [Tooltip("How high above the floor he may be while NOT jumping (metres).")]
    public float maxStepAboveFloor = 0.5f;
    [Tooltip("Steepest slope he can walk up (degrees). Lower = can't climb ramps / rounded colliders.")]
    public float maxSlope = 30f;
    private float floorY;
    private bool jumping;

    [Header("Move")]
    public float walkSpeed = 3f;
    public float runSpeed = 6f;
    public float turnSmooth = 12f;
    public float jumpHeight = 1.1f;
    public float gravity = -20f;

    [Header("Jump animation fit")]
    [Tooltip("ON: the jump animation is fitted to the real time in the air (skips the crouch wind-up, speeds up / slows down the air part, and switches straight back to walking / running on landing). Stops the 'sliding' look when you run and jump.")]
    public bool fitJumpAnimation = true;
    [Tooltip("Animator state name of the jump.")]
    public string jumpStateName = "jump";
    [Tooltip("Part of the jump clip where the feet leave the ground (0 = start, 1 = end). The clip starts here.")]
    [Range(0f, 1f)] public float jumpAnimTakeoff = 0.25f;
    [Tooltip("Part of the jump clip where the feet touch the ground again.")]
    [Range(0f, 1f)] public float jumpAnimLand = 0.7f;
    [Tooltip("Blend time back to walking / running when you land (seconds).")]
    public float landBlend = 0.12f;

    [Header("Camera")]
    [Tooltip("ON (recommended, you use Cinemachine): this script does NOT move any camera. It only turns the 'Camera Target' with the mouse; your Cinemachine camera (Vcam_Player) follows that target.")]
    public bool useCinemachine = true;
    [Tooltip("Empty child object at head height. Leave empty = one is created automatically (named CameraTarget). Put it as Follow (and Look At) of Vcam_Player.")]
    public Transform cameraTarget;
    [Tooltip("The Cinemachine camera that follows the player. Leave empty = the one named 'Vcam_Player' is found automatically and its Tracking Target is set to the Camera Target for you.")]
    public Unity.Cinemachine.CinemachineCamera playerVcam;
    [Tooltip("ON (recommended): the script itself puts the Cinemachine camera behind the player (the 'Third Person Follow' and 'Rotation Composer' parts of Vcam_Player are switched off while playing). OFF: Cinemachine's own Third Person Follow decides.")]
    public bool driveVcamDirectly = true;
    [Tooltip("Over-the-shoulder sideways offset (metres). 0 = camera exactly behind the character.")]
    public float shoulderOffset = 0.4f;
    [Tooltip("Only used when Use Cinemachine is OFF: this script moves Camera.main itself.")]
    public Camera cam;
    public Vector3 targetOffset = new Vector3(0f, 1.5f, 0f);
    public float distance = 4.5f;
    public float minDistance = 2f;
    public float maxDistance = 9f;
    public enum LookMode { MouseAlways, HoldRightMouse }
    [Tooltip("MouseAlways: just move the mouse left / right to turn the view (cursor is hidden and locked; Esc frees it, a click locks it again). HoldRightMouse: only turns while the right button is held.")]
    public LookMode lookMode = LookMode.MouseAlways;
    public bool invertY = false;
    public float mouseSensitivity = 0.15f;
    public float minPitch = -10f;
    public float maxPitch = 60f;
    public float cameraSmooth = 14f;
    [Tooltip("OFF = camera never does a SphereCast (much faster on a scene with huge Mesh Colliders). Turn ON only if you need the camera to stop at walls.")]
    public bool cameraCollision = false;
    [Tooltip("ON = camera sticks rigidly behind the player (smoothest, no wobble). OFF = uses Camera Smooth lag.")]
    public bool rigidCamera = true;
    public LayerMask cameraBlockMask = ~0;

    [Header("Animator (optional)")]
    public Animator animator;
    [Tooltip("Float parameter in your Animator Controller that gets 0 (idle) .. 1 (run). Leave the name wrong/empty = ignored.")]
    public string speedParam = "Speed";
    [Tooltip("Optional Trigger parameter fired when you jump.")]
    public string jumpTrigger = "Jump";
    [Tooltip("Optional Bool parameter: true while standing on the ground.")]
    public string groundedParam = "Grounded";

    // =====================================================================
    //  COMBAT  (left click punch, Space + left click knee punch, right click / G snowball)
    // =====================================================================
    public enum StrikeLimb { Auto, Fists, Knees, FistsAndFeet, KneesAndFeet, Feet }

    [System.Serializable]
    public class MeleeAttack
    {
        public string trigger = "Punch";
        [Tooltip("Animator clip name (only used to read its length when 'Match Clip Length' is ON).")]
        public string clipName = "punch";
        [Tooltip("How long the attack keeps you busy (seconds). Overwritten when 'Match Clip Length' is ON.")]
        public float duration = 0.7f;
        [Tooltip("When the hit happens, seconds after the click. Overwritten when 'Match Clip Length' is ON.")]
        public float hitTime = 0.3f;
        [Tooltip("Used when 'Match Clip Length' is ON: the hit happens at this part of the animation (0 = start, 1 = end).")]
        [Range(0f, 1f)] public float hitFraction = 0.4f;
        [Tooltip("How far in front of the character the hit sphere is (metres).")]
        public float range = 0.9f;
        public float radius = 0.6f;
        [Tooltip("Height of the hit sphere above the feet (metres).")]
        public float height = 1.2f;
        public float force = 6f;
        [Tooltip("Damage done to things with HP (e.g. the Training Dummy).")]
        public float damage = 10f;
        [Tooltip("ON: the step / lunge in the animation really moves the character (stays where the attack ends). OFF: plays in place.")]
        public bool useRootMotion = true;
        [Tooltip("Multiplies the animation's step distance.")]
        public float rootMotionScale = 1f;
        [Tooltip("ON: it hits when the fist / knee really touches something during the attack (follows the animation). OFF: one sphere in front of the character at Hit Time.")]
        public bool contactHits = true;
        [Tooltip("Which body parts hit. Auto = knees for a knee attack, fists for everything else.")]
        public StrikeLimb strikeWith = StrikeLimb.Auto;
        [Tooltip("Size of the hitting fist / knee (metres).")]
        public float strikeRadius = 0.18f;
        [Tooltip("Part of the attack (0 = start, 1 = end) during which touching counts.")]
        [Range(0f, 1f)] public float activeFrom = 0.15f;
        [Range(0f, 1f)] public float activeTo = 0.85f;
        [Tooltip("0 = cannot walk during the attack, 1 = full speed.")]
        [Range(0f, 1f)] public float moveMultiplier = 0f;
        [Tooltip("Plays the animation this many times faster (needs 'Setup Combat Animations': the state uses the AttackSpeed parameter).")]
        public float animSpeed = 1f;
        [Tooltip("Only this first part of the animation is used; the rest (slow recovery) is cut.")]
        [Range(0.3f, 1f)] public float clipPart = 0.85f;
        [Tooltip("Step-in range for this attack (metres). 0 = the general Lunge Range.")]
        public float lungeRange = 0f;
        [Tooltip("Extra reach in front for this attack (metres). -1 = the general Extra Reach.")]
        public float extraReach = -1f;
        [Tooltip("At the end, blend straight back to standing / running (no recovery pose).")]
        public bool cutToLocomotion = false;
        [Tooltip("Extra seconds after the move before you can attack again (recovery / end lag - stops spamming).")]
        public float recovery = 0f;
    }

    [Header("Combat - melee")]
    public bool enableCombat = true;
    [Tooltip("ON: duration / hit time are taken from the real animation length (duration = 85% of the clip, hit = Hit Fraction of the clip). OFF: use the numbers you type.")]
    public bool matchClipLength = true;
    public MeleeAttack punch = new MeleeAttack { trigger = "Punch", clipName = "punch", hitFraction = 0.35f, damage = 10f, duration = 0.7f, hitTime = 0.3f, range = 0.9f, radius = 0.6f, height = 1.2f, force = 6f, moveMultiplier = 0f };
    public MeleeAttack kneePunch = new MeleeAttack { trigger = "KneePunch", clipName = "knee_punch", hitFraction = 0.4f, damage = 20f, duration = 1.0f, hitTime = 0.45f, range = 0.8f, radius = 0.7f, height = 0.9f, force = 9f, moveMultiplier = 0.3f };
    [Tooltip("Layers that punches / snowballs can hit.")]
    public LayerMask hitMask = ~0;
    public bool shakeOnHit = true;
    public bool logHits = true;

    [Header("Combat - punch combo (click again while punching)")]
    public bool enableCombo = true;
    public string comboTrigger = "PunchCombo";
    [Tooltip("Trigger that stops the combo early when you stop clicking.")]
    public string comboEndTrigger = "ComboEnd";
    public string comboClipName = "punch_combo";
    [Tooltip("Whole combo length (seconds). Overwritten when 'Match Clip Length' is ON.")]
    public float comboDuration = 2f;
    [Tooltip("When each punch of the combo lands, as a part of the animation (0 = start, 1 = end). One number per punch - add or remove to match your animation.")]
    public float[] comboHitFractions = { 0.2f, 0.45f, 0.7f };
    [Tooltip("ON: every punch after the first needs one more click, stop clicking = the combo stops. OFF: one extra click plays the whole combo.")]
    public bool comboNeedsClickPerHit = true;
    [Tooltip("Time to recover when the combo is stopped early (seconds).")]
    public float comboStopRecovery = 0.3f;
    [Tooltip("Range / radius / height / force / move speed used by every combo punch (duration / hit time are not used).")]
    public MeleeAttack comboPunch = new MeleeAttack { trigger = "PunchCombo", clipName = "punch_combo", range = 0.9f, radius = 0.6f, height = 1.2f, force = 5f, damage = 8f, moveMultiplier = 0f };

    [Header("Combat - kicks (F) / flip kick (Q) / roll (C)")]
    public bool enableKicks = true;
#if ENABLE_INPUT_SYSTEM
    public Key kickKey = Key.F;
    public Key flipKickKey = Key.Q;
    public Key rollKey = Key.C;
#else
    public KeyCode kickKey = KeyCode.F;
    public KeyCode flipKickKey = KeyCode.Q;
    public KeyCode rollKey = KeyCode.C;
#endif
    [Tooltip("F, F, F ... : the MMA kicks one after another (press again after this part of the current kick).")]
    [Range(0f, 1f)] public float kickChainFrom = 0.45f;
    public MeleeAttack[] mmaKicks =
    {
        new MeleeAttack { trigger = "MmaKick",  clipName = "mma_kick",   hitFraction = 0.4f, damage = 12f, range = 1.0f, radius = 0.6f, height = 0.9f, force = 7f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.2f, activeFrom = 0.2f, activeTo = 0.75f },
        new MeleeAttack { trigger = "MmaKick1", clipName = "mma_kick_1", hitFraction = 0.4f, damage = 12f, range = 1.0f, radius = 0.6f, height = 0.9f, force = 7f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.2f, activeFrom = 0.2f, activeTo = 0.75f },
        new MeleeAttack { trigger = "MmaKick2", clipName = "mma_kick_2", hitFraction = 0.4f, damage = 13f, range = 1.0f, radius = 0.6f, height = 0.9f, force = 8f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.2f, activeFrom = 0.2f, activeTo = 0.75f },
        new MeleeAttack { trigger = "MmaKick3", clipName = "mma_kick_3", hitFraction = 0.4f, damage = 16f, range = 1.0f, radius = 0.6f, height = 0.9f, force = 11f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.2f, activeFrom = 0.2f, activeTo = 0.8f },
    };
    [Tooltip("F in the air, or SPACE + F.")]
    public MeleeAttack flyingKick = new MeleeAttack { trigger = "FlyingKick", clipName = "flying_kick", hitFraction = 0.45f, damage = 22f, range = 1.1f, radius = 0.7f, height = 1.0f, force = 12f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.22f, activeFrom = 0.25f, activeTo = 0.8f, moveMultiplier = 0.3f };
    [Tooltip("F while running (SHIFT).")]
    public MeleeAttack dropKick = new MeleeAttack { trigger = "DropKick", clipName = "drop_kick", hitFraction = 0.35f, damage = 25f, range = 1.2f, radius = 0.7f, height = 0.8f, force = 14f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.24f, activeFrom = 0.2f, activeTo = 0.6f };
    [Tooltip("Q.")]
    public MeleeAttack flipKick = new MeleeAttack { trigger = "FlipKick", clipName = "flip_kick", hitFraction = 0.45f, damage = 18f, range = 1.0f, radius = 0.7f, height = 1.1f, force = 10f, strikeWith = StrikeLimb.Feet, strikeRadius = 0.22f, activeFrom = 0.25f, activeTo = 0.8f };

    [Tooltip("C = roll (standing: Stand To Roll, running: Run To Rolling). Rolling = cannot be hit.")]
    public bool enableRoll = true;
    public string rollTrigger = "Roll";
    public string runRollTrigger = "RunRoll";
    public string rollClipName = "stand_to_roll";
    public string runRollClipName = "run_to_rolling";
    public float rollDuration = 1.0f;
    public float runRollDuration = 1.1f;
    [Tooltip("Nobody can hit you while rolling.")]
    public bool rollDodges = true;
    [Tooltip("How far a roll carries you forward (metres). Fast at the start, slowing down at the end.")]
    public float rollDistance = 3.2f;
    [Tooltip("Only this first part of the roll animation is used (the slow getting-up at the end is cut, you can act again at once).")]
    [Range(0.3f, 1f)] public float rollClipPart = 0.55f;
    [Tooltip("Roll animation speed (x faster).")]
    public float rollAnimSpeed = 1.6f;
    [Tooltip("Extra forward push while rolling (metres per second), on top of Roll Distance. 0 = none.")]
    public float rollPush = 0f;
    private readonly MeleeAttack rollMove = new MeleeAttack { trigger = "Roll", damage = 0f, contactHits = false, useRootMotion = false, moveMultiplier = 0f, cutToLocomotion = true };
    private bool rolling;
    private float rollLength;
    /// <summary>True while rolling (dodging: hits are ignored).</summary>
    public bool IsRolling => rolling;

    [SerializeField, HideInInspector] private int moveTuning;
    private const int MoveTuningVersion = 3;

    /// <summary>Fast kicks with long reach and a quick roll (applied once to players saved with older numbers).</summary>
    private void ApplyMoveTuning()
    {
        if (moveTuning >= MoveTuningVersion) return;
        moveTuning = MoveTuningVersion;
        // v3: kicks slower (less spammy) with a short recovery after each one
        void Fast(MeleeAttack a, float speed, float part, float reach, float lunge, float radius, float recovery)
        {
            if (a == null) return;
            a.animSpeed = speed; a.clipPart = part; a.extraReach = reach; a.lungeRange = lunge; a.recovery = recovery;
            a.strikeRadius = radius; a.cutToLocomotion = true; a.strikeWith = StrikeLimb.Feet;
            a.range = Mathf.Max(a.range, 1.3f); a.radius = Mathf.Max(a.radius, 0.8f);
        }
        if (mmaKicks != null) foreach (MeleeAttack k in mmaKicks) Fast(k, 1.1f, 0.82f, 0.35f, 2.6f, 0.3f, 0.15f);
        Fast(flyingKick, 1.05f, 0.85f, 0.4f, 3.0f, 0.32f, 0.25f);
        Fast(dropKick, 1.05f, 0.8f, 0.45f, 3.5f, 0.34f, 0.3f);
        Fast(flipKick, 1.15f, 0.85f, 0.35f, 2.4f, 0.32f, 0.25f);
        kickChainFrom = 0.6f;   // the next kick of a combo only from 60% of the current one
        rollAnimSpeed = 1.6f; rollClipPart = 0.55f; rollDistance = 3.4f;
    }

    private void OnValidate() { ApplyMoveTuning(); }

    private static readonly int AttackSpeedHash = Animator.StringToHash("AttackSpeed");
    private bool hasAttackSpeed;

    /// <summary>The kick / roll states play at AttackSpeed (set before the trigger, sent to the other players too).</summary>
    private void SetAttackSpeed(float s)
    {
        if (animator == null || !hasAttackSpeed) return;
        s = Mathf.Max(0.1f, s);
        animator.SetFloat(AttackSpeedHash, s);
        AnimFloatSet?.Invoke(AttackSpeedHash, s);
    }

    private bool IsMmaKick(MeleeAttack a, out int index)
    {
        index = -1;
        if (a == null || mmaKicks == null) return false;
        for (int i = 0; i < mmaKicks.Length; i++) if (mmaKicks[i] == a) { index = i; return true; }
        return false;
    }

    private void StartRoll(bool running)
    {
        // roll where you are moving (or straight ahead)
        Vector3 v = cc != null ? cc.velocity : Vector3.zero; v.y = 0f;
        if (v.sqrMagnitude > 0.25f) transform.rotation = Quaternion.LookRotation(v.normalized);
        lockFacing = true;
        rollMove.trigger = running ? runRollTrigger : rollTrigger;
        currentMelee = rollMove;
        rollLength = running ? runRollDuration : rollDuration;
        busyTimer = rollLength;
        eventPending = false; pending = Pending.None;
        contactAttack = null; lungeTarget = null;
        moveSpeedMultiplier = 0f;
        rolling = true;
        SetAttackSpeed(rollAnimSpeed);
        FireTrigger(rollMove.trigger);
        Sfx.At(Sfx.B?.jump, transform.position);
    }

    [Header("Combat - snowball")]
    public string throwTrigger = "Throw";
    public string throwClipName = "throw";
    public float throwDuration = 1.1f;
    [Tooltip("Seconds after the click when the snowball leaves the hand. Overwritten when 'Match Clip Length' is ON.")]
    public float throwReleaseTime = 0.55f;
    [Range(0f, 1f)] public float throwReleaseFraction = 0.45f;
    public float snowballSpeed = 16f;
    [Tooltip("Throw speed for close targets (used when Snowball Speed is lower).")]
    public float snowballMinSpeed = 24f;
    [Tooltip("Throw speed for far targets (at Snowball Far Distance and beyond). Speed grows with distance between the two.")]
    public float snowballFarSpeed = 38f;
    public float snowballFarDistance = 35f;
    [Tooltip("Extra upward speed for a nice arc.")]
    public float snowballUpward = 2.5f;
    public float snowballRadius = 0.12f;
    public float snowballForce = 4f;
    public float snowballDamage = 8f;
    public float snowballLifetime = 6f;
    [Tooltip("Optional. Empty = a white sphere is made automatically.")]
    public GameObject snowballPrefab;
    [Header("Combat - snowball ammo")]
    [Tooltip("ON: you can carry only a few snowballs and must make more at a snow pile (hold E).")]
    public bool limitSnowballs = true;
    public int maxSnowballs = 5;
    public int startSnowballs = 3;
    [Tooltip("Seconds of holding E at a snow pile to make one snowball.")]
    public float gatherTime = 0.6f;
    [Tooltip("Walk speed while making snowballs.")]
    [Range(0f, 1f)] public float gatherMoveMultiplier = 0.2f;
#if ENABLE_INPUT_SYSTEM
    public Key gatherKey = Key.E;
#else
    public KeyCode gatherKey = KeyCode.E;
#endif

    [Header("Combat - aiming (hold right mouse, left click = throw)")]
    [Tooltip("ON: hold right mouse to aim (camera zooms in, crosshair shows), then left click throws. OFF: right click / G throws straight away.")]
    public bool aimToThrow = true;
    [Tooltip("While aiming you can look this far UP (negative degrees), e.g. at somebody on a roof.")]
    public float aimMinPitch = -60f;
    [Tooltip("While aiming you can look this far DOWN, e.g. from a roof at somebody below.")]
    public float aimMaxPitch = 75f;
    [Tooltip("ON: the snowball flies in an arc that lands exactly where the crosshair points, at any height (roof to street, street to roof).")]
    public bool snowballHitsCrosshair = true;
    [Tooltip("Upper limit for the extra upward speed of that arc (very far targets).")]
    public float snowballMaxLift = 15f;
    [Tooltip("The camera never goes lower than this (metres) above the floor you stand on, so it can't look under the table. Aiming up still works: the camera stays above the floor and just tilts up.")]
    public float minCameraAboveFloor = 0.35f;
    [Tooltip("Camera distance while aiming.")]
    public float aimDistance = 3.4f;
    [Tooltip("Field of view zoom while aiming: the view narrows by this many degrees (focus on the target).")]
    public float aimFovZoom = 4f;
    [Tooltip("ON: while aiming the camera stays far enough back to show the character from the waist up.")]
    public bool aimShowUpperBody = true;
    [Tooltip("Short FOV kick (degrees) when you get hit hard - a quick tension punch.")]
    public float hitFovKick = 6f;
    [Tooltip("Over-the-shoulder offset while aiming (bigger = the character moves more to the left of the screen).")]
    public float aimShoulderOffset = 1.1f;
    [Tooltip("Moves the camera's focus point up / down while aiming (metres). Negative = lower, shows more of the character.")]
    public float aimHeightOffset = -0.5f;
    [Tooltip("Walk speed while aiming (0 = stand still, 1 = full speed).")]
    [Range(0f, 1f)] public float aimMoveMultiplier = 0.5f;
    [Tooltip("How fast the camera zooms in / out when you start / stop aiming.")]
    public float aimZoomSpeed = 10f;
    [Tooltip("Only used when Aim To Throw is OFF.")]
    public bool useRightMouseToThrow = true;
#if ENABLE_INPUT_SYSTEM
    [Tooltip("Instant throw key, only used when Aim To Throw is OFF.")]
    public Key throwKey = Key.G;
#else
    public KeyCode throwKey = KeyCode.G;
#endif

    // =====================================================================
    //  CROUCH  (hold Ctrl)
    // =====================================================================
    [Header("Crouch")]
    public bool enableCrouch = true;
    [Tooltip("ON: crouch only while Ctrl is held. OFF: press Ctrl once to crouch, again to stand.")]
    public bool holdToCrouch = true;
    [Tooltip("Seconds to go down.")]
    public float crouchDownTime = 0.35f;
    [Tooltip("Seconds to stand up (the clip played forwards).")]
    public float standUpTime = 0.6f;
    [Tooltip("0 = can't walk while crouched (there is no crouch-walk animation yet). Can still turn.")]
    [Range(0f, 1f)] public float crouchMoveMultiplier = 0f;
    [Tooltip("Character Controller height while crouched, as a part of the standing height.")]
    [Range(0.4f, 1f)] public float crouchHeightFactor = 0.6f;
    [Tooltip("Camera focus height while crouched, as a part of the standing one.")]
    [Range(0.3f, 1f)] public float cameraHeightFactor = 0.65f;
    [Tooltip("Don't stand up if something is right above the head.")]
    public bool checkHeadroom = true;
    [Tooltip("Speed (part of walking speed) when you let go of Ctrl but can't stand up because something is above your head - so you can crawl out instead of being stuck.")]
    [Range(0.1f, 1f)] public float stuckCrawlSpeed = 0.45f;
    private bool stuckUnderCeiling;

    private Vector3 knockback;
    [Tooltip("How fast a knockback (from a punch / snowball) slows down, metres per second per second.")]
    public float knockbackDrag = 14f;

    /// <summary>Push this character (horizontal, metres per second). Used when it gets punched or hit by a snowball.</summary>
    public void AddKnockback(Vector3 velocity) { velocity.y = 0f; knockback += velocity; }

    private CharacterController cc;
    private float yaw, pitch = 20f, vy;
    private int speedHash;
    private bool hasSpeedParam, hasJumpTrigger, hasGrounded;
    private int jumpHash, groundedHash;

    private void Awake()
    {
        ApplyMoveTuning();
        // the camera is never pushed in by flying snowballs or pure effects
        foreach (string ln in new[] { "Snowball", "Effects" })
        {
            int l = LayerMask.NameToLayer(ln);
            if (l >= 0) cameraBlockMask &= ~(1 << l);
        }
        cc = GetComponent<CharacterController>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (useCinemachine)
        {
            if (cameraTarget == null)
            {
                Transform found = transform.Find("CameraTarget");
                if (found != null) cameraTarget = found;
                else
                {
                    GameObject t = new GameObject("CameraTarget");
                    t.transform.SetParent(transform, false);
                    t.transform.localPosition = targetOffset;
                    cameraTarget = t.transform;
                }
            }
        }
        else if (cam == null) cam = Camera.main;
        // A networked copy (BrawlPlayer) only grabs the camera when it becomes the local player (BeginLocalControl).
        if (useCinemachine && !IsNetworkInstance) AssignVcam();
        yaw = transform.eulerAngles.y;
        RefreshAnimatorParams();
    }

    /// <summary>True when this player is a network object (multiplayer brawl). Then BrawlPlayer decides who controls it.</summary>
    public bool IsNetworkInstance => GetComponent<Unity.Netcode.NetworkObject>() != null;

    private void RefreshAnimatorParams()
    {
        hasSpeedParam = hasJumpTrigger = hasGrounded = false;
        if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrEmpty(speedParam)) return;
        speedHash = Animator.StringToHash(speedParam);
        jumpHash = Animator.StringToHash(jumpTrigger ?? "");
        groundedHash = Animator.StringToHash(groundedParam ?? "");
        foreach (AnimatorControllerParameter p in animator.parameters)
        {
            if (p.nameHash == speedHash && p.type == AnimatorControllerParameterType.Float) hasSpeedParam = true;
            if (p.nameHash == jumpHash && p.type == AnimatorControllerParameterType.Trigger) hasJumpTrigger = true;
            if (p.nameHash == groundedHash && p.type == AnimatorControllerParameterType.Bool) hasGrounded = true;
        }
    }

    /// <summary>Use a different Animator (the character model is created at runtime in multiplayer). Call before enabling.</summary>
    public void SetAnimator(Animator a)
    {
        animator = a;
        RefreshAnimatorParams();
        if (matchClipLength && animator != null) ReadClipLengths();   // new character: its own clip lengths / AttackSpeed
        if (animator != null)
        {
            if (animator.GetComponent<StepSoundRelay>() == null) animator.gameObject.AddComponent<StepSoundRelay>();
            if (animator.GetComponent<PlayerAnimatorRelay>() == null) animator.gameObject.AddComponent<PlayerAnimatorRelay>();
        }
    }

    /// <summary>Multiplayer: this copy is MY player - take the camera and start reading input.</summary>
    public void BeginLocalControl()
    {
        if (useCinemachine) AssignVcam();
        enabled = true;
    }

    // ---------- multiplayer hooks (BrawlPlayer listens and sends these to the other players) ----------
    /// <summary>An Animator trigger was fired (name).</summary>
    public event System.Action<string> AnimTriggerFired;
    /// <summary>Animator.CrossFadeInFixedTime(stateHash, duration, layer 0, offset seconds) was called.</summary>
    public event System.Action<int, float, float> AnimCrossFaded;
    /// <summary>A one-off Animator float was set (hash, value), e.g. JumpSpeed.</summary>
    public event System.Action<int, float> AnimFloatSet;
    /// <summary>A snowball left the hand (start position, velocity).</summary>
    public event System.Action<Vector3, Vector3> SnowballThrown;

    /// <summary>What an AI player "presses" this frame (filled by BrawlBot before PlayerControl runs).</summary>
    public class BotInput
    {
        public Vector2 move;          // x = right, y = forward, relative to yaw
        public bool run, jump;
        public bool attack;           // one frame = one click
        public bool kneeHeld;         // like holding Space when clicking
        public bool aimHeld;          // like holding the right mouse button
        public bool crouch, gather;
        public bool kick, flipKick, roll;   // F / Q / C
        public float yaw;             // where the bot looks / walks (degrees)
        public bool hasAimPoint; public Vector3 aimPoint;   // where a thrown snowball should go
    }
    /// <summary>Not null = this player is driven by an AI (no keyboard, mouse, camera, cursor or HUD).</summary>
    [System.NonSerialized] public BotInput bot;
    public bool IsBot => bot != null;
    public bool IsGrounded => cc != null && cc.isGrounded;
    /// <summary>True from a real jump (SPACE) until landing - not when the capsule just loses the ground (crouching, slopes).</summary>
    public bool IsJumping => jumping;

    /// <summary>Multiplayer bot: start running with AI input instead of the keyboard / mouse.</summary>
    public void BeginBotControl(BotInput input)
    {
        bot = input ?? new BotInput();
        bot.yaw = transform.eulerAngles.y;
        enabled = true;
    }

    /// <summary>A menu (pause menu) is open: no walking, attacking or camera turning, and a click does not lock the mouse.</summary>
    public static bool UiOpen;

    /// <summary>After a menu closes: lock the mouse again for the player this computer controls (if any).</summary>
    public static void RelockLocalCursor()
    {
        foreach (PlayerControl p in FindObjectsByType<PlayerControl>())
            if (p != null && p.isActiveAndEnabled && p.bot == null) p.LockCursorAgain();
    }

    /// <summary>Hide and lock the mouse again (after closing a menu).</summary>
    public void LockCursorAgain()
    {
        if (bot != null) return;
        cursorFree = false;
        ApplyCursor();
    }

    /// <summary>Set by the match (countdown, knocked out, match over): no walking / attacking, the camera still turns.</summary>
    [System.NonSerialized] public bool inputLocked;

    // ---------- hit stagger ----------
    private float staggerTimer, staggerMul = 1f;
    /// <summary>Briefly slows / stops the player after being hit (0 = can't move). No attacks while staggered.</summary>
    public void Stagger(float seconds, float moveMultiplier)
    {
        if (seconds <= 0f) return;
        if (staggerTimer <= 0f || moveMultiplier < staggerMul) staggerMul = Mathf.Clamp01(moveMultiplier);
        staggerTimer = Mathf.Max(staggerTimer, seconds);
    }
    public bool IsStaggered => staggerTimer > 0f;

    private float ExtraSpeedMul()
    {
        float m = 1f;
        if (staggerTimer > 0f) m *= staggerMul;
        if (gathering) m *= gatherMoveMultiplier;
        return m;
    }

    [Header("Debug")]
    [Tooltip("Shows position / input / speed in the top-left corner of the Game view while playing.")]
    public bool showDebugText = false;
    private Vector3 startPos;
    private bool cursorFree = false;

    private void ApplyCursor()
    {
        bool lockIt = lookMode == LookMode.MouseAlways && !cursorFree;
        Cursor.lockState = lockIt ? CursorLockMode.Locked : CursorLockMode.None;
        Cursor.visible = !lockIt;
    }

    private void OnEnable() { if (bot != null) return; cursorFree = false; ApplyCursor(); }
    private void OnDisable()
    {
        if (bot == null) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }
        EndAttack();
        aiming = false; aimBlend = 0f;
        crouchSpeedMultiplier = 1f; blockJump = false;
        if (standHeight > 0f) { inCrouchState = false; crouchT = 1f; ApplyCrouchBody(0f); }
    }
    private Vector2 dbgMove; private bool dbgRun; private float dbgSpeed;
    private CollisionFlags dbgFlags; private string dbgHit = "-";

    private string CameraDebug()
    {
        Camera c = Camera.main;
        if (c == null) return "Camera.main: NONE";
        string live = "?";
        Unity.Cinemachine.CinemachineBrain br = c.GetComponent<Unity.Cinemachine.CinemachineBrain>();
        if (br != null && br.ActiveVirtualCamera != null) live = br.ActiveVirtualCamera.Name;
        else if (br == null) live = "(Main Camera has NO CinemachineBrain)";
        return "camera pos " + c.transform.position.ToString("F1") + " rot " + c.transform.eulerAngles.ToString("F0") + "   live vcam: " + live
             + "\ncameraTarget " + (cameraTarget != null ? cameraTarget.position.ToString("F1") + " rot " + cameraTarget.eulerAngles.ToString("F0") : "NONE") + "   pitch " + pitch.ToString("F0") + "  yaw " + yaw.ToString("F0");
    }

    private void OnControllerColliderHit(ControllerColliderHit hit)
    {
        dbgHit = hit.collider != null ? (hit.collider.name + " (parent: " + (hit.collider.transform.parent != null ? hit.collider.transform.parent.name : "-") + ")") : "-";

        // Log ONLY things that block you from the side (walls), once per object - tells you exactly what stops the player.
        if (logBlockers && hit.collider != null && hit.normal.y < 0.5f && hit.collider != lastBlocker)
        {
            lastBlocker = hit.collider;
            Transform t = hit.collider.transform; string path = t.name;
            while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }
            Bounds b = hit.collider.bounds;
            Debug.Log("[PlayerControl] BLOCKED by '" + path + "'  layer=" + LayerMask.LayerToName(hit.collider.gameObject.layer)
                      + "  collider=" + hit.collider.GetType().Name + "  bounds center=" + b.center.ToString("F2") + " size=" + b.size.ToString("F2"), hit.collider.gameObject);
        }
    }

    [Tooltip("Writes one Console line (click it to select the object) when a wall blocks the player.")]
    public bool logBlockers = true;
    private Collider lastBlocker;

    [Header("Crosshair")]
    [Tooltip("Small dot in the middle of the screen while the cursor is locked (helps aiming snowballs).")]
    public bool showCrosshair = true;
    [Tooltip("ON: the crosshair only shows while aiming (right mouse held).")]
    public bool crosshairOnlyWhenAiming = true;
    public float crosshairSize = 6f;
    public Color crosshairColor = new Color(1f, 1f, 1f, 0.85f);

    private void DrawCrosshair()
    {
        if (!showCrosshair || Cursor.lockState != CursorLockMode.Locked) return;
        if (crosshairOnlyWhenAiming && aimToThrow && aimBlend < 0.5f) return;
        float sz = crosshairSize, x = Screen.width * 0.5f, y = Screen.height * 0.5f;
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, crosshairColor.a * 0.6f);          // dark outline so it shows on snow too
        GUI.DrawTexture(new Rect(x - sz * 0.5f - 1f, y - sz * 0.5f - 1f, sz + 2f, sz + 2f), Texture2D.whiteTexture);
        GUI.color = crosshairColor;
        GUI.DrawTexture(new Rect(x - sz * 0.5f, y - sz * 0.5f, sz, sz), Texture2D.whiteTexture);
        GUI.color = old;
    }

    private void OnGUI()
    {
        if (!Application.isPlaying || bot != null || PauseMenuScript.Paused) return;   // paused: no crosshair / snowball count
        DrawCrosshair();
        DrawAmmoHud();
        if (!string.IsNullOrEmpty(offlineDevMsg) && Time.unscaledTime < offlineDevMsgUntil)
        {
            GUIStyle st = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            GUI.color = new Color(1f, 0.85f, 0.3f);
            GUI.Label(new Rect(30, Screen.height - 130, 700, 30), offlineDevMsg, st);
            GUI.color = Color.white;
        }
        if (!showDebugText) return;
        GUI.Label(new Rect(10, 10, 1100, 170),
            "pos " + transform.position.ToString("F2") + "   input " + dbgMove + "   run " + dbgRun + "   speed " + dbgSpeed.ToString("F1")
            + "\ngrounded " + (cc != null && cc.isGrounded) + "   flags " + dbgFlags + "   Time.timeScale " + Time.timeScale
            + "\nlast touched: " + dbgHit
            + "\n" + CameraDebug());
    }

    /// <summary>Points the Cinemachine camera at our Camera Target (the object the mouse turns), so nothing has to be dragged by hand.</summary>
    private void AssignVcam()
    {
        if (cameraTarget == null) return;
        if (playerVcam == null)
        {
            foreach (Unity.Cinemachine.CinemachineCamera v in FindObjectsByType<Unity.Cinemachine.CinemachineCamera>(FindObjectsInactive.Include))
                if (v != null && v.gameObject.name == "Vcam_Player") { playerVcam = v; break; }
        }
        if (playerVcam == null) { Debug.LogWarning("[PlayerControl] No Cinemachine camera named 'Vcam_Player' found - drag it into 'Player Vcam'."); return; }
        Unity.Cinemachine.CameraTarget t = playerVcam.Target;
        t.TrackingTarget = cameraTarget;
        t.LookAtTarget = cameraTarget;
        t.CustomLookAtTarget = false;
        playerVcam.Target = t;
        playerVcam.gameObject.SetActive(true);

        // Make sure OUR camera is the live one even if copies (Vcam_Player1/2/3, board cameras) exist with equal/higher priority.
        int top = 0;
        foreach (Unity.Cinemachine.CinemachineCamera other in FindObjectsByType<Unity.Cinemachine.CinemachineCamera>(FindObjectsInactive.Exclude))
            if (other != null && other != playerVcam && other.Priority.Value > top) top = other.Priority.Value;
        Unity.Cinemachine.PrioritySettings pr = playerVcam.Priority;
        pr.Enabled = true;
        pr.Value = top + 10;
        playerVcam.Priority = pr;
        if (driveVcamDirectly)
        {
            Unity.Cinemachine.CinemachineThirdPersonFollow tpf = playerVcam.GetComponent<Unity.Cinemachine.CinemachineThirdPersonFollow>();
            if (tpf != null) tpf.enabled = false;
            Unity.Cinemachine.CinemachineRotationComposer rc = playerVcam.GetComponent<Unity.Cinemachine.CinemachineRotationComposer>();
            if (rc != null) rc.enabled = false;
        }
        Debug.Log("[PlayerControl] '" + playerVcam.name + "' now follows '" + cameraTarget.name + "'.");
    }

    /// <summary>A Character Controller whose Height is smaller than twice its Radius is invalid (e.g. 0.18 typed instead of 1.8) and sinks the character into the floor. Fix it.</summary>
    private void EnsureValidController()
    {
        float minH = cc.radius * 2f + 0.1f;
        if (cc.height < minH)
        {
            Debug.LogWarning("[PlayerControl] Character Controller Height " + cc.height + " is too small for Radius " + cc.radius + ". Using Height 1.8 instead - set it in the Inspector to remove this warning.");
            cc.height = 1.8f;
            cc.center = new Vector3(cc.center.x, 0.9f, cc.center.z);
        }
    }

    private void Start()
    {
        EnsureValidController();
        cc.slopeLimit = Mathf.Min(cc.slopeLimit, maxSlope);
        if (snapToGroundOnStart) SnapToGround();
        // the scene's own character (Training / Play in this scene): lower the model onto the table.
        // Brawl fighters do it in BrawlPlayer when their model is fitted.
        if (GetComponent<BrawlPlayer>() == null && animator != null && animator.transform != transform)
        {
            float bottom = transform.position.y + (cc.center.y - cc.height * 0.5f) * transform.lossyScale.y - ModelSink;
            if (TrueModelBounds(animator.gameObject, out Bounds mb) && mb.size.y > 0.05f)
                animator.transform.position += Vector3.up * (bottom - mb.min.y);   // soles exactly on the floor
            else
                animator.transform.position -= Vector3.up * ModelSink;
        }
        startPos = transform.position;
        floorY = transform.position.y;
        InitCrouch();
        InitCombat();
        InitJumpFit();
    }

    private void ClampHeight()
    {
        if (!flatMapClamp) return;
        float maxY = floorY + (jumping ? jumpHeight + 0.3f : maxStepAboveFloor);
        if (transform.position.y > maxY)
        {
            bool was = cc.enabled; cc.enabled = false;
            Vector3 p = transform.position; p.y = maxY; transform.position = p;
            cc.enabled = was;
            if (vy > 0f) vy = 0f;
        }
    }

    private void RescueIfFallen()
    {
        if (transform.position.y < startPos.y - 15f)
        {
            Debug.LogWarning("[PlayerControl] Fell through the floor - put back at the start position.");
            bool was = cc.enabled; cc.enabled = false;
            transform.position = startPos; vy = 0f;
            cc.enabled = was;
        }
    }

    /// <summary>Puts the bottom of the capsule on the highest collider under the character (ignores itself and triggers).</summary>
    public void SnapToGround()
    {
        Vector3 from = transform.position + Vector3.up * snapRayStartHeight;
        RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, snapRayStartHeight + 50f, ~0, QueryTriggerInteraction.Ignore);
        float bestDist = float.MaxValue; bool found = false; Vector3 point = Vector3.zero; string hitName = "";
        foreach (RaycastHit h in hits)
        {
            if (h.transform == transform || h.transform.IsChildOf(transform)) continue;
            if (h.distance < bestDist) { bestDist = h.distance; point = h.point; found = true; hitName = h.collider.name; }
        }
        if (!found) { Debug.LogWarning("[PlayerControl] Nothing under the character to stand on - is there a Collider on the table?"); return; }

        Debug.Log("[PlayerControl] Standing on collider '" + hitName + "' at height Y=" + point.y.ToString("F3"));
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        string list = "";
        foreach (RaycastHit h in hits)
        {
            if (h.transform == transform || h.transform.IsChildOf(transform)) continue;
            list += "\n   " + h.collider.name + "  (parent: " + (h.transform.parent != null ? h.transform.parent.name : "-") + ")  top Y=" + h.point.y.ToString("F3");
        }
        Debug.Log("[PlayerControl] Everything below the player (highest first):" + list);

        // Which VISIBLE meshes are at this spot? (finds the stone floor you see, even if it has no collider)
        System.Collections.Generic.List<Renderer> vis = new System.Collections.Generic.List<Renderer>();
        Vector3 p0 = transform.position;
        foreach (Renderer r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
        {
            if (r == null || r.transform.IsChildOf(transform) || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
            Bounds b = r.bounds;
            if (p0.x < b.min.x || p0.x > b.max.x || p0.z < b.min.z || p0.z > b.max.z) continue;
            if (b.size.x < 1f || b.size.z < 1f) continue;   // only wide things (floors), not small props
            vis.Add(r);
        }
        vis.Sort((a, b) => b.bounds.max.y.CompareTo(a.bounds.max.y));
        string vlist = "";
        for (int i = 0; i < vis.Count && i < 12; i++)
        {
            Renderer r = vis[i];
            vlist += "\n   " + r.name + "  (parent: " + (r.transform.parent != null ? r.transform.parent.name : "-") + ")  top Y=" + r.bounds.max.y.ToString("F3")
                   + "  size=" + r.bounds.size.x.ToString("F1") + " x " + r.bounds.size.y.ToString("F2") + " x " + r.bounds.size.z.ToString("F1")
                   + "  hasCollider=" + (r.GetComponent<Collider>() != null);
        }
        Debug.Log("[PlayerControl] Visible wide meshes at this spot (highest first):" + vlist);

        // Where are the board pieces in the WORLD? (the player stands at " + transform.position + ")
        string info = "\n   player world position = " + transform.position.ToString("F3");
        foreach (string n in new[] { "Board", "Tile_0", "Tile_10", "CenterPlatform", "BlackBase", "DiceFloor", "table" })
        {
            GameObject g = GameObject.Find(n);
            if (g == null) { info += "\n   " + n + ": (not found / disabled)"; continue; }
            info += "\n   " + n + ": world pos=" + g.transform.position.ToString("F3") + "  lossyScale=" + g.transform.lossyScale.ToString("F3");
            Renderer rr = g.GetComponentInChildren<Renderer>();
            if (rr != null) info += "  bounds center=" + rr.bounds.center.ToString("F2") + " size=" + rr.bounds.size.ToString("F2") + "  top Y=" + rr.bounds.max.y.ToString("F3");
            info += "  collider=" + (g.GetComponentInChildren<Collider>() != null);
        }
        Debug.Log("[PlayerControl] Board pieces in world space:" + info);
        float bottomOffset = cc.center.y - cc.height * 0.5f;           // capsule bottom relative to the pivot
        bool was = cc.enabled; cc.enabled = false;
        Vector3 pos = transform.position;
        pos.y = point.y - bottomOffset + Mathf.Max(0f, groundOffset);
        transform.position = pos;
        cc.enabled = was;
    }

    private void Update()
    {
        OfflineDevCheats();
        UpdateCrouch();
        UpdateCombat();

        Vector2 move = Vector2.zero; bool run = false, jump = false, look = false; Vector2 delta = Vector2.zero; float wheel = 0f;
        if (bot != null) { move = bot.move; run = bot.run; jump = bot.jump; }
        else
        {
#if ENABLE_INPUT_SYSTEM
        Keyboard k = Keyboard.current; Mouse m = Mouse.current;
        if (k != null)
        {
            if (k.wKey.isPressed || k.upArrowKey.isPressed) move.y += 1f;
            if (k.sKey.isPressed || k.downArrowKey.isPressed) move.y -= 1f;
            if (k.dKey.isPressed || k.rightArrowKey.isPressed) move.x += 1f;
            if (k.aKey.isPressed || k.leftArrowKey.isPressed) move.x -= 1f;
            run = k.leftShiftKey.isPressed;
            jump = k.spaceKey.wasPressedThisFrame;
        }
        if (m != null)
        {
            delta = m.delta.ReadValue(); wheel = m.scroll.ReadValue().y;
            if (lookMode == LookMode.HoldRightMouse) look = m.rightButton.isPressed;
            else
            {
                if (k != null && k.escapeKey.wasPressedThisFrame) { cursorFree = true; ApplyCursor(); }
                else if (cursorFree && !UiOpen && m.leftButton.wasPressedThisFrame) { cursorFree = false; ApplyCursor(); }
                look = !cursorFree;
            }
        }
#else
            move = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
            run = Input.GetKey(KeyCode.LeftShift); jump = Input.GetKeyDown(KeyCode.Space);
            if (lookMode == LookMode.HoldRightMouse) look = Input.GetMouseButton(1);
            else
            {
                if (Input.GetKeyDown(KeyCode.Escape)) { cursorFree = true; ApplyCursor(); }
                else if (cursorFree && !UiOpen && Input.GetMouseButtonDown(0)) { cursorFree = false; ApplyCursor(); }
                look = !cursorFree;
            }
            delta = new Vector2(Input.GetAxis("Mouse X"), Input.GetAxis("Mouse Y")) * 10f; wheel = Input.mouseScrollDelta.y * 120f;
#endif
        }
        if (staggerTimer > 0f) { staggerTimer -= Time.deltaTime; if (staggerTimer <= 0f) staggerMul = 1f; }
        bool menuOpen = UiOpen && bot == null;
        if (inputLocked || menuOpen) { move = Vector2.zero; run = false; jump = false; }
        if (menuOpen) { look = false; wheel = 0f; }
        if (look)
        {
            float sens = mouseSensitivity * SensitivityMultiplier;   // Settings > Mouse Sensitivity
            yaw += delta.x * sens;
            float lo = aiming ? Mathf.Min(minPitch, aimMinPitch) : Mathf.Min(minPitch, pitch);   // aiming: look much further up / down
            float hi = aiming ? Mathf.Max(maxPitch, aimMaxPitch) : Mathf.Max(maxPitch, pitch);
            pitch = Mathf.Clamp(pitch + (invertY ? delta.y : -delta.y) * sens, lo, hi);
        }
        if (!aiming && (pitch < minPitch || pitch > maxPitch))   // stopped aiming: glide back into the normal range
            pitch = Mathf.MoveTowards(pitch, Mathf.Clamp(pitch, minPitch, maxPitch), 150f * Time.deltaTime);
        if (Mathf.Abs(wheel) > 0.01f) distance = Mathf.Clamp(distance - Mathf.Sign(wheel) * 0.6f, minDistance, maxDistance);

        // movement relative to camera yaw
        float heading = yaw;
        if (bot != null) heading = bot.yaw;
        else
        {
            Camera headCam = cam != null ? cam : Camera.main;
            if (headCam != null) heading = headCam.transform.eulerAngles.y;   // W always walks where the screen looks
        }
        Quaternion yawRot = Quaternion.Euler(0f, heading, 0f);
        Vector3 dir = yawRot * new Vector3(move.x, 0f, move.y);
        if (dir.sqrMagnitude > 1f) dir.Normalize();
        float aimMul = Mathf.Lerp(1f, aimMoveMultiplier, aimBlend);
        float speed = (run && !aiming ? runSpeed : walkSpeed) * moveSpeedMultiplier * crouchSpeedMultiplier * aimMul * ExtraSpeedMul();

        if (cc.isGrounded && vy < 0f) { vy = -2f; jumping = false; }
        if (jump && cc.isGrounded && !blockJump)
        {
            vy = Mathf.Sqrt(jumpHeight * -2f * gravity);
            jumping = true;
            Sfx.At(Sfx.B?.jump, transform.position);
            if (!PlayFittedJump() && hasJumpTrigger) { animator.SetTrigger(jumpHash); AnimTriggerFired?.Invoke(jumpTrigger); }
        }
        float dt = Mathf.Min(Time.deltaTime, 0.033f);   // a slow frame never makes a big jump
        vy += gravity * dt;

        dbgMove = move; dbgRun = run; dbgSpeed = speed;
        Vector3 vel = dir * speed + knockback + Vector3.up * vy;
        knockback = Vector3.MoveTowards(knockback, Vector3.zero, knockbackDrag * dt);
        if (cc == null || !cc.enabled) return;   // knocked out: BrawlPlayer switched the body off, nothing to move
        dbgFlags = cc.Move(vel * dt);
        ClampHeight();
        RescueIfFallen();
        CheckLanding();

        if (dir.sqrMagnitude > 0.001f && !lockFacing)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-turnSmooth * dt));

        if (hasJumpTrigger && cc.isGrounded && !jumping) animator.ResetTrigger(jumpHash);   // a stray Jump trigger can never fire later
        if (hasGrounded) animator.SetBool(groundedHash, cc.isGrounded);
        if (hasSpeedParam)
            animator.SetFloat(speedHash, dir.magnitude * moveSpeedMultiplier * crouchSpeedMultiplier * aimMul * ExtraSpeedMul() * (run && !aiming ? 1f : 0.5f), 0.1f, Time.deltaTime);
    }

    private void LateUpdate()
    {
        TryFitFeet();
        if (cc != null && cc.enabled && enabled && GetComponent<BrawlPlayer>() == null)   // brawl fighters: BrawlPlayer does the steps for every copy
            steps.Tick(transform, cc.isGrounded && !jumping, cc.height * transform.lossyScale.y * 0.55f, 0.45f, animator);
        if (bot != null) return;
        UpdateTrajectory();
        ApplyFov();
        if (useCinemachine)
        {
            if (cameraTarget != null)
            {
                cameraTarget.position = transform.position + targetOffset;
                cameraTarget.rotation = Quaternion.Euler(pitch, yaw, 0f);
            }
            if (driveVcamDirectly && playerVcam != null)
            {
                Vector3 vFocus = transform.position + targetOffset + Vector3.up * (AimHeight() * aimBlend);
                Quaternion vRot = Quaternion.Euler(pitch, yaw, 0f);
                float camDist = Mathf.Lerp(distance, AimDist(), aimBlend);
                float camShoulder = Mathf.Lerp(shoulderOffset, AimShoulder(), aimBlend);
                Vector3 vWanted = vFocus - vRot * Vector3.forward * camDist + vRot * Vector3.right * camShoulder;
                Vector3 vToCam = vWanted - vFocus;
                if (cameraCollision && vToCam.sqrMagnitude > 0.0001f &&
                    Physics.SphereCast(vFocus, 0.2f, vToCam.normalized, out RaycastHit vHit, vToCam.magnitude, cameraBlockMask, QueryTriggerInteraction.Ignore)
                    && !vHit.transform.IsChildOf(transform))
                    vWanted = vFocus + vToCam.normalized * Mathf.Max(0.6f, vHit.distance - 0.1f);
                Transform vt = playerVcam.transform;
                vWanted = KeepCameraAboveFloor(vWanted, out bool vLifted);
                vt.position = rigidCamera ? vWanted : FollowPos(vt.position, vWanted);
                vt.position = KeepCameraAboveFloor(vt.position, out _);
                Quaternion vLook = Quaternion.LookRotation((vFocus + vRot * Vector3.right * camShoulder * 0.5f) - vt.position);
                // aiming: look straight along the aim (over the shoulder) so the character stays to the side and the
                // crosshair is clear; lifted while aiming up keeps pointing where the mouse aims, so you can still throw high
                if (vLifted || aimShowUpperBody) vLook = Quaternion.Slerp(vLook, vRot, aimBlend);
                vt.rotation = vLook;
            }
            return;
        }
        if (cam == null) { cam = Camera.main; if (cam == null) return; }
        Vector3 focus = transform.position + targetOffset + Vector3.up * (AimHeight() * aimBlend);
        Quaternion rot = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 wanted = focus - rot * Vector3.forward * Mathf.Lerp(distance, AimDist(), aimBlend);

        // pull the camera in if something is between it and the player
        Vector3 toCam = wanted - focus;
        if (cameraCollision && Physics.SphereCast(focus, 0.2f, toCam.normalized, out RaycastHit hit, toCam.magnitude, cameraBlockMask, QueryTriggerInteraction.Ignore)
            && !hit.transform.IsChildOf(transform))
            wanted = focus + toCam.normalized * Mathf.Max(0.5f, hit.distance);

        wanted = KeepCameraAboveFloor(wanted, out bool lifted);
        cam.transform.position = KeepCameraAboveFloor(rigidCamera ? wanted : FollowPos(cam.transform.position, wanted), out _);
        Quaternion look = Quaternion.LookRotation(focus - cam.transform.position);
        if (lifted) look = Quaternion.Slerp(look, rot, aimBlend);
        cam.transform.rotation = look;
    }

    // ---------------- aim arc: where the snowball will fly ----------------
    [Header("Aim trajectory")]
    [Tooltip("While aiming, draw the snowball's flight path as an arc (with a ring where it lands).")]
    public bool showTrajectory = true;
    public Color trajectoryColor = new Color(1f, 1f, 1f, 0.85f);
    [Tooltip("Longest flight shown (seconds).")]
    public float trajectoryMaxTime = 2.5f;
    private LineRenderer trajLine, trajRing;
    private static Material trajMat;
    private readonly List<Vector3> trajPts = new List<Vector3>(96);

    private void UpdateTrajectory()
    {
        bool show = showTrajectory && enableCombat && aiming && aimBlend > 0.35f && !IsCrouching && !inputLocked
                    && !(limitSnowballs && !InfiniteAmmo && Snowballs <= 0) && !PauseMenuScript.Paused;
        if (!show)
        {
            if (trajLine != null && trajLine.enabled) { trajLine.enabled = false; trajRing.enabled = false; }
            return;
        }
        EnsureTrajectoryRenderers();

        ComputeThrow(out Vector3 p, out Vector3 v);
        trajPts.Clear();
        trajPts.Add(p);
        Vector3 g = Physics.gravity;
        const float dt = 0.03f;
        bool hit = false; RaycastHit hitInfo = default;
        Vector3 origin = p;
        for (float t = 0f; t < trajectoryMaxTime && trajPts.Count < 95; t += dt)
        {
            Vector3 next = p + v * dt + 0.5f * g * dt * dt;
            v += g * dt;
            // the first few cm at the hand don't count (the hand can be inside a wall / the shoulder)
            if ((next - origin).sqrMagnitude > 0.09f && SegmentHit(p, next, out hitInfo)) { trajPts.Add(hitInfo.point); hit = true; break; }
            trajPts.Add(next);
            p = next;
        }
        trajLine.positionCount = trajPts.Count;
        for (int i = 0; i < trajPts.Count; i++) trajLine.SetPosition(i, trajPts[i]);
        trajLine.enabled = true;

        trajRing.enabled = hit;
        if (hit)
        {
            Vector3 n = hitInfo.normal.sqrMagnitude > 0.01f ? hitInfo.normal : Vector3.up;
            Vector3 a = Vector3.Cross(n, Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward).normalized, b = Vector3.Cross(n, a);
            float r = Mathf.Max(0.18f, snowballRadius * 2.5f);
            for (int i = 0; i < trajRing.positionCount; i++)
            {
                float ang = i / (float)trajRing.positionCount * Mathf.PI * 2f;
                trajRing.SetPosition(i, hitInfo.point + n * 0.03f + (a * Mathf.Cos(ang) + b * Mathf.Sin(ang)) * r);
            }
        }
    }

    /// <summary>First thing the ball would touch between a and b (not me, not triggers).</summary>
    private bool SegmentHit(Vector3 a, Vector3 b, out RaycastHit best)
    {
        best = default;
        Vector3 d = b - a; float len = d.magnitude;
        if (len < 0.0001f) return false;
        float bestDist = float.MaxValue; bool any = false;
        foreach (RaycastHit h in Physics.RaycastAll(a, d / len, len, TrajectoryMask(), QueryTriggerInteraction.Ignore))
        {
            if (h.transform.IsChildOf(transform) || h.distance >= bestDist) continue;
            if (h.collider.GetComponentInParent<Snowball>() != null) continue;   // snowballs in the air (my last throw flies right along this arc)
            bestDist = h.distance; best = h; any = true;
        }
        return any;
    }

    private int trajMask = 0;
    /// <summary>What the arc can land on: the hit mask without snowballs, effects and Ignore Raycast.</summary>
    private int TrajectoryMask()
    {
        if (trajMask != 0) return trajMask;
        int m = hitMask.value & ~(1 << 2);
        int sb = LayerMask.NameToLayer("Snowball"); if (sb >= 0) m &= ~(1 << sb);
        int fx = LayerMask.NameToLayer("Effects"); if (fx >= 0) m &= ~(1 << fx);
        trajMask = m == 0 ? ~0 : m;
        return trajMask;
    }

    private void EnsureTrajectoryRenderers()
    {
        if (trajLine != null) return;
        if (trajMat == null) trajMat = new Material(Shader.Find("Sprites/Default")) { name = "Aim Trajectory (auto)" };
        trajLine = NewTrajLine("AimTrajectory");
        trajLine.widthCurve = new AnimationCurve(new Keyframe(0f, 0.07f), new Keyframe(1f, 0.035f));
        var grad = new Gradient();
        grad.SetKeys(new[] { new GradientColorKey(trajectoryColor, 0f), new GradientColorKey(trajectoryColor, 1f) },
                     new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(trajectoryColor.a, 0.12f), new GradientAlphaKey(trajectoryColor.a * 0.6f, 1f) });
        trajLine.colorGradient = grad;
        trajRing = NewTrajLine("AimLandingRing");
        trajRing.loop = true;
        trajRing.positionCount = 24;
        trajRing.widthMultiplier = 0.04f;
        trajRing.startColor = trajRing.endColor = trajectoryColor;
    }

    private LineRenderer NewTrajLine(string n)
    {
        var go = new GameObject(n);
        go.layer = 2;   // Ignore Raycast: never blocks aiming or snowballs
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.sharedMaterial = trajMat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.numCapVertices = 4;
        lr.numCornerVertices = 2;
        lr.textureMode = LineTextureMode.Stretch;
        lr.enabled = false;
        return lr;
    }

    // size of the VISIBLE model (not the capsule), measured once per model
    private Vector3 modelSize; private Animator modelSizeOf;
    private Vector3 ModelSize()
    {
        if (animator != modelSizeOf || modelSize == Vector3.zero)
        {
            modelSizeOf = animator;
            modelSize = animator != null && TrueModelBounds(animator.gameObject, out Bounds b) ? b.size
                      : new Vector3(0.6f, cc != null ? cc.height * Mathf.Abs(transform.lossyScale.y) : 1.5f, 0.6f);
        }
        return modelSize;
    }

    /// <summary>Aim: the camera sits far enough to the side that the (big) head is never in front of the crosshair.</summary>
    private float AimShoulder()
    {
        if (!aimShowUpperBody) return aimShoulderOffset;
        Vector3 s = ModelSize();
        return Mathf.Max(aimShoulderOffset, Mathf.Max(s.x, s.z) * 0.9f + 0.15f);
    }

    private float AimHeight() => aimHeightOffset;

    /// <summary>Aim camera distance: at least far enough to frame the upper body at the current FOV.</summary>
    private float AimDist()
    {
        if (!aimShowUpperBody) return aimDistance;
        float h = ModelSize().y;
        float fov = useCinemachine && playerVcam != null ? playerVcam.Lens.FieldOfView : (cam != null ? cam.fieldOfView : 60f);
        float need = (h * 0.6f) / Mathf.Tan(Mathf.Clamp(fov, 20f, 100f) * 0.5f * Mathf.Deg2Rad) + 0.2f;   // waist up fills the view
        return Mathf.Min(distance, Mathf.Max(aimDistance, need));
    }

    // ---------------- FOV zoom (aiming = narrow focus, heavy hit = short kick) ----------------
    private float baseFov = -1f, fovKick;

    /// <summary>A quick FOV punch, e.g. when this player takes a heavy hit (BrawlPlayer / TrainingDummy can call it).</summary>
    public void KickFov(float strength = 1f) { fovKick = Mathf.Max(fovKick, hitFovKick * CameraMotion * Mathf.Clamp01(strength)); }

    // ---------------- comfort: player settings ----------------
    public const string SensitivityKey = "MouseSensitivity";
    private static float sensMul = -1f;
    /// <summary>Mouse sensitivity from the Settings menu (0.2 - 2, 1 = normal).</summary>
    public static float SensitivityMultiplier
    {
        get { if (sensMul < 0f) sensMul = Mathf.Clamp(PlayerPrefs.GetFloat(SensitivityKey, 1f), 0.2f, 2f); return sensMul; }
        set { sensMul = Mathf.Clamp(value, 0.2f, 2f); PlayerPrefs.SetFloat(SensitivityKey, sensMul); PlayerPrefs.Save(); }
    }
    /// <summary>How strong camera shakes / FOV kicks are (lower = less dizzy). 0.35 of the old strength.</summary>
    public const float CameraMotion = 0.35f;

    private void ApplyFov()
    {
        if (IsBot) return;                                     // remote copies are disabled, so this is always the local camera
        bool vcam = useCinemachine && playerVcam != null;
        if (!vcam && cam == null) return;
        float current = vcam ? playerVcam.Lens.FieldOfView : cam.fieldOfView;
        if (baseFov < 0f) baseFov = current;                       // the FOV set in the scene is the normal view
        fovKick = Mathf.MoveTowards(fovKick, 0f, Time.deltaTime * hitFovKick * 4f);
        float target = Mathf.Clamp(baseFov - aimFovZoom * aimBlend + fovKick, 20f, 100f);
        float fov = Mathf.Lerp(current, target, 1f - Mathf.Exp(-12f * Time.deltaTime));
        if (vcam) { var lens = playerVcam.Lens; lens.FieldOfView = fov; playerVcam.Lens = lens; }
        else cam.fieldOfView = fov;
    }

    private float cameraFloorY = float.NaN;

    [Tooltip("While falling, the camera follows up / down this many times faster than normal, so a drop from a statue or building stays in view.")]
    public float fallFollowBoost = 3f;

    /// <summary>Smooth camera follow; the height catches up faster while the player is falling.</summary>
    private Vector3 FollowPos(Vector3 from, Vector3 to)
    {
        Vector3 p = Vector3.Lerp(from, to, 1f - Mathf.Exp(-cameraSmooth * Time.deltaTime));
        bool falling = cc != null && !cc.isGrounded && vy < -1f;
        if (falling) p.y = Mathf.Lerp(from.y, to.y, 1f - Mathf.Exp(-cameraSmooth * Mathf.Max(1f, fallFollowBoost) * Time.deltaTime));
        return p;
    }

    /// <summary>Camera never below the floor the player stands on (+ Min Camera Above Floor).</summary>
    private Vector3 KeepCameraAboveFloor(Vector3 p, out bool lifted)
    {
        lifted = false;
        if (cc != null && cc.isGrounded)
            cameraFloorY = transform.position.y + (cc.center.y - cc.height * 0.5f) * transform.lossyScale.y;
        float feetNow = transform.position.y + (cc != null ? (cc.center.y - cc.height * 0.5f) * transform.lossyScale.y : 0f);
        // in the air below the last floor (jumped / fell off a statue, a building...): the floor follows the feet down,
        // otherwise the camera would stay up at the statue's height and lose the player
        if (!float.IsNaN(cameraFloorY) && feetNow < cameraFloorY) cameraFloorY = feetNow;
        float f = float.IsNaN(cameraFloorY) ? feetNow : cameraFloorY;
        float minY = f + Mathf.Max(0f, minCameraAboveFloor);
        if (p.y < minY) { p.y = minY; lifted = true; }
        return p;
    }

    // =====================================================================
    //  JUMP ANIMATION FIT
    // =====================================================================
    private bool jumpAnimPlaying, wasGrounded = true;
    private int jumpSpeedHash = Animator.StringToHash("JumpSpeed");
    private bool hasJumpSpeedParam;
    private float jumpClipLength = -1f;

    private void InitJumpFit()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.nameHash == jumpSpeedHash && p.type == AnimatorControllerParameterType.Float) hasJumpSpeedParam = true;
        foreach (AnimationClip c in animator.runtimeAnimatorController.animationClips)
            if (c != null && c.name == jumpStateName) { jumpClipLength = c.length; break; }
        if (fitJumpAnimation && !hasJumpSpeedParam)
            Debug.LogWarning("[PlayerControl] Animator has no 'JumpSpeed' parameter - run 'Bunkapoly > Setup Combat Animations' so the jump animation can be fitted to the jump.");
    }

    /// <summary>Starts the jump animation at take-off and sets its speed so landing in the clip happens when we land for real.</summary>
    private bool PlayFittedJump()
    {
        if (!fitJumpAnimation || animator == null || jumpClipLength <= 0f) return false;
        int state = Animator.StringToHash(jumpStateName);
        if (!animator.HasState(0, state)) return false;

        float airTime = 2f * Mathf.Sqrt(2f * jumpHeight / Mathf.Max(0.01f, -gravity));   // up + down on flat ground
        float clipAir = Mathf.Max(0.05f, (jumpAnimLand - jumpAnimTakeoff) * jumpClipLength);
        float speed = Mathf.Clamp(clipAir / Mathf.Max(0.05f, airTime), 0.3f, 4f);
        if (hasJumpSpeedParam) { animator.SetFloat(jumpSpeedHash, speed); AnimFloatSet?.Invoke(jumpSpeedHash, speed); }
        animator.CrossFadeInFixedTime(state, 0.06f, 0, jumpAnimTakeoff * jumpClipLength);
        AnimCrossFaded?.Invoke(state, 0.06f, jumpAnimTakeoff * jumpClipLength);
        jumpAnimPlaying = true;
        return true;
    }

    /// <summary>On touching the ground after a jump, go straight back to walking / running instead of playing the rest of the clip.</summary>
    private void CheckLanding()
    {
        bool grounded = cc.isGrounded;
        if (jumpAnimPlaying && grounded && !wasGrounded)
        {
            jumpAnimPlaying = false;
            Sfx.At(Sfx.B?.land, transform.position);
            if (animator != null && busyTimer <= 0f && !inCrouchState)
            {
                AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);
                if (st.shortNameHash == Animator.StringToHash(jumpStateName))
                {
                    int loco = Animator.StringToHash("Locomotion");
                    if (animator.HasState(0, loco)) { animator.CrossFadeInFixedTime(loco, landBlend, 0); AnimCrossFaded?.Invoke(loco, landBlend, 0f); }
                }
            }
            if (hasJumpSpeedParam) { animator.SetFloat(jumpSpeedHash, 1f); AnimFloatSet?.Invoke(jumpSpeedHash, 1f); }
        }
        wasGrounded = grounded;
    }

    // =====================================================================
    //  COMBAT
    // =====================================================================
    private float moveSpeedMultiplier = 1f;   // set by attacks
    private bool lockFacing;                  // keep facing the attack direction
    private float busyTimer, eventTime;
    private bool eventPending;
    private enum Pending { None, Melee, Snowball }
    private bool inCombo;
    private float comboTime;
    private int comboNextHit, comboNextCheck, comboClicks;
    private float[] comboHitTimes = new float[0];
    private Pending pending;
    private MeleeAttack currentMelee;

    public bool IsAttacking => busyTimer > 0f;

    private void InitCombat()
    {
        Snowballs = Mathf.Clamp(startSnowballs, 0, Mathf.Max(0, maxSnowballs));
        // receives OnAnimatorMove from the Animator's object so attack steps move the CharacterController
        if (animator != null && animator.GetComponent<PlayerAnimatorRelay>() == null) animator.gameObject.AddComponent<PlayerAnimatorRelay>();
        // the walk clip fires an Animation Event "PlayStepSound" on the Animator's object; give it a receiver
        if (animator != null && animator.GetComponent<StepSoundRelay>() == null) animator.gameObject.AddComponent<StepSoundRelay>();
        if (animator != null)
        {
            foreach (string t in new[] { punch.trigger, kneePunch.trigger, throwTrigger })
                if (!HasTrigger(t)) Debug.LogWarning("[PlayerControl] Animator has no Trigger '" + t + "'. Run 'Bunkapoly > Setup Combat Animations' and make sure Male1's Animator uses PlayerAnim_Male_3D.");
        }
        else Debug.LogWarning("[PlayerControl] No Animator found under the player - attacks will work but no animation plays.");
        if (matchClipLength) ReadClipLengths();
    }

    private void ReadClipLengths()
    {
        if (animator == null || animator.runtimeAnimatorController == null) return;
        hasAttackSpeed = false;
        foreach (AnimatorControllerParameter p in animator.parameters) if (p.nameHash == AttackSpeedHash) { hasAttackSpeed = true; break; }
        AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
        float Len(string n) { foreach (AnimationClip c in clips) if (c != null && c.name == n) return c.length; return -1f; }
        List<MeleeAttack> all = new List<MeleeAttack> { punch, kneePunch, flyingKick, dropKick, flipKick };
        if (mmaKicks != null) all.AddRange(mmaKicks);
        foreach (MeleeAttack a in all)
        {
            if (a == null) continue;
            float l = Len(a.clipName);
            float sp = hasAttackSpeed ? Mathf.Max(0.1f, a.animSpeed) : 1f;
            if (l > 0f) { a.duration = l * a.clipPart / sp + Mathf.Max(0f, a.recovery); a.hitTime = l * a.hitFraction / sp; }
        }
        float rsp = hasAttackSpeed ? Mathf.Max(0.1f, rollAnimSpeed) : 1f;
        float rl = Len(rollClipName); if (rl > 0f) rollDuration = rl * rollClipPart / rsp;
        float rrl = Len(runRollClipName); if (rrl > 0f) runRollDuration = rrl * rollClipPart / rsp;
        float cl = Len(comboClipName);
        if (cl > 0f) comboDuration = cl * 0.9f;
        float tl = Len(throwClipName);
        if (tl > 0f) { throwDuration = tl * 0.85f; throwReleaseTime = tl * throwReleaseFraction; }
        Debug.Log("[PlayerControl] Timing from clips: punch " + punch.duration.ToString("F2") + "s (hit " + punch.hitTime.ToString("F2")
                  + "), knee " + kneePunch.duration.ToString("F2") + "s (hit " + kneePunch.hitTime.ToString("F2")
                  + "), combo " + comboDuration.ToString("F2") + "s (" + (comboHitFractions != null ? comboHitFractions.Length : 0) + " punches)"
                  + ", throw " + throwDuration.ToString("F2") + "s (release " + throwReleaseTime.ToString("F2") + ")");
    }

    private bool HasTrigger(string name)
    {
        if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrEmpty(name)) return false;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == name && p.type == AnimatorControllerParameterType.Trigger) return true;
        return false;
    }

    /// <summary>Runs at the start of Update, before the cursor is re-locked, so a click that only locks the cursor is not a punch.</summary>
    private void UpdateCombat()
    {
        if (!enableCombat && busyTimer <= 0f) { UpdateAim(false); return; }

        bool click = false, spaceHeld = false, throwPressed = false, rightHeld = false;
        bool kickPressed = false, flipPressed = false, rollPressed = false;
        bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;
#if ENABLE_INPUT_SYSTEM
        Mouse m = Mouse.current; Keyboard k = Keyboard.current;
        if (m != null)
        {
            click = m.leftButton.wasPressedThisFrame;
            rightHeld = m.rightButton.isPressed;
            if (!aimToThrow && useRightMouseToThrow && lookMode != LookMode.HoldRightMouse) throwPressed |= m.rightButton.wasPressedThisFrame;
        }
        if (k != null) { spaceHeld = k.spaceKey.isPressed; if (!aimToThrow) throwPressed |= k[throwKey].wasPressedThisFrame; }
        if (k != null) { kickPressed = k[kickKey].wasPressedThisFrame; flipPressed = k[flipKickKey].wasPressedThisFrame; rollPressed = k[rollKey].wasPressedThisFrame; }
#else
        click = Input.GetMouseButtonDown(0);
        rightHeld = Input.GetMouseButton(1);
        if (!aimToThrow && useRightMouseToThrow && lookMode != LookMode.HoldRightMouse) throwPressed |= Input.GetMouseButtonDown(1);
        spaceHeld = Input.GetKey(KeyCode.Space);
        if (!aimToThrow) throwPressed |= Input.GetKeyDown(throwKey);
        kickPressed = Input.GetKeyDown(kickKey); flipPressed = Input.GetKeyDown(flipKickKey); rollPressed = Input.GetKeyDown(rollKey);
#endif
        if (bot != null)
        {
            click = bot.attack; spaceHeld = bot.kneeHeld; rightHeld = bot.aimHeld;
            kickPressed = bot.kick; flipPressed = bot.flipKick; rollPressed = bot.roll;
            throwPressed = false; cursorLocked = true;
        }
        // In "mouse always" mode a click on a free cursor only locks it again - don't punch.
        if (!cursorLocked && lookMode == LookMode.MouseAlways) { click = false; throwPressed = false; }
        // Clicking on UI buttons is not an attack.
        if (!cursorLocked && UnityEngine.EventSystems.EventSystem.current != null && UnityEngine.EventSystems.EventSystem.current.IsPointerOverGameObject()) { click = false; throwPressed = false; }
        // No attacks while crouched (or going down / standing up).
        if (IsCrouching) { click = false; throwPressed = false; }
        // Match not running / knocked out / just got hit: no attacks.
        bool menuOpenNow = UiOpen && bot == null;
        if (inputLocked || menuOpenNow || staggerTimer > 0f) { click = false; throwPressed = false; if (inputLocked || menuOpenNow) rightHeld = false; }
        UpdateGather(busyTimer <= 0f && !inputLocked && !menuOpenNow && !aiming);
        if (gathering) { click = false; throwPressed = false; }

        // Aiming: hold right mouse. While aiming, left click throws instead of punching.
        bool wantAim = enableCombat && aimToThrow && rightHeld && cursorLocked && !IsCrouching
                       && lookMode != LookMode.HoldRightMouse && (busyTimer <= 0f || pending == Pending.Snowball);
        UpdateAim(wantAim);
        bool throwClick = aiming && click;
        if (aiming) click = false;
        // kicks / roll: same rules as a click (no menus, not crouched, not stunned, not gathering, not aiming)
        bool blockedNow = IsCrouching || inputLocked || menuOpenNow || staggerTimer > 0f || gathering || aiming
                          || (!cursorLocked && lookMode == LookMode.MouseAlways && bot == null);
        if (blockedNow || !enableKicks) { kickPressed = false; flipPressed = false; }
        if (blockedNow || !enableRoll) rollPressed = false;
        bool runningNow = cc != null && cc.isGrounded && new Vector2(cc.velocity.x, cc.velocity.z).magnitude > walkSpeed * 1.15f;

        if (busyTimer > 0f)
        {
            // F again during an MMA kick -> the next kick of the chain
            if (kickPressed && IsMmaKick(currentMelee, out int ki) && ki + 1 < mmaKicks.Length
                && busyTimer <= currentMelee.duration * (1f - kickChainFrom))
            {
                MeleeAttack next = mmaKicks[ki + 1];
                EndAttack();
                StartMelee(next);
                return;
            }
            if (rolling && cc != null && cc.enabled)
            {
                // forward dash: speed falls from 2x average to 0 over the roll, so the total is Roll Distance
                float t = 1f - Mathf.Clamp01(busyTimer / Mathf.Max(0.05f, rollLength));
                float v = rollDistance / Mathf.Max(0.05f, rollLength) * 2f * (1f - t) + rollPush;
                if (cc != null && cc.enabled) cc.Move(transform.forward * v * Time.deltaTime + Vector3.down * 2f * Time.deltaTime);
            }
            // click again during a normal punch -> punch combo
            if (click && enableCombo && !inCombo && currentMelee == punch && pending != Pending.Snowball && HasTrigger(comboTrigger) && cc.isGrounded && !spaceHeld)
            {
                StartCombo();
                return;
            }
            if (inCombo) { if (click) comboClicks = Mathf.Min(comboClicks + 1, 3); UpdateComboHits(); }

            UpdateLunge();
            UpdateContactHits();
            busyTimer -= Time.deltaTime;
            eventTime -= Time.deltaTime;
            if (eventPending && eventTime <= 0f)
            {
                eventPending = false;
                if (pending == Pending.Melee) DoMeleeHit(currentMelee);
                else if (pending == Pending.Snowball) SpawnSnowball();
            }
            if (busyTimer <= 0f) EndAttack();
            return;
        }
        if (!enableCombat) return;

        if (throwClick || throwPressed)
        {
            if (limitSnowballs && !InfiniteAmmo && Snowballs <= 0) { noAmmoTimer = 1.5f; if (bot == null) Sfx.Ui(Sfx.B?.noAmmo); }   // HUD: "No snowballs!" (skipped with the infinite buff)
            else StartThrow();
        }
        else if (click) StartMelee(spaceHeld || !cc.isGrounded ? kneePunch : punch);
        else if (rollPressed && cc.isGrounded) StartRoll(runningNow);
        else if (flipPressed) StartMelee(flipKick);
        else if (kickPressed && mmaKicks != null && mmaKicks.Length > 0)
            StartMelee(spaceHeld || !cc.isGrounded ? flyingKick : runningNow ? dropKick : mmaKicks[0]);
    }

    // ---------------- aiming ----------------
    private bool aiming;
    private float aimBlend;   // 0 normal camera .. 1 aiming camera

    /// <summary>True while the right mouse button is held to aim a snowball.</summary>
    public bool IsAiming => aiming;

    private void UpdateAim(bool want)
    {
        aiming = want;
        aimBlend = Mathf.MoveTowards(aimBlend, aiming ? 1f : 0f, Time.deltaTime * aimZoomSpeed * 0.5f);
        if (aiming)
        {
            // face where the camera looks, so the throw goes to the crosshair
            Camera c = Camera.main;
            float y = bot != null ? bot.yaw : (c != null ? c.transform.eulerAngles.y : yaw);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, y, 0f), 1f - Mathf.Exp(-20f * Time.deltaTime));
            lockFacing = true;
        }
        else if (busyTimer <= 0f) lockFacing = false;
    }

    private void StartCombo()
    {
        FaceCamera();
        inCombo = true;
        currentMelee = comboPunch;
        eventPending = false; pending = Pending.None;   // the single punch's own hit is replaced by the combo hits
        comboTime = 0f; comboNextHit = 0; comboNextCheck = 1; comboClicks = 0;
        int n = comboHitFractions != null ? comboHitFractions.Length : 0;
        comboHitTimes = new float[n];
        for (int i = 0; i < n; i++) comboHitTimes[i] = Mathf.Clamp01(comboHitFractions[i]) * comboDuration;
        busyTimer = comboDuration;
        BeginContact(comboPunch, comboDuration);
        BeginLunge(0.35f);
        moveSpeedMultiplier = comboPunch.moveMultiplier;
        FireTrigger(comboTrigger);
    }

    private void UpdateComboHits()
    {
        comboTime += Time.deltaTime;
        int n = comboHitTimes.Length;

        // half way between two punches: no new click -> stop the combo here
        if (comboNeedsClickPerHit && comboNextCheck < n)
        {
            float check = (comboHitTimes[comboNextCheck - 1] + comboHitTimes[comboNextCheck]) * 0.5f;
            if (comboTime >= check)
            {
                if (comboClicks > 0) { comboClicks--; comboNextCheck++; }
                else { StopComboEarly(); return; }
            }
        }

        int allowed = comboNeedsClickPerHit ? comboNextCheck : n;
        while (comboNextHit < n && comboNextHit < allowed && comboTime >= comboHitTimes[comboNextHit])
        {
            if (contactAttack == null) DoMeleeHit(comboPunch);   // contact hits do the damage themselves
            Sfx.At(Sfx.B?.punchWhoosh, transform.position);
            comboNextHit++;
        }
    }

    private void StopComboEarly()
    {
        comboNextHit = comboHitTimes.Length;   // no more hits
        contactAttack = null;
        comboNextCheck = comboHitTimes.Length;
        busyTimer = Mathf.Min(busyTimer, comboStopRecovery);
        if (HasTrigger(comboEndTrigger)) { animator.SetTrigger(comboEndTrigger); AnimTriggerFired?.Invoke(comboEndTrigger); }
    }

    /// <summary>Called by PlayerAnimatorRelay every animator update: moves the character by the attack animation's step.</summary>
    public void OnAttackRootMotion(Vector3 delta)
    {
        if (busyTimer <= 0f || currentMelee == null || !currentMelee.useRootMotion || cc == null || !cc.enabled) return;
        delta.y = 0f;
        if (delta.sqrMagnitude < 1e-8f) return;
        cc.Move(delta * currentMelee.rootMotionScale);
    }

    // ---------------- snowball ammo ----------------
    /// <summary>Snowballs carried right now.</summary>
    public int Snowballs { get; private set; }

    /// <summary>True when the hidden Statue Summit buff is active (real players only, bots are excluded).</summary>
    private bool InfiniteAmmo => bot == null && StatueSummitAchievement.HasInfiniteSnowballs;
    private bool gathering;
    private float gatherProgress, noAmmoTimer;
    private SnowPile nearPile;

    /// <summary>Give snowballs (e.g. a pickup). Clamped to Max Snowballs.</summary>
    public void AddSnowballs(int n) { Snowballs = Mathf.Clamp(Snowballs + n, 0, Mathf.Max(0, maxSnowballs)); }

    /// <summary>Dev cheat: snowballs to the maximum.</summary>
    public void DevFillSnowballs() { Snowballs = Mathf.Max(0, maxSnowballs); }

    // Training mode (no BrawlPlayer, not networked): F1 = full snowballs. In the brawl BrawlPlayer handles F1 / F2.
    private string offlineDevMsg; private float offlineDevMsgUntil;
    private void OfflineDevCheats()
    {
        if (bot != null || !(Application.isEditor || Debug.isDebugBuild) || GetComponent<BrawlPlayer>() != null) return;
#if ENABLE_INPUT_SYSTEM
        Keyboard k = Keyboard.current;
        if (k == null) return;
        if (k.f1Key.wasPressedThisFrame) { DevFillSnowballs(); offlineDevMsg = "CHEAT: snowballs full (" + Snowballs + ")"; offlineDevMsgUntil = Time.unscaledTime + 2f; }
        if (k.f2Key.wasPressedThisFrame) { offlineDevMsg = "Training: you have no HP here (the dummies refill by themselves)"; offlineDevMsgUntil = Time.unscaledTime + 2.5f; }
#endif
    }

    private void UpdateGather(bool allowed)
    {
        if (noAmmoTimer > 0f) noAmmoTimer -= Time.deltaTime;
        nearPile = limitSnowballs && !InfiniteAmmo ? SnowPile.FindNear(transform.position) : null;   // no snow piles needed with the infinite buff
        bool held = false;
#if ENABLE_INPUT_SYSTEM
        Keyboard k = Keyboard.current;
        held = k != null && k[gatherKey].isPressed;
#else
        held = Input.GetKey(gatherKey);
#endif
        if (bot != null) held = bot.gather;
        gathering = allowed && held && nearPile != null && cc.isGrounded && !IsCrouching && Snowballs < maxSnowballs;
        if (!gathering) { gatherProgress = 0f; return; }
        gatherProgress += Time.deltaTime;
        crunchTimer -= Time.deltaTime;
        if (crunchTimer <= 0f) { crunchTimer = 0.38f; Sfx.At(Sfx.B?.snowCrunch, transform.position); }
        if (gatherProgress >= gatherTime) { gatherProgress = 0f; Snowballs = Mathf.Min(maxSnowballs, Snowballs + 1); nearPile.TakeOne(); Sfx.At(Sfx.B?.snowReady, transform.position); }
    }

    private static GUIStyle hudStyle, hudBig;
    private void DrawAmmoHud()
    {
        if (!limitSnowballs || !enableCombat) return;
        if (hudStyle == null)
        {
            hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            hudBig = new GUIStyle(hudStyle) { fontSize = 26, alignment = TextAnchor.MiddleCenter };
        }
        float w = Screen.width, h = Screen.height;
        string dots = new string('O', Snowballs) + new string('.', Mathf.Max(0, maxSnowballs - Snowballs));
        string ammoLabel = InfiniteAmmo ? "Snowballs  INFINITE" : "Snowballs " + Snowballs + "/" + maxSnowballs + "  " + dots;
        Shadowed(new Rect(w - 330, h - 70, 300, 40), ammoLabel, hudStyle, InfiniteAmmo ? new Color(1f, 0.85f, 0.3f) : Color.white);   // gold text while the buff is active
        if (gathering)
        {
            Rect bar = new Rect(w * 0.5f - 100, h * 0.62f, 200, 14);
            GUI.color = new Color(0, 0, 0, 0.6f); GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = new Color(0.85f, 0.95f, 1f, 0.95f);
            GUI.DrawTexture(new Rect(bar.x + 2, bar.y + 2, (bar.width - 4) * Mathf.Clamp01(gatherProgress / Mathf.Max(0.01f, gatherTime)), bar.height - 4), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
        else if (nearPile != null && Snowballs < maxSnowballs && !inputLocked)
            Shadowed(new Rect(0, h * 0.62f, w, 40), "Hold E to make snowballs", hudBig, new Color(0.85f, 0.95f, 1f));
        if (noAmmoTimer > 0f)
            Shadowed(new Rect(0, h * 0.56f, w, 40), "No snowballs! Find a snow pile", hudBig, new Color(1f, 0.6f, 0.5f));
    }

    private static void Shadowed(Rect r, string text, GUIStyle st, Color c)
    {
        Color old = GUI.color;
        GUI.color = new Color(0, 0, 0, 0.75f); GUI.Label(new Rect(r.x + 2, r.y + 2, r.width, r.height), text, st);
        GUI.color = c; GUI.Label(r, text, st);
        GUI.color = old;
    }

    private void FaceCamera()
    {
        Camera c = Camera.main;
        float y = bot != null ? bot.yaw : (c != null ? c.transform.eulerAngles.y : transform.eulerAngles.y);
        transform.rotation = Quaternion.Euler(0f, y, 0f);
        lockFacing = true;
    }

    private void StartMelee(MeleeAttack a)
    {
        FaceCamera();
        currentMelee = a;
        busyTimer = a.duration;
        bool contact = BeginContact(a, a.duration);
        BeginLunge(a.duration * Mathf.Max(0.15f, a.activeFrom + 0.15f));
        eventTime = a.hitTime; eventPending = !contact; pending = Pending.Melee;
        moveSpeedMultiplier = a.moveMultiplier;
        SetAttackSpeed(a.animSpeed);
        FireTrigger(a.trigger);
        bool kick = (a.trigger ?? "").Contains("Kick");
        bool knee = (a.trigger ?? "").Contains("Knee");
        Sfx.At(knee ? Sfx.Or(Sfx.B?.kneeWhoosh, Sfx.B?.punchWhoosh) : kick ? Sfx.Or(Sfx.B?.kickWhoosh, Sfx.B?.punchWhoosh) : Sfx.B?.punchWhoosh, transform.position);   // the others hear it through BrawlPlayer
    }

    private void StartThrow()
    {
        if (limitSnowballs && !InfiniteAmmo) Snowballs = Mathf.Max(0, Snowballs - 1);   // infinite buff: nothing is used up
        FaceCamera();
        busyTimer = throwDuration;
        eventTime = throwReleaseTime; eventPending = true; pending = Pending.Snowball;
        moveSpeedMultiplier = 0.4f;
        FireTrigger(throwTrigger);
    }

    private void FireTrigger(string trigger)
    {
        if (!HasTrigger(trigger)) return;
        foreach (string t in AllAttackTriggers())
            if (t != trigger && HasTrigger(t)) animator.ResetTrigger(t);
        animator.SetTrigger(trigger);
        AnimTriggerFired?.Invoke(trigger);
    }

    private IEnumerable<string> AllAttackTriggers()
    {
        yield return punch.trigger; yield return kneePunch.trigger; yield return throwTrigger; yield return comboTrigger; yield return comboEndTrigger;
        yield return flyingKick.trigger; yield return dropKick.trigger; yield return flipKick.trigger; yield return rollTrigger; yield return runRollTrigger;
        if (mmaKicks != null) foreach (MeleeAttack a in mmaKicks) if (a != null) yield return a.trigger;
    }

    private void EndAttack()
    {
        if ((rolling || (currentMelee != null && currentMelee.cutToLocomotion)) && animator != null)
        {
            // the roll / kick is cut short: go straight back to standing / running instead of playing the get-up
            int loco = Animator.StringToHash("Locomotion");
            if (animator.HasState(0, loco)) { animator.CrossFadeInFixedTime(loco, 0.12f, 0); AnimCrossFaded?.Invoke(loco, 0.12f, 0f); }
        }
        rolling = false;
        busyTimer = 0f; eventPending = false; pending = Pending.None;
        inCombo = false; currentMelee = null; contactAttack = null; lungeTarget = null;
        if (hitStopTimer > 0f && animator != null) { animator.speed = 1f; hitStopTimer = 0f; }
        moveSpeedMultiplier = 1f;
        lockFacing = false;
    }

    // ---------------- real contact hits: forearms / fists, thighs / knees / shins are capsules that follow the animation ----------------
    private MeleeAttack contactAttack;
    private float contactElapsed, contactLength;
    private readonly HashSet<Transform> contactHitOnce = new HashSet<Transform>();
    private readonly Dictionary<Transform, float> contactLastHit = new Dictionary<Transform, float>();

    private struct Limb { public HumanBodyBones from, to; public float extend; public Vector3 prevA, prevB; public bool hasPrev; }
    private readonly List<Limb> limbs = new List<Limb>();

    [Tooltip("Combo: the same target can be hit again after this many seconds.")]
    public float comboRehitDelay = 0.22f;
    [Tooltip("Hitbox size: the fists / knees hit as if they were this many times thicker than Strike Radius (chibi arms are short). 1 = exact.")]
    public float hitboxScale = 1.8f;
    [Tooltip("Extra reach in front of the character (metres): the hitbox reaches this much further forward than the fist / knee.")]
    public float extraReach = 0.15f;

    [Header("Attack lunge (step in so short arms connect)")]
    [Tooltip("When you punch / knee and someone is close in front of you, turn to them and step in until the fist / knee can touch.")]
    public bool attackLunge = true;
    [Tooltip("How far away (metres) a target can be for the step-in.")]
    public float lungeRange = 1.6f;
    [Tooltip("Only targets within this angle of where you face (degrees, each side).")]
    public float lungeAngle = 70f;
    [Tooltip("Step-in speed (metres per second).")]
    public float lungeSpeed = 6f;
    [Tooltip("Space left between the two bodies after the step-in (metres).")]
    public float lungeGap = 0.05f;

    private Collider lungeTarget;
    private float lungeTimeLeft, lungeSpeedNow = 6f;

    /// <summary>Pick the closest hittable thing in front (within Lunge Range / Angle) to step in to.</summary>
    private void BeginLunge(float seconds)
    {
        lungeTarget = null;
        if (!attackLunge || cc == null) return;
        Vector3 me = transform.position;
        Vector3 fwd = transform.forward; fwd.y = 0f; fwd.Normalize();
        float best = float.MaxValue;
        float range = currentMelee != null && currentMelee.lungeRange > 0f ? currentMelee.lungeRange : lungeRange;
        lungeSpeedNow = Mathf.Clamp(range / Mathf.Max(0.1f, seconds), lungeSpeed, 14f);   // long-range kicks close the gap in time
        foreach (Collider col in Physics.OverlapSphere(me + Vector3.up * 0.5f, range + 0.5f, hitMask, QueryTriggerInteraction.Ignore))
        {
            if (col == null || col.transform.IsChildOf(transform) || !IsHittable(col)) continue;
            Vector3 to = col.bounds.center - me; to.y = 0f;
            float d = to.magnitude;
            if (d < 0.001f || d > range + 0.5f) continue;
            if (Vector3.Angle(fwd, to) > lungeAngle) continue;
            if (d < best) { best = d; lungeTarget = col; }
        }
        lungeTimeLeft = seconds;
    }

    private void UpdateLunge()
    {
        if (lungeTarget == null || lungeTimeLeft <= 0f || cc == null || !cc.enabled) return;
        lungeTimeLeft -= Time.deltaTime;
        Vector3 to = lungeTarget.bounds.center - transform.position; to.y = 0f;
        float dist = to.magnitude;
        if (dist < 0.001f) return;
        Vector3 dir = to / dist;
        transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 1f - Mathf.Exp(-25f * Time.deltaTime));   // face the target
        float myR = cc.radius * Mathf.Max(Mathf.Abs(transform.lossyScale.x), Mathf.Abs(transform.lossyScale.z));
        Vector3 e = lungeTarget.bounds.extents;
        float theirR = Mathf.Min(e.x, e.z);
        float stopAt = myR + theirR + lungeGap;
        if (dist <= stopAt) return;
        if (cc != null && cc.enabled) cc.Move(dir * Mathf.Min(lungeSpeedNow * Time.deltaTime, dist - stopAt));
    }

    /// <summary>Only things that can be hit count (players, dummies, loose physics objects) - not the floor, walls or trees.</summary>
    private static bool IsHittable(Collider col)
    {
        if (col.GetComponentInParent<ICombatHittable>() != null) return true;
        return col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic;
    }
    [Tooltip("Hit stop: the attacker's animation freezes this long when a hit lands (makes hits feel solid). 0 = off.")]
    public float hitStop = 0.06f;
    private float hitStopTimer;

    private void AddLimb(HumanBodyBones a, HumanBodyBones b, float extend) { limbs.Add(new Limb { from = a, to = b, extend = extend }); }

    /// <summary>Start following the striking limbs for this attack. False = no humanoid bones (falls back to the timed sphere).</summary>
    private bool BeginContact(MeleeAttack a, float length)
    {
        contactAttack = null;
        if (a == null || !a.contactHits || animator == null || !animator.isHuman) return false;
        limbs.Clear();
        StrikeLimb limb = a.strikeWith;
        if (limb == StrikeLimb.Auto) limb = a.trigger != null && a.trigger.IndexOf("Knee", System.StringComparison.OrdinalIgnoreCase) >= 0 ? StrikeLimb.Knees : StrikeLimb.Fists;
        if (limb == StrikeLimb.Fists || limb == StrikeLimb.FistsAndFeet)
        {
            AddLimb(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.45f);    // forearm + fist
            AddLimb(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.45f);
        }
        if (limb == StrikeLimb.Knees || limb == StrikeLimb.KneesAndFeet)
        {
            AddLimb(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.15f);   // thigh + knee
            AddLimb(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.15f);
            AddLimb(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0f);          // shin
            AddLimb(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0f);
        }
        if (limb == StrikeLimb.Feet)
        {
            AddLimb(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.45f);   // shin + foot
            AddLimb(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.45f);
            AddLimb(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0f);  // knee
            AddLimb(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0f);
        }
        if (limb == StrikeLimb.FistsAndFeet || limb == StrikeLimb.KneesAndFeet)
        {
            AddLimb(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.35f);
            AddLimb(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.35f);
        }
        bool any = false;
        for (int i = 0; i < limbs.Count; i++)
            if (LimbEnds(limbs[i], out _, out _)) { any = true; break; }
        if (!any) return false;
        contactAttack = a;
        contactElapsed = 0f;
        contactLength = Mathf.Max(0.05f, length);
        contactHitOnce.Clear();
        contactLastHit.Clear();
        return true;
    }

    private bool LimbEnds(Limb l, out Vector3 a, out Vector3 b)
    {
        a = b = Vector3.zero;
        Transform ta = animator.GetBoneTransform(l.from), tb = animator.GetBoneTransform(l.to);
        if (ta == null || tb == null) return false;
        a = ta.position; b = tb.position;
        b += (b - a) * l.extend;   // reach past the wrist / knee to the end of the fist / kneecap
        return true;
    }

    /// <summary>Stops the current attack at once (you got hit while attacking).</summary>
    public void CancelAttack()
    {
        if (busyTimer <= 0f) return;
        EndAttack();
        if (animator != null) animator.speed = 1f;
        hitStopTimer = 0f;
    }

    private void UpdateContactHits()
    {
        if (hitStopTimer > 0f)
        {
            hitStopTimer -= Time.unscaledDeltaTime;
            if (hitStopTimer <= 0f && animator != null) animator.speed = 1f;
        }
        if (contactAttack == null || animator == null) return;
        MeleeAttack a = contactAttack;
        contactElapsed += Time.deltaTime;
        float f = contactElapsed / contactLength;
        bool active = f >= a.activeFrom && f <= a.activeTo;
        if (active) Physics.SyncTransforms();   // other players were just moved by the network: test against where they are NOW
        bool hitSomething = false;

        for (int li = 0; li < limbs.Count; li++)
        {
            Limb l = limbs[li];
            if (!LimbEnds(l, out Vector3 ca, out Vector3 cb)) continue;
            Vector3 pa = l.hasPrev ? l.prevA : ca, pb = l.hasPrev ? l.prevB : cb;
            l.prevA = ca; l.prevB = cb; l.hasPrev = true;
            limbs[li] = l;
            if (!active) continue;

            // the limb as a capsule, tested at a few points between last frame and now (fast swings never pass through)
            float travel = Mathf.Max((ca - pa).magnitude, (cb - pb).magnitude);
            float hr = a.strikeRadius * Mathf.Max(0.1f, hitboxScale);
            Vector3 reach = transform.forward * Mathf.Max(0f, a.extraReach >= 0f ? a.extraReach : extraReach);
            int steps = Mathf.Clamp(Mathf.CeilToInt(travel / Mathf.Max(0.02f, hr)), 1, 6);
            for (int st = 1; st <= steps; st++)
            {
                float t = st / (float)steps;
                Vector3 A = Vector3.Lerp(pa, ca, t), B = Vector3.Lerp(pb, cb, t) + reach;
                foreach (Collider col in Physics.OverlapCapsule(A, B, hr, hitMask, QueryTriggerInteraction.Ignore))
                {
                    if (col == null || col.transform.IsChildOf(transform) || !IsHittable(col)) continue;
                    Transform root = col.attachedRigidbody != null ? col.attachedRigidbody.transform : col.transform.root;
                    if (inCombo)
                    {
                        if (contactLastHit.TryGetValue(root, out float last) && Time.time - last < comboRehitDelay) continue;
                        contactLastHit[root] = Time.time;
                    }
                    else if (!contactHitOnce.Add(root)) continue;   // one hit per target per attack

                    Vector3 dir = col.bounds.center - transform.position; dir.y = 0f;
                    dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : transform.forward;
                    ApplyHit(col, new CombatHit { attacker = gameObject, attack = a.trigger, point = SafeClosestPoint(col, B), direction = dir, force = a.force, damage = a.damage }, logHits);
                    hitSomething = true;
                }
            }
        }
        if (hitSomething)
        {
            if (shakeOnHit && bot == null) ScreenShake.Play(0.35f * CameraMotion, 0.12f);
            if (hitStop > 0f && animator != null) { animator.speed = 0f; hitStopTimer = hitStop; }
        }
    }

    private Vector3 MeleeCenter(MeleeAttack a) => transform.position + Vector3.up * a.height + transform.forward * a.range;

    private void DoMeleeHit(MeleeAttack a)
    {
        Vector3 center = MeleeCenter(a);
        Collider[] cols = Physics.OverlapSphere(center, a.radius * Mathf.Max(0.1f, hitboxScale * 0.75f), hitMask, QueryTriggerInteraction.Ignore);
        System.Collections.Generic.HashSet<Transform> done = new System.Collections.Generic.HashSet<Transform>();
        bool hitSomething = false;
        foreach (Collider col in cols)
        {
            if (col == null || col.transform.IsChildOf(transform) || !IsHittable(col)) continue;
            Transform root = col.attachedRigidbody != null ? col.attachedRigidbody.transform : col.transform.root;
            if (!done.Add(root)) continue;

            Vector3 dir = col.bounds.center - transform.position; dir.y = 0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : transform.forward;
            ApplyHit(col, new CombatHit { attacker = gameObject, attack = a.trigger, point = SafeClosestPoint(col, center), direction = dir, force = a.force, damage = a.damage }, logHits);
            hitSomething = true;
        }
        if (hitSomething && shakeOnHit) ScreenShake.Play(0.35f * CameraMotion, 0.12f);
    }

    /// <summary>Collider.ClosestPoint only works on Box / Sphere / Capsule / convex Mesh colliders (buildings, trees, the floor are not): use the bounds for the others.</summary>
    private static Vector3 SafeClosestPoint(Collider col, Vector3 p)
    {
        if (col is BoxCollider || col is SphereCollider || col is CapsuleCollider || col is CharacterController
            || (col is MeshCollider mc && mc.convex)) return col.ClosestPoint(p);
        return col.bounds.ClosestPoint(p);
    }

    private static void SpawnHitBlood(Collider col, CombatHit hit)
    {
        if (hit.damage <= 0f || hit.attack == "Snowball") return;     // 雪球不流血
        PlayerControl victim = col.GetComponentInParent<PlayerControl>();
        if (victim == null) return;                                    // 只有玩家会流血,木桩和物体不会
        if (victim.IsRolling) return;                                  // 翻滚闪避时不流血
        if (MoneyFx.Instance == null) return;

        Vector3 point = hit.point + Vector3.up * 0.1f;
        MoneyFx.Instance.HitBlood(point, hit.direction);               // 自己这边马上看到

        BrawlMatchManager bm = BrawlMatchManager.Instance;
        if (bm != null && bm.IsSpawned) bm.BroadcastHitFx(point, hit.direction);   // 其他玩家也看到
    }

    /// <summary>Shared by punches and snowballs: tells the target, pushes rigidbodies and other players.</summary>
    public static void ApplyHit(Collider col, CombatHit hit, bool log = true)
    {
        ICombatHittable h = col.GetComponentInParent<ICombatHittable>();
        if (h != null) h.OnCombatHit(hit);
        SpawnHitBlood(col, hit);

        if (col.attachedRigidbody != null && !col.attachedRigidbody.isKinematic)
            col.attachedRigidbody.AddForceAtPosition((hit.direction + Vector3.up * 0.3f) * hit.force, hit.point, ForceMode.Impulse);

        PlayerControl other = col.GetComponentInParent<PlayerControl>();
        if (other != null && other.enabled && !other.IsNetworkInstance && (hit.attacker == null || other.gameObject != hit.attacker))
            other.AddKnockback(hit.direction * hit.force);

        if (log) Debug.Log("[PlayerControl] " + hit.attack + " hit '" + col.name + "' for " + hit.damage + " damage", col.gameObject);
    }

    private static Material snowMat;
    public static Material SnowMaterial()
    {
        if (snowMat != null) return snowMat;
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        snowMat = new Material(s) { name = "Snowball (auto)", color = new Color(0.95f, 0.97f, 1f) };
        if (snowMat.HasProperty("_Smoothness")) snowMat.SetFloat("_Smoothness", 0.2f);
        return snowMat;
    }

    private Vector3 HandPosition()
    {
        if (animator != null && animator.isHuman)
        {
            Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hand != null) return hand.position + transform.forward * 0.15f;
        }
        return transform.position + Vector3.up * 1.5f + transform.forward * 0.5f + transform.right * 0.25f;
    }

    /// <summary>Where a snowball thrown right now starts and how fast it flies (used by the throw AND the aim arc, so they match).</summary>
    private void ComputeThrow(out Vector3 start, out Vector3 velocity)
    {
        start = HandPosition();

        // aim at what the centre of the screen looks at
        Vector3 target = start + transform.forward * 30f;
        Camera c = Camera.main;
        if (bot != null)
        {
            if (bot.hasAimPoint) target = bot.aimPoint;
        }
        else if (c != null)
        {
            Ray ray = c.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            target = ray.GetPoint(40f);
            float best = float.MaxValue;
            foreach (RaycastHit h in Physics.RaycastAll(ray, 60f, hitMask, QueryTriggerInteraction.Ignore))
                if (!h.transform.IsChildOf(transform) && h.distance < best && h.distance > 1f && h.collider.GetComponentInParent<Snowball>() == null) { best = h.distance; target = h.point; }   // not a snowball in the air
        }
        Vector3 dir = (target - start).normalized;
        // faster throws, and faster still the further you aim: a far throw no longer floats up in a slow, high arc
        float dist = Vector3.Distance(start, target);
        float near = Mathf.Max(snowballSpeed, snowballMinSpeed);
        float speed = Mathf.Lerp(near, Mathf.Max(near, snowballFarSpeed), Mathf.Clamp01(dist / Mathf.Max(1f, snowballFarDistance)));
        float lift = snowballUpward;
        if (snowballHitsCrosshair)
        {
            // gravity pulls the ball down 0.5*g*t^2 on the way: add exactly that much upward speed so it arrives at the target, high or low
            float flight = dist / Mathf.Max(1f, speed);
            lift = Mathf.Min(0.5f * Mathf.Abs(Physics.gravity.y) * flight, snowballMaxLift);
        }
        velocity = dir * speed + Vector3.up * lift;
    }

    private void SpawnSnowball()
    {
        ComputeThrow(out Vector3 start, out Vector3 velocity);

        GameObject ball;
        if (snowballPrefab != null) ball = Instantiate(snowballPrefab, start, Quaternion.identity);
        else
        {
            ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Snowball";
            ball.transform.position = start;
            ball.transform.localScale = Vector3.one * snowballRadius * 2f;
            ball.GetComponent<Renderer>().sharedMaterial = SnowMaterial();
        }

        Rigidbody rb = ball.GetComponent<Rigidbody>();
        if (rb == null) rb = ball.AddComponent<Rigidbody>();
        rb.mass = 0.2f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.useGravity = true;
        rb.linearVelocity = velocity;
        SnowballThrown?.Invoke(start, rb.linearVelocity);
        Sfx.At(Sfx.B?.throwWhoosh, start);

        Collider ballCol = ball.GetComponent<Collider>();
        if (ballCol != null)
            foreach (Collider mine in GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(ballCol, mine);

        Snowball sb = ball.GetComponent<Snowball>();
        if (sb == null) sb = ball.AddComponent<Snowball>();
        sb.owner = gameObject;
        sb.force = snowballForce;
        sb.hitMask = hitMask;
        sb.logHits = logHits;
        sb.damage = snowballDamage;
        Destroy(ball, snowballLifetime);
    }

    // =====================================================================
    //  CROUCH
    // =====================================================================
    private float crouchSpeedMultiplier = 1f;
    private bool blockJump;
    private bool crouchParams;
    private int crouchingHash, crouchTimeHash;
    private bool wantCrouch;       // what the player asks for
    private bool inCrouchState;    // Animator is in the crouch state
    private float crouchT = 1f;    // clip time: 1 = standing, 0 = fully crouched
    private float standHeight, standCenterY, standTargetY;

    /// <summary>True while crouched or going down / standing up.</summary>
    public bool IsCrouching => inCrouchState;

    private void InitCrouch()
    {
        standHeight = cc.height;
        standCenterY = cc.center.y;
        standTargetY = targetOffset.y;
        crouchingHash = Animator.StringToHash("Crouching");
        crouchTimeHash = Animator.StringToHash("CrouchTime");
        bool a = false, b = false;
        if (animator != null && animator.runtimeAnimatorController != null)
            foreach (AnimatorControllerParameter p in animator.parameters)
            {
                if (p.nameHash == crouchingHash && p.type == AnimatorControllerParameterType.Bool) a = true;
                if (p.nameHash == crouchTimeHash && p.type == AnimatorControllerParameterType.Float) b = true;
            }
        crouchParams = a && b;
        if (enableCrouch && !crouchParams) Debug.LogWarning("[PlayerControl] Animator has no 'Crouching' / 'CrouchTime' parameters. Run 'Bunkapoly > Setup Combat Animations'.");
    }

    private void UpdateCrouch()
    {
        bool held = false, pressed = false;
        if (enableCrouch)
        {
#if ENABLE_INPUT_SYSTEM
            Keyboard k = Keyboard.current;
            if (k != null)
            {
                held = k.leftCtrlKey.isPressed || k.rightCtrlKey.isPressed;
                pressed = k.leftCtrlKey.wasPressedThisFrame || k.rightCtrlKey.wasPressedThisFrame;
            }
#else
            held = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            pressed = Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl);
#endif
            if (bot != null) { held = bot.crouch; pressed = false; }
        }
        if (!enableCrouch || inputLocked || (UiOpen && bot == null)) wantCrouch = false;
        else if (holdToCrouch) wantCrouch = held;
        else if (pressed) wantCrouch = !wantCrouch;

        // can't start crouching mid-air or mid-attack (toggle mode forgets the press)
        if (wantCrouch && !inCrouchState && (!cc.isGrounded || IsAttacking) && !holdToCrouch) wantCrouch = false;
        if (wantCrouch && !inCrouchState && cc.isGrounded && !IsAttacking) { inCrouchState = true; crouchT = 1f; }

        if (inCrouchState)
        {
            bool blocked = checkHeadroom && !HasHeadroom();
            stuckUnderCeiling = !wantCrouch && blocked;          // wants to stand, but something is above the head
            bool goDown = wantCrouch || blocked;
            crouchT = goDown ? Mathf.MoveTowards(crouchT, 0f, Time.deltaTime / Mathf.Max(0.01f, crouchDownTime))
                             : Mathf.MoveTowards(crouchT, 1f, Time.deltaTime / Mathf.Max(0.01f, standUpTime));
            if (!goDown && crouchT >= 1f) inCrouchState = false;   // fully up -> back to normal
        }

        float down = inCrouchState ? 1f - crouchT : 0f;          // 0 standing .. 1 crouched
        ApplyCrouchBody(down);

        crouchSpeedMultiplier = inCrouchState ? Mathf.Lerp(1f, crouchMoveMultiplier, Mathf.Clamp01(down * 3f)) : 1f;
        // stuck under something low (a statue's legs...): always allow crawling out, even if crouch-walking is off
        if (inCrouchState && stuckUnderCeiling) crouchSpeedMultiplier = Mathf.Max(crouchSpeedMultiplier, stuckCrawlSpeed);
        if (!inCrouchState) stuckUnderCeiling = false;
        blockJump = inCrouchState;

        if (crouchParams)
        {
            animator.SetFloat(crouchTimeHash, crouchT);
            animator.SetBool(crouchingHash, inCrouchState);
        }
    }

    private void ApplyCrouchBody(float down)
    {
        float h = Mathf.Lerp(standHeight, standHeight * crouchHeightFactor, down);
        h = Mathf.Max(h, cc.radius * 2f + 0.05f);
        // keep the feet where they are: move the centre down by half of what we removed
        cc.height = h;
        cc.center = new Vector3(cc.center.x, standCenterY - (standHeight - h) * 0.5f, cc.center.z);

        Vector3 o = targetOffset;
        o.y = Mathf.Lerp(standTargetY, standTargetY * cameraHeightFactor, down);
        targetOffset = o;
    }

    private bool HasHeadroom()
    {
        float s = transform.lossyScale.y;
        float feet = transform.position.y + (standCenterY - standHeight * 0.5f) * s;
        float r = cc.radius * Mathf.Max(transform.lossyScale.x, transform.lossyScale.z) * 0.9f;
        Vector3 top = new Vector3(transform.position.x, feet + standHeight * s - r, transform.position.z);
        Vector3 bottom = new Vector3(transform.position.x, feet + cc.height * s, transform.position.z);
        if (bottom.y > top.y) return true;
        foreach (Collider c in Physics.OverlapCapsule(bottom, top, r, ~0, QueryTriggerInteraction.Ignore))
            if (c != null && !c.transform.IsChildOf(transform)) return false;
        return true;
    }

    private void OnDrawGizmosSelected()
    {
        if (contactAttack != null && animator != null)
        {
            Gizmos.color = new Color(1f, 0.2f, 0.9f, 0.8f);
            foreach (Limb l in limbs)
                if (LimbEnds(l, out Vector3 a, out Vector3 b)) { Gizmos.DrawWireSphere(a, contactAttack.strikeRadius); Gizmos.DrawWireSphere(b, contactAttack.strikeRadius); Gizmos.DrawLine(a, b); }
        }
        Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(MeleeCenter(punch), punch.radius);
        Gizmos.color = new Color(1f, 0.7f, 0.2f, 0.6f);
        Gizmos.DrawWireSphere(MeleeCenter(kneePunch), kneePunch.radius);
    }
}

/// <summary>Anything that should react to punches / snowballs (other players, NPCs, targets) implements this.</summary>
public interface ICombatHittable
{
    void OnCombatHit(CombatHit hit);
}

public struct CombatHit
{
    public GameObject attacker;
    public string attack;      // "Punch", "KneePunch", "Snowball"
    public Vector3 point;
    public Vector3 direction;
    public float force;
    public float damage;
}

/// <summary>
/// Added automatically by PlayerControl to the object that has the Animator (Male1).
/// Hands the attack animation's root motion (the forward step of a knee punch etc.) to PlayerControl,
/// which moves the CharacterController with it. Outside attacks the motion is ignored (walking is done by code).
/// </summary>
public class PlayerAnimatorRelay : MonoBehaviour
{
    private Animator anim;
    private PlayerControl pc;

    private void Awake()
    {
        anim = GetComponent<Animator>();
        pc = GetComponentInParent<PlayerControl>();
    }

    private void OnAnimatorMove()
    {
        if (anim == null || pc == null) return;
        pc.OnAttackRootMotion(anim.deltaPosition);
    }
}