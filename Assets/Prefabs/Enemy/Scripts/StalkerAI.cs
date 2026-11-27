using UnityEngine;
using System.Collections;

public class StalkerAI : MonoBehaviour
{
    [Header("References")]
    public Transform player;
    public Transform graphics;
    public Animator animator;
    public Transform targetPoint;
    public Transform[] eyePoints;
    public StalkerLaser[] lasers;

    [Header("Movement")]
    public float floatSpeed = 2f;
    public float floatDistance = 2.5f;
    public float floatHeight = 0.5f;
    public float floatFrequency = 1.5f;

    [Header("Detection")]
    public float detectionRange = 15f;

    [Header("Laser")]
    public float fireRate = 3f;
    public float chargeTime = 0.6f;
    public float trackTime = 0.5f;
    public float laserDuration = 0.05f;
    public int damage = 10;
    public GameObject hitEffectPrefab;

    [Header("Laser Audio")]
    [Tooltip("AudioSource on the Stalker root. Play On Awake OFF, Loop OFF.")]
    public AudioSource laserAudio;
    [Tooltip("The final laser attack sound (beam + blast).")]
    public AudioClip laserClip;
    [Tooltip("ON = the laser fires exactly when the blast is heard in the clip.")]
    public bool syncLaserToSound = true;
    [Tooltip("Second at which the blast happens inside the clip (2 for the Blast_2s file, 3 for Blast_3s).")]
    public float soundBlastTime = 2f;

    private float lastFireTime;
    private bool isFiring;
    private Vector3 startPos;
    private int direction = 1;
    private float randomOffset;
    private StalkerHealth health;
    private Coroutine laserRoutine;

    void Awake()
    {
        health = GetComponent<StalkerHealth>();
        if (laserAudio == null) laserAudio = GetComponent<AudioSource>();
    }

    void Start()
    {
        startPos = transform.position;
        randomOffset = Random.Range(0f, 100f);
        lastFireTime = -fireRate;
    }

    void Update()
    {
        if (player == null || graphics == null) return;

        // Dead Stalkers do nothing (and cut any laser + sound that is still running)
        if (health != null && health.IsDead)
        {
            CancelLaserAttack();
            return;
        }

        float distance = Vector2.Distance(
            new Vector2(transform.position.x, transform.position.y),
            new Vector2(player.position.x, player.position.y)
        );

        if (distance < detectionRange)
        {
            FacePlayer();

            if (!isFiring && Time.time > lastFireTime + fireRate)
            {
                laserRoutine = StartCoroutine(LaserSequence());
                lastFireTime = Time.time;
            }
        }
        else
        {
            FloatMovement();
            DisableAllLasers();
        }
    }

    // EnemyDeathEffect disables every MonoBehaviour on the Stalker when it dies.
    // Disabling a script does NOT stop its coroutines or its AudioSource, so without
    // this the laser could still fire (and the sound keep playing) after death.
    void OnDisable()
    {
        CancelLaserAttack();
    }

    void OnDestroy()
    {
        if (laserAudio != null) laserAudio.Stop();
    }

    /// <summary>Stops the laser attack instantly: coroutine, beams and sound.</summary>
    public void CancelLaserAttack()
    {
        if (laserRoutine != null)
        {
            StopCoroutine(laserRoutine);
            laserRoutine = null;
        }

        if (laserAudio != null && laserAudio.isPlaying)
            laserAudio.Stop();

        DisableAllLasers();
        isFiring = false;
    }

    void FloatMovement()
    {
        float variation = Mathf.Sin(Time.time * 0.8f + randomOffset) * 0.5f;
        float moveX = direction * (floatSpeed + variation) * Time.deltaTime;

        float time = Time.time + randomOffset;
        float waveY = Mathf.Sin(time * floatFrequency) * floatHeight * Time.deltaTime;

        float nextX = transform.position.x + moveX;
        if (Mathf.Abs(nextX - startPos.x) >= floatDistance)
        {
            direction *= -1;
            moveX = direction * (floatSpeed + variation) * Time.deltaTime;
        }

        transform.Translate(new Vector2(moveX, waveY));
        Flip(direction);
    }

    IEnumerator LaserSequence()
    {
        isFiring = true;

        // Start the sound together with the charge
        if (laserAudio != null && laserClip != null)
        {
            laserAudio.clip = laserClip;
            laserAudio.loop = false;
            laserAudio.Play();
        }

        // When synced, tracking lasts until the blast moment in the clip
        bool useSoundTiming = syncLaserToSound && laserAudio != null && laserClip != null;
        float trackDuration = useSoundTiming
            ? Mathf.Max(0f, soundBlastTime - chargeTime)
            : trackTime;

        // Phase 1 - Charge
        foreach (var l in lasers)
            if (l != null) l.StartCharging();

        float timer = 0f;
        while (timer < chargeTime)
        {
            for (int i = 0; i < lasers.Length; i++)
            {
                if (i >= eyePoints.Length || lasers[i] == null) continue;
                lasers[i].SetPositions(eyePoints[i].position, GetTargetPosition());
            }
            timer += Time.deltaTime;
            yield return null;
        }

        // Phase 2 - Tracking
        foreach (var l in lasers)
            if (l != null) l.StartFiring();

        timer = 0f;
        while (timer < trackDuration)
        {
            UpdateLasers(GetTargetPosition());
            timer += Time.deltaTime;
            yield return null;
        }

        // Safety: never deal damage if the Stalker died during the attack
        if (health != null && health.IsDead)
        {
            CancelLaserAttack();
            yield break;
        }

        // Phase 3 - Fire: check guard BEFORE applying damage
        Vector3 finalTarget = GetTargetPosition();
        UpdateLasers(finalTarget);

        // Check if player is guarding
        PlayerGuard guard = player.GetComponent<PlayerGuard>();
        bool blocked = guard != null && guard.TryBlockDamage(finalTarget, gameObject);

        if (!blocked)
        {
            PlayerHealth ph = player.GetComponent<PlayerHealth>();
            if (ph != null)
            {
                Vector2 hitDir = (player.position - transform.position).normalized;
                ph.TakeDamage(damage, hitDir);
            }

            if (hitEffectPrefab != null)
                Instantiate(hitEffectPrefab, finalTarget, Quaternion.identity);
        }

        yield return new WaitForSeconds(laserDuration);

        DisableAllLasers();
        isFiring = false;
        lastFireTime = Time.time;
        laserRoutine = null;
        // The blast tail of the sound keeps playing naturally after this point
    }

    Vector3 GetTargetPosition()
    {
        return targetPoint != null ? targetPoint.position : player.position;
    }

    void UpdateLasers(Vector3 target)
    {
        for (int i = 0; i < lasers.Length; i++)
        {
            if (i >= eyePoints.Length || lasers[i] == null) continue;
            lasers[i].SetPositions(eyePoints[i].position, target);
        }
    }

    void DisableAllLasers()
    {
        foreach (var l in lasers)
            if (l != null) l.StopLaser();
    }

    void FacePlayer()
    {
        float dir = player.position.x - transform.position.x;
        if (Mathf.Abs(dir) < 0.01f) return;
        Flip(Mathf.Sign(dir));
    }

    void Flip(float dir)
    {
        Vector3 s = graphics.localScale;
        s.x = Mathf.Abs(s.x) * (dir > 0 ? 1 : -1);
        graphics.localScale = s;
    }
}