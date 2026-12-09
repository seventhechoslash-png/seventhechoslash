// ============================================================
//  ChargedSlashFX.cs  –  Seventh Echo
//
//  HOLD V  ->  charge  ->  RELEASE after Charge Seconds  ->  the same
//  electric strike and damage as a parry riposte.
//
//  RELEASE (fully charged)
//    • Finds the nearest enemy in front (Despair / Stalker / Prowler)
//      and damages it EXACTLY like a parry: PlayerGuard's
//      parryCounterDamage, through the same TakeParryCounter / TakeDamage
//      calls, so Despair cannot block it.
//    • Plays the same three beats as PlayerGuard's riposte, reading its
//      Inspector values: player aura -> lead -> ElectricSlashArc + scene
//      flash -> enemy shock flash + enemy aura.
//    • No enemy in range: the lightning still fires, with no damage.
//
//  WHILE CHARGING  (all optional, all tunable)
//    • Body TREMBLE   - the sprite shakes, harder as the charge builds.
//    • Body TINT      - pulses toward electric blue, faster and stronger.
//    • Crackle RAMP   - aura bursts start rare, end near-continuous.
//    • READY POP      - at full charge: white-hot flash, scene light, sound.
//    • Audio (optional) - rising charge hum, ready and release sounds.
//
//  STORED CHARGE  (full charge, then G)
//    • PlayerCombat keeps the charge; this keeps the tint pulse, crackle
//      and charge hum running at full strength (no tremble by default).
//    • The next V press arrives as a normal full release -> same strike.
//
//  SETUP
//    1. Add to the Player ROOT (next to PlayerGuard, PlayerCombat,
//       ElectricAura, ElectricSlashArc, ElectricFlashLight).
//    2. PlayerCombat.cs must be the version that has VerticalChargeEnded.
//    3. PlayerGuard.cs is NOT modified; this reads its public fields.
//    4. Test with Charge Seconds = 1, then set it back to 4.
//
//  NOTES
//    • The normal slash hitbox still lands on release too. If an enemy is
//      in katana reach it can take the strike AND the slash.
//    • Shake moves the "Graphics" child only, never the physics body.
//    • Uses unscaled time, so hit-stop does not stall the effects.
//    • Never touches gravityScale (project rule).
// ============================================================
using UnityEngine;
using System.Collections;

public class ChargedSlashFX : MonoBehaviour
{
    [Header("Charge")]
    [Tooltip("Seconds V must be held to count as fully charged.")]
    public float chargeSeconds = 4f;

    [Header("Charged Strike (on release)")]
    public bool fireOnRelease = true;
    [Tooltip("Use PlayerGuard's parryCounterDamage - identical to a parry.")]
    public bool useParryDamage = true;
    [Tooltip("Used only when Use Parry Damage is off.")]
    public float customDamage = 25f;
    [Tooltip("How far in front of the player to look for an enemy (units).")]
    public float strikeRange = 6f;
    [Tooltip("Total vertical reach of the search box (units), centred on the player.")]
    public float strikeHeight = 5f;

    [Header("Build-Up: Body Tremble")]
    public bool shakeBody = true;
    [Tooltip("Max shake distance at full charge (local units).")]
    public float shakeMaxAmount = 0.07f;
    [Tooltip("1 = shake grows steadily. Above 1 = stays calm early, then gets violent.")]
    public float shakeRamp = 1.6f;
    [Tooltip("Vertical shake as a fraction of horizontal. Lower reads as a tremble, not a bounce.")]
    [Range(0f, 1f)] public float shakeVerticalScale = 0.4f;

    [Header("Build-Up: Body Tint")]
    public bool tintBody = true;
    [ColorUsage(true, true)]
    public Color chargeTint = new Color(0.55f, 0.95f, 1.6f, 1f);
    [Tooltip("How strongly the tint shows at full charge.")]
    [Range(0f, 1f)] public float tintMax = 0.85f;
    public float tintPulseHzStart = 1.5f;
    public float tintPulseHzFull  = 9f;

    [Header("Build-Up: Crackle Ramp")]
    public bool crackleRamp = true;
    [Tooltip("Charge progress (0-1) at which the first crackle appears.")]
    [Range(0f, 1f)] public float crackleStartProgress = 0.2f;
    [Tooltip("Seconds between crackle bursts at the start.")]
    public float crackleSlowInterval = 1.0f;
    [Tooltip("Seconds between crackle bursts when fully charged.")]
    public float crackleFastInterval = 0.18f;
    public float crackleBurstDuration = 0.22f;

    [Header("Stored Charge (after G)")]
    [Tooltip("Keep the body tremble while a charge is stored. Off = calm, steady electricity.")]
    public bool shakeWhileStored = false;
    [Tooltip("Seconds between outward crackle bursts while a charge is stored.")]
    public float storedCrackleInterval = 0.3f;

    [Header("Ready Pop (at full charge)")]
    public bool flashWhenReady = true;
    public float readyFlashDuration = 0.25f;
    [ColorUsage(true, true)]
    public Color readyPopTint = new Color(2.2f, 2.6f, 3.4f, 1f);
    public float readyPopDuration = 0.12f;

    [Header("Audio (optional)")]
    [Tooltip("Looping hum while charging. Pitch rises with the charge.")]
    public AudioClip chargeLoop;
    public AudioClip readyClip;
    public AudioClip releaseClip;
    [Range(0f, 1f)] public float audioVolume = 0.8f;
    public float pitchStart = 0.8f;
    public float pitchFull  = 1.5f;

    [Header("Debug")]
    public bool logEvents = true;

    // ── Components ──
    private PlayerCombat       combat;
    private PlayerGuard        guard;
    private ElectricAura       playerAura;
    private ElectricSlashArc   slashArc;
    private ElectricFlashLight flashLight;
    private Collider2D         ownCollider;
    private Transform          graphics;      // for facing
    private Transform          shakeT;        // "Graphics" child only
    private SpriteRenderer     bodySprite;
    private AudioSource        audioSrc;

    // ── State ──
    private bool    ready;
    private bool    wasCharging;
    private float   nextCrackleTime;
    private float   readyPopUntil = -999f;
    private Vector3 shakeBasePos;
    private Color   baseColor = Color.white;
    private Color   lastApplied;
    private bool    colorApplied;

    // ─────────────────────────────────────────────────────────
    private void Awake()
    {
        guard      = GetComponent<PlayerGuard>();
        playerAura = GetComponent<ElectricAura>();
        slashArc   = GetComponent<ElectricSlashArc>();   // first one = the vertical arc
        flashLight = GetComponent<ElectricFlashLight>();

        ownCollider = GetComponent<Collider2D>();
        if (ownCollider == null) ownCollider = GetComponentInChildren<Collider2D>();

        shakeT = transform.Find("Graphics");
        graphics = shakeT != null ? shakeT : transform;

        bodySprite = shakeT != null ? shakeT.GetComponent<SpriteRenderer>() : null;
        if (bodySprite == null) bodySprite = GetComponentInChildren<SpriteRenderer>();

        if (chargeLoop != null || readyClip != null || releaseClip != null)
        {
            audioSrc = gameObject.AddComponent<AudioSource>();
            audioSrc.playOnAwake  = false;
            audioSrc.spatialBlend = 0f;
        }

        if (guard      == null) Debug.LogWarning("[ChargedSlashFX] No PlayerGuard on the player - the charged strike will not fire.");
        if (playerAura == null) Debug.LogWarning("[ChargedSlashFX] No ElectricAura on the player.");
        if (slashArc   == null) Debug.LogWarning("[ChargedSlashFX] No ElectricSlashArc on the player.");
        if (flashLight == null) Debug.LogWarning("[ChargedSlashFX] No ElectricFlashLight on the player.");
        if (shakeBody && shakeT == null) Debug.LogWarning("[ChargedSlashFX] No 'Graphics' child found - body shake disabled.");
    }

    private void OnEnable()
    {
        combat = GetComponent<PlayerCombat>();
        if (combat != null) combat.VerticalChargeEnded += OnChargeEnded;
        else Debug.LogWarning("[ChargedSlashFX] No PlayerCombat on the player.");

        ready = false;
    }

    private void OnDisable()
    {
        if (combat != null) combat.VerticalChargeEnded -= OnChargeEnded;
        ready = false;
        EndVisuals();
        wasCharging = false;
    }

    // ═════════════════════════════════════════════════════════
    //  LOGIC  (crackle ramp, ready moment)
    // ═════════════════════════════════════════════════════════
    private void Update()
    {
        if (combat == null) return;

        if (!combat.IsChargeActive)
        {
            ready = false;
            return;
        }

        float progress = Progress();
        bool  stored   = combat.HasStoredCharge;

        // Crackle: rare at first, near-continuous at full charge; steady while stored.
        if (crackleRamp && playerAura != null &&
            progress >= crackleStartProgress && Time.unscaledTime >= nextCrackleTime)
        {
            playerAura.Play(transform, crackleBurstDuration);
            float k = Mathf.InverseLerp(crackleStartProgress, 1f, progress);
            nextCrackleTime = Time.unscaledTime + (stored
                ? storedCrackleInterval
                : Mathf.Lerp(crackleSlowInterval, crackleFastInterval, k));
        }

        // Rising hum.
        if (audioSrc != null && audioSrc.isPlaying && audioSrc.clip == chargeLoop)
            audioSrc.pitch = Mathf.Lerp(pitchStart, pitchFull, progress);

        if (progress >= 1f && !ready)
        {
            ready = true;
            OnReady();
        }
    }

    private float Progress()
    {
        if (combat.HasStoredCharge) return 1f;
        return Mathf.Clamp01(combat.VerticalChargeTime / Mathf.Max(0.01f, chargeSeconds));
    }

    private void OnReady()
    {
        readyPopUntil = Time.unscaledTime + readyPopDuration;

        if (flashWhenReady && flashLight != null)
            flashLight.Flash(PlayerCentre(), readyFlashDuration);

        if (audioSrc != null && readyClip != null)
            audioSrc.PlayOneShot(readyClip, audioVolume);

        if (logEvents)
            Debug.Log($"<color=cyan>[ChargedSlash] FULLY CHARGED</color> ({chargeSeconds:F1}s) - release V to strike");
    }

    // ═════════════════════════════════════════════════════════
    //  VISUALS  (run after the Animator, so nothing overrides them)
    // ═════════════════════════════════════════════════════════
    private void LateUpdate()
    {
        bool charging = combat != null && combat.IsChargeActive;   // charging or stored

        if (charging && !wasCharging) BeginVisuals();

        if (charging) ApplyVisuals();
        else if (wasCharging) EndVisuals();

        wasCharging = charging;
    }

    private void BeginVisuals()
    {
        nextCrackleTime = 0f;
        colorApplied    = false;

        if (shakeT != null) shakeBasePos = shakeT.localPosition;
        if (bodySprite != null) baseColor = bodySprite.color;

        if (audioSrc != null && chargeLoop != null)
        {
            audioSrc.clip   = chargeLoop;
            audioSrc.loop   = true;
            audioSrc.volume = audioVolume;
            audioSrc.pitch  = pitchStart;
            audioSrc.Play();
        }
    }

    private void ApplyVisuals()
    {
        float progress = Progress();

        // ── Tremble ──
        bool stored = combat.HasStoredCharge;
        if (stored && !shakeWhileStored && shakeT != null)
        {
            shakeT.localPosition = shakeBasePos;   // calm body while the charge is stored
        }
        else if (shakeBody && shakeT != null)
        {
            float amp = shakeMaxAmount * Mathf.Pow(progress, Mathf.Max(0.1f, shakeRamp));
            Vector2 r = Random.insideUnitCircle * amp;
            r.y *= shakeVerticalScale;
            shakeT.localPosition = shakeBasePos + new Vector3(r.x, r.y, 0f);
        }

        // ── Tint pulse (white-hot pop at the ready moment) ──
        if (tintBody && bodySprite != null)
        {
            Color c;

            if (Time.unscaledTime < readyPopUntil)
            {
                c = readyPopTint;
            }
            else
            {
                float hz    = Mathf.Lerp(tintPulseHzStart, tintPulseHzFull, progress);
                float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * hz * Mathf.PI * 2f);
                float amt   = tintMax * progress * Mathf.Lerp(0.5f, 1f, pulse);
                c = Color.Lerp(baseColor, chargeTint, amt);
            }

            bodySprite.color = c;
            lastApplied      = c;
            colorApplied     = true;
        }
    }

    private void EndVisuals()
    {
        if (shakeT != null) shakeT.localPosition = shakeBasePos;

        // Only restore the colour if nothing else (e.g. the red hit flash)
        // has changed it since we last set it.
        if (colorApplied && bodySprite != null && ColorsClose(bodySprite.color, lastApplied))
            bodySprite.color = baseColor;
        colorApplied = false;

        if (audioSrc != null && audioSrc.isPlaying && audioSrc.clip == chargeLoop)
            audioSrc.Stop();
    }

    private static bool ColorsClose(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < 0.01f && Mathf.Abs(a.g - b.g) < 0.01f &&
               Mathf.Abs(a.b - b.b) < 0.01f && Mathf.Abs(a.a - b.a) < 0.01f;
    }

    // ═════════════════════════════════════════════════════════
    //  RELEASE  ->  the parry-style strike
    // ═════════════════════════════════════════════════════════
    private void OnChargeEnded(float heldSeconds, bool released)
    {
        ready = false;

        if (!released || !fireOnRelease) return;

        if (heldSeconds < chargeSeconds)
        {
            if (logEvents)
                Debug.Log($"[ChargedSlash] released at {heldSeconds:F2}s - needs {chargeSeconds:F1}s");
            return;
        }

        if (guard == null) return;

        GameObject target = FindTarget();

        Vector3 impact;
        if (target != null)
        {
            impact = target.transform.position;

            float dmg = useParryDamage ? guard.parryCounterDamage : customDamage;
            ApplyDamage(target, dmg);
        }
        else
        {
            float facing = Mathf.Sign(graphics.localScale.x);
            impact = PlayerCentre() + Vector3.right * facing * guard.riposteFallbackDistance;
        }

        if (audioSrc != null && releaseClip != null)
            audioSrc.PlayOneShot(releaseClip, audioVolume);

        if (logEvents)
            Debug.Log($"<color=cyan>[ChargedSlash] STRIKE</color> after {heldSeconds:F2}s on " +
                      (target != null ? target.name : "nothing in range"));

        StartCoroutine(StrikeSequence(impact, target));
    }

    // Nearest Despair / Stalker / Prowler in the box in front of the player.
    private GameObject FindTarget()
    {
        float facing = Mathf.Sign(graphics.localScale.x);
        Vector3 c = PlayerCentre();

        Vector2 center = new Vector2(c.x + facing * strikeRange * 0.5f, c.y);
        Vector2 size   = new Vector2(strikeRange, strikeHeight);

        Collider2D[] hits = Physics2D.OverlapBoxAll(center, size, 0f);

        GameObject best = null;
        float bestDist = float.MaxValue;

        foreach (Collider2D h in hits)
        {
            if (h == null) continue;

            GameObject root = null;

            DespairAI d = h.GetComponentInParent<DespairAI>();
            if (d != null) root = d.gameObject;

            if (root == null)
            {
                StalkerHealth s = h.GetComponentInParent<StalkerHealth>();
                if (s != null) root = s.gameObject;
            }

            if (root == null)
            {
                ProwlerAI p = h.GetComponentInParent<ProwlerAI>();
                if (p != null) root = p.gameObject;
            }

            if (root == null) continue;

            float dist = Mathf.Abs(h.bounds.center.x - c.x);
            if (dist < bestDist) { bestDist = dist; best = root; }
        }

        return best;
    }

    // Same dispatch order and calls as PlayerGuard.ApplyParryCounterDamage.
    private void ApplyDamage(GameObject target, float damage)
    {
        DespairAI despair = target.GetComponent<DespairAI>()
                         ?? target.GetComponentInParent<DespairAI>();
        if (despair != null)
        {
            despair.TakeParryCounter(damage, transform.position);
            if (logEvents) Debug.Log($"[ChargedSlash] {damage} dmg -> DespairAI");
            return;
        }

        StalkerHealth stalker = target.GetComponent<StalkerHealth>()
                             ?? target.GetComponentInParent<StalkerHealth>();
        if (stalker != null)
        {
            stalker.TakeDamage(damage, guard.parryCutType);
            if (logEvents) Debug.Log($"[ChargedSlash] {damage} dmg -> Stalker");
            return;
        }

        ProwlerAI prowler = target.GetComponent<ProwlerAI>()
                         ?? target.GetComponentInParent<ProwlerAI>();
        if (prowler != null)
        {
            prowler.TakeDamage(damage, guard.parryCutType, transform.position);
            if (logEvents) Debug.Log($"[ChargedSlash] {damage} dmg -> Prowler");
        }
    }

    // Same three beats as PlayerGuard.VerticalRiposteSequence, driven by its Inspector values.
    private IEnumerator StrikeSequence(Vector3 impact, GameObject enemy)
    {
        // Beat 1: charge crackle on the player
        if (guard.auraOnPlayer && playerAura != null)
            playerAura.Play(transform, guard.playerAuraDuration);

        if (guard.chargeLeadTime > 0f)
            yield return new WaitForSecondsRealtime(guard.chargeLeadTime);

        // Beat 2: the electricity follows the blade + scene light
        if (guard.useSlashArc && slashArc != null)
            slashArc.Slash();

        if (guard.flashSceneLight && flashLight != null)
            flashLight.Flash(impact, guard.lightFlashDuration);

        if (guard.enemyAuraDelay > 0f)
            yield return new WaitForSecondsRealtime(guard.enemyAuraDelay);

        // Beat 3: the enemy conducts
        if (guard.enemyShockFlash && enemy != null)
            StartCoroutine(ShockFlash(enemy));

        if (guard.auraOnEnemy && enemy != null)
            yield return EnemyAura(enemy.transform);
    }

    private IEnumerator ShockFlash(GameObject enemy)
    {
        SpriteRenderer sr = enemy.GetComponent<SpriteRenderer>();
        if (sr == null) sr = enemy.GetComponentInChildren<SpriteRenderer>();
        if (sr == null) yield break;

        Color original = sr.color;
        float half = guard.enemyShockFlashDuration * 0.5f;

        for (int i = 0; i < guard.enemyShockPulses; i++)
        {
            if (sr == null) yield break;
            sr.color = guard.enemyShockColor;
            yield return new WaitForSecondsRealtime(half);
            if (sr == null) yield break;
            sr.color = original;
            yield return new WaitForSecondsRealtime(half);
        }

        if (sr != null) sr.color = original;
    }

    private IEnumerator EnemyAura(Transform enemy)
    {
        if (enemy == null || playerAura == null) yield break;

        ElectricAura aura = enemy.GetComponent<ElectricAura>();
        if (aura == null)
        {
            aura = enemy.gameObject.AddComponent<ElectricAura>();
            aura.CopyTuningFrom(playerAura);
            aura.showFocusBurst = false;
        }

        aura.CopyTuningFrom(playerAura);
        aura.mode           = guard.enemyAuraMode;
        aura.boltCount      = guard.enemyBoltCount;
        aura.showFocusBurst = false;

        aura.Play(enemy, guard.enemyAuraDuration);
    }

    private Vector3 PlayerCentre()
    {
        return ownCollider != null
            ? ownCollider.bounds.center
            : transform.position + Vector3.up * 1.5f;
    }

#if UNITY_EDITOR
    // Select the player to see the strike search box.
    private void OnDrawGizmosSelected()
    {
        Transform g = transform.Find("Graphics");
        float facing = g != null ? Mathf.Sign(g.localScale.x) : 1f;

        Collider2D col = ownCollider != null ? ownCollider : GetComponent<Collider2D>();
        Vector3 c = col != null ? col.bounds.center : transform.position + Vector3.up * 1.5f;

        Gizmos.color = new Color(1f, 0.9f, 0.3f, 0.8f);
        Gizmos.DrawWireCube(new Vector3(c.x + facing * strikeRange * 0.5f, c.y, 0f),
                            new Vector3(strikeRange, strikeHeight, 0f));
    }
#endif
}