// ============================================================
//  SharpStoneCrusher.cs  –  Seventh Echo
//
//  A hanging stone that cycles:
//
//     HOLD (open, slide-only gap) -> TELEGRAPH (tremble)
//        -> SLAM (fast) -> IMPACT (shake + dust + camera quake)
//        -> RISE (slow) -> back to HOLD
//
//  The position where you PLACE the stone in the scene is its OPEN
//  position. The script finds the ground below it (Ground layer) and
//  slams down until the stone's bottom touches it.
//
//  CRUSHING
//    • PLAYER caught underneath during the slam takes crushDamage.
//    • Any ENEMY (Despair / Stalker / Prowler) caught between the stone
//      and the ground when it smashes down DIES IMMEDIATELY.
//
//  CAMERA GROUND SHAKE
//    On impact the camera kicks down then springs up (GroundShake.cs) -
//    but ONLY if the stone is inside the camera's view. Off-screen
//    stones shake nothing.
//
//  GAP DESIGN
//    Open gap = distance from the stone's bottom to the ground when open.
//    Make it taller than your SLIDE pose and shorter than your STANDING
//    height, so a running player is blocked and a sliding player passes.
//    The Scene view shows the gap size as a label (select the stone).
//
//    SAME GAP ON EVERY STONE (Auto Open Gap, ON by default)
//      Each stone lifts/lowers itself at Start so its bottom sits exactly
//      Open Gap units above the ground directly below it - wherever you
//      placed it and whatever the floor height there. Set Open Gap once
//      (multi-select all stones) and every stone gets the identical
//      slide gap. Right-click the component > "Snap To Open Gap" to apply
//      it in the Editor too, so the Scene view matches Play mode.
//
//  SETUP
//    1. Root: this script + a NON-trigger collider.
//    2. Optional child "Visual" with the SpriteRenderer, dragged into the
//       Visual slot so only the sprite shakes, not the collider.
//    3. Ground Layer (auto-fills to "Ground" if left empty).
//    4. Add GroundShake.cs to the project (no scene setup needed).
//
//  NOTES
//    • Moves by velocity so physics can carry/push bodies.
//    • Player damage goes through PlayerHealth.TakeDamage, which checks
//      guard first - a blocking player registers a block, not a crush.
//    • Never touches gravityScale.
//    • A player caught UNDER the slam is hurt and then EJECTED sideways
//      to the nearest free side, so they are never pinned under the
//      stone (which used to leave them stuck in crouch until it rose).
//      Standing ON TOP of a falling stone no longer counts as a crush.
//
//  IMPACT AUDIO
//    • Plays ONLY at the exact frame the stone's bottom reaches the
//      ground (end of the SLAM phase). Never on rise, hold or tremble.
//    • Uses the stone's own 2D AudioSource (auto-added), not
//      PlayClipAtPoint - PlayClipAtPoint makes a 3D sound ~10 units
//      from the camera, which comes out very quiet in a 2D game.
//    • Only audible when the stone is on screen (+ Audio Visible Margin),
//      so off-screen stones elsewhere in the level stay silent.
//    • Random pick from Impact Sound + Impact Sound Variations, with
//      small pitch/volume variation so repeated slams don't sound robotic.
//    • Optional Mixer Group (SFX bus) slot.
// ============================================================
using UnityEngine;
using UnityEngine.Audio;
using System.Collections.Generic;

public class SharpStoneCrusher : MonoBehaviour
{
    [Header("Ground")]
    public LayerMask groundLayer;
    [Tooltip("Used only if no ground is found below the stone.")]
    public float fallbackDropDistance = 4f;

    [Header("Open Gap (identical slide gap on every stone)")]
    [Tooltip("ON: at Start the stone moves itself so its bottom is exactly Open Gap above the ground below it.")]
    public bool autoOpenGap = true;
    [Tooltip("Height of the gap between the stone's bottom and the ground (world units).\nTaller than the SLIDE pose, shorter than the STANDING player.")]
    public float openGap = 3f;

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

    [Header("Impact Shake (the stone itself)")]
    [Tooltip("Visual shake size on impact (units).")]
    public float shakeDepth = 0.2f;
    [Tooltip("Shake oscillations per second.")]
    public float shakeFrequency = 14f;
    [Tooltip("How long the impact shake lasts.")]
    public float shakeDuration = 0.45f;
    [Tooltip("Small rebound hop of the whole stone after it lands.")]
    public float reboundHeight = 0.08f;

    [Header("Camera Ground Shake (only when the stone is on screen)")]
    public bool cameraGroundShake = true;
    [Tooltip("How far the view kicks, in world units. 0.2-0.5 is a strong quake.")]
    public float camShakeAmplitude = 0.35f;
    [Tooltip("How long the quake lasts.")]
    public float camShakeDuration = 0.6f;
    [Tooltip("Down-and-up oscillations per second.")]
    public float camShakeFrequency = 11f;
    [Tooltip("Counts the stone as on screen up to this far outside the view (units).\n0 = it must be actually visible.")]
    public float visibleMargin = 0f;
    [Tooltip("Also call your old CameraShake.Instance.Shake. Leave OFF - it would stack with the quake.")]
    public bool useLegacyCameraShake = false;
    public float cameraShakeFirst = 0.2f;
    public float cameraShakeSecond = 0.35f;

    [Header("Impact Extras (optional)")]
    public GameObject dustPrefab;

    [Header("Impact Audio (plays only when the stone hits the ground)")]
    [Tooltip("Main ground-impact clip.")]
    public AudioClip impactSound;
    [Tooltip("Optional extra takes. One clip is picked at random each slam.")]
    public AudioClip[] impactSoundVariations;
    [Range(0f, 1f)] public float impactVolume = 1f;
    [Tooltip("Random pitch range. Keep close to 1 for a heavy rock (0.9-1.05).")]
    public Vector2 impactPitchRange = new Vector2(0.92f, 1.04f);
    [Tooltip("Random volume reduction per slam (0 = always full volume).")]
    [Range(0f, 0.5f)] public float impactVolumeJitter = 0.1f;
    [Tooltip("Only play the sound when the stone is on screen.")]
    public bool impactSoundOnlyWhenVisible = true;
    [Tooltip("Still heard this far outside the camera view (units).")]
    public float audioVisibleMargin = 2f;
    [Tooltip("Optional: route to your SFX mixer group.")]
    public AudioMixerGroup impactMixerGroup;
    [Tooltip("Optional: drag an AudioSource here. Left empty, one is added automatically.")]
    public AudioSource impactAudioSource;

    [Header("Damage - player")]
    public bool dealsDamage = true;
    public int crushDamage = 20;
    [Tooltip("Push a crushed player out to the nearest free side of the stone,\nso they are never pinned underneath it.")]
    public bool ejectCrushedPlayer = true;
    [Tooltip("Extra gap left between the stone's edge and the ejected player (units).")]
    public float ejectMargin = 0.1f;

    [Header("Damage - enemies (instant kill)")]
    [Tooltip("Despair, Stalker and Prowler caught under the stone when it smashes down die at once.")]
    public bool crushKillsEnemies = true;
    [Tooltip("Which death animation a crushed enemy plays.")]
    public EnemyDeathEffect.CutType crushCutType = EnemyDeathEffect.CutType.Vertical;
    [Tooltip("Damage dealt to a crushed enemy. Far above any health pool = instant death.")]
    public float enemyKillDamage = 99999f;
    [Tooltip("Seconds after landing during which a body still under the stone is crushed.")]
    public float crushGraceAfterImpact = 0.25f;

    [Header("Debug")]
    public bool logEvents = true;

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
    private readonly HashSet<GameObject> crushed = new HashSet<GameObject>();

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

        SetupImpactAudio();
    }

    // Dedicated 2D AudioSource for the impact. Never plays on its own.
    private void SetupImpactAudio()
    {
        if (impactAudioSource == null)
            impactAudioSource = gameObject.AddComponent<AudioSource>();

        impactAudioSource.playOnAwake  = false;
        impactAudioSource.loop         = false;
        impactAudioSource.spatialBlend = 0f;      // 2D - same as the rest of the project
        impactAudioSource.dopplerLevel = 0f;
        if (impactMixerGroup != null)
            impactAudioSource.outputAudioMixerGroup = impactMixerGroup;
    }

    private void Start()
    {
        if (autoOpenGap) ApplyOpenGap(col);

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

        if (TryGetGroundBelow(col, out float groundY))
        {
            float drop = col.bounds.min.y - groundY;
            if (drop < 0.05f)
                Debug.LogWarning($"[SharpStoneCrusher] {name} is sitting ON the ground (gap {drop:F2}). " +
                                 "Turn on Auto Open Gap or raise the stone.");
            return Mathf.Max(0f, drop);
        }

        Debug.LogWarning($"[SharpStoneCrusher] No ground found below {name}. Using fallback drop {fallbackDropDistance}.");
        return fallbackDropDistance;
    }

    // Finds the top of the first ground surface under the stone.
    // The ray starts at the stone's TOP so it still works if the stone was
    // placed sunk into the floor. Ignores this stone and any other stone
    // (stones live on the Ground layer too).
    private bool TryGetGroundBelow(Collider2D c, out float groundY)
    {
        groundY = 0f;
        if (c == null) return false;

        Bounds b = c.bounds;
        Vector2 origin = new Vector2(b.center.x, b.max.y + 0.05f);

        RaycastHit2D[] hits = Physics2D.RaycastAll(origin, Vector2.down, 200f, groundLayer);
        foreach (RaycastHit2D h in hits)            // sorted nearest first
        {
            if (h.collider == null || h.collider.isTrigger) continue;
            if (h.collider == c || h.collider.transform.IsChildOf(transform)) continue;
            if (h.collider.GetComponentInParent<SharpStoneCrusher>() != null) continue;

            groundY = h.point.y;
            return true;
        }
        return false;
    }

    // Moves the stone up/down so its bottom is exactly openGap above the ground.
    private void ApplyOpenGap(Collider2D c)
    {
        if (c == null) return;
        if (!TryGetGroundBelow(c, out float groundY)) return;

        float shift = (groundY + openGap) - c.bounds.min.y;
        if (Mathf.Abs(shift) < 0.001f) return;

        transform.position += new Vector3(0f, shift, 0f);
        if (rb != null) rb.position = transform.position;
        Physics2D.SyncTransforms();

        if (logEvents) Debug.Log($"[SharpStone] {name}: open gap set to {openGap:F2} (moved {shift:+0.00;-0.00})");
    }

#if UNITY_EDITOR
    // Right-click the component header > "Snap To Open Gap" (works on a multi-selection).
    [ContextMenu("Snap To Open Gap")]
    private void SnapToOpenGapInEditor()
    {
        Collider2D c = GetComponent<Collider2D>();
        if (c == null) c = GetComponentInChildren<Collider2D>();
        if (c == null) { Debug.LogWarning($"[SharpStone] {name}: no collider."); return; }

        if (groundLayer.value == 0)
        {
            int idx = LayerMask.NameToLayer("Ground");
            if (idx >= 0) groundLayer = 1 << idx;
        }

        Physics2D.SyncTransforms();
        if (!TryGetGroundBelow(c, out float groundY))
        {
            Debug.LogWarning($"[SharpStone] {name}: no ground found below.");
            return;
        }

        UnityEditor.Undo.RecordObject(transform, "Snap To Open Gap");
        float shift = (groundY + openGap) - c.bounds.min.y;
        transform.position += new Vector3(0f, shift, 0f);
        Physics2D.SyncTransforms();
        Debug.Log($"[SharpStone] {name}: snapped, gap = {openGap:F2}");
    }
#endif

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

                // Anything still under the stone just after it lands is crushed.
                if (timer < crushGraceAfterImpact) SweepCrush();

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

        if (next == Phase.Slam)
        {
            hitThisSlam = false;
            crushed.Clear();
        }
    }

    // ─────────────────────────────────────────────────────────
    private void DoImpact()
    {
        Bounds b = col != null ? col.bounds : new Bounds(transform.position, Vector3.one * 2f);
        Vector3 bottom = new Vector3(b.center.x, b.min.y, 0f);

        if (dustPrefab != null)
        {
            GameObject d = Instantiate(dustPrefab, bottom, Quaternion.identity);
            Destroy(d, 3f);
        }

        PlayImpactSound(b);

        // Earthquake: the view kicks down then up - only when the stone is on screen.
        if (cameraGroundShake)
        {
            bool shook = GroundShake.ShakeIfVisible(b, camShakeAmplitude, camShakeDuration,
                                                    camShakeFrequency, visibleMargin);
            if (logEvents)
                Debug.Log(shook
                    ? $"[SharpStone] {name} impact - camera quake (on screen)"
                    : $"[SharpStone] {name} impact - off screen, no quake");
        }

        if (useLegacyCameraShake && CameraShake.Instance != null)
            CameraShake.Instance.Shake(cameraShakeFirst, cameraShakeSecond);
    }

    // Called ONLY from DoImpact, i.e. the moment the stone touches the ground.
    private void PlayImpactSound(Bounds stoneBounds)
    {
        if (impactAudioSource == null) return;

        AudioClip clip = PickImpactClip();
        if (clip == null) return;

        if (impactSoundOnlyWhenVisible && !GroundShake.IsVisible(stoneBounds, audioVisibleMargin))
        {
            if (logEvents) Debug.Log($"[SharpStone] {name} impact - off screen, no sound");
            return;
        }

        float lo = Mathf.Min(impactPitchRange.x, impactPitchRange.y);
        float hi = Mathf.Max(impactPitchRange.x, impactPitchRange.y);
        impactAudioSource.pitch = Random.Range(lo, hi);

        float vol = impactVolume * (1f - Random.Range(0f, impactVolumeJitter));
        impactAudioSource.PlayOneShot(clip, vol);

        if (logEvents) Debug.Log($"[SharpStone] {name} impact sound: {clip.name}");
    }

    private AudioClip PickImpactClip()
    {
        int extra = impactSoundVariations != null ? impactSoundVariations.Length : 0;
        int total = (impactSound != null ? 1 : 0) + extra;
        if (total == 0) return null;

        // Try a few random picks in case some array slots are empty.
        for (int i = 0; i < 6; i++)
        {
            int r = Random.Range(0, total);
            AudioClip c;
            if (impactSound != null) c = r == 0 ? impactSound : impactSoundVariations[r - 1];
            else                     c = impactSoundVariations[r];
            if (c != null) return c;
        }
        return impactSound;
    }

    // ─────────────────────────────────────────────────────────
    //  CRUSHING  -  only during the slam and just after landing
    // ─────────────────────────────────────────────────────────
    private void OnCollisionEnter2D(Collision2D c) => HandleContact(c.collider);
    private void OnCollisionStay2D(Collision2D c)  => HandleContact(c.collider);

    private void HandleContact(Collider2D other)
    {
        bool slamming   = phase == Phase.Slam;
        bool justLanded = phase == Phase.Impact && timer < crushGraceAfterImpact;
        if (!slamming && !justLanded) return;

        // ── Player ──
        PlayerHealth ph = other.GetComponentInParent<PlayerHealth>();
        if (ph != null)
        {
            // Only a player UNDER the stone is crushed. Standing on top is safe.
            if (!IsBeneathStone(other)) return;

            if (dealsDamage && slamming && !hitThisSlam)
            {
                hitThisSlam = true;

                float dir = ChooseEjectDir(ph, other);
                // Hit comes from above and pushes toward the escape side.
                ph.TakeDamage(crushDamage, new Vector2(dir, -1f).normalized, gameObject);
            }

            // Eject even if the hit was blocked or the player was invulnerable,
            // otherwise the stone rests on them and the crouch latch traps them.
            if (ejectCrushedPlayer) EjectPlayer(ph, other);
            return;
        }

        // ── Enemies ──
        TryCrushEnemy(other);
    }

    // True when the other collider's centre is below the stone's bottom edge area.
    private bool IsBeneathStone(Collider2D other)
    {
        if (col == null) return true;
        Bounds sb = col.bounds;
        return other.bounds.center.y < sb.center.y &&
               other.bounds.max.y   <= sb.min.y + sb.size.y * 0.5f;
    }

    // Prefer the side the player's centre is already on; fall back to facing.
    private float ChooseEjectDir(PlayerHealth ph, Collider2D playerCol)
    {
        if (col == null) return 1f;
        float dx = playerCol.bounds.center.x - col.bounds.center.x;
        if (Mathf.Abs(dx) > 0.01f) return Mathf.Sign(dx);

        Transform g = ph.transform.Find("Graphics");
        return (g != null && g.lossyScale.x < 0f) ? 1f : -1f;   // escape backwards
    }

    // Moves the player just outside the stone's left or right edge.
    private void EjectPlayer(PlayerHealth ph, Collider2D playerCol)
    {
        if (col == null) return;

        Rigidbody2D prb = ph.GetComponent<Rigidbody2D>();
        Collider2D  pc  = ph.GetComponent<Collider2D>();
        if (prb == null) return;
        if (pc == null) pc = playerCol;

        Bounds sb = col.bounds;
        Bounds pb = pc.bounds;
        float halfW = pb.extents.x;

        float first  = ChooseEjectDir(ph, pc);
        float second = -first;

        float targetCenterX;
        if (!TryEjectSide(first, sb, pb, halfW, out targetCenterX) &&
            !TryEjectSide(second, sb, pb, halfW, out targetCenterX))
        {
            if (logEvents) Debug.LogWarning($"[SharpStone] {name}: no free side to eject the player.");
            return;
        }

        float shift = targetCenterX - pb.center.x;
        prb.position       = new Vector2(prb.position.x + shift, prb.position.y);
        prb.linearVelocity = new Vector2(prb.linearVelocity.x, Mathf.Max(0f, prb.linearVelocity.y));

        if (logEvents) Debug.Log($"[SharpStone] {name}: player ejected {(shift > 0f ? "right" : "left")} by {Mathf.Abs(shift):F2}");
    }

    private bool TryEjectSide(float dir, Bounds sb, Bounds pb, float halfW, out float centerX)
    {
        centerX = dir > 0f ? sb.max.x + halfW + ejectMargin
                           : sb.min.x - halfW - ejectMargin;

        // Is there a wall where the player would land? (slightly shrunk box)
        Vector2 size = new Vector2(pb.size.x * 0.9f, pb.size.y * 0.8f);
        Vector2 at   = new Vector2(centerX, pb.center.y + pb.size.y * 0.1f);
        Collider2D blocker = Physics2D.OverlapBox(at, size, 0f, groundLayer);
        return blocker == null || blocker == col;
    }

    // Catches any body still overlapping the stone for a moment after it lands.
    private void SweepCrush()
    {
        if (!crushKillsEnemies || col == null) return;

        Bounds b = col.bounds;
        Vector2 size = new Vector2(b.size.x + 0.3f, b.size.y + 0.3f);

        Collider2D[] hits = Physics2D.OverlapBoxAll(b.center, size, 0f);
        foreach (Collider2D h in hits)
            TryCrushEnemy(h);
    }

    private void TryCrushEnemy(Collider2D other)
    {
        if (!crushKillsEnemies || other == null) return;

        GameObject enemy = EnemyRootOf(other);
        if (enemy == null) return;

        // Must be BENEATH the stone, not beside or above it.
        Bounds sb = col != null ? col.bounds : new Bounds(transform.position, Vector3.one);
        if (other.bounds.center.y >= sb.center.y) return;

        // One kill per enemy per slam.
        if (!crushed.Add(enemy)) return;

        KillEnemy(enemy);
    }

    private static GameObject EnemyRootOf(Collider2D other)
    {
        DespairAI d = other.GetComponentInParent<DespairAI>();
        if (d != null) return d.gameObject;

        StalkerHealth s = other.GetComponentInParent<StalkerHealth>();
        if (s != null) return s.gameObject;

        ProwlerAI p = other.GetComponentInParent<ProwlerAI>();
        if (p != null) return p.gameObject;

        return null;
    }

    // Same calls PlayerGuard uses for parry damage, with a lethal amount.
    private void KillEnemy(GameObject enemy)
    {
        DespairAI despair = enemy.GetComponent<DespairAI>() ?? enemy.GetComponentInParent<DespairAI>();
        if (despair != null)
        {
            despair.TakeParryCounter(enemyKillDamage, transform.position);
            if (logEvents) Debug.Log($"[SharpStone] CRUSHED Despair ({enemy.name})");
            return;
        }

        StalkerHealth stalker = enemy.GetComponent<StalkerHealth>() ?? enemy.GetComponentInParent<StalkerHealth>();
        if (stalker != null)
        {
            stalker.TakeDamage(enemyKillDamage, crushCutType);
            if (logEvents) Debug.Log($"[SharpStone] CRUSHED Stalker ({enemy.name})");
            return;
        }

        ProwlerAI prowler = enemy.GetComponent<ProwlerAI>() ?? enemy.GetComponentInParent<ProwlerAI>();
        if (prowler != null)
        {
            prowler.TakeDamage(enemyKillDamage, crushCutType, transform.position);
            if (logEvents) Debug.Log($"[SharpStone] CRUSHED Prowler ({enemy.name})");
        }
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
        bool foundGround = TryGetGroundBelow(c, out float groundY);
        if (foundGround) drop = Mathf.Max(0f, b.min.y - groundY);

        // Current gap line (green = matches Open Gap, yellow = will be moved at Play)
        bool matches = !autoOpenGap || !foundGround || Mathf.Abs(drop - openGap) < 0.01f;
        Gizmos.color = matches ? new Color(0.4f, 1f, 0.4f, 1f) : new Color(1f, 0.85f, 0.2f, 1f);
        Vector3 top = new Vector3(b.center.x, b.min.y, 0f);
        Vector3 bot = new Vector3(b.center.x, b.min.y - drop, 0f);
        Gizmos.DrawLine(top, bot);
        string label = matches ? $"Open gap: {drop:F2}"
                               : $"Gap now {drop:F2} -> {openGap:F2} at Play (right-click > Snap To Open Gap)";
        UnityEditor.Handles.Label((top + bot) * 0.5f + Vector3.right * 0.2f, label);

        // Where the stone ends up on the slam
        Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.8f);
        Gizmos.DrawWireCube(b.center + Vector3.down * drop, b.size);
    }
#endif
}