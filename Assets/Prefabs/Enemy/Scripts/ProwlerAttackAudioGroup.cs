using UnityEngine;
using UnityEngine.Audio;

/// <summary>
/// ProwlerAttackAudioGroup.cs  –  Seventh Echo
///
/// Put this ONCE on the parent "Enemy" object.
/// At game start it gives EVERY Prowler underneath it (any depth, including
/// inactive ones) the attack sound: adds a dedicated AudioSource to each
/// Prowler and fills in ProwlerAI's attack-sound fields.
/// Prowlers you add under the parent later are picked up automatically.
/// Same pattern as StalkerLaserAudioGroup.
/// </summary>
[DefaultExecutionOrder(-100)]   // runs before the Prowlers' own scripts
public class ProwlerAttackAudioGroup : MonoBehaviour
{
    [Header("Attack Sound for ALL child Prowlers")]
    public AudioClip attackClip;
    [Range(0f, 1f)] public float volume = 0.8f;
    [Tooltip("Seconds after the attack starts before the sound plays.\n0 = with the wind-up, 0.2 = exactly when the leap begins.")]
    public float attackSoundDelay = 0f;
    [Tooltip("Random pitch range so repeated attacks don't sound identical.")]
    public Vector2 pitchRange = new Vector2(0.95f, 1.05f);
    [Tooltip("Cut the sound off if the Prowler is hit or killed mid-attack.")]
    public bool stopSoundWhenInterrupted = true;

    [Header("AudioSource settings")]
    [Tooltip("0 = plain 2D (same volume everywhere). 1 = fully positional.")]
    [Range(0f, 1f)] public float spatialBlend = 0f;
    [Tooltip("Optional: route through an Audio Mixer group (e.g. SFX).")]
    public AudioMixerGroup mixerGroup;

    void Awake()
    {
        ProwlerAI[] prowlers = GetComponentsInChildren<ProwlerAI>(true);
        foreach (ProwlerAI ai in prowlers)
        {
            AudioSource src = ai.attackAudio;
            if (src == null) src = ai.gameObject.AddComponent<AudioSource>();

            src.playOnAwake  = false;
            src.loop         = false;
            src.spatialBlend = spatialBlend;
            src.dopplerLevel = 0f;
            if (mixerGroup != null) src.outputAudioMixerGroup = mixerGroup;

            ai.attackAudio              = src;
            ai.attackClip               = attackClip;
            ai.attackVolume             = volume;
            ai.attackSoundDelay         = attackSoundDelay;
            ai.attackPitchRange         = pitchRange;
            ai.stopSoundWhenInterrupted = stopSoundWhenInterrupted;
        }

        Debug.Log($"[ProwlerAttackAudioGroup] Attack sound assigned to {prowlers.Length} Prowler(s).");
    }
}