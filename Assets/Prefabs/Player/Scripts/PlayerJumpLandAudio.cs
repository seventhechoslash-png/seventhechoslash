// ============================================================
//  PlayerJumpLandAudio.cs  –  Seventh Echo
//
//  Plays a sound when the player JUMPS and when the player LANDS.
//  Stand-alone: it only READS PlayerState / Rigidbody2D, so it never
//  changes PlayerMovement, physics or gravityScale.
//
//  DETECTION
//    • JUMP  = PlayerState.didJump switches false -> true
//              (PlayerMovement.HandleJump sets it the moment a jump fires).
//              Walking or dashing off a ledge is NOT a jump - no sound.
//    • LAND  = PlayerState.isGrounded switches false -> true after the
//              player has been in the air for at least Min Air Time AND
//              was falling at least Min Land Speed. Tiny bumps, slope
//              seams and coyote-time flickers stay silent.
//    • Landing volume scales with how hard the player hit the ground:
//      a small hop is soft, a long drop is full volume.
//
//  SETUP
//    1. Put this on the Player ROOT (same object as PlayerMovement,
//       PlayerState and Rigidbody2D).
//    2. Drag "Perfect Land" into Land Sound.
//       (Optional) drag a jump clip into Jump Sound - or Perfect Land
//       too if you want the same sound on both.
//    3. Press Play. With Log Events on, the Console prints
//       "[JumpLandAudio] JUMP" / "LAND (fall speed X)".
// ============================================================
using UnityEngine;
using UnityEngine.Audio;

[DefaultExecutionOrder(100)]   // runs after PlayerMovement has updated PlayerState
public class PlayerJumpLandAudio : MonoBehaviour
{
    [Header("Clips")]
    [Tooltip("Played the moment a jump fires. Leave empty for no jump sound.")]
    public AudioClip jumpSound;
    [Range(0f, 1f)] public float jumpVolume = 0.7f;

    [Tooltip("Played when the player touches the ground after being airborne (Perfect Land).")]
    public AudioClip landSound;
    [Range(0f, 1f)] public float landVolume = 1f;

    [Header("Landing Filter")]
    [Tooltip("Must have been in the air at least this long (seconds).")]
    public float minAirTime = 0.12f;
    [Tooltip("Must have been falling at least this fast (units/sec).")]
    public float minLandSpeed = 4f;
    [Tooltip("Fall speed that gives FULL landing volume. Slower = quieter.")]
    public float fullVolumeFallSpeed = 25f;
    [Tooltip("Quietest a valid landing can be (fraction of Land Volume).")]
    [Range(0f, 1f)] public float minLandVolumeScale = 0.45f;
    [Tooltip("Ignore a second landing sound within this time (seconds).")]
    public float landCooldown = 0.15f;

    [Header("Variation")]
    [Tooltip("Random pitch range so repeats don't sound identical.")]
    public Vector2 pitchRange = new Vector2(0.95f, 1.05f);

    [Header("Output")]
    [Tooltip("Optional: your SFX mixer group.")]
    public AudioMixerGroup mixerGroup;

    [Header("Debug")]
    public bool logEvents = false;

    // ── Internals ──
    private PlayerState state;
    private Rigidbody2D rb;
    private AudioSource src;

    private bool  prevGrounded = true;
    private bool  prevDidJump;
    private float airTime;
    private float maxFallSpeed;
    private float lastLandTime = -999f;

    private void Awake()
    {
        state = GetComponent<PlayerState>();
        rb    = GetComponent<Rigidbody2D>();

        if (state == null) Debug.LogWarning("[JumpLandAudio] No PlayerState on this object - put it on the Player root.");
        if (rb    == null) Debug.LogWarning("[JumpLandAudio] No Rigidbody2D on this object - put it on the Player root.");

        src = gameObject.AddComponent<AudioSource>();
        src.playOnAwake  = false;
        src.loop         = false;
        src.spatialBlend = 0f;    // 2D, same as the rest of the project
        src.dopplerLevel = 0f;
        if (mixerGroup != null) src.outputAudioMixerGroup = mixerGroup;
    }

    private void Start()
    {
        if (state != null)
        {
            prevGrounded = state.isGrounded;
            prevDidJump  = state.didJump;
        }
    }

    // PlayerMovement updates grounding and jumping in FixedUpdate,
    // so we watch for the changes there too (after it, see execution order).
    private void FixedUpdate()
    {
        if (state == null || rb == null) return;

        bool grounded = state.isGrounded;
        bool didJump  = state.didJump;

        // ── JUMP ──
        if (didJump && !prevDidJump)
        {
            Play(jumpSound, jumpVolume);
            if (logEvents) Debug.Log("[JumpLandAudio] JUMP");

            airTime      = 0f;
            maxFallSpeed = 0f;
        }

        // ── AIRBORNE: track time and hardest fall speed ──
        if (!grounded)
        {
            airTime += Time.fixedDeltaTime;
            float fall = -rb.linearVelocity.y;
            if (fall > maxFallSpeed) maxFallSpeed = fall;
        }

        // ── LAND ──
        if (grounded && !prevGrounded)
        {
            bool longEnough = airTime >= minAirTime;
            bool hardEnough = maxFallSpeed >= minLandSpeed;
            bool cooled     = Time.time - lastLandTime >= landCooldown;

            if (longEnough && hardEnough && cooled)
            {
                float t     = Mathf.InverseLerp(minLandSpeed, Mathf.Max(minLandSpeed + 0.01f, fullVolumeFallSpeed), maxFallSpeed);
                float scale = Mathf.Lerp(minLandVolumeScale, 1f, t);

                Play(landSound, landVolume * scale);
                lastLandTime = Time.time;

                if (logEvents) Debug.Log($"[JumpLandAudio] LAND (fall speed {maxFallSpeed:F1}, volume x{scale:F2})");
            }

            airTime      = 0f;
            maxFallSpeed = 0f;
        }

        if (grounded) { airTime = 0f; maxFallSpeed = 0f; }

        prevGrounded = grounded;
        prevDidJump  = didJump;
    }

    private void Play(AudioClip clip, float volume)
    {
        if (clip == null || src == null) return;

        float lo = Mathf.Min(pitchRange.x, pitchRange.y);
        float hi = Mathf.Max(pitchRange.x, pitchRange.y);
        src.pitch = Random.Range(lo, hi);
        src.PlayOneShot(clip, volume);
    }
}