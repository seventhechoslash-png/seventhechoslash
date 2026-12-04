// ============================================================
//  EnemyDeathAudio.cs  –  Seventh Echo
//
//  ONE component in the scene plays the electric death sound for
//  EVERY enemy (Stalker, Prowler, Despair) - EnemyDeathEffect calls it.
//  No need to set anything up on each enemy.
//
//  SETUP
//    1. Put this on any object that is always in the scene
//       (e.g. the Player, or an empty "Audio" GameObject).
//    2. Drag the death clips into Death Clips.
//    3. Replace EnemyDeathEffect.cs with the version that calls
//       EnemyDeathAudio.PlayAt(...).
//
//  The sound plays from its own temporary object, so it keeps playing
//  even while the enemy is being destroyed.
// ============================================================
using UnityEngine;

public class EnemyDeathAudio : MonoBehaviour
{
    public static EnemyDeathAudio Instance { get; private set; }

    [Tooltip("One is picked at random each kill (never the same one twice in a row).")]
    public AudioClip[] deathClips;
    [Range(0f, 1f)] public float volume = 0.9f;
    [Tooltip("Small random pitch change so repeated kills don't sound identical.")]
    [Range(0f, 0.15f)] public float pitchVariation = 0.05f;
    [Tooltip("0 = same volume anywhere on screen. 1 = positional (quieter when far away).")]
    [Range(0f, 1f)] public float spatialBlend = 0f;
    [Tooltip("Optional: route through an Audio Mixer group (e.g. SFX).")]
    public UnityEngine.Audio.AudioMixerGroup mixerGroup;

    private int lastIndex = -1;

    void Awake()
    {
        if (Instance != null && Instance != this)
            Debug.LogWarning("[EnemyDeathAudio] More than one in the scene - using the newest.");
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>Called by EnemyDeathEffect when an enemy dies.</summary>
    public static void PlayAt(Vector3 position)
    {
        if (Instance != null) Instance.Play(position);
    }

    private void Play(Vector3 position)
    {
        if (deathClips == null || deathClips.Length == 0) return;

        int i = Random.Range(0, deathClips.Length);
        if (deathClips.Length > 1 && i == lastIndex) i = (i + 1) % deathClips.Length;
        lastIndex = i;
        AudioClip clip = deathClips[i];
        if (clip == null) return;

        GameObject go = new GameObject("EnemyDeathSound");
        go.transform.position = position;
        AudioSource src = go.AddComponent<AudioSource>();
        src.clip = clip;
        src.volume = volume;
        src.pitch = 1f + Random.Range(-pitchVariation, pitchVariation);
        src.spatialBlend = spatialBlend;
        if (mixerGroup != null) src.outputAudioMixerGroup = mixerGroup;
        src.Play();
        Destroy(go, clip.length / Mathf.Max(0.01f, src.pitch) + 0.1f);
    }
}