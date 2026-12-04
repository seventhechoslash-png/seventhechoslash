using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;   // Light2D for the blast flash

/// <summary>
/// Electrocution + blast death effect, shared by ALL enemies (Stalker + Prowler).
/// Sequence:
///   1. Enemy flickers white/blue as if electrocuted (arcs flashing)
///   2. Bright blast flash + shockwave ring + screen flash
///   3. Enemy breaks into ember/ash fragments that fly out then fall under gravity
///   4. Ashes land on ground and continue to smolder/glow for a few seconds
///   5. Ashes fade out and the enemy object is destroyed
/// Pure sprite technique (no particle systems) so it's URP-safe and reliable
/// on enemies with offset Graphics children (the Prowler).
/// CutType kept for compatibility; not used by this effect.
///
/// SPARK BLAST FX (Spark Blast FX = on):
///   • Sparks are glowing HDR lines (additive, same glow tech as the player's
///     lightning) so Bloom makes them really shine - not flat sprites.
///   • Body sparks are tiny jagged zig-zags that crackle all over the enemy.
///   • Blast: white-hot body pop, a burst of spark streaks that fly, fall,
///     bounce off the ground and blink out, a 2D light flash that lights up
///     the surroundings, a short camera shake and an optional kill freeze.
///   Untick Spark Blast FX to get the original effect back.
/// </summary>
public class EnemyDeathEffect : MonoBehaviour
{
    public enum CutType { Horizontal, Vertical }

    [Header("Electrocution")]
    [Tooltip("How long the enemy shakes/flickers with electric arcs before blasting.")]
    public float electrocuteDuration = 0.18f;
    [Tooltip("How fast the sprite flickers between electric tints.")]
    public float flickerSpeed = 0.04f;
    [Tooltip("How much the sprite jitters while electrocuted.")]
    public float jitterAmount = 0.06f;
    public Color electricColorA = new Color(0.6f, 0.85f, 1f, 1f);  // pale blue
    public Color electricColorB = new Color(1f, 1f, 1f, 1f);       // white
    [Tooltip("Number of little electric arc lines flashing around the body.")]
    public int arcCount = 5;
    public Color arcColor = new Color(0.7f, 0.9f, 1f, 1f);

    [Header("Spark Blast FX")]
    public bool sparkBlastFX = true;
    [Tooltip("Glow colours. HDR values above 1 make Bloom shine (your Bloom threshold is 0.8).")]
    [ColorUsage(true, true)] public Color sparkCore = new Color(4f, 4f, 4.4f, 1f);
    [ColorUsage(true, true)] public Color sparkGlow = new Color(0.7f, 2.0f, 4.0f, 0.9f);
    [ColorUsage(true, true)] public Color sparkTint = new Color(2.2f, 0.9f, 3.6f, 0.9f);
    [Range(0f, 1f)] public float violetShare = 0.3f;
    [Tooltip("Crackling sparks on the body while electrocuted.")]
    public int bodySparks = 14;
    public Vector2 bodySparkLength = new Vector2(0.25f, 0.7f);
    [Tooltip("Spark streaks thrown out at the blast.")]
    public int burstSparks = 40;
    public float burstSpeed = 13f;
    public Vector2 burstLife = new Vector2(0.35f, 0.8f);
    public float sparkWidth = 0.045f;
    [Tooltip("Glow width as a multiple of the core width.")]
    public float glowWidthScale = 4.5f;

    [Header("Blast Impact")]
    [Tooltip("2D light that flashes at the blast and lights up the ground and walls.")]
    public bool blastLight = true;
    public float blastLightIntensity = 6f;
    public float blastLightRadius = 6f;
    public float blastLightDuration = 0.3f;
    public Color blastLightColor = new Color(0.65f, 0.85f, 1f, 1f);
    public bool cameraShake = true;
    public float shakeDuration = 0.15f;
    public float shakeMagnitude = 0.12f;
    [Tooltip("Tiny freeze-frame at the blast for impact. 0 = off.")]
    public float killFreeze = 0.05f;
    [Tooltip("Draw the dying enemy unlit so the white-hot flash is truly white.")]
    public bool unlitDuringDeath = true;

    [Header("Blast")]
    public float blastFlashDuration = 0.12f;
    public Color blastColor = new Color(0.8f, 0.95f, 1f, 1f);
    public float shockwaveMaxScale = 5f;
    public float shockwaveDuration = 0.35f;

    [Header("Screen Flash")]
    [Range(0f, 1f)] public float screenFlashIntensity = 0.4f;
    public float screenFlashDuration = 0.12f;

    [Header("Ash Fragments")]
    [Tooltip("How many ember/ash pieces the enemy breaks into.")]
    public int ashCount = 14;
    [Tooltip("Initial outward burst speed of the ashes.")]
    public float ashBurstSpeed = 7f;
    public float ashGravity = 18f;
    [Tooltip("Bounce damping when an ash hits the ground (0 = no bounce).")]
    [Range(0f, 0.8f)] public float ashBounce = 0.25f;
    public float ashMinSize = 0.12f;
    public float ashMaxSize = 0.32f;
    public Color ashHotColor  = new Color(1f, 0.55f, 0.15f, 1f);    // glowing ember orange
    public Color ashCoolColor = new Color(0.15f, 0.15f, 0.18f, 1f); // burnt dark ash

    [Header("Ash Smolder")]
    [Tooltip("How long ashes glow/smolder on the ground before fading.")]
    public float smolderDuration = 2.5f;
    [Tooltip("How fast the ember glow pulses while smoldering.")]
    public float smolderPulseSpeed = 6f;

    [Header("Ground")]
    public LayerMask groundLayer;

    private SpriteRenderer enemySprite;
    private Transform      graphics;
    private Texture2D      dotTex;
    private Material       glowMat;
    private Material       unlitMat;

    void Awake()
    {
        graphics = transform.Find("Graphics");
        if (graphics != null)
            enemySprite = graphics.GetComponent<SpriteRenderer>();
        if (enemySprite == null)
            enemySprite = GetComponentInChildren<SpriteRenderer>();

        dotTex = GenerateSoftDot(48);
        glowMat = MakeGlowMaterial();
        Shader unlit = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (unlit != null) unlitMat = new Material(unlit);

        if (groundLayer.value == 0)
        {
            int idx = LayerMask.NameToLayer("Ground");
            if (idx >= 0) groundLayer = 1 << idx;
        }
    }

    public void PlayDeath(CutType cut)
    {
        // Death sound (one shared EnemyDeathAudio in the scene plays it for every enemy).
        EnemyDeathAudio.PlayAt(transform.position);

        StartCoroutine(DeathSequence());
    }

    IEnumerator DeathSequence()
    {
        if (enemySprite == null || enemySprite.sprite == null)
        {
            Destroy(gameObject);
            yield break;
        }

        // Capture sprite info before disabling
        Sprite  sprite     = enemySprite.sprite;
        string  sortLayer  = enemySprite.sortingLayerName;
        int     sortOrder  = enemySprite.sortingOrder;
        Vector3 worldPos   = enemySprite.transform.position;
        Vector3 worldScale = enemySprite.transform.lossyScale;
        bool    flipX      = enemySprite.flipX;
        Bounds  bounds     = enemySprite.bounds;

        // Disable AI + physics + collider.
        // NULL GUARD IS REQUIRED — missing scripts return null from GetComponents
        // and mb.enabled = false would throw NullReferenceException without it.
        foreach (var mb in GetComponents<MonoBehaviour>())
            if (mb != null && mb != this) mb.enabled = false;

        var col2 = GetComponent<Collider2D>();
        if (col2 != null) col2.enabled = false;
        var rb2 = GetComponent<Rigidbody2D>();
        if (rb2 != null) { rb2.linearVelocity = Vector2.zero; rb2.simulated = false; }

        // Hide original, make a ghost we control
        enemySprite.enabled = false;
        var ghostGO = new GameObject("ElectroGhost");
        ghostGO.transform.position   = worldPos;
        ghostGO.transform.localScale = worldScale;
        var ghost = ghostGO.AddComponent<SpriteRenderer>();
        ghost.sprite           = sprite;
        ghost.flipX            = flipX;
        ghost.sortingLayerName = sortLayer;
        ghost.sortingOrder     = sortOrder;
        ghost.color            = Color.white;
        if (sparkBlastFX && unlitDuringDeath && unlitMat != null) ghost.material = unlitMat;

        // ── Phase 1: Electrocution ──
        float t            = 0f;
        float flickerTimer = 0f;
        bool  useA         = true;
        List<GameObject> arcs = new List<GameObject>();
        List<LineRenderer[]> bodyFx = new List<LineRenderer[]>();
        if (sparkBlastFX)
            for (int i = 0; i < bodySparks; i++)
            {
                Color glowC = Random.value < violetShare ? sparkTint : sparkGlow;
                bodyFx.Add(new[] { MakeSparkLine(sortLayer, sortOrder + 3, glowC, glowWidthScale),
                                   MakeSparkLine(sortLayer, sortOrder + 4, sparkCore, 1f) });
            }
        for (int i = 0; i < (sparkBlastFX ? 0 : arcCount); i++)
        {
            var arc = new GameObject("Arc");
            var asr = arc.AddComponent<SpriteRenderer>();
            asr.sprite           = Sprite.Create(dotTex, new Rect(0, 0, 48, 48), new Vector2(0.5f, 0.5f), 100f);
            asr.sortingLayerName = sortLayer;
            asr.sortingOrder     = sortOrder + 3;
            asr.color            = arcColor;
            arc.transform.localScale = new Vector3(0.08f, Random.Range(0.4f, 0.9f), 1f);
            arcs.Add(arc);
        }

        while (t < electrocuteDuration)
        {
            flickerTimer += Time.deltaTime;
            if (flickerTimer >= flickerSpeed)
            {
                flickerTimer = 0f;
                useA = !useA;
                ghost.color = useA ? electricColorA : electricColorB;

                // jitter the body
                ghostGO.transform.position = worldPos + new Vector3(
                    Random.Range(-jitterAmount, jitterAmount),
                    Random.Range(-jitterAmount, jitterAmount), 0f);

                // reposition arcs randomly around the body
                foreach (var arc in arcs)
                {
                    arc.transform.position = worldPos + new Vector3(
                        Random.Range(-bounds.extents.x, bounds.extents.x),
                        Random.Range(-bounds.extents.y, bounds.extents.y), 0f);
                    arc.transform.rotation = Quaternion.Euler(0, 0, Random.Range(0f, 360f));
                    var asr = arc.GetComponent<SpriteRenderer>();
                    asr.enabled = Random.value > 0.3f; // flicker on/off
                }

                // glowing jagged sparks re-crackle all over the body
                float build = Mathf.Clamp01(t / Mathf.Max(0.01f, electrocuteDuration));
                foreach (var pair in bodyFx)
                {
                    bool on = Random.value < 0.55f + 0.4f * build;
                    pair[0].enabled = on; pair[1].enabled = on;
                    if (!on) continue;
                    Vector3 p = worldPos + new Vector3(
                        Random.Range(-bounds.extents.x, bounds.extents.x),
                        Random.Range(-bounds.extents.y, bounds.extents.y), 0f);
                    Vector3[] zig = ZigZag(p, Random.insideUnitCircle.normalized,
                                           Random.Range(bodySparkLength.x, bodySparkLength.y));
                    SetLine(pair[0], zig); SetLine(pair[1], zig);
                }
            }
            t += Time.deltaTime;
            yield return null;
        }

        foreach (var arc in arcs) Destroy(arc);
        foreach (var pair in bodyFx) { Destroy(pair[0].gameObject); Destroy(pair[1].gameObject); }

        // ── Phase 2: Blast ──
        StartCoroutine(DoScreenFlash());
        StartCoroutine(Shockwave(worldPos, sortLayer, sortOrder + 2));

        if (sparkBlastFX)
        {
            float gY = FindGroundY(worldPos, bounds.extents.y);
            for (int i = 0; i < burstSparks; i++)
            {
                Vector3 from = worldPos + new Vector3(
                    Random.Range(-bounds.extents.x * 0.5f, bounds.extents.x * 0.5f),
                    Random.Range(-bounds.extents.y * 0.5f, bounds.extents.y * 0.5f), 0f);
                Vector2 dir = Random.insideUnitCircle.normalized;
                dir.y = Mathf.Abs(dir.y) * 0.75f + dir.y * 0.25f;          // fountain: mostly up and out
                float spd = burstSpeed * Random.Range(0.35f, 1f);
                StartCoroutine(BurstSpark(from, dir.normalized * spd,
                    Random.Range(burstLife.x, burstLife.y), gY, sortLayer, sortOrder + 4));
            }
            if (blastLight) StartCoroutine(BlastLight(worldPos));
            if (cameraShake && CameraShake.Instance != null) CameraShake.Instance.Shake(shakeDuration, shakeMagnitude);
            if (killFreeze > 0f && HitStop.Instance != null) HitStop.Instance.Freeze(killFreeze);
            ghostGO.transform.localScale = worldScale * 1.08f;               // white-hot 'pop'
        }

        // bright blast flash on the body then hide it
        ghost.color = (sparkBlastFX && unlitDuringDeath) ? Color.white : blastColor;
        yield return new WaitForSeconds(blastFlashDuration);
        Destroy(ghostGO);

        // ── Phase 3 + 4: Ash fragments burst, fall, smolder ──
        float groundY = FindGroundY(worldPos, bounds.extents.y);
        for (int i = 0; i < ashCount; i++)
        {
            Vector3 spawn = worldPos + new Vector3(
                Random.Range(-bounds.extents.x * 0.5f, bounds.extents.x * 0.5f),
                Random.Range(-bounds.extents.y * 0.5f, bounds.extents.y * 0.5f), 0f);
            StartCoroutine(AshFragment(spawn, groundY, sortLayer, sortOrder + 1));
        }

        // Wait for the ashes to finish smoldering before destroying enemy object
        yield return new WaitForSeconds(smolderDuration + 1.5f);
        Destroy(gameObject);
    }

    // ═════════════════════════════════════════════════════════
    //  SPARK BLAST FX helpers
    // ═════════════════════════════════════════════════════════
    LineRenderer MakeSparkLine(string sortLayer, int order, Color col, float widthScale)
    {
        var go = new GameObject("Spark");
        var lr = go.AddComponent<LineRenderer>();
        lr.material = glowMat;
        lr.useWorldSpace = true;
        lr.numCapVertices = 3;
        lr.alignment = LineAlignment.View;
        lr.widthMultiplier = sparkWidth * widthScale;
        lr.widthCurve = AnimationCurve.EaseInOut(0f, 0.3f, 1f, 1f);   // thin tail, bright head
        lr.startColor = col; lr.endColor = col;
        lr.sortingLayerName = sortLayer;
        lr.sortingOrder = order;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    static void SetLine(LineRenderer lr, Vector3[] pts)
    {
        lr.positionCount = pts.Length;
        lr.SetPositions(pts);
    }

    // A tiny electric zig-zag (4 points) - reads as a crackling spark, not a ring or a bolt tree.
    static Vector3[] ZigZag(Vector3 start, Vector2 dir, float length)
    {
        Vector3 d = new Vector3(dir.x, dir.y, 0f);
        Vector3 n = new Vector3(-dir.y, dir.x, 0f);
        float j = length * 0.28f;
        return new[]
        {
            start,
            start + d * length * 0.33f + n * Random.Range(-j, j),
            start + d * length * 0.66f + n * Random.Range(-j, j),
            start + d * length
        };
    }

    // One spark thrown out by the blast: a glowing streak that flies, falls, bounces and blinks out.
    IEnumerator BurstSpark(Vector3 pos, Vector2 vel, float life, float groundY, string sortLayer, int order)
    {
        Color glowC = Random.value < violetShare ? sparkTint : sparkGlow;
        LineRenderer glow = MakeSparkLine(sortLayer, order, glowC, glowWidthScale);
        LineRenderer core = MakeSparkLine(sortLayer, order + 1, sparkCore, 1f);
        float t = 0f;
        while (t < life)
        {
            float dt = Time.deltaTime;
            vel.y -= ashGravity * 0.55f * dt;
            vel   *= 1f - 1.8f * dt;                                        // air drag
            Vector3 next = pos + (Vector3)(vel * dt);
            if (next.y < groundY && vel.y < 0f) { next.y = groundY; vel.y = -vel.y * 0.35f; vel.x *= 0.7f; }
            pos = next;

            // streak points back along the motion; faster = longer
            float len = Mathf.Clamp(vel.magnitude * 0.035f, 0.08f, 0.6f);
            Vector3 tail = pos - (Vector3)(vel.normalized * len);
            Vector3[] pts = { tail, pos };
            SetLine(glow, pts); SetLine(core, pts);

            float p = t / life;
            float flicker = p > 0.6f && Random.value < 0.35f ? 0f : 1f;          // blinks out at the end
            float a = (1f - p * p) * flicker;
            Color cc = sparkCore; cc.a = a; core.startColor = cc; core.endColor = cc;
            Color gc = glowC; gc.a = glowC.a * a; glow.startColor = gc; glow.endColor = gc;
            float w = Mathf.Lerp(1f, 0.4f, p);
            core.widthMultiplier = sparkWidth * w;
            glow.widthMultiplier = sparkWidth * glowWidthScale * w;

            t += dt;
            yield return null;
        }
        Destroy(glow.gameObject); Destroy(core.gameObject);
    }

    // Real 2D light flash that lights the surroundings for a moment.
    IEnumerator BlastLight(Vector3 pos)
    {
        var go = new GameObject("BlastLight2D");
        go.transform.position = pos;
        var lt = go.AddComponent<Light2D>();
        lt.lightType = Light2D.LightType.Point;
        lt.color = blastLightColor;
        lt.pointLightInnerRadius = 0f;
        lt.pointLightOuterRadius = blastLightRadius;
        float t = 0f;
        while (t < blastLightDuration)
        {
            float p = t / blastLightDuration;
            lt.intensity = blastLightIntensity * (1f - p) * (1f - p);
            t += Time.unscaledDeltaTime;
            yield return null;
        }
        Destroy(go);
    }

    Material MakeGlowMaterial()
    {
        // Same additive glow setup as ElectricAura (URP shaders only - Sprites/Default turns pink here).
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        Material m = new Material(sh);
        if (m.HasProperty("_Surface"))  m.SetFloat("_Surface", 1f);
        if (m.HasProperty("_Blend"))    m.SetFloat("_Blend", 1f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (m.HasProperty("_ZWrite"))   m.SetFloat("_ZWrite", 0f);
        m.renderQueue = 3000;
        return m;
    }

    float FindGroundY(Vector3 from, float halfHeight)
    {
        RaycastHit2D hit = Physics2D.Raycast(from, Vector2.down, 30f, groundLayer);
        if (hit.collider != null) return hit.point.y;
        return from.y - halfHeight; // fallback
    }

    IEnumerator AshFragment(Vector3 start, float groundY, string sortLayer, int sortOrder)
    {
        var go = new GameObject("Ash");
        go.transform.position = start;
        float size = Random.Range(ashMinSize, ashMaxSize);
        go.transform.localScale = Vector3.one * size;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite           = Sprite.Create(dotTex, new Rect(0, 0, 48, 48), new Vector2(0.5f, 0.5f), 100f);
        sr.sortingLayerName = sortLayer;
        sr.sortingOrder     = sortOrder;
        sr.color            = ashHotColor;

        // initial outward velocity (mostly upward/outward)
        float   angle = Random.Range(30f, 150f) * Mathf.Deg2Rad;
        float   spd   = Random.Range(ashBurstSpeed * 0.4f, ashBurstSpeed);
        Vector2 vel   = new Vector2(Mathf.Cos(angle) * Random.Range(-1f, 1f) * spd,
                                    Mathf.Sin(angle) * spd);
        Vector3 pos     = start;
        bool    landed  = false;
        float   landTime = 0f;

        // ── Fly + fall under gravity until landing ──
        while (!landed)
        {
            vel.y -= ashGravity * Time.deltaTime;
            pos   += (Vector3)(vel * Time.deltaTime);

            if (pos.y <= groundY)
            {
                pos.y = groundY;
                if (Mathf.Abs(vel.y) > 1f && ashBounce > 0f)
                {
                    vel.y  = -vel.y * ashBounce; // bounce
                    vel.x *= 0.6f;
                }
                else
                {
                    landed = true;
                    vel    = Vector2.zero;
                }
            }

            go.transform.position = pos;
            go.transform.Rotate(0, 0, spd * 20f * Time.deltaTime);
            yield return null;
        }

        // ── Smolder on the ground: pulse between hot and cool, then fade ──
        while (landTime < smolderDuration)
        {
            float p     = landTime / smolderDuration;
            float pulse = (Mathf.Sin(landTime * smolderPulseSpeed) + 1f) * 0.5f;
            Color c     = Color.Lerp(ashCoolColor, ashHotColor, pulse * (1f - p));
            c.a         = Mathf.Lerp(1f, 0f, Mathf.Pow(p, 1.5f));
            sr.color    = c;

            float scl = size * Mathf.Lerp(1f, 0.5f, p);
            go.transform.localScale = Vector3.one * scl;

            landTime += Time.deltaTime;
            yield return null;
        }

        Destroy(go);
    }

    IEnumerator Shockwave(Vector3 pos, string sortLayer, int sortOrder)
    {
        var go = new GameObject("Shockwave");
        go.transform.position = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite           = Sprite.Create(dotTex, new Rect(0, 0, 48, 48), new Vector2(0.5f, 0.5f), 100f);
        sr.sortingLayerName = sortLayer;
        sr.sortingOrder     = sortOrder;

        float t = 0f;
        while (t < shockwaveDuration)
        {
            float p     = t / shockwaveDuration;
            float scale = Mathf.Lerp(0.2f, shockwaveMaxScale, Mathf.Pow(p, 0.4f));
            go.transform.localScale = Vector3.one * scale;
            float a  = Mathf.Lerp(0.9f, 0f, p);
            sr.color = new Color(blastColor.r, blastColor.g, blastColor.b, a);
            t += Time.deltaTime;
            yield return null;
        }

        Destroy(go);
    }

    IEnumerator DoScreenFlash()
    {
        Camera cam = Camera.main;
        if (cam == null) yield break;

        var go = new GameObject("DeathFlash");
        go.transform.SetParent(cam.transform, false);
        go.transform.localPosition = new Vector3(0, 0, cam.nearClipPlane + 0.1f);

        Texture2D wt  = new Texture2D(4, 4);
        Color[]   px  = new Color[16];
        for (int i = 0; i < 16; i++) px[i] = blastColor;
        wt.SetPixels(px);
        wt.Apply();

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite       = Sprite.Create(wt, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 1f);
        sr.sortingOrder = 100;

        float height = 2f * cam.orthographicSize;
        float width  = height * cam.aspect;
        go.transform.localScale = new Vector3(width * 1.2f, height * 1.2f, 1f);

        float elapsed = 0f;
        while (elapsed < screenFlashDuration)
        {
            float p = elapsed / screenFlashDuration;
            float a = p < 0.2f
                ? Mathf.Lerp(0f, screenFlashIntensity, p / 0.2f)
                : Mathf.Lerp(screenFlashIntensity, 0f, (p - 0.2f) / 0.8f);
            sr.color = new Color(blastColor.r, blastColor.g, blastColor.b, a);
            elapsed += Time.deltaTime;
            yield return null;
        }

        Destroy(go);
    }

    Texture2D GenerateSoftDot(int size)
    {
        var     tex    = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        Vector2 center = new Vector2(size / 2f, size / 2f);
        float   radius = size / 2f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dist = Vector2.Distance(new Vector2(x, y), center);
            float tt   = Mathf.Clamp01(1f - dist / radius);
            tex.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Pow(tt, 1.6f)));
        }
        tex.Apply();
        return tex;
    }
}