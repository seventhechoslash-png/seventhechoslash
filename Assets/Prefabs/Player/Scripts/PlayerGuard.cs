using UnityEngine;

/// <summary>
/// Attach to Player root. Reads IsBlocking / IsCrouchBlocking from PlayerMovement.
///
/// Owns three things:
///   1. Parry detection — a block landing in the first few frames of raising
///      guard counts as a parry.
///   2. Block registration — the single entry point that plays VFX and starts
///      the pushback, so every damage path behaves identically.
///   3. Parry counter-damage — a parried attacker takes the hit instead.
///
/// RIPOSTE SYSTEM:
///   Vertical (V): fires ONLY after a perfect parry within riposteWindow.
///   Horizontal (F): fires after ANY block (parry or regular) within
///                   horizontalCounterWindow. Less strict — rewarding
///                   the player for blocking at all, not just perfect timing.
/// </summary>
public class PlayerGuard : MonoBehaviour
{
    [Header("References")]
    public LaserBlockEffect blockEffect;

    [Header("Guard Impact Point")]
    [Tooltip("Where block/parry sparks appear.")]
    public Transform guardPoint;
    public bool  overrideEnemyHitPoint    = true;
    public float guardPointForwardOffset  = 0.6f;
    public float guardPointHeightOffset   = 0.2f;

    [Header("Parry Window")]
    [Range(0.02f, 1.5f)]
    public float parryWindow = 0.45f;

    [Header("Parry Counter-Attack")]
    public bool  parryDamagesAttacker = true;
    public float parryCounterDamage   = 25f;
    public EnemyDeathEffect.CutType parryCutType = EnemyDeathEffect.CutType.Horizontal;

    [Header("Riposte — Vertical (parry + V only)")]
    [Tooltip("Seconds after a PERFECT PARRY during which pressing V fires the vertical arc.")]
    [Range(0.1f, 2f)]
    public float riposteWindow = 0.7f;
    public bool  riposteStrikesParriedEnemy = true;
    public float riposteFallbackDistance    = 2f;
    public float riposteBonusDamage         = 0f;

    [Header("Counter — Horizontal (any block + F)")]
    [Tooltip("Seconds after ANY block (parry or regular) during which pressing F fires the horizontal arc.")]
    [Range(0.1f, 2f)]
    public float horizontalCounterWindow = 0.5f;

    [Header("Riposte Aura (EWGF-style)")]
    public bool  auraOnPlayer       = true;
    public float playerAuraDuration = 0.20f;
    public float chargeLeadTime     = 0.07f;
    public bool  auraOnEnemy        = true;
    public float enemyAuraDuration  = 0.8f;
    public float enemyAuraDelay     = 0.06f;

    [Header("Slash Arc — VERTICAL (V attack)")]
    public bool useSlashArc    = true;
    public bool useStraightBolt = false;

    [Header("Slash Arc — HORIZONTAL (F attack)")]
    [Tooltip("Second ElectricSlashArc tuned for a side sweep. " +
             "Add a second ElectricSlashArc to Player root and drag it here. " +
             "Suggested: Start 160 / End -20, Pivot Y ~1.2.")]
    public ElectricHorizontalArc slashArcHorizontal;
    public bool useHorizontalSlashArc = true;

    [Header("Enemy Shock Reaction")]
    public bool  enemyShockFlash         = true;
    [ColorUsage(true, true)]
    public Color enemyShockColor         = new Color(2.2f, 2.6f, 3.4f, 1f);
    public float enemyShockFlashDuration = 0.10f;
    [Range(1, 8)]
    public int   enemyShockPulses        = 4;

    [Header("Scene Lighting")]
    public bool  flashSceneLight    = true;
    public float lightFlashDuration = 0.35f;

    public ElectricAura.AuraMode enemyAuraMode  = ElectricAura.AuraMode.ThroughBody;
    public int                   enemyBoltCount = 7;

    [Header("Guard Pushback")]
    public bool slideOnBlock = true;

    [Header("Debug")]
    public bool logGuardEvents    = true;
    public bool showOnScreenDebug = true;

    // ── Components ──
    private PlayerMovement     playerMovement;
    private PlayerHealth       playerHealth;
    private Animator           animator;
    private PlayerState        playerState;
    private RiposteLightning   lightning;
    private ElectricAura       playerAura;
    private ElectricFlashLight flashLight;
    private ElectricSlashArc   slashArc;
    private Collider2D         ownCollider;
    private Transform          graphics;

    // ── Guard state ──
    private float guardRaisedTime = -999f;
    private bool  wasGuarding;

    // ── Riposte / counter state ──
    private float      lastParryTime          = -999f;
    private float      lastBlockTime          = -999f; // any block, parry or regular
    private GameObject lastParriedAttacker;
    private GameObject lastBlockedAttacker;
    private bool       wasVerticalAttacking;
    private bool       wasHorizontalAttacking;

    // ── Debug ──
    private string lastResult     = "-";
    private float  lastResultTime = -999f;
    private float  lastHeldFor;

    // ─────────────────────────────────────────────────────────
    public bool IsGuarding => playerMovement != null &&
        (playerMovement.IsBlocking || playerMovement.IsCrouchBlocking);

    public bool IsParryWindowOpen =>
        IsGuarding && (Time.unscaledTime - guardRaisedTime) <= parryWindow;

    /// <summary>Opens after a PERFECT PARRY. Required for V riposte.</summary>
    public bool IsRiposteWindowOpen =>
        (Time.unscaledTime - lastParryTime) <= riposteWindow;

    /// <summary>Opens after ANY block. Required for F horizontal counter.</summary>
    public bool IsHorizontalCounterWindowOpen =>
        (Time.unscaledTime - lastBlockTime) <= horizontalCounterWindow;

    // ─────────────────────────────────────────────────────────
    void Awake()
    {
        playerMovement = GetComponent<PlayerMovement>();
        playerHealth   = GetComponent<PlayerHealth>();

        animator = GetComponent<Animator>();
        if (animator == null)
            animator = GetComponentInChildren<Animator>();

        if (blockEffect == null)
            blockEffect = GetComponentInChildren<LaserBlockEffect>();

        ownCollider = GetComponent<Collider2D>();
        if (ownCollider == null) ownCollider = GetComponentInChildren<Collider2D>();

        if (guardPoint == null)
        {
            Transform found = transform.Find("Graphics/KatanaTip") ?? transform.Find("KatanaTip");
            if (found != null) guardPoint = found;
        }

        playerState = GetComponent<PlayerState>();
        lightning   = GetComponent<RiposteLightning>();
        playerAura  = GetComponent<ElectricAura>();
        flashLight  = GetComponent<ElectricFlashLight>();

        // Auto-find first ElectricSlashArc (vertical).
        // Horizontal must be dragged into Inspector or auto-assigned as second.
        ElectricSlashArc[] arcs = GetComponents<ElectricSlashArc>();
        // Horizontal arc is a different component type — must be assigned in Inspector
        if (arcs.Length > 0) slashArc = arcs[0];


        Transform g = transform.Find("Graphics");
        if (g != null) graphics = g;
        else
        {
            SpriteRenderer srr = GetComponentInChildren<SpriteRenderer>();
            graphics = srr != null ? srr.transform : transform;
        }

        if (lightning == null)
            Debug.LogWarning("[PlayerGuard] No RiposteLightning on the player.");
    }

    // ─────────────────────────────────────────────────────────
    void Update()
    {
        bool guarding = IsGuarding;

        if (guarding && !wasGuarding)
        {
            guardRaisedTime = Time.unscaledTime;
            if (logGuardEvents) Debug.Log("[Guard] raised — parry window open");
        }

        wasGuarding = guarding;
        CheckRiposte();
    }

    // ─────────────────────────────────────────────────────────
    //  RIPOSTE / COUNTER CHECK
    // ─────────────────────────────────────────────────────────
    private void CheckRiposte()
    {
        if (playerState == null) return;

        // ── Vertical (V): perfect parry + V only ──
        bool vertical = playerState.isVerticalAttacking;
        if (vertical && !wasVerticalAttacking && IsRiposteWindowOpen)
            FireVerticalRiposte();
        wasVerticalAttacking = vertical;

        // ── Horizontal (F): any block + F ──
        bool horizontal = playerState.isHorizontalAttacking;
        if (horizontal && !wasHorizontalAttacking && IsHorizontalCounterWindowOpen)
            FireHorizontalCounter();
        wasHorizontalAttacking = horizontal;
    }

    // ─────────────────────────────────────────────────────────
    //  FIRE — VERTICAL RIPOSTE (parry + V)
    // ─────────────────────────────────────────────────────────
    private void FireVerticalRiposte()
    {
        lastParryTime = -999f;   // consume the parry window

        Vector3 target;
        if (riposteStrikesParriedEnemy && lastParriedAttacker != null)
            target = lastParriedAttacker.transform.position;
        else
        {
            float facing = graphics != null ? Mathf.Sign(graphics.localScale.x) : 1f;
            target = transform.position + Vector3.right * facing * riposteFallbackDistance;
        }

        StartCoroutine(VerticalRiposteSequence(target, lastParriedAttacker));

        if (riposteBonusDamage > 0f && lastParriedAttacker != null)
            ApplyParryCounterDamage(lastParriedAttacker, riposteBonusDamage);

        if (logGuardEvents)
            Debug.Log($"<color=cyan>[Guard] RIPOSTE vertical</color> → {target}");
    }

    // ─────────────────────────────────────────────────────────
    //  FIRE — HORIZONTAL COUNTER (any block + F)
    // ─────────────────────────────────────────────────────────
    private void FireHorizontalCounter()
    {
        lastBlockTime = -999f;   // consume the block counter window

        Vector3 target;
        if (lastBlockedAttacker != null)
            target = lastBlockedAttacker.transform.position;
        else
        {
            float facing = graphics != null ? Mathf.Sign(graphics.localScale.x) : 1f;
            target = transform.position + Vector3.right * facing * riposteFallbackDistance;
        }

        StartCoroutine(HorizontalCounterSequence(target, lastBlockedAttacker));

        if (logGuardEvents)
            Debug.Log($"<color=yellow>[Guard] COUNTER horizontal</color> → {target}");
    }

    // ─────────────────────────────────────────────────────────
    //  SEQUENCE — VERTICAL
    // ─────────────────────────────────────────────────────────
    private System.Collections.IEnumerator VerticalRiposteSequence(Vector3 target, GameObject attacker)
    {
        // Beat 1: charge on player
        if (auraOnPlayer && playerAura != null)
            playerAura.Play(transform, playerAuraDuration);

        if (chargeLeadTime > 0f)
            yield return new WaitForSecondsRealtime(chargeLeadTime);

        // Beat 2: vertical arc + bolt
        if (useSlashArc && slashArc != null)
            slashArc.Slash();

        if (useStraightBolt && lightning != null)
            lightning.Strike(target);

        if (flashSceneLight && flashLight != null)
            flashLight.Flash(target, lightFlashDuration);

        if (enemyAuraDelay > 0f)
            yield return new WaitForSecondsRealtime(enemyAuraDelay);

        // Beat 3: enemy conducts
        if (enemyShockFlash && attacker != null)
            StartCoroutine(ShockFlash(attacker));

        if (auraOnEnemy && attacker != null)
            yield return EnemyAura(attacker.transform);
    }

    // ─────────────────────────────────────────────────────────
    //  SEQUENCE — HORIZONTAL
    // ─────────────────────────────────────────────────────────
    private System.Collections.IEnumerator HorizontalCounterSequence(Vector3 target, GameObject attacker)
    {
        // Beat 1: charge on player
        if (auraOnPlayer && playerAura != null)
            playerAura.Play(transform, playerAuraDuration);

        if (chargeLeadTime > 0f)
            yield return new WaitForSecondsRealtime(chargeLeadTime);

        // Beat 2: horizontal arc sweeps side to side
        if (useHorizontalSlashArc && slashArcHorizontal != null)
            slashArcHorizontal.Slash();

        if (flashSceneLight && flashLight != null)
            flashLight.Flash(target, lightFlashDuration);

        if (enemyAuraDelay > 0f)
            yield return new WaitForSecondsRealtime(enemyAuraDelay);

        // Beat 3: enemy conducts
        if (enemyShockFlash && attacker != null)
            StartCoroutine(ShockFlash(attacker));

        if (auraOnEnemy && attacker != null)
            yield return EnemyAura(attacker.transform);
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  ENTRY POINTS
    // ═══════════════════════════════════════════════════════════════════════
    public bool TryBlockDamage(Vector2 hitPoint)
        => TryBlockDamage(hitPoint, null);

    public bool TryBlockDamage(Vector2 hitPoint, GameObject attacker)
    {
        if (!IsGuarding) return false;
        RegisterBlock(hitPoint, attacker);
        return true;
    }

    public void RegisterBlock(Vector2 hitPoint, GameObject attacker = null)
    {
        bool isParry = IsParryWindowOpen;

        Vector3 fxPoint = overrideEnemyHitPoint
            ? ResolveGuardPoint(attacker)
            : (Vector3)hitPoint;

        if (blockEffect != null)
        {
            if (isParry) blockEffect.PlayParryEffect(fxPoint);
            else         blockEffect.PlayBlockEffect(fxPoint);
        }

        if (slideOnBlock && playerHealth != null)
            playerHealth.BeginGuardSlide(isParry);

        // ── Open the horizontal counter window on EVERY block ──
        lastBlockTime       = Time.unscaledTime;
        lastBlockedAttacker = attacker;

        if (isParry)
        {
            guardRaisedTime     = -999f;
            lastParryTime       = Time.unscaledTime;
            lastParriedAttacker = attacker;

            if (parryDamagesAttacker && attacker != null)
                ApplyParryCounter(attacker);
        }

        float heldFor  = Time.unscaledTime - guardRaisedTime;
        lastHeldFor    = heldFor;
        lastResult     = isParry ? "PARRY" : "BLOCK";
        lastResultTime = Time.unscaledTime;

        if (logGuardEvents)
        {
            string who = attacker != null ? attacker.name : "unknown";
            if (isParry)
                Debug.Log($"<color=cyan>[Guard] PARRY</color> vs {who} — guard up {heldFor:F3}s");
            else
            {
                float missedBy = heldFor - parryWindow;
                Debug.Log($"[Guard] BLOCK vs {who} — missed parry by {missedBy:F3}s. " +
                          $"Press F for horizontal counter ({horizontalCounterWindow:F1}s window).");
            }
        }
    }

    // ─────────────────────────────────────────────────────────
    //  DEBUG GUI
    // ─────────────────────────────────────────────────────────
    void OnGUI()
    {
        if (!showOnScreenDebug) return;

        GUIStyle style = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };

        bool open = IsParryWindowOpen;
        style.normal.textColor = open ? Color.cyan : (IsGuarding ? Color.yellow : Color.gray);

        string status = !IsGuarding ? "guard down"
                      : open ? $"PARRY WINDOW  ({parryWindow - (Time.unscaledTime - guardRaisedTime):F2}s)"
                             : "guarding";

        GUI.Label(new Rect(12, 12, 700, 25), $"Guard: {status}", style);

        if (Time.unscaledTime - lastResultTime < 2f)
        {
            style.normal.textColor = lastResult == "PARRY" ? Color.cyan : Color.white;
            GUI.Label(new Rect(12, 36, 700, 25),
                      $"Last: {lastResult}  ({lastHeldFor:F3}s / window {parryWindow:F2}s)", style);
        }

        // Vertical riposte window
        if (IsRiposteWindowOpen)
        {
            style.normal.textColor = Color.cyan;
            float r = riposteWindow - (Time.unscaledTime - lastParryTime);
            GUI.Label(new Rect(12, 60, 700, 25), $"RIPOSTE open — press V  ({r:F2}s)", style);
        }

        // Horizontal counter window
        if (IsHorizontalCounterWindowOpen)
        {
            style.normal.textColor = Color.yellow;
            float r = horizontalCounterWindow - (Time.unscaledTime - lastBlockTime);
            GUI.Label(new Rect(12, 84, 700, 25), $"COUNTER open — press F  ({r:F2}s)", style);
        }
    }

    // ─────────────────────────────────────────────────────────
    private Vector3 ResolveGuardPoint(GameObject attacker)
    {
        Vector3 basePos;

        if (guardPoint != null)
            basePos = guardPoint.position;
        else if (ownCollider != null)
            basePos = ownCollider.bounds.center + Vector3.up * guardPointHeightOffset;
        else
            basePos = transform.position + Vector3.up * 1.5f;

        if (attacker != null && guardPointForwardOffset != 0f)
        {
            Vector3 dir = attacker.transform.position - basePos;
            dir.z = 0f;
            if (dir.sqrMagnitude > 0.0001f)
                basePos += dir.normalized * guardPointForwardOffset;
        }
        else if (guardPointForwardOffset != 0f)
        {
            float facing = graphics != null ? Mathf.Sign(graphics.localScale.x) : 1f;
            basePos += Vector3.right * facing * guardPointForwardOffset;
        }

        basePos.z = 0f;
        return basePos;
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  PARRY COUNTER-DAMAGE
    // ═══════════════════════════════════════════════════════════════════════
    private void ApplyParryCounter(GameObject attacker)
        => ApplyParryCounterDamage(attacker, parryCounterDamage);

    private void ApplyParryCounterDamage(GameObject attacker, float damage)
    {
        DespairAI despair = attacker.GetComponent<DespairAI>()
                         ?? attacker.GetComponentInParent<DespairAI>();
        if (despair != null)
        {
            despair.TakeParryCounter(damage, transform.position);
            if (logGuardEvents) Debug.Log($"[Parry] {damage} dmg -> DespairAI");
            return;
        }

        StalkerHealth stalker = attacker.GetComponent<StalkerHealth>()
                             ?? attacker.GetComponentInParent<StalkerHealth>();
        if (stalker != null)
        {
            stalker.TakeDamage(damage, parryCutType);
            if (logGuardEvents) Debug.Log($"[Parry] {damage} dmg -> Stalker");
            return;
        }

        ProwlerAI prowler = attacker.GetComponent<ProwlerAI>()
                         ?? attacker.GetComponentInParent<ProwlerAI>();
        if (prowler != null)
        {
            prowler.TakeDamage(damage, parryCutType, transform.position);
            if (logGuardEvents) Debug.Log($"[Parry] {damage} dmg -> Prowler");
            return;
        }

        if (logGuardEvents)
            Debug.Log($"[Parry] no known damage API on {attacker.name}");
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  SHOCK VFX
    // ═══════════════════════════════════════════════════════════════════════
    private System.Collections.IEnumerator ShockFlash(GameObject enemy)
    {
        SpriteRenderer sr = enemy.GetComponent<SpriteRenderer>();
        if (sr == null) sr = enemy.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) yield break;

        Color original = sr.color;
        float half = enemyShockFlashDuration * 0.5f;

        for (int i = 0; i < enemyShockPulses; i++)
        {
            if (sr == null) yield break;
            sr.color = enemyShockColor;
            yield return new WaitForSecondsRealtime(half);
            if (sr == null) yield break;
            sr.color = original;
            yield return new WaitForSecondsRealtime(half);
        }

        if (sr != null) sr.color = original;
    }

    private System.Collections.IEnumerator EnemyAura(Transform enemy)
    {
        if (enemy == null) yield break;

        ElectricAura aura = enemy.GetComponent<ElectricAura>();
        if (aura == null)
        {
            aura = enemy.gameObject.AddComponent<ElectricAura>();
            aura.CopyTuningFrom(playerAura);
            aura.showFocusBurst = false;
        }

        aura.CopyTuningFrom(playerAura);
        aura.mode           = enemyAuraMode;
        aura.boltCount      = enemyBoltCount;
        aura.showFocusBurst = false;

        aura.Play(enemy, enemyAuraDuration);
    }
}