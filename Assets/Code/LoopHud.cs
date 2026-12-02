using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// One top-centre companion HUD: live sonar inside the lantern shark, labelled bars beside it,
/// and a thought bubble containing the clock, objective, tips/warnings and proportional depth gauge.
/// Eating, danger and damage drive the companion's expression and gentle visual feedback.
/// Works for Arduino and keyboard/mouse: it only reads game state (and names the dash button).
/// </summary>
public partial class LoopHud : MonoBehaviour
{
    [SerializeField, Tooltip("Scene depth meter, embedded in the companion thought bubble.")]
    private DepthHud navigationHud;
    private GameManager gm;
    private SharkEater eater;
    private SharkRise shark;
    private DangerSpawner dangers;
    private DeepSeaHazards deepHazards;
    private OceanPollutionHazards pollutionHazards;
    private OceanAtmosphereEvents atmosphere;

    [SerializeField, HideInInspector] private GameObject root;
    [SerializeField, HideInInspector] private CanvasGroup clockGroup, bannerGroup, dangerGroup, statusGroup, factGroup, endGroup;
    [SerializeField, HideInInspector] private CanvasGroup navigationGroup;
    [SerializeField, HideInInspector] private CanvasGroup[] navigationGroups;
    [SerializeField, HideInInspector] private TMP_Text clockTime, clockLabel, bannerTitle, bannerObjective, dangerText;
    [SerializeField, HideInInspector] private TMP_Text healthLabel, staminaLabel, stomachLabel, carbonLabel, factText;
    [SerializeField, HideInInspector] private TMP_Text endTitle, endBody, endFact;
    [SerializeField, HideInInspector] private RectTransform healthFill, staminaFill, stomachFill, healthBar, staminaBar, stomachBar;
    [SerializeField, HideInInspector] private RectTransform surviveMarker, recoverMarker;
    [SerializeField, HideInInspector] private Image healthFillImage, staminaFillImage, stomachFillImage;

    private bool ownsRuntimeCanvas;

    private float factTimer;
    private int factIndex;
    private GameState factState = (GameState)(-1);
    private float stomachPulse, healthPulse;

    // Sonar inside the companion, heading-up: green directional dart = food, purple diamond = jellyfish obstacle,
    // red directional dart = predator, yellow wedge = predator vision cone.
    private FishSpawner fishSpawner;
    [SerializeField, HideInInspector] private CanvasGroup radarGroup;
    [SerializeField, HideInInspector] private RectTransform radarArea, sharkMarker;
    private LanternSonarGraphic sonarGraphic;
    private readonly System.Collections.Generic.List<Image> blips = new System.Collections.Generic.List<Image>();
    private readonly System.Collections.Generic.List<Vector3> dangerPositions = new System.Collections.Generic.List<Vector3>();
    private readonly System.Collections.Generic.List<DangerSpawner.PredatorRadarContact> predatorContacts = new System.Collections.Generic.List<DangerSpawner.PredatorRadarContact>();
    [SerializeField, HideInInspector] private Sprite circleSprite, ringSprite, arrowSprite;
    private Sprite dartSprite, diamondSprite;
    private const float RadarSize = 250f;
    private const float RadarRange = 45f;       // world units: clear local sonar matched to underwater visibility and denser ocean life
    private const float SameDepthBand = 4f;     // within this height difference = "same depth" (full brightness)
    private const float PreyVerticalRange = 16f;   // hide prey far above/below in other ocean layers
    private const float DangerVerticalRange = 26f; // warn of nearby hunters/obstacles slightly above or below

    // Danger you can feel without the radar: red (predator) / purple (obstacle) screen edges that
    // grow as the threat closes in, a red flash when hit, and an arrow to a predator hunting off-screen.
    [SerializeField, HideInInspector] private Image vignette;
    [SerializeField, HideInInspector] private RectTransform threatArrow;
    [SerializeField, HideInInspector] private Image threatArrowImage;
    private float hitFlash;

    // News flashed on the banner's second line instead of pop-ups.
    private string flashText;
    private Color flashColor;
    private float flashUntil;

    // Companion layout uses a 1920 x 1080 reference and stays clear of display edges.
    private const float Margin = 48f;
    private const float SideWidth = 336f;
    private const float StatusWidth = 432f;
    private const float StatusHeight = 288f;

    private static readonly Color PanelColor = new Color(0.02f, 0.06f, 0.1f, 0.78f);
    private static readonly Color BarBack = new Color(0.08f, 0.16f, 0.22f, 0.95f);
    private static readonly Color Ink = new Color(0.9f, 0.96f, 1f);
    private static readonly Color Soft = new Color(0.72f, 0.84f, 0.92f);
    private static readonly Color Glow = new Color(0.45f, 0.85f, 1f);     // the shark's blue glow
    private static readonly Color Warm = new Color(1f, 0.78f, 0.4f);      // dawn
    private static readonly Color Full = new Color(1f, 0.62f, 0.35f);
    private static readonly Color Good = new Color(0.40f, 0.96f, 0.58f);
    private static readonly Color Health = new Color(1f, 0.4f, 0.46f);    // coral red = health
    private static readonly Color HealthCritical = new Color(1f, 0.16f, 0.23f);
    private static readonly Color Nourishment = new Color(1f, 0.78f, 0.24f); // amber = food
    private static readonly Color Danger = new Color(1f, 0.32f, 0.28f);    // predators (red)
    private static readonly Color PredatorSight = new Color(1f, 0.88f, 0.22f);       // patrolling vision cone (yellow)
    private static readonly Color PredatorSightSearch = new Color(1f, 0.62f, 0.16f); // searching surroundings (amber)
    private static readonly Color PredatorSightChase = new Color(1f, 0.28f, 0.18f);  // aggressive chase (red)
    private static readonly Color Obstacle = new Color(0.80f, 0.44f, 1f);  // jellyfish / obstacles (bioluminescent purple)
    private static readonly Color Breath = new Color(0.65f, 0.92f, 0.45f); // light green = stamina
    private static readonly Color BreathBoost = new Color(0.8f, 1f, 0.6f);
    private static readonly Color Breathless = new Color(0.4f, 0.48f, 0.34f);

    // Facts shown per phase (rotating). Kept general and accurate; see the research notes.
    private static readonly string[] RiseFacts =
    {
        "Watch out for drifting ghost fishing nets in the twilight zone - boost to rip free if tangled!",
        "Avoid predators' yellow sight cones to slip past unseen - watch which way they face on sonar.",
        "Save stamina to chase prey or escape predators - avoid holding boost non-stop.",
        "Every night, countless deep-sea animals swim up to feed in the dark - the biggest daily migration on Earth.",
        "Bigger sharks and fish hunt lantern sharks. Darkness is their best protection.",
        "Lantern sharks glow: light organs on the belly hide their outline from animals below.",
    };
    private static readonly string[] EatFacts =
    {
        "Don't bite pale drifting plastic bags! Real prey have a faint green shimmer - plastic wastes stomach space.",
        "Abandoned ghost nets keep trapping marine life for decades - weave around purple hazard diamonds on sonar.",
        "Overhead cargo ships flood the twilight zone with propeller noise, scattering prey and rippling sonar.",
        "Sneak up behind green prey arrows on sonar - fish spot you much faster from the front.",
        "Keep some stamina in reserve to burst after fleeing prey or escape a sudden predator chase.",
        "Upper twilight: most food. Lower twilight: fewer prey and patrolling hunters.",
        "Lantern sharks eat krill, shrimp, small fish and squid.",
        "A small shark eats only a few percent of its body weight a day - its stomach fills up fast.",
        "Food is energy: eating heals the shark for the trip home.",
        "Hunters that chase by sight see poorly in the dark - the night is the lantern shark's safest time to feed.",
    };
    private static readonly string[] ReturnFacts =
    {
        "Use sunken shipwrecks in the deep as solid cover against predators, but avoid their dark oil leaks!",
        "Save bursts of stamina for dodging daylight hunters on the dive back down.",
        "At dawn the shark must hide in the deep again - in daylight it is easy to see.",
        "Animals that feed near the surface and swim back down carry carbon into the deep sea.",
        "Digestion takes hours - the deeper it happens, the longer that carbon stays down.",
        "As the sun rises, sight hunters like tuna and bigger sharks can see again. Time to go deep!",
    };
    private static readonly string[] DayFacts =
    {
        "Rare deep-sea prey cluster around Cold-Seep Chimneys and Sunken Shipwrecks - high-risk daytime oases!",
        "Daring to hunt up in Daylight Twilight awards 1.5x carbon & bonus heal - but sharp-eyed hunters await!",
        "Hear a Geiger counter clicking? Corroding radioactive waste drums lie nearby - swim clear of the green glow!",
        "Watch for red-glinting tethered sea mines and sunken unexploded missiles on sonar - their shockwaves hit hard!",
        "Beware glowing seabed Brine Pools - 5x saltier than seawater and oxygen-free!",
        "Underwater Brine Waterfalls pour dense toxic salt down deep cliffs - steer clear or boost out!",
        "Cold-seep chimneys glow before erupting with toxic sulfide plumes - keep moving in the deep!",
        "By day, lantern sharks stay in the dark deep sea, where daylight hunters can't see them.",
        "Fecal pellets sink fast: carbon digested in the deep can stay out of the air for centuries.",
        "Up in the sunlit water, a small shark is easy to spot - stay deep until night.",
        "Hunters that chase by sight can't see into the dark deep sea. Darkness is the lantern shark's shield.",
    };

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null) { enabled = false; return; }

        eater = gm.Eater;
        shark = gm.Shark;
        dangers = FindAnyObjectByType<DangerSpawner>();
        deepHazards = FindAnyObjectByType<DeepSeaHazards>();
        pollutionHazards = FindAnyObjectByType<OceanPollutionHazards>();
        atmosphere = FindAnyObjectByType<OceanAtmosphereEvents>();
        fishSpawner = FindAnyObjectByType<FishSpawner>();
        if (eater != null) eater.FishEaten += HandleFishEaten;
        if (shark != null)
        {
            shark.Hurt += HandleHurt;
            shark.Healed += HandleHealed;
            shark.OutOfBreath += HandleOutOfBreath;
        }
        gm.Announcement += HandleAnnouncement;

        Build();
        foreach (CanvasGroup g in Groups()) g.alpha = 0f;
    }

    private void OnDestroy()
    {
        if (eater != null) eater.FishEaten -= HandleFishEaten;
        if (shark != null)
        {
            shark.Hurt -= HandleHurt;
            shark.Healed -= HandleHealed;
            shark.OutOfBreath -= HandleOutOfBreath;
        }
        if (gm != null) gm.Announcement -= HandleAnnouncement;
        if (Application.isPlaying && ownsCompanionMaterial && companionStatMaterial != null) Destroy(companionStatMaterial);
        if (Application.isPlaying && ownsRuntimeCanvas && root != null) Destroy(root);
    }

    private void HandleFishEaten(string species, int points)
    {
        companionEatUntil = Time.unscaledTime + 1.4f;
        stomachPulse = 1f;
        if (eater != null && eater.LastCatchWasDaylightBonus)
            Flash($"RISKY DAYLIGHT CATCH: {species}!  1.5x carbon & bonus heal - dive deep!", Warm, 3.2f);
        else if (shark != null && shark.IsInDeep)
            Flash($"DEEP-SEA OASIS MEAL: {species} - counts toward today's food!", Good, 3f);
    }

    private void HandleHurt(string what, float damage)
    {
        companionHurtUntil = Time.unscaledTime + 1.1f;
        healthPulse = 1f;
        hitFlash = 1f;
        string msg = what == "predator" ? $"BITTEN by a predator!  -{damage:0} health"
                   : what == "brine" ? $"TOXIC BRINE SHOCK!  Too salty & oxygen-free  -{damage:0} health"
                   : what == "mine" ? $"UNDERWATER BLAST!  Hit unexploded ordnance  -{damage:0} health"
                   : what == "radiation" ? $"RADIATION BURN!  Corroding waste drums  -{damage:0} health"
                   : what == "oil" ? $"TOXIC OIL LEAK!  Coated in bunker oil  -{damage:0} health"
                   : what == "net" ? $"SCRAPED BY GHOST NET!  Boost to rip free  -{damage:0} health"
                   : what == "plastic" ? $"SWALLOWED PLASTIC!  Zero nutrition & takes stomach room  -{damage:0} health"
                   : $"STUNG by a jellyfish!  -{damage:0} health";
        Flash(msg, Danger, 2.5f);
    }

    private void HandleHealed(float amount)
    {
        healthPulse = 1f;
        Flash($"Food heals:  +{amount:0.#} health", Good, 1.5f);
    }

    private void HandleAnnouncement(string message, bool good) => Flash(message, good ? Good : Warm, 3.5f);

    private void HandleOutOfBreath() =>
        Flash(UsingArduino ? "OUT OF BREATH!  Let go of the squeeze so the shark can breathe"
                           : "OUT OF BREATH!  Let go of LEFT MOUSE so the shark can breathe", Warm, 2.5f);

    private void Flash(string text, Color color, float seconds)
    {
        flashText = text;
        flashColor = color;
        flashUntil = Time.time + seconds;
    }

    // ------------------------------------------------------------------
    private void Update()
    {
        if (root == null) return;
        GameState state = gm.CurrentState;
        if (companionTitleBranding != null) companionTitleBranding.gameObject.SetActive(state == GameState.Title);
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        bool gameOver = state == GameState.Surface;
        bool hunting = swimming && dangers != null && dangers.PredatorHunting;   // hunters also hunt in the feeding zone
        bool searching = swimming && !hunting && dangers != null && dangers.PredatorSearching;
        bool exposed = shark != null && shark.IsExposed;
        // At the top of the twilight zone: the sunlit water above is too bright for a lantern shark.
        bool sunlit = shark != null && shark.AtLightLimit;

        if (pollutionHazards == null) pollutionHazards = FindAnyObjectByType<OceanPollutionHazards>();
        if (atmosphere == null) atmosphere = FindAnyObjectByType<OceanAtmosphereEvents>();
        bool netTangled = swimming && pollutionHazards != null && pollutionHazards.IsEntangledInNet;
        bool inRadiation = swimming && pollutionHazards != null && pollutionHazards.RadiationIntensity > 0.38f;
        bool inOil = swimming && pollutionHazards != null && pollutionHazards.InOilPlume;
        bool shipNoise = swimming && atmosphere != null && atmosphere.NoiseInterference01 > 0.30f;

        bool controllerLost = gm.InputProvider is PlayerInputProvider player && player.UsingHardware && !player.HardwareConnected;
        bool imuCalibrating = gm.InputProvider is PlayerInputProvider pImu && pImu.UsingHardware && pImu.HardwareConnected && !pImu.HardwareImuReady;
        bool alarm = hunting || searching || netTangled || inRadiation || inOil || exposed || shipNoise || sunlit || controllerLost || imuCalibrating;
        Fade(companionGroup, swimming ? 1f : 0f);
        clockGroup.alpha = bannerGroup.alpha = statusGroup.alpha = radarGroup.alpha = companionStats.alpha = 1f;
        if (navigationGroups != null) foreach (var group in navigationGroups) if (group != null) group.alpha = 1f;
        dangerGroup.alpha = swimming && alarm ? 1f : 0f;
        factGroup.alpha = swimming && !alarm ? 1f : 0f;
        if (state == GameState.Title && endGroup != null) endGroup.alpha = 0f;
        else Fade(endGroup, gameOver ? 1f : 0f);

        if (!swimming)
        {
            if (sonarGraphic != null) sonarGraphic.ClearSightWedges();
            HideBlips(0);
            HideThreatFeedback();
        }
        if (!swimming && !gameOver) return;

        UpdateClock();
        if (swimming)
        {
            UpdateBanner(state);
            UpdateStatus();
            UpdateFact(state);
            UpdateRadar();
            UpdateThreatFeedback(hunting, searching);
            bool hunter = dangers != null && dangers.HunterHunting;
            if (hunting && hunter) dangerText.text = $"A HUNTER HAS SPOTTED YOU!  {DashHint()} and dive into the dark deep";
            else if (hunting) dangerText.text = $"A BIGGER SHARK IS HUNTING YOU!  {DashHint()} and steer away";
            else if (searching) dangerText.text = "PREDATOR SEARCHING NEARBY - stay out of its sweeping cone!";
            else if (netTangled) dangerText.text = $"TANGLED IN GHOST NET!  {DashHint()} to rip free!";
            else if (inRadiation) dangerText.text = "RADIATION ZONE!  Leaking waste drums nearby - swim clear!";
            else if (inOil) dangerText.text = "LEAKING SHIPWRECK OIL!  Draining stamina - swim clear!";
            else if (exposed) dangerText.text = "DAYLIGHT RISK-REWARD - 1.5x carbon & bonus heal, but hunters see far! Dive deep";
            else if (shipNoise) dangerText.text = "SHIPPING NOISE ABOVE!  Cargo ship rumble scattering prey & sonar";
            else if (sunlit) dangerText.text = "TOO BRIGHT ABOVE - lantern sharks stay out of the sunlit zone";
            else if (controllerLost) dangerText.text = "CONTROLLER DISCONNECTED\nReconnect the Arduino to steer again.";
            else if (imuCalibrating) dangerText.text = "ARDUINO CALIBRATING - hold controller level & still for 1 second";
            UpdateCompanion(netTangled || inRadiation || inOil || exposed || shipNoise || sunlit || controllerLost || imuCalibrating, hunting, searching);
        }
        if (!swimming) HideThreatFeedback();
        if (gameOver) UpdateGameOver();
    }

    private bool UsingArduino
    {
        get
        {
            var player = gm != null ? gm.InputProvider as PlayerInputProvider : null;
            return player != null && player.UsingHardware;
        }
    }

    private string DashHint() => UsingArduino ? "Hold the squeeze to dash" : "Hold LEFT MOUSE to dash";

    private void UpdateClock()
    {
        float h = gm.ClockHours;
        int hh = Mathf.FloorToInt(h) % 24;
        int mm = Mathf.FloorToInt((h - Mathf.Floor(h)) * 60f);
        clockTime.text = $"{hh:00}:{mm:00}";

        string label; Color color;
        if (h >= 18f && h < 19.5f) { label = "DUSK"; color = Warm; }
        else if (h >= 4.5f && h < 6f) { label = "DAWN"; color = Warm; }
        else if (h >= 6f && h < 18f) { label = "DAY"; color = Full; }
        else { label = gm.MoonPhase; color = Glow; }   // moonlit nights help the hunters see
        clockLabel.text = $"<color=#E6F5FF>DAY {gm.CurrentDay}</color>  \u00B7  {label}";
        clockLabel.color = color;
    }

    private void UpdateBanner(GameState state)
    {
        int eaten = eater != null ? eater.EatenCount : 0;
        int needed = gm.PreyNeeded;
        bool firstDay = gm.DaysSurvived == 0;
        string objective;
        switch (state)
        {
            case GameState.Rise:
                bannerTitle.text = "THE DEEP SEA - SURVIVE THE CLIMB";
                bannerTitle.color = Glow;
                objective = firstDay
                    ? $"STEP 1: Swim UP to Twilight ({Mathf.RoundToInt(gm.RiseProgress * 100f)}%) to hunt green prey  ·  dodge purple hazards"
                    : $"Reach the feeding zone (Food {eaten}/{needed})  ·  {Mathf.RoundToInt(gm.RiseProgress * 100f)}%";
                break;

            case GameState.Eat:
                bool full = eater != null && !eater.HasRoomForPrey;
                bannerTitle.text = full
                    ? $"STOMACH FULL - FOOD {eaten}/{needed} (DIVE DEEP)"
                    : gm.AteEnough
                    ? $"FEEDING ZONE - FOOD {eaten}/{needed} (SAFE)"
                    : $"FEEDING ZONE - FOOD {eaten}/{needed}";
                bannerTitle.color = full ? Full : Good;
                objective = full ? $"Stomach full! Dive DEEP to store carbon  ·  dawn at {Hour(gm.DawnHour)}"
                          : gm.AteEnough ? (firstDay
                                ? $"STEP 3: Quota met! Eat more for bonus carbon, then dive DEEP by {Hour(gm.DawnHour)}"
                                : $"Enough food for today - keep eating for more carbon  ·  dawn at {Hour(gm.DawnHour)}")
                          : (firstDay
                                ? $"STEP 2: Eat {Mathf.Max(0, needed - eaten)} glowing green prey (avoid pale plastic bags!) before {Hour(gm.DawnHour)}"
                                : $"Eat {Mathf.Max(0, needed - eaten)} more prey by 18:00 to survive  ·  dawn at {Hour(gm.DawnHour)}");
                break;

            case GameState.Return:
                bannerTitle.text = "DAWN - SWIM BACK TO THE DEEP";
                bannerTitle.color = Warm;
                objective = gm.NeedsDeepRecovery
                    ? $"Food {eaten}/{needed} - need {gm.PreyShortfall} more by {Hour(gm.FoodDeadlineHour)}. Check deep vent/wreck oases!"
                    : shark != null && shark.IsInDeep
                    ? $"Safe in the deep (Food {eaten}/{needed})  ·  digesting carbon  ·  daytime from {Hour(gm.ReturnDeadlineHour)}"
                    : firstDay
                    ? "STEP 3: Dawn is breaking! Dive DEEP into the Midnight Zone so your carbon locks away!"
                    : "Day is coming - hunters see well in daylight. Get back to the dark deep!";
                break;

            default: // Day - not feeding time
                float h = gm.ClockHours, open = gm.FeedingStartHour;
                bool soon = h < open && h >= open - 1f;   // the hour before feeding time
                bool snack = gm.InFeedingZone && !soon;
                bannerTitle.text = snack ? $"DAYLIGHT DARE (1.5x CARBON) - FOOD {eaten}/{needed}" : gm.NeedsDeepRecovery ? $"STILL HUNGRY - FOOD {eaten}/{needed}" : soon ? "GET READY - NIGHT IS FALLING" : "DAYTIME - STAY IN THE DEEP";
                bannerTitle.color = snack ? Danger : soon ? Glow : Warm;
                objective = snack
                    ? (gm.AteEnough ? "High-risk daylight catch = 1.5x carbon & bonus heal! Eat fast & dive deep!"
                                    : $"Risky daylight hunt (1.5x carbon & bonus heal) - Food {eaten}/{needed} by 18:00")
                    : shark != null && shark.IsExposed
                    ? "Exposed in daylight! 1.5x carbon prey up here, or dive deep to hide from hunters!"
                    : gm.NeedsDeepRecovery
                    ? $"Food {eaten}/{needed} - forage deep vent/wreck oases, or dare a 1.5x daylight Twilight raid!"
                    : shark != null && shark.AtDayWall
                    ? $"The twilight zone opens at feeding time ({Hour(open)}) - wait in the deep"
                    : firstDay && soon
                    ? $"STEP 1: Night falls at {Hour(open)} — climb UP to Twilight to hunt glowing green prey!"
                    : $"Digest carbon safely in deep oases, or dare Twilight for 1.5x bonus  ·  night at {Hour(open)}";
                break;
        }

        // News, hits and heals take over the second line for a moment (no pop-ups).
        bool flashing = Time.time < flashUntil && !string.IsNullOrEmpty(flashText);
        bannerObjective.text = flashing ? flashText : objective;
        bannerObjective.color = flashing ? flashColor : Ink;
        bannerObjective.fontStyle = flashing ? FontStyles.Bold : FontStyles.Normal;
    }

    private void UpdateStatus()
    {
        // Health: hurt by the deep and by daylight, healed by food.
        float hp = shark != null ? shark.Health01 : 1f;
        healthLabel.text = $"HEALTH<pos=68%><b>{Mathf.CeilToInt(hp * 100f)}%</b>";
        SetFill(healthFill, hp);
        healthFillImage.color = Color.Lerp(HealthCritical, Health, Mathf.InverseLerp(0.15f, 0.6f, hp));

        // Stamina: the shark's breath. Boosting uses it, letting go refills it.
        if (shark != null)
        {
            float st = shark.Stamina01;
            bool breathless = shark.IsOutOfBreath;
            // The banner and controls hint explain boosting; keep the in-body label readable.
            staminaLabel.text = breathless ? "STAMINA<pos=68%><b>REST</b>"
                : $"STAMINA<pos=68%><b>{Mathf.CeilToInt(st * 100f)}%</b>";
            SetFill(staminaFill, st);
            float blink = 0.6f + 0.4f * Mathf.Sin(Time.time * 10f);
            staminaFillImage.color = breathless ? Color.Lerp(Breathless, Warm, 0.5f - 0.5f * blink) : shark.IsBoosting ? BreathBoost : Breath;
            staminaLabel.color = breathless ? Color.Lerp(Ink, Warm, blink) : Ink;

            // Tick on the stamina bar while out of breath: boosting comes back from here.
            recoverMarker.anchorMin = new Vector2(shark.OutOfBreathRecovery, 0f);
            recoverMarker.anchorMax = new Vector2(shark.OutOfBreathRecovery, 0f);
            recoverMarker.gameObject.SetActive(breathless);
            staminaBar.localScale = Vector3.one;
        }

        if (eater != null)
        {
            // Stomach bar shows today's meals as current/required (current can exceed required for bonus carbon).
            int eaten = eater.EatenCount;
            int needed = Mathf.Max(1, gm.PreyNeeded);
            stomachLabel.text = eater.IsFull
                ? $"FOOD<pos=62%><b>{eaten}/{needed}</b>"
                : $"FOOD<pos=66%><b>{eaten}/{needed}</b>";
            SetFill(stomachFill, Mathf.Clamp01(eaten / (float)needed));
            stomachFillImage.color = eater.IsFull ? Full : gm.AteEnough ? Good : Nourishment;

            if (surviveMarker != null)
                surviveMarker.gameObject.SetActive(false);
        }
        carbonLabel.text = $"CARBON STORED  <b>{Grams(gm.TotalCarbonGrams)}</b>";

        float dt = Time.unscaledDeltaTime * 3f;
        stomachPulse = Mathf.MoveTowards(stomachPulse, 0f, dt);
        healthPulse = Mathf.MoveTowards(healthPulse, 0f, dt);
        stomachBar.localScale = healthBar.localScale = Vector3.one;
        healthFillImage.color = Color.Lerp(healthFillImage.color, Color.white, healthPulse * .15f);
        stomachFillImage.color = Color.Lerp(stomachFillImage.color, Color.white, stomachPulse * .15f);
        UpdateCompanionBarLabels();
    }

    private void UpdateFact(GameState state)
    {
        string[] facts = state == GameState.Eat ? EatFacts
                       : state == GameState.Return ? ReturnFacts
                       : state == GameState.Day ? DayFacts
                       : RiseFacts;
        if (state != factState) { factState = state; factIndex = 0; factTimer = 0f; }

        factTimer += Time.deltaTime;
        if (factTimer > 9f) { factTimer = 0f; factIndex = (factIndex + 1) % facts.Length; }
        factText.text = "<color=#73D9FF><b>TIP</b></color>  " + facts[factIndex];
    }

    // ---------- Danger you can feel: stealth screen border, hit flash, off-screen arrow ----------
    private float chasePulsePhase;

    private void UpdateThreatFeedback(bool hunting, bool searching)
    {
        if (vignette == null) return;
        float predator = hunting && dangers != null ? dangers.PredatorThreat : 0f;
        float search = searching && dangers != null ? dangers.SearchThreat : 0f;
        hitFlash = Mathf.MoveTowards(hitFlash, 0f, Time.deltaTime * 2.5f);

        // Screen border feedback:
        //   Chase (aggressive)  -> racing red heartbeat pulse that speeds up as the predator closes in
        //   Search (alerted)    -> subtle slow-breathing amber edge glow while checking surroundings
        //   Hit impact          -> brief bright red flash
        //   Patrol / Obstacles  -> clear (no border)
        float chaseAlpha = 0f;
        if (predator > 0.01f)
        {
            float pulseSpeed = Mathf.Lerp(6.5f, 13.5f, predator);
            chasePulsePhase += Time.deltaTime * pulseSpeed;
            float beat = 0.62f + 0.38f * Mathf.Pow(0.5f + 0.5f * Mathf.Sin(chasePulsePhase), 1.6f);
            chaseAlpha = Mathf.Lerp(0.42f, 0.86f, predator) * beat;
        }
        else
        {
            chasePulsePhase = 0f;
        }

        float searchAlpha = 0f;
        if (search > 0.01f)
        {
            float breath = 0.68f + 0.32f * Mathf.Sin(Time.time * 3.4f);
            searchAlpha = Mathf.Lerp(0.18f, 0.38f, search) * breath;
        }

        float redAlpha = Mathf.Max(chaseAlpha, hitFlash * 0.92f);
        bool useRed = redAlpha >= searchAlpha;
        float a = Mathf.Max(redAlpha, searchAlpha);
        Color c = useRed ? Danger : PredatorSightSearch;
        vignette.color = new Color(c.r, c.g, c.b, a);
        vignette.enabled = a > 0.01f;

        // Arrow at the screen edge towards a predator that is hunting from off-screen.
        Camera cam = Camera.main;
        bool showArrow = false;
        if (hunting && cam != null && dangers != null && dangers.PredatorThreat > 0f)
        {
            Vector3 vp = cam.WorldToViewportPoint(dangers.PredatorThreatPosition);
            bool behind = vp.z < 0f;
            Vector2 dir = new Vector2(vp.x - 0.5f, vp.y - 0.5f);
            if (behind) dir = -dir;
            bool onScreen = !behind && vp.x > 0.06f && vp.x < 0.94f && vp.y > 0.08f && vp.y < 0.92f;
            if (!onScreen && dir.sqrMagnitude > 1e-5f)
            {
                // Push the point to the screen's edge (inset), keeping its direction.
                float k = 0.42f / Mathf.Max(Mathf.Abs(dir.x), Mathf.Abs(dir.y));
                Vector2 at = new Vector2(0.5f, 0.5f) + dir * k;
                threatArrow.anchorMin = threatArrow.anchorMax = at;
                threatArrow.anchoredPosition = Vector2.zero;
                threatArrow.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f);
                float s = 1f + 0.15f * Mathf.Sin(Time.time * 9f);
                threatArrow.localScale = new Vector3(s, s, 1f);
                showArrow = true;
            }
        }
        threatArrowImage.enabled = showArrow;
    }

    private void HideThreatFeedback()
    {
        if (vignette != null) vignette.enabled = false;
        if (threatArrowImage != null) threatArrowImage.enabled = false;
        hitFlash = 0f;
    }

    // ---------- Radar (heading-up: the shark is the arrow in the middle, ahead = up) ----------
    private void UpdateRadar()
    {
        if (radarArea == null || shark == null)
        {
            if (sonarGraphic != null) sonarGraphic.ClearSightWedges();
            HideBlips(0);
            return;
        }
        if (sonarGraphic == null)
            sonarGraphic = radarArea.Find("Lantern sonar")?.GetComponent<LanternSonarGraphic>();
        if (dartSprite == null) dartSprite = MakeDartSprite(64);
        if (diamondSprite == null) diamondSprite = MakeDiamondSprite(64);
        if (sonarGraphic != null) sonarGraphic.ClearSightWedges();

        Transform s = shark.transform;
        Vector3 fwd = s.forward; fwd.y = 0f;
        Quaternion toLocal = Quaternion.Inverse(Quaternion.LookRotation(fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward));
        Vector3 sharkPos = s.position;
        int used = 0;

        // World prey near the shark's depth layer: green directional darts showing which way each prey faces.
        if (fishSpawner != null)
        {
            float maxSqr = RadarRange * RadarRange;
            foreach (GameObject fish in fishSpawner.AliveFish)
            {
                if (fish == null || !fish.activeInHierarchy || !fishSpawner.IsPrey(fish)) continue;
                Vector3 pos = fish.transform.position;
                if (Mathf.Abs(pos.y - sharkPos.y) > PreyVerticalRange) continue;
                float dx = pos.x - sharkPos.x, dz = pos.z - sharkPos.z;
                if (dx * dx + dz * dz > maxSqr) continue;
                Edible e = fish.GetComponent<Edible>();
                if (e == null || e.IsEaten) continue;
                DirectionalBlip(ref used, sharkPos, toLocal, pos, fish.transform.forward, Good, PreyVerticalRange, 16f);
            }
        }

        // Obstacles (bioluminescent purple diamonds: jellyfish, brine hazards, ghost nets, radiation dumps, oil plumes & sea mines).
        dangerPositions.Clear();
        if (dangers != null) dangers.GetObstaclePositions(dangerPositions);
        if (deepHazards == null) deepHazards = FindAnyObjectByType<DeepSeaHazards>();
        if (deepHazards != null) deepHazards.GetHazardPositions(dangerPositions);
        if (pollutionHazards == null) pollutionHazards = FindAnyObjectByType<OceanPollutionHazards>();
        if (pollutionHazards != null) pollutionHazards.GetHazardPositions(dangerPositions);
        foreach (Vector3 p in dangerPositions) ObstacleBlip(ref used, sharkPos, toLocal, p, Obstacle, DangerVerticalRange);

        // Predators (red directional darts + yellow view area wedges on sonar so players can avoid their sight).
        predatorContacts.Clear();
        if (dangers != null) dangers.GetPredatorContacts(predatorContacts);
        for (int i = 0; i < predatorContacts.Count; i++)
        {
            DangerSpawner.PredatorRadarContact c = predatorContacts[i];
            Vector3 rel = c.position - sharkPos;
            float absDy = Mathf.Abs(rel.y);
            if (absDy > DangerVerticalRange) continue;

            Vector3 flat = toLocal * new Vector3(rel.x, 0f, rel.z);
            float flatDist = flat.magnitude;

            float maxReach = Mathf.Max(c.sightRange, c.senseRadius);
            if (sonarGraphic != null && flatDist <= RadarRange + maxReach)
            {
                Vector3 flatFwd3 = toLocal * new Vector3(c.forward.x, 0f, c.forward.z);
                Vector2 flatFwd2 = new Vector2(flatFwd3.x, flatFwd3.z);
                if (flatFwd2.sqrMagnitude < 1e-4f) flatFwd2 = Vector2.up;
                else flatFwd2.Normalize();

                bool sameDepth = absDy <= SameDepthBand;
                float depthT = Mathf.Clamp01((absDy - SameDepthBand) / Mathf.Max(1f, DangerVerticalRange - SameDepthBand));
                float depthAlpha = sameDepth ? 1f : Mathf.Lerp(0.75f, 0.28f, depthT);

                Color wedgeColor = c.chasing ? PredatorSightChase
                                 : c.searching ? PredatorSightSearch
                                 : PredatorSight;
                float searchPulse = c.searching ? 0.84f + 0.16f * Mathf.Sin(Time.time * 6f) : 1f;
                wedgeColor.a = (c.recovering ? 0.25f : c.chasing ? 1.0f : c.searching ? 0.96f * searchPulse : 0.88f) * depthAlpha;

                sonarGraphic.AddSightWedge(new LanternSonarGraphic.SightWedge
                {
                    origin = new Vector2(flat.x, flat.z) / RadarRange,
                    forward = flatFwd2,
                    radius = c.sightRange / RadarRange,
                    halfAngleDeg = c.sightHalfAngle,
                    senseRadius = c.senseRadius / RadarRange,
                    color = wedgeColor
                });
            }

            if (flatDist <= RadarRange)
                DirectionalBlip(ref used, sharkPos, toLocal, c.position, c.forward, Danger, DangerVerticalRange, 20f);
        }

        HideBlips(used);
        if (sharkMarker != null) sharkMarker.SetAsLastSibling();   // the shark stays on top
    }

    /// <summary>Directional dart rotated to show the creature's front heading; softer/smaller when above or below.</summary>
    private void DirectionalBlip(ref int used, Vector3 sharkPos, Quaternion toLocal, Vector3 pos, Vector3 worldForward,
                                 Color color, float maxVertical, float baseSize)
    {
        Vector3 rel = pos - sharkPos;
        float absDy = Mathf.Abs(rel.y);
        if (absDy > maxVertical) return;
        Vector3 flat = toLocal * new Vector3(rel.x, 0f, rel.z);   // shark's heading = up on the radar
        if (flat.magnitude > RadarRange) return;

        Image img = GetBlip(used++);
        Vector2 blipPos = new Vector2(flat.x, flat.z) / RadarRange * (RadarSize * 0.432f);
        float noise = atmosphere != null ? atmosphere.NoiseInterference01 : 0f;
        if (noise > 0.15f)
        {
            float jitter = noise * 5.2f;
            blipPos += new Vector2(Mathf.Sin(Time.time * 27f + used * 3.1f) * jitter,
                                   Mathf.Cos(Time.time * 23f + used * 4.7f) * jitter);
        }
        img.rectTransform.anchoredPosition = blipPos;

        bool sameDepth = absDy <= SameDepthBand;
        float t = Mathf.Clamp01((absDy - SameDepthBand) / Mathf.Max(1f, maxVertical - SameDepthBand));
        float size = sameDepth ? baseSize : Mathf.Lerp(baseSize * 0.84f, baseSize * 0.64f, t);

        Vector3 flatFwd = toLocal * new Vector3(worldForward.x, 0f, worldForward.z);
        float headingDeg = flatFwd.sqrMagnitude > 1e-4f
            ? -Mathf.Atan2(flatFwd.x, flatFwd.z) * Mathf.Rad2Deg
            : 0f;

        img.sprite = dartSprite != null ? dartSprite : arrowSprite;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, headingDeg);
        color.a = sameDepth ? 1f : Mathf.Lerp(0.82f, 0.40f, t);
        img.color = color;
        img.enabled = true;
    }

    /// <summary>Non-directional purple diamond for drifting jellyfish obstacles.</summary>
    private void ObstacleBlip(ref int used, Vector3 sharkPos, Quaternion toLocal, Vector3 pos, Color color, float maxVertical)
    {
        Vector3 rel = pos - sharkPos;
        float absDy = Mathf.Abs(rel.y);
        if (absDy > maxVertical) return;
        Vector3 flat = toLocal * new Vector3(rel.x, 0f, rel.z);
        if (flat.magnitude > RadarRange) return;

        Image img = GetBlip(used++);
        Vector2 blipPos = new Vector2(flat.x, flat.z) / RadarRange * (RadarSize * 0.432f);
        float noise = atmosphere != null ? atmosphere.NoiseInterference01 : 0f;
        if (noise > 0.15f)
        {
            float jitter = noise * 5.2f;
            blipPos += new Vector2(Mathf.Sin(Time.time * 27f + used * 3.1f) * jitter,
                                   Mathf.Cos(Time.time * 23f + used * 4.7f) * jitter);
        }
        img.rectTransform.anchoredPosition = blipPos;

        bool sameDepth = absDy <= SameDepthBand;
        float t = Mathf.Clamp01((absDy - SameDepthBand) / Mathf.Max(1f, maxVertical - SameDepthBand));
        float size = sameDepth ? 15f : Mathf.Lerp(13f, 9.5f, t);

        img.sprite = diamondSprite != null ? diamondSprite : circleSprite;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        img.rectTransform.localRotation = Quaternion.identity;
        color.a = sameDepth ? 0.96f : Mathf.Lerp(0.75f, 0.34f, t);
        img.color = color;
        img.enabled = true;
    }

    private Image GetBlip(int index)
    {
        while (blips.Count <= index)
        {
            RectTransform r = Rect("Blip", radarArea, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(12f, 12f));
            Image img = r.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            blips.Add(img);
        }
        return blips[index];
    }

    private void HideBlips(int from)
    {
        for (int i = from; i < blips.Count; i++)
            if (blips[i] != null) blips[i].enabled = false;
    }

    private void UpdateGameOver()
    {
        endTitle.text = "GAME OVER";
        endTitle.color = Danger;
        var body = new System.Text.StringBuilder();

        if (gm.NightOutcome == GameManager.Outcome.Killed)
        {
            body.AppendLine("<b>Your lantern shark ran out of health.</b>");
            body.AppendLine($"<size=80%>Avoid predators, jellyfish, and toxic seabed brine ({DashHint().ToLower()}), and watch the sonar.</size>");
        }
        else
        {
            int eaten = eater != null ? eater.EatenCount : 0;
            body.AppendLine($"<b>Not enough food to survive the day.</b>  You ate {eaten}, you needed {gm.PreyNeeded}.");
            body.AppendLine("<size=80%>Climb faster so there's more of the night left to feed.</size>");
        }
        body.AppendLine();

        string newCarbon = gm.NewBestCarbon ? "  <color=#73F299>NEW BEST!</color>" : "";
        string newDays = gm.NewBestDays ? "  <color=#73F299>NEW BEST!</color>" : "";
        body.AppendLine($"CARBON STORED IN THE DEEP:  <b>{Grams(gm.TotalCarbonGrams)}</b>{newCarbon}");
        body.AppendLine($"<size=80%>best {Grams(gm.BestCarbonGrams)}</size>");
        body.AppendLine($"DAYS SURVIVED:  <b>{gm.DaysSurvived}</b>{newDays}");
        body.AppendLine($"<size=80%>best {gm.BestDays}</size>");

        // Ocean Impact Card: relatable museum takeaway stats
        if (eater != null)
        {
            string plasticNote = eater.TotalPlasticSwallowed == 0
                ? "<color=#73F299>0 plastic (sharp eyes!)</color>"
                : $"<color=#FF8877>{eater.TotalPlasticSwallowed} plastic swallowed</color>";
            string dareNote = eater.DaylightCatches > 0 ? $"  ·  Daylight dares: <b>{eater.DaylightCatches}</b>" : "";
            body.AppendLine($"<size=78%><color=#9BD9EE>Prey caught: <b>{eater.TotalPreyEaten}</b>{dareNote}  ·  {plasticNote}</color></size>");
        }
        if (gm.TotalCarbonGrams >= 0.1f)
        {
            // ~0.65 g carbon/hour = ~21 kg CO2/year absorbed by a mature tree
            float treeHours = gm.TotalCarbonGrams / 0.65f;
            body.AppendLine($"<size=76%><color=#73F299>Locked away for centuries ≈ {treeHours:0.0} hrs of a mature tree's CO2 uptake!</color></size>");
        }
        endBody.text = body.ToString();
    }

    /// <summary>Carbon is an estimate (see SharkEater), so it is shown with a "~".</summary>
    private static string Grams(float g) => $"~{g:0.0} g";
    private static string Hour(float h) => $"{Mathf.FloorToInt(h):00}:00";

    // ------------------------------------------------------------------
    private CanvasGroup[] Groups() =>
        new[] { companionGroup, companionStats, clockGroup, bannerGroup, dangerGroup, statusGroup, factGroup, radarGroup, navigationGroup, endGroup }
            .Concat(navigationGroups ?? System.Array.Empty<CanvasGroup>())
            .Where(group => group != null)
            .Distinct()
            .ToArray();

    private void ConfigureNavigation()
    {
        if (navigationHud == null) return;
        navigationGroups = navigationHud.ConfigurePanels(gm);
        navigationGroup = navigationGroups.Length > 0 ? navigationGroups[0] : null;
    }

    private void Build()
    {
        // Scene references survive saving and Play-mode reloads. Reuse their layout.
        if (root != null && statusGroup != null && endGroup != null && radarArea != null)
        {
            root.SetActive(true);
            ConfigureNavigation();
            ApplyMuseumLayout();
            return;
        }

        // Reuse the scene's navigation canvas so every gameplay widget shares one owner.
        // Include inactive objects: the old scene events used to hide this canvas on the title.
        if (navigationHud == null)
            navigationHud = FindObjectsByType<DepthHud>(FindObjectsInactive.Include)
                .FirstOrDefault(hud => hud.gameObject.scene == gameObject.scene && hud.IsConfigured);
        ownsRuntimeCanvas = navigationHud == null;
        root = navigationHud != null ? navigationHud.gameObject
            : new GameObject("Game HUD", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        root.name = "Game HUD";
        root.SetActive(true);
        Canvas canvas = root.GetComponent<Canvas>();
        if (canvas == null) canvas = root.AddComponent<Canvas>();
        canvas.enabled = true;
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 25;   // under the control menu (30)
        CanvasScaler scaler = root.GetComponent<CanvasScaler>();
        if (scaler == null) scaler = root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.matchWidthOrHeight = 1f;
        ConfigureNavigation();

        // ---- Danger vignette: full screen, behind every panel. Coloured edges, clear centre.
        RectTransform vig = Rect("Danger vignette", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        vig.anchorMin = Vector2.zero;
        vig.anchorMax = Vector2.one;
        vig.offsetMin = vig.offsetMax = Vector2.zero;
        vignette = vig.gameObject.AddComponent<Image>();
        vignette.sprite = MakeVignetteSprite(256);
        vignette.raycastTarget = false;
        vignette.enabled = false;
        vig.SetAsFirstSibling();

        // ---- One always-active group; Update fades it with the other gameplay HUD elements.
        // Empty already adds its CanvasGroup. Adding another aborts Build with a runtime error.
        RectTransform status = Empty(root.transform, "Status", new Vector2(0f, 1f), new Vector2(0f, 1f),
                                     new Vector2(Margin, -Margin), new Vector2(StatusWidth, StatusHeight), out statusGroup);
        Texture2D icon = Resources.Load<Texture2D>("UI/LanternSharkHud");
        if (icon != null)
        {
            RawImage iconImage = status.gameObject.AddComponent<RawImage>();
            iconImage.texture = icon;
            iconImage.raycastTarget = false;
        }
        else
        {
            // Stats remain readable if the artwork is missing from a build.
            Image back = status.gameObject.AddComponent<Image>();
            back.color = PanelColor;
            back.raycastTarget = false;
        }
        RectTransform vitals = Rect("Vitals", status, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                    new Vector2(-9f, 0f), new Vector2(200f, 124f));
        healthBar = StatRow(vitals, "Health", 32f, out healthLabel, out healthFill, out healthFillImage);
        staminaBar = StatRow(vitals, "Stamina", 0f, out staminaLabel, out staminaFill, out staminaFillImage);
        stomachBar = StatRow(vitals, "Stomach", -32f, out stomachLabel, out stomachFill, out stomachFillImage);
        healthLabel.text = "HEALTH";
        staminaLabel.text = "STAMINA";
        stomachLabel.text = "STOMACH";
        carbonLabel = Label(vitals, "Carbon", 13f, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(0f, -62f), new Vector2(200f, 16f));
        carbonLabel.color = Good;
        carbonLabel.textWrappingMode = TextWrappingModes.NoWrap;

        // White tick on the stamina bar while out of breath = where boosting comes back.
        recoverMarker = Rect("Recover marker", staminaBar, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                             Vector2.zero, new Vector2(4f, 10f));
        recoverMarker.offsetMin = new Vector2(-2f, -5f);
        recoverMarker.offsetMax = new Vector2(2f, 5f);
        Image recoverTick = recoverMarker.gameObject.AddComponent<Image>();
        recoverTick.color = Color.white;
        recoverTick.raycastTarget = false;
        recoverMarker.gameObject.SetActive(false);

        // White tick on the stomach bar = what must be eaten tonight to survive the day.
        surviveMarker = Rect("Survive marker", stomachBar, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                             Vector2.zero, new Vector2(4f, 10f));
        surviveMarker.offsetMin = new Vector2(-2f, -5f);
        surviveMarker.offsetMax = new Vector2(2f, 5f);
        Image tick = surviveMarker.gameObject.AddComponent<Image>();
        tick.color = Color.white;
        tick.raycastTarget = false;

        // ---- Clock: bottom right.
        RectTransform clock = Panel(root.transform, "Clock", new Vector2(1f, 0f), new Vector2(1f, 0f),
                                    new Vector2(-Margin, Margin), new Vector2(SideWidth, 84f), out clockGroup);
        clockTime = Label(clock, "Time", 50f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(-62f, 0f), new Vector2(200f, 70f));
        clockLabel = Label(clock, "Label", 24f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(100f, 0f), new Vector2(130f, 74f));
        clockLabel.lineSpacing = -10f;

        // ---- Radar: bottom left (under the health panel, where the player looks), heading-up.
        ringSprite = MakeCircleSprite(128, 0.035f);
        RectTransform radar = Empty(root.transform, "Radar", new Vector2(0f, 0f), new Vector2(0f, 0f),
                                    new Vector2(Margin, Margin), new Vector2(RadarSize, RadarSize + 30f), out radarGroup);
        radarArea = Rect("Disc", radar, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), Vector2.zero, new Vector2(RadarSize, RadarSize));
        Image disc = radarArea.gameObject.AddComponent<Image>();
        disc.sprite = MakeCircleSprite(128, 0f);
        disc.color = PanelColor;
        disc.raycastTarget = false;
        foreach (float ring in new[] { 1f, 0.5f })
        {
            RectTransform rr = Rect("Ring", radarArea, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero,
                                    new Vector2(RadarSize, RadarSize) * ring);
            Image ri = rr.gameObject.AddComponent<Image>();
            ri.sprite = ringSprite;
            ri.color = new Color(Glow.r, Glow.g, Glow.b, 0.35f);
            ri.raycastTarget = false;
        }
        TMP_Text legend = Label(radar, "Legend", 16f, FontStyles.Normal, TextAlignmentOptions.Center,
                                Vector2.zero, new Vector2(RadarSize + 30f, 24f));
        legend.rectTransform.anchorMin = legend.rectTransform.anchorMax = new Vector2(0.5f, 0f);
        legend.rectTransform.pivot = new Vector2(0.5f, 0f);
        legend.rectTransform.anchoredPosition = Vector2.zero;
        legend.text = "<color=#61F58F>GREEN</color> food  <color=#CC70FF>PURPLE</color> obstacle  <color=#FF5247>RED</color> predator  <color=#FFE038>YELLOW</color> sight";
        legend.textWrappingMode = TextWrappingModes.NoWrap;
        legend.enableAutoSizing = true;
        legend.fontSizeMin = 10f;
        legend.fontSizeMax = 16f;
        legend.color = Soft;

        // ---- Banner: top centre, filling the space between the side panels with equal gaps.
        float bannerWidth = 1920f - 2f * (Margin + Mathf.Max(SideWidth, StatusWidth) + Margin);
        RectTransform banner = Panel(root.transform, "Banner", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                     new Vector2(0f, -Margin), new Vector2(bannerWidth, 104f), out bannerGroup);
        bannerTitle = Label(banner, "Title", 36f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 20f), new Vector2(bannerWidth - 40f, 48f));
        bannerObjective = Label(banner, "Objective", 22f, FontStyles.Normal, TextAlignmentOptions.Center, new Vector2(0f, -24f), new Vector2(bannerWidth - 40f, 34f));
        bannerObjective.textWrappingMode = TextWrappingModes.NoWrap;
        bannerObjective.enableAutoSizing = true;
        bannerObjective.fontSizeMin = 14f;
        bannerObjective.fontSizeMax = 22f;

        // ---- Danger warning: under the banner, same width.
        RectTransform danger = Empty(root.transform, "Danger", new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                                     new Vector2(0f, -(Margin + 104f + 10f)), new Vector2(bannerWidth, 46f), out dangerGroup);
        Image dangerBack = danger.gameObject.AddComponent<Image>();
        dangerBack.color = new Color(0.35f, 0.02f, 0.02f, 0.8f);
        dangerBack.raycastTarget = false;
        dangerText = Label(danger, "Text", 22f, FontStyles.Bold, TextAlignmentOptions.Center, Vector2.zero, new Vector2(bannerWidth - 20f, 46f));
        dangerText.color = new Color(1f, 0.85f, 0.8f);

        // ---- Fact line: bottom centre, above the controls hint, between the radar and the clock.
        RectTransform fact = Empty(root.transform, "Fact", new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                                   new Vector2(0f, 96f), new Vector2(1180f, 40f), out factGroup);
        factText = Label(fact, "Text", 21f, FontStyles.Italic, TextAlignmentOptions.Center, Vector2.zero, new Vector2(1180f, 40f));
        factText.enableAutoSizing = true;
        factText.fontSizeMin = 14f;
        factText.fontSizeMax = 21f;
        factText.color = Soft;

        // Radar dot shapes, and the shark's own arrow in the middle (drawn last, on top).
        circleSprite = MakeCircleSprite(64, 0f);
        arrowSprite = MakeArrowSprite(64);
        RectTransform me = Rect("Shark", radarArea, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(18f, 18f));
        Image meImg = me.gameObject.AddComponent<Image>();
        meImg.sprite = arrowSprite;
        meImg.color = Glow;
        meImg.raycastTarget = false;
        sharkMarker = me;

        // ---- Off-screen predator arrow (placed at the screen edge each frame, see UpdateThreatFeedback).
        threatArrow = Rect("Predator arrow", root.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(56f, 56f));
        threatArrowImage = threatArrow.gameObject.AddComponent<Image>();
        threatArrowImage.sprite = arrowSprite;
        threatArrowImage.color = Danger;
        threatArrowImage.raycastTarget = false;
        threatArrowImage.enabled = false;

        // ---- GAME OVER: centre.
        RectTransform endPanel = Panel(root.transform, "Game over", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                                       Vector2.zero, new Vector2(700f, 520f), out endGroup);
        endTitle = Label(endPanel, "Title", 46f, FontStyles.Bold, TextAlignmentOptions.Center, new Vector2(0f, 214f), new Vector2(660f, 60f));
        endBody = Label(endPanel, "Body", 24f, FontStyles.Normal, TextAlignmentOptions.Top, new Vector2(0f, 30f), new Vector2(650f, 300f));
        endFact = Label(endPanel, "Fact", 19f, FontStyles.Italic, TextAlignmentOptions.Bottom, new Vector2(0f, -200f), new Vector2(650f, 100f));
        endFact.color = Soft;
        endFact.text = "Lantern sharks feed near the surface at night and digest in the deep by day. " +
                       "Animals that migrate like this carry carbon into the deep sea, helping the ocean store it. " +
                       "(Carbon amounts are estimates: about 0.5 g per prey.)";
        ApplyMuseumLayout();
    }

    /// <summary>Combine gameplay information in one low-profile companion at the top centre.</summary>
    public void ApplyMuseumLayout()
    {
        ComposeCompanion();
    }

    private void StyleSonar()
    {
        if (radarArea == null) return;
        // Replace the old two-ring face while preserving contact coordinates and heading.
        Image oldFace = radarArea.GetComponent<Image>();
        if (oldFace != null) oldFace.enabled = false;
        foreach (Transform child in radarArea)
            if (child.name == "Ring") child.gameObject.SetActive(false);

        Transform face = radarArea.Find("Lantern sonar");
        if (face == null)
        {
            RectTransform rect = Rect("Lantern sonar", radarArea, new Vector2(0.5f, 0.5f),
                                      new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RadarSize, RadarSize));
            var graphic = rect.gameObject.AddComponent<LanternSonarGraphic>();
            graphic.raycastTarget = false;
            rect.gameObject.layer = radarArea.gameObject.layer;
            face = rect;
        }
        if (face.GetComponent<CanvasRenderer>() == null)
        {
            face.gameObject.AddComponent<CanvasRenderer>();
            face.GetComponent<LanternSonarGraphic>().SetAllDirty();
        }
        face.SetAsFirstSibling();
        TMP_Text range = radarArea.Find("Sonar range")?.GetComponent<TMP_Text>();
        if (range == null)
            range = Label(radarArea, "Sonar range", 10f, FontStyles.Normal, TextAlignmentOptions.Center,
                          new Vector2(0f, -96f), new Vector2(50f, 16f));
        range.text = RadarRange.ToString("0") + " m";
        range.gameObject.layer = radarArea.gameObject.layer;
        range.color = new Color(0.45f, 0.76f, 0.81f, 0.8f);
        range.gameObject.SetActive(!UsesCompanionHud);
        if (sharkMarker != null)
        {
            sharkMarker.sizeDelta = UsesCompanionHud ? new Vector2(22f, 26f) : new Vector2(14f,18f);
            sharkMarker.GetComponent<Image>().color = new Color(0.55f, 0.97f, 1f);
            sharkMarker.SetAsLastSibling();
        }
    }

    private void ApplyStatusPalette()
    {
        if (healthFillImage != null) healthFillImage.color = Health;
        if (staminaFillImage != null) staminaFillImage.color = Breath;
        if (stomachFillImage != null) stomachFillImage.color = Nourishment;
        // Unified bioluminescent abyssal-navy glass tracks matching the shark's navy interior & glowing sonar dial.
        Color track = new Color(0.016f, 0.080f, 0.140f, 0.94f);
        if (healthBar != null) healthBar.GetComponent<Image>().color = track;
        if (staminaBar != null) staminaBar.GetComponent<Image>().color = track;
        if (stomachBar != null) stomachBar.GetComponent<Image>().color = track;
    }

#if UNITY_EDITOR
    /// <summary>Used by the scene builder to create and preview the editable gameplay UI.</summary>
    public void BuildSceneLayout()
    {
        gm = GetComponent<GameManager>();
        shark = gm != null ? gm.Shark : null;
        eater = gm != null ? gm.Eater : null;
        Build();
        foreach (CanvasGroup group in Groups()) group.alpha = 1f;
        dangerGroup.alpha = endGroup.alpha = 0f;
        vignette.enabled = threatArrowImage.enabled = false;
        healthLabel.text = "HEALTH<pos=68%><b>100%</b>";
        staminaLabel.text = "STAMINA<pos=68%><b>100%</b>";
        stomachLabel.text = $"FOOD<pos=66%><b>0/{(gm != null ? gm.PreyNeeded : 3)}</b>";
        carbonLabel.text = "CARBON STORED  <b>~0.0 g</b>";
        SetFill(healthFill, 1f);
        SetFill(staminaFill, 1f);
        SetFill(stomachFill, 0f);
        healthFillImage.color = Health;
        staminaFillImage.color = Breath;
        stomachFillImage.color = Nourishment;
        UpdateCompanionBarLabels();
        recoverMarker.gameObject.SetActive(false);
        surviveMarker.gameObject.SetActive(false);
        clockTime.text = "19:00";
        clockLabel.text = "DAY 1  \u00B7  NIGHT";
        clockLabel.color = Ink;
        bannerTitle.text = "FEEDING ZONE - EAT!";
        bannerTitle.color = Good;
        bannerObjective.text = "Eat, avoid predators, and return to the deep before daylight.";
        bannerObjective.color = Ink;
        bannerObjective.fontStyle = FontStyles.Normal;
        factText.text = "<color=#73D9FF><b>TIP</b></color>  Lantern sharks glow: light organs on the belly hide their outline from animals below.";
    }
#endif

    /// <summary>A soft-edged white disc (thickness 0) or ring (thickness = fraction of the radius).</summary>
    private static Sprite MakeCircleSprite(int size, float thickness)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        float r = size * 0.5f, edge = 1.5f;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                float outer = Mathf.Clamp01((r - d) / edge);
                float a = thickness <= 0f ? outer : outer * Mathf.Clamp01((d - (r - thickness * r)) / edge);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>White at the screen's edges fading to clear in the middle (tinted red / orange by threat).</summary>
    private static Sprite MakeVignetteSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;   // -1..1
                float d = Mathf.Sqrt(u * u * 0.8f + v * v * 0.8f);                       // 0 centre .. ~1.26 corner
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1.15f, d));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>A sleek directional fish/chevron dart pointing up (+Y = front) so sonar clearly shows heading.</summary>
    private static Sprite MakeDartSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        float aa = 1.6f / size;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Abs((x + 0.5f) / size - 0.5f); // 0..0.5 symmetric
                float v = (y + 0.5f) / size;                   // 0 bottom (tail) .. 1 top (nose)
                // Sleek pointed nose tapering to swept tail fins with a crisp V-notch at the rear.
                float noseLimit = 0.94f;
                float tailBase = 0.10f;
                float outerHalfW = 0.42f * Mathf.Clamp01((noseLimit - v) / (noseLimit - tailBase));
                float notchY = 0.32f - u * 0.58f; // V-notch cuts upward at center (u=0 -> 0.32, u=0.38 -> 0.10)
                float inOuter = Mathf.Clamp01((outerHalfW - u) / aa);
                float aboveTail = Mathf.Clamp01((v - Mathf.Max(tailBase, notchY)) / aa);
                float belowNose = Mathf.Clamp01((noseLimit - v) / aa);
                float a = inOuter * aboveTail * belowNose;
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>A crisp 4-point diamond for drifting jellyfish obstacles (distinct from directional darts).</summary>
    private static Sprite MakeDiamondSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        float aa = 1.6f / size;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = Mathf.Abs((x + 0.5f) / size - 0.5f);
                float v = Mathf.Abs((y + 0.5f) / size - 0.5f);
                float manhattan = u + v;
                float a = Mathf.Clamp01((0.42f - manhattan) / aa);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    /// <summary>A white arrowhead pointing up (rotate 180 deg for "below").</summary>
    private static Sprite MakeArrowSprite(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                // Triangle: apex at the top centre, base along the bottom.
                float u = (x + 0.5f) / size - 0.5f, v = (y + 0.5f) / size;   // v: 0 bottom, 1 top
                float halfWidth = 0.5f * (1f - v);
                float a = Mathf.Clamp01((halfWidth - Mathf.Abs(u)) * size / 1.5f) * Mathf.Clamp01(v * size / 1.5f);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
    }

    private static void Fade(CanvasGroup g, float target)
    {
        if (g != null) g.alpha = Mathf.MoveTowards(g.alpha, target, Time.unscaledDeltaTime * 3f);
    }

    private static void SetFill(RectTransform fill, float fraction)
    {
        if (fill != null) fill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
    }

    // ---------- UI building helpers ----------
    private static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = pivot;
        rect.sizeDelta = size;
        rect.anchoredPosition = pos;
        return rect;
    }

    private static RectTransform Empty(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
                                       out CanvasGroup group)
    {
        RectTransform rect = Rect(name, parent, anchor, pivot, pos, size);
        group = rect.gameObject.AddComponent<CanvasGroup>();
        group.interactable = group.blocksRaycasts = false;
        return rect;
    }

    private static RectTransform Panel(Transform parent, string name, Vector2 anchor, Vector2 pivot, Vector2 pos, Vector2 size,
                                       out CanvasGroup group)
    {
        RectTransform rect = Empty(parent, name, anchor, pivot, pos, size, out group);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = PanelColor;
        image.raycastTarget = false;
        return rect;
    }

    /// <summary>A compact, named live stat inside the shark's body.</summary>
    private static RectTransform StatRow(Transform parent, string name, float y, out TMP_Text label, out RectTransform fill, out Image fillImage)
    {
        label = Label(parent, name + " label", 15f, FontStyles.Normal, TextAlignmentOptions.Left, new Vector2(0f, y), new Vector2(200f, 18f));
        label.textWrappingMode = TextWrappingModes.NoWrap;
        RectTransform bar = Bar(parent, new Vector2(0f, y - 14f), new Vector2(200f, 9f), out fill, out fillImage);
        bar.name = name + " bar";
        return bar;
    }

    private static RectTransform Bar(Transform parent, Vector2 pos, Vector2 size, out RectTransform fill, out Image fillImage)
    {
        RectTransform back = Rect("Bar", parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, size);
        Image backImage = back.gameObject.AddComponent<Image>();
        backImage.color = BarBack;
        backImage.raycastTarget = false;

        fill = new GameObject("Fill", typeof(RectTransform)).GetComponent<RectTransform>();
        fill.SetParent(back, false);
        fill.anchorMin = Vector2.zero;
        fill.anchorMax = new Vector2(0f, 1f);
        fill.offsetMin = fill.offsetMax = Vector2.zero;
        fillImage = fill.gameObject.AddComponent<Image>();
        fillImage.color = Glow;
        fillImage.raycastTarget = false;
        return back;
    }

    private static TMP_Text Label(Transform parent, string name, float size, FontStyles style, TextAlignmentOptions align,
                                  Vector2 pos, Vector2 bounds)
    {
        RectTransform rect = Rect(name, parent, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), pos, bounds);
        TMP_Text label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = TMP_Settings.defaultFontAsset;
        label.fontSize = size;
        label.fontStyle = style;
        label.alignment = align;
        label.color = Ink;
        label.raycastTarget = false;
        label.textWrappingMode = TextWrappingModes.Normal;
        return label;
    }
}
