using System.Collections;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using TMPro;
using Unity.Cinemachine;

/// <summary>
/// PlayerDeathSequence.cs  –  Seventh Echo
///
/// The cinematic death:
///   1. Health hits 0  -> the whole game drops into SLOW MOTION instantly.
///   2. The Death animation plays out in slow motion.
///   3. When the Death clip finishes -> the game PAUSES (timeScale 0).
///   4. The screen slowly bleeds RED, then the death text fades in.
///   5. The death menu appears:
///        V  Restart from checkpoint   (hidden until a Checkpoint has been reached)
///        F  Restart from beginning
///        G  Quit                      (press G twice - stops accidental quits)
///
///   It also RESPAWNS the player at the active checkpoint when the scene
///   reloads (see Checkpoint.cs). That runs late in Start (execution order
///   20000) so ParallaxLayer has already recorded the level-start camera,
///   and Cinemachine is told the player was warped so the camera snaps
///   instead of panning across the whole level.
///
/// SETUP
///   • Put this on the Player ROOT (same object as PlayerHealth).
///   • PlayerHealth.Die() calls Begin() - nothing else to wire.
///   • The red overlay + text are built in code (no Canvas setup needed).
///   • Optional: drag a TMP Font Asset into "Font" (same one TutorialManager uses
///     keeps the game consistent). Empty = TextMeshPro's default font.
///
/// WHY HitStop IS DISABLED ON DEATH
///   HitStop always restores timeScale to 1 when a freeze ends. The killing blow
///   (and any hit landing during slow-mo) would snap the game back to full speed.
///   Disabling the HitStop component makes Freeze() a no-op; its OnDisable also
///   restores the physics step safely. The scene reload brings it back.
///
/// Everything here runs on UNSCALED time so it keeps working while the game
/// is slowed or paused.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(20000)]   // after ParallaxLayer (10000) - see summary
public class PlayerDeathSequence : MonoBehaviour
{
    [Header("Slow Motion")]
    [Tooltip("Game speed while the death animation plays. 0.3 = 30% speed.")]
    [Range(0.05f, 1f)] public float slowMotionScale = 0.3f;

    [Header("Pit / Fall Death")]
    [Tooltip("Real seconds the frozen camera watches the player drop out of frame before the death screen. 0 = instant.")]
    public float fallScreenDelay = 0.3f;

    [Header("Death Animation")]
    [Tooltip("Exact name of the death state in the Player Animator (Base Layer).")]
    public string deathStateName = "Death";
    [Tooltip("Safety net (real seconds). If the Death state is never detected, pause anyway after this long.")]
    public float maxWaitForAnimation = 4f;
    [Tooltip("Extra real seconds to hold on the final frame before pausing.")]
    public float holdAfterAnimation = 0.15f;

    [Header("Red Tint")]
    [Tooltip("Faint red that appears immediately on death (during slow-mo). 0 = none.")]
    [Range(0f, 1f)] public float deathMomentTint = 0.15f;
    [Tooltip("Final red strength once the game is paused.")]
    [Range(0f, 1f)] public float finalTint = 0.55f;
    [Tooltip("Real seconds for the red to fade in after the pause.")]
    public float tintFadeDuration = 1.6f;
    [Tooltip("Deep blood red reads more serious than pure (1,0,0) red.")]
    public Color tintColor = new Color(0.45f, 0.02f, 0.03f, 1f);
    [Tooltip("Darkened edges on top of the red - focuses the eye on the text.")]
    [Range(0f, 1f)] public float vignetteStrength = 0.6f;

    [Header("Text")]
    public string titleText = "THE ECHO FADES";
    public string checkpointLabel = "Restart from checkpoint";
    public string beginningLabel  = "Restart from beginning";
    public string quitLabel       = "Quit";
    public string quitConfirmLabel = "Press again to quit";
    public TMP_FontAsset font;
    public float titleFontSize    = 84f;
    public float subtitleFontSize = 30f;
    [Tooltip("Letter spacing on the title. Wide spacing = cinematic.")]
    public float titleCharacterSpacing = 18f;
    public Color titleColor    = new Color(0.93f, 0.88f, 0.84f, 1f);   // bone white
    public Color subtitleColor = new Color(0.80f, 0.74f, 0.70f, 1f);
    [Tooltip("Colour of the key letters (V / F / G).")]
    public Color keyColor      = new Color(1f, 0.78f, 0.55f, 1f);    // warm ember
    [Tooltip("Real seconds after the red finishes before the title fades in.")]
    public float titleDelay = 0.2f;
    public float titleFadeDuration = 1.2f;
    [Tooltip("Real seconds after the title before the menu appears.")]
    public float subtitleDelay = 0.8f;

    [Header("Menu Keys")]
    public Key checkpointKey = Key.V;
    public Key beginningKey  = Key.F;
    public Key quitKey       = Key.G;
    [Tooltip("Gamepad: A/Cross = checkpoint, X/Square = beginning, B/Circle = quit.")]
    public bool allowGamepad = true;
    [Tooltip("Input is ignored until the menu is visible + this many real seconds (stops attack-mashing from choosing an option).")]
    public float restartInputDelay = 0.5f;
    [Tooltip("Quit needs a second press within this many real seconds.")]
    public float quitConfirmWindow = 3f;
    [Tooltip("Optional: scene for 'Restart from beginning'. Empty = reload the current scene.")]
    public string beginningSceneName = "";

    [Header("Checkpoint Respawn")]
    [Tooltip("Move the player to the active checkpoint when the scene loads.")]
    public bool spawnAtCheckpoint = true;

    [Header("Audio")]
    [Tooltip("Silence ALL music and sound the instant the player dies. Only the death sound " +
             "(PlayerHealth's own AudioSource, which ignores the pause) keeps playing.")]
    public bool pauseAllAudioOnDeath = true;
    [Tooltip("Only used when 'Pause All Audio On Death' is OFF: pitch all playing audio down during slow-mo. Restored on restart.")]
    public bool slowAudioPitch = true;
    [Range(0.3f, 1f)] public float slowAudioPitchValue = 0.75f;

    // ── Runtime ──
    public bool IsRunning { get; private set; }

    private Animator animator;
    private float baseFixedDeltaTime;
    private float targetTimeScale = 1f;
    private bool  lockTimeScale;
    private bool  acceptRestart;
    private float acceptRestartAt;
    private bool  restarting;

    private CanvasGroup redGroup, vignetteGroup, titleGroup, subtitleGroup;
    private Image redImage;
    private TextMeshProUGUI subtitleTMP;
    private float quitArmedUntil = -1f;
    private bool  showCheckpointOption;
    private AudioSource[] pitchedSources;

    // ═══════════════════════════════════════════════════════════════════════

    void Awake()
    {
        animator = GetComponentInChildren<Animator>();   // Animator lives on Graphics

        baseFixedDeltaTime = Time.fixedDeltaTime;
        if (baseFixedDeltaTime < 0.005f || baseFixedDeltaTime > 0.1f)
            baseFixedDeltaTime = 0.02f;
    }

    void Start()
    {
        if (spawnAtCheckpoint) TrySpawnAtCheckpoint();
    }

    private void TrySpawnAtCheckpoint()
    {
        if (!CheckpointData.HasCheckpoint) return;
        if (CheckpointData.SceneName != SceneManager.GetActiveScene().name) return;

        Vector3 target = CheckpointData.Position;
        target.z = transform.position.z;
        Vector3 delta = target - transform.position;

        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.position = target;
            rb.linearVelocity = Vector2.zero;
        }
        transform.position = target;
        Physics2D.SyncTransforms();

        // Snap every Cinemachine camera to the new position (no long pan).
        CinemachineCore.OnTargetObjectWarped(transform, delta);
        foreach (CinemachineCamera cam in FindObjectsByType<CinemachineCamera>(FindObjectsInactive.Exclude))
            cam.PreviousStateIsValid = false;

        Debug.Log($"[PlayerDeathSequence] Respawned at checkpoint {CheckpointData.Order} ({target})");
    }

    void Update()
    {
        // HitStop / TutorialManager / anything else may write timeScale.
        // While the death sequence owns time, re-assert it every frame.
        if (lockTimeScale && !restarting && !Mathf.Approximately(Time.timeScale, targetTimeScale))
            SetTimeScale(targetTimeScale);

        if (acceptRestart && !restarting && Time.unscaledTime >= acceptRestartAt)
            HandleMenuInput();

        // Quit confirmation expired -> back to the normal label.
        if (quitArmedUntil > 0f && Time.unscaledTime > quitArmedUntil)
        {
            quitArmedUntil = -1f;
            RefreshMenuText();
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  ENTRY POINT - called by PlayerHealth.Die()
    // ═══════════════════════════════════════════════════════════════════════

    /// <param name="fellIntoPit">
    /// true  = fell into a KillZone: camera freezes, no slow-mo / death anim,
    ///         straight to the death screen.
    /// false = killed in combat: full slow-mo cinematic.
    /// </param>
    public void Begin(bool fellIntoPit = false)
    {
        if (IsRunning) return;
        IsRunning = true;

        // Stop HitStop from ever snapping timeScale back to 1.
        if (HitStop.Instance != null) HitStop.Instance.enabled = false;

        BuildOverlay();

        // Music and every other sound stop on the frame of death.
        // The death sound plays on an AudioSource with ignoreListenerPause, so it carries on.
        if (pauseAllAudioOnDeath) AudioListener.pause = true;

        if (fellIntoPit)
        {
            FreezeCamera();
            StartCoroutine(FallSequence());
            return;
        }

        // 1. Slow motion - immediately.
        targetTimeScale = slowMotionScale;
        lockTimeScale   = true;
        SetTimeScale(slowMotionScale);

        if (slowAudioPitch && !pauseAllAudioOnDeath) PitchAudio(slowAudioPitchValue);

        StartCoroutine(Sequence());
    }

    private IEnumerator Sequence()
    {
        // Faint red at the moment of death (quick, real time).
        if (deathMomentTint > 0f)
            StartCoroutine(FadeGroup(redGroup, 0f, deathMomentTint / Mathf.Max(finalTint, 0.01f), 0.25f));

        // 2. Wait for the Death animation to finish (in slow-mo).
        yield return WaitForDeathAnimation();

        if (holdAfterAnimation > 0f)
            yield return new WaitForSecondsRealtime(holdAfterAnimation);

        yield return ShowDeathScreen();
    }

    private IEnumerator FallSequence()
    {
        // Camera is already frozen - let the player drop out of frame for a
        // moment (real time), with the red starting, then pause.
        if (deathMomentTint > 0f)
            StartCoroutine(FadeGroup(redGroup, 0f, deathMomentTint / Mathf.Max(finalTint, 0.01f), 0.2f));

        if (fallScreenDelay > 0f)
            yield return new WaitForSecondsRealtime(fallScreenDelay);

        yield return ShowDeathScreen();
    }

    /// <summary>Pause -> red bleed -> title -> menu. Shared by both death types.</summary>
    private IEnumerator ShowDeathScreen()
    {
        // 3. Pause the entire game.
        lockTimeScale   = true;
        targetTimeScale = 0f;
        SetTimeScale(0f);
        AudioListener.pause = true;   // freeze world audio with the world

        // 4. Bleed red slowly.
        float from = redGroup.alpha;
        StartCoroutine(FadeGroup(vignetteGroup, 0f, 1f, tintFadeDuration));
        yield return FadeGroup(redGroup, from, 1f, tintFadeDuration);

        // Title.
        yield return new WaitForSecondsRealtime(titleDelay);
        yield return FadeGroup(titleGroup, 0f, 1f, titleFadeDuration);

        // Menu.
        yield return new WaitForSecondsRealtime(subtitleDelay);
        yield return FadeGroup(subtitleGroup, 0f, 1f, 0.6f);

        acceptRestart   = true;
        acceptRestartAt = Time.unscaledTime + restartInputDelay;
    }

    private IEnumerator WaitForDeathAnimation()
    {
        float start = Time.unscaledTime;
        bool seenDeathState = false;

        while (Time.unscaledTime - start < maxWaitForAnimation)
        {
            if (animator != null && animator.isActiveAndEnabled)
            {
                AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);

                if (info.IsName(deathStateName))
                {
                    seenDeathState = true;
                    // Clip is non-looping (Loop Time off) - 1 = last frame reached.
                    if (!animator.IsInTransition(0) && info.normalizedTime >= 1f)
                        yield break;
                }
            }
            yield return null;
        }

        Debug.LogWarning(seenDeathState
            ? "[PlayerDeathSequence] Death animation took longer than Max Wait - pausing anyway."
            : $"[PlayerDeathSequence] Never entered Animator state '{deathStateName}' - check the name / isDead transition. Pausing anyway.");
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  RESTART
    // ═══════════════════════════════════════════════════════════════════════

    private void HandleMenuInput()
    {
        Keyboard kb = Keyboard.current;
        Gamepad  pad = allowGamepad ? Gamepad.current : null;

        bool checkpoint = (kb != null && kb[checkpointKey].wasPressedThisFrame)
                       || (pad != null && pad.buttonSouth.wasPressedThisFrame);
        bool beginning  = (kb != null && kb[beginningKey].wasPressedThisFrame)
                       || (pad != null && pad.buttonWest.wasPressedThisFrame);
        bool quit       = (kb != null && kb[quitKey].wasPressedThisFrame)
                       || (pad != null && pad.buttonEast.wasPressedThisFrame);

        if (checkpoint && showCheckpointOption) { RestartFromCheckpoint(); return; }
        if (beginning)                          { RestartFromBeginning();  return; }

        if (quit)
        {
            if (quitArmedUntil > 0f && Time.unscaledTime <= quitArmedUntil)
            {
                QuitGame();
            }
            else
            {
                quitArmedUntil = Time.unscaledTime + quitConfirmWindow;
                RefreshMenuText();
            }
        }
    }

    private void RestartFromCheckpoint()
    {
        // CheckpointData is kept - Start() on the reloaded scene moves the player there.
        LoadScene(SceneManager.GetActiveScene().name);
    }

    private void RestartFromBeginning()
    {
        CheckpointData.Clear();
        LoadScene(string.IsNullOrEmpty(beginningSceneName)
            ? SceneManager.GetActiveScene().name
            : beginningSceneName);
    }

    private void LoadScene(string scene)
    {
        ReleaseTime();
        SceneManager.LoadScene(scene);
    }

    private void QuitGame()
    {
        ReleaseTime();
        Debug.Log("[PlayerDeathSequence] Quit");
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    /// <summary>Always leave time and audio clean before leaving.</summary>
    private void ReleaseTime()
    {
        restarting    = true;
        lockTimeScale = false;
        Time.timeScale      = 1f;
        Time.fixedDeltaTime = baseFixedDeltaTime;
        AudioListener.pause = false;
        PitchAudio(1f);
    }

    void OnDestroy()
    {
        // Safety: if the object dies mid-sequence (scene change etc.), never
        // leave the game slowed, paused or muted.
        if (IsRunning && !restarting)
        {
            Time.timeScale      = 1f;
            Time.fixedDeltaTime = baseFixedDeltaTime;
            AudioListener.pause = false;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  HELPERS
    // ═══════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Stops every camera driver so the view stays where it is.
    /// Main Camera has CinemachineBrain + CameraFollowXY + SmartCameraFollow -
    /// all three must stop, or one of them keeps chasing the player down the pit.
    /// The scene reload on restart brings them all back.
    /// </summary>
    private void FreezeCamera()
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        CinemachineBrain brain = cam.GetComponent<CinemachineBrain>();
        if (brain != null) brain.enabled = false;

        CameraFollowXY followXY = cam.GetComponent<CameraFollowXY>();
        if (followXY != null) followXY.enabled = false;

        SmartCameraFollow smart = cam.GetComponent<SmartCameraFollow>();
        if (smart != null) smart.enabled = false;
    }

    private void SetTimeScale(float scale)
    {
        Time.timeScale = scale;
        // Keep physics smooth in slow-mo; never let the step go to 0.
        Time.fixedDeltaTime = baseFixedDeltaTime * Mathf.Max(scale, 0.01f);
    }

    private void PitchAudio(float pitch)
    {
        if (pitch < 0.999f)
        {
            pitchedSources = FindObjectsByType<AudioSource>(FindObjectsInactive.Exclude);
            foreach (AudioSource s in pitchedSources)
                if (s != null) s.pitch *= pitch;
        }
        else if (pitchedSources != null)
        {
            foreach (AudioSource s in pitchedSources)
                if (s != null) s.pitch = Mathf.Max(0.1f, s.pitch / slowAudioPitchValue);
            pitchedSources = null;
        }
    }

    private IEnumerator FadeGroup(CanvasGroup g, float from, float to, float duration)
    {
        if (g == null) yield break;
        float t = 0f;
        duration = Mathf.Max(0.01f, duration);
        while (t < duration)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.SmoothStep(0f, 1f, t / duration);
            g.alpha = Mathf.Lerp(from, to, k);
            yield return null;
        }
        g.alpha = to;
    }

    // ═══════════════════════════════════════════════════════════════════════
    //  OVERLAY (built in code)
    // ═══════════════════════════════════════════════════════════════════════

    private void BuildOverlay()
    {
        GameObject canvasGO = new GameObject("DeathOverlay");
        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 900;   // above HealthUI and the Tutorial card (500)

        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 0.5f;

        // 1. Flat red layer. Alpha on the Image = final strength; CanvasGroup fades it.
        redGroup = NewLayer("RedTint", canvasGO.transform, out redImage);
        Color rc = tintColor; rc.a = finalTint;
        redImage.color = rc;

        // 2. Dark vignette (generated texture, no asset needed).
        vignetteGroup = NewLayer("Vignette", canvasGO.transform, out Image vig);
        vig.sprite = MakeVignetteSprite(256);
        vig.color  = new Color(0f, 0f, 0f, vignetteStrength);

        // 3. Text.
        TMP_FontAsset f = font != null ? font : TMP_Settings.defaultFontAsset;
        Material textMat = MakeShadowMaterial(f);

        TextMeshProUGUI title = NewText("Title", canvasGO.transform, f, textMat,
                                        titleText, titleFontSize, titleColor, new Vector2(0f, 40f));
        title.fontStyle        = FontStyles.Bold;
        title.characterSpacing = titleCharacterSpacing;
        titleGroup = title.gameObject.AddComponent<CanvasGroup>();

        showCheckpointOption = CheckpointData.HasCheckpoint
                            && CheckpointData.SceneName == SceneManager.GetActiveScene().name;

        subtitleTMP = NewText("Menu", canvasGO.transform, f, textMat,
                              "", subtitleFontSize, subtitleColor, new Vector2(0f, -110f));
        ((RectTransform)subtitleTMP.transform).sizeDelta = new Vector2(1600f, 220f);
        subtitleTMP.characterSpacing = 3f;
        subtitleTMP.lineSpacing      = 25f;
        RefreshMenuText();
        subtitleGroup = subtitleTMP.gameObject.AddComponent<CanvasGroup>();

        redGroup.alpha = vignetteGroup.alpha = titleGroup.alpha = subtitleGroup.alpha = 0f;
    }

    private void RefreshMenuText()
    {
        if (subtitleTMP == null) return;
        string k = ColorUtility.ToHtmlStringRGB(keyColor);
        string Line(Key key, string label) => $"<color=#{k}><b>{KeyName(key)}</b></color>   {label}";

        bool armed = quitArmedUntil > 0f && Time.unscaledTime <= quitArmedUntil;

        string text = "";
        if (showCheckpointOption) text += Line(checkpointKey, checkpointLabel) + "\n";
        text += Line(beginningKey, beginningLabel) + "\n";
        text += Line(quitKey, armed ? quitConfirmLabel : quitLabel);
        subtitleTMP.text = text;
    }

    private static string KeyName(Key key)
    {
        string n = key.ToString();
        return n.EndsWith("Key") ? n.Substring(0, n.Length - 3) : n;
    }

    private CanvasGroup NewLayer(string name, Transform parent, out Image img)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;

        img = go.AddComponent<Image>();
        img.raycastTarget = false;

        CanvasGroup g = go.AddComponent<CanvasGroup>();
        g.interactable = false; g.blocksRaycasts = false;
        return g;
    }

    private TextMeshProUGUI NewText(string name, Transform parent, TMP_FontAsset f, Material mat,
                                    string text, float size, Color color, Vector2 pos)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        RectTransform rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.sizeDelta = new Vector2(1600f, 140f);
        rt.anchoredPosition = pos;

        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        if (f != null) t.font = f;
        if (mat != null) t.fontSharedMaterial = mat;
        t.text = text;
        t.fontSize = size;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.raycastTarget = false;
        return t;
    }

    private Material MakeShadowMaterial(TMP_FontAsset f)
    {
        if (f == null || f.material == null) return null;
        Material m = new Material(f.material) { name = "Death Text" };
        if (!m.HasProperty(ShaderUtilities.ID_UnderlayColor)) return m;   // shader without underlay
        // Soft dark underlay so bone-white text stays readable on red.
        m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
        m.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.85f));
        m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.6f);
        m.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.2f);
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.6f);
        return m;
    }

    private Sprite MakeVignetteSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        Color32[] px = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float dx = (x - half) / half, dy = (y - half) / half;
            float d  = Mathf.Sqrt(dx * dx + dy * dy);           // 0 centre, ~1.41 corners
            float a  = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.35f, d));
            px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }
}