// ============================================================
//  ChargeBodyLightning.cs  –  Seventh Echo
//
//  While the vertical attack is being CHARGED, jagged arcs of
//  lightning RUN ACROSS THE PLAYER'S BODY, back and forth:
//  across the chest, up and down the legs, diagonally over the torso.
//  Each "runner" is a short bright bolt whose head travels along a
//  path on the body and bounces back (ping-pong), re-crackling its
//  jagged shape many times per second.
//
//  As the charge builds:  more runners, faster, brighter, longer
//  trails, plus occasional full-body flashes that snap between two
//  points on the body. At full charge it is near-continuous.
//
//  STORED CHARGE: after full charge + G the lightning keeps running at
//  full strength (PlayerCombat.HasStoredCharge) until V fires it.
//
//  It only READS PlayerCombat (IsChargeActive / HasStoredCharge / VerticalChargeTime)
//  and ChargedSlashFX (chargeSeconds). No other script is changed.
//
//  SETUP
//    1. Add to the Player ROOT (same object as PlayerCombat / ChargedSlashFX).
//    2. Optional: on ChargedSlashFX untick "Crackle Ramp" so the
//       outward bursts don't compete with the body lightning.
//    3. Keep Bloom on your URP Global Volume - HDR colours glow with it.
// ============================================================
using UnityEngine;
using System.Collections.Generic;

public class ChargeBodyLightning : MonoBehaviour
{
    [Header("Body Area (where the lightning runs)")]
    [Tooltip("Shrinks the collider box so arcs stay ON the body. 1 = full collider size.")]
    [Range(0.3f, 1.2f)] public float widthScale = 0.75f;
    [Range(0.3f, 1.2f)] public float heightScale = 0.92f;
    [Tooltip("Nudge the area (world units) if your collider sits off the sprite.")]
    public Vector2 areaOffset = Vector2.zero;

    [Header("Runners (bolts travelling back and forth)")]
    [Tooltip("Runners active at the very start of the charge.")]
    public int runnersStart = 1;
    [Tooltip("Runners active at full charge.")]
    public int runnersFull = 5;
    [Tooltip("Body crossings per second at the start of the charge.")]
    public float speedStart = 1.6f;
    [Tooltip("Body crossings per second at full charge.")]
    public float speedFull = 5f;
    [Tooltip("Length of the visible bolt behind the head, as a fraction of its path.")]
    [Range(0.1f, 1f)] public float trailStart = 0.35f;
    [Range(0.1f, 1f)] public float trailFull = 0.7f;
    [Tooltip("How many back-and-forth trips before a runner picks a new path.")]
    public Vector2Int tripsBeforeNewPath = new Vector2Int(1, 3);

    [Header("Bolt Shape")]
    [Tooltip("Sideways zig-zag of the bolt (world units).")]
    public float jaggedness = 0.09f;
    [Tooltip("Points per world unit along a bolt. Higher = finer crackle.")]
    public float detail = 16f;
    [Tooltip("Times per second the zig-zag shape is re-rolled.")]
    public float crackleRate = 30f;
    [Tooltip("Chance per runner per re-roll to sprout a small side fork.")]
    [Range(0f, 1f)] public float forkChance = 0.35f;
    public float forkLength = 0.35f;

    [Header("Full-Body Flashes (late in the charge)")]
    [Tooltip("Charge progress (0-1) after which flashes start.")]
    [Range(0f, 1f)] public float flashFromProgress = 0.5f;
    [Tooltip("Flashes per second at full charge.")]
    public float flashRateFull = 6f;
    public float flashLife = 0.06f;

    [Header("Colour (HDR, glows with Bloom)")]
    [Tooltip("ON = copy colours from the ElectricAura on this player so everything matches.")]
    public bool useElectricAuraColours = true;
    [ColorUsage(true, true)] public Color coreColor  = new Color(3.0f, 3.0f, 3.2f, 1f);
    [ColorUsage(true, true)] public Color midColor   = new Color(0.6f, 1.6f, 3.0f, 1f);
    [ColorUsage(true, true)] public Color outerColor = new Color(1.4f, 0.5f, 2.6f, 1f);
    [Range(0f, 1f)] public float alphaStart = 0.55f;

    [Header("Widths")]
    public float coreWidth = 0.028f;
    public float midWidthScale = 2.2f;
    public float outerWidthScale = 5f;

    [Header("Rendering")]
    [Tooltip("ON = draw just above the player sprite (same sorting layer).")]
    public bool drawAbovePlayerSprite = true;
    public int sortingOrderOffset = 2;

    // ── Components ──
    private PlayerCombat   combat;
    private ChargedSlashFX chargeFX;
    private Collider2D     bodyCollider;
    private SpriteRenderer bodySprite;

    // ── Rendering ──
    private Material lineMat;
    private Transform holder;
    private readonly List<LineRenderer> pool = new List<LineRenderer>();
    private int used;

    // ── Runners ──
    private class Runner
    {
        public Vector2 a, b;     // path end points, normalised (-1..1) inside the body box
        public float phase;      // 0..2 ping-pong position
        public int tripsLeft;
        public Vector3[] shape;  // cached jagged bolt (re-rolled at crackleRate)
        public Vector3[] fork;
    }
    private readonly List<Runner> runners = new List<Runner>();
    private float nextCrackle;
    private float nextFlash;
    private Vector3[] flashA; private float flashUntil;

    // ─────────────────────────────────────────────────────────
    void Awake()
    {
        combat   = GetComponent<PlayerCombat>();
        chargeFX = GetComponent<ChargedSlashFX>();

        bodyCollider = GetComponent<Collider2D>();
        if (bodyCollider == null) bodyCollider = GetComponentInChildren<Collider2D>();

        Transform g = transform.Find("Graphics");
        if (g != null) bodySprite = g.GetComponent<SpriteRenderer>();
        if (bodySprite == null) bodySprite = GetComponentInChildren<SpriteRenderer>();

        if (useElectricAuraColours)
        {
            ElectricAura aura = GetComponent<ElectricAura>();
            if (aura != null)
            {
                coreColor = aura.coreColor;
                midColor = aura.midColor;
                outerColor = aura.outerColor;
            }
        }

        lineMat = MakeAdditiveMaterial();
        holder = new GameObject("ChargeBodyLightning_FX").transform;

        if (combat == null) Debug.LogWarning("[ChargeBodyLightning] No PlayerCombat on this object.");
        if (bodyCollider == null) Debug.LogWarning("[ChargeBodyLightning] No Collider2D found - nothing to draw on.");
    }

    void OnDestroy()
    {
        if (holder != null) Destroy(holder.gameObject);
    }

    void OnDisable()
    {
        runners.Clear();
        HideAll();
    }

    // Runs after the Animator and after ChargedSlashFX's shake, so it sits on the final pose.
    void LateUpdate()
    {
        if (combat == null || bodyCollider == null) return;

        if (!combat.IsChargeActive)
        {
            if (runners.Count > 0) { runners.Clear(); HideAll(); }
            return;
        }

        float chargeSeconds = chargeFX != null ? Mathf.Max(0.01f, chargeFX.chargeSeconds) : 4f;
        float p = combat.HasStoredCharge
            ? 1f                                                         // stored = full strength
            : Mathf.Clamp01(combat.VerticalChargeTime / chargeSeconds);
        float dt = Time.unscaledDeltaTime;   // keeps running during hit-stop

        // ── how many runners for this charge level ──
        int wanted = Mathf.RoundToInt(Mathf.Lerp(runnersStart, runnersFull, p));
        while (runners.Count < wanted) runners.Add(NewRunner());
        while (runners.Count > wanted) runners.RemoveAt(runners.Count - 1);

        float speed = Mathf.Lerp(speedStart, speedFull, p);
        float trail = Mathf.Lerp(trailStart, trailFull, p);
        float alpha = Mathf.Lerp(alphaStart, 1f, p);

        Bounds box = BodyBox();

        // ── move the runners (ping-pong along their path) ──
        bool reroll = Time.unscaledTime >= nextCrackle;
        if (reroll) nextCrackle = Time.unscaledTime + 1f / Mathf.Max(1f, crackleRate);

        for (int i = 0; i < runners.Count; i++)
        {
            Runner r = runners[i];
            float before = r.phase;
            r.phase += speed * dt;

            if (Mathf.FloorToInt(r.phase) != Mathf.FloorToInt(before))   // reached an end
            {
                if (--r.tripsLeft <= 0) { runners[i] = NewRunner(); continue; }
            }
            r.phase %= 2f;

            if (reroll || r.shape == null) BuildRunnerShape(r, box, trail);
        }

        // ── full-body flashes late in the charge ──
        if (p >= flashFromProgress && Time.unscaledTime >= nextFlash)
        {
            float k = Mathf.InverseLerp(flashFromProgress, 1f, p);
            float rate = Mathf.Lerp(1.5f, flashRateFull, k);
            nextFlash = Time.unscaledTime + Random.Range(0.6f, 1.4f) / rate;
            Vector3 fa = ToWorld(box, RandomEdgePoint()), fb = ToWorld(box, RandomEdgePoint());
            flashA = Jagged(fa, fb, jaggedness * 1.4f);
            flashUntil = Time.unscaledTime + flashLife;
        }

        // ── draw ──
        used = 0;
        foreach (Runner r in runners)
        {
            if (r.shape != null) DrawBolt(r.shape, alpha, 1f);
            if (r.fork != null) DrawBolt(r.fork, alpha * 0.8f, 0.6f);
        }
        if (flashA != null && Time.unscaledTime < flashUntil) DrawBolt(flashA, 1f, 1.2f);
        for (int i = used; i < pool.Count; i++) pool[i].gameObject.SetActive(false);
    }

    // ═════════════════════════════════════════════════════════
    //  PATHS & SHAPES
    // ═════════════════════════════════════════════════════════

    private Runner NewRunner()
    {
        // Path types: across (left<->right), along (head<->feet), diagonal.
        Vector2 a, b;
        float pick = Random.value;
        if (pick < 0.4f)
        {   // across the body at a random height
            float y = Random.Range(-0.85f, 0.85f);
            a = new Vector2(-1f, y + Random.Range(-0.15f, 0.15f));
            b = new Vector2( 1f, y + Random.Range(-0.15f, 0.15f));
        }
        else if (pick < 0.75f)
        {   // up and down the body
            float x = Random.Range(-0.6f, 0.6f);
            a = new Vector2(x + Random.Range(-0.2f, 0.2f),  1f);
            b = new Vector2(x + Random.Range(-0.2f, 0.2f), -1f);
        }
        else
        {   // diagonal over the torso
            a = new Vector2(-1f, Random.Range(0.2f, 1f));
            b = new Vector2( 1f, Random.Range(-1f, -0.2f));
            if (Random.value < 0.5f) { a.x = -a.x; b.x = -b.x; }
        }

        return new Runner
        {
            a = a, b = b,
            phase = Random.Range(0f, 2f),
            tripsLeft = Random.Range(tripsBeforeNewPath.x, tripsBeforeNewPath.y + 1) * 2
        };
    }

    private void BuildRunnerShape(Runner r, Bounds box, float trail)
    {
        // Head position along the path: 0->1 then 1->0 (ping-pong).
        float t = r.phase <= 1f ? r.phase : 2f - r.phase;
        bool forward = r.phase <= 1f;

        // Tail sits behind the head, in the direction it came from.
        float tailT = forward ? t - trail : t + trail;
        tailT = Mathf.Clamp01(tailT);

        Vector3 head = ToWorld(box, Vector2.Lerp(r.a, r.b, t));
        Vector3 tail = ToWorld(box, Vector2.Lerp(r.a, r.b, tailT));

        if ((head - tail).sqrMagnitude < 0.0004f)
        {
            r.shape = null; r.fork = null;   // at the very end of a pass - momentarily nothing
            return;
        }

        r.shape = Jagged(tail, head, jaggedness);

        // Small side fork off a random point along the bolt.
        r.fork = null;
        if (Random.value < forkChance && r.shape.Length > 3)
        {
            Vector3 from = r.shape[Random.Range(1, r.shape.Length - 1)];
            Vector2 dir = Random.insideUnitCircle.normalized;
            Vector3 to = from + (Vector3)(dir * forkLength * Random.Range(0.5f, 1f));
            to = ClampToBox(box, to);
            r.fork = Jagged(from, to, jaggedness * 0.7f);
        }
    }

    /// <summary>Jagged lightning line between two points (midpoint-style random offsets, ends pinned).</summary>
    private Vector3[] Jagged(Vector3 from, Vector3 to, float amount)
    {
        float len = Vector3.Distance(from, to);
        int n = Mathf.Clamp(Mathf.CeilToInt(len * detail), 3, 64);
        Vector3[] pts = new Vector3[n + 1];
        Vector3 dir = (to - from) / Mathf.Max(0.0001f, len);
        Vector3 perp = new Vector3(-dir.y, dir.x, 0f);

        float offset = 0f;
        for (int i = 0; i <= n; i++)
        {
            float u = i / (float)n;
            // random walk sideways, pulled back so both ends stay attached
            offset += Random.Range(-amount, amount);
            offset *= 0.75f;
            float pin = Mathf.Sin(u * Mathf.PI);            // 0 at both ends
            pts[i] = Vector3.Lerp(from, to, u) + perp * offset * (0.35f + 0.65f * pin) * pin;
        }
        pts[0] = from; pts[n] = to;
        return pts;
    }

    private Bounds BodyBox()
    {
        Bounds b = bodyCollider.bounds;
        Vector3 c = b.center + (Vector3)areaOffset;
        Vector3 size = new Vector3(b.size.x * widthScale, b.size.y * heightScale, 0f);
        return new Bounds(new Vector3(c.x, c.y, 0f), size);
    }

    private static Vector3 ToWorld(Bounds box, Vector2 n)
    {
        return new Vector3(box.center.x + n.x * box.extents.x,
                           box.center.y + n.y * box.extents.y, 0f);
    }

    private static Vector3 ClampToBox(Bounds box, Vector3 p)
    {
        p.x = Mathf.Clamp(p.x, box.min.x, box.max.x);
        p.y = Mathf.Clamp(p.y, box.min.y, box.max.y);
        return p;
    }

    private static Vector2 RandomEdgePoint()
    {
        return Random.value < 0.5f
            ? new Vector2(Random.value < 0.5f ? -1f : 1f, Random.Range(-1f, 1f))
            : new Vector2(Random.Range(-1f, 1f), Random.value < 0.5f ? -1f : 1f);
    }

    // ═════════════════════════════════════════════════════════
    //  RENDER  (same 3-pass look as ElectricAura: halo, mid, core)
    // ═════════════════════════════════════════════════════════

    private void DrawBolt(Vector3[] pts, float alpha, float widthMul)
    {
        float w = coreWidth * widthMul;
        DrawLine(pts, outerColor, w * outerWidthScale, 0, alpha * 0.6f);
        DrawLine(pts, midColor,   w * midWidthScale,   1, alpha);
        DrawLine(pts, coreColor,  w,                   2, alpha);
    }

    private void DrawLine(Vector3[] pts, Color col, float width, int orderAdd, float alpha)
    {
        LineRenderer lr = GetLine(used++);
        lr.positionCount = pts.Length;
        lr.SetPositions(pts);
        lr.widthMultiplier = width;
        col.a *= alpha;
        lr.startColor = col; lr.endColor = col;

        if (drawAbovePlayerSprite && bodySprite != null)
        {
            lr.sortingLayerID = bodySprite.sortingLayerID;
            lr.sortingOrder = bodySprite.sortingOrder + sortingOrderOffset + orderAdd;
        }
        else lr.sortingOrder = 32 + orderAdd;

        if (!lr.gameObject.activeSelf) lr.gameObject.SetActive(true);
    }

    private LineRenderer GetLine(int index)
    {
        while (pool.Count <= index)
        {
            GameObject go = new GameObject($"BodyBolt_{pool.Count}");
            go.transform.SetParent(holder, false);
            LineRenderer lr = go.AddComponent<LineRenderer>();
            lr.material = lineMat;
            lr.useWorldSpace = true;
            lr.numCapVertices = 3;
            lr.numCornerVertices = 2;
            lr.alignment = LineAlignment.View;
            lr.widthCurve = AnimationCurve.EaseInOut(0f, 0.35f, 1f, 1f);   // thin tail, bright head
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            go.SetActive(false);
            pool.Add(lr);
        }
        return pool[index];
    }

    private void HideAll()
    {
        foreach (LineRenderer lr in pool)
            if (lr != null) lr.gameObject.SetActive(false);
    }

    private Material MakeAdditiveMaterial()
    {
        // URP-compatible shaders only (Sprites/Default causes pink artifacts in this project).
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
}