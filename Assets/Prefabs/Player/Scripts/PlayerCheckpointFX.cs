using System.Collections;
using UnityEngine;

/// <summary>
/// PlayerCheckpointFX.cs  –  Seventh Echo
///
/// The "checkpoint reached" burst. Light starts at the player's belly and
/// spreads outward in circles, then fades:
///   1. Core flash  - a bright soft light swells at the belly and fades.
///   2. Shockwave   - a sharp ring of light expands outward and thins out.
///   3. Echo ring   - a second, softer ring follows a moment later (the "echo").
///   4. Motes       - small sparks fly out in a circle and fade.
///   5. Body flash  - the player sprite briefly glows cyan.
///
/// Everything is generated in code - no sprites or prefabs needed.
///
/// SETUP
///   • Add this to the Player ROOT.
///   • Checkpoint.cs calls Play() automatically the FIRST time each checkpoint is reached.
///   • Recommended: drag a material using "Universal Render Pipeline/2D/Sprite-Unlit-Default"
///     into "Fx Material" so the light stays bright in dark areas and is always
///     included in builds. Left empty, the script looks that shader up itself.
/// </summary>
[DisallowMultipleComponent]
public class PlayerCheckpointFX : MonoBehaviour
{
    [Header("Origin")]
    [Tooltip("Where the light starts. Empty = finds Graphics/ChestPoint, else the player position.")]
    public Transform origin;
    [Tooltip("Offset from the origin. Negative Y moves it from chest down to the belly.")]
    public Vector2 originOffset = new Vector2(0f, -0.3f);

    [Header("Look")]
    public Color lightColor = new Color(0.55f, 0.92f, 1f, 1f);   // matches the lightning cyan
    public Color coreColor  = new Color(0.92f, 0.99f, 1f, 1f);
    [Tooltip("Optional: material with URP 2D Sprite-Unlit-Default (recommended).")]
    public Material fxMaterial;

    [Header("Shockwave")]
    [Tooltip("Final ring diameter in world units.")]
    public float ringMaxSize = 6f;
    public float ringDuration = 0.55f;
    [Tooltip("Seconds before the second (echo) ring starts.")]
    public float echoRingDelay = 0.12f;
    [Range(0f, 1f)] public float echoRingStrength = 0.5f;

    [Header("Core Flash")]
    public float coreMaxSize = 2.2f;
    public float coreDuration = 0.4f;

    [Header("Motes")]
    public int moteCount = 10;
    public float moteDistance = 2.2f;
    public float moteDuration = 0.6f;

    [Header("Player Body Flash")]
    public bool flashPlayer = true;
    public float playerFlashDuration = 0.3f;

    [Header("Sound (optional)")]
    public AudioClip sound;
    [Range(0f, 1f)] public float volume = 0.8f;

    [Header("Sorting")]
    [Tooltip("Drawn this many orders above the player sprite.")]
    public int orderAbovePlayer = 5;

    // ── Shared generated sprites ──
    private static Sprite ringSprite, glowSprite, dotSprite;

    private SpriteRenderer playerSprite;
    private AudioSource audioSource;
    private Coroutine bodyFlash;

    void Awake()
    {
        playerSprite = GetComponentInChildren<SpriteRenderer>();

        if (origin == null)
        {
            Transform g = transform.Find("Graphics");
            origin = g != null ? g.Find("ChestPoint") : null;
            if (origin == null) origin = transform;
        }

        if (fxMaterial == null)
        {
            Shader s = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
            if (s != null) fxMaterial = new Material(s);
        }

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 0f;

        BuildSprites();
    }

    // ═══════════════════════════════════════════════════════════════════════

    public void Play()
    {
        Vector3 p = origin.position + (Vector3)originOffset;

        // Core follows the player (it's "from the belly"); rings stay in the world.
        StartCoroutine(Core());
        StartCoroutine(Ring(p, 0f, 1f, 0.09f));
        StartCoroutine(Ring(p, echoRingDelay, echoRingStrength, 0.05f));
        for (int i = 0; i < moteCount; i++)
        {
            float a = (i / (float)moteCount) * Mathf.PI * 2f + Random.Range(-0.2f, 0.2f);
            StartCoroutine(Mote(p, new Vector2(Mathf.Cos(a), Mathf.Sin(a))));
        }

        if (flashPlayer && playerSprite != null)
        {
            if (bodyFlash != null) StopCoroutine(bodyFlash);
            bodyFlash = StartCoroutine(BodyFlash());
        }

        if (sound != null) audioSource.PlayOneShot(sound, volume);
    }

    // ═══════════════════════════════════════════════════════════════════════

    private IEnumerator Core()
    {
        SpriteRenderer sr = Spawn("CP_Core", glowSprite, origin.position + (Vector3)originOffset, 0);
        sr.transform.SetParent(origin, true);
        float t = 0f;
        while (t < coreDuration)
        {
            t += Time.deltaTime;
            float k = t / coreDuration;
            float size = Mathf.Lerp(0.3f, coreMaxSize, EaseOut(k));
            sr.transform.localScale = Vector3.one * size;
            sr.color = WithAlpha(coreColor, (1f - k) * (1f - k));
            yield return null;
        }
        Destroy(sr.gameObject);
    }

    private IEnumerator Ring(Vector3 p, float delay, float strength, float startThickness)
    {
        if (delay > 0f) yield return new WaitForSeconds(delay);

        SpriteRenderer sr = Spawn("CP_Ring", ringSprite, p, 1);
        float t = 0f;
        while (t < ringDuration)
        {
            t += Time.deltaTime;
            float k = t / ringDuration;
            sr.transform.localScale = Vector3.one * Mathf.Lerp(0.2f, ringMaxSize, EaseOut(k));
            sr.color = WithAlpha(lightColor, strength * (1f - k));
            yield return null;
        }
        Destroy(sr.gameObject);
    }

    private IEnumerator Mote(Vector3 p, Vector2 dir)
    {
        SpriteRenderer sr = Spawn("CP_Mote", dotSprite, p, 2);
        float dist  = moteDistance * Random.Range(0.75f, 1.15f);
        float size  = Random.Range(0.12f, 0.22f);
        float t = 0f;
        while (t < moteDuration)
        {
            t += Time.deltaTime;
            float k = t / moteDuration;
            sr.transform.position = p + (Vector3)(dir * dist * EaseOut(k)) + Vector3.up * (0.3f * k);
            sr.transform.localScale = Vector3.one * size * (1f - k * 0.6f);
            sr.color = WithAlpha(coreColor, 1f - k);
            yield return null;
        }
        Destroy(sr.gameObject);
    }

    private IEnumerator BodyFlash()
    {
        float t = 0f;
        while (t < playerFlashDuration)
        {
            t += Time.deltaTime;
            playerSprite.color = Color.Lerp(lightColor, Color.white, t / playerFlashDuration);
            yield return null;
        }
        playerSprite.color = Color.white;
        bodyFlash = null;
    }

    // ═══════════════════════════════════════════════════════════════════════

    private SpriteRenderer Spawn(string name, Sprite sprite, Vector3 pos, int orderOffset)
    {
        GameObject go = new GameObject(name);
        go.transform.position = pos;
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sprite;
        if (fxMaterial != null) sr.sharedMaterial = fxMaterial;
        if (playerSprite != null)
        {
            sr.sortingLayerID = playerSprite.sortingLayerID;
            sr.sortingOrder   = playerSprite.sortingOrder + orderAbovePlayer + orderOffset;
        }
        return sr;
    }

    private static float EaseOut(float k) => 1f - (1f - k) * (1f - k) * (1f - k);
    private static Color WithAlpha(Color c, float a) { c.a = Mathf.Clamp01(a); return c; }

    // Sprites are 1 world unit wide (PPU = texture size), so scale = diameter.
    private static void BuildSprites()
    {
        if (ringSprite != null) return;
        ringSprite = MakeSprite(256, d => RingAlpha(d, 0.86f, 0.07f));
        glowSprite = MakeSprite(128, d => Mathf.Pow(Mathf.Clamp01(1f - d), 2.2f));
        dotSprite  = MakeSprite(32,  d => Mathf.Pow(Mathf.Clamp01(1f - d), 1.5f));
    }

    // Bright thin edge with a soft inner haze.
    private static float RingAlpha(float d, float radius, float width)
    {
        float edge = Mathf.Exp(-Mathf.Pow((d - radius) / width, 2f));
        float haze = d < radius ? Mathf.Pow(d / radius, 4f) * 0.25f : 0f;
        return Mathf.Clamp01(edge + haze) * (d > 1f ? 0f : 1f);
    }

    private static Sprite MakeSprite(int size, System.Func<float, float> alphaAt)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        Color32[] px = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x + 0.5f - half) / half, dy = (y + 0.5f - half) / half;
            float d = Mathf.Sqrt(dx * dx + dy * dy);
            px[y * size + x] = new Color32(255, 255, 255, (byte)(alphaAt(d) * 255f));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }
}