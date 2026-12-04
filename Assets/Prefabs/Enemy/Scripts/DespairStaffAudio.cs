// ============================================================
//  DespairStaffAudio.cs  –  Seventh Echo
//
//  ONE component holds the wooden-staff sounds for EVERY Despair.
//  Put it once on the "Enemy" parent (or any object always in the scene).
//  DespairAI calls it - nothing to set up on each Despair.
//
//    Swing Clips : played when Despair starts an attack (misses / blocked)
//    Hit Clips   : played the moment the staff actually hits the player.
//                  Each hit clip starts at its own "Start At" time so it
//                  jumps straight to the wooden THOCK (the swing is already playing).
// ============================================================
using UnityEngine;

public class DespairStaffAudio : MonoBehaviour
{
    [System.Serializable]
    public class HitClip
    {
        public AudioClip clip;
        [Tooltip("Seconds into the clip where the wooden THOCK starts.\nStrike_Hit_01 = 0.37, Strike_Hit_02_Heavy = 0.48, Twirl_Strike_01 = 0.95")]
        public float startAt = 0.37f;
    }

    public static DespairStaffAudio Instance { get; private set; }

    [Header("Clips")]
    [Tooltip("Swing_Overhead_01, Swing_Sweep_01, Ground_Slam_01 ...")]
    public AudioClip[] swingClips;
    public HitClip[] hitClips;

    [Header("Playback")]
    [Range(0f, 1f)] public float volume = 0.85f;
    [Range(0f, 0.15f)] public float pitchVariation = 0.05f;
    [Tooltip("0 = same volume anywhere. 1 = positional (quieter when far away).")]
    [Range(0f, 1f)] public float spatialBlend = 0f;
    public UnityEngine.Audio.AudioMixerGroup mixerGroup;

    private int lastSwing = -1, lastHit = -1;

    void Awake()
    {
        if (Instance != null && Instance != this)
            Debug.LogWarning("[DespairStaffAudio] More than one in the scene - using the newest.");
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    // ── Called by DespairAI ──────────────────────────────────
    public static void PlaySwing(AudioSource src)
    {
        if (Instance == null || src == null) return;
        AudioClip c = Pick(Instance.swingClips, ref Instance.lastSwing);
        if (c == null) return;
        Instance.Setup(src);
        src.clip = c;
        src.Play();
    }

    public static void PlayHit(AudioSource src)
    {
        if (Instance == null || src == null || Instance.hitClips == null || Instance.hitClips.Length == 0) return;
        int i = Random.Range(0, Instance.hitClips.Length);
        if (Instance.hitClips.Length > 1 && i == Instance.lastHit) i = (i + 1) % Instance.hitClips.Length;
        Instance.lastHit = i;
        HitClip h = Instance.hitClips[i];
        if (h == null || h.clip == null) return;

        Instance.Setup(src);
        src.Stop();                       // replace the swing so you don't hear two swooshes
        src.clip = h.clip;
        src.Play();
        float at = Mathf.Clamp(h.startAt, 0f, h.clip.length - 0.01f);
        if (at > 0f) src.time = at;
    }

    public static void Stop(AudioSource src)
    {
        if (src != null && src.isPlaying) src.Stop();
    }

    // ─────────────────────────────────────────────────────────
    private void Setup(AudioSource src)
    {
        src.volume = volume;
        src.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
        src.spatialBlend = spatialBlend;
        if (mixerGroup != null) src.outputAudioMixerGroup = mixerGroup;
    }

    private static AudioClip Pick(AudioClip[] clips, ref int last)
    {
        if (clips == null || clips.Length == 0) return null;
        int i = Random.Range(0, clips.Length);
        if (clips.Length > 1 && i == last) i = (i + 1) % clips.Length;
        last = i;
        return clips[i];
    }
}