// ============================================================
//  TutorialManager.cs  –  Seventh Echo
//
//  Stage 1 intro tutorial. One component, builds its own UI.
//
//  FLOW (each card shows once, in this order where the level allows)
//    1. MOVEMENT   - on start. [A][D] move, [C] crouch, [SPACE] jump.
//                    Each line greys out as the player does it.
//    1b. ECHO SHARDS - first Echo Shard on screen and in range, after the
//                    MOVEMENT card has finished -> PAUSE. Explains the currency.
//    2. GUARD      - first Stalker on screen and in range -> PAUSE.
//                    Hold [G] to continue. Then an ATTACK hint ([F] / [V])
//                    that greys out as the player tries each slash.
//    3. PARRY      - first Despair on screen and in range -> PAUSE.
//                    Then a short reminder until the first perfect parry.
//    3b. DASH      - after the FIRST DESPAIR IS KILLED (and the PARRY card
//                    has shown), plus Dash Card Delay. Double-tap [A]/[D] to dash,
//                    keep holding the direction to keep dashing.
//    3c. SLIDE     - first Crushing Rock (SharpStoneCrusher) on screen and
//                    in range -> PAUSE. Dash, then [C] to slide under it.
//                    (If a crusher appears before DASH was taught, the
//                    SLIDE card also explains the dash.)
//    4. CHARGED STRIKE - ONLY when the player moves past the Charge Trigger
//                    Rocks (the small breakable rocks on the 2nd platform).
//                    No enemy kill triggers it. No rocks assigned = no card.
//                    -> PAUSE. Then a 3-step hint that tracks the
//                    hold V -> G -> V/F sequence (StoredChargeStrike).
//
//  SETUP
//    1. Hierarchy > Create Empty > name it "Tutorial". Add this component.
//    2. Leave Player / World Camera empty - they are found automatically.
//    3. Optional: assign a TMP Font Asset (otherwise TMP's default is used).
//    4. Project Settings > Input System Package > Update Mode must be
//       "Process Events In Dynamic Update" (the default), or the
//       "hold G to continue" input can't be read while the game is paused.
//
//  NOTES
//    • Enemy and player scripts are NOT modified. Enemies are detected by
//      type (StalkerAI / DespairAI), so every instance under
//      your "Enemy" parent is covered automatically.
//    • Positions use each enemy's SpriteRenderer bounds, so the large
//      Graphics child offsets (Prowler, Despair) don't break detection.
//    • Pause = Time.timeScale 0, re-asserted every frame so HitStop
//      can't un-pause the game when its freeze ends.
//    • Everything here runs on unscaled time.
// ============================================================
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

[DisallowMultipleComponent]
public class TutorialManager : MonoBehaviour
{
    public enum ContinueInput { HoldGuard, PressEnter }

    // ─────────────────────────────────────────────────────────
    //  INSPECTOR
    // ─────────────────────────────────────────────────────────
    [Header("References (auto-found if empty)")]
    public Transform player;
    public Camera worldCamera;
    [Tooltip("Optional. ONE font for the whole card (title, lines, footer). Leave empty to use TextMeshPro's default font.")]
    public TMP_FontAsset font;

    [Header("General")]
    public bool runTutorial = true;
    [Tooltip("Remember finished cards between play sessions (PlayerPrefs). Keep OFF while developing.")]
    public bool rememberCompleted = false;
    [Tooltip("Seconds after the scene starts before the MOVEMENT card appears.")]
    public float startDelay = 1.2f;

    [Header("Enemy Detection")]
    [Tooltip("The first Stalker must be on screen AND within this distance of the player.")]
    public float stalkerDetectRange = 14f;
    [Tooltip("The first Despair must be on screen AND within this distance of the player.")]
    public float despairDetectRange = 14f;
    [Tooltip("Ignore enemies this close to the screen edge (0-0.3 of the screen).")]
    [Range(0f, 0.3f)] public float viewportMargin = 0.06f;
    [Tooltip("The first Echo Shard must be on screen AND within this distance of the player.")]
    public float shardDetectRange = 10f;
    [Tooltip("The first Crushing Rock must be on screen AND within this distance of the player.")]
    public float crusherDetectRange = 16f;
    [Header("Charged Strike Trigger")]
    [Tooltip("Exact Hierarchy names of the rocks (upper/lower case doesn't matter). They are found automatically when you press Play - no dragging needed.")]
    public string[] chargeTriggerRockNames = { "TinyRock (14)", "TinyRock (21)", "Tinyrock (22)" };
    [Tooltip("Optional: drag rock objects here instead. ANY object works (no special component needed). Used together with the names above.")]
    public Transform[] chargeTriggerRockObjects;
    [Tooltip("How far past the last rock (units) the player must be.")]
    public float chargeTriggerMargin = 1f;
    [Tooltip("The player must be within this height (units) of the rocks - i.e. on the SAME floor. Stops it firing while walking underneath on the floor below.")]
    public float chargeFloorTolerance = 4f;

    [Header("Pausing")]
    public bool pauseOnStalker = true;
    public bool pauseOnDespair = true;
    public bool pauseOnCharge  = true;
    public bool pauseOnSlide   = true;
    public bool pauseOnShards  = true;
    [Tooltip("Pause all game audio while a card has the game paused.")]
    public bool pauseAudio = true;
    public ContinueInput continueInput = ContinueInput.HoldGuard;
    [Tooltip("How long G must be held to dismiss a paused card.")]
    public float continueHoldSeconds = 0.4f;
    [Tooltip("A paused card can't be dismissed before this many seconds (prevents skipping by accident).")]
    public float minReadSeconds = 0.8f;
    [Tooltip("How long a card stays up when its Pause toggle is OFF.")]
    public float unpausedCardSeconds = 7f;

    [Header("Hint Timeouts (seconds, 0 = never)")]
    public float introTimeout      = 30f;
    public float attackHintTimeout = 25f;
    public float parryHintTimeout  = 40f;
    public float dashHintTimeout   = 25f;
    [Tooltip("Seconds to wait after the first Despair is killed before the DASH card appears.")]
    public float dashCardDelay     = 2.5f;
    public float slideHintTimeout  = 40f;
    public float chargeHintTimeout = 40f;

    [Header("Look")]
    public Color panelColor  = new Color(0.035f, 0.03f, 0.075f, 0.88f);
    public Color accentColor = new Color(0.50f, 0.91f, 1.00f, 1f);
    public Color textColor   = new Color(0.92f, 0.94f, 1.00f, 1f);
    [Range(0f, 1f)] public float doneLineAlpha = 0.35f;
    [Tooltip("Card width in pixels (on a 1920x1080 reference screen).")]
    public float cardWidth = 1200f;
    [Tooltip("Title size. Same font as the lines, just larger.")]
    public float titleFontSize = 40f;
    public Color titleColor = new Color(0.74f, 0.95f, 1.00f, 1f);
    public float titleLetterSpacing = 10f;
    public float bodySize   = 30f;
    public float footerSize = 21f;
    [Tooltip("Where the TOP-CENTRE of the card sits on screen. X: 0 = left edge, 1 = right edge. Y: 0 = bottom, 1 = top. The card grows DOWNWARD from here, so it stays in the sky area above the player.")]
    public Vector2 cardPosition = new Vector2(0.435f, 0.9f);
    [Tooltip("OFF: paused cards use the same spot as hints (Card Position). ON: paused cards appear in the screen centre.")]
    public bool centrePausedCards = false;
    [Tooltip("How dark the screen gets behind a paused card.")]
    [Range(0f, 1f)] public float pauseDim = 0.55f;
    [Tooltip("Gap between the keys column and the description column (pixels).")]
    public float columnGap = 40f;

    [Header("Style (each effect can be switched off)")]
    [Tooltip("Dark top-to-bottom gradient. Bottom = Panel Color, top = Panel Top Color.")]
    public bool gradientPanel = true;
    public Color panelTopColor = new Color(0.07f, 0.055f, 0.15f, 0.94f);
    [Tooltip("Soft cyan glow around the top accent line.")]
    public bool topLineGlow = true;
    [Tooltip("Faint accent line down the left edge of the panel.")]
    public bool leftEdgeLine = true;
    [Tooltip("Fading divider line under the title.")]
    public bool titleDivider = true;
    [Tooltip("Soft glow behind the title letters.")]
    public bool titleGlow = true;
    [Tooltip("Glow on the keys column ([G], [V]...).")]
    public bool keyGlow = true;
    [Tooltip("Soft dark shadow under all text, for readability over bright backgrounds.")]
    public bool textShadow = true;
    [Tooltip("Glow along the 'hold G' progress bar.")]
    public bool progressGlow = true;
    [Range(0f, 1f)] public float glowStrength = 0.6f;

    [Header("Audio (optional)")]
    public AudioClip showClip;
    public AudioClip lineDoneClip;
    [Range(0f, 1f)] public float uiVolume = 0.6f;

    [Header("Debug")]
    public bool logEvents = true;

    // ─────────────────────────────────────────────────────────
    //  STEP IDS
    // ─────────────────────────────────────────────────────────
    private const string StepIntro   = "intro";
    private const string StepStalker = "stalker";
    private const string StepDespair = "despair";
    private const string StepCharge  = "charge";
    private const string StepDash    = "dash";
    private const string StepSlide   = "slide";
    private const string StepShards  = "shards";
    private static readonly string[] AllSteps =
        { StepIntro, StepShards, StepStalker, StepDespair, StepDash, StepSlide, StepCharge };
    private const string PrefsPrefix = "SE_Tutorial_";

    // ─────────────────────────────────────────────────────────
    //  RUNTIME
    // ─────────────────────────────────────────────────────────
    private PlayerInputActions input;
    private PlayerGuard        guard;
    private PlayerCombat       combat;
    private ChargedSlashFX     chargeFx;
    private PlayerState        playerState;
    private Renderer           playerRenderer;

    private readonly HashSet<string> done   = new HashSet<string>();
    private readonly HashSet<string> queued = new HashSet<string>();
    private readonly Queue<string>   queue  = new Queue<string>();
    private string current;

    private StalkerAI[] stalkers = new StalkerAI[0];
    private DespairAI[] despairs = new DespairAI[0];
    private SharpStoneCrusher[] crushers = new SharpStoneCrusher[0];
    private EchoShardPickup[]   shards   = new EchoShardPickup[0];
    private readonly Dictionary<Component, Renderer> rendererCache = new Dictionary<Component, Renderer>();
    private readonly HashSet<DespairAI> despairsSeenAlive = new HashSet<DespairAI>();
    private readonly List<DespairAI>    despairDeadBuffer = new List<DespairAI>();
    private bool despairKilled;

    // Charge trigger rocks: X range cached at Start (rocks crumble and respawn).
    private bool  useRockTrigger;
    private float rockMinX, rockMaxX, rockFloorY;
    private int   rockEntrySide;      // -1 = came from the left, +1 = from the right, 0 = not yet on that floor
    private bool  rockStartedInside;  // reached that floor already standing among the rocks
    private float scanTimer;
    private float refreshTimer;

    private bool paused;

    // ── UI ──
    private CanvasGroup       rootGroup;
    private Image             dim;
    private RectTransform     panelRT;
    private Image             flash;
    private TextMeshProUGUI   titleText;
    private GameObject[]      lineRows;     // one row per line
    private TextMeshProUGUI[] lineLeft;     // keys column (or the whole sentence)
    private TextMeshProUGUI[] lineRight;    // description column
    private LayoutElement[]   lineLeftLE;
    private CanvasGroup[]     lineGroups;
    private TextMeshProUGUI   footerText;
    private GameObject        progressTrack;
    private RectTransform     progressFill;
    private Coroutine         anim;
    private float             targetDim;
    private AudioSource       uiAudio;

    private const int MaxLines = 4;

    // ═════════════════════════════════════════════════════════
    //  LIFECYCLE
    // ═════════════════════════════════════════════════════════
    private void Awake()
    {
        input = new PlayerInputActions();

        uiAudio = gameObject.AddComponent<AudioSource>();
        uiAudio.playOnAwake         = false;
        uiAudio.spatialBlend        = 0f;
        uiAudio.ignoreListenerPause = true;   // UI sounds still play while paused

        BuildUI();
    }

    private void OnEnable()  { input.Player.Enable(); }

    private void OnDisable()
    {
        input.Player.Disable();
        if (paused) ResumeGame();   // never leave the game frozen
    }

    private void OnDestroy()
    {
        if (paused) ResumeGame();
        input?.Dispose();
    }

    private void Start()
    {
        if (player == null)
        {
            PlayerState ps = FindAnyObjectByType<PlayerState>();
            if (ps != null) player = ps.transform;
        }
        if (worldCamera == null) worldCamera = Camera.main;

        if (player != null)
        {
            guard    = player.GetComponent<PlayerGuard>();
            combat   = player.GetComponent<PlayerCombat>();
            chargeFx = player.GetComponent<ChargedSlashFX>();
            playerState = player.GetComponent<PlayerState>();

            Transform g = player.Find("Graphics");
            if (g != null) playerRenderer = g.GetComponent<SpriteRenderer>();
            if (playerRenderer == null) playerRenderer = player.GetComponentInChildren<SpriteRenderer>();
        }
        else
        {
            Debug.LogWarning("[Tutorial] No PlayerState found in the scene - tutorial disabled.");
            runTutorial = false;
        }

        if (rememberCompleted) LoadProgress();

        CacheChargeTriggerRocks();

        RefreshEnemyCaches();

        if (!runTutorial) return;
        Enqueue(StepIntro);
        StartCoroutine(Runner());
    }

    private void Update()
    {
        if (!runTutorial || player == null) return;

        // Enemy scans 10x per second is plenty, and cheap.
        scanTimer -= Time.unscaledDeltaTime;
        if (scanTimer > 0f) return;
        scanTimer = 0.1f;

        refreshTimer -= 0.1f;
        if (refreshTimer <= 0f) RefreshEnemyCaches();

        // Wait until the MOVEMENT card is finished so it isn't cut short.
        if (!Handled(StepShards) && done.Contains(StepIntro) && AnyShardInView()) Enqueue(StepShards);
        if (!Handled(StepStalker) && AnyStalkerInView()) Enqueue(StepStalker);
        if (!Handled(StepDespair) && AnyDespairInView()) Enqueue(StepDespair);
        if (!Handled(StepSlide) && AnyCrusherInView()) Enqueue(StepSlide);
        TrackDespairDeaths();
        CheckChargeRocksPassed();

        // DASH only after the first Despair has been killed AND the PARRY card is done.
        if (despairKilled && done.Contains(StepDespair) && !Handled(StepDash)) Enqueue(StepDash);
    }

    private void LateUpdate()
    {
        // HitStop restores timeScale to 1 when its freeze ends - keep the pause.
        if (paused && Time.timeScale != 0f) Time.timeScale = 0f;

        if (footerText != null && footerText.gameObject.activeSelf)
        {
            float p = 0.6f + 0.4f * Mathf.Sin(Time.unscaledTime * 4f);
            footerText.alpha = p;
        }
    }

    // ═════════════════════════════════════════════════════════
    //  STEP QUEUE
    // ═════════════════════════════════════════════════════════
    private bool Handled(string id) => done.Contains(id) || queued.Contains(id) || current == id;

    private void Enqueue(string id)
    {
        if (Handled(id)) return;
        queued.Add(id);
        queue.Enqueue(id);
        if (logEvents) Debug.Log($"[Tutorial] Queued '{id}'");
    }

    private IEnumerator Runner()
    {
        while (true)
        {
            if (queue.Count > 0)
            {
                current = queue.Dequeue();
                queued.Remove(current);

                // Already covered by another card (e.g. DASH taught on the SLIDE card).
                if (done.Contains(current)) { current = null; continue; }

                switch (current)
                {
                    case StepIntro:   yield return IntroStep();   break;
                    case StepStalker: yield return StalkerStep(); break;
                    case StepDespair: yield return DespairStep(); break;
                    case StepCharge:  yield return ChargeStep();  break;
                    case StepDash:    yield return DashStep();    break;
                    case StepSlide:   yield return SlideStep();   break;
                    case StepShards:  yield return ShardsStep();  break;
                }

                Complete(current);
                current = null;
            }
            yield return null;
        }
    }

    private void Complete(string id)
    {
        done.Add(id);
        if (rememberCompleted) { PlayerPrefs.SetInt(PrefsPrefix + id, 1); PlayerPrefs.Save(); }
        if (logEvents) Debug.Log($"[Tutorial] Completed '{id}'");
    }

    private void LoadProgress()
    {
        foreach (string id in AllSteps)
            if (PlayerPrefs.GetInt(PrefsPrefix + id, 0) == 1) done.Add(id);
    }

    [ContextMenu("Reset Saved Tutorial Progress")]
    private void ResetSavedProgress()
    {
        foreach (string id in AllSteps)
            PlayerPrefs.DeleteKey(PrefsPrefix + id);
        PlayerPrefs.Save();
        Debug.Log("[Tutorial] Saved progress cleared.");
    }

    /// <summary>A newer card is waiting, so hints should step aside.</summary>
    private bool Interrupted => queue.Count > 0;

    private static bool TimedOut(float t, float limit) => limit > 0f && t >= limit;

    // ═════════════════════════════════════════════════════════
    //  STEPS
    // ═════════════════════════════════════════════════════════

    // ── 1. MOVEMENT ──────────────────────────────────────────
    private IEnumerator IntroStep()
    {
        yield return WaitReal(startDelay);

        ShowCard("MOVEMENT", new[]
        {
            $"{K("A")} {K("D")}|Move left and right",
            $"{K("C")}|Crouch",
            $"{K("SPACE")}|Jump"
        }, false, null);

        bool moved = false, crouched = false, jumped = false;
        float moveHeld = 0f, t = 0f;

        while (true)
        {
            float dt = Time.unscaledDeltaTime;
            t += dt;

            if (!moved)
            {
                if (Mathf.Abs(MoveX()) > 0.5f) moveHeld += dt;
                if (moveHeld >= 0.35f) { moved = true; MarkDone(0); }
            }
            if (!crouched && CrouchPressed()) { crouched = true; MarkDone(1); }
            if (!jumped   && JumpPressed())   { jumped   = true; MarkDone(2); }

            if (moved && crouched && jumped) { yield return WaitReal(0.9f); break; }
            if (TimedOut(t, introTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── 1b. ECHO SHARDS (first shard seen) ──────────────────
    private IEnumerator ShardsStep()
    {
        yield return PausedCard("ECHO SHARDS", new[]
        {
            "Echo Shards are crystallised fragments of power, and the currency of this world.",
            "Collect them to strengthen your health and attack power.",
            "Fallen enemies leave them behind, and some lie hidden in places that are hard to reach."
        }, pauseOnShards);
    }

    // ── 2. GUARD (first Stalker) + ATTACK hint ───────────────
    private IEnumerator StalkerStep()
    {
        yield return PausedCard("GUARD", new[]
        {
            $"Press and hold {K("G")} to block incoming attacks.",
            $"You can also crouch with {K("C")} and hold {K("G")} to guard while crouching."
        }, pauseOnStalker);

        ShowCard("ATTACK", new[]
        {
            $"{K("F")}|Horizontal slash",
            $"{K("V")}|Vertical slash"
        }, false, null);

        bool f = false, v = false;
        float t = 0f;
        while (true)
        {
            t += Time.unscaledDeltaTime;
            if (!f && AttackPressed())   { f = true; MarkDone(0); }
            if (!v && VerticalPressed()) { v = true; MarkDone(1); }

            if (f && v) { yield return WaitReal(0.9f); break; }
            if (TimedOut(t, attackHintTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── 3. PARRY (first Despair) + reminder ──────────────────
    private IEnumerator DespairStep()
    {
        yield return PausedCard("PARRY", new[]
        {
            "Some enemies block most of your attacks. Learn to parry.",
            $"Press {K("G")} just as the enemy is about to hit, then quickly press {K("V")} for a devastating lightning arc strike.",
            $"You can also press {K("F")} right after a parry for a horizontal lightning slash."
        }, pauseOnDespair);

        ShowCard("PARRY", new[]
        {
            $"{K("G")} then {K("V")}|Parry into lightning strike",
            $"{K("G")} then {K("F")}|Parry into lightning slash"
        }, false, null);

        float t = 0f;
        while (true)
        {
            t += Time.unscaledDeltaTime;

            if (guard != null && guard.IsRiposteWindowOpen)   // a perfect parry just happened
            {
                MarkDone(0); MarkDone(1);
                yield return WaitReal(1.2f);
                break;
            }
            if (!AnyDespairAlive() || TimedOut(t, parryHintTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── 4. CHARGED STRIKE (player moved past the breakable rocks) ──
    private IEnumerator ChargeStep()
    {
        yield return PausedCard("CHARGED STRIKE", new[]
        {
            $"Press and hold {K("V")} until the charge is complete.",
            $"Still holding {K("V")}, tap {K("G")} once. The swing is cancelled, but the lightning stays charged around you.",
            $"Move close to an enemy and press {K("V")} to unleash devastating damage, or {K("F")} for a horizontal sweep that deals double."
        }, pauseOnCharge);

        ShowCard("CHARGED STRIKE", new[]
        {
            $"Hold {K("V")}|Charge fully",
            $"Tap {K("G")} while holding {K("V")}|Cancel the swing, keep the lightning",
            $"{K("V")} or {K("F")}|Unleash it near an enemy"
        }, false, null);

        float chargeNeeded = chargeFx != null ? chargeFx.chargeSeconds : 4f;
        bool charged = false, stored = false, released = false;
        bool wasFull = false;
        float t = 0f;

        while (true)
        {
            t += Time.unscaledDeltaTime;

            bool full = combat != null && combat.IsChargingVertical &&
                        combat.VerticalChargeTime >= chargeNeeded;

            if (!charged && full) { charged = true; MarkDone(0); }

            // PlayerCombat ends the charge inside the G callback (same frame),
            // so check "was full LAST frame" when G goes down.
            if (charged && !stored && wasFull && GuardPressed()) { stored = true; MarkDone(1); }

            if (stored && !released && (VerticalPressed() || AttackPressed())) { released = true; MarkDone(2); }

            wasFull = full;

            if (released) { yield return WaitReal(1.0f); break; }
            if (TimedOut(t, chargeHintTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── 3b. DASH (after the PARRY card) ──────────────────────
    private IEnumerator DashStep()
    {
        yield return WaitReal(dashCardDelay);

        ShowCard("DASH", new[]
        {
            $"{K("A")} {K("A")}  or  {K("D")} {K("D")}|Double-tap to dash",
            $"Hold {K("A")} or {K("D")}|Keep dashing"
        }, false, null);

        bool dashed = false, held = false;
        float dashTime = 0f, t = 0f;

        while (true)
        {
            float dt = Time.unscaledDeltaTime;
            t += dt;

            bool dashing = playerState != null && playerState.isDashing;
            if (dashing)
            {
                if (!dashed) { dashed = true; MarkDone(0); }
                dashTime += dt;
                if (!held && dashTime >= 0.6f) { held = true; MarkDone(1); }
            }
            else dashTime = 0f;

            if (dashed && held) { yield return WaitReal(0.9f); break; }
            if (TimedOut(t, dashHintTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── 3c. SLIDE (first Crushing Rock) ──────────────────────
    private IEnumerator SlideStep()
    {
        // Crusher reached before the DASH card? Teach the dash here as well.
        bool teachDash = !done.Contains(StepDash);
        var lines = new List<string> { "Crushing rocks slam down, rise, and strike again." };
        if (teachDash)
            lines.Add($"Double-tap {K("A")} or {K("D")} to dash, and keep holding the direction to keep dashing.");
        lines.Add($"While dashing forward, press {K("C")} to slide and pass beneath them.");
        lines.Add("Time your slide through the gap before the rock comes down.");

        yield return PausedCard("SLIDE", lines.ToArray(), pauseOnSlide);

        if (teachDash)
        {
            queued.Remove(StepDash);   // the separate DASH card is no longer needed
            Complete(StepDash);
        }

        ShowCard("SLIDE", new[]
        {
            $"Dash, then {K("C")}|Slide under the rocks"
        }, false, null);

        float t = 0f;
        while (true)
        {
            t += Time.unscaledDeltaTime;

            if (playerState != null && playerState.isSliding)
            {
                MarkDone(0);
                yield return WaitReal(1.0f);
                break;
            }
            if (TimedOut(t, slideHintTimeout) || Interrupted) break;
            yield return null;
        }

        yield return HideCard();
    }

    // ── Shared: card that pauses until the player continues ──
    private IEnumerator PausedCard(string title, string[] lines, bool pause)
    {
        if (!pause)
        {
            ShowCard(title, lines, false, null);
            float t = 0f;
            while (t < unpausedCardSeconds && !Interrupted) { t += Time.unscaledDeltaTime; yield return null; }
            yield return HideCard();
            yield break;
        }

        PauseGame();
        string footer = continueInput == ContinueInput.HoldGuard
            ? $"Hold {K("G")} to continue"
            : $"Press {K("ENTER")} to continue";
        ShowCard(title, lines, true, footer);

        yield return WaitForContinue();

        yield return HideCard();
        ResumeGame();
    }

    private IEnumerator WaitForContinue()
    {
        float shown = 0f, held = 0f;
        // Require a FRESH press: if G is already down (player was blocking),
        // they must release it first so the card isn't skipped unread.
        bool armed = !ContinueHeld();

        while (true)
        {
            float dt = Time.unscaledDeltaTime;
            shown += dt;
            bool down = ContinueHeld();

            if (!armed)
            {
                if (!down) armed = true;
            }
            else if (shown >= minReadSeconds)
            {
                if (continueInput == ContinueInput.PressEnter)
                {
                    if (EnterPressed()) break;
                }
                else
                {
                    held = down ? held + dt : 0f;
                    SetProgress(held / Mathf.Max(0.01f, continueHoldSeconds));
                    if (held >= continueHoldSeconds) break;
                }
            }
            yield return null;
        }
        SetProgress(1f);
    }

    // ═════════════════════════════════════════════════════════
    //  PAUSE
    // ═════════════════════════════════════════════════════════
    private void PauseGame()
    {
        paused = true;
        Time.timeScale = 0f;
        if (pauseAudio) AudioListener.pause = true;
        if (logEvents) Debug.Log("[Tutorial] Game paused");
    }

    private void ResumeGame()
    {
        paused = false;
        Time.timeScale = 1f;
        AudioListener.pause = false;
        if (logEvents) Debug.Log("[Tutorial] Game resumed");
    }

    // ═════════════════════════════════════════════════════════
    //  INPUT  (own PlayerInputActions instance - same bindings)
    // ═════════════════════════════════════════════════════════
    private float MoveX()           => input.Player.Move.ReadValue<Vector2>().x;
    private bool  CrouchPressed()   => input.Player.Crouch.WasPressedThisFrame();
    private bool  JumpPressed()     => input.Player.Jump.WasPressedThisFrame();
    private bool  GuardPressed()    => input.Player.Block.WasPressedThisFrame();
    private bool  VerticalPressed() => input.Player.VerticalAttack.WasPressedThisFrame();
    // Attack uses a MultiTap interaction; WasPressedThisFrame reads the raw press.
    private bool  AttackPressed()   => input.Player.Attack.WasPressedThisFrame();

    private bool ContinueHeld() =>
        continueInput == ContinueInput.HoldGuard
            ? input.Player.Block.IsPressed()
            : (Keyboard.current != null && Keyboard.current.enterKey.isPressed);

    private bool EnterPressed() =>
        Keyboard.current != null &&
        (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame);

    // ═════════════════════════════════════════════════════════
    //  ENEMY DETECTION
    // ═════════════════════════════════════════════════════════
    private void RefreshEnemyCaches()
    {
        refreshTimer = 2f;
        stalkers = FindObjectsByType<StalkerAI>(FindObjectsInactive.Exclude);
        despairs = FindObjectsByType<DespairAI>(FindObjectsInactive.Exclude);
        crushers = FindObjectsByType<SharpStoneCrusher>(FindObjectsInactive.Exclude);
        shards   = FindObjectsByType<EchoShardPickup>(FindObjectsInactive.Exclude);
    }

    private bool AnyStalkerInView()
    {
        foreach (StalkerAI s in stalkers)
        {
            if (s == null || !s.isActiveAndEnabled) continue;
            StalkerHealth h = s.GetComponent<StalkerHealth>();
            if (h != null && h.IsDead) continue;
            if (InView(s, stalkerDetectRange)) return true;
        }
        return false;
    }

    private bool AnyDespairInView()
    {
        foreach (DespairAI d in despairs)
            if (d != null && d.isActiveAndEnabled && InView(d, despairDetectRange)) return true;
        return false;
    }

    private bool AnyShardInView()
    {
        foreach (EchoShardPickup s in shards)
        {
            if (s == null || !s.isActiveAndEnabled) continue;
            SpriteRenderer sr = s.GetComponentInChildren<SpriteRenderer>();
            if (sr != null && !sr.enabled) continue;   // already collected / hidden
            if (InView(s, shardDetectRange)) return true;
        }
        return false;
    }

    private bool AnyCrusherInView()
    {
        foreach (SharpStoneCrusher c in crushers)
            if (c != null && c.isActiveAndEnabled && InView(c, crusherDetectRange)) return true;
        return false;
    }

    private bool AnyDespairAlive()
    {
        foreach (DespairAI d in despairs)
            if (d != null && d.isActiveAndEnabled) return true;
        return false;
    }

    // Collect the trigger rocks: by name (default) + any dragged objects.
    private List<Transform> ResolveTriggerRocks(bool warn)
    {
        var found = new List<Transform>();

        if (chargeTriggerRockObjects != null)
            foreach (Transform t in chargeTriggerRockObjects)
                if (t != null && !found.Contains(t)) found.Add(t);

        if (chargeTriggerRockNames != null && chargeTriggerRockNames.Length > 0)
        {
            Transform[] all = FindObjectsByType<Transform>(FindObjectsInactive.Include);
            foreach (string raw in chargeTriggerRockNames)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string want = raw.Trim();
                Transform hit = null;
                int matches = 0;
                foreach (Transform t in all)
                {
                    if (t == null || !t.gameObject.scene.IsValid()) continue;   // skip prefabs/assets
                    if (string.Equals(t.name.Trim(), want, System.StringComparison.OrdinalIgnoreCase))
                    {
                        if (hit == null) hit = t;
                        matches++;
                    }
                }
                if (hit == null)
                {
                    if (warn) Debug.LogWarning($"[Tutorial] Charge trigger rock '{want}' NOT found in the scene - check the exact name.");
                    continue;
                }
                if (warn && matches > 1)
                    Debug.LogWarning($"[Tutorial] {matches} objects are named '{want}' - using the first one ({hit.position}).");
                if (!found.Contains(hit)) found.Add(hit);
            }
        }
        return found;
    }

    private static Bounds RockBounds(Transform t)
    {
        Renderer r = t.GetComponentInChildren<Renderer>(true);
        if (r != null) return r.bounds;
        Collider2D c = t.GetComponentInChildren<Collider2D>(true);
        if (c != null) return c.bounds;
        return new Bounds(t.position, Vector3.zero);
    }

    private void CacheChargeTriggerRocks()
    {
        useRockTrigger = false;
        List<Transform> rocks = ResolveTriggerRocks(true);

        if (rocks.Count == 0 || player == null)
        {
            Debug.LogWarning("[Tutorial] No charge trigger rocks found - the CHARGED STRIKE card will NOT show.");
            return;
        }

        rockMinX = float.MaxValue;
        rockMaxX = float.MinValue;
        float ySum = 0f;
        foreach (Transform t in rocks)
        {
            Bounds b = RockBounds(t);
            rockMinX = Mathf.Min(rockMinX, b.min.x);
            rockMaxX = Mathf.Max(rockMaxX, b.max.x);
            ySum += b.center.y;
        }
        rockFloorY     = ySum / rocks.Count;
        rockEntrySide  = 0;
        rockStartedInside = false;
        useRockTrigger = true;

        if (logEvents)
            Debug.Log($"[Tutorial] Charge trigger: {rocks.Count} rocks found, X {rockMinX:F1} to {rockMaxX:F1}, floor Y {rockFloorY:F1}");
    }

    // Fires the moment the player, ON THE ROCKS' FLOOR, has crossed the whole
    // group of rocks and is past the last one. Direction is learned from the
    // side the player came from, so it works whichever way that floor runs.
    private void CheckChargeRocksPassed()
    {
        if (!useRockTrigger || Handled(StepCharge)) return;

        Vector3 pc = PlayerCentre();
        if (Mathf.Abs(pc.y - rockFloorY) > chargeFloorTolerance) return;   // not on that floor

        float x = pc.x;
        bool passed = false;

        if (x < rockMinX)
        {
            if (rockEntrySide == +1 || rockStartedInside) passed = x < rockMinX - chargeTriggerMargin;
            else if (rockEntrySide == 0) rockEntrySide = -1;
        }
        else if (x > rockMaxX)
        {
            if (rockEntrySide == -1 || rockStartedInside) passed = x > rockMaxX + chargeTriggerMargin;
            else if (rockEntrySide == 0) rockEntrySide = +1;
        }
        else if (rockEntrySide == 0)
        {
            rockStartedInside = true;   // landed on that floor right among the rocks
        }

        if (passed)
        {
            if (logEvents) Debug.Log("[Tutorial] Player moved past the charge trigger rocks");
            Enqueue(StepCharge);
        }
    }

    // EnemyDeathEffect disables DespairAI, or the object is destroyed -
    // either way it is no longer live.
    private void TrackDespairDeaths()
    {
        if (despairKilled) return;

        foreach (DespairAI d in despairs)
            if (d != null && d.isActiveAndEnabled) despairsSeenAlive.Add(d);

        despairDeadBuffer.Clear();
        foreach (DespairAI d in despairsSeenAlive)
            if (d == null || (!d.enabled && d.gameObject.activeInHierarchy)) despairDeadBuffer.Add(d);

        if (despairDeadBuffer.Count == 0) return;
        foreach (DespairAI d in despairDeadBuffer) despairsSeenAlive.Remove(d);

        despairKilled = true;
        if (logEvents) Debug.Log("[Tutorial] First Despair killed");
    }

    private bool InView(Component enemy, float range)
    {
        if (worldCamera == null) worldCamera = Camera.main;
        if (worldCamera == null) return false;

        Vector3 p = EnemyCentre(enemy);
        if (Vector2.Distance(PlayerCentre(), p) > range) return false;

        Vector3 vp = worldCamera.WorldToViewportPoint(p);
        float m = viewportMargin;
        return vp.z > 0f && vp.x > m && vp.x < 1f - m && vp.y > m && vp.y < 1f - m;
    }

    private Vector3 EnemyCentre(Component enemy)
    {
        if (!rendererCache.TryGetValue(enemy, out Renderer r) || r == null)
        {
            Transform g = enemy.transform.Find("Graphics");
            r = g != null ? g.GetComponent<SpriteRenderer>() : null;
            if (r == null) r = enemy.GetComponentInChildren<SpriteRenderer>();
            rendererCache[enemy] = r;
        }
        return r != null ? r.bounds.center : enemy.transform.position;
    }

    private Vector3 PlayerCentre() =>
        playerRenderer != null ? playerRenderer.bounds.center : player.position;

    // ═════════════════════════════════════════════════════════
    //  UI
    // ═════════════════════════════════════════════════════════
    private string K(string key) =>
        $"<color=#{ColorUtility.ToHtmlStringRGB(accentColor)}><b>[{key}]</b></color>";

    private void ShowCard(string title, string[] lines, bool pausedLayout, string footer)
    {
        titleText.text = title;

        // Lines written "keys|description" become two columns. The keys column
        // is MEASURED (widest key text on this card + gap), so the description
        // can never overlap the keys, whatever the text or font.
        float keyCol = 0f;
        for (int i = 0; i < lines.Length && i < MaxLines; i++)
        {
            int bar = lines[i].IndexOf('|');
            if (bar < 0) continue;
            float w = lineLeft[i].GetPreferredValues(lines[i].Substring(0, bar)).x;
            if (w > keyCol) keyCol = w;
        }
        if (keyCol > 0f) keyCol += columnGap;

        for (int i = 0; i < MaxLines; i++)
        {
            bool used = i < lines.Length;
            lineRows[i].SetActive(used);
            if (!used) continue;

            int bar = lines[i].IndexOf('|');
            bool twoCol = bar >= 0;

            lineLeft[i].text             = twoCol ? lines[i].Substring(0, bar) : lines[i];
            lineLeft[i].textWrappingMode = twoCol ? TextWrappingModes.NoWrap : TextWrappingModes.Normal;
            lineLeftLE[i].minWidth       = twoCol ? keyCol : -1f;
            lineLeftLE[i].preferredWidth = twoCol ? keyCol : -1f;
            lineLeftLE[i].flexibleWidth  = twoCol ? 0f : 1f;

            lineRight[i].gameObject.SetActive(twoCol);
            if (twoCol) lineRight[i].text = lines[i].Substring(bar + 1);

            lineGroups[i].alpha = 1f;
        }

        bool hasFooter = !string.IsNullOrEmpty(footer);
        footerText.gameObject.SetActive(hasFooter);
        if (hasFooter) footerText.text = footer;
        progressTrack.SetActive(hasFooter && continueInput == ContinueInput.HoldGuard);
        SetProgress(0f);

        bool centre = pausedLayout && centrePausedCards;
        panelRT.pivot     = centre ? new Vector2(0.5f, 0.5f) : new Vector2(0.5f, 1f);   // top-centre = grows downward
        panelRT.anchorMin = panelRT.anchorMax = centre ? new Vector2(0.5f, 0.5f) : cardPosition;
        panelRT.anchoredPosition = Vector2.zero;
        targetDim = pausedLayout ? pauseDim : 0f;

        LayoutRebuilder.ForceRebuildLayoutImmediate(panelRT);

        if (anim != null) StopCoroutine(anim);
        anim = StartCoroutine(AnimateIn());
        Play(showClip);
    }

    private IEnumerator AnimateIn()
    {
        const float dur = 0.3f;
        float t = 0f;
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float e = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / dur), 3f);   // ease-out cubic
            rootGroup.alpha       = e;
            panelRT.localScale    = Vector3.one * Mathf.Lerp(1.06f, 1f, e);
            flash.color           = new Color(1f, 1f, 1f, Mathf.Lerp(0.55f, 0f, e));
            dim.color             = new Color(0f, 0f, 0f, targetDim * e);
            yield return null;
        }
        rootGroup.alpha    = 1f;
        panelRT.localScale = Vector3.one;
        flash.color        = new Color(1f, 1f, 1f, 0f);
        dim.color          = new Color(0f, 0f, 0f, targetDim);
        anim = null;
    }

    private IEnumerator HideCard()
    {
        if (anim != null) { StopCoroutine(anim); anim = null; }
        const float dur = 0.22f;
        float startA = rootGroup.alpha, startDim = dim.color.a, t = 0f;
        while (t < dur)
        {
            t += Time.unscaledDeltaTime;
            float k = Mathf.Clamp01(t / dur);
            rootGroup.alpha = Mathf.Lerp(startA, 0f, k);
            dim.color       = new Color(0f, 0f, 0f, Mathf.Lerp(startDim, 0f, k));
            yield return null;
        }
        rootGroup.alpha = 0f;
        dim.color       = new Color(0f, 0f, 0f, 0f);
    }

    private void MarkDone(int line)
    {
        if (line < 0 || line >= MaxLines || lineGroups[line].alpha <= doneLineAlpha + 0.01f) return;
        lineGroups[line].alpha = doneLineAlpha;
        Play(lineDoneClip);
    }

    private void SetProgress(float k)
    {
        if (progressFill == null) return;
        progressFill.localScale = new Vector3(Mathf.Clamp01(k), 1f, 1f);
    }

    private void Play(AudioClip clip)
    {
        if (clip != null && uiAudio != null) uiAudio.PlayOneShot(clip, uiVolume);
    }

    private IEnumerator WaitReal(float seconds)
    {
        float t = 0f;
        while (t < seconds) { t += Time.unscaledDeltaTime; yield return null; }
    }

    // ── Build the canvas in code (no prefab needed) ──────────
    private void BuildUI()
    {
        GameObject canvasGO = new GameObject("TutorialCanvas", typeof(RectTransform));
        canvasGO.transform.SetParent(transform, false);

        Canvas canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500;

        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 0.5f;

        rootGroup = canvasGO.AddComponent<CanvasGroup>();
        rootGroup.alpha          = 0f;
        rootGroup.interactable   = false;
        rootGroup.blocksRaycasts = false;

        // Full-screen dim behind paused cards
        dim = NewImage("Dim", canvasGO.transform, new Color(0f, 0f, 0f, 0f));
        Stretch(dim.rectTransform);

        // One font for everything + the shared text materials (shadow / glow)
        BuildTextMaterials();

        // Panel
        Image panel = NewImage("Panel", canvasGO.transform, panelColor);
        if (gradientPanel)
        {
            panel.sprite = GradientSprite(true, panelColor, panelTopColor);
            panel.color  = Color.white;   // colours come from the gradient sprite
        }
        panelRT = panel.rectTransform;
        panelRT.pivot     = new Vector2(0.5f, 0.5f);
        panelRT.sizeDelta = new Vector2(cardWidth, 0f);

        VerticalLayoutGroup vlg = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding                = new RectOffset(48, 48, 28, 26);
        vlg.spacing                = 12f;
        vlg.childAlignment         = TextAnchor.UpperLeft;
        vlg.childControlWidth      = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandWidth  = true;
        vlg.childForceExpandHeight = false;

        ContentSizeFitter fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        fitter.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

        // Thin accent line along the top edge
        Image accent = NewImage("AccentLine", panel.transform, accentColor);
        accent.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        RectTransform aRT = accent.rectTransform;
        aRT.anchorMin = new Vector2(0f, 1f);
        aRT.anchorMax = new Vector2(1f, 1f);
        aRT.pivot     = new Vector2(0.5f, 1f);
        aRT.sizeDelta = new Vector2(0f, 3f);
        aRT.anchoredPosition = Vector2.zero;

        if (topLineGlow)
        {
            Color g0 = new Color(accentColor.r, accentColor.g, accentColor.b, 0f);
            Color g1 = new Color(accentColor.r, accentColor.g, accentColor.b, 0.45f * glowStrength);

            // glow spilling above the panel (fades upward)
            Image up = NewImage("TopGlowOut", panel.transform, Color.white);
            up.sprite = GradientSprite(true, g1, g0);
            up.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            RectTransform uRT = up.rectTransform;
            uRT.anchorMin = new Vector2(0f, 1f); uRT.anchorMax = new Vector2(1f, 1f);
            uRT.pivot = new Vector2(0.5f, 0f);  uRT.sizeDelta = new Vector2(0f, 14f);
            uRT.anchoredPosition = Vector2.zero;

            // glow inside the panel (fades downward)
            Image dn = NewImage("TopGlowIn", panel.transform, Color.white);
            dn.sprite = GradientSprite(true, g0, g1);
            dn.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            RectTransform dRT = dn.rectTransform;
            dRT.anchorMin = new Vector2(0f, 1f); dRT.anchorMax = new Vector2(1f, 1f);
            dRT.pivot = new Vector2(0.5f, 1f);  dRT.sizeDelta = new Vector2(0f, 22f);
            dRT.anchoredPosition = new Vector2(0f, -3f);
        }

        if (leftEdgeLine)
        {
            Image edge = NewImage("LeftEdge", panel.transform,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.35f));
            edge.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            RectTransform eRT = edge.rectTransform;
            eRT.anchorMin = new Vector2(0f, 0f); eRT.anchorMax = new Vector2(0f, 1f);
            eRT.pivot = new Vector2(0f, 0.5f);  eRT.sizeDelta = new Vector2(3f, 0f);
            eRT.anchoredPosition = Vector2.zero;
        }

        // Title
        titleText = NewText("Title", panel.transform, titleFontSize, titleColor);
        titleText.fontStyle        = FontStyles.Bold;
        titleText.characterSpacing = titleLetterSpacing;
        if (titleMat != null) titleText.fontSharedMaterial = titleMat;

        if (titleDivider)
        {
            Image div = NewImage("TitleDivider", panel.transform, Color.white);
            div.sprite = GradientSprite(false,
                new Color(accentColor.r, accentColor.g, accentColor.b, 0.6f),
                new Color(accentColor.r, accentColor.g, accentColor.b, 0f));
            LayoutElement dle = div.gameObject.AddComponent<LayoutElement>();
            dle.minHeight = 1f; dle.preferredHeight = 1f;
        }

        // Body lines (each with its own CanvasGroup so a finished line can fade
        // as a whole, key colours included)
        lineRows   = new GameObject[MaxLines];
        lineLeft   = new TextMeshProUGUI[MaxLines];
        lineRight  = new TextMeshProUGUI[MaxLines];
        lineLeftLE = new LayoutElement[MaxLines];
        lineGroups = new CanvasGroup[MaxLines];
        for (int i = 0; i < MaxLines; i++)
        {
            GameObject row = new GameObject("Line" + i, typeof(RectTransform));
            row.transform.SetParent(panel.transform, false);
            HorizontalLayoutGroup h = row.AddComponent<HorizontalLayoutGroup>();
            h.spacing                = 0f;
            h.childAlignment         = TextAnchor.UpperLeft;
            h.childControlWidth      = true;
            h.childControlHeight     = true;
            h.childForceExpandWidth  = false;
            h.childForceExpandHeight = false;
            lineRows[i]   = row;
            lineGroups[i] = row.AddComponent<CanvasGroup>();

            lineLeft[i]   = NewText("Keys", row.transform, bodySize, textColor);
            lineLeftLE[i] = lineLeft[i].gameObject.AddComponent<LayoutElement>();
            if (keyMat != null) lineLeft[i].fontSharedMaterial = keyMat;

            lineRight[i]  = NewText("Description", row.transform, bodySize, textColor);
            LayoutElement rle = lineRight[i].gameObject.AddComponent<LayoutElement>();
            rle.flexibleWidth = 1f;
        }

        // Footer ("Hold [G] to continue")
        footerText = NewText("Footer", panel.transform, footerSize, textColor);
        footerText.alignment = TextAlignmentOptions.Right;

        // Hold progress bar
        Image track = NewImage("ProgressTrack", panel.transform, new Color(1f, 1f, 1f, 0.12f));
        LayoutElement le = track.gameObject.AddComponent<LayoutElement>();
        le.minHeight = 3f; le.preferredHeight = 3f;
        progressTrack = track.gameObject;

        Image fill = NewImage("ProgressFill", track.transform, accentColor);
        progressFill = fill.rectTransform;
        Stretch(progressFill);
        progressFill.pivot      = new Vector2(0f, 0.5f);
        progressFill.localScale = new Vector3(0f, 1f, 1f);

        if (progressGlow)
        {
            Image pg = NewImage("ProgressGlow", fill.transform, Color.white);
            pg.sprite = SoftBandSprite(new Color(accentColor.r, accentColor.g, accentColor.b, 0.7f * glowStrength));
            RectTransform pRT = pg.rectTransform;
            pRT.anchorMin = new Vector2(0f, 0.5f); pRT.anchorMax = new Vector2(1f, 0.5f);
            pRT.pivot = new Vector2(0.5f, 0.5f);  pRT.sizeDelta = new Vector2(0f, 12f);
            pRT.anchoredPosition = Vector2.zero;
        }

        // White flash on appear (drawn last = on top)
        flash = NewImage("Flash", panel.transform, new Color(1f, 1f, 1f, 0f));
        flash.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
        Stretch(flash.rectTransform);
    }

    private Image NewImage(string name, Transform parent, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Image img = go.AddComponent<Image>();
        img.color         = color;
        img.raycastTarget = false;
        return img;
    }

    private TextMeshProUGUI NewText(string name, Transform parent, float size, Color color)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        TextMeshProUGUI t = go.AddComponent<TextMeshProUGUI>();
        if (cardFont != null) t.font = cardFont;
        if (bodyMat  != null) t.fontSharedMaterial = bodyMat;
        t.fontSize          = size;
        t.extraPadding      = true;   // room for glow / shadow
        t.color             = color;
        t.richText          = true;
        t.textWrappingMode  = TextWrappingModes.Normal;
        t.alignment         = TextAlignmentOptions.Left;
        t.raycastTarget     = false;
        return t;
    }

    // ── Text materials: one font, three looks ───────────────
    private TMP_FontAsset cardFont;
    private Material bodyMat, keyMat, titleMat;

    private void BuildTextMaterials()
    {
        ShaderUtilities.GetShaderPropertyIDs();   // make sure the TMP shader IDs are ready
        cardFont = font != null ? font : TMP_Settings.defaultFontAsset;
        if (cardFont == null || cardFont.material == null) return;

        bodyMat  = new Material(cardFont.material) { name = "Tutorial Body" };
        keyMat   = new Material(cardFont.material) { name = "Tutorial Keys" };
        titleMat = new Material(cardFont.material) { name = "Tutorial Title" };

        if (textShadow)
            foreach (Material m in new[] { bodyMat, keyMat, titleMat }) ApplyShadow(m);

        if (keyGlow)   ApplyGlow(keyMat,   0.55f * glowStrength);
        if (titleGlow) ApplyGlow(titleMat, 0.75f * glowStrength);
    }

    private static void ApplyShadow(Material m)
    {
        if (!m.HasProperty(ShaderUtilities.ID_UnderlayColor)) return;   // shader without underlay
        m.EnableKeyword(ShaderUtilities.Keyword_Underlay);
        m.SetColor(ShaderUtilities.ID_UnderlayColor,    new Color(0f, 0f, 0f, 0.8f));
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetX,  0f);
        m.SetFloat(ShaderUtilities.ID_UnderlayOffsetY,  -0.6f);
        m.SetFloat(ShaderUtilities.ID_UnderlayDilate,   0.1f);
        m.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.4f);
    }

    private void ApplyGlow(Material m, float amount)
    {
        if (!m.HasProperty(ShaderUtilities.ID_GlowColor)) return;       // shader without glow
        m.EnableKeyword(ShaderUtilities.Keyword_Glow);
        m.SetColor(ShaderUtilities.ID_GlowColor, new Color(accentColor.r, accentColor.g, accentColor.b, amount));
        m.SetFloat(ShaderUtilities.ID_GlowOffset, 0f);
        m.SetFloat(ShaderUtilities.ID_GlowInner,  0.05f);
        m.SetFloat(ShaderUtilities.ID_GlowOuter,  0.35f);
        m.SetFloat(ShaderUtilities.ID_GlowPower,  0.75f);
    }

    // 1-pixel-wide gradient texture -> sprite (vertical: a = bottom, b = top).
    private static Sprite GradientSprite(bool vertical, Color a, Color b, int size = 64)
    {
        Texture2D tex = new Texture2D(vertical ? 1 : size, vertical ? size : 1, TextureFormat.RGBA32, false);
        tex.wrapMode   = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        for (int i = 0; i < size; i++)
        {
            Color c = Color.Lerp(a, b, i / (size - 1f));
            if (vertical) tex.SetPixel(0, i, c); else tex.SetPixel(i, 0, c);
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
    }

    // Vertical band that is brightest in the middle (for the progress-bar glow).
    private static Sprite SoftBandSprite(Color c, int size = 32)
    {
        Texture2D tex = new Texture2D(1, size, TextureFormat.RGBA32, false);
        tex.wrapMode   = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        for (int i = 0; i < size; i++)
        {
            float t = 1f - Mathf.Abs(i / (size - 1f) * 2f - 1f);
            tex.SetPixel(0, i, new Color(c.r, c.g, c.b, c.a * t * t));
        }
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 1, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // Scene view (select the Tutorial object): cyan box = the rocks' floor
    // zone, cyan lines = the trigger points on either side.
    private void OnDrawGizmosSelected()
    {
        List<Transform> rocks = ResolveTriggerRocks(false);
        if (rocks.Count == 0) return;

        float minX = float.MaxValue, maxX = float.MinValue, ySum = 0f;
        foreach (Transform t in rocks)
        {
            Bounds b = RockBounds(t);
            minX = Mathf.Min(minX, b.min.x); maxX = Mathf.Max(maxX, b.max.x);
            ySum += b.center.y;
        }
        float y = ySum / rocks.Count;

        Gizmos.color = new Color(0.5f, 0.9f, 1f, 0.35f);
        Gizmos.DrawWireCube(new Vector3((minX + maxX) * 0.5f, y, 0f),
                            new Vector3(maxX - minX, chargeFloorTolerance * 2f, 0f));
        Gizmos.color = new Color(0.5f, 0.9f, 1f, 1f);
        float l = minX - chargeTriggerMargin, r = maxX + chargeTriggerMargin;
        Gizmos.DrawLine(new Vector3(l, y - chargeFloorTolerance, 0f), new Vector3(l, y + chargeFloorTolerance, 0f));
        Gizmos.DrawLine(new Vector3(r, y - chargeFloorTolerance, 0f), new Vector3(r, y + chargeFloorTolerance, 0f));
    }

    private static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}