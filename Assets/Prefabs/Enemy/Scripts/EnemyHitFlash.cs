using UnityEngine;

// ============================================================
//  EnemyHitFlash.cs  –  Seventh Echo
//
//  Silver/white "hit marker" flash for any enemy.
//
//  HOW IT WORKS
//  - Creates a child "HitFlashOverlay" SpriteRenderer under the
//    enemy's Graphics sprite. Every frame of a flash it copies the
//    current animation sprite, flip and sorting, and draws it as a
//    solid silver silhouette (SpriteHitFlash shader) on top.
//  - The enemy's own sprite, material, 2D lighting and the death
//    effect are never touched, so nothing else can break.
//  - Uses real time, so the flash is still visible and the same
//    length during HitStop (Time.timeScale = 0).
//
//  SETUP: none per enemy. ProwlerAI, StalkerHealth and DespairAI add
//  this component automatically in Awake/Start and call Flash() on
//  every non-fatal hit. Add it by hand only if you want to tune one
//  enemy's values in the Inspector.
//
//  REQUIRES: Assets/Resources/Shaders/SpriteHitFlash.shader
// ============================================================
[DisallowMultipleComponent]
public class EnemyHitFlash : MonoBehaviour
{
    private const string ShaderName = "SeventhEcho/Sprite Hit Flash";

    [Header("Look")]
    [Tooltip("Silhouette colour. Slightly cool white reads as polished silver.")]
    public Color flashColor = new Color(0.90f, 0.94f, 1f, 1f);

    [Tooltip("Brightness multiplier. Values above 1 only glow if Bloom is active on your camera's Volume.")]
    [Range(1f, 4f)] public float intensity = 1.5f;

    [Tooltip("How opaque the silhouette is at its peak (1 = fully white body).")]
    [Range(0f, 1f)] public float peakOpacity = 1f;

    [Header("Timing (real seconds, ignores HitStop)")]
    [Tooltip("Time the body stays fully silver.")]
    public float holdTime = 0.05f;
    [Tooltip("Time to fade back to normal after the hold.")]
    public float fadeTime = 0.09f;

    [Header("Advanced")]
    [Tooltip("Optional. Leave empty to auto-find the SpriteRenderer on the 'Graphics' child.")]
    public SpriteRenderer sourceRenderer;
    [Tooltip("Sorting order added on top of the enemy sprite so the flash draws above it.")]
    public int sortingOrderOffset = 1;

    private SpriteRenderer overlay;
    private Material       flashMat;
    private float          timer = -1f;   // < 0 = not flashing
    private static readonly int FlashColorId = Shader.PropertyToID("_FlashColor");

    void Awake()
    {
        if (sourceRenderer == null)
        {
            Transform g = transform.Find("Graphics");
            if (g != null) sourceRenderer = g.GetComponent<SpriteRenderer>();
        }
        if (sourceRenderer == null) sourceRenderer = GetComponentInChildren<SpriteRenderer>();

        if (sourceRenderer == null)
        {
            Debug.LogWarning($"[EnemyHitFlash] No SpriteRenderer found on {name}. Flash disabled.");
            enabled = false;
            return;
        }

        Shader sh = Shader.Find(ShaderName);
        if (sh == null)
        {
            Debug.LogError($"[EnemyHitFlash] Shader '{ShaderName}' not found. " +
                           "Put SpriteHitFlash.shader in Assets/Resources/Shaders/.");
            enabled = false;
            return;
        }

        flashMat = new Material(sh) { name = "HitFlash (Instance)" };
        ApplyColor();

        var go = new GameObject("HitFlashOverlay");
        go.transform.SetParent(sourceRenderer.transform, false);   // inherits position, scale and facing
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale    = Vector3.one;

        overlay = go.AddComponent<SpriteRenderer>();
        overlay.sharedMaterial = flashMat;
        overlay.enabled        = false;
    }

    /// <summary>Trigger the silver flash. Safe to call repeatedly (restarts it).</summary>
    public void Flash()
    {
        if (!isActiveAndEnabled || overlay == null) return;
        timer = 0f;
        SyncToSource();
        overlay.color   = new Color(1f, 1f, 1f, peakOpacity);
        overlay.enabled = true;
    }

    void LateUpdate()
    {
        if (timer < 0f || overlay == null) return;

        // Enemy sprite hidden (death effect, despawn) -> stop at once.
        if (sourceRenderer == null || !sourceRenderer.enabled || !sourceRenderer.gameObject.activeInHierarchy)
        {
            Hide();
            return;
        }

        timer += Time.unscaledDeltaTime;

        float a;
        if (timer <= holdTime)
        {
            a = 1f;
        }
        else
        {
            float t = fadeTime > 0f ? (timer - holdTime) / fadeTime : 1f;
            if (t >= 1f) { Hide(); return; }
            a = 1f - t;
            a *= a;   // ease-out: drops quickly, short soft tail
        }

        SyncToSource();   // follows the animation frame while it fades
        overlay.color = new Color(1f, 1f, 1f, a * peakOpacity);
    }

    private void SyncToSource()
    {
        overlay.sprite          = sourceRenderer.sprite;
        overlay.flipX           = sourceRenderer.flipX;
        overlay.flipY           = sourceRenderer.flipY;
        overlay.drawMode        = sourceRenderer.drawMode;
        overlay.size            = sourceRenderer.size;
        overlay.sortingLayerID  = sourceRenderer.sortingLayerID;
        overlay.sortingOrder    = sourceRenderer.sortingOrder + sortingOrderOffset;
        overlay.maskInteraction = sourceRenderer.maskInteraction;
    }

    private void Hide()
    {
        timer = -1f;
        if (overlay != null) overlay.enabled = false;
    }

    private void ApplyColor()
    {
        if (flashMat == null) return;
        Color c = flashColor * intensity;
        c.a = 1f;
        flashMat.SetColor(FlashColorId, c);
    }

    // EnemyDeathEffect disables every script on the enemy -> hide the overlay.
    void OnDisable() => Hide();

    void OnDestroy()
    {
        if (flashMat != null) Destroy(flashMat);
    }

#if UNITY_EDITOR
    // Live-tune colour/intensity in Play Mode.
    void OnValidate() => ApplyColor();

    [ContextMenu("Test Flash")]
    private void TestFlash() => Flash();
#endif
}
