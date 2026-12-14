using UnityEngine;

/// <summary>
/// PlayerFallDeath.cs  –  Seventh Echo
///
/// Put this on the PLAYER ROOT. Nothing to place in the level.
///
/// Rule: if the player falls more than (Normal Jump Height × Fall Multiplier)
/// without touching the ground, it's a fall death -> camera freezes ->
/// THE ECHO FADES screen (same as KillZone).
///
/// The fall is measured from the HIGHEST point of the air time (the apex), so
/// jumping first and then falling, or just walking off a ledge, both count.
/// Landing anywhere resets it.
///
/// NORMAL JUMP HEIGHT
///   "Auto Measure Jump" ON (default): every real jump is measured
///   (take-off -> apex) and the tallest one is kept. The Console prints it
///   so you can see the real number, e.g.  [FallDeath] Jump height 4.12
///   You can type that number into "Normal Jump Height" and switch auto off.
/// </summary>
[DisallowMultipleComponent]
public class PlayerFallDeath : MonoBehaviour
{
    [Header("Fall Rule")]
    [Tooltip("Height of one normal jump (units). Starting value - auto measure updates it.")]
    public float normalJumpHeight = 4f;
    [Tooltip("Die after falling this many jump-heights. 3 = three times a normal jump.")]
    public float fallMultiplier = 3f;

    [Header("Jump Measuring")]
    [Tooltip("Measure real jumps and keep the tallest as Normal Jump Height.")]
    public bool autoMeasureJump = true;
    [Tooltip("Rises smaller than this are ignored (stepping off a ledge, tiny hops).")]
    public float minRiseToCount = 1f;
    [Tooltip("Print each measured jump height to the Console.")]
    public bool logJumpHeight = true;

    [Header("Debug")]
    [Tooltip("Print the fall distance when a fall death happens.")]
    public bool logFallDeath = true;

    // ── Runtime ──
    private PlayerHealth health;
    private PlayerState  state;
    private Collider2D   body;

    private bool  wasGrounded = true;
    private float takeoffY;
    private float apexY;

    public float MaxFallDistance => normalJumpHeight * fallMultiplier;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        state  = GetComponent<PlayerState>();
        body   = GetComponent<Collider2D>();

        if (health == null) Debug.LogError("[FallDeath] No PlayerHealth on this object - put PlayerFallDeath on the Player root.", this);
        if (state  == null) Debug.LogError("[FallDeath] No PlayerState on this object - put PlayerFallDeath on the Player root.", this);
    }

    void Start()
    {
        // Runs after a checkpoint respawn has moved the player.
        float y = FeetY();
        takeoffY = apexY = y;
    }

    void LateUpdate()
    {
        if (health == null || state == null) return;
        if (health.CurrentHealth <= 0) return;

        float y = FeetY();
        bool grounded = state.isGrounded;

        if (grounded)
        {
            // Just landed -> measure the jump we just did.
            if (!wasGrounded && autoMeasureJump)
            {
                float rise = apexY - takeoffY;
                if (rise >= minRiseToCount && rise > normalJumpHeight)
                {
                    normalJumpHeight = rise;
                    if (logJumpHeight)
                        Debug.Log($"[FallDeath] Jump height {rise:F2}  ->  death after falling {MaxFallDistance:F2}");
                }
            }

            // On the ground: everything resets here.
            takeoffY = apexY = y;
        }
        else
        {
            // In the air: track the highest point, then measure the drop from it.
            if (y > apexY) apexY = y;

            float fallen = apexY - y;
            if (fallen > MaxFallDistance)
            {
                if (logFallDeath)
                    Debug.Log($"[FallDeath] Fell {fallen:F2} (limit {MaxFallDistance:F2}) - dead.");
                health.KillByFall();
            }
        }

        wasGrounded = grounded;
    }

    private float FeetY()
    {
        if (body != null && body.enabled) return body.bounds.min.y;
        return transform.position.y;
    }
}