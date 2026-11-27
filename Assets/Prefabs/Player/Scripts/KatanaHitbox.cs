using UnityEngine;

public class KatanaHitbox : MonoBehaviour
{
    /// <summary>
    /// Fired once per swing when this katana hitbox connects with an enemy.
    /// Used by PlayerAttackAudio to play the Hit sound. Arg = the hitbox (read cutType).
    /// </summary>
    public static event System.Action<KatanaHitbox> AnyHit;

    [Header("Cut Type")]
    [Tooltip("Horizontal for the F slash hitbox, Vertical for the V slash hitbox.")]
    public EnemyDeathEffect.CutType cutType = EnemyDeathEffect.CutType.Horizontal;

    [Header("Hit Stop")]
    [Tooltip("Freeze-frame duration when the katana connects (seconds, real time).")]
    public float hitStopDuration = 0.1f;
    [Tooltip("Only freeze once per swing so multi-frame overlap doesn't stack.")]
    public bool oneFreezePerSwing = true;

    private Collider2D hitCollider;
    private bool hasFrozenThisSwing = false;
    private bool hasHitThisSwing = false;

    private void Awake()
    {
        hitCollider = GetComponent<Collider2D>();
        if (hitCollider != null)
            hitCollider.enabled = false;
    }

    public void EnableHitbox()
    {
        hasFrozenThisSwing = false;
        hasHitThisSwing = false;
        if (hitCollider != null)
            hitCollider.enabled = true;
    }

    public void DisableHitbox()
    {
        if (hitCollider != null)
            hitCollider.enabled = false;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (hasHitThisSwing) return;

        bool hitSomething = false;

        // Stalker
        StalkerHealth stalker = other.GetComponent<StalkerHealth>();
        if (stalker != null)
        {
            stalker.TakeDamage(cutType);
            hitSomething = true;
        }

        // Prowler
        if (!hitSomething)
        {
            ProwlerAI prowler = other.GetComponent<ProwlerAI>();
            if (prowler != null)
            {
                prowler.TakeDamage(cutType);
                hitSomething = true;
            }
        }

        // Despair
        if (!hitSomething)
        {
            DespairAI despair = other.GetComponent<DespairAI>();
            if (despair != null)
            {
                despair.TakeDamage(cutType);
                hitSomething = true;
            }
        }

        if (hitSomething)
        {
            hasHitThisSwing = true;
            TriggerHitStop();
            AnyHit?.Invoke(this);
        }
    }

    private void OnTriggerStay2D(Collider2D other)
    {
        if (hasHitThisSwing) return;
        OnTriggerEnter2D(other);
    }

    private void TriggerHitStop()
    {
        if (oneFreezePerSwing && hasFrozenThisSwing) return;
        hasFrozenThisSwing = true;
        if (HitStop.Instance != null)
            HitStop.Instance.Freeze(hitStopDuration);
    }
}