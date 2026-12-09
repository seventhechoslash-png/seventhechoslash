// ============================================================
//  PlayerCrouchCollider.cs  –  Seventh Echo
//
//  Shrinks the player's CapsuleCollider2D while crouching, crouch-
//  blocking or sliding, and restores it afterwards. The BOTTOM of the
//  capsule stays fixed, so the feet never leave the ground.
//
//  It also refuses to let the player stand up while something solid
//  (e.g. a SharpStone) is overhead, so you can't stand up inside it.
//
//  Reads PlayerState only. PlayerMovement.cs is not modified.
//
//  SETUP
//    1. Add this to the Player ROOT (same object as the CapsuleCollider2D,
//       PlayerState and PlayerMovement).
//    2. Headroom Layers = the layer(s) that count as a ceiling. Leave it
//       empty to auto-use "Ground". Put SharpStone on that layer too, or
//       the stand-up check cannot see it.
//    3. Adjust Crouch Height Ratio to taste (0.5 = half of standing).
//
//  NOTES
//    • Size changes are applied in FixedUpdate, in sync with physics.
//    • Ratio is read at startup - re-enter Play mode after changing it.
//    • If forceCrouchWhenBlocked is on, this writes PlayerState.crouchHeld
//      to keep the crouch pose while something is overhead. Turn it off if
//      it ever fights with PlayerMovement.
//    • Never touches gravityScale.
//    • PlayerMovement asks IsCeilingOverhead() so a slide that would end
//      under a low ceiling keeps going (squeeze-out) instead of leaving
//      the player frozen in crouch.
// ============================================================
using UnityEngine;

[RequireComponent(typeof(CapsuleCollider2D))]
public class PlayerCrouchCollider : MonoBehaviour
{
    [Header("Shrink")]
    [Tooltip("Crouched collider height as a fraction of standing height.\n0.5 = half. Never goes below the capsule width.")]
    [Range(0.3f, 1f)] public float crouchHeightRatio = 0.5f;
    public bool shrinkWhileCrouching = true;
    public bool shrinkWhileSliding   = true;

    [Header("Headroom (no standing up inside a low ceiling)")]
    public bool requireHeadroomToStand = true;
    [Tooltip("Layers that count as a ceiling. Empty = auto 'Ground'.\nSharpStone must be on one of these layers.")]
    public LayerMask headroomLayers;
    [Tooltip("Shrinks the test box slightly so a ceiling that only just touches does not block.")]
    public float headroomSkin = 0.05f;
    [Tooltip("While something is overhead, keep the crouch pose and movement state.\nTurn off if it fights with PlayerMovement.")]
    public bool forceCrouchWhenBlocked = true;

    [Header("Debug")]
    public bool logChanges = false;

    // ── Internals ──
    private CapsuleCollider2D cap;
    private PlayerState state;
    private PlayerInputActions input;

    private Vector2 standingSize;
    private Vector2 standingOffset;
    private Vector2 crouchSize;
    private Vector2 crouchOffset;

    private bool isShrunk;
    private bool forcedLatch;
    private readonly Collider2D[] hitBuf = new Collider2D[8];

    /// <summary>True while the collider is in its crouch/slide size.</summary>
    public bool IsShrunk => isShrunk;

    // ─────────────────────────────────────────────────────────
    private void Awake()
    {
        cap   = GetComponent<CapsuleCollider2D>();
        state = GetComponent<PlayerState>();

        standingSize   = cap.size;
        standingOffset = cap.offset;

        // Keep the BOTTOM edge fixed: bottom = offset.y - size.y / 2.
        float bottom = standingOffset.y - standingSize.y * 0.5f;

        // A vertical capsule needs height >= width or it flips sideways.
        float h = Mathf.Max(standingSize.x, standingSize.y * crouchHeightRatio);
        crouchSize   = new Vector2(standingSize.x, h);
        crouchOffset = new Vector2(standingOffset.x, bottom + h * 0.5f);

        if (headroomLayers.value == 0)
        {
            int idx = LayerMask.NameToLayer("Ground");
            if (idx >= 0) headroomLayers = 1 << idx;
        }

        input = new PlayerInputActions();
    }

    private void OnEnable()  { input.Player.Enable(); }

    private void OnDisable()
    {
        input.Player.Disable();
        if (cap != null) ApplyShrunk(false);
        forcedLatch = false;
    }

    // ─────────────────────────────────────────────────────────
    private void FixedUpdate()
    {
        if (state == null || cap == null) return;

        bool physicalCrouch = input.Player.Crouch.IsPressed();

        // While latched, trust the real key, not the value we wrote ourselves.
        bool latchedBefore = forcedLatch;
        bool crouchKey = latchedBefore ? physicalCrouch : state.crouchHeld;

        bool baseWants =
            (shrinkWhileCrouching && ((crouchKey && state.isGrounded) || state.isCrouchBlocking))
            || (shrinkWhileSliding && state.isSliding);

        // Is the player trying to stand up with something overhead?
        bool blocked = isShrunk && requireHeadroomToStand && !baseWants && !HasHeadroom();

        bool wants = baseWants || blocked;

        if (forceCrouchWhenBlocked)
        {
            if (blocked)
            {
                forcedLatch = true;
                state.crouchHeld = true;           // keep the crouch pose
            }
            else if (latchedBefore)
            {
                forcedLatch = false;
                state.crouchHeld = physicalCrouch; // hand control back
            }
        }

        if (wants != isShrunk)
        {
            ApplyShrunk(wants);
            if (logChanges)
                Debug.Log($"[PlayerCrouchCollider] collider {(wants ? "SHRUNK" : "RESTORED")}" +
                          (blocked ? " (headroom blocked)" : ""));
        }
    }

    private void ApplyShrunk(bool shrunk)
    {
        cap.size   = shrunk ? crouchSize   : standingSize;
        cap.offset = shrunk ? crouchOffset : standingOffset;
        isShrunk   = shrunk;
    }

    // ─────────────────────────────────────────────────────────
    //  Is the space between the crouched top and the standing top free?
    // ─────────────────────────────────────────────────────────
    private bool HasHeadroom() => !IsCeilingOverhead(out _);

    /// <summary>
    /// True if something solid fills the space the player would need to stand up.
    /// 'ceiling' is the collider found (e.g. the SharpStone).
    /// </summary>
    public bool IsCeilingOverhead(out Collider2D ceiling)
    {
        ceiling = null;
        if (cap == null) return false;

        float bottom   = standingOffset.y - standingSize.y * 0.5f;
        float crouchTop = bottom + crouchSize.y;
        float standTop  = bottom + standingSize.y;

        Vector2 a = transform.TransformPoint(new Vector3(standingOffset.x, crouchTop, 0f));
        Vector2 b = transform.TransformPoint(new Vector3(standingOffset.x, standTop,  0f));

        float height = Vector2.Distance(a, b) - headroomSkin * 2f;
        if (height <= 0.01f) return false;

        float width = standingSize.x * Mathf.Abs(transform.lossyScale.x) * 0.9f;
        Vector2 center = (a + b) * 0.5f;

        ContactFilter2D filter = new ContactFilter2D();
        filter.SetLayerMask(headroomLayers);
        filter.useTriggers = false;

        int n = Physics2D.OverlapBox(center, new Vector2(width, height), 0f, filter, hitBuf);
        for (int i = 0; i < n; i++)
        {
            Collider2D hit = hitBuf[i];
            if (hit == null) continue;
            if (hit.transform.IsChildOf(transform)) continue;   // ignore the player itself
            ceiling = hit;
            return true;
        }

        return false;
    }
}