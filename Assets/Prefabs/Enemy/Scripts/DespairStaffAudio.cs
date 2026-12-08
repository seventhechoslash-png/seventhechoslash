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
//    Block Clips : played when Despair BLOCKS the player's katana with the staff
//                  (the block roll succeeds, or a hit lands during the block pose).
// ============================================================
using UnityEngine;
using System.Collections.Generic;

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
    [Tooltip("Played when Despair blocks a katana hit with the staff. Add 2-3 takes for variety.")]
    public AudioClip[] blockClips;

    [Header("Block Playback")]
    [Range(0f, 1f)] public float blockVolume = 0.9f;
    [Tooltip("Ignore another block sound on the same Despair within this time (seconds).")]
    public float blockSoundCooldown = 0.08f;
    [Tooltip("Automatically skip the silent part at the start of each block clip, so the clang lands on the same frame as the block.\nNeeds the clip's Load Type = Decompress On Load.")]
    public bool autoSkipLeadingSilence = true;
    [Tooltip("Volume (0-1) treated as 'the sound has started'. Raise if it still starts late, lower if it cuts the attack.")]
    [Range(0.005f, 0.3f)] public float silenceThreshold = 0.03f;
    [Tooltip("Extra seconds to skip at the start of every block clip (added after the auto-skip). Use this if auto-skip can't read the clip.")]
    public float blockStartAt = 0f;
    [Tooltip("Print how much silence was skipped for each block clip (first time it plays).")]
    public bool logBlockTiming = true;

    [Header("Playback")]
    [Range(0f, 1f)] public float volume = 0.85f;
    [Range(0f, 0.15f)] public float pitchVariation = 0.05f;
    [Tooltip("0 = same volume anywhere. 1 = positional (quieter when far away).")]
    [Range(0f, 1f)] public float spatialBlend = 0f;
    public UnityEngine.Audio.AudioMixerGroup mixerGroup;

    private int lastSwing = -1, lastHit = -1, lastBlock = -1;
    private static readonly Dictionary<AudioClip, float> leadInCache = new Dictionary<AudioClip, float>();

    void Awake()
    {
        if (Instance != null && Instance != this)
            Debug.LogWarning("[DespairStaffAudio] More than one in the scene - using the newest.");
        Instance = this;

        // Load the block clips now and measure their lead-in silence up front,
        // so the very first block isn't delayed by loading.
        if (blockClips != null)
            foreach (AudioClip c in blockClips)
                if (c != null) { c.LoadAudioData(); LeadIn(c); }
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

    // Staff blocks the katana. Replaces any swing on this Despair's source.
    public static void PlayBlock(AudioSource src)
    {
        if (src == null) return;
        if (Instance == null) { Stop(src); return; }   // no audio setup: still cut the swing

        // Rapid hits into the block pose: don't restart the clang every frame.
        if (src.isPlaying && src.clip != null && IsBlockClip(src.clip) &&
            src.time < Instance.blockSoundCooldown) return;

        AudioClip c = Pick(Instance.blockClips, ref Instance.lastBlock);
        if (c == null) { Stop(src); return; }          // no block clip yet: behave as before

        Instance.Setup(src);
        src.volume = Instance.blockVolume;
        src.Stop();
        src.clip = c;
        src.Play();

        // Jump past the silent lead-in so the clang is in sync with the block.
        float at = Mathf.Clamp(LeadIn(c) + Instance.blockStartAt, 0f, c.length - 0.01f);
        if (at > 0f) src.time = at;
    }

    // Seconds of near-silence at the start of a clip (cached per clip).
    private static float LeadIn(AudioClip c)
    {
        if (c == null || Instance == null || !Instance.autoSkipLeadingSilence) return 0f;
        if (leadInCache.TryGetValue(c, out float cached)) return cached;

        // Not loaded yet: don't cache, try again next time.
        if (c.loadState != AudioDataLoadState.Loaded) return 0f;

        float result = 0f;
        int channels = Mathf.Max(1, c.channels);
        int frames   = Mathf.Min(c.samples, c.frequency * 2);   // scan the first 2 seconds at most

        if (frames > 0)
        {
            float[] data = new float[frames * channels];
            bool ok = false;
            try { ok = c.GetData(data, 0); } catch { ok = false; }

            if (ok)
            {
                for (int i = 0; i < data.Length; i++)
                {
                    if (Mathf.Abs(data[i]) >= Instance.silenceThreshold)
                    {
                        // Start a hair early so the attack transient isn't clipped.
                        result = Mathf.Max(0f, (float)(i / channels) / c.frequency - 0.005f);
                        break;
                    }
                }
                if (Instance.logBlockTiming)
                    Debug.Log($"[DespairStaffAudio] Block clip '{c.name}': skipping {result * 1000f:F0} ms of silence at the start.");
            }
            else if (Instance.logBlockTiming)
            {
                Debug.LogWarning($"[DespairStaffAudio] Can't read '{c.name}' to auto-skip silence. " +
                                 "Set its Load Type to 'Decompress On Load' (and Apply), or set Block Start At by hand.");
            }
        }

        leadInCache[c] = result;
        return result;
    }

    private static bool IsBlockClip(AudioClip c)
    {
        if (Instance.blockClips == null) return false;
        foreach (AudioClip b in Instance.blockClips) if (b == c) return true;
        return false;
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
        if (clips[i] != null) return clips[i];
        foreach (AudioClip c in clips) if (c != null) return c;   // skip empty slots
        return null;
    }
}