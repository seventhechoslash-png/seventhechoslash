using System.Collections;
using UnityEngine;

/// <summary>
/// HitStop.cs  –  Seventh Echo
/// Global hitstop / freeze-frame manager.
/// Call HitStop.Instance.Freeze(duration) to briefly pause the game on impact.
/// Uses unscaled time so the freeze itself isn't affected by timeScale.
///
/// FIX (lag / freezing on parry and combat):
///   The old version saved Time.fixedDeltaTime at the START of every freeze.
///   When a second freeze started while the first was still running
///   (parry freeze + katana hit freeze, riposte, etc.) it saved the
///   already-shrunk value (0.02 x 0.0001 = 0.000002) and "restored" THAT.
///   Physics then ran up to ~160,000 steps per frame, so the game lagged
///   and got worse with every overlapping hit.
///
///   Now the normal physics step is captured ONCE (from Project Settings)
///   and always restored to exactly that value. Overlapping freezes simply
///   extend the freeze. A broken step left over from before is repaired on load.
/// </summary>
public class HitStop : MonoBehaviour
{
    public static HitStop Instance { get; private set; }

    [Tooltip("Default freeze length if none is passed.")]
    public float defaultDuration = 0.1f;

    [Tooltip("How frozen time gets. 0 = full stop, 0.05 = extreme slow-mo.")]
    [Range(0f, 0.2f)]
    public float frozenTimeScale = 0f;

    [Tooltip("Your normal physics step (Project Settings > Time > Fixed Timestep). Used as the safe value to restore.")]
    public float normalFixedTimestep = 0.02f;

    [Tooltip("A freeze can never last longer than this (seconds, real time).")]
    public float maxFreezeDuration = 0.3f;

    private Coroutine running;
    private bool  isFrozen = false;
    private float freezeEndRealtime;
    private float baseFixedDeltaTime;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;

        // Capture the normal physics step ONCE. If something already left it
        // broken (tiny), fall back to the safe value.
        baseFixedDeltaTime = Time.fixedDeltaTime;
        if (baseFixedDeltaTime < 0.005f || baseFixedDeltaTime > 0.1f)
        {
            Debug.LogWarning($"[HitStop] Physics step was {baseFixedDeltaTime:F6} - repairing to {normalFixedTimestep}.");
            baseFixedDeltaTime = normalFixedTimestep;
        }

        RestoreTime();
    }

    /// <summary>Freeze for the default duration.</summary>
    public void Freeze()
    {
        Freeze(defaultDuration);
    }

    /// <summary>Freeze for a specific duration (seconds, real time).
    /// If already frozen, the freeze is extended (never stacked).</summary>
    public void Freeze(float duration)
    {
        if (!isActiveAndEnabled) return;
        duration = Mathf.Clamp(duration, 0f, maxFreezeDuration);
        if (duration <= 0f) return;

        float end = Time.realtimeSinceStartup + duration;
        if (end > freezeEndRealtime) freezeEndRealtime = end;

        if (running == null)
            running = StartCoroutine(DoFreeze());
    }

    private IEnumerator DoFreeze()
    {
        isFrozen = true;

        Time.timeScale = frozenTimeScale;
        // Keep the physics step proportional to time scale, ALWAYS based on
        // the captured normal step - never on the current (possibly frozen) value.
        Time.fixedDeltaTime = baseFixedDeltaTime * Mathf.Max(frozenTimeScale, 0.01f);

        // Wait in REAL time until the latest requested freeze end.
        while (Time.realtimeSinceStartup < freezeEndRealtime)
            yield return null;

        RestoreTime();
        running = null;
    }

    private void RestoreTime()
    {
        Time.timeScale      = 1f;
        Time.fixedDeltaTime = baseFixedDeltaTime;
        isFrozen            = false;
        freezeEndRealtime   = 0f;
    }

    void OnDisable()
    {
        // Safety: never leave the game frozen or with a broken physics step.
        if (Instance != this || baseFixedDeltaTime <= 0f) return;   // duplicate being destroyed
        if (running != null) { StopCoroutine(running); running = null; }
        if (isFrozen || !Mathf.Approximately(Time.fixedDeltaTime, baseFixedDeltaTime))
            RestoreTime();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }
}