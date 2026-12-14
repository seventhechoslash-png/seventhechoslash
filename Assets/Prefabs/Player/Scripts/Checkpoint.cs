using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Checkpoint.cs  –  Seventh Echo
///
/// Put this on an empty GameObject with a BoxCollider2D (Is Trigger = ON).
/// When the player walks through it, it becomes the active checkpoint.
/// "Restart from checkpoint" on the death screen respawns the player here.
///
/// SETUP
///   1. Create Empty → name it "Checkpoint_01" → place it on safe ground.
///   2. Add BoxCollider2D → tick Is Trigger → size it to cover the path
///      (tall enough that the player can't jump over it).
///   3. Add this component. Set "Order" (1, 2, 3...) in level order.
///   4. Optional: a child "Spawn Point" a little above the ground, and an
///      "Activated Visual" (glow, banner, particles) that turns on when reached.
///
/// Order stops backtracking from overwriting progress: touching checkpoint 1
/// after checkpoint 3 does nothing.
/// </summary>
[RequireComponent(typeof(Collider2D))]
public class Checkpoint : MonoBehaviour
{
    [Tooltip("Level order. Higher = further in the level. A lower checkpoint never overwrites a higher one.")]
    public int order = 1;

    [Tooltip("Where the player respawns. Empty = this object's position. Place it slightly above the ground.")]
    public Transform spawnPoint;

    [Header("Animation (optional)")]
    [Tooltip("Animator on the shrine sprite. Gets trigger 'Activate' when reached.")]
    public Animator animator;
    public string activateTrigger = "Activate";
    [Tooltip("State to jump straight to after a checkpoint respawn (skips the activation burst).")]
    public string litIdleState = "Idle";

    [Header("Feedback (optional)")]
    [Tooltip("Turned ON when this checkpoint becomes active (glow, banner, particles...).")]
    public GameObject activatedVisual;
    public AudioClip activateSound;
    [Range(0f, 1f)] public float activateVolume = 0.8f;

    public Vector3 SpawnPosition => spawnPoint != null ? spawnPoint.position : transform.position;

    void Reset()
    {
        Collider2D c = GetComponent<Collider2D>();
        if (c != null) c.isTrigger = true;
    }

    void Start()
    {
        // After a checkpoint respawn the scene reloads - show this one as lit if it's active.
        bool active = CheckpointData.HasCheckpoint
                   && CheckpointData.SceneName == SceneManager.GetActiveScene().name
                   && order <= CheckpointData.Order;
        if (activatedVisual != null) activatedVisual.SetActive(active);
        if (active && animator != null && !string.IsNullOrEmpty(litIdleState))
            animator.Play(litIdleState, 0, 0f);
    }

    void OnTriggerEnter2D(Collider2D other)
    {
        // Works whether the collider is on the player root or a child.
        PlayerHealth player = other.GetComponentInParent<PlayerHealth>();
        if (player == null || player.CurrentHealth <= 0) return;

        string scene = SceneManager.GetActiveScene().name;
        bool sameScene = CheckpointData.HasCheckpoint && CheckpointData.SceneName == scene;
        if (sameScene && order <= CheckpointData.Order) return;   // already here or further

        CheckpointData.Set(scene, order, SpawnPosition);

        if (activatedVisual != null) activatedVisual.SetActive(true);

        // Light burst from the player's belly (PlayerCheckpointFX on the Player root).
        PlayerCheckpointFX fx = player.GetComponent<PlayerCheckpointFX>();
        if (fx != null) fx.Play();

        if (animator != null && !string.IsNullOrEmpty(activateTrigger))
            animator.SetTrigger(activateTrigger);
        if (activateSound != null)
            AudioSource.PlayClipAtPoint(activateSound, Camera.main != null ? Camera.main.transform.position : transform.position, activateVolume);

        Debug.Log($"[Checkpoint] Reached '{name}' (order {order}) at {SpawnPosition}");
    }

    void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.3f, 1f, 0.5f, 0.9f);
        Gizmos.DrawWireSphere(SpawnPosition, 0.35f);
        Gizmos.DrawLine(SpawnPosition, SpawnPosition + Vector3.up * 1.5f);
    }
}

/// <summary>
/// The active checkpoint. Static, so it survives the scene reload on respawn.
/// Cleared by "Restart from beginning" and at the start of every Play session.
/// </summary>
public static class CheckpointData
{
    public static bool    HasCheckpoint { get; private set; }
    public static string  SceneName     { get; private set; }
    public static int     Order         { get; private set; }
    public static Vector3 Position      { get; private set; }

    public static void Set(string scene, int order, Vector3 position)
    {
        HasCheckpoint = true;
        SceneName     = scene;
        Order         = order;
        Position      = position;
    }

    public static void Clear()
    {
        HasCheckpoint = false;
        SceneName     = null;
        Order         = int.MinValue;
        Position      = Vector3.zero;
    }

    // Statics survive between Play sessions when Domain Reload is off
    // (Enter Play Mode Options). Reset so every Play starts fresh.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetOnPlay() => Clear();
}