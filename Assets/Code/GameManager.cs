using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;

// New values are appended at the end so any serialized GameState values keep their meaning.
// Eat and Return restore the students' original loop (Rise -> Eat -> Return, commit 6c76088).
public enum GameState { Intro, Rise, Surface, Title, Eat, Return, Day }

/// <summary>
/// Drives the lantern shark's days. Everything follows ONE clock that runs at a constant speed
/// (secondsPerGameHour) - no skipped or fast-forwarded time, and the player is never forced to move.
///
///   Title -> Intro -> Day (18:00, get ready) -> [Rise (19:00) -> Eat -> Return (05:00) -> Day (07:00)] x days
///   ... GAME OVER (Surface) -> Title.   Every 24 h from the start hour (18:00) is one day survived.
///
/// The idea (diel vertical migration + the ocean's carbon pump):
///   Lantern sharks live at the edge of the midnight zone. At night they swim up to feed, and swim
///   back down before sunrise. The carbon in the prey they ate is released down in the deep - part
///   of how the ocean moves carbon to the deep sea.
///
///   Rise   : 19:00 - feeding time. Swim up from home (the midnight / twilight boundary) through the
///            deep, dodging the dangers (DangerSpawner). Reaching the feeding zone starts Eat.
///   Eat    : in the feeding zone until dawn (05:00): eat as much as the stomach holds. A full
///            stomach just means no more eating - nothing is forced.
///   Return : 05:00 - 07:00, a two-hour buffer (returnBufferHours): swim back down yourself (dangers still
///            about).
///   Digestion (SharkEater): the stomach empties slowly; each digested prey leaves a fecal pellet.
///            Digested in the deep, its carbon is stored there - that is the carbon score.
///   Day    : 07:00 - 19:00 (and 18:00 - 19:00 at the start): twilight hunters are more active.
///            The shark can search for additional meals in any layer, with deep prey offering a second chance.
///            At 18:00 - the end of each 24-hour cycle - it must have eaten enough
///            during that cycle, or it starves (GAME OVER).
///   Surface: GAME OVER screen (health reached 0, or starved), then the Title.
///
///   Score: CARBON carried to the deep (primary), then DAYS survived. Best of each is saved.
/// </summary>
public class GameManager : MonoBehaviour
{
    public enum ReturnReason { None, StomachFull, Dawn }

    /// <summary>How the game ended. Starved and Killed are the two GAME OVER conditions.</summary>
    public enum Outcome { None, Survived, Starved, Killed }

    [Header("References")]
    [Tooltip("The shark. Its world Y position is used as its height.")]
    [SerializeField] private Transform shark;

    [Tooltip("Optional input source for starting and skipping the intro. Uses the keyboard fallback if empty.")]
    [SerializeField] private ControllerInputProvider input;

    [Tooltip("Found automatically on the shark if empty. Supplies the stomach.")]
    [SerializeField] private SharkEater eater;
    [Tooltip("Found automatically on the shark if empty.")]
    [SerializeField] private SharkRise sharkRise;

    [Header("Height range (world Y)")]
    [Tooltip("Seabed height. Used for the depth meter (0 at this height).")]
    [SerializeField] private float minHeight = 0f;
    [Tooltip("The feeding zone: reaching this height starts feeding. The shark can't swim above it.")]
    [SerializeField] private float maxHeight = 100f;
    [Tooltip("The shark approaches its target height smoothly, so count it as arrived when this close.")]
    [SerializeField] private float arriveTolerance = 0.25f;

    [Header("Clock (one constant speed - no time is ever skipped)")]
    [Tooltip("Real seconds per game hour. 6 = the night (19:00-05:00) lasts 1 minute, the 2-hour dawn buffer 12 s, " +
             "a whole day 2.4 minutes.")]
    [SerializeField] private float secondsPerGameHour = 6f;
    [Tooltip("Hours after dawn (05:00) before the daytime phase. Twilight hunters become more active in daylight; the food check remains at Start Hour. 2 = until 07:00.")]
    [SerializeField, Range(0.5f, 6f)] private float returnBufferHours = 2f;
    [Tooltip("The game starts at this hour (in the deep, before nightfall). Every 24 hours from here is one day survived.")]
    [SerializeField, Range(0, 23)] private int startHour = 18;
    [Tooltip("Feeding time starts at this hour (night has fallen - deep-sea animals swim up after sunset).")]
    [SerializeField, Range(0, 23)] private int feedingStartHour = 19;

    [Header("Survival (two ways to lose)")]
    [Tooltip("GAME OVER (starved) at 18:00, the end of each 24-hour cycle, if the shark ate fewer prey than this " +
             "during the cycle. Must be at most SharkEater's stomach capacity.")]
    [SerializeField, Min(0)] private int preyNeededToSurvive = 3;
    [Tooltip("Seconds the GAME OVER screen stays up before the Title. (Health reaching 0 is the other GAME OVER.)")]
    [SerializeField] private float gameOverDuration = 10f;
    [Tooltip("Health restored at the next feeding time (normally 19:00) after surviving a full day.")]
    [SerializeField] private float dayRestHeal = 0f;

    [Header("Bounded game progression (compressed growth and resource scarcity)")]
    [Tooltip("The shark is growing, and a bigger body needs more food: one more prey needed per night " +
             "(and one more fits in the stomach) every this many days survived. 0 = never.")]
    [SerializeField, Min(0)] private int growEveryDays = 2;
    [SerializeField, Min(0)] private int maxGrowth = 6;
    [Tooltip("Gameplay scarcity: the upper and lower twilight prey populations lose this fraction of their initial targets per survived day. Not a measured daily ecological rate.")]
    [SerializeField, Range(0f, 0.3f)] private float preyDeclinePerDay = 0.04f;
    [Tooltip("...but never below this fraction of the first night.")]
    [SerializeField, Range(0.1f, 1f)] private float minPreyAbundance = 0.6f;
    [Tooltip("Days from one new moon to the next. Moonlit nights let the sight hunters see better " +
             "(real migrating animals stay deeper on bright moonlit nights). The game starts at new moon.")]
    [SerializeField, Min(2)] private int moonCycleDays = 8;

    [Header("Deep-sea dangers")]
    [Tooltip("A bigger predator that hunts the shark in the deep. Any fish/shark model works " +
             "(e.g. one from the Asset Store). Leave empty for no predator.")]
    [SerializeField] private GameObject predatorPrefab;
    [Tooltip("More predators (e.g. the anglerfish). Each time a predator appears, one is picked at random.")]
    [SerializeField] private System.Collections.Generic.List<GameObject> extraPredators = new System.Collections.Generic.List<GameObject>();
    [Tooltip("Stinging jellyfish drifting in the shark's path. Leave empty for none.")]
    [SerializeField] private GameObject jellyfishPrefab;
    [Tooltip("Sea animals from the Saltwater Fish pack (filled automatically in the editor). Hunters become " +
             "sight-hunting predators (DangerSpawner); the rest are sunlit-zone and reef scenery (SunlitLife). " +
             "See MarineLifeCatalog for each animal's role and size.")]
    [SerializeField] private System.Collections.Generic.List<GameObject> marineLife = new System.Collections.Generic.List<GameObject>();

    [Header("State enter events (hook up cameras, UI, controllers here)")]
    [Tooltip("Idle screen: show the title card, reset the shark pose, switch to the idle camera.")]
    [SerializeField] private UnityEvent onEnterTitle;
    [SerializeField] private UnityEvent onEnterIntro;
    [Tooltip("Swimming: the gameplay cameras and HUD. Also used for Eat, Return and Day.")]
    [SerializeField] private UnityEvent onEnterRise;
    [SerializeField] private UnityEvent onEnterEat;
    [SerializeField] private UnityEvent onEnterReturn;
    [Tooltip("The GAME OVER screen.")]
    [SerializeField] private UnityEvent onEnterSurface;

    [Header("Cutscenes (optional - leave empty to skip)")]
    [Tooltip("Plays when the player squeezes on the Title screen. The game stays in Intro until it ends (or is skipped), then enters Rise.")]
    [SerializeField] private Cutscene openingCutscene;
    [Tooltip("Not played during the game any more (time never stops). Kept so the scene's reference stays valid.")]
    [SerializeField] private Cutscene endingCutscene;

    [Header("Development")]
    [Tooltip("Keyboard fallback for starting the game from the Title screen.")]
    [SerializeField] private Key debugStartKey = Key.Space;

    // ---- The clock, in hours (keeps counting up; ClockHours wraps it to 0-24).
    private const float TitleHour = 17f;  // the title screen keeps the scene's normal (daylight) look
    private const float Dawn = 5f;        // 05:00 - feeding ends, head back down
    private float ReturnDeadline => Dawn + returnBufferHours;   // 07:00 - be in the deep by now

    private const string BestCarbonKey = "SwitchShark.BestCarbonGrams";
    private const string BestDaysKey = "SwitchShark.BestDays";

    /// <summary>Fired after every state change: (previous, new).</summary>
    public event Action<GameState, GameState> StateChanged;

    /// <summary>Fired when the GAME OVER screen begins. Kept for the imported free-roam HUD.</summary>
    public event Action SurfaceReached;

    /// <summary>Short news for the HUD banner (e.g. "Carbon delivered"): (message, good news?).</summary>
    public event Action<string, bool> Announcement;

    public GameState CurrentState { get; private set; } = GameState.Title;

    public ControllerInputProvider InputProvider => input;
    public SharkEater Eater => eater;
    public SharkRise Shark => sharkRise;
    public GameObject PredatorPrefab => predatorPrefab;
    public GameObject JellyfishPrefab => jellyfishPrefab;

    /// <summary>Sea animals from the Saltwater Fish pack (hunters and scenery, see MarineLifeCatalog).</summary>
    public System.Collections.Generic.List<GameObject> MarineLifePrefabs => marineLife;

    /// <summary>How much the shark has grown: extra prey needed per night (and extra stomach room).</summary>
    public int Growth => growEveryDays > 0 ? Mathf.Min(maxGrowth, DaysSurvived / growEveryDays) : 0;

    /// <summary>Bounded gameplay scarcity, applied to twilight populations and their refill rates.</summary>
    public float PreyAbundance => Mathf.Clamp(1f - preyDeclinePerDay * DaysSurvived, Mathf.Clamp(minPreyAbundance, 0.1f, 1f), 1f);

    /// <summary>0 on day 1, climbing smoothly to 1.0 by day 15+ for predator stamina, recovery, and attack pacing.</summary>
    public float DifficultyProgress => Mathf.Clamp01(Mathf.Max(0, DaysSurvived) / 14f);

    /// <summary>Both twilight and deep patrols grow as difficulty rises for balanced challenge.</summary>
    public int HunterPopulationBonus => Mathf.Min(6, Mathf.Max(0, DaysSurvived) / 2);
    public int DeepPredatorPopulationBonus => Mathf.Min(4, Mathf.Max(0, DaysSurvived) / 3);

    /// <summary>More required meals do not multiply the healing budget: a day's target heals the same total.</summary>
    public float PreyHealingMultiplier => Mathf.Min(1f, Mathf.Max(1, preyNeededToSurvive) / (float)Mathf.Max(1, PreyNeeded));

    /// <summary>Moonlight tonight: 0 = new moon (dark), 1 = full moon (hunters see better).</summary>
    public float MoonLight => 0.5f - 0.5f * Mathf.Cos(2f * Mathf.PI * (DaysSurvived % moonCycleDays) / moonCycleDays);

    public string MoonPhase => MoonLight < 0.15f ? "NEW MOON" : MoonLight < 0.4f ? "CRESCENT"
                             : MoonLight < 0.65f ? "HALF MOON" : MoonLight < 0.9f ? "GIBBOUS" : "FULL MOON";

    /// <summary>All predator models: Predator Prefab plus Extra Predators.</summary>
    public System.Collections.Generic.List<GameObject> PredatorPrefabs
    {
        get
        {
            var all = new System.Collections.Generic.List<GameObject>();
            if (predatorPrefab != null) all.Add(predatorPrefab);
            foreach (GameObject p in extraPredators) if (p != null && !all.Contains(p)) all.Add(p);
            return all;
        }
    }

    /// <summary>The climb's goal: the feeding zone starts FeedingZoneDepth below this and reaches up to CeilingY.</summary>
    public float MaxHeight => maxHeight;

    /// <summary>
    /// The lantern shark's limit: the top of the twilight zone (200 m). The sunlit zone above is too bright -
    /// its animals are background the shark sees but never reaches.
    /// </summary>
    public float CeilingY => Mathf.Max(maxHeight, OceanZones.TwilightTopY - 1f);

    /// <summary>The feeding zone (upper twilight) starts this far below MaxHeight and reaches up to CeilingY.</summary>
    public const float FeedingZoneDepth = 8f;

    /// <summary>True while the shark is in the feeding zone (at any time of day - by day it is risky).</summary>
    public bool InFeedingZone => CurrentHeight >= maxHeight - FeedingZoneDepth;

    /// <summary>Shark height from 0 (seabed) to 1 (feeding zone). Use this for the depth meter.</summary>
    public float NormalizedHeight => Mathf.InverseLerp(minHeight, maxHeight, CurrentHeight);

    /// <summary>Progress of the climb: 0 at home, 1 at the feeding zone.</summary>
    public float RiseProgress => Mathf.InverseLerp(sharkRise != null ? sharkRise.HomeY : minHeight, maxHeight, CurrentHeight);

    /// <summary>Seconds left on the GAME OVER screen.</summary>
    public float SurfaceTimeRemaining => surfaceTimer;

    /// <summary>While true the GAME OVER screen waits (NameEntry: a new high score is being named).</summary>
    public bool HoldGameOver { get; set; }

    /// <summary>Shortens the rest of the GAME OVER screen (e.g. once the name has been saved).</summary>
    public void SetGameOverTimeLeft(float seconds) => surfaceTimer = Mathf.Min(surfaceTimer, Mathf.Max(0f, seconds));

    /// <summary>Time of day, 0-24 h. Each night starts at 00:00.</summary>
    public float ClockHours => (float)((clock % 24d + 24d) % 24d);

    /// <summary>1 in daylight, 0 at night, ramping at dusk (18:00-19:30) and dawn (04:30-06:00).</summary>
    public float Daylight
    {
        get
        {
            float h = ClockHours;
            if (h >= 6f && h <= 18f) return 1f;
            if (h > 18f && h < 19.5f) return 1f - (h - 18f) / 1.5f;
            if (h >= 4.5f && h < 6f) return (h - 4.5f) / 1.5f;
            return 0f;
        }
    }

    /// <summary>Clock hour when feeding time starts (nightfall).</summary>
    public float FeedingStartHour => feedingStartHour;

    /// <summary>Game hours until the next feeding time starts (0-24). The stomach digests to empty by then.</summary>
    public float HoursUntilFeedingStart
    {
        get
        {
            float d = feedingStartHour - ClockHours;
            return d <= 0f ? d + 24f : d;
        }
    }
    /// <summary>Clock hour when feeding ends (dawn).</summary>
    public float DawnHour => Dawn;
    /// <summary>Clock hour the shark must be back in the deep by (end of the dawn buffer, 07:00).</summary>
    public float ReturnDeadlineHour => ReturnDeadline;

    public ReturnReason WhyReturning { get; private set; }

    /// <summary>Set when the game ends (GAME OVER screen).</summary>
    public Outcome NightOutcome { get; private set; }
    public bool IsGameOver => NightOutcome == Outcome.Starved || NightOutcome == Outcome.Killed;

    /// <summary>Prey the shark must eat to survive the day.</summary>
    public int PreyNeeded
    {
        get
        {
            int required = Mathf.Max(0, preyNeededToSurvive + Growth);
            return eater != null ? Mathf.Min(required, eater.StomachCapacity) : required;
        }
    }
    public bool AteEnough => eater != null && eater.EatenCount >= PreyNeeded;
    public int PreyShortfall => Mathf.Max(0, PreyNeeded - (eater != null ? eater.EatenCount : 0));
    public float FoodDeadlineHour => startHour;

    /// <summary>After dawn, quicker deep-world replenishment gives missed night meals a second chance before the daily check.</summary>
    public bool NeedsDeepRecovery => IsPlaying && (CurrentState == GameState.Return || CurrentState == GameState.Day)
        && ClockHours >= Dawn && ClockHours < startHour && PreyShortfall > 0;

    /// <summary>True when the shark made it back into the deep before sunrise tonight.</summary>
    public bool HomeBeforeSunrise { get; private set; }

    // ---- Scores: CARBON first, DAYS second.
    public int DaysSurvived { get; private set; }
    /// <summary>The day being played (1 from the first midnight).</summary>
    public int CurrentDay => DaysSurvived + 1;
    /// <summary>Estimated grams of carbon carried to the deep this game.</summary>
    public float TotalCarbonGrams { get; private set; }
    /// <summary>Carbon delivered by the latest night.</summary>
    public float NightCarbonGrams { get; private set; }
    public float BestCarbonGrams { get; private set; }
    public int BestDays { get; private set; }
    public bool NewBestCarbon { get; private set; }
    public bool NewBestDays { get; private set; }

    /// <summary>True when the clock allows feeding (the night, before dawn).</summary>
    public bool IsFeedingTime => (CurrentState == GameState.Rise || CurrentState == GameState.Eat) && IsNightHour(ClockHours);

    /// <summary>Night = feeding time: from Feeding Start Hour until dawn (05:00).</summary>
    private bool IsNightHour(float h) =>
        feedingStartHour > Dawn ? (h >= feedingStartHour || h < Dawn) : (h >= feedingStartHour && h < Dawn);

    /// <summary>True if the clock passed the given hour of the day between 'from' and 'to'.</summary>
    private static bool Crossed(double from, double to, float hour) =>
        Math.Floor((from - hour) / 24d) != Math.Floor((to - hour) / 24d);

    private float CurrentHeight => shark.position.y;

    /// <summary>True while the opening or ending cutscene is playing.</summary>
    public bool IsCutscenePlaying =>
        (openingCutscene != null && openingCutscene.IsPlaying) ||
        (endingCutscene != null && endingCutscene.IsPlaying);

    private float HoursPerSecond => 1f / Mathf.Max(0.5f, secondsPerGameHour);
    private bool InDeep => sharkRise != null && sharkRise.IsInDeep;

    private float surfaceTimer;
    // Double precision avoids accumulating noticeable clock drift during long museum sessions.
    private double clock = TitleHour;
    private int lastStartRequestFrame = -1;

    private void Awake()
    {
        // Prevent stale static creature/collider references from lingering across scene reloads.
        OceanEcosystem.ClearAll();

        if (shark == null)
            Debug.LogError("GameManager: 'shark' is not assigned.", this);

        if (shark != null)
        {
            if (eater == null) eater = shark.GetComponentInChildren<SharkEater>();
            if (sharkRise == null) sharkRise = shark.GetComponentInChildren<SharkRise>();
        }
        if (eater == null) eater = FindAnyObjectByType<SharkEater>();
        if (sharkRise == null) sharkRise = FindAnyObjectByType<SharkRise>();

        BestCarbonGrams = PlayerPrefs.GetFloat(BestCarbonKey, 0f);
        BestDays = PlayerPrefs.GetInt(BestDaysKey, 0);

        // The HUD (clock, health, stomach, carbon, messages) builds its own UI at runtime,
        // and the deep-sea dangers spawn themselves - no scene setup needed for either.
        if (FindAnyObjectByType<LoopHud>() == null) gameObject.AddComponent<LoopHud>();
        if (FindAnyObjectByType<DangerSpawner>() == null) gameObject.AddComponent<DangerSpawner>();
        if (FindAnyObjectByType<NameEntry>() == null) gameObject.AddComponent<NameEntry>();
        if (FindAnyObjectByType<SunlitLife>() == null) gameObject.AddComponent<SunlitLife>();
        if (FindAnyObjectByType<DeepSeaHazards>() == null) gameObject.AddComponent<DeepSeaHazards>();
        if (FindAnyObjectByType<OceanPollutionHazards>() == null) gameObject.AddComponent<OceanPollutionHazards>();
        if (FindAnyObjectByType<OceanAtmosphereEvents>() == null) gameObject.AddComponent<OceanAtmosphereEvents>();
        if (FindAnyObjectByType<UnderwaterPhotorealFx>() == null) gameObject.AddComponent<UnderwaterPhotorealFx>();
        if (FindAnyObjectByType<GameAudioManager>() == null) gameObject.AddComponent<GameAudioManager>();

        if (eater != null) eater.Digested += HandleDigested;
        OceanEcosystem.WorldFrozen = !IsPlaying;
    }

    private void OnDestroy()
    {
        if (eater != null) eater.Digested -= HandleDigested;
    }

#if UNITY_EDITOR
    // Fill the danger slots with the project's own models until someone picks others
    // (e.g. Asset Store fish). Marks the scene dirty so saving the scene keeps them.
    private void OnValidate()
    {
        bool changed = false;
        if (predatorPrefab == null)
        {
            predatorPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Creatures/HDShark.prefab");
            changed |= predatorPrefab != null;
        }
        if (jellyfishPrefab == null)
        {
            jellyfishPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Creatures/CrystalJelly.prefab");
            changed |= jellyfishPrefab != null;
        }
        if (marineLife.Count == 0)
        {
            // Every animal of the Saltwater Fish pack that MarineLifeCatalog knows.
            foreach (string guid in UnityEditor.AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Saltwater fish/Prefabs" }))
            {
                var prefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
                if (MarineLifeCatalog.TryGet(prefab, out _)) { marineLife.Add(prefab); changed = true; }
            }
        }
        if (changed && !Application.isPlaying) UnityEditor.EditorUtility.SetDirty(this);
    }

    [ContextMenu("Reset High Scores")]
    private void ResetHighScores()
    {
        PlayerPrefs.DeleteKey(BestCarbonKey);
        PlayerPrefs.DeleteKey(BestDaysKey);
        HighScoreTable.Clear();
        BestCarbonGrams = 0f;
        BestDays = 0;
    }
#endif

    private void Start()
    {
        EnterState(GameState.Title, GameState.Title);
    }

    private void Update()
    {
        OceanEcosystem.Daylight = Daylight;
        if (shark == null) return;
        float dt = Time.deltaTime;

        if (CurrentState == GameState.Title || CurrentState == GameState.Intro)
        {
            Keyboard keyboard = Keyboard.current; // null if no keyboard is connected
            bool startPressed = input != null
                ? input.Connected && input.ActionPressedThisFrame
                : keyboard != null && keyboard[debugStartKey].wasPressedThisFrame;
            if (startPressed) RequestStart();
            return;
        }

        if (CurrentState == GameState.Surface)
        {
            if (!HoldGameOver) surfaceTimer = Mathf.Max(0f, surfaceTimer - dt);
            if (surfaceTimer <= 0f) ChangeState(GameState.Title);
            return;
        }

        // ---- Swimming: one clock, constant speed. ----
        double before = clock;
        clock += (double)HoursPerSecond * dt;
        float h = ClockHours;

        if (sharkRise != null && sharkRise.Health <= 0f) { EndGame(Outcome.Killed); return; }

        // Every 24 hours from the start hour is one day survived.
        if (Crossed(before, clock, startHour))
        {
            // End of the 24-hour cycle: did the shark eat enough since the last 18:00?
            if (!AteEnough) { EndGame(Outcome.Starved); return; }   // GAME OVER: not enough food
            if (eater != null) eater.StartNewCycle();
            int grownBefore = Growth;
            DaysSurvived++;
            UpdateBests();
            if (eater != null) eater.ExtraCapacity = Growth;
            Announce(Growth > grownBefore
                ? $"DAY {DaysSurvived} SURVIVED!  Your shark has grown - it needs {PreyNeeded} prey a night now"
                : $"DAY {DaysSurvived} SURVIVED!  Feeding time at {feedingStartHour:00}:00", true);
        }

        switch (CurrentState)
        {
            case GameState.Rise:
                if (!IsNightHour(h)) BeginReturn(ReturnReason.Dawn);                  // never reached the feeding zone
                else if (CurrentHeight >= maxHeight - Mathf.Max(arriveTolerance, FeedingZoneDepth)) ChangeState(GameState.Eat);
                break;

            case GameState.Eat:
                if (!IsNightHour(h)) BeginReturn(eater != null && eater.IsFull ? ReturnReason.StomachFull : ReturnReason.Dawn);
                break;

            case GameState.Return:
                if (h >= ReturnDeadline && !IsNightHour(h))
                {
                    HomeBeforeSunrise = InDeep;
                    ChangeState(GameState.Day);
                }
                break;

            case GameState.Day:
                if (Crossed(before, clock, feedingStartHour))   // night has fallen: feeding time
                {
                    if (eater != null) eater.DigestRemaining();   // yesterday's meal is fully digested by 19:00
                    ChangeState(GameState.Rise);
                    if (sharkRise != null && DaysSurvived > 0) sharkRise.Heal(dayRestHeal);   // rested through the day
                    AnnounceTonight();
                }
                break;
        }
    }

    /// <summary>
    /// The stomach digests slowly (SharkEater). Each digested prey leaves a fecal pellet: in the deep,
    /// its carbon is stored there (the score); in shallow water it is recycled near the surface.
    /// </summary>
    private void HandleDigested(float grams, bool inDeep)
    {
        if (!IsPlaying) return;
        if (inDeep)
        {
            TotalCarbonGrams += grams;
            NightCarbonGrams += grams;
            UpdateBests();
            Announce($"Digested in the deep: +~{grams:0.0} g of carbon stored in the deep sea", true);
        }
        else if (!shallowNoticeShown)   // once a night - digestion while feeding can't be helped
        {
            shallowNoticeShown = true;
            Announce("Digested in shallow water - that carbon won't stay down. Digest in the deep!", false);
        }
    }

    private bool shallowNoticeShown;

    private bool IsPlaying => CurrentState == GameState.Rise || CurrentState == GameState.Eat ||
                              CurrentState == GameState.Return || CurrentState == GameState.Day;

    /// <summary>Game hours per real second (the clock's constant speed).</summary>
    public float GameHoursPerSecond => HoursPerSecond;

    private void UpdateBests()
    {
        if (TotalCarbonGrams > BestCarbonGrams + 0.001f)
        {
            BestCarbonGrams = TotalCarbonGrams;
            NewBestCarbon = true;
            PlayerPrefs.SetFloat(BestCarbonKey, BestCarbonGrams);
        }
        if (DaysSurvived > BestDays)
        {
            BestDays = DaysSurvived;
            NewBestDays = true;
            PlayerPrefs.SetInt(BestDaysKey, BestDays);
        }
        PlayerPrefs.Save();
    }

    private void Announce(string message, bool good) => Announcement?.Invoke(message, good);

    /// <summary>Nightfall news: why tonight is harder (moonlight, fewer prey).</summary>
    private void AnnounceTonight()
    {
        if (DaysSurvived == 0) return;
        if (MoonLight >= 0.9f)
            Announce("FULL MOON tonight - the hunters can see you better. Stay alert!", false);
        else if (PreyAbundance < 0.999f)
            Announce($"Food is getting scarcer: twilight prey at {Mathf.RoundToInt(PreyAbundance * 100f)}% of the starting population", false);
    }

    /// <summary>Day 1 starts at the start hour, with no carbon yet.</summary>
    private void StartNewGame()
    {
        clock = startHour;
        DaysSurvived = 0;
        if (eater != null) eater.ExtraCapacity = 0;
        TotalCarbonGrams = NightCarbonGrams = 0f;
        NewBestCarbon = NewBestDays = false;
        WhyReturning = ReturnReason.None;
        NightOutcome = Outcome.None;
        HomeBeforeSunrise = false;
    }

    private void BeginReturn(ReturnReason reason)
    {
        WhyReturning = reason;
        ChangeState(GameState.Return);
    }

    private void EndGame(Outcome outcome)
    {
        NightOutcome = outcome;
        UpdateBests();
        ChangeState(GameState.Surface);
    }

    // ---------- Public API (call from the input layer) ----------

    /// <summary>Called when the player squeezes / presses the start button.</summary>
    public void RequestStart()
    {
        if (input != null && !input.Connected) return;

        // A UI click and an input press can arrive in the same frame.
        // Starting the intro must not also skip it on that frame.
        if (lastStartRequestFrame == Time.frameCount) return;
        lastStartRequestFrame = Time.frameCount;

        switch (CurrentState)
        {
            case GameState.Title:
                // The game starts in the deep, in the late afternoon (Day), before feeding time.
                ChangeState(openingCutscene == null ? GameState.Day : GameState.Intro);
                break;

            case GameState.Intro:
                if (openingCutscene != null) openingCutscene.Skip();
                break;
        }
    }

    private void OnOpeningFinished()
    {
        if (CurrentState == GameState.Intro)
            ChangeState(GameState.Day);
    }

    /// <summary>Force back to the Title screen (e.g. from an inactivity timeout).</summary>
    public void ResetToTitle()
    {
        if (CurrentState != GameState.Title)
            ChangeState(GameState.Title);
    }

    // ---------- Internals ----------

    private void ChangeState(GameState next)
    {
        if (next == CurrentState) return;

        GameState previous = CurrentState;
        EnterState(next, previous);
        StateChanged?.Invoke(previous, next);

        Debug.Log($"[GameManager] {previous} -> {next} at {Mathf.FloorToInt(ClockHours):00}:{Mathf.FloorToInt(ClockHours % 1f * 60f):00}");
    }

    private void EnterState(GameState state, GameState previous)
    {
        CurrentState = state;
        OceanEcosystem.WorldFrozen = !IsPlaying;

        switch (state)
        {
            case GameState.Title:
                if (openingCutscene != null) openingCutscene.Stop();
                if (endingCutscene != null) endingCutscene.Stop();
                clock = TitleHour;
                WhyReturning = ReturnReason.None;
                NightOutcome = Outcome.None;
                onEnterTitle?.Invoke();
                break;

            case GameState.Intro:
                onEnterIntro?.Invoke();
                if (openingCutscene != null) openingCutscene.Play(OnOpeningFinished);
                break;

            case GameState.Rise:
                if (previous == GameState.Title || previous == GameState.Intro) StartNewGame();
                WhyReturning = ReturnReason.None;
                NightOutcome = Outcome.None;
                HomeBeforeSunrise = false;
                shallowNoticeShown = false;
                NightCarbonGrams = 0f;   // carbon stored this day (since midnight)
                onEnterRise?.Invoke();
                break;

            case GameState.Eat:
                onEnterEat?.Invoke();
                break;

            case GameState.Return:
                onEnterReturn?.Invoke();
                break;

            case GameState.Day:
                if (previous == GameState.Title || previous == GameState.Intro) StartNewGame();
                onEnterRise?.Invoke();   // same cameras and HUD as swimming at night
                break;

            case GameState.Surface:   // GAME OVER
                surfaceTimer = gameOverDuration;
                onEnterSurface?.Invoke();
                SurfaceReached?.Invoke();
                break;
        }
    }
}
