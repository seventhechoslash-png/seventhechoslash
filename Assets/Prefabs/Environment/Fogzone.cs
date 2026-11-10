// ============================================================
//  FogZone.cs  –  Seventh Echo
//
//  Soft drifting fog / cloud patches. No art needed: the cloud
//  sprites are generated procedurally.
//
//  TWO MODES
//    Rectangle     : one box (Zone Size) centred on this object.
//    PlatformBands : drag platform Collider2Ds into "Platforms" and a
//                    band of mist is placed along the TOP of each one,
//                    exactly as long as that platform. Use this to fog
//                    only the lower platforms.
//
//  Clouds drift slowly sideways inside their band, bob gently, breathe
//  in opacity and fade near the band ends as they wrap, so they never
//  pop in or out. In PlatformBands mode the cloud count scales with
//  platform length (Clouds Per 100 Units), so a long platform stays
//  covered end to end.
//
//  SETUP
//    1. Create an empty GameObject and add FogZone.
//    2. Mode = PlatformBands. Set Platforms size, then drag in the
//       platform objects (each must have a Collider2D).
//    3. Select the FogZone: cyan boxes show each band in the Scene view.
//    4. Set Sorting Layer / Order, press Play (clouds are made at Play).
//
//  NOTES
//    • Uses an UNLIT URP sprite shader, so 2D lights do not dim the fog.
//    • Uses unscaled time, so hit-stop does not stutter the clouds.
//    • In a BUILD, Shader.Find can strip the shader. If the fog is
//      missing/pink in a build, assign a material in "Fog Material" or add
//      the shader to Project Settings > Graphics > Always Included Shaders.
//    • Never touches gravityScale (project rule).
// ============================================================
using UnityEngine;
using System.Collections.Generic;

public class FogZone : MonoBehaviour
{
    public enum ZoneMode { Rectangle, PlatformBands }

    [Header("Mode")]
    public ZoneMode mode = ZoneMode.PlatformBands;

    [Header("Rectangle Mode  (world units, centred on this object)")]
    public Vector2 zoneSize = new Vector2(80f, 6f);

    [Header("Platform Bands Mode")]
    [Tooltip("Platforms to fog. Each needs a Collider2D. Fog sits along the TOP of each one.")]
    public Collider2D[] platforms;
    [Tooltip("Height of the mist band above the platform top (units).")]
    public float bandHeight = 3f;
    [Tooltip("Vertical shift of the band. Negative sinks the fog into the platform edge, positive lifts it.")]
    public float bandRaise = -0.3f;
    [Tooltip("Extends each band left and right past the platform ends (units).")]
    public float bandPaddingX = 0f;

    [Header("Amount & Spread")]
    [Tooltip("RECTANGLE mode only: total cloud patches in the box.")]
    [Range(1, 80)] public int cloudCount = 12;
    [Tooltip("PLATFORM BANDS mode: clouds per 100 units of platform length.\nKeeps coverage the same however long the platform is.\n8-12 covers a platform fairly evenly; lower it for more gaps.")]
    [Range(1f, 40f)] public float cloudsPer100Units = 10f;
    [Tooltip("PLATFORM BANDS mode: safety cap per platform.")]
    [Range(1, 200)] public int maxCloudsPerBand = 80;
    [Tooltip("0 = evenly spaced, 1 = random clumps with big gaps.\nLower this for even coverage along a long platform.")]
    [Range(0f, 1f)] public float clumping = 0.3f;
    [Tooltip("Change this to get a different arrangement.")]
    public int seed = 7;

    [Header("Look")]
    [Tooltip("Cloud WIDTH in world units. X = min, Y = max.")]
    public Vector2 widthRange = new Vector2(8f, 18f);
    [Tooltip("Cloud HEIGHT in world units. X = min, Y = max.")]
    public Vector2 heightRange = new Vector2(2f, 4f);
    [Tooltip("Tint. Keep it near-white with a little purple to match the sky.")]
    public Color fogColor = new Color(0.80f, 0.72f, 0.96f, 1f);
    [Tooltip("Peak opacity per cloud. X = min, Y = max. 0.1-0.3 reads as light fog.")]
    public Vector2 opacityRange = new Vector2(0.10f, 0.25f);

    [Header("Motion")]
    [Tooltip("Drift speed in units/sec. X = min, Y = max. Slow looks best.")]
    public Vector2 driftSpeedRange = new Vector2(0.15f, 0.45f);
    [Tooltip("+1 drifts right, -1 drifts left.")]
    public float driftDirection = 1f;
    [Tooltip("Gentle vertical float (units).")]
    public float bobAmount = 0.25f;
    public float bobSpeed = 0.25f;
    [Tooltip("How far from each band end a cloud fades in/out (units).")]
    public float edgeFade = 6f;
    [Tooltip("0 = fixed in the world. Higher = follows the camera, so the fog feels farther away.")]
    [Range(0f, 1f)] public float cameraFollow = 0f;

    [Header("Debug")]
    [Tooltip("Logs each band's start, length and cloud count when Play starts.")]
    public bool logBands = true;

    [Header("Rendering")]
    public string sortingLayerName = "Default";
    [Tooltip("Compare with your background layers, platforms and player's Order in Layer.")]
    public int sortingOrder = 0;
    [Tooltip("Optional. Leave empty to auto-create an unlit URP sprite material.")]
    public Material fogMaterial;

    // ── Internals ──
    private struct Band
    {
        public float left, width, bottom, height;
    }

    private class Cloud
    {
        public Transform t;
        public SpriteRenderer sr;
        public float left, width;
        public float baseX, baseY, speed, phase, bobAmp, peakAlpha;
    }

    private readonly List<Cloud> clouds = new List<Cloud>();
    private Transform holder;
    private Transform cam;
    private float camStartX;

    private static Sprite[] cachedSprites;
    private bool bandsFromPlatforms;

    // ─────────────────────────────────────────────────────────
    //  BANDS
    // ─────────────────────────────────────────────────────────
    private List<Band> BuildBands()
    {
        List<Band> list = new List<Band>();
        bandsFromPlatforms = false;

        if (mode == ZoneMode.PlatformBands && platforms != null)
        {
            foreach (Collider2D p in platforms)
            {
                if (p == null) continue;
                Bounds b = p.bounds;
                list.Add(new Band
                {
                    left   = b.min.x - bandPaddingX,
                    width  = b.size.x + bandPaddingX * 2f,
                    bottom = b.max.y + bandRaise,
                    height = bandHeight
                });
            }
        }

        bandsFromPlatforms = list.Count > 0;

        // Rectangle mode, or PlatformBands with nothing assigned.
        if (list.Count == 0)
        {
            list.Add(new Band
            {
                left   = transform.position.x - zoneSize.x * 0.5f,
                width  = zoneSize.x,
                bottom = transform.position.y - zoneSize.y * 0.5f,
                height = zoneSize.y
            });
        }

        return list;
    }

    // ─────────────────────────────────────────────────────────
    private void Start()
    {
        if (mode == ZoneMode.PlatformBands && (platforms == null || platforms.Length == 0))
            Debug.LogWarning("[FogZone] Mode is PlatformBands but no Platforms are assigned. Using the rectangle instead.");

        Camera c = Camera.main;
        if (c != null) { cam = c.transform; camStartX = cam.position.x; }

        Material mat = fogMaterial != null ? fogMaterial : MakeUnlitMaterial();
        Sprite[] sprites = GetSprites();

        holder = new GameObject("FogClouds").transform;
        holder.SetParent(transform, false);

        List<Band> bands = BuildBands();

        // Own random stream so the layout is repeatable and does not disturb
        // Unity's global Random used by combat and VFX.
        Random.State saved = Random.state;
        Random.InitState(seed);

        int index = 0;

        for (int bi = 0; bi < bands.Count; bi++)
        {
            Band band = bands[bi];

            // Platform bands: density by length. Rectangle: the fixed total.
            int n = bandsFromPlatforms
                ? Mathf.Clamp(Mathf.RoundToInt(band.width / 100f * cloudsPer100Units), 1, maxCloudsPerBand)
                : cloudCount;

            if (logBands)
                Debug.Log($"[FogZone] Band {bi}: left={band.left:F1} length={band.width:F1} " +
                          $"bottom={band.bottom:F1} height={band.height:F1} clouds={n}");

            for (int i = 0; i < n; i++)
            {
                float even   = (i + 0.5f) / n * band.width;
                float random = Random.value * band.width;
                float x = band.left + Mathf.Lerp(even, random, clumping);
                float y = band.bottom + Random.value * band.height;

                float w = Random.Range(widthRange.x,  widthRange.y);
                float h = Random.Range(heightRange.x, heightRange.y);

                GameObject go = new GameObject($"Fog_{index++}");
                go.transform.SetParent(holder, false);
                // Sprite is 1 unit wide and 0.5 tall at scale 1.
                go.transform.localScale = new Vector3(w, h / 0.5f, 1f);

                SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
                sr.sprite           = sprites[Random.Range(0, sprites.Length)];
                sr.sharedMaterial   = mat;
                sr.flipX            = Random.value < 0.5f;
                sr.sortingLayerName = sortingLayerName;
                sr.sortingOrder     = sortingOrder;

                clouds.Add(new Cloud
                {
                    t         = go.transform,
                    sr        = sr,
                    left      = band.left,
                    width     = band.width,
                    baseX     = x,
                    baseY     = y,
                    speed     = Random.Range(driftSpeedRange.x, driftSpeedRange.y) * Mathf.Sign(driftDirection),
                    phase     = Random.value * Mathf.PI * 2f,
                    bobAmp    = bobAmount * Random.Range(0.6f, 1.2f),
                    peakAlpha = Random.Range(opacityRange.x, opacityRange.y)
                });
            }
        }

        Random.state = saved;
        UpdateClouds();
    }

    private void LateUpdate()
    {
        UpdateClouds();
    }

    private void UpdateClouds()
    {
        float t = Time.unscaledTime;
        float camOffset = (cam != null) ? (cam.position.x - camStartX) * cameraFollow : 0f;

        for (int i = 0; i < clouds.Count; i++)
        {
            Cloud c = clouds[i];
            if (c.t == null) continue;

            float width = Mathf.Max(1f, c.width);

            // Drift, wrapping around inside this cloud's own band.
            float x = c.left + Mathf.Repeat(c.baseX - c.left + c.speed * t + camOffset, width);
            float y = c.baseY + Mathf.Sin(t * bobSpeed + c.phase) * c.bobAmp;
            c.t.position = new Vector3(x, y, 0f);

            // Fade near the band ends so the wrap is invisible, plus a slow "breathing".
            float fadeLen = Mathf.Max(0.01f, Mathf.Min(edgeFade, width * 0.4f));
            float edge = Mathf.Min(x - c.left, c.left + width - x);
            float fade = Mathf.Clamp01(edge / fadeLen);
            float breathe = 0.85f + 0.15f * Mathf.Sin(t * 0.3f + c.phase);

            Color col = fogColor;
            col.a = c.peakAlpha * fade * breathe;
            c.sr.color = col;
        }
    }

    // ─────────────────────────────────────────────────────────
    //  PROCEDURAL CLOUD SPRITES  (generated once, shared)
    // ─────────────────────────────────────────────────────────
    private static Sprite[] GetSprites()
    {
        if (cachedSprites != null && cachedSprites.Length > 0 && cachedSprites[0] != null)
            return cachedSprites;

        cachedSprites = new Sprite[3];
        for (int i = 0; i < cachedSprites.Length; i++)
            cachedSprites[i] = MakeSprite(i * 37.1f + 3.3f);

        return cachedSprites;
    }

    private static Sprite MakeSprite(float seed)
    {
        const int W = 256;
        const int H = 128;

        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.wrapMode   = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        Color32[] px = new Color32[W * H];

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                float u = (x + 0.5f) / W * 2f - 1f;
                float v = (y + 0.5f) / H * 2f - 1f;

                // Elliptical falloff: alpha reaches exactly 0 at the border (no hard edge).
                float d = Mathf.Sqrt(u * u + v * v);
                float falloff = Mathf.Clamp01(1f - d);
                falloff = falloff * falloff * (3f - 2f * falloff);

                // Two noise layers give wispy, uneven density.
                float n1 = Mathf.PerlinNoise(seed + x * 0.018f, seed * 0.7f + y * 0.035f);
                float n2 = Mathf.PerlinNoise(seed * 1.3f + x * 0.05f, y * 0.09f + seed);
                float n = n1 * 0.65f + n2 * 0.35f;

                float a = falloff * Mathf.Lerp(0.30f, 1f, n);
                px[y * W + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255f));
            }
        }

        tex.SetPixels32(px);
        tex.Apply(false, true);

        // 256 pixels per unit -> 1 unit wide, 0.5 unit tall at scale 1.
        return Sprite.Create(tex, new Rect(0, 0, W, H), new Vector2(0.5f, 0.5f), 256f);
    }

    private static Material MakeUnlitMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null)
        {
            Debug.LogWarning("[FogZone] No URP unlit sprite shader found. Assign a material in 'Fog Material'.");
            sh = Shader.Find("Sprites/Default");
        }
        return new Material(sh);
    }

    // ─────────────────────────────────────────────────────────
    //  EDITOR PREVIEW  -  select the FogZone to see every band
    // ─────────────────────────────────────────────────────────
#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        List<Band> bands = BuildBands();

        foreach (Band b in bands)
        {
            Vector3 center = new Vector3(b.left + b.width * 0.5f, b.bottom + b.height * 0.5f, 0f);

            Gizmos.color = new Color(0.5f, 0.9f, 1f, 0.9f);
            Gizmos.DrawWireCube(center, new Vector3(b.width, b.height, 0f));

            // Fade zones at each end
            Gizmos.color = new Color(0.5f, 0.9f, 1f, 0.3f);
            float f = Mathf.Min(edgeFade, b.width * 0.4f);
            Vector3 l = new Vector3(b.left + f,           center.y, 0f);
            Vector3 r = new Vector3(b.left + b.width - f, center.y, 0f);
            Gizmos.DrawLine(l + Vector3.up * b.height * 0.5f, l + Vector3.down * b.height * 0.5f);
            Gizmos.DrawLine(r + Vector3.up * b.height * 0.5f, r + Vector3.down * b.height * 0.5f);
        }
    }
#endif
}