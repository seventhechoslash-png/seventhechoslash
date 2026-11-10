using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Handles: horizontal attack (F), vertical attack (V), block, crouch block.
/// Writes combat state to PlayerState.
///
/// VERTICAL ATTACK = TAP OR HOLD (charge)
///   Press V  -> the animator jumps STRAIGHT to the hold pose and freezes.
///   Release V -> the animation resumes and the slash plays out.
///   A quick tap therefore just plays the slash (from the hold pose onward).
///
///   This replaces the old method, which waited for the animation to pass a
///   narrow time window and froze it there. That window was easy to miss, so
///   the hold only worked sometimes.
///
///   The hold is cancelled (animator speed restored) if the player blocks,
///   is hit/knocked, or the animator leaves the vertical attack state, so the
///   animator can never be left frozen.
/// </summary>
public class PlayerCombat : MonoBehaviour
{
    [Header("Attack")]
    public string attackTrigger = "attack";

    [Header("Vertical Attack (tap = slash, hold = charge)")]
    public string verticalAttackTrigger = "verticalAttack";
    [Tooltip("Exact name of the vertical attack state in the Animator.")]
    public string verticalAttackStateName = "VerticalAttack";
    [Tooltip("Normalized time (0-1) of the pose held while V is held.\n0 = the very first frame. Raise it to hold a later wind-up pose.")]
    [Range(0f, 0.6f)] public float verticalAttackHoldFrameTime = 0.08f;

    // ── Components ──
    private Animator animator;
    private PlayerInputActions input;
    private PlayerState state;

    // ── Internal input flags ──
    private bool attackPressed;
    private bool verticalAttackHeld;
    private bool blockHeld;

    // ── Vertical charge ──
    private bool  verticalCharging;
    private float verticalChargeStartTime;

    /// <summary>
    /// Fired when a vertical charge ends. Args: seconds held (real time), and
    /// whether the player RELEASED V (true) or it was interrupted by a block,
    /// hit or state change (false).
    /// </summary>
    public event System.Action<float, bool> VerticalChargeEnded;

    /// <summary>True while V is held and the pose is frozen.</summary>
    public bool IsChargingVertical => verticalCharging;

    /// <summary>Seconds V has been held (real time). 0 when not charging.</summary>
    public float VerticalChargeTime =>
        verticalCharging ? Time.unscaledTime - verticalChargeStartTime : 0f;

    private void Awake()
    {
        state    = GetComponent<PlayerState>();
        input    = new PlayerInputActions();

        animator = GetComponent<Animator>();
        if (animator == null)
            animator = GetComponentInChildren<Animator>();
    }

    private void OnEnable()
    {
        input.Player.Enable();
        try { input.Player.Attack.performed += OnAttack; } catch { }
        try
        {
            input.Player.Block.performed += OnBlockPerformed;
            input.Player.Block.canceled  += OnBlockCanceled;
        } catch { }
        try
        {
            input.Player.VerticalAttack.performed += OnVerticalAttack;
            input.Player.VerticalAttack.canceled  += OnVerticalAttackCanceled;
        } catch { }
    }

    private void OnDisable()
    {
        try { input.Player.Attack.performed -= OnAttack; } catch { }
        try
        {
            input.Player.Block.performed -= OnBlockPerformed;
            input.Player.Block.canceled  -= OnBlockCanceled;
        } catch { }
        try
        {
            input.Player.VerticalAttack.performed -= OnVerticalAttack;
            input.Player.VerticalAttack.canceled  -= OnVerticalAttackCanceled;
        } catch { }
        input.Player.Disable();

        // Never leave the animator frozen (e.g. if the player dies mid-charge).
        EndVerticalCharge();
        if (animator != null) animator.speed = 1f;
    }

    private void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            attackPressed               = false;
            verticalAttackHeld          = false;
            blockHeld                   = false;
            state.isBlocking            = false;
            state.isCrouchBlocking      = false;
            state.isHorizontalAttacking = false;
            EndVerticalCharge();
            if (animator != null) animator.speed = 1f;
        }
    }

    // Evaluated every frame for instant response, not in FixedUpdate.
    private void Update()
    {
        UpdateBlockState();
        UpdateVerticalCharge();
    }

    private void FixedUpdate()
    {
        if (animator != null)
        {
            AnimatorStateInfo st = animator.GetCurrentAnimatorStateInfo(0);

            state.isVerticalAttacking   = st.IsName(verticalAttackStateName);

            // isHorizontalAttacking is ONLY true for F / horizontal swing states.
            state.isHorizontalAttacking = st.IsName("Attack") || st.IsName("SitAttack");

            state.isAttacking = state.isHorizontalAttacking || state.isVerticalAttacking;
        }

        UpdateBlockState();
        HandleAttack();

        attackPressed = false;
    }

    private void UpdateBlockState()
    {
        state.isBlocking       = blockHeld && state.isGrounded && !state.crouchHeld;
        state.isCrouchBlocking = blockHeld && state.crouchHeld && state.isGrounded;

        // Block overrides all attack states
        if (state.isBlocking || state.isCrouchBlocking)
        {
            state.isAttacking           = false;
            state.isHorizontalAttacking = false;
            state.isVerticalAttacking   = false;
        }
    }

    // ═════════════════════════════════════════════════════════
    //  VERTICAL CHARGE
    // ═════════════════════════════════════════════════════════

    private void BeginVerticalCharge()
    {
        animator.ResetTrigger(attackTrigger);
        animator.ResetTrigger(verticalAttackTrigger);

        // Jump straight to the hold pose, apply it this frame, then freeze.
        animator.speed = 1f;
        animator.Play(verticalAttackStateName, 0, verticalAttackHoldFrameTime);
        animator.Update(0f);
        animator.speed = 0f;

        verticalCharging              = true;
        verticalChargeStartTime       = Time.unscaledTime;
        state.isVerticalAttackHolding = true;
        state.isVerticalAttacking     = true;
        state.isAttacking             = true;
    }

    private void EndVerticalCharge(bool released = false)
    {
        if (!verticalCharging) return;

        float held = Time.unscaledTime - verticalChargeStartTime;

        verticalCharging              = false;
        state.isVerticalAttackHolding = false;
        if (animator != null) animator.speed = 1f;

        // Tell listeners (e.g. ChargedSlashFX) how long it was held and whether
        // it ended by a genuine release (true) or an interruption (false).
        VerticalChargeEnded?.Invoke(held, released);
    }

    // Safety net: release the freeze if anything interrupts the pose.
    private void UpdateVerticalCharge()
    {
        if (!verticalCharging) return;

        bool lostPose = animator == null ||
                        !animator.GetCurrentAnimatorStateInfo(0).IsName(verticalAttackStateName);

        bool interrupted = lostPose || state.isKnocked ||
                           state.isBlocking || state.isCrouchBlocking;

        if (!verticalAttackHeld || interrupted)
            EndVerticalCharge(!verticalAttackHeld && !interrupted);
    }

    private void HandleAttack()
    {
        if (animator == null) return;
        if (state.isBlocking || state.isCrouchBlocking) return;

        // Pose is being held on purpose - leave the animator alone.
        if (verticalCharging) return;

        // Never leave the animator frozen when no charge is active.
        if (animator.speed == 0f) animator.speed = 1f;

        if (state.isAttacking) return;
        if (!attackPressed) return;

        animator.ResetTrigger(attackTrigger);
        animator.SetTrigger(attackTrigger);
    }

    // ── Input Callbacks ───────────────────────────────────────────────────
    private void OnAttack(InputAction.CallbackContext ctx)
    {
        attackPressed = true;
        if (animator != null && !state.isAttacking && !state.isBlocking && !state.isCrouchBlocking)
        {
            animator.ResetTrigger(attackTrigger);
            animator.SetTrigger(attackTrigger);
        }
    }

    private void OnBlockPerformed(InputAction.CallbackContext ctx)
    {
        blockHeld = true;

        // Blocking cancels a held charge immediately.
        EndVerticalCharge();

        if (state.isDashing)
            state.isDashing = false;

        if (state.isAttacking && animator != null)
        {
            animator.ResetTrigger(attackTrigger);
            animator.ResetTrigger(verticalAttackTrigger);
        }

        UpdateBlockState();
    }

    private void OnBlockCanceled(InputAction.CallbackContext ctx)
    {
        blockHeld                   = false;
        state.isBlocking            = false;
        state.isCrouchBlocking      = false;
        state.isHorizontalAttacking = false;
    }

    private void OnVerticalAttack(InputAction.CallbackContext ctx)
    {
        verticalAttackHeld = true;

        if (animator == null) return;
        if (state.isBlocking || state.isCrouchBlocking) return;
        if (state.isAttacking || verticalCharging) return;

        BeginVerticalCharge();
    }

    private void OnVerticalAttackCanceled(InputAction.CallbackContext ctx)
    {
        verticalAttackHeld = false;
        EndVerticalCharge(true);   // resume the animation = the slash fires on release
    }
}