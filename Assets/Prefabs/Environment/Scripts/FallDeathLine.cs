using UnityEngine;

/// <summary>
/// FallDeathLine.cs  –  Seventh Echo
///
/// ONE object handles fall deaths for the whole stacked stage - no kill boxes needed.
///
/// You mark the floor height of each row (Row 1 at the bottom ... Row 5 at the top).
/// The script remembers the HIGHEST row the player has landed on. If the player
/// then drops more than "Fall Margin" below that row, it's a fall death:
/// camera freezes and THE ECHO FADES appears (same as KillZone).
///
///   Row 3  ─────────────  ← highest row landed on
///          - - - - - - -  ← death line (Row 3 height - Fall Margin)
///   Row 2  ─────────────  ← falling back here = death
///
/// Progress only goes UP. Walking the staircase between rows is safe: a row
/// only counts as reached once the player is GROUNDED at (or near) its height.
///
/// SETUP
///   1. Create Empty → "FallDeathLine" → Add Component → Fall Death Line.
///   2. Create one empty child per row: "Row1", "Row2", ... Move each one's Y to
///      the walking surface of that row (X doesn't matter).
///   3. Drag them into "Rows" in order: bottom row first, top row last.
///   4. Assign the Player (or leave empty - it finds PlayerHealth).
///   Gizmos: white = row heights, red = the death line for each row.
/// </summary>
public class FallDeathLine : MonoBehaviour
{
    [Tooltip("Floor height marker for each row. Bottom row FIRST, top row LAST.")]
    public Transform[] rows;

    [Tooltip("How far below the current row the player may fall before dying. This is the 'a bit is okay' camera drop.")]
    public float fallMargin = 3f;

    [Tooltip("A row counts as reached when the player is grounded within this distance below its marker (uneven floating rocks).")]
    public float rowReachTolerance = 1f;

    [Tooltip("Leave empty to find the PlayerHealth in the scene.")]
    public PlayerHealth player;

    [Header("Gizmos")]
    public float gizmoWidth = 400f;

    [Header("Debug")]
    public bool logRowChanges = true;

    // ── Runtime ──
    private PlayerState state;
    private Collider2D  body;
    private int highestRow = 0;

    public int HighestRow => highestRow;
    public float CurrentDeathY => RowY(highestRow) - fallMargin;

    void Start()
    {
        if (player == null) player = FindAnyObjectByType<PlayerHealth>();
        if (player == null)
        {
            Debug.LogError("[FallDeathLine] No PlayerHealth found in the scene.", this);
            enabled = false;
            return;
        }
        if (rows == null || rows.Length == 0)
        {
            Debug.LogError("[FallDeathLine] No rows assigned.", this);
            enabled = false;
            return;
        }

        state = player.GetComponent<PlayerState>();
        body  = player.GetComponent<Collider2D>();

        // Respawned at a checkpoint on a higher row? Start from the row we're standing on.
        highestRow = RowForHeight(FeetY());
    }

    void LateUpdate()
    {
        if (player == null || player.CurrentHealth <= 0) return;

        float feet = FeetY();

        // ── Progress: only while grounded, only upward ──
        bool grounded = state == null || state.isGrounded;
        if (grounded)
        {
            int row = RowForHeight(feet);
            if (row > highestRow)
            {
                highestRow = row;
                if (logRowChanges)
                    Debug.Log($"[FallDeathLine] Reached row {highestRow + 1} - death line now Y {CurrentDeathY:F1}");
            }
        }

        // ── Death check ──
        if (feet < CurrentDeathY)
            player.KillByFall();
    }

    // Highest row whose marker the player's feet are at or above (with tolerance).
    private int RowForHeight(float feetY)
    {
        int best = 0;
        for (int i = 0; i < rows.Length; i++)
            if (rows[i] != null && feetY >= rows[i].position.y - rowReachTolerance)
                best = i;
        return best;
    }

    private float RowY(int i)
    {
        i = Mathf.Clamp(i, 0, rows.Length - 1);
        return rows[i] != null ? rows[i].position.y : 0f;
    }

    private float FeetY()
    {
        if (body != null && body.enabled) return body.bounds.min.y;
        return player.transform.position.y;
    }

    void OnDrawGizmos()
    {
        if (rows == null) return;
        float half = gizmoWidth * 0.5f;
        float cx   = transform.position.x;

        for (int i = 0; i < rows.Length; i++)
        {
            if (rows[i] == null) continue;
            float y = rows[i].position.y;

            Gizmos.color = new Color(1f, 1f, 1f, 0.8f);
            Gizmos.DrawLine(new Vector3(cx - half, y), new Vector3(cx + half, y));

            Gizmos.color = (Application.isPlaying && i == highestRow)
                ? new Color(1f, 0.1f, 0.1f, 1f)
                : new Color(1f, 0.2f, 0.2f, 0.35f);
            float d = y - fallMargin;
            Gizmos.DrawLine(new Vector3(cx - half, d), new Vector3(cx + half, d));
        }
    }
}