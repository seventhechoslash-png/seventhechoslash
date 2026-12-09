using UnityEngine;

/// <summary>
/// Stalker health pool.
///
/// NOTE: this class previously had no health at all — TakeDamage() went straight
/// to Die(), so any hit was fatal. It now holds a real pool so the parry counter
/// can damage without instantly killing.
///
/// Defaults are set so katanaDamage == maxHealth, preserving the original
/// one-hit-kill behaviour until you lower katanaDamage.
/// </summary>
public class StalkerHealth : MonoBehaviour
{
    [Header("Health")]
    public float maxHealth = 60f;
    [Tooltip("Damage per katana hit. Equal to maxHealth = one-hit kill (original behaviour).")]
    public float katanaDamage = 60f;

    [Header("Debug")]
    public bool logDamage = false;

    private float currentHealth;
    private bool isDead;
    private EnemyHitFlash hitFlash;   // silver hit-marker flash (auto-added)

    public float CurrentHealth => currentHealth;
    public bool IsDead => isDead;

    void Awake()
    {
        currentHealth = maxHealth;

        hitFlash = GetComponent<EnemyHitFlash>();
        if (hitFlash == null) hitFlash = gameObject.AddComponent<EnemyHitFlash>();
    }

    // Fallback when no cut type provided
    public void TakeDamage()
    {
        TakeDamage(EnemyDeathEffect.CutType.Horizontal);
    }

    /// <summary>Katana hit — deals katanaDamage.</summary>
    public void TakeDamage(EnemyDeathEffect.CutType cut)
    {
        TakeDamage(katanaDamage, cut);
    }

    /// <summary>Full damage entry point. Used by the katana and the parry counter.</summary>
    public void TakeDamage(float amount, EnemyDeathEffect.CutType cut)
    {
        if (isDead) return;

        currentHealth -= amount;

        if (logDamage)
            Debug.Log($"[Stalker] took {amount} — hp {currentHealth}/{maxHealth}");

        if (currentHealth <= 0f)
        {
            Die(cut);
            return;
        }

        if (hitFlash != null) hitFlash.Flash();
    }

    private void Die(EnemyDeathEffect.CutType cut)
    {
        if (isDead) return;
        isDead = true;

        // ── CURRENCY DROP ──────────────────────────────────────────
        GetComponent<EnemyDropper>()?.OnEnemyDeath();
        // ───────────────────────────────────────────────────────────

        EnemyDeathEffect effect = GetComponent<EnemyDeathEffect>();
        if (effect != null)
            effect.PlayDeath(cut);
        else
            Destroy(gameObject);
    }
}