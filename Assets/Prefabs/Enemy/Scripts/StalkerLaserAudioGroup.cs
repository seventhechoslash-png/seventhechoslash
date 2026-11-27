using UnityEngine;

/// <summary>
/// Put this ONCE on the parent "STALKER" object.
/// At game start it gives every Stalker underneath it (any depth) the laser sound:
/// adds/configures an AudioSource on each Stalker and fills in StalkerAI's audio fields.
/// Stalkers you add under the parent later are picked up automatically.
/// </summary>
[DefaultExecutionOrder(-100)]   // runs before the Stalkers' own scripts
public class StalkerLaserAudioGroup : MonoBehaviour
{
    [Header("Laser Sound for ALL child Stalkers")]
    public AudioClip laserClip;
    [Tooltip("Second at which the blast happens inside the clip (2 for Blast_2s, 3 for Blast_3s).")]
    public float soundBlastTime = 2f;
    public bool syncLaserToSound = true;

    [Header("AudioSource settings")]
    [Range(0f, 1f)] public float volume = 0.8f;
    [Tooltip("0 = plain 2D (same volume everywhere). 1 = fully positional (quieter when far away).")]
    [Range(0f, 1f)] public float spatialBlend = 0f;
    [Tooltip("Optional: route the laser through an Audio Mixer group (e.g. SFX).")]
    public UnityEngine.Audio.AudioMixerGroup mixerGroup;

    void Awake()
    {
        StalkerAI[] stalkers = GetComponentsInChildren<StalkerAI>(true); // true = include inactive ones
        foreach (StalkerAI ai in stalkers)
        {
            AudioSource src = ai.laserAudio != null ? ai.laserAudio : ai.GetComponent<AudioSource>();
            if (src == null) src = ai.gameObject.AddComponent<AudioSource>();

            src.playOnAwake = false;
            src.loop = false;
            src.volume = volume;
            src.spatialBlend = spatialBlend;
            if (mixerGroup != null) src.outputAudioMixerGroup = mixerGroup;

            ai.laserAudio = src;
            ai.laserClip = laserClip;
            ai.soundBlastTime = soundBlastTime;
            ai.syncLaserToSound = syncLaserToSound;
        }

        Debug.Log($"[StalkerLaserAudioGroup] Laser sound assigned to {stalkers.Length} Stalker(s).");
    }
}