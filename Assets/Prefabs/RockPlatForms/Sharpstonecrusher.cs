// ============================================================
//  SharpStoneCrusher.cs  –  Seventh Echo
//
//  A hanging stone that cycles:
//
//     HOLD (open, slide-only gap) -> TELEGRAPH (tremble)
//        -> SLAM (fast) -> IMPACT (shake down/up + dust + cam shake)
//        -> RISE (slow) -> back to HOLD
//
//  The position where you PLACE the stone in the scene is its OPEN
//  position. The script finds the ground below it (Ground layer) and
//  slams down until the stone's bottom touches it.
//
//  GAP DESIGN
//    Open gap = distance from the stone's bottom to the ground when open.
//    Make it taller than your SLIDE pose and shorter than your STANDING
//    height, so a running player is blocked and a sliding player passes.
//    The Scene view shows the gap size as a label (select the stone).
//
//  SETUP
//    1. Root: this script + a NON-trigger collider (BoxCollider2D on the
//       body is ideal; a collider on a child also works).
//    2. Optional child "Visual" with the SpriteRenderer. Drag it into the
//       Visual slot so only the sprite shakes, not the collider.
//    3. Set Ground Layer (auto-fills to "Ground" if left empty).
//    4. The script adds a kinematic Rigidbody2D by itself.
//
//  NOTES
//    • Moves by velocity so physics can carry/push the player.
//    • Damage goes through PlayerHealth.TakeDamage, which checks guard
//      first - a blocking player registers a block, not a crush.
//    • Never touches gravityScale.
// ============================================================
using UnityEngine;

public class SharpStoneCrusher : MonoBehaviour
{
    [Header("Ground")]
    public LayerMask groundLayer;
    [Tooltip("Used only if no ground is found below the stone.")]
    public float fallbackDropDistance = 4f;

    [Header("Timing (seconds)")]
    [Tooltip("Wait before the very first cycle. Stagger several stones with this.")]
    public float startDelay = 0f;
    [Tooltip("Time spent hovering open. Must be long enough to slide through.")]
    public float holdAtTop = 1.2f;
    [Tooltip("Warning tremble just before the slam, so it feels fair.")]
    public float telegraphTime = 0.35f;
    [Tooltip("The strike itself. Short = violent.")]
    public float slamDuration = 0.16f;
    [Tooltip("Time resting on the ground after impact.")]
    public float restOnGround = 0.5f;
    [Tooltip("Slow rise back up.")]
    public float riseDuration = 2.2f;

    [Header("Telegraph")]
    [Tooltip("Max tremble distance just before the slam.")]
    public float trembleAmount = 0.05f;

    [Header("Impact Shake")]
    [Tooltip("Visual shake size on impact (units).")]
    public float shakeDepth = 0.2f;
    [Tooltip("Shake oscillations per second.")]
    public float shakeFrequency = 14f;
    [Tooltip("How long the impact shake lasts.")]
    public float shakeDuration = 0.45f;
    [Tooltip("Small rebound hop of the whole stone after it lands.")]
    public float reboundHeight = 0.08f;

    [Header("Impact Extras (optional)")]
    public GameObject dustPrefab;
    public AudioClip impactSound;
    [Range(0f, 1f)] public float impactVolume = 1f;
    [Tooltip("Passed to CameraShake.Instance.Shake(first, second).\nCheck your CameraShake signature to see which is duration and which is strength.")]
    public float cameraShakeFirst = 0.2f;
    public float cameraShakeSecond = 0.35f;

    [Header("Damage")]
    public bool dealsDamage = true;
    public int crushDamage = 20;

    [Header("Visual (optional)")]
    [Tooltip("Child with the SpriteRenderer. Only this shakes.")]
    public Transform visual;

    // ── Internals ──
    private enum Phase { StartDelay, Hold, Telegraph, Slam, Impact, Rise }

    private Rigidbody2D rb;
    private Collider2D col;
    private Phase phase = Phase.StartDelay;
    private float timer;
    private bool initialised;
    private bool hitThisSlam;

    private Vector2 startPos;
    private float openY;
    private float closedY;
    private Vector3 visualBase;
    private Vector2 shake;

    // ─────────────────────────────────────────────────────────
    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        if (rb == null) rb = gameObject.AddComponent<Rigidbody2D>();

        rb.bodyType       = RigidbodyType2D.Kinematic;
        rb.interpolation  = RigidbodyInterpolation2D.Interpolate;
        rb.freezeRotation = true;

        col = GetComponent<Collider2D>();
        if (col == null) col = GetComponentInChildren<Collider2D>();

        if (groundLayer.value == 0)
        {
            int idx = LayerMask.NameToLayer("Ground");
            if (idx >= 0) groundLayer = 1 << idx;
        }
    }

    private void Start()
    {
        startPos = rb.position;
        openY    = startPos.y;
        closedY  = openY - FindDropDistance();

        if (visual != null) visualBase = visual.localPosition;

        initialised = true;
        timer = 0f;
        phase = startDelay > 0f ? Phase.StartDelay : Phase.Hold;
    }

    // Distance the stone must travel for its bottom to touch the ground.
    private float FindDropDistance()
    {
        if (col == null) return fallbackDropDistance;

        const float skin = 0.02f;
        Bounds b = col.bounds;
        Vector2 origin = new Vector2(b.center.x, b.min.y - skin);

        RaycastHit2D hit = Physics2D.Raycast(origin, Vector2.down, 100f, groundLayer);
        if (hit.collider != null && hit.collider != col)
            return hit.distance + skin;

        Debug.LogWarning($"[SharpStoneCrusher] No ground found below {name}. Using fallback drop {fallbackDropDistance}.");
        return fallbackDropDistance;
    }

    // ─────────────────────────────────────────────────────────
    private void FixedUpdate()
    {
        if (!initialised) return;

        float dt = Time.fixedDeltaTime;
        timer += dt;

        float y = openY;
        shake = Vector2.zero;

        switch (phase)
        {
            case Phase.StartDelay:
                y = openY;
                if (timer >= startDelay) GoTo(Phase.Hold);
                break;

            case Phase.Hold:
                y = openY;
                if (timer >= holdAtTop) GoTo(Phase.Telegraph);
                break;

            case Phase.Telegraph:
            {
                y = openY;
                float k = Mathf.Clamp01(timer / Mathf.Max(0.01f, telegraphTime));
                shake = Random.insideUnitCircle * trembleAmount * k;
                if (timer >= telegraphTime) GoTo(Phase.Slam);
                break;
            }

            case Phase.Slam:
            {
                float t = Mathf.Clamp01(timer / Mathf.Max(0.01f, slamDuration));
                float eased = t * t;                       // accelerates into the ground
                y = Mathf.Lerp(openY, closedY, eased);
                if (t >= 1f)
                {
                    y = closedY;
                    GoTo(Phase.Impact);
                    DoImpact();
                }
                break;
            }

            case Phase.Impact:
            {
                // Rebound: a quick damped hop that never goes below the ground.
                float decay = Mathf.Exp(-6f * timer);
                float hop = reboundHeight * decay * Mathf.Abs(Mathf.Sin(timer * shakeFrequency * 0.5f * Mathf.PI));
                y = closedY + hop;

                // Visual shake: down/up oscillation plus a little sideways rattle.
                if (timer < shakeDuration)
                {
                    float sDecay = 1f - Mathf.Clamp01(timer / Mathf.Max(0.01f, shakeDuration));
                    float osc = Mathf.Sin(timer * shakeFrequency * Mathf.PI * 2f);
                    shake = new Vector2(Random.Range(-1f, 1f) * shakeDepth * 0.3f * sDecay,
                                        osc * shakeDepth * sDecay);
                }

                if (timer >= restOnGround) GoTo(Phase.Rise);
                break;
            }

            case Phase.Rise:
            {
                float t = Mathf.Clamp01(timer / Mathf.Max(0.01f, riseDuration));
                y = Mathf.Lerp(closedY, openY, Mathf.SmoothStep(0f, 1f, t));
                if (t >= 1f) GoTo(Phase.Hold);
                break;
            }
        }

        // With no separate Visual child, shake the body itself instead.
        float x = startPos.x + (visual == null ? shake.x : 0f);
        Vector2 target = new Vector2(x, y);

        // Velocity-driven so anything touching the stone is moved by physics.
        rb.linearVelocity = (target - rb.position) / dt;
    }

    private void Update()
    {
        if (visual != null)
            visual.localPosition = visualBase + (Vector3)shake;
    }

    private void GoTo(Phase next)
    {
        phase = next;
        timer = 0f;
        if (next == Phase.Slam) hitThisSlam = false;
    }

    // ─────────────────────────────────────────────────────────
    private void DoImpact()
    {
        Vector3 bottom = col != null
            ? new Vector3(col.bounds.center.x, col.bounds.min.y, 0f)
            : transform.position;

        if (dustPrefab != null)
        {
            GameObject d = Instantiate(dustPrefab, bottom, Quaternion.identity);
            Destroy(d, 3f);
        }

        if (impactSound != null)
            AudioSource.PlayClipAtPoint(impactSound, bottom, impactVolume);

        if (CameraShake.Instance != null)
            CameraShake.Instance.Shake(cameraShakeFirst, cameraShakeSecond);
    }

    // ─────────────────────────────────────────────────────────
    //  DAMAGE  -  only while the stone is slamming down
    // ─────────────────────────────────────────────────────────
    private void OnCollisionStay2D(Collision2D c) => TryCrush(c);
    private void OnCollisionEnter2D(Collision2D c) => TryCrush(c);

    private void TryCrush(Collision2D c)
    {
        if (!dealsDamage || hitThisSlam) return;
        if (phase != Phase.Slam) return;

        PlayerHealth ph = c.collider.GetComponentInParent<PlayerHealth>();
        if (ph == null) return;

        hitThisSlam = true;
        ph.TakeDamage(crushDamage, Vector2.down, gameObject);
    }

    // ─────────────────────────────────────────────────────────
    //  EDITOR PREVIEW  -  select the stone to see the gap
    // ─────────────────────────────────────────────────────────
#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        Collider2D c = col != null ? col : GetComponentInChildren<Collider2D>();
        if (c == null) return;

        Bounds b = c.bounds;
        float drop = fallbackDropDistance;

        const float skin = 0.02f;
        RaycastHit2D hit = Physics2D.Raycast(
            new Vector2(b.center.x, b.min.y - skin), Vector2.down, 100f, groundLayer);
        if (hit.collider != null && hit.collider != c) drop = hit.distance + skin;

        // Open gap line
        Gizmos.color = new Color(0.4f, 1f, 0.4f, 1f);
        Vector3 top = new Vector3(b.center.x, b.min.y, 0f);
        Vector3 bot = new Vector3(b.center.x, b.min.y - drop, 0f);
        Gizmos.DrawLine(top, bot);
        UnityEditor.Handles.Label((top + bot) * 0.5f + Vector3.right * 0.2f,
                                  $"Open gap: {drop:F2}");

        // Where the stone ends up on the slam
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.8f);
        Gizmos.DrawWireCube(b.center + Vector3.down * drop, b.size);
    }
#endif
}