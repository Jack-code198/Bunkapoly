using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

/// <summary>
/// One player in the multiplayer brawl. Lives on the BrawlPlayer prefab next to PlayerControl,
/// a CharacterController, a NetworkObject and a NetworkTransform (Authority Mode = Owner).
///  - The owner moves and fights with PlayerControl; everybody else just sees the result.
///  - The character model is the one picked on the selection screen (CharacterLibrary), created at runtime.
///  - Animations: walk speed / grounded / crouch are synced continuously, attacks / jumps are sent as one-off messages.
///  - Damage: the attacker's machine finds the hit, the host checks it and lowers Health, then everyone shows the hit.
///  - Health 0 = knocked out: lies down, its owner watches the others (click = next player).
/// Made by the menu Bunkapoly > Setup Brawl Mode In This Scene.
/// </summary>
[RequireComponent(typeof(PlayerControl))]
public class BrawlPlayer : NetworkBehaviour, ICombatHittable
{
    public static readonly List<BrawlPlayer> All = new List<BrawlPlayer>();
    /// <summary>The player this computer controls (null before it spawns).</summary>
    public static BrawlPlayer Local { get; private set; }
    /// <summary>Set during the win celebration: no name tags / HP bar.</summary>
    public static bool HideHud;

    [Header("Character")]
    [Tooltip("Animator Controller used for every character in the brawl (has punch / combo / knee / throw / crouch / KO). PlayerAnim_Male_3D.")]
    public RuntimeAnimatorController brawlController;
    [Tooltip("Height of the character model in metres (the model is scaled to this). Set by the setup menu from the test player in the scene.")]
    public float characterHeight = 1.1f;
    [Tooltip("Model index used when nothing was picked.")]
    public int defaultModel = 0;
    [Tooltip("Make the CharacterController hug the body (height = Character Height, thin), so fists and knees can reach the other players.")]
    public bool fitColliderToBody = true;
    [Range(0.08f, 0.35f)] public float bodyRadiusOfHeight = 0.17f;
    [Tooltip("Seconds the hit player freezes on impact (makes hits feel solid).")]
    public float impactFreeze = 0.08f;

    [Header("Health")]
    public float maxHealth = 250f;

    [Header("Hit reaction")]
    [Tooltip("Seconds you can't attack / move freely after a punch or knee.")]
    public float meleeStagger = 0.35f;
    [Range(0f, 1f)] public float meleeStaggerMove = 0f;
    [Tooltip("Seconds you are slowed after a snowball hits you.")]
    public float snowballStagger = 0.7f;
    [Range(0f, 1f)] public float snowballStaggerMove = 0.35f;
    [Tooltip("Optional Animator trigger played when hit (e.g. a Mixamo 'Hit Reaction' state). Ignored if the Animator doesn't have it.")]
    public string hitTrigger = "Hit";
    public Color flashColor = new Color(1f, 0.25f, 0.2f);
    public float flashTime = 0.15f;

    [Header("Knocked out")]
    [Tooltip("Animator state played when Health reaches 0 (from Defeated.fbx, added by Setup Combat Animations).")]
    public string koStateName = "defeated";
    [Tooltip("Seconds after being knocked out before the camera starts following the other players.")]
    public float spectateDelay = 1.5f;

    [Header("Spectate - free ghost camera")]
    [Tooltip("Start in the free ghost camera instead of following a player. Tab switches between the two at any time.")]
    public bool startInFreeCam = false;
    [Tooltip("Ghost camera speed in metres per second (mouse wheel changes it while flying).")]
    public float freeCamSpeed = 8f;
    [Tooltip("Speed multiplier while holding Shift.")]
    public float freeCamFastMultiplier = 3f;
    [Tooltip("Degrees per mouse pixel (new Input System). Legacy Input uses this x 25 on the Mouse X / Y axes.")]
    public float freeLookSensitivity = 0.12f;

    [Header("Name tag (above the other players)")]
    public bool showNameTag = true;

    // ---------- synced state ----------
    public NetworkVariable<float> Health = new NetworkVariable<float>(250f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public NetworkVariable<bool> Alive = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public NetworkVariable<int> ModelIndex = new NetworkVariable<int>(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    public NetworkVariable<int> ColorIndex = new NetworkVariable<int>(-1, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    private NetworkVariable<bool> isBot = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
    /// <summary>True for AI players (driven by BrawlBot on the host).</summary>
    public bool IsBot => isBot.Value;
    public NetworkVariable<FixedString64Bytes> PlayerName = new NetworkVariable<FixedString64Bytes>(new FixedString64Bytes("Player"), NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

    // written by the owner, read by everyone else to animate the copy
    private NetworkVariable<float> netSpeed = new NetworkVariable<float>(0f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private NetworkVariable<bool> netGrounded = new NetworkVariable<bool>(true, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private NetworkVariable<bool> netCrouching = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    private NetworkVariable<float> netCrouchTime = new NetworkVariable<float>(1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    // rolling = dodging: the host ignores hits while it is true
    private NetworkVariable<bool> netRolling = new NetworkVariable<bool>(false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
    /// <summary>True while this player rolls (on every computer): snowballs fly through, hits do nothing.</summary>
    public bool IsRollingNow => IsSpawned && netRolling.Value;

    public string DisplayName => PlayerName.Value.ToString();
    public Color DisplayColor => ColorIndex.Value >= 0 ? CharacterLibrary.ColorAt(ColorIndex.Value) : Color.white;

    private PlayerControl pc;
    private Animator anim;
    private GameObject modelInstance;
    private int appliedModel = -999;
    private readonly List<Renderer> rends = new List<Renderer>();
    private readonly List<Color> baseColors = new List<Color>();
    private MaterialPropertyBlock mpb;
    private float flashT, lastFlash;
    private BrawlHeadDisplay head;

    private static readonly int SpeedH = Animator.StringToHash("Speed");
    private static readonly int GroundedH = Animator.StringToHash("Grounded");
    private static readonly int CrouchingH = Animator.StringToHash("Crouching");
    private static readonly int CrouchTimeH = Animator.StringToHash("CrouchTime");
    private readonly HashSet<int> animParams = new HashSet<int>();

    // ================================================================
    //  Server: set up before Spawn
    // ================================================================
    // NetworkVariables must not be written before Spawn() (Netcode warns "doesn't know its NetworkBehaviour yet").
    // So ServerInit only remembers the values; they are written at the very start of OnNetworkSpawn on the server,
    // which is still before the spawn message is built, so every client receives them with the spawn.
    private bool initPending;
    private string initName; private int initModel, initColor; private bool initBot;

    public void ServerInit(string playerName, int model, int color, bool bot = false)
    {
        initName = playerName; initModel = model; initColor = color; initBot = bot;
        initPending = true;
        if (IsSpawned) ApplyServerInit();   // called after Spawn: write right away
    }

    private void ApplyServerInit()
    {
        if (!initPending) return;
        initPending = false;
        isBot.Value = initBot;
        PlayerName.Value = new FixedString64Bytes(string.IsNullOrWhiteSpace(initName) ? "Player" : initName.Trim());
        ModelIndex.Value = initModel;
        ColorIndex.Value = initColor;
        Health.Value = maxHealth;
        Alive.Value = true;
    }

    // ================================================================
    //  Spawn / despawn
    // ================================================================
    public override void OnNetworkSpawn()
    {
        base.OnNetworkSpawn();
        if (IsServer) ApplyServerInit();
        pc = GetComponent<PlayerControl>();
        mpb = new MaterialPropertyBlock();
        if (!All.Contains(this)) All.Add(this);

        FitColliderToBody();
        CacheStandCollider();
        ApplyModel(ModelIndex.Value);
        ModelIndex.OnValueChanged += OnModelChanged;
        Alive.OnValueChanged += OnAliveChanged;
        Health.OnValueChanged += OnHealthChanged;
        PlayerName.OnValueChanged += OnNameChanged;
        ColorIndex.OnValueChanged += OnColorChanged;

        if (IsOwner)
        {
            pc.AnimTriggerFired += SendTrigger;
            pc.AnimCrossFaded += SendCrossFade;
            pc.AnimFloatSet += SendFloat;
            pc.SnowballThrown += SendSnowball;
            if (IsBot)
            {
                // the host runs the AI; everybody (host included) sees a name tag above the bot
                BrawlBot brain = gameObject.AddComponent<BrawlBot>();
                brain.Init(this, pc, BrawlMatchManager.Instance != null ? BrawlMatchManager.Instance.botDifficulty : BrawlBot.Difficulty.Normal);
                if (showNameTag) MakeTag();
            }
            else
            {
                Local = this;
                pc.BeginLocalControl();
            }
        }
        else
        {
            pc.enabled = false;
            if (showNameTag) MakeTag();
        }
        if (!Alive.Value) EnterKnockedOut(true);
    }

    public override void OnNetworkDespawn()
    {
        All.Remove(this);
        ModelIndex.OnValueChanged -= OnModelChanged;
        Alive.OnValueChanged -= OnAliveChanged;
        Health.OnValueChanged -= OnHealthChanged;
        PlayerName.OnValueChanged -= OnNameChanged;
        ColorIndex.OnValueChanged -= OnColorChanged;
        if (pc != null)
        {
            pc.AnimTriggerFired -= SendTrigger;
            pc.AnimCrossFaded -= SendCrossFade;
            pc.AnimFloatSet -= SendFloat;
            pc.SnowballThrown -= SendSnowball;
        }
        if (Local == this) Local = null;
        ReleaseFreeCursor();
        RestoreBrain();
        if (head != null) Destroy(head.gameObject);
        base.OnNetworkDespawn();
    }

    private void OnModelChanged(int a, int b) { ApplyModel(b); }
    private void OnHealthChanged(float a, float b) { UpdateTag(); }
    private void OnNameChanged(FixedString64Bytes a, FixedString64Bytes b) { UpdateTag(); }
    private void OnColorChanged(int a, int b) { ApplyOutline(); UpdateTag(); }

    /// <summary>Profile picture: mine, the one synced from the lobby for other people, the default one for bots.</summary>
    public Sprite AvatarSprite()
    {
        Sprite s = null;
        if (!IsBot)
        {
            if (NetworkManager != null && OwnerClientId == NetworkManager.LocalClientId) s = MatchSessionData.GetAvatarSprite();
            if (s == null) s = RoomPlayerState.GetSyncedAvatarForClient(OwnerClientId);
        }
        return s != null ? s : MatchSessionData.defaultAvatarSprite;
    }

    // ---------- outline in the player's colour (same way as the board game) ----------
    private readonly List<Material> outlineMats = new List<Material>();

    /// <summary>The characters have a second material with "outline" in its name (the dark rim): colour it with the player's colour.</summary>
    private void ApplyOutline()
    {
        if (modelInstance == null) return;
        if (outlineMats.Count == 0)
            foreach (Renderer r in modelInstance.GetComponentsInChildren<Renderer>(true))
            {
                Material[] ms = r.materials;   // instances: only this player's outline changes
                for (int i = 0; i < ms.Length; i++)
                    if (ms[i] != null && ms[i].name.ToLowerInvariant().Contains("outline")) outlineMats.Add(ms[i]);
            }
        Color c = DisplayColor;
        foreach (Material m in outlineMats)
            foreach (string prop in new[] { "_BaseColor", "_Color", "_OutlineColor", "_Outline_Color", "_EdgeColor" })
                if (m.HasProperty(prop)) m.SetColor(prop, c);
    }

    // ================================================================
    //  Character model
    // ================================================================
    private void ApplyModel(int index)
    {
        CharacterLibrary lib = CharacterLibrary.Load();
        if (lib == null || lib.characters == null || lib.characters.Count == 0) { Debug.LogWarning("[BrawlPlayer] No CharacterLibrary in Resources - no model."); return; }
        if (index < 0 || index >= lib.characters.Count || lib.characters[index] == null || lib.characters[index].prefab == null)
            index = Mathf.Clamp(defaultModel, 0, lib.characters.Count - 1);
        if (index == appliedModel || lib.characters[index].prefab == null) return;
        appliedModel = index;
        feetFitted = false; feetFitTimer = 0.35f;

        if (modelInstance != null) Destroy(modelInstance);
        outlineMats.Clear();
        modelInstance = Instantiate(lib.characters[index].prefab, transform, false);
        modelInstance.name = "Model";
        modelInstance.SetActive(true);
        modelInstance.transform.localPosition = Vector3.zero;
        modelInstance.transform.localRotation = Quaternion.identity;
        foreach (Collider c in modelInstance.GetComponentsInChildren<Collider>(true)) Destroy(c);

        anim = modelInstance.GetComponentInChildren<Animator>(true);
        if (anim != null)
        {
            RuntimeAnimatorController own = lib.characters[index].controller3D;   // e.g. Female 1 -> PlayerAnim_Female3D (her own blink)
            if (own != null) anim.runtimeAnimatorController = own;
            else if (brawlController != null) anim.runtimeAnimatorController = brawlController;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animParams.Clear();
            if (anim.runtimeAnimatorController != null)
                foreach (AnimatorControllerParameter p in anim.parameters) animParams.Add(p.nameHash);
        }

        FitModelSize();

        rends.Clear(); baseColors.Clear();
        foreach (Renderer r in modelInstance.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            Material m = r.sharedMaterial;
            Color c = Color.white;
            if (m != null) c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : (m.HasProperty("_Color") ? m.color : Color.white);
            rends.Add(r); baseColors.Add(c);
        }

        pc.SetAnimator(anim);
        ApplyOutline();
        if (!Alive.Value) EnterKnockedOut(true);
    }

    // ---- crouch collider for the copies of OTHER players (their PlayerControl is switched off here) ----
    private float standCcHeight = -1f, standCcCenterY;
    private void CacheStandCollider()
    {
        CharacterController c = GetComponent<CharacterController>();
        if (c == null) return;
        standCcHeight = c.height;
        standCcCenterY = c.center.y;
    }

    private void ApplyRemoteCrouchCollider()
    {
        if (standCcHeight <= 0f) return;
        CharacterController c = GetComponent<CharacterController>();
        if (c == null) return;
        float factor = pc != null ? pc.crouchHeightFactor : 0.6f;
        float down = netCrouching.Value ? Mathf.Clamp01(1f - netCrouchTime.Value) : 0f;   // 0 standing .. 1 crouched
        float h = Mathf.Max(Mathf.Lerp(standCcHeight, standCcHeight * factor, down), c.radius * 2f + 0.05f);
        if (Mathf.Abs(c.height - h) < 0.001f) return;
        float bottom = standCcCenterY - standCcHeight * 0.5f;   // feet stay where they are
        c.height = h;
        c.center = new Vector3(c.center.x, bottom + h * 0.5f, c.center.z);
    }

    /// <summary>Scales the model to Character Height and stands its feet on the bottom of the CharacterController.</summary>
    private void FitColliderToBody()
    {
        if (!fitColliderToBody) return;
        CharacterController c = GetComponent<CharacterController>();
        if (c == null) return;
        float s = Mathf.Max(0.0001f, transform.lossyScale.y);
        float h = characterHeight / s;
        float r = Mathf.Max(0.05f, characterHeight * bodyRadiusOfHeight) / s;
        float bottom = c.center.y - c.height * 0.5f;   // keep the feet where they are
        c.height = Mathf.Max(h, r * 2f + 0.01f);
        c.radius = r;
        c.center = new Vector3(c.center.x, bottom + c.height * 0.5f, c.center.z);
        c.stepOffset = Mathf.Min(c.stepOffset, c.height * 0.3f);
    }

    private System.Collections.IEnumerator ImpactFreeze(float t)
    {
        if (anim == null || t <= 0f) yield break;
        anim.speed = 0.05f;
        yield return new WaitForSecondsRealtime(t);
        if (anim != null) anim.speed = 1f;
    }

    private void FitModelSize()
    {
        if (modelInstance == null) return;
        Bounds b; if (!ModelBounds(out b) || b.size.y < 0.0001f) return;
        float f = characterHeight / b.size.y;
        modelInstance.transform.localScale *= f;
        if (!ModelBounds(out b)) return;
        CharacterController cc = GetComponent<CharacterController>();
        float feet = transform.position.y + (cc != null ? (cc.center.y - cc.height * 0.5f) * transform.lossyScale.y : 0f);
        PlayerControl ctl = GetComponent<PlayerControl>();
        if (ctl != null) feet -= ctl.ModelSink;   // the controller floats Skin Width above the floor: put the feet ON the floor
        modelInstance.transform.position += Vector3.up * (feet - b.min.y);
    }

    private bool ModelBounds(out Bounds b)
    {
        if (PlayerControl.TrueModelBounds(modelInstance, out b) && b.size.y > 0.01f) return true;   // real vertices: feet really on the floor
        b = new Bounds(); bool any = false;
        foreach (Renderer r in modelInstance.GetComponentsInChildren<Renderer>(true))
        {
            if (r is ParticleSystemRenderer) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    private bool HasParam(int hash) => anim != null && animParams.Contains(hash);

    // ================================================================
    //  Per frame
    // ================================================================
    private void Update()
    {
        if (!IsSpawned) return;

        if (IsOwner && !IsBot) DevCheats();

        if (IsOwner)
        {
            if (Alive.Value && pc != null && pc.IsGrounded) steps.Tick(transform, true, characterHeight * 0.55f, 0.45f, anim);
            pc.inputLocked = !Alive.Value || !BrawlMatchManager.AllowFighting;
            bool rollingNow = pc.IsRolling && pc.rollDodges;
            if (rollingNow != netRolling.Value) netRolling.Value = rollingNow;
            if (anim != null)
            {
                if (HasParam(SpeedH)) { float v = anim.GetFloat(SpeedH); if (Mathf.Abs(v - netSpeed.Value) > 0.03f) netSpeed.Value = v; }
                if (HasParam(GroundedH)) { bool g = anim.GetBool(GroundedH); if (g != netGrounded.Value) netGrounded.Value = g; }
                if (HasParam(CrouchingH)) { bool c = anim.GetBool(CrouchingH); if (c != netCrouching.Value) netCrouching.Value = c; }
                if (HasParam(CrouchTimeH)) { float t = anim.GetFloat(CrouchTimeH); if (Mathf.Abs(t - netCrouchTime.Value) > 0.02f) netCrouchTime.Value = t; }
            }
        }
        else if (anim != null && Alive.Value)
        {
            steps.Tick(transform, netGrounded.Value, characterHeight * 0.55f, 0.45f, anim);   // other players' footsteps (mine: below)
            if (HasParam(SpeedH)) anim.SetFloat(SpeedH, netSpeed.Value, 0.1f, Time.deltaTime);
            if (HasParam(GroundedH)) anim.SetBool(GroundedH, netGrounded.Value);
            if (HasParam(CrouchingH)) anim.SetBool(CrouchingH, netCrouching.Value);
            if (HasParam(CrouchTimeH)) anim.SetFloat(CrouchTimeH, netCrouchTime.Value);
        }
        if (!IsOwner) ApplyRemoteCrouchCollider();   // others' copies: shrink the capsule too, so nobody stands on an invisible head

        // knocked out: stay in the dying / lying pose (a late Hit or other trigger must not stand it back up)
        if (!Alive.Value && anim != null && !HideHud)
        {
            foreach (AnimatorControllerParameter prm in anim.parameters)
                if (prm.type == AnimatorControllerParameterType.Trigger) anim.ResetTrigger(prm.nameHash);
            // "Any State -> crouch (Crouching = true)" would pull the body out of the KO pose again and again: keep it off
            if (HasParam(CrouchingH) && anim.GetBool(CrouchingH)) anim.SetBool(CrouchingH, false);
            int ko = Animator.StringToHash(koStateName);
            if (anim.HasState(0, ko) && !anim.IsInTransition(0) && anim.GetCurrentAnimatorStateInfo(0).shortNameHash != ko)
                anim.CrossFadeInFixedTime(ko, 0.1f, 0);
        }

        // red flash
        float f = flashTime > 0f ? Mathf.Clamp01(flashT / flashTime) : 0f;
        flashT = Mathf.Max(0f, flashT - Time.deltaTime);
        if (f > 0f || lastFlash > 0f)
        {
            lastFlash = f;
            for (int i = 0; i < rends.Count; i++)
            {
                if (rends[i] == null) continue;
                if (f <= 0f) { rends[i].SetPropertyBlock(null); continue; }   // flash over: back to the real materials
                mpb.Clear();
                Color c = Color.Lerp(baseColors[i], flashColor, f);
                mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                rends[i].SetPropertyBlock(mpb, 0);   // first material only (the body), not the outline
            }
        }
    }

    private void LateUpdate()
    {
        if (IsSpawned && IsOwner && !IsBot && !Alive.Value && !HideHud) Spectate();
        else { if (freeCursorTaken) ReleaseFreeCursor(); if (brainOff) RestoreBrain(); }
        TryFitFeet();
    }

    // ---- soles on the floor in the real idle pose (every copy, owner or not) ----
    private float feetFitTimer = 0.35f;
    private bool feetFitted;

    private void TryFitFeet()
    {
        if (feetFitted || !IsSpawned || modelInstance == null || !Alive.Value || HideHud) return;
        if (feetFitTimer > 0f) { feetFitTimer -= Time.deltaTime; return; }
        if (!netGrounded.Value || netSpeed.Value > 0.05f || netCrouching.Value) return;   // wait for a calm standing pose
        CharacterController body = GetComponent<CharacterController>();
        if (body == null || !body.enabled) return;
        if (pc == null) pc = GetComponent<PlayerControl>();
        float floor = PlayerControl.GroundUnder(transform, transform.position.y + (body.center.y - body.height * 0.5f) * transform.lossyScale.y);
        if (pc == null || pc.feetOnVisibleFloor) floor = PlayerControl.VisibleFloorY(transform.position, floor, transform, out _);   // collider higher than the floor you see
        if (pc != null) floor -= pc.extraModelSink;
        PlayerControl.FitFeetNow(modelInstance.transform, floor);
        feetFitted = true;
    }

    // ================================================================
    //  Animation messages (owner -> everyone else)
    // ================================================================
    private void SendTrigger(string t) { if (IsSpawned) AnimTriggerRpc(new FixedString32Bytes(t)); }
    private void SendCrossFade(int state, float dur, float offset) { if (IsSpawned) AnimCrossFadeRpc(state, dur, offset); }
    private void SendFloat(int hash, float v) { if (IsSpawned) AnimFloatRpc(hash, v); }
    private void SendSnowball(Vector3 start, Vector3 vel) { if (IsSpawned) SnowballRpc(start, vel); }

    [Rpc(SendTo.NotOwner)]
    private void AnimTriggerRpc(FixedString32Bytes trigger)
    {
        if (anim == null || !Alive.Value) return;
        string tn = trigger.ToString();
        if (tn.Contains("Kick")) Sfx.At(Sfx.Or(Sfx.B?.kickWhoosh, Sfx.B?.punchWhoosh), transform.position);
        else if (tn == "KneePunch") Sfx.At(Sfx.Or(Sfx.B?.kneeWhoosh, Sfx.B?.punchWhoosh), transform.position);
        else if (tn == "Punch" || tn == "PunchCombo") Sfx.At(Sfx.B?.punchWhoosh, transform.position);
        else if (tn == "Roll" || tn == "RunRoll") Sfx.At(Sfx.B?.jump, transform.position);
        int h = Animator.StringToHash(trigger.ToString());
        if (HasParam(h)) anim.SetTrigger(h);
    }

    [Rpc(SendTo.NotOwner)]
    private void AnimCrossFadeRpc(int stateHash, float duration, float offset)
    {
        if (anim == null || !Alive.Value) return;
        if (anim.HasState(0, stateHash)) anim.CrossFadeInFixedTime(stateHash, duration, 0, offset);
    }

    [Rpc(SendTo.NotOwner)]
    private void AnimFloatRpc(int hash, float value)
    {
        if (HasParam(hash)) anim.SetFloat(hash, value);
    }

    /// <summary>The others see a snowball fly (it only puffs; the thrower's own snowball does the damage).</summary>
    [Rpc(SendTo.NotOwner)]
    private void SnowballRpc(Vector3 start, Vector3 velocity)
    {
        Sfx.At(Sfx.B?.throwWhoosh, start);
        GameObject ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ball.name = "Snowball (copy)";
        ball.transform.position = start;
        ball.transform.localScale = Vector3.one * (pc != null ? pc.snowballRadius * 2f : 0.24f);
        ball.GetComponent<Renderer>().sharedMaterial = PlayerControl.SnowMaterial();
        Rigidbody rb = ball.AddComponent<Rigidbody>();
        rb.mass = 0.2f;
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.linearVelocity = velocity;
        Collider bc = ball.GetComponent<Collider>();
        foreach (Collider mine in GetComponentsInChildren<Collider>()) Physics.IgnoreCollision(bc, mine);
        Snowball sb = ball.AddComponent<Snowball>();
        sb.owner = gameObject;
        sb.cosmetic = true;
        Destroy(ball, pc != null ? pc.snowballLifetime : 6f);
    }

    // ================================================================
    //  Getting hit
    // ================================================================
    /// <summary>Called on the ATTACKER's computer by PlayerControl.ApplyHit when its punch / snowball touches this player.</summary>
    public void OnCombatHit(CombatHit hit)
    {
        if (!IsSpawned || !Alive.Value || netRolling.Value || hit.attacker == null || hit.attacker == gameObject) return;   // rolling: dodged
        BrawlPlayer attacker = hit.attacker.GetComponent<BrawlPlayer>();
        if (attacker == null || !attacker.IsOwner) return;   // only the attacker's own machine reports a hit
        DamageRpc(hit.damage, hit.direction, hit.force, new FixedString32Bytes(hit.attack ?? ""), attacker.NetworkObjectId, hit.point);
    }

    // ================================================================
    //  Dev cheats (Editor / Development Build only):  F1 = full snowballs   F2 = full health
    // ================================================================
    public static bool DevCheatsAllowed => Application.isEditor || Debug.isDebugBuild;
    private string devMsg; private float devMsgUntil;

    private void DevCheats()
    {
        if (!DevCheatsAllowed || pc == null) return;
#if ENABLE_INPUT_SYSTEM
        var k = UnityEngine.InputSystem.Keyboard.current;
        if (k == null) return;
        if (k.f1Key.wasPressedThisFrame)
        {
            pc.DevFillSnowballs();
            DevMessage("CHEAT: snowballs full (" + pc.Snowballs + ")");
        }
        if (k.f2Key.wasPressedThisFrame)
        {
            if (!Alive.Value) DevMessage("CHEAT: can't heal - knocked out");
            else { DevHealRpc(); DevMessage("CHEAT: health full (" + Mathf.CeilToInt(maxHealth) + ")"); }
        }
#endif
    }

    private void DevMessage(string m) { devMsg = m; devMsgUntil = Time.unscaledTime + 2f; Debug.Log("[BrawlPlayer] " + m); }

    [Rpc(SendTo.Server)]
    private void DevHealRpc()
    {
        if (!DevCheatsAllowed || !Alive.Value) return;
        Health.Value = maxHealth;
    }

    [Rpc(SendTo.Server)]
    private void DamageRpc(float damage, Vector3 direction, float force, FixedString32Bytes attack, ulong attackerObjectId, Vector3 point, RpcParams rpcParams = default)
    {
        if (!Alive.Value || !BrawlMatchManager.AllowFighting || netRolling.Value) return;   // rolling: dodged

        // the attacker must exist, belong to whoever sent this, be alive, and (for punches) be close
        if (!NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(attackerObjectId, out NetworkObject atkObj)) return;
        if (atkObj.OwnerClientId != rpcParams.Receive.SenderClientId) return;
        BrawlPlayer atk = atkObj.GetComponent<BrawlPlayer>();
        if (atk == null || atk == this || !atk.Alive.Value) return;
        bool snowball = attack.ToString() == "Snowball";
        if (!snowball && Vector3.Distance(atk.transform.position, transform.position) > Mathf.Max(3f, characterHeight * 4f)) return;

        float dmg = Mathf.Clamp(damage, 0f, 50f);
        Health.Value = Mathf.Max(0f, Health.Value - dmg);
        HitFxRpc(direction, Mathf.Clamp(force, 0f, 20f), snowball, dmg, point, attack.ToString().Contains("Kick"), attack.ToString().Contains("Knee"));

        if (Health.Value <= 0f)
        {
            Alive.Value = false;
            if (Health.Value <= 0f && MoneyFx.Instance != null) MoneyFx.Instance.HitBlood(point, direction);
            if (BrawlMatchManager.Instance != null) BrawlMatchManager.Instance.ServerOnKnockedOut(this, atk);
        }
    }

    [Rpc(SendTo.Everyone)]
    private void HitFxRpc(Vector3 direction, float force, bool snowball, float damage, Vector3 point, bool kick, bool knee)
    {
        flashT = flashTime;
        if (Alive.Value && Health.Value > 0f) StartCoroutine(ImpactFreeze(snowball ? impactFreeze * 0.5f : impactFreeze));
        // my own player took a hard hit: short camera FOV kick (tension)
        if (IsOwner && pc != null && !snowball) pc.KickFov(kick || damage >= 15f ? 1f : 0.5f);
        // sounds (the snowball's own splat is played by the snowball)
        Vector3 at0 = point != Vector3.zero ? point : transform.position + Vector3.up * characterHeight * 0.7f;
        if (!snowball)
        {
            SfxBank.Sound fist = damage >= 15f ? Sfx.B?.heavyHit : Sfx.B?.punchHit;
            Sfx.At(knee ? Sfx.Or(Sfx.B?.kneeHit, fist) : kick ? Sfx.Or(Sfx.B?.kickHit, fist) : fist, at0);
            HitSparks.Spawn(at0, direction, kick || knee || damage >= 15f);   // impact sparks (everyone sees them)
        }
        if (Alive.Value && Health.Value > 0f && Random.value < (snowball ? 0.35f : 0.6f)) Sfx.At(IsFemale ? Sfx.B?.femaleHurt : Sfx.B?.maleHurt, transform.position);
        if (damage > 0f)
        {
            Color col = snowball ? new Color(0.6f, 0.85f, 1f) : (damage >= 15f ? new Color(1f, 0.55f, 0.1f) : Color.white);
            Vector3 at = point != Vector3.zero ? point : transform.position + Vector3.up * characterHeight * 0.8f;
            TrainingDummy.SpawnDamageNumberAt(at, Mathf.RoundToInt(damage).ToString(), col);
        }
        if (Alive.Value && Health.Value > 0f && anim != null && !string.IsNullOrEmpty(hitTrigger))
        {
            int h = Animator.StringToHash(hitTrigger);
            if (HasParam(h)) anim.SetTrigger(h);
        }
        if (IsOwner)
        {
            pc.AddKnockback(direction * force);
            if (!snowball) pc.CancelAttack();   // a punch / knee interrupts what you were doing
            if (snowball) pc.Stagger(snowballStagger, snowballStaggerMove);
            else pc.Stagger(meleeStagger, meleeStaggerMove);
            if (!IsBot) ScreenShake.Play((snowball ? 0.2f : 0.35f) * PlayerControl.CameraMotion * 1.4f, 0.12f);   // gentler: less dizzy
        }
    }

    // ================================================================
    //  Knocked out + spectating
    // ================================================================
    private float spectateTimer;
    private int spectateIndex;
    private BrawlPlayer spectateTarget;

    private void OnAliveChanged(bool was, bool now)
    {
        if (!now) EnterKnockedOut(false);
        UpdateTag();
    }

    /// <summary>KO: the body lies on the ground and can no longer be hit, lunged at or bumped into - on every computer
    /// (it runs from the synced Alive variable).</summary>
    private void DisableBody()
    {
        CharacterController body = GetComponent<CharacterController>();
        float feetOffset = body != null ? (body.center.y - body.height * 0.5f) * transform.lossyScale.y : 0f;
        foreach (Collider c in GetComponentsInChildren<Collider>(true)) c.enabled = false;
        if (IsOwner)
        {
            // knocked out in the air: drop onto the ground (nothing else moves the body any more)
            Vector3 p = transform.position;
            float best = float.MaxValue, groundY = float.NaN;
            foreach (RaycastHit h in Physics.RaycastAll(p + Vector3.up * 0.3f, Vector3.down, 60f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (h.collider.GetComponentInParent<BrawlPlayer>() != null) continue;
                if (h.distance < best) { best = h.distance; groundY = h.point.y; }
            }
            float skin = body != null ? body.skinWidth * transform.lossyScale.y : 0f;   // same height as when standing, so the model meets the floor
            if (!float.IsNaN(groundY)) { p.y = groundY - feetOffset + skin; transform.position = p; }
        }
        Physics.SyncTransforms();
    }

    /// <summary>The character's voice: from the Character Library (Female 1 / Female 2 ...).</summary>
    private bool IsFemale
    {
        get
        {
            CharacterLibrary lib = CharacterLibrary.Load();
            int i = appliedModel;
            return lib != null && lib.characters != null && i >= 0 && i < lib.characters.Count && lib.characters[i] != null
                   && lib.characters[i].gender == CharacterLibrary.Gender.Female;
        }
    }

    private readonly Sfx.Steps steps = new Sfx.Steps();

    private void EnterKnockedOut(bool instant)
    {
        DisableBody();
        if (!instant)
        {
            Sfx.At(IsFemale ? Sfx.B?.femaleDeath : Sfx.B?.maleDeath, transform.position);
            Sfx.AtLater(Sfx.B?.bodyFall, transform.position, 0.55f);
        }
        if (anim != null)
        {
            foreach (AnimatorControllerParameter prm in anim.parameters)
                if (prm.type == AnimatorControllerParameterType.Trigger) anim.ResetTrigger(prm.nameHash);
            int ko = Animator.StringToHash(koStateName);
            if (HasParam(CrouchingH)) anim.SetBool(CrouchingH, false);   // knocked out while crouching: don't keep crouching
            if (HasParam(CrouchTimeH)) anim.SetFloat(CrouchTimeH, 1f);
            if (anim.HasState(0, ko)) anim.CrossFadeInFixedTime(ko, instant ? 0f : 0.15f, 0);
            if (HasParam(SpeedH)) anim.SetFloat(SpeedH, 0f);
        }
        if (IsOwner)
        {
            pc.inputLocked = true;
            pc.enabled = false;   // stop moving the camera: the spectator camera takes over
            spectateTimer = instant ? 0f : spectateDelay;
            freeCamInit = false; freeCam = false;   // pick the default camera mode again for this KO
            if (!instant && !IsBot) ScreenShake.Play(0.6f * 0.5f, 0.25f);
        }
    }

    // ---- free ghost camera state ----
    private bool freeCam, freeCamInit;
    private float freeYaw, freePitch, freeSpeedScale = 1f;
    private bool freeCursorTaken;
    private Camera camMain;
    private Unity.Cinemachine.CinemachineBrain brain;
    private bool brainOff;
    private CursorLockMode prevLock;
    private bool prevCursorVisible;

    private void EnterFreeCam(Transform vt)
    {
        Vector3 e = vt.rotation.eulerAngles;
        freeYaw = e.y;
        freePitch = e.x > 180f ? e.x - 360f : e.x;   // continue from wherever the camera is looking now
    }

    private void TakeFreeCursor()
    {
        if (!freeCursorTaken) { prevLock = Cursor.lockState; prevCursorVisible = Cursor.visible; freeCursorTaken = true; }
        if (Cursor.lockState != CursorLockMode.Locked) Cursor.lockState = CursorLockMode.Locked;
        if (Cursor.visible) Cursor.visible = false;
    }

    /// <summary>Give the camera back to Cinemachine (it starts from where the ghost camera is, so no jump).</summary>
    private void RestoreBrain()
    {
        if (!brainOff) return;
        brainOff = false;
        if (brain == null) return;
        Unity.Cinemachine.CinemachineCamera v = pc != null ? pc.playerVcam : null;
        if (v != null && camMain != null) v.transform.SetPositionAndRotation(camMain.transform.position, camMain.transform.rotation);
        brain.enabled = true;
    }

    private void ReleaseFreeCursor()
    {
        if (!freeCursorTaken) return;
        freeCursorTaken = false;
        Cursor.lockState = prevLock;
        Cursor.visible = prevCursorVisible;
    }

    private void Spectate()
    {
        if (spectateTimer > 0f) { spectateTimer -= Time.deltaTime; return; }
        if (PauseMenuScript.Paused) { ReleaseFreeCursor(); return; }   // paused: leave the mouse to the menu

        Unity.Cinemachine.CinemachineCamera vcam = pc.playerVcam;
        if (vcam == null) return;
        Transform vt = vcam.transform;
        if (camMain == null) camMain = Camera.main;
        if (brain == null && camMain != null) brain = camMain.GetComponent<Unity.Cinemachine.CinemachineBrain>();
        Transform ct = camMain != null ? camMain.transform : vt;   // the real camera that renders the picture

        // ---- input: click = next player (follow mode), Tab = switch follow <-> free ghost camera ----
        bool next, toggle;
        Vector2 look = Vector2.zero;
        Vector3 move = Vector3.zero;   // x = right, y = up, z = forward
        bool fast = false;
        float scroll = 0f;
#if ENABLE_INPUT_SYSTEM
        var mouse = UnityEngine.InputSystem.Mouse.current;
        var kb = UnityEngine.InputSystem.Keyboard.current;
        next = mouse != null && mouse.leftButton.wasPressedThisFrame;
        toggle = kb != null && kb.tabKey.wasPressedThisFrame;
        if (mouse != null) { look = mouse.delta.ReadValue() * freeLookSensitivity; scroll = mouse.scroll.ReadValue().y; }
        if (kb != null)
        {
            move.x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            move.z = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            move.y = ((kb.spaceKey.isPressed || kb.eKey.isPressed) ? 1f : 0f) - ((kb.leftCtrlKey.isPressed || kb.qKey.isPressed) ? 1f : 0f);
            fast = kb.leftShiftKey.isPressed;
        }
#else
        next = Input.GetMouseButtonDown(0);
        toggle = Input.GetKeyDown(KeyCode.Tab);
        look = new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * (freeLookSensitivity * 25f);
        scroll = Input.mouseScrollDelta.y;
        move.x = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
        move.z = (Input.GetKey(KeyCode.W) ? 1f : 0f) - (Input.GetKey(KeyCode.S) ? 1f : 0f);
        move.y = ((Input.GetKey(KeyCode.Space) || Input.GetKey(KeyCode.E)) ? 1f : 0f) - ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.Q)) ? 1f : 0f);
        fast = Input.GetKey(KeyCode.LeftShift);
#endif
        if (!freeCamInit) { freeCamInit = true; freeCam = startInFreeCam; if (freeCam) EnterFreeCam(ct); }
        if (toggle) { freeCam = !freeCam; if (freeCam) EnterFreeCam(ct); Debug.Log("[BrawlPlayer] spectate camera: " + (freeCam ? "FREE (ghost)" : "FOLLOW") + (brain != null ? "" : "  (no CinemachineBrain found on Camera.main)")); }

        // ---- free ghost camera: fly anywhere, look in every direction, no collision ----
        if (freeCam)
        {
            TakeFreeCursor();
            freeYaw += look.x;
            freePitch = Mathf.Clamp(freePitch - look.y, -89.5f, 89.5f);
            if (Mathf.Abs(scroll) > 0.01f) freeSpeedScale = Mathf.Clamp(freeSpeedScale * Mathf.Pow(1.15f, Mathf.Sign(scroll)), 0.1f, 12f);

            Quaternion rot = Quaternion.Euler(freePitch, freeYaw, 0f);
            Vector3 dir = rot * Vector3.forward * move.z + rot * Vector3.right * move.x + Vector3.up * move.y;
            float speed = freeCamSpeed * freeSpeedScale * (fast ? freeCamFastMultiplier : 1f);
            if (brain != null && brain.enabled) { brain.enabled = false; brainOff = true; }   // Cinemachine would overwrite the camera every frame
            Vector3 pos = ct.position + Vector3.ClampMagnitude(dir, 1f) * speed * Time.unscaledDeltaTime;
            ct.SetPositionAndRotation(pos, rot);
            if (ct != vt) vt.SetPositionAndRotation(pos, rot);
            return;
        }

        // ---- follow mode (as before): click = watch the next player ----
        ReleaseFreeCursor();
        RestoreBrain();
        List<BrawlPlayer> alive = new List<BrawlPlayer>();
        foreach (BrawlPlayer p in All) if (p != null && p != this && p.IsSpawned && p.Alive.Value) alive.Add(p);
        if (alive.Count == 0) spectateTarget = this;
        else
        {
            if (next) spectateIndex++;
            if (spectateTarget == null || spectateTarget == this || !alive.Contains(spectateTarget) || next)
                spectateTarget = alive[((spectateIndex % alive.Count) + alive.Count) % alive.Count];
        }
        if (spectateTarget == null) return;

        Transform t = spectateTarget.transform;
        float h = characterHeight;
        Vector3 focus = t.position + Vector3.up * h * 0.7f;
        Vector3 want = focus - t.forward * (h * 3.5f + 1.5f) + Vector3.up * (h * 1.2f + 0.6f);
        if (spectateTarget == this) want = focus + new Vector3(Mathf.Sin(Time.time * 0.3f), 0.6f, Mathf.Cos(Time.time * 0.3f)) * (h * 3f + 1.5f);
        vt.position = Vector3.Lerp(vt.position, want, 1f - Mathf.Exp(-4f * Time.deltaTime));
        vt.rotation = Quaternion.Slerp(vt.rotation, Quaternion.LookRotation(focus - vt.position), 1f - Mathf.Exp(-8f * Time.deltaTime));
    }

    // ================================================================
    //  Name tag + own HUD
    // ================================================================
    private void MakeTag()
    {
        if (head == null) head = BrawlHeadDisplay.Create(this);
    }

    private void UpdateTag()
    {
        if (head != null) head.Refresh();
    }

    private static GUIStyle hpStyle, bigStyle;
    private void OnGUI()
    {
        if (!IsSpawned || !IsOwner || IsBot || HideHud || PauseMenuScript.Paused) return;   // paused: no HP bar
        if (hpStyle == null)
        {
            hpStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            bigStyle = new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        }
        if (!string.IsNullOrEmpty(devMsg) && Time.unscaledTime < devMsgUntil)
        {
            GUI.color = new Color(1f, 0.85f, 0.3f);
            GUI.Label(new Rect(30, Screen.height - 130, 600, 30), devMsg, hpStyle);
            GUI.color = Color.white;
        }
        float hpFrac = Mathf.Clamp01(Health.Value / Mathf.Max(1f, maxHealth));
        Rect bar = new Rect(30, Screen.height - 60, 300, 22);
        GUI.color = new Color(0, 0, 0, 0.6f); GUI.DrawTexture(new Rect(bar.x - 3, bar.y - 3, bar.width + 6, bar.height + 6), Texture2D.whiteTexture);
        GUI.color = Color.Lerp(new Color(0.9f, 0.2f, 0.2f), new Color(0.3f, 0.9f, 0.4f), hpFrac);
        GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * hpFrac, bar.height), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(new Rect(bar.x, bar.y - 30, 400, 28), DisplayName + "   HP " + Mathf.CeilToInt(Health.Value) + " / " + Mathf.CeilToInt(maxHealth), hpStyle);
        Sprite av = AvatarSprite();
        Rect ar = new Rect(bar.x, bar.y - 112, 76, 76);
        GUI.color = DisplayColor; GUI.DrawTexture(new Rect(ar.x - 4, ar.y - 4, ar.width + 8, ar.height + 8), Texture2D.whiteTexture);
        GUI.color = Color.white;
        if (av != null && av.texture != null)
        {
            Rect tr = av.textureRect; Texture tx = av.texture;
            GUI.DrawTextureWithTexCoords(ar, tx, new Rect(tr.x / tx.width, tr.y / tx.height, tr.width / tx.width, tr.height / tx.height));
        }
        else { GUI.color = DisplayColor * 0.6f; GUI.DrawTexture(ar, Texture2D.whiteTexture); GUI.color = Color.white; }

        if (!Alive.Value && spectateTimer <= 0f)
        {
            string msg = freeCam
                ? "You were knocked out - ghost camera\n(WASD move, mouse look, Space/E up, Ctrl/Q down, Shift fast, wheel speed, Tab: follow)"
                : "You were knocked out - watching " + (spectateTarget != null && spectateTarget != this ? spectateTarget.DisplayName : "-") +
                "\n(click: next player, Tab: free camera)";

            GUIStyle style = new GUIStyle(bigStyle)
            {
                wordWrap = true,
                alignment = TextAnchor.UpperCenter
            };

            float marginX = 40f;
            float width = Screen.width - marginX * 2f;
            float x = marginX;
            float y = Screen.height * 0.72f;
            float height = 64f;

            GUI.color = new Color(0, 0, 0, 0.7f);
            GUI.Label(new Rect(x + 2f, y + 2f, width, height), msg, style);
            GUI.color = new Color(1f, 0.8f, 0.6f);
            GUI.Label(new Rect(x, y, width, height), msg, style);
            GUI.color = Color.white;
        }
    }
}