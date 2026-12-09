// ============================================================
//  DespairAI.cs  –  Seventh Echo
//
//  Robed staff enemy. Patrols platforms, chases the player on
//  sight, melee attacks in range, reacts to parries.
//
//  BLOCK SYSTEM:
//  - Regular hits roll a 90 % chance to block.
//  - Parry counter routes through TakeParryCounter() and is
//    NEVER subject to the block roll — it always lands.
//  - Hits that land DURING the block animation are fully absorbed.
//
//  ANCHORING (anti-push)  — NEW:
//  - Heavy body mass, so the player cannot shove Despair around.
//  - Horizontal position is FROZEN whenever Despair is not
//    deliberately walking or being knocked back, so running, dashing
//    or sliding into it moves nothing.
//  - Upward speed is clamped while grounded, so a sliding player
//    cannot pop Despair into the air.
//
//  SETUP:
//    1. Add to Despair ROOT GameObject.
//    2. Rigidbody2D (Gravity Scale 1, Freeze Rotation Z).
//    3. CapsuleCollider2D sized to the body.
//    4. Graphics child: SpriteRenderer + Animator.
//    5. EnemyDeathEffect on the root.
//    6. Player GameObject tagged "Player".
// ============================================================
using UnityEngine;
using System.Collections;

public class DespairAI : MonoBehaviour
{
    // ── References ──
    private Rigidbody2D       rb;
    private CapsuleCollider2D col;
    private Transform         graphics;
    private SpriteRenderer    sr;
    private Animator          anim;
    private EnemyHitFlash     hitFlash;     // silver hit-marker flash (auto-added)
    private AudioSource       staffAudio;   // staff swing / hit sounds (clips come from DespairStaffAudio)
    private Transform         player;
    private Collider2D        playerCol;

    [Header("Movement")]
    public float walkSpeed      = 2.5f;
    public float patrolDistance = 6f;

    [Header("Edge & Wall Detection")]
    public float edgeRayOffsetX = 0.4f;
    public float edgeRayLength  = 1.2f;
    public float wallRayLength  = 0.4f;
    public LayerMask groundLayer;

    [Header("Detection & Chase")]
    [Tooltip("Horizontal distance at which Despair first spots the player.")]
    public float detectionRange = 9f;
    [Tooltip("Vertical tolerance for spotting. Absolute - above or below.")]
    public float maxVerticalDetection = 3f;
    [Tooltip("Once aggroed it chases until the player is FARTHER than this.")]
    public float loseAggroRange = 18f;
    [Tooltip("Seconds it keeps hunting after the player leaves loseAggroRange.")]
    public float aggroMemoryDuration = 5f;
    [Tooltip("Chase speed. Usually a little faster than walkSpeed.")]
    public float chaseSpeed = 3.2f;
    [Tooltip("Stop at ledges and walls while chasing instead of walking off.")]
    public bool stopAtLedges = true;
    [Tooltip("Stand still between swings when the player is in range.")]
    public bool holdGroundWhenInRange = true;

    [Header("Attack")]
    public float attackRange    = 2.5f;
    public float attackCooldown = 1.2f;
    public float attackDamage   = 10f;
    [Tooltip("Vertical reach, ABSOLUTE.")]
    public float maxVerticalAttackDistance = 2.0f;
    public float attackAnimDuration = 0.8f;
    [Range(0f, 1f)] public float damageTimingFraction = 0.5f;
    public bool useAnimationEventForDamage = false;

    [Header("Health")]
    public float maxHealth    = 60f;
    [Tooltip("Damage per katana hit. Equal to maxHealth = one-hit kill.")]
    public float katanaDamage = 60f;

    [Header("Knockback")]
    public float knockbackForce    = 4f;
    public float knockbackDuration = 0.15f;

    [Header("Parry Knockback (parry only)")]
    public float parryKnockbackForce = 8f;
    [Tooltip("MUST match the DespairKnockback clip length.")]
    public float parryKnockbackDuration = 0.47f;
    public bool  playParryKnockbackAnim = true;

    [Header("Guard / Block")]
    [Range(0f, 1f)]
    [Tooltip("0 = never blocks, 1 = blocks every hit. 0.9 = 90%.")]
    public float blockChance = 0.90f;
    [Tooltip("How long the block animation plays. Match to your Block clip length.")]
    public float blockAnimDuration = 0.5f;
    [Tooltip("Minimum gap between blocks. Keep very short so fast attacks can still be blocked.")]
    public float blockCooldown = 0.1f;

    [Header("Body / Anchoring (anti-push)")]
    [Tooltip("Rigidbody mass. High = the player cannot shove Despair.\nOverrides the Rigidbody2D mass at startup.")]
    public float bodyMass = 100f;
    [Tooltip("Freeze horizontal position whenever Despair is not walking or in knockback.")]
    public bool anchorWhenStill = true;
    [Tooltip("While grounded, cap upward speed so a sliding player cannot lift Despair.")]
    public bool clampLaunch = true;
    [Tooltip("Upward speed above this, while grounded and not in knockback, is cancelled.")]
    public float maxUpwardSpeedOnGround = 0.5f;
    [Tooltip("How far below the feet counts as 'grounded' for the launch clamp.")]
    public float groundProbeDistance = 0.15f;

    [Header("Debug")]
    public bool logAggro = false;
    public bool showRangeDebug = true;
    public bool logRangeToConsole = true;
    public float logInterval = 0.5f;

    // ── Animator hashes ──
    private static readonly int AnimWalk      = Animator.StringToHash("walk");
    private static readonly int AnimAttack    = Animator.StringToHash("attack");
    private static readonly int AnimKnockback = Animator.StringToHash("knockback");
    private static readonly int AnimBlock     = Animator.StringToHash("isBlocking");

    // ── State ──
    private float currentHealth;
    private float attackCooldownRemaining;
    private float knockbackRemaining;
    private float attackAnimRemaining;
    private bool  isDead;
    private bool  isAttacking;
    private bool  damageDealtThisSwing;
    private bool  isAggro;
    private float aggroMemoryRemaining;
    private int   facingDir = 1;
    private Vector3 spawnPos;
    private float baseColOffsetX;
    private float logTimer;

    // ── Block state ──
    private bool  isBlocking;
    private float blockAnimRemaining;
    private float blockCooldownRemaining;

    // ── Anchor state ──
    private bool wantsX;   // true on frames where Despair is deliberately walking

    // ═════════════════════════════════════════════════════════
    //  ONE MEASUREMENT ORIGIN
    // ═════════════════════════════════════════════════════════
    private float OriginX() => col != null ? col.bounds.center.x : transform.position.x;
    private float OriginY() => col != null ? col.bounds.center.y : transform.position.y;
    private float FeetY()   => col != null ? col.bounds.min.y    : transform.position.y;

    // ─────────────────────────────────────────────────────────
    private void Awake()
    {
        staffAudio = gameObject.AddComponent<AudioSource>();
        staffAudio.playOnAwake = false;

        rb  = GetComponent<Rigidbody2D>();
        col = GetComponent<CapsuleCollider2D>();

        if (rb != null)
        {
            rb.useAutoMass = false;
            rb.mass        = bodyMass;
        }

        Transform g = transform.Find("Graphics");
        if (g != null)
        {
            graphics = g;
            sr       = g.GetComponent<SpriteRenderer>();
            anim     = g.GetComponent<Animator>();
        }
        else Debug.LogError("[DespairAI] No 'Graphics' child found.");

        hitFlash = GetComponent<EnemyHitFlash>();
        if (hitFlash == null) hitFlash = gameObject.AddComponent<EnemyHitFlash>();

        GameObject p = GameObject.FindGameObjectWithTag("Player");
        if (p != null)
        {
            player    = p.transform;
            playerCol = p.GetComponent<Collider2D>();
            if (playerCol == null) playerCol = p.GetComponentInChildren<Collider2D>();
        }
        else Debug.LogWarning("[DespairAI] No GameObject tagged 'Player'.");

        currentHealth = maxHealth;
        spawnPos      = transform.position;
        if (col != null) baseColOffsetX = col.offset.x;

        if (groundLayer.value == 0)
        {
            int idx = LayerMask.NameToLayer("Ground");
            if (idx >= 0) groundLayer = 1 << idx;
        }
    }

    private void Update()
    {
        if (isDead) return;

        wantsX = false;   // set true below only on frames Despair deliberately walks

        // ── Cooldown tickers – always run regardless of state ──
        attackCooldownRemaining = Mathf.Max(0f, attackCooldownRemaining - Time.deltaTime);
        blockCooldownRemaining  = Mathf.Max(0f, blockCooldownRemaining  - Time.deltaTime);

        // ── Knockback stun ──
        if (knockbackRemaining > 0f)
        {
            knockbackRemaining -= Time.deltaTime;
            return;
        }

        // ── Block animation – hold still until clip finishes ──
        if (isBlocking)
        {
            blockAnimRemaining -= Time.deltaTime;
            if (blockAnimRemaining <= 0f)
            {
                isBlocking = false;
                if (anim != null) anim.SetBool(AnimBlock, false);
            }
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            return;
        }

        // ── Attack animation ──
        if (isAttacking)
        {
            attackAnimRemaining -= Time.deltaTime;
            if (attackAnimRemaining <= 0f) isAttacking = false;
            return;
        }

        UpdateAggro();
        LogRange();

        if (isAggro && player != null)
        {
            if (InAttackRange())
            {
                if (attackCooldownRemaining <= 0f)
                {
                    StartAttack();
                    return;
                }
                if (holdGroundWhenInRange)
                {
                    HoldPosition();
                    return;
                }
            }
            Chase();
            return;
        }

        Patrol();
    }

    // ─────────────────────────────────────────────────────────
    //  ANCHOR  –  applied after Update so the flag is final
    // ─────────────────────────────────────────────────────────
    private void LateUpdate()
    {
        if (isDead || rb == null || !anchorWhenStill) return;

        bool free = wantsX || knockbackRemaining > 0f;
        SetAnchored(!free);

        // Standing still means standing still: kill any leftover drift.
        if (!free && Mathf.Abs(rb.linearVelocity.x) > 0.001f)
            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
    }

    private void SetAnchored(bool anchored)
    {
        if (!anchorWhenStill || rb == null) return;

        rb.constraints = anchored
            ? RigidbodyConstraints2D.FreezeRotation | RigidbodyConstraints2D.FreezePositionX
            : RigidbodyConstraints2D.FreezeRotation;
    }

    private void FixedUpdate()
    {
        if (isDead || !clampLaunch || rb == null || col == null) return;
        if (knockbackRemaining > 0f) return;
        if (rb.linearVelocity.y <= maxUpwardSpeedOnGround) return;

        // Only cancel upward speed while standing on the ground.
        Bounds b = col.bounds;
        Vector2 origin = new Vector2(b.center.x, b.min.y + 0.05f);
        if (Physics2D.Raycast(origin, Vector2.down, 0.05f + groundProbeDistance, groundLayer))
            rb.linearVelocity = new Vector2(rb.linearVelocity.x, 0f);
    }

    // ─────────────────────────────────────────────────────────
    //  DISTANCE TO PLAYER
    // ─────────────────────────────────────────────────────────
    private float PlayerX() => playerCol != null ? playerCol.bounds.center.x : player.position.x;
    private float PlayerY() => playerCol != null ? playerCol.bounds.center.y : player.position.y;
    private float DistX()   => Mathf.Abs(PlayerX() - OriginX());
    private float DistY()   => Mathf.Abs(PlayerY() - OriginY());

    // ─────────────────────────────────────────────────────────
    //  AGGRO
    // ─────────────────────────────────────────────────────────
    private void UpdateAggro()
    {
        if (player == null) { isAggro = false; return; }

        float dx = DistX();
        float dy = DistY();

        if (!isAggro)
        {
            if (dx <= detectionRange && dy <= maxVerticalDetection)
            {
                isAggro = true;
                aggroMemoryRemaining = aggroMemoryDuration;
                if (logAggro) Debug.Log($"[Despair] spotted player at {dx:F1}m - chasing");
            }
            return;
        }

        if (dx <= loseAggroRange)
        {
            aggroMemoryRemaining = aggroMemoryDuration;
        }
        else
        {
            aggroMemoryRemaining -= Time.deltaTime;
            if (aggroMemoryRemaining <= 0f)
            {
                isAggro = false;
                if (logAggro) Debug.Log($"[Despair] lost player at {dx:F1}m - back to patrol");
            }
        }
    }

    public void AlertToPlayer()
    {
        isAggro = true;
        aggroMemoryRemaining = aggroMemoryDuration;
    }

    // ─────────────────────────────────────────────────────────
    //  CHASE / HOLD / PATROL
    // ─────────────────────────────────────────────────────────
    private void Chase()
    {
        int dir = PlayerX() > OriginX() ? 1 : -1;
        facingDir = dir;
        Flip(facingDir);

        if (stopAtLedges && (!GroundAhead(dir) || WallAhead(dir)))
        {
            HoldPosition();
            return;
        }

        wantsX = true;
        SetAnchored(false);   // free X now so this frame's velocity takes effect
        rb.linearVelocity = new Vector2(dir * chaseSpeed, rb.linearVelocity.y);
        if (anim != null) anim.SetBool(AnimWalk, true);
    }

    private void HoldPosition()
    {
        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        if (player != null) Flip(PlayerX() > OriginX() ? 1 : -1);
        if (anim != null) anim.SetBool(AnimWalk, false);
    }

    private void Patrol()
    {
        if (OriginX() > spawnPos.x + patrolDistance) facingDir = -1;
        if (OriginX() < spawnPos.x - patrolDistance) facingDir =  1;
        if (!GroundAhead(facingDir)) facingDir = -facingDir;
        if (WallAhead(facingDir))    facingDir = -facingDir;

        wantsX = true;
        SetAnchored(false);
        rb.linearVelocity = new Vector2(facingDir * walkSpeed, rb.linearVelocity.y);
        Flip(facingDir);
        if (anim != null) anim.SetBool(AnimWalk, true);
    }

    // ─────────────────────────────────────────────────────────
    //  GROUND / WALL PROBES
    // ─────────────────────────────────────────────────────────
    private bool GroundAhead(int dir)
    {
        Vector2 origin = new Vector2(OriginX() + dir * edgeRayOffsetX, FeetY());
        return Physics2D.Raycast(origin, Vector2.down, edgeRayLength, groundLayer);
    }

    private bool WallAhead(int dir)
    {
        return Physics2D.Raycast(
            new Vector2(OriginX(), FeetY() + 0.5f),
            new Vector2(dir, 0f), wallRayLength, groundLayer);
    }

    // ─────────────────────────────────────────────────────────
    //  ATTACK
    // ─────────────────────────────────────────────────────────
    private bool InAttackRange()
    {
        if (player == null) return false;
        return DistX() <= attackRange && DistY() <= maxVerticalAttackDistance;
    }

    private void StartAttack()
    {
        isAttacking             = true;
        attackAnimRemaining     = attackAnimDuration;
        attackCooldownRemaining = attackCooldown;

        rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
        Flip(PlayerX() > OriginX() ? 1 : -1);

        if (anim != null)
        {
            anim.SetBool(AnimWalk, false);
            anim.SetTrigger(AnimAttack);
        }

        DespairStaffAudio.PlaySwing(staffAudio);

        damageDealtThisSwing = false;
        if (!useAnimationEventForDamage)
            StartCoroutine(DelayedDamage(attackAnimDuration * damageTimingFraction));
    }

    private IEnumerator DelayedDamage(float delay)
    {
        yield return new WaitForSeconds(delay);
        DealMeleeDamage();
    }

    public void DealMeleeDamage()
    {
        if (player == null || isDead) return;
        if (damageDealtThisSwing) return;
        damageDealtThisSwing = true;

        // The swing was cancelled (Despair blocked / was parried) - it must not land.
        if (!isAttacking) return;

        if (DistX() > attackRange * 1.15f) return;
        if (DistY() > maxVerticalAttackDistance) return;

        PlayerHealth ph = player.GetComponent<PlayerHealth>();
        if (ph != null)
        {
            // Staff connects (the player is not guarding) -> wooden hit sound.
            PlayerGuard pg = player.GetComponent<PlayerGuard>();
            if (pg == null || !pg.IsGuarding)
                DespairStaffAudio.PlayHit(staffAudio);

            Vector2 hitDir = (player.position - transform.position).normalized;
            ph.TakeDamage((int)attackDamage, hitDir, gameObject);
        }
    }

    // ─────────────────────────────────────────────────────────
    //  TAKE DAMAGE
    // ─────────────────────────────────────────────────────────

    // Called by KatanaHitbox for regular swings.
    public void TakeDamage(EnemyDeathEffect.CutType cutType)
    {
        TakeDamage(katanaDamage, player != null ? player.position : transform.position);
    }

    // Core damage handler. Includes the 90% block roll.
    // NOTE: TakeParryCounter() never calls this — parry ALWAYS lands.
    public void TakeDamage(float amount, Vector3 sourcePosition)
    {
        if (isDead) return;

        // Any hit landing while the block animation plays is fully absorbed.
        if (isBlocking)
        {
            DespairStaffAudio.PlayBlock(staffAudio);   // staff clang on every absorbed hit
            return;
        }

        AlertToPlayer();

        // ── BLOCK ROLL ────────────────────────────────────────
        // Conditions: block cooldown expired + the dice roll.
        // (knockback and isAttacking are deliberately NOT checked.)
        if (blockCooldownRemaining <= 0f &&
            Random.value < blockChance)
        {
            isBlocking             = true;
            blockAnimRemaining     = blockAnimDuration;
            blockCooldownRemaining = blockCooldown;

            // Cancel own attack and face the attacker
            isAttacking         = false;
            attackAnimRemaining = 0f;
            DespairStaffAudio.PlayBlock(staffAudio);   // replaces any swing sound with the block clang

            rb.linearVelocity = new Vector2(0f, rb.linearVelocity.y);
            int faceDir = transform.position.x > sourcePosition.x ? -1 : 1;
            Flip(faceDir);

            if (anim != null)
            {
                anim.SetBool(AnimWalk, false);
                anim.ResetTrigger(AnimAttack);
                anim.SetBool(AnimBlock, true);
            }

            return; // ← zero damage taken
        }
        // ─────────────────────────────────────────────────────

        currentHealth -= amount;

        // Knockback needs X free.
        SetAnchored(false);
        float kbDir = transform.position.x > sourcePosition.x ? 1f : -1f;
        rb.linearVelocity  = new Vector2(kbDir * knockbackForce, rb.linearVelocity.y);
        knockbackRemaining = knockbackDuration;

        if (currentHealth <= 0f) { Die(); return; }

        if (hitFlash != null) hitFlash.Flash();   // only real damage flashes — blocked hits don't
    }

    // Called for PARRY counters only. Skips the block roll — always lands.
    public void TakeParryCounter(float amount, Vector3 sourcePosition)
    {
        if (isDead) return;
        AlertToPlayer();

        isAttacking         = false;
        attackAnimRemaining = 0f;
        DespairStaffAudio.Stop(staffAudio);

        // Cancel any active block — parry breaks guard
        if (isBlocking)
        {
            isBlocking = false;
            if (anim != null) anim.SetBool(AnimBlock, false);
        }

        currentHealth -= amount;

        SetAnchored(false);
        float kbDir = transform.position.x > sourcePosition.x ? 1f : -1f;
        rb.linearVelocity  = new Vector2(kbDir * parryKnockbackForce, rb.linearVelocity.y);
        knockbackRemaining = parryKnockbackDuration;

        Flip(kbDir > 0f ? -1 : 1);

        if (anim != null)
        {
            anim.SetBool(AnimWalk, false);
            anim.ResetTrigger(AnimAttack);
            if (playParryKnockbackAnim) anim.SetTrigger(AnimKnockback);
        }

        if (currentHealth <= 0f) { Die(); return; }

        if (hitFlash != null) hitFlash.Flash();
    }

    // ─────────────────────────────────────────────────────────
    //  DEATH
    // ─────────────────────────────────────────────────────────
    private void Die()
    {
        if (isDead) return;
        isDead = true;
        DespairStaffAudio.Stop(staffAudio);

        rb.linearVelocity = Vector2.zero;
        rb.constraints    = RigidbodyConstraints2D.FreezeRotation;
        rb.bodyType       = RigidbodyType2D.Kinematic;
        if (col != null) col.enabled = false;

        var dropper = GetComponent<EnemyDropper>();
        if (dropper != null) dropper.OnEnemyDeath();

        EnemyDeathEffect deathFx = GetComponent<EnemyDeathEffect>();
        if (deathFx != null) deathFx.PlayDeath(0);
        else Destroy(gameObject, 0.5f);
    }

    // ─────────────────────────────────────────────────────────
    //  HELPERS
    // ─────────────────────────────────────────────────────────
    private void Flip(int dir)
    {
        if (graphics == null) return;
        if (sr != null) sr.flipX = false;
        Vector3 s = graphics.localScale;
        s.x = Mathf.Abs(s.x) * dir;
        graphics.localScale = s;

        if (col != null)
        {
            Vector2 o = col.offset;
            o.x = baseColOffsetX * dir;
            col.offset = o;
        }
    }

    // ─────────────────────────────────────────────────────────
    //  DEBUG READOUT
    // ─────────────────────────────────────────────────────────
    private void LogRange()
    {
        if (!logRangeToConsole || player == null || isDead) return;
        logTimer -= Time.deltaTime;
        if (logTimer > 0f) return;
        logTimer = Mathf.Max(0.1f, logInterval);

        float dx = DistX();
        float dy = DistY();
        Debug.Log(
            $"[Despair] dx={dx:F2}/{attackRange:F2} {(dx <= attackRange ? "OK" : "FAR")}  " +
            $"dy={dy:F2}/{maxVerticalAttackDistance:F2} {(dy <= maxVerticalAttackDistance ? "OK" : "FAR")}  " +
            $"| aggro={isAggro} inRange={InAttackRange()} cd={attackCooldownRemaining:F2} " +
            $"attacking={isAttacking} blocking={isBlocking} blockCD={blockCooldownRemaining:F2} kb={knockbackRemaining:F2}  " +
            $"| me=({OriginX():F2},{OriginY():F2}) plr=({PlayerX():F2},{PlayerY():F2}) " +
            $"{(playerCol != null ? "collider" : "PIVOT-FALLBACK")}  " +
            $"| ground={GroundAhead(facingDir)} wall={WallAhead(facingDir)}");
    }

    private void OnGUI()
    {
        if (!showRangeDebug || player == null || isDead) return;

        float dx = DistX();
        float dy = DistY();
        bool okX = dx <= attackRange;
        bool okY = dy <= maxVerticalAttackDistance;

        var style = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
        style.normal.textColor = isBlocking ? Color.cyan : (okX && okY) ? Color.green : Color.yellow;

        GUI.Label(new Rect(12f, 12f, 700f, 110f),
            $"dx {dx:F2} / {attackRange:F2} {(okX ? "OK" : "FAR")}\n" +
            $"dy {dy:F2} / {maxVerticalAttackDistance:F2} {(okY ? "OK" : "FAR")}\n" +
            $"aggro={isAggro}  cd={attackCooldownRemaining:F2}\n" +
            $"BLOCKING={isBlocking}  blockCD={blockCooldownRemaining:F2}\n" +
            $"me.y {OriginY():F2}  player.y {PlayerY():F2}  " +
            $"{(playerCol != null ? "collider" : "PIVOT-FALLBACK")}", style);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        float ox = Application.isPlaying || col != null
            ? (col != null ? col.bounds.center.x : transform.position.x)
            : transform.position.x;
        float oy = col != null ? col.bounds.center.y : transform.position.y;
        Vector3 o = new Vector3(ox, oy, 0f);

        Gizmos.color = Color.red;
        Gizmos.DrawWireCube(o, new Vector3(attackRange * 2f, maxVerticalAttackDistance * 2f, 0f));

        Gizmos.color = new Color(1f, 0.92f, 0.2f, 1f);
        Gizmos.DrawWireCube(o, new Vector3(detectionRange * 2f, maxVerticalDetection * 2f, 0f));

        Gizmos.color = new Color(1f, 0.45f, 0f, 1f);
        Gizmos.DrawWireCube(o, new Vector3(loseAggroRange * 2f, maxVerticalDetection * 2f, 0f));

        Gizmos.color = Color.yellow;
        Vector3 sp = Application.isPlaying ? spawnPos : transform.position;
        Gizmos.DrawLine(new Vector3(sp.x - patrolDistance, oy, 0f),
                        new Vector3(sp.x + patrolDistance, oy, 0f));

        int dir = Application.isPlaying ? facingDir : 1;
        float fy = col != null ? col.bounds.min.y : transform.position.y;

        Gizmos.color = Color.cyan;
        Gizmos.DrawRay(new Vector2(ox + dir * edgeRayOffsetX, fy), Vector2.down * edgeRayLength);

        Gizmos.color = Color.blue;
        Gizmos.DrawRay(new Vector2(ox, fy + 0.5f), new Vector2(dir, 0f) * wallRayLength);
    }
#endif
}