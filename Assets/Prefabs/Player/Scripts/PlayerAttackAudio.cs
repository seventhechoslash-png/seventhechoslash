// ============================================================
//  PlayerAttackAudio.cs  –  Seventh Echo
//
//  ONE place for every katana sound. Put it on the Player ROOT.
//
//  WHAT PLAYS WHEN
//    Hold V                         -> Perfect Charge (loops while held)
//    Release V after full charge    -> Vertical Attack Charged
//    Release V early / quick tap    -> Vertical Attack
//    Full charge + G (stored)       -> Perfect Charge keeps looping
//    ...then V                      -> Vertical Attack Charged
//    Guard + parry, then V          -> Vertical Attack Charged   (riposte)
//    Guard/block, then F            -> Horizontal Attack Charged (counter)
//    F                              -> Horizontal Attack
//    V slash hits an enemy          -> Vertical Attack Hit
//    F slash hits an enemy          -> Horizontal Attack Hit
//
//  HOW IT KNOWS
//    Reads PlayerCombat (charge state + VerticalChargeEnded event),
//    PlayerState (isHorizontalAttacking / isVerticalAttacking),
//    PlayerGuard (riposte / counter windows), ChargedSlashFX (chargeSeconds)
//    and KatanaHitbox.AnyHit (needs the KatanaHitbox.cs that has AnyHit).
//    It does NOT change any of those scripts' behaviour.
//
//  IMPORTANT - avoid double sounds:
//    • Remove the LightningChargeAudio component from the Player.
//    • In ChargedSlashFX -> Audio, leave Charge Loop, Ready Clip and
//      Release Clip EMPTY. This script plays all of those now.
// ============================================================
using UnityEngine;
using System.Collections;

[DefaultExecutionOrder(-50)]   // runs before PlayerGuard, so it sees the riposte/counter window still open
public class PlayerAttackAudio : MonoBehaviour
{
    [Header("Horizontal (F)")]
    public AudioClip horizontalAttack;
    public AudioClip horizontalAttackHit;
    [Tooltip("Counter after a block (guard + F). Leave empty to use Vertical Attack Charged.")]
    public AudioClip horizontalAttackCharged;

    [Header("Vertical (V)")]
    public AudioClip verticalAttack;
    public AudioClip verticalAttackHit;
    public AudioClip verticalAttackCharged;

    [Header("Charge (hold V)")]
    [Tooltip("Optional slow build-up played once before the loop (e.g. REF_Start).")]
    public AudioClip chargeStart;
    [Tooltip("The Perfect Charge loop.")]
    public AudioClip perfectCharge;
    [Tooltip("Hold V at least this long before the charge sound starts, so quick taps stay clean.")]
    public float chargeSoundDelay = 0.15f;
    public float chargeFadeOut = 0.12f;

    [Header("Hit sounds")]
    [Tooltip("Start the Hit clip this many seconds in. If your Hit files contain a swing before the cut, set this to where the cut begins, so the cut lands exactly on contact.")]
    public float horizontalHitStartAt = 0f;
    public float verticalHitStartAt = 0f;
    [Tooltip("Cut the swing sound short when the hit plays, so you don't hear two swings.")]
    public bool stopSwingOnHit = true;

    [Header("Volume")]
    [Range(0f, 1f)] public float attackVolume = 0.9f;
    [Range(0f, 1f)] public float hitVolume = 1f;
    [Range(0f, 1f)] public float chargeVolume = 0.8f;

    [Header("Debug")]
    public bool logSounds = false;

    // ── Components ──
    private PlayerCombat   combat;
    private PlayerState    state;
    private PlayerGuard    guard;
    private ChargedSlashFX chargeFX;

    private AudioSource swingSrc, hitSrc, chargeStartSrc, chargeLoopSrc;

    // ── State ──
    private bool  wasHorizontal, wasVertical, wasCharging;
    private bool  riposteThisAttack;      // current vertical attack is a parry riposte
    private bool  chargeSoundOn;
    private float chargeBeganAt;
    private Coroutine chargeFade, swingFade;

    void Awake()
    {
        combat   = GetComponent<PlayerCombat>();
        state    = GetComponent<PlayerState>();
        guard    = GetComponent<PlayerGuard>();
        chargeFX = GetComponent<ChargedSlashFX>();

        swingSrc       = MakeSource(false);
        hitSrc         = MakeSource(false);
        chargeStartSrc = MakeSource(false);
        chargeLoopSrc  = MakeSource(true);

        if (combat == null) Debug.LogWarning("[PlayerAttackAudio] No PlayerCombat on this object - put it on the Player root.");
        if (state  == null) Debug.LogWarning("[PlayerAttackAudio] No PlayerState on this object.");
    }

    AudioSource MakeSource(bool loop)
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false; s.loop = loop; s.spatialBlend = 0f;
        return s;
    }

    void OnEnable()
    {
        if (combat != null) combat.VerticalChargeEnded += OnVerticalChargeEnded;
        KatanaHitbox.AnyHit += OnKatanaHit;
    }

    void OnDisable()
    {
        if (combat != null) combat.VerticalChargeEnded -= OnVerticalChargeEnded;
        KatanaHitbox.AnyHit -= OnKatanaHit;
        StopChargeNow();
    }

    // ═════════════════════════════════════════════════════════
    void Update()
    {
        if (combat == null || state == null) return;

        // ── Vertical attack just started (V pressed) ──
        bool vertical = state.isVerticalAttacking;
        if (vertical && !wasVertical)
        {
            riposteThisAttack = guard != null && guard.IsRiposteWindowOpen;
            if (riposteThisAttack)
                Play(swingSrc, verticalAttackCharged, attackVolume, "Riposte -> Vertical Attack Charged");
        }
        if (!vertical && wasVertical) riposteThisAttack = false;
        wasVertical = vertical;

        // ── Horizontal attack just started (F) ──
        bool horizontal = state.isHorizontalAttacking;
        if (horizontal && !wasHorizontal)
        {
            bool counter = guard != null && guard.IsHorizontalCounterWindowOpen;
            if (counter)
            {
                AudioClip c = horizontalAttackCharged != null ? horizontalAttackCharged : verticalAttackCharged;
                Play(swingSrc, c, attackVolume, "Counter -> Horizontal Attack Charged");
            }
            else Play(swingSrc, horizontalAttack, attackVolume, "Horizontal Attack");
        }
        wasHorizontal = horizontal;

        // ── Charge sound (hold V) ──
        bool charging = combat.IsChargeActive;   // keeps looping while a charge is stored
        if (charging && !wasCharging) chargeBeganAt = Time.unscaledTime;
        if (charging && !chargeSoundOn && !riposteThisAttack &&
            Time.unscaledTime - chargeBeganAt >= chargeSoundDelay)
            StartChargeSound();
        if (!charging && chargeSoundOn) FadeChargeSound();
        wasCharging = charging;
    }

    // Called by PlayerCombat the moment V is released (or the charge is interrupted).
    private void OnVerticalChargeEnded(float heldSeconds, bool released)
    {
        if (chargeSoundOn) FadeChargeSound();
        if (!released) return;                 // blocked / hit / cancelled: no slash, no sound
        if (riposteThisAttack) return;         // riposte already played its charged sound

        float full = chargeFX != null ? chargeFX.chargeSeconds : 4f;
        if (heldSeconds >= full)
            Play(swingSrc, verticalAttackCharged, attackVolume, "Vertical Attack Charged");
        else
            Play(swingSrc, verticalAttack, attackVolume, "Vertical Attack");
    }

    // Called by KatanaHitbox when a slash connects.
    private void OnKatanaHit(KatanaHitbox hb)
    {
        if (hb == null || !hb.transform.IsChildOf(transform)) return;   // only this player's katana
        if (riposteThisAttack) return;          // charged sound already covers the strike

        bool isVertical = hb.cutType == EnemyDeathEffect.CutType.Vertical;
        AudioClip clip = isVertical ? verticalAttackHit : horizontalAttackHit;
        if (clip == null) return;

        if (stopSwingOnHit && swingSrc.isPlaying && swingSrc.clip != verticalAttackCharged
            && swingSrc.clip != horizontalAttackCharged)
            QuickFade(swingSrc);

        hitSrc.Stop();
        hitSrc.clip = clip;
        hitSrc.volume = hitVolume;
        float startAt = Mathf.Clamp(isVertical ? verticalHitStartAt : horizontalHitStartAt, 0f, clip.length - 0.01f);
        hitSrc.Play();
        if (startAt > 0f) hitSrc.time = startAt;   // skip the swing part of the Hit clip
        if (logSounds) Debug.Log($"[AttackAudio] {(isVertical ? "Vertical" : "Horizontal")} Attack Hit");
    }

    // ═════════════════════════════════════════════════════════
    private void Play(AudioSource src, AudioClip clip, float vol, string label)
    {
        if (clip == null) return;
        if (src == swingSrc && swingFade != null) { StopCoroutine(swingFade); swingFade = null; }
        src.Stop();
        src.clip = clip;
        src.volume = vol;
        src.Play();
        if (logSounds) Debug.Log($"[AttackAudio] {label}");
    }

    private void StartChargeSound()
    {
        if (perfectCharge == null && chargeStart == null) return;
        if (chargeFade != null) { StopCoroutine(chargeFade); chargeFade = null; }
        chargeSoundOn = true;
        chargeStartSrc.Stop(); chargeLoopSrc.Stop();
        chargeStartSrc.volume = chargeVolume; chargeLoopSrc.volume = chargeVolume;

        double now = AudioSettings.dspTime + 0.02;
        if (chargeStart != null)
        {
            chargeStartSrc.clip = chargeStart;
            chargeStartSrc.PlayScheduled(now);
            now += (double)chargeStart.samples / chargeStart.frequency;   // loop joins with no gap
        }
        if (perfectCharge != null)
        {
            chargeLoopSrc.clip = perfectCharge;
            chargeLoopSrc.PlayScheduled(now);
        }
        if (logSounds) Debug.Log("[AttackAudio] Perfect Charge");
    }

    private void FadeChargeSound()
    {
        chargeSoundOn = false;
        if (chargeFade != null) StopCoroutine(chargeFade);
        chargeFade = StartCoroutine(FadeOut(new[] { chargeStartSrc, chargeLoopSrc }, chargeFadeOut, chargeVolume));
    }

    private void StopChargeNow()
    {
        chargeSoundOn = false;
        if (chargeStartSrc) chargeStartSrc.Stop();
        if (chargeLoopSrc) chargeLoopSrc.Stop();
    }

    private void QuickFade(AudioSource src)
    {
        if (swingFade != null) StopCoroutine(swingFade);
        swingFade = StartCoroutine(FadeOut(new[] { src }, 0.03f, attackVolume));
    }

    private IEnumerator FadeOut(AudioSource[] srcs, float time, float restoreVolume)
    {
        float t = 0f;
        float[] v0 = new float[srcs.Length];
        for (int i = 0; i < srcs.Length; i++) v0[i] = srcs[i].volume;
        while (t < time)
        {
            t += Time.unscaledDeltaTime;          // works during hit-stop (timeScale 0)
            float k = 1f - Mathf.Clamp01(t / time);
            for (int i = 0; i < srcs.Length; i++) srcs[i].volume = v0[i] * k;
            yield return null;
        }
        foreach (var s in srcs) { s.Stop(); s.volume = restoreVolume; }
    }
}