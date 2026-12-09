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
///
/// STORED CHARGE  (full charge + G)
///   Holding V until FULLY charged, then pressing G, cancels the strike but
///   STORES the charge: the body electricity keeps running (ChargedSlashFX,
///   ChargeBodyLightning, PlayerAttackAudio read HasStoredCharge / IsChargeActive).
///   The next V press fires the vertical slash + the parry-style lightning
///   strike (delivered as VerticalChargeEnded(fullHeldTime, released: true),
///   so every listener treats it exactly like a fully charged release).
///   Pressing V while still holding G drops the guard and fires.
///   A partial charge + G cancels as before (nothing stored).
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

    [Header("Stored Charge (full charge + G, release with V)")]
    [Tooltip("Full charge + G stores the charge instead of losing it. Next V press fires the strike.")]
    public bool allowStoredCharge = true;
    [Tooltip("Taking a hit (knockback) drains the stored charge.")]
    public bool loseStoredChargeWhenHit = false;
    [Tooltip("Seconds a stored charge lasts. 0 = until V is pressed.")]
    public float storedChargeMaxSeconds = 0f;

    // ── Components ──
    private Animator animator;
    private PlayerInputActions input;
    private PlayerState state;
    private ChargedSlashFX chargeFX;   // read for chargeSeconds (what counts as "full")

    // ── Internal input flags ──
    private bool attackPressed;
    private bool verticalAttackHeld;
    private bool blockHeld;

    // ── Vertical charge ──
    private bool  verticalCharging;
    private float verticalChargeStartTime;

    // ── Stored charge ──
    private bool  chargeStored;
    private float storedHeldSeconds;   // how long V was held when it was stored (>= full)
    private float storedAtTime;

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

    /// <summary>True while a full charge is stored (after G), waiting for V.</summary>
    public bool HasStoredCharge => chargeStored;

    /// <summary>Charging OR stored: the body electricity should be running.</summary>
    public bool IsChargeActive => verticalCharging || chargeStored;

    /// <summary>Fired the moment a full charge is stored by pressing G.</summary>
    public event System.Action VerticalChargeStored;

    private void Awake()
    {
        state    = GetComponent<PlayerState>();
        input    = new PlayerInputActions();
        chargeFX = GetComponent<ChargedSlashFX>();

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
        CancelStoredCharge();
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
        UpdateStoredCharge();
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

    // ═════════════════════════════════════════════════════════
    //  STORED CHARGE
    // ═════════════════════════════════════════════════════════

    private bool IsChargeFull()
    {
        float full = chargeFX != null ? chargeFX.chargeSeconds : 4f;
        return verticalCharging && VerticalChargeTime >= full;
    }

    // Full charge + G: stop the charge pose WITHOUT firing, keep the energy.
    private void StoreCharge()
    {
        storedHeldSeconds = Time.unscaledTime - verticalChargeStartTime;
        storedAtTime      = Time.unscaledTime;

        // Leave the charge pose exactly like the normal G-cancel does,
        // but do NOT raise VerticalChargeEnded (no strike, keep the hum).
        verticalCharging              = false;
        state.isVerticalAttackHolding = false;
        if (animator != null) animator.speed = 1f;

        chargeStored = true;
        VerticalChargeStored?.Invoke();
    }

    // Next V press: play the slash and release the stored strike.
    private void FireStoredCharge()
    {
        chargeStored = false;

        // V while still guarding: the strike breaks out of the guard.
        if (blockHeld)
        {
            blockHeld              = false;
            state.isBlocking       = false;
            state.isCrouchBlocking = false;
        }

        if (animator != null)
        {
            animator.ResetTrigger(attackTrigger);
            animator.ResetTrigger(verticalAttackTrigger);
            animator.speed = 1f;
            animator.Play(verticalAttackStateName, 0, verticalAttackHoldFrameTime);   // slash plays out (hitbox events fire)
            animator.Update(0f);   // apply now so state checks see the slash this frame
        }

        state.isVerticalAttacking = true;
        state.isAttacking         = true;

        // Same signal as a fully charged release -> ChargedSlashFX fires the
        // parry-style strike + damage, PlayerAttackAudio plays "Vertical Attack Charged".
        VerticalChargeEnded?.Invoke(storedHeldSeconds, true);
    }

    // Drain the stored charge without striking.
    private void CancelStoredCharge()
    {
        if (!chargeStored) return;
        chargeStored = false;
        VerticalChargeEnded?.Invoke(storedHeldSeconds, false);
    }

    private void UpdateStoredCharge()
    {
        if (!chargeStored) return;

        if (loseStoredChargeWhenHit && state.isKnocked) { CancelStoredCharge(); return; }

        if (storedChargeMaxSeconds > 0f && Time.unscaledTime - storedAtTime >= storedChargeMaxSeconds)
            CancelStoredCharge();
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

        // Full charge + G = store it (strike cancelled, electricity stays).
        // Anything less = cancel the charge as before.
        if (allowStoredCharge && IsChargeFull()) StoreCharge();
        else EndVerticalCharge();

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

        // A stored charge fires on the next V press (even while guarding).
        if (chargeStored)
        {
            if (state.isAttacking && !state.isBlocking && !state.isCrouchBlocking) return;   // mid-swing: wait
            FireStoredCharge();
            return;
        }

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