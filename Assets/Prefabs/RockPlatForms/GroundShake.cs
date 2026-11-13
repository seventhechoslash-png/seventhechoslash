// ============================================================
//  GroundShake.cs  –  Seventh Echo
//
//  Earthquake-style VERTICAL camera shake: the view kicks DOWN first,
//  then springs UP and settles, like the ground just took a hit.
//
//  HOW IT WORKS
//    The offset is applied to the camera ONLY while it is being rendered
//    (URP beginCameraRendering / endCameraRendering) and removed straight
//    after. So:
//      • Cinemachine, your camera scripts and your parallax never see it,
//        and nothing can drift or accumulate.
//      • Only what the camera is looking at is affected. Nothing in the
//        world moves.
//
//  USE
//    GroundShake.ShakeIfVisible(bounds, amplitude, duration, frequency)
//        -> shakes ONLY if those world bounds are inside the camera view.
//    GroundShake.Shake(amplitude, duration, frequency)
//        -> shakes unconditionally.
//
//  SETUP: none. The component creates itself the first time it is used.
//         SharpStoneCrusher calls it.
//
//  NOTES
//    • Uses unscaled time, so hit-stop does not freeze the shake.
//    • Overlapping shakes add together, clamped by MaxOffset.
//    • Never touches gravityScale (project rule).
// ============================================================
using UnityEngine;
using UnityEngine.Rendering;
using System.Collections.Generic;

public class GroundShake : MonoBehaviour
{
    private struct ShakeEvent
    {
        public float start, duration, amplitude, frequency;
    }

    /// <summary>Largest total camera offset allowed, in world units.</summary>
    public static float MaxOffset = 1.2f;

    private static GroundShake instance;

    private readonly List<ShakeEvent> shakes = new List<ShakeEvent>();
    private Camera  shakenCamera;
    private Vector3 applied;
    private bool    hasApplied;

    // ─────────────────────────────────────────────────────────
    //  PUBLIC API
    // ─────────────────────────────────────────────────────────

    /// <summary>Shake the camera. Amplitude is in world units (0.2-0.5 is strong).</summary>
    public static void Shake(float amplitude, float duration, float frequency = 11f)
    {
        if (!Application.isPlaying) return;
        Instance.Add(amplitude, duration, frequency);
    }

    /// <summary>True if the world-space bounds are inside the main camera's view.</summary>
    public static bool IsVisible(Bounds bounds, float margin = 0f)
    {
        Camera cam = Camera.main;
        if (cam == null) return false;

        // Give the box real depth so the frustum test works for flat 2D bounds.
        Vector3 size = bounds.size;
        size.z = Mathf.Max(size.z, 1f);
        bounds.size = size;

        if (margin > 0f) bounds.Expand(margin * 2f);

        return GeometryUtility.TestPlanesAABB(GeometryUtility.CalculateFrustumPlanes(cam), bounds);
    }

    /// <summary>Shake only if the bounds are on screen. Returns true if it shook.</summary>
    public static bool ShakeIfVisible(Bounds bounds, float amplitude, float duration,
                                      float frequency = 11f, float margin = 0f)
    {
        if (!IsVisible(bounds, margin)) return false;
        Shake(amplitude, duration, frequency);
        return true;
    }

    // ─────────────────────────────────────────────────────────
    private static GroundShake Instance
    {
        get
        {
            if (instance == null)
            {
                GameObject go = new GameObject("GroundShake");
                instance = go.AddComponent<GroundShake>();
            }
            return instance;
        }
    }

    private void Add(float amplitude, float duration, float frequency)
    {
        if (amplitude <= 0f || duration <= 0f) return;

        shakes.Add(new ShakeEvent
        {
            start     = Time.unscaledTime,
            duration  = duration,
            amplitude = amplitude,
            frequency = Mathf.Max(0.5f, frequency)
        });
    }

    private void OnEnable()
    {
        instance = this;
        RenderPipelineManager.beginCameraRendering += OnBeginCamera;
        RenderPipelineManager.endCameraRendering   += OnEndCamera;
    }

    private void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
        RenderPipelineManager.endCameraRendering   -= OnEndCamera;
        Restore();
        if (instance == this) instance = null;
    }

    // ─────────────────────────────────────────────────────────
    //  Offset the camera for the render only.
    // ─────────────────────────────────────────────────────────
    private void OnBeginCamera(ScriptableRenderContext context, Camera cam)
    {
        if (cam.cameraType != CameraType.Game) return;
        if (cam != Camera.main) return;
        if (shakes.Count == 0) return;

        float y = CurrentOffset();
        if (Mathf.Approximately(y, 0f)) return;

        applied = new Vector3(0f, y, 0f);
        cam.transform.position += applied;
        shakenCamera = cam;
        hasApplied   = true;
    }

    private void OnEndCamera(ScriptableRenderContext context, Camera cam)
    {
        if (hasApplied && cam == shakenCamera) Restore();
    }

    private void Restore()
    {
        if (hasApplied && shakenCamera != null)
            shakenCamera.transform.position -= applied;

        hasApplied   = false;
        shakenCamera = null;
        applied      = Vector3.zero;
    }

    // Damped oscillation. The first half-cycle goes DOWN (negative),
    // then up, then settles: a ground impact.
    private float CurrentOffset()
    {
        float now = Time.unscaledTime;
        float y = 0f;

        for (int i = shakes.Count - 1; i >= 0; i--)
        {
            ShakeEvent s = shakes[i];
            float age = now - s.start;

            if (age >= s.duration)
            {
                shakes.RemoveAt(i);
                continue;
            }

            float k     = age / s.duration;
            float decay = (1f - k) * (1f - k);

            y += -s.amplitude * decay * Mathf.Sin(age * s.frequency * Mathf.PI * 2f);
        }

        return Mathf.Clamp(y, -MaxOffset, MaxOffset);
    }
}