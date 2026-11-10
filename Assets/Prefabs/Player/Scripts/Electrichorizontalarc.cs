// ============================================================
//  ElectricHorizontalArc.cs  –  Seventh Echo
//
//  Lightning that follows a BEZIER CURVE path — not a circle.
//  Four control points define the exact shape of the sweep,
//  so you can draw any path you want in the Inspector gizmo.
//
//  Default values produce the horizontal D-shape:
//    Start  : behind the player at chest height
//    Control1: above the head, slightly behind
//    Control2: above the head, forward
//    End    : in front of the player at chest height (hooks down)
//
//  The cyan dot in the gizmo = start. Red dot = end.
//  Yellow dots = bezier handles. Drag them to reshape the path.
//
//  SETUP: Add to Player ROOT. Drag into PlayerGuard's
//         "Slash Arc Horizontal" slot.
// ============================================================
using UnityEngine;
using System.Collections;
using System.Collections.Generic;

public class ElectricHorizontalArc : MonoBehaviour
{
    [Header("Bezier Path  (X = facing direction, Y = up)")]
    [Tooltip("Where the lightning starts. Negative X = behind the player.")]
    public Vector2 startOffset    = new Vector2(-1.4f, 1.8f);
    [Tooltip("First handle — pulls the path upward through the backswing.")]
    public Vector2 control1Offset = new Vector2(-0.2f, 2.8f);
    [Tooltip("Second handle — forward, keeps the arc high before it hooks.")]
    public Vector2 control2Offset = new Vector2( 1.8f, 2.4f);
    [Tooltip("End point. Positive X = in front of player. Lower Y = hooks down.")]
    public Vector2 endOffset      = new Vector2( 2.0f, 1.4f);

    [Header("Path Samples")]
    [Tooltip("Points sampled along the bezier. More = smoother line.")]
    [Range(8, 64)] public int pathResolution = 30;

    [Header("Timing")]
    [Tooltip("Seconds for the arc to sweep from start to end.")]
    public float sweepDuration = 0.22f;
    [Tooltip("Seconds the completed arc lingers before fading.")]
    public float holdDuration  = 0.12f;
    [Tooltip("How much of the TAIL fades behind the leading edge.")]
    [Range(0f, 1f)] public float trailFalloff = 0.55f;
    [Tooltip("Times per second the jagged detail is regenerated.")]
    public float crackleRate = 30f;

    [Header("Lightning Detail")]
    [Tooltip("How far points deviate from the clean bezier path.")]
    public float jitter = 0.15f;
    [Tooltip("Smooth Perlin wobble so it snakes rather than fuzzes.")]
    [Range(0f, 1f)] public float curl = 0.3f;
    public float curlFrequency = 0.35f;

    [Header("Branches")]
    [Range(0, 20)] public int branchCount    = 5;
    public float              branchLength   = 0.6f;
    [Range(2, 8)] public int  branchSegments = 4;

    [Header("Colour — HDR with Bloom on")]
    [ColorUsage(true, true)] public Color coreColor  = new Color(3.0f, 3.0f, 3.2f, 1f);
    [ColorUsage(true, true)] public Color midColor   = new Color(0.6f, 1.6f, 3.0f, 1f);
    [ColorUsage(true, true)] public Color outerColor = new Color(1.4f, 0.5f, 2.6f, 1f);

    [Header("Widths")]
    public float coreWidth       = 0.05f;
    public float midWidthScale   = 2.4f;
    public float outerWidthScale = 5.0f;

    [Header("Rendering")]
    public int    sortingOrder     = 34;
    public string sortingLayerName = "Default";

    // ── Internals ──
    private Material  lineMat;
    private Transform holder;
    private readonly List<LineRenderer> pool = new List<LineRenderer>();
    private Coroutine running;
    private Transform graphicsT;

    // ─────────────────────────────────────────────────────────
    void Awake()
    {
        lineMat = MakeAdditiveMaterial();
        holder  = new GameObject("ElectricHorizontalArc_FX").transform;

        Transform g = transform.Find("Graphics");
        graphicsT = g != null ? g : transform;
    }

    void OnDestroy()
    {
        if (holder != null) Destroy(holder.gameObject);
    }

    // ─────────────────────────────────────────────────────────
    //  PUBLIC ENTRY
    // ─────────────────────────────────────────────────────────
    public void Slash()
    {
        if (running != null) StopCoroutine(running);
        running = StartCoroutine(SlashRoutine());
    }

    public void Stop()
    {
        if (running != null) StopCoroutine(running);
        running = null;
        HideAll();
    }

    // ─────────────────────────────────────────────────────────
    //  DRIVER
    // ─────────────────────────────────────────────────────────
    private IEnumerator SlashRoutine()
    {
        float facing  = graphicsT != null ? Mathf.Sign(graphicsT.localScale.x) : 1f;
        float total   = sweepDuration + holdDuration;
        float elapsed = 0f;
        float nextCrackle = 0f;

        while (elapsed < total)
        {
            elapsed += Time.unscaledDeltaTime;

            float rawT     = Mathf.Clamp01(elapsed / Mathf.Max(0.01f, sweepDuration));
            float progress = rawT * rawT * (3f - 2f * rawT); // smoothstep

            if (elapsed >= nextCrackle)
            {
                nextCrackle = elapsed + 1f / Mathf.Max(1f, crackleRate);
                Build(facing, progress);
            }

            float fade = 1f;
            if (elapsed > sweepDuration && holdDuration > 0f)
                fade = 1f - Mathf.Clamp01((elapsed - sweepDuration) / holdDuration);

            SetPoolAlpha(fade);
            yield return null;
        }

        HideAll();
        running = null;
    }

    // ─────────────────────────────────────────────────────────
    //  BUILD
    // ─────────────────────────────────────────────────────────
    private void Build(float facing, float progress)
    {
        HideAll();
        int index = 0;

        Vector3 p0 = ToWorld(startOffset,    facing);
        Vector3 p1 = ToWorld(control1Offset, facing);
        Vector3 p2 = ToWorld(control2Offset, facing);
        Vector3 p3 = ToWorld(endOffset,      facing);

        float tailT = progress * trailFalloff;

        Vector3[] pts = BuildPath(p0, p1, p2, p3, tailT, progress);

        if (pts.Length >= 2)
        {
            DrawLine(index++, pts, outerColor, coreWidth * outerWidthScale, sortingOrder);
            DrawLine(index++, pts, midColor,   coreWidth * midWidthScale,   sortingOrder + 1);
            DrawLine(index++, pts, coreColor,  coreWidth,                   sortingOrder + 2);
        }

        // Branches
        for (int b = 0; b < branchCount && pts.Length > 1; b++)
        {
            int     at   = Random.Range(1, pts.Length);
            Vector3 from = pts[at];
            Vector3 along = (pts[at] - pts[at - 1]).normalized;
            Vector3 perp  = new Vector3(-along.y, along.x, 0f)
                            * (Random.value < 0.5f ? 1f : -1f);
            Vector3 dir = (along * Random.Range(0.3f, 0.8f)
                         + perp  * Random.Range(0.2f, 0.7f)).normalized;

            Vector3[] br = BuildBranch(from, dir, branchLength * Random.Range(0.5f, 1f));

            DrawLine(index++, br, outerColor, coreWidth * outerWidthScale * 0.5f, sortingOrder);
            DrawLine(index++, br, midColor,   coreWidth * midWidthScale   * 0.5f, sortingOrder + 1);
            DrawLine(index++, br, coreColor,  coreWidth * 0.55f,                  sortingOrder + 2);
        }
    }

    // ─────────────────────────────────────────────────────────
    //  PATH BUILDER  — samples the bezier with perpendicular jitter
    // ─────────────────────────────────────────────────────────
    private Vector3[] BuildPath(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
                                float fromT, float toT)
    {
        int steps = Mathf.Max(2, pathResolution);
        var pts   = new List<Vector3>(steps + 1);

        for (int i = 0; i <= steps; i++)
        {
            float   t     = Mathf.Lerp(fromT, toT, (float)i / steps);
            Vector3 clean = Bezier(p0, p1, p2, p3, t);

            // Perpendicular direction at this point on the curve
            Vector3 tang = BezierTangent(p0, p1, p2, p3, t).normalized;
            Vector3 perp = new Vector3(-tang.y, tang.x, 0f);

            float n      = Mathf.PerlinNoise(i * curlFrequency * 0.1f, Time.time * 2f) - 0.5f;
            float offset = n * 2f * curl + Random.Range(-jitter, jitter);

            pts.Add(clean + perp * offset);
        }

        return pts.ToArray();
    }

    private Vector3[] BuildBranch(Vector3 from, Vector3 dir, float length)
    {
        int     steps = Mathf.Max(2, branchSegments);
        var     pts   = new Vector3[steps + 1];
        Vector3 pos   = from;
        Vector2 d     = dir;
        pts[0] = pos;
        float step = length / steps;

        for (int i = 1; i <= steps; i++)
        {
            d    = (d + Random.insideUnitCircle * 0.5f).normalized;
            pos += (Vector3)(d * step);
            pts[i] = pos;
        }

        return pts;
    }

    // ─────────────────────────────────────────────────────────
    //  BEZIER MATH
    // ─────────────────────────────────────────────────────────
    private static Vector3 Bezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return u*u*u*p0 + 3f*u*u*t*p1 + 3f*u*t*t*p2 + t*t*t*p3;
    }

    private static Vector3 BezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
    {
        float u = 1f - t;
        return 3f*u*u*(p1-p0) + 6f*u*t*(p2-p1) + 3f*t*t*(p3-p2);
    }

    // X is flipped by facing so the arc mirrors when the player turns around
    private Vector3 ToWorld(Vector2 offset, float facing)
        => transform.position + new Vector3(offset.x * facing, offset.y, 0f);

    // ─────────────────────────────────────────────────────────
    //  RENDER PLUMBING
    // ─────────────────────────────────────────────────────────
    private void DrawLine(int index, Vector3[] pts, Color col, float width, int order)
    {
        LineRenderer lr = GetLine(index);
        lr.positionCount = pts.Length;
        lr.SetPositions(pts);
        lr.widthCurve      = AnimationCurve.EaseInOut(0f, 0.35f, 1f, 1f);
        lr.widthMultiplier = width;
        lr.startColor      = col;
        lr.endColor        = col;
        lr.sortingOrder    = order;
        lr.sortingLayerName = sortingLayerName;
        lr.gameObject.SetActive(true);
    }

    private LineRenderer GetLine(int index)
    {
        while (pool.Count <= index)
        {
            var go = new GameObject($"HorizArc_{pool.Count}");
            go.transform.SetParent(holder, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.material          = lineMat;
            lr.useWorldSpace     = true;
            lr.numCapVertices    = 4;
            lr.numCornerVertices = 4;
            lr.alignment         = LineAlignment.View;
            lr.textureMode       = LineTextureMode.Stretch;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows    = false;
            go.SetActive(false);
            pool.Add(lr);
        }
        return pool[index];
    }

    private void SetPoolAlpha(float a)
    {
        foreach (var lr in pool)
        {
            if (!lr.gameObject.activeSelf) continue;
            Color s = lr.startColor; s.a = a; lr.startColor = s;
            Color e = lr.endColor;   e.a = a; lr.endColor   = e;
        }
    }

    private void HideAll()
    {
        foreach (var lr in pool)
            lr.gameObject.SetActive(false);
    }

    private Material MakeAdditiveMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");

        Material m = new Material(sh);
        if (m.HasProperty("_Surface"))  m.SetFloat("_Surface",  1f);
        if (m.HasProperty("_Blend"))    m.SetFloat("_Blend",    1f);
        if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
        if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
        if (m.HasProperty("_ZWrite"))   m.SetFloat("_ZWrite",   0f);
        m.renderQueue = 3000;
        return m;
    }

    // ─────────────────────────────────────────────────────────
    //  EDITOR GIZMO
    //  Cyan dot = start, Red dot = end, Yellow dots = handles.
    //  The GREEN LINE is exactly the path the lightning follows.
    //  Drag the offsets in the Inspector and watch it update live.
    // ─────────────────────────────────────────────────────────
#if UNITY_EDITOR
    [Header("Editor Preview")]
    public bool previewGizmo = true;

    private void OnDrawGizmosSelected()
    {
        if (!previewGizmo) return;

        Transform g = transform.Find("Graphics");
        float facing = g != null ? Mathf.Sign(g.localScale.x) : 1f;

        Vector3 p0 = ToWorld(startOffset,    facing);
        Vector3 p1 = ToWorld(control1Offset, facing);
        Vector3 p2 = ToWorld(control2Offset, facing);
        Vector3 p3 = ToWorld(endOffset,      facing);

        // Bezier path — this is exactly where the lightning goes
        Gizmos.color = new Color(0.4f, 1f, 0.4f, 1f);
        Vector3 prev = p0;
        for (int i = 1; i <= 40; i++)
        {
            float   t  = i / 40f;
            Vector3 pt = Bezier(p0, p1, p2, p3, t);
            Gizmos.DrawLine(prev, pt);
            prev = pt;
        }

        // Bezier handles
        Gizmos.color = new Color(1f, 1f, 0f, 0.5f);
        Gizmos.DrawLine(p0, p1);
        Gizmos.DrawLine(p3, p2);

        // Start / end / handle markers
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(p0, 0.12f);

        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(p3, 0.12f);

        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(p1, 0.08f);
        Gizmos.DrawWireSphere(p2, 0.08f);
    }
#endif
}