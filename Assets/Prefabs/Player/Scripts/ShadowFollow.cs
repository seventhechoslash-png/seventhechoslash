using UnityEngine;

/// <summary>
/// Player ground shadow (Seventh Echo).
///
/// The shadow only lands on ground that is BELOW the player's feet.
/// Anything overhead (a SharpStone, a floating rock, a low ceiling) is
/// ignored, even if it is on the Ground layer. Previously the ray started
/// rayHeight above the player and took the FIRST thing it hit, so a stone
/// above the player's head grabbed the shadow.
/// </summary>
public class ShadowFollow : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Transform player;
    [SerializeField] private Rigidbody2D rb;
    [SerializeField] private LayerMask groundLayer;
    [SerializeField] private SpriteRenderer sr;
    [Tooltip("The player's body collider. Its bottom edge = the real feet.\nLeave empty to auto-find it on the player.")]
    [SerializeField] private Collider2D playerCollider;

    [Header("Shadow Settings")]
    [SerializeField] private float rayHeight = 5f;
    [Tooltip("A surface only counts as 'ground' if its top is at most this far ABOVE player.position.y.\n" +
             "Keeps the shadow off rocks overhead. Raise slightly if the player's pivot is above the feet.")]
    [SerializeField] private float feetTolerance = 0.25f;
    [Tooltip("Only near-flat, upward-facing surfaces count as ground (normal.y above this).")]
    [Range(0f, 1f)]
    [SerializeField] private float minGroundNormalY = 0.5f;
    [Tooltip("Logs what the ground ray hits when no valid ground is found.")]
    [SerializeField] private bool debugGround = false;
    [SerializeField] private float maxDistance = 2f;
    [SerializeField] private float shrinkAmount = 0.15f;
    [SerializeField] private float runStretch = 1.15f;
    [SerializeField] private float visibleAlpha = 0.65f;
    [SerializeField] private float fadeSpeed = 10f;

    [Header("Offsets")]
    [SerializeField] private float directionOffset = 0.15f;
    [SerializeField] private float shadowOffsetAmount = 0.15f;

    [Header("Landing Impact")]
    [SerializeField] private float impactScaleBoost = 1.25f;
    [SerializeField] private float impactRecoverSpeed = 8f;

    [Header("Moving Platform Smoothing")]
    [SerializeField] private float positionSmoothSpeed = 25f;

    [Header("Pose Shadow")]
    [Tooltip("How squashed the shadow is vertically. 0.12 = very flat.")]
    [SerializeField] private float poseScaleY = 0.13f;
    [Tooltip("The Graphics child transform of the player that holds the SpriteRenderer.")]
    [SerializeField] private Transform playerGraphics;

    private SpriteRenderer playerSprite;
    private Vector3 baseScale;
    private float currentAlpha;
    private bool wasGrounded;
    private float impactMultiplier = 1f;

    private Vector3 smoothedShadowPos;
    private bool shadowInitialized = false;

    private readonly RaycastHit2D[] rayBuf = new RaycastHit2D[12];
    private ContactFilter2D groundFilter;

    void Start()
    {
        baseScale = transform.localScale;
        currentAlpha = 0f;
        if (sr == null) sr = GetComponent<SpriteRenderer>();

        if (playerGraphics != null)
            playerSprite = playerGraphics.GetComponent<SpriteRenderer>();

        if (playerSprite == null && player != null)
        {
            Transform g = player.Find("Graphics");
            if (g != null) playerSprite = g.GetComponent<SpriteRenderer>();
        }

        if (playerSprite == null && player != null)
            playerSprite = player.GetComponentInChildren<SpriteRenderer>();

        if (playerCollider == null && player != null)
            playerCollider = player.GetComponent<Collider2D>();

        groundFilter = new ContactFilter2D();
        groundFilter.SetLayerMask(groundLayer);
        groundFilter.useTriggers = false;
    }

    /// <summary>
    /// Casts straight down at x and returns the highest valid ground surface
    /// that is at or below the player's feet. Overhead colliders are skipped.
    /// </summary>
    private RaycastHit2D GroundBelow(float x)
    {
        // Use the collider's bottom edge, NOT player.position (the pivot may
        // not be at the feet). The crouch collider keeps its bottom fixed.
        float feetY = playerCollider != null ? playerCollider.bounds.min.y : player.position.y;
        Vector2 origin = new Vector2(x, feetY + rayHeight);

        int n = Physics2D.Raycast(origin, Vector2.down, groundFilter, rayBuf, rayHeight * 2f);

        RaycastHit2D best = default;
        float bestY = float.NegativeInfinity;

        for (int i = 0; i < n; i++)
        {
            RaycastHit2D h = rayBuf[i];
            if (h.collider == null) continue;
            if (h.collider.transform.IsChildOf(player)) continue;        // never the player itself
            if (h.point.y > feetY + feetTolerance) continue;              // overhead -> ignore
            if (h.normal.y < minGroundNormalY) continue;                  // walls / undersides / ray started inside
            if (h.point.y > bestY) { best = h; bestY = h.point.y; }       // closest surface under the feet
        }

        if (debugGround && best.collider == null)
        {
            string list = "";
            for (int i = 0; i < n; i++)
                list += $" [{rayBuf[i].collider.name} y={rayBuf[i].point.y:F2} nY={rayBuf[i].normal.y:F2}]";
            Debug.Log($"[ShadowFollow] no ground under feetY={feetY:F2} at x={x:F2}. Hits:{(n == 0 ? " none" : list)}");
        }

        return best;
    }

    void LateUpdate()
    {
        // Mirror player's current sprite pose every frame.
        // Direction is handled by transform.localScale below — NOT flipX.
        if (playerSprite != null && playerSprite.sprite != null)
        {
            sr.sprite = playerSprite.sprite;
            sr.flipX  = false; // never use flipX — scale handles direction
            sr.color  = new Color(0f, 0f, 0f, currentAlpha);
        }

        RaycastHit2D centerHit = GroundBelow(player.position.x);

        bool isGrounded = false;

        if (centerHit.collider != null)
        {
            float distance = player.position.y - centerHit.point.y;

            if (distance <= maxDistance)
            {
                isGrounded = true;

                if (!wasGrounded && rb.linearVelocity.y <= 0f)
                    impactMultiplier = impactScaleBoost;

                float dir = Mathf.Sign(rb.linearVelocity.x);
                float dynamicOffset = Mathf.Abs(rb.linearVelocity.x) > 0.1f ? dir * directionOffset : 0f;
                float behindOffset  = -dir * shadowOffsetAmount;

                Vector3 targetPos = new Vector3(
                    player.position.x + dynamicOffset + behindOffset,
                    centerHit.point.y + 0.02f,
                    0f
                );

                if (!shadowInitialized)
                {
                    smoothedShadowPos  = targetPos;
                    shadowInitialized  = true;
                }

                smoothedShadowPos = Vector3.Lerp(
                    smoothedShadowPos,
                    targetPos,
                    Time.deltaTime * positionSmoothSpeed
                );

                transform.position = smoothedShadowPos;
                transform.rotation = Quaternion.identity;

                float t           = Mathf.Clamp01(distance / maxDistance);
                float scaleFactor = Mathf.Lerp(1f, 1f - shrinkAmount, t);
                float speed       = Mathf.Abs(rb.linearVelocity.x);
                float stretch     = Mathf.Lerp(1f, runStretch, speed / 6f);

                float playerWorldScaleX = playerSprite != null
                    ? playerSprite.transform.lossyScale.x
                    : baseScale.x;

                float finalScaleX = Mathf.Abs(playerWorldScaleX) * scaleFactor * stretch * impactMultiplier;
                float finalScaleY = Mathf.Abs(playerWorldScaleX) * poseScaleY * impactMultiplier;

                // SINGLE flip method — read facing from Graphics scale sign
                float facingDir = playerGraphics != null && playerGraphics.lossyScale.x < 0f ? -1f : 1f;

                transform.localScale = new Vector3(
                    finalScaleX * facingDir,
                    finalScaleY,
                    1f
                );

                float halfWidth = Mathf.Abs(playerWorldScaleX) * 0.5f;
                RaycastHit2D leftHit  = GroundBelow(player.position.x - halfWidth);
                RaycastHit2D rightHit = GroundBelow(player.position.x + halfWidth);

                float support = 0f;
                if (leftHit.collider != null) support += 0.5f;
                if (rightHit.collider != null) support += 0.5f;

                currentAlpha = Mathf.Lerp(currentAlpha, visibleAlpha * support, Time.deltaTime * fadeSpeed);
            }
        }

        if (!isGrounded)
        {
            shadowInitialized = false;
            FadeOut();
        }

        impactMultiplier = Mathf.Lerp(impactMultiplier, 1f, Time.deltaTime * impactRecoverSpeed);
        wasGrounded      = isGrounded;
    }

    void FadeOut()
    {
        currentAlpha = Mathf.Lerp(currentAlpha, 0f, Time.deltaTime * fadeSpeed);
        SetAlpha(currentAlpha);
    }

    void SetAlpha(float a)
    {
        if (sr == null) return;
        Color c = sr.color;
        c.a     = a;
        sr.color = c;
    }
}