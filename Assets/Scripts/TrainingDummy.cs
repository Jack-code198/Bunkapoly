using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A straw training dummy to test punches, combos, knee punches and snowballs.
/// Shows HP above its head, pops damage numbers, flashes red, wobbles away from the hit,
/// falls over at 0 HP and stands back up after a few seconds.
/// Make one with the menu Bunkapoly > Create Training Dummy (or put this on any object with a Collider).
/// </summary>
public class TrainingDummy : MonoBehaviour, ICombatHittable
{
    [Header("Health")]
    public float maxHP = 100f;
    [Tooltip("Seconds lying on the ground before it stands up again with full HP.")]
    public float respawnDelay = 3f;

    [Header("Wobble")]
    [Tooltip("The part that tilts when hit (pivot at the feet). Empty = the child named 'Visual', or the first child.")]
    public Transform visual;
    [Tooltip("Degrees of tilt per 1 force.")]
    public float wobblePerForce = 2.5f;
    public float maxWobble = 25f;
    public float springStrength = 90f;
    public float springDamping = 7f;

    [Header("Character model (optional - a real character as a punching bag)")]
    [Tooltip("Animator of a character model used as the dummy. Empty = a plain straw dummy.")]
    public Animator animator;
    [Tooltip("Animator trigger played when hit (Hit Reaction).")]
    public string hitTrigger = "Hit";
    [Tooltip("Animator state played at 0 HP.")]
    public string knockedOutState = "defeated";
    [Tooltip("Animator state to go back to when it stands up again.")]
    public string idleState = "Locomotion";
    [Tooltip("Tip the whole dummy over at 0 HP (straw dummy). Turn OFF for a character that plays its own knocked-out animation.")]
    public bool tiltWhenKnockedOut = true;

    [Header("Feedback")]
    public Color flashColor = new Color(1f, 0.25f, 0.2f);
    public float flashTime = 0.15f;
    public bool showHPLabel = true;
    public float labelHeight = 2.1f;
    public bool showDamageNumbers = true;

    public float HP { get; private set; }
    public bool IsDown { get; private set; }

    private Vector3 tilt, tiltVel;           // tilt as a world-space XZ vector, length = degrees
    private Quaternion visualBaseRot;
    private float flashT, lastFlash, downTimer, fall;   // fall 0..1 while knocked down
    private Vector3 fallDir = Vector3.forward;
    private int comboCount; private float comboTimer;

    private readonly List<Renderer> rends = new List<Renderer>();
    private readonly List<Color> baseColors = new List<Color>();
    private MaterialPropertyBlock mpb;
    private TextMesh label;
    private static Font font;

    private static Font GetFont()
    {
        if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        return font;
    }

    private void Awake()
    {
        HP = maxHP;
        if (visual == null) visual = transform.Find("Visual");
        if (visual == null && transform.childCount > 0) visual = transform.GetChild(0);
        if (visual != null) visualBaseRot = visual.localRotation;

        mpb = new MaterialPropertyBlock();
        foreach (Renderer r in (visual != null ? visual : transform).GetComponentsInChildren<Renderer>())
        {
            if (r is ParticleSystemRenderer) continue;
            Material m = r.sharedMaterial;
            Color c = Color.white;
            if (m != null) c = m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : (m.HasProperty("_Color") ? m.color : Color.white);
            rends.Add(r); baseColors.Add(c);
        }
        if (showHPLabel) label = MakeText("HP", transform, Vector3.up * labelHeight, 48, 0.025f, Color.white);
        UpdateLabel();
    }

    /// <summary>Any dummy was hit (used by the training guide).</summary>
    public static event System.Action<TrainingDummy, CombatHit> AnyHit;
    /// <summary>Any dummy reached 0 HP (used by the training guide).</summary>
    public static event System.Action<TrainingDummy> AnyKnockedOut;

    public void OnCombatHit(CombatHit hit)
    {
        if (IsDown) return;
        float dmg = Mathf.Max(0f, hit.damage);
        HP = Mathf.Max(0f, HP - dmg);

        comboCount = comboTimer > 0f ? comboCount + 1 : 1;
        comboTimer = 1.2f;

        Vector3 d = hit.direction; d.y = 0f;
        if (d.sqrMagnitude < 0.0001f) d = transform.position - (hit.attacker != null ? hit.attacker.transform.position : transform.position - transform.forward);
        d.y = 0f; d = d.sqrMagnitude > 0.0001f ? d.normalized : transform.forward;
        tiltVel += d * Mathf.Min(maxWobble, hit.force * wobblePerForce) * 12f;
        flashT = flashTime;

        if (showDamageNumbers && dmg > 0f)
        {
            string txt = Mathf.RoundToInt(dmg).ToString();
            Color col = hit.attack == "Snowball" ? new Color(0.6f, 0.85f, 1f) : (dmg >= 15f ? new Color(1f, 0.55f, 0.1f) : Color.white);
            SpawnDamageNumber(txt, hit.point != Vector3.zero ? hit.point : transform.position + Vector3.up * 1.4f, col);
        }

        if (HP <= 0f)
        {
            IsDown = true; downTimer = respawnDelay; fallDir = d; tiltVel = Vector3.zero;
            PlayState(knockedOutState, 0.12f);
            AnyKnockedOut?.Invoke(this);
        }
        else if (animator != null && !string.IsNullOrEmpty(hitTrigger) && HasTrigger(hitTrigger))
        {
            animator.ResetTrigger(hitTrigger);
            animator.SetTrigger(hitTrigger);
            if (hit.attack != "Snowball") StartCoroutine(Freeze(0.08f));   // impact freeze
        }
        UpdateLabel();
        AnyHit?.Invoke(this, hit);
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (comboTimer > 0f) { comboTimer -= dt; if (comboTimer <= 0f) { comboCount = 0; UpdateLabel(); } }

        // knocked down: fall, wait, stand back up
        if (IsDown)
        {
            downTimer -= dt;
            fall = downTimer > 0.6f ? Mathf.MoveTowards(fall, 1f, dt * 3f) : Mathf.MoveTowards(fall, 0f, dt * 2f);
            if (downTimer <= 0f && fall <= 0f) { IsDown = false; HP = maxHP; comboCount = 0; UpdateLabel(); PlayState(idleState, 0.3f); }
        }

        // spring wobble
        Vector3 acc = -tilt * springStrength - tiltVel * springDamping;
        tiltVel += acc * dt;
        tilt += tiltVel * dt;
        if (tilt.magnitude > maxWobble) tilt = tilt.normalized * maxWobble;

        if (visual != null)
        {
            Vector3 t = tilt + (tiltWhenKnockedOut ? fallDir * (fall * 85f) : Vector3.zero);
            Quaternion world = Quaternion.identity;
            if (t.sqrMagnitude > 0.0001f) world = Quaternion.AngleAxis(t.magnitude, Vector3.Cross(Vector3.up, t.normalized));
            Quaternion parentRot = visual.parent != null ? visual.parent.rotation : Quaternion.identity;
            visual.localRotation = Quaternion.Inverse(parentRot) * world * parentRot * visualBaseRot;
        }

        // red flash
        float f = flashTime > 0f ? Mathf.Clamp01(flashT / flashTime) : 0f;
        flashT = Mathf.Max(0f, flashT - dt);
        if (f > 0f || lastFlash > 0f)
        {
            lastFlash = f;
            for (int i = 0; i < rends.Count; i++)
            {
                if (rends[i] == null) continue;
                rends[i].GetPropertyBlock(mpb);
                Color c = Color.Lerp(baseColors[i], flashColor, f);
                mpb.SetColor("_BaseColor", c); mpb.SetColor("_Color", c);
                rends[i].SetPropertyBlock(mpb);
            }
        }
    }

    private System.Collections.IEnumerator Freeze(float t)
    {
        if (animator == null) yield break;
        animator.speed = 0.05f;
        yield return new WaitForSecondsRealtime(t);
        if (animator != null) animator.speed = 1f;
    }

    private bool HasTrigger(string n)
    {
        if (animator == null || animator.runtimeAnimatorController == null) return false;
        foreach (AnimatorControllerParameter p in animator.parameters)
            if (p.name == n && p.type == AnimatorControllerParameterType.Trigger) return true;
        return false;
    }

    private void PlayState(string state, float blend)
    {
        if (animator == null || string.IsNullOrEmpty(state)) return;
        int h = Animator.StringToHash(state);
        if (animator.HasState(0, h)) animator.CrossFadeInFixedTime(h, blend, 0);
    }

    private void LateUpdate()
    {
        if (label != null) FaceCamera(label.transform);
    }

    private void UpdateLabel()
    {
        if (label == null) return;
        int bars = Mathf.RoundToInt(10f * HP / Mathf.Max(1f, maxHP));
        string bar = new string('|', bars) + new string('.', 10 - bars);
        label.text = (IsDown ? "K.O.!" : "HP " + Mathf.CeilToInt(HP) + " / " + Mathf.CeilToInt(maxHP)) + "\n[" + bar + "]"
                   + (comboCount >= 2 ? "\n" + comboCount + " HITS" : "");
        label.color = IsDown ? new Color(1f, 0.4f, 0.3f) : Color.Lerp(new Color(1f, 0.35f, 0.3f), new Color(0.5f, 1f, 0.5f), HP / Mathf.Max(1f, maxHP));
    }

    internal static void FaceCamera(Transform t)
    {
        Camera c = Camera.main;
        if (c != null) t.rotation = Quaternion.LookRotation(t.position - c.transform.position, Vector3.up);
    }

    /// <summary>World-space text (used for HP labels, name tags and damage numbers).</summary>
    public static TextMesh MakeText(string txt, Transform parent, Vector3 localPos, int size, float charSize, Color col)
    {
        GameObject g = new GameObject("Text");
        if (parent != null) { g.transform.SetParent(parent, false); g.transform.localPosition = localPos; }
        else g.transform.position = localPos;
        TextMesh tm = g.AddComponent<TextMesh>();
        tm.font = GetFont();
        tm.fontSize = size;
        tm.characterSize = charSize;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = col;
        tm.text = txt;
        if (tm.font != null) g.GetComponent<MeshRenderer>().sharedMaterial = tm.font.material;
        return tm;
    }

    private void SpawnDamageNumber(string txt, Vector3 at, Color col) { SpawnDamageNumberAt(at, txt, col); }

    /// <summary>A damage number that pops up at this point, rises and fades (any script can use it).</summary>
    public static void SpawnDamageNumberAt(Vector3 at, string txt, Color col)
    {
        Vector3 p = at + new Vector3(Random.Range(-0.2f, 0.2f), 0.2f, Random.Range(-0.2f, 0.2f));
        TextMesh tm = MakeText(txt, null, p, 64, 0.03f, col);
        tm.gameObject.name = "DamageNumber";
        tm.gameObject.AddComponent<FloatingNumber>();
    }
}

/// <summary>Rises, faces the camera, fades out.</summary>
public class FloatingNumber : MonoBehaviour
{
    private float t; private TextMesh tm; private Color c0;
    private void Awake() { tm = GetComponent<TextMesh>(); c0 = tm.color; }
    private void LateUpdate()
    {
        t += Time.deltaTime;
        transform.position += Vector3.up * Time.deltaTime * Mathf.Lerp(1.6f, 0.3f, t / 0.8f);
        transform.localScale = Vector3.one * (t < 0.1f ? Mathf.Lerp(1.6f, 1f, t / 0.1f) : 1f);
        TrainingDummy.FaceCamera(transform);
        Color c = c0; c.a = 1f - Mathf.Clamp01((t - 0.5f) / 0.4f);
        tm.color = c;
        if (t > 0.9f) Destroy(gameObject);
    }
}
