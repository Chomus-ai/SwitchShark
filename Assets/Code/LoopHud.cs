using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The game's HUD. Uses the saved scene layout, with runtime building as a fallback.
///   Status  (bottom left): lantern-shark silhouette with live HEALTH, STAMINA and STOMACH
///           bars inside its body, plus CARBON stored. Visible throughout gameplay.
///   Banner  (bottom centre, between the side panels): what to do now; news and
///           hits / heals flash on its second line (no pop-ups)
///   Danger  (above the banner): a predator is hunting you / too shallow in daylight
///   Radar   (bottom right, heading-up): green = food, orange = obstacle (jellyfish), red = predator;
///           big solid dot = same depth,
///           smaller fainter arrow = above (points up) / below (points down)
///   Clock   (inside the bottom banner): the time, DAY n, NIGHT / DAWN / DAY
///   Fact    (below the objective, inside the banner): short lantern-shark facts for the current phase
///   GAME OVER panel. (High scores are on the main menu, ControlModeMenu.)
/// Works for Arduino and keyboard/mouse: it only reads game state (and names the dash button).
/// </summary>
public class LoopHud : MonoBehaviour
{
    [SerializeField, Tooltip("Scene minimap and depth meter. Shares this HUD's canvas and gameplay visibility.")]
    private DepthHud navigationHud;
    private GameManager gm;
    private SharkEater eater;
    private SharkRise shark;
    private DangerSpawner dangers;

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

    // Radar (bottom left, heading-up): green = food, orange = obstacle, red = predator; big solid dot = same depth,
    // smaller fainter arrow = above (points up) / below (points down).
    private FishSpawner fishSpawner;
    [SerializeField, HideInInspector] private CanvasGroup radarGroup;
    [SerializeField, HideInInspector] private RectTransform radarArea, sharkMarker;
    private readonly System.Collections.Generic.List<Image> blips = new System.Collections.Generic.List<Image>();
    private readonly System.Collections.Generic.List<Vector3> dangerPositions = new System.Collections.Generic.List<Vector3>();
    [SerializeField, HideInInspector] private Sprite circleSprite, ringSprite, arrowSprite;
    private const float RadarSize = 250f;
    private const float RadarRange = 32f;       // world units from the centre to the edge
    private const float SameDepthBand = 2.5f;   // within this height difference = "same depth"

    // Danger you can feel without the radar: red (predator) / orange (obstacle) screen edges that
    // grow as the threat closes in, a red flash when hit, and an arrow to a predator hunting off-screen.
    [SerializeField, HideInInspector] private Image vignette;
    [SerializeField, HideInInspector] private RectTransform threatArrow;
    [SerializeField, HideInInspector] private Image threatArrowImage;
    private float hitFlash;

    // News flashed on the banner's second line instead of pop-ups.
    private string flashText;
    private Color flashColor;
    private float flashUntil;

    // Layout (reference resolution 1920 x 1080). The minimap block is 336 x 236 at 24 px from the corner.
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
    private static readonly Color Good = new Color(0.45f, 0.95f, 0.6f);
    private static readonly Color Health = new Color(1f, 0.4f, 0.46f);    // coral red = health
    private static readonly Color HealthCritical = new Color(1f, 0.16f, 0.23f);
    private static readonly Color Nourishment = new Color(1f, 0.78f, 0.24f); // amber = food
    private static readonly Color Danger = new Color(1f, 0.35f, 0.3f);    // predators (red)
    private static readonly Color Obstacle = new Color(1f, 0.66f, 0.2f);   // jellyfish / obstacles (orange)
    private static readonly Color Breath = new Color(0.65f, 0.92f, 0.45f); // light green = stamina
    private static readonly Color BreathBoost = new Color(0.8f, 1f, 0.6f);
    private static readonly Color Breathless = new Color(0.4f, 0.48f, 0.34f);

    // Facts shown per phase (rotating). Kept general and accurate; see the research notes.
    private static readonly string[] RiseFacts =
    {
        "Every night, countless deep-sea animals swim up to feed in the dark - the biggest daily migration on Earth.",
        "Bigger sharks and fish hunt lantern sharks. Darkness is their best protection.",
        "Lantern sharks glow: light organs on the belly hide their outline from animals below.",
    };
    private static readonly string[] EatFacts =
    {
        "Upper twilight: most food. Lower twilight: fewer prey and patrolling hunters.",
        "Lantern sharks eat krill, shrimp, small fish and squid.",
        "A small shark eats only a few percent of its body weight a day - its stomach fills up fast.",
        "Food is energy: eating heals the shark for the trip home.",
        "Hunters that chase by sight see poorly in the dark - the night is the lantern shark's safest time to feed.",
    };
    private static readonly string[] ReturnFacts =
    {
        "At dawn the shark must hide in the deep again - in daylight it is easy to see.",
        "Animals that feed near the surface and swim back down carry carbon into the deep sea.",
        "Digestion takes hours - the deeper it happens, the longer that carbon stays down.",
        "As the sun rises, sight hunters like tuna and bigger sharks can see again. Time to go deep!",
    };
    private static readonly string[] DayFacts =
    {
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
        if (Application.isPlaying && ownsRuntimeCanvas && root != null) Destroy(root);
    }

    private void HandleFishEaten(string species, int points)
    {
        stomachPulse = 1f;
        // Prey down in the deep are a very rare lucky find (FishSpawner's deep-sea "miracle").
        if (shark != null && shark.IsInDeep) Flash($"A RARE LUCKY FIND IN THE DEEP!  A {species} that stayed down", Good, 3f);
    }

    private void HandleHurt(string what, float damage)
    {
        healthPulse = 1f;
        hitFlash = 1f;
        Flash(what == "predator" ? $"BITTEN by a predator!  -{damage:0} health" : $"STUNG by a jellyfish!  -{damage:0} health", Danger, 2f);
    }

    private void HandleHealed(float amount)
    {
        healthPulse = 1f;
        Flash($"Food heals:  +{amount:0} health", Good, 1.5f);
    }

    private void HandleAnnouncement(string message, bool good) => Flash(message, good ? Good : Warm, 3.5f);

    private void HandleOutOfBreath() =>
        Flash(UsingArduino ? "OUT OF BREATH!  Let go of the squeeze so the shark can breathe"
                           : "OUT OF BREATH!  Let go of SHIFT so the shark can breathe", Warm, 2.5f);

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
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        bool gameOver = state == GameState.Surface;
        bool hunting = swimming && dangers != null && dangers.PredatorHunting;   // hunters also hunt in the feeding zone
        bool exposed = shark != null && shark.IsExposed;
        // At the top of the twilight zone: the sunlit water above is too bright for a lantern shark.
        bool sunlit = shark != null && shark.AtLightLimit;

        Fade(clockGroup, swimming || gameOver ? 1f : 0f);
        Fade(bannerGroup, swimming ? 1f : 0f);
        Fade(dangerGroup, swimming && (hunting || exposed || sunlit) ? 0.75f + 0.25f * Mathf.Sin(Time.time * 10f) : 0f);
        Fade(statusGroup, swimming ? 1f : 0f);
        FadeNavigation(swimming ? 1f : 0f);
        Fade(factGroup, swimming ? 1f : 0f);
        Fade(radarGroup, swimming ? 1f : 0f);
        Fade(endGroup, gameOver ? 1f : 0f);

        if (!swimming && !gameOver) return;

        UpdateClock();
        if (swimming)
        {
            UpdateBanner(state);
            UpdateStatus();
            UpdateFact(state);
            UpdateRadar();
            UpdateThreatFeedback(hunting);
            bool hunter = dangers != null && dangers.HunterHunting;
            if (hunting && hunter) dangerText.text = $"A HUNTER HAS SPOTTED YOU!  {DashHint()} and dive into the dark deep";
            else if (hunting) dangerText.text = $"A BIGGER SHARK IS HUNTING YOU!  {DashHint()} and steer away";
            else if (exposed) dangerText.text = "DAYLIGHT - HUNTERS CAN SEE YOU UP HERE!  Dive back into the deep";
            else if (sunlit) dangerText.text = "TOO BRIGHT ABOVE - lantern sharks stay out of the sunlit zone";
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

    private string DashHint() => UsingArduino ? "Hold the squeeze to dash" : "Hold SHIFT to dash";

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
        string objective;
        switch (state)
        {
            case GameState.Rise:
                bannerTitle.text = "THE DEEP SEA - SURVIVE THE CLIMB";
                bannerTitle.color = Glow;
                objective = $"Reach the feeding zone, avoid jellyfish and predators  ·  {Mathf.RoundToInt(gm.RiseProgress * 100f)}%";
                break;

            case GameState.Eat:
                bool full = eater != null && eater.IsFull;
                bannerTitle.text = full ? "STOMACH FULL - DIGESTING" : "FEEDING ZONE - EAT!";
                bannerTitle.color = full ? Full : Good;
                objective = full ? $"Wait for room, or head down early  ·  feeding ends at dawn ({Hour(gm.DawnHour)})"
                          : gm.AteEnough ? $"Enough food for today - keep eating for more carbon  ·  dawn at {Hour(gm.DawnHour)}"
                          : $"Eat {gm.PreyNeeded - (eater != null ? eater.EatenCount : 0)} more prey by 18:00 to survive  ·  dawn at {Hour(gm.DawnHour)}";
                break;

            case GameState.Return:
                bannerTitle.text = "DAWN - SWIM BACK TO THE DEEP";
                bannerTitle.color = Warm;
                objective = shark != null && shark.IsInDeep
                    ? $"Safe in the deep - stay here  ·  daytime from {Hour(gm.ReturnDeadlineHour)}"
                    : "Day is coming - hunters see well in daylight. Get back to the dark deep!";
                break;

            default: // Day - not feeding time
                float h = gm.ClockHours, open = gm.FeedingStartHour;
                bool soon = h < open && h >= open - 1f;   // the hour before feeding time
                bool snack = gm.InFeedingZone && !soon;
                bannerTitle.text = snack ? "FEEDING IN DAYLIGHT - RISKY!" : soon ? "GET READY - NIGHT IS FALLING" : "DAYTIME - STAY IN THE DEEP";
                bannerTitle.color = snack ? Danger : soon ? Glow : Warm;
                objective = snack
                    ? (gm.AteEnough ? "The hunters can see you in daylight - eat fast and dive home!"
                                    : $"A risky meal: the hunters can see you in daylight  ·  need {gm.PreyNeeded} by 18:00")
                    : shark != null && shark.IsExposed
                    ? "Hunters can see you in the daylight - dive back into the deep!"
                    : shark != null && shark.AtDayWall
                    ? $"The twilight zone opens at feeding time ({Hour(open)}) - wait in the deep"
                    : $"Survive in the deep, avoid danger  ·  feeding time at {Hour(open)}";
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
        healthLabel.text = $"HEALTH  <b>{Mathf.CeilToInt(hp * 100f)}%</b>";
        SetFill(healthFill, hp);
        healthFillImage.color = Color.Lerp(HealthCritical, Health, Mathf.InverseLerp(0.15f, 0.6f, hp));

        // Stamina: the shark's breath. Boosting uses it, letting go refills it.
        if (shark != null)
        {
            float st = shark.Stamina01;
            bool breathless = shark.IsOutOfBreath;
            // The banner and controls hint explain boosting; keep the in-body label readable.
            staminaLabel.text = breathless ? "STAMINA  <b>REST</b>"
                : $"STAMINA  <b>{Mathf.CeilToInt(st * 100f)}%</b>";
            SetFill(staminaFill, st);
            float blink = 0.6f + 0.4f * Mathf.Sin(Time.time * 10f);
            staminaFillImage.color = breathless ? Color.Lerp(Breathless, Warm, 0.5f - 0.5f * blink) : shark.IsBoosting ? BreathBoost : Breath;
            staminaLabel.color = breathless ? Color.Lerp(Ink, Warm, blink) : Ink;

            // Tick on the stamina bar while out of breath: boosting comes back from here.
            recoverMarker.anchorMin = new Vector2(shark.OutOfBreathRecovery, 0f);
            recoverMarker.anchorMax = new Vector2(shark.OutOfBreathRecovery, 1f);
            recoverMarker.gameObject.SetActive(breathless);
            float boost = shark.BoostFraction;
            staminaBar.localScale = new Vector3(1f + 0.03f * boost, 1f + 0.25f * boost, 1f);
        }

        if (eater != null)
        {
            // Stomach: fills when eating, empties slowly as it digests.
            stomachLabel.text = $"STOMACH  <b>{eater.StomachContents:0.#}/{eater.StomachCapacity}</b>";
            SetFill(stomachFill, eater.Fullness);
            stomachFillImage.color = eater.IsFull ? Full : Nourishment;

            // Marker: how much the shark must eat tonight to survive the day.
            if (surviveMarker != null)
            {
                float x = Mathf.Clamp01(gm.PreyNeeded / (float)Mathf.Max(1, eater.StomachCapacity));
                surviveMarker.anchorMin = new Vector2(x, 0f);
                surviveMarker.anchorMax = new Vector2(x, 1f);
                surviveMarker.gameObject.SetActive(!gm.AteEnough);
            }

        }
        carbonLabel.text = $"CARBON STORED  <b>{Grams(gm.TotalCarbonGrams)}</b>";

        float dt = Time.unscaledDeltaTime * 3f;
        stomachPulse = Mathf.MoveTowards(stomachPulse, 0f, dt);
        healthPulse = Mathf.MoveTowards(healthPulse, 0f, dt);
        stomachBar.localScale = new Vector3(1f + 0.05f * stomachPulse, 1f + 0.4f * stomachPulse, 1f);
        healthBar.localScale = new Vector3(1f + 0.05f * healthPulse, 1f + 0.4f * healthPulse, 1f);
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

    // ---------- Danger you can feel: screen edges, hit flash, off-screen arrow ----------
    private void UpdateThreatFeedback(bool hunting)
    {
        if (vignette == null) return;
        float predator = dangers != null ? dangers.PredatorThreat : 0f;
        float obstacle = dangers != null ? dangers.ObstacleThreat * 0.6f : 0f;
        hitFlash = Mathf.MoveTowards(hitFlash, 0f, Time.deltaTime * 2.5f);

        // Red for predators, orange for obstacles; pulses while a predator is hunting.
        bool red = predator >= obstacle || hitFlash > 0.05f;
        float threat = Mathf.Max(predator, obstacle);
        float pulse = hunting ? 0.75f + 0.25f * Mathf.Sin(Time.time * 9f) : 1f;
        float a = Mathf.Max(threat * 0.75f * pulse, hitFlash * 0.9f);
        Color c = red ? Danger : Obstacle;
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
        if (radarArea == null || shark == null) { HideBlips(0); return; }

        Transform s = shark.transform;
        Vector3 fwd = s.forward; fwd.y = 0f;
        Quaternion toLocal = Quaternion.Inverse(Quaternion.LookRotation(fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward));
        Vector3 sharkPos = s.position;
        int used = 0;

        // Food: only while it can be eaten (the feeding zone at feeding time).
        // Prey always wait in the feeding zone (fewer by day): green, with arrows while they are above.
        if (fishSpawner != null)
            foreach (GameObject fish in fishSpawner.AliveFish)
            {
                if (fish == null || !fish.activeInHierarchy || !fishSpawner.IsPrey(fish)) continue;
                Edible e = fish.GetComponent<Edible>();
                if (e == null || e.IsEaten) continue;
                Dot(ref used, sharkPos, toLocal, fish.transform.position, Good);
            }

        // Obstacles (orange: jellyfish - stay clear) and predators (red: they hunt the shark).
        dangerPositions.Clear();
        if (dangers != null) dangers.GetObstaclePositions(dangerPositions);
        foreach (Vector3 p in dangerPositions) Dot(ref used, sharkPos, toLocal, p, Obstacle);

        dangerPositions.Clear();
        if (dangers != null) dangers.GetPredatorPositions(dangerPositions);
        foreach (Vector3 p in dangerPositions) Dot(ref used, sharkPos, toLocal, p, Danger);

        HideBlips(used);
        if (sharkMarker != null) sharkMarker.SetAsLastSibling();   // the shark stays on top
    }

    /// <summary>Same depth = big solid dot; above / below = smaller, fainter arrow pointing up / down.</summary>
    private void Dot(ref int used, Vector3 sharkPos, Quaternion toLocal, Vector3 pos, Color color)
    {
        Vector3 rel = pos - sharkPos;
        Vector3 flat = toLocal * new Vector3(rel.x, 0f, rel.z);   // shark's heading = up on the radar
        if (flat.magnitude > RadarRange) return;

        Image img = GetBlip(used++);
        img.rectTransform.anchoredPosition = new Vector2(flat.x, flat.z) / RadarRange * (RadarSize * 0.432f);

        float dy = rel.y;
        bool sameDepth = Mathf.Abs(dy) <= SameDepthBand;
        float t = Mathf.Clamp01((Mathf.Abs(dy) - SameDepthBand) / 15f);   // 0 = just off, 1 = far above / below
        float size = sameDepth ? 16f : Mathf.Lerp(13f, 7f, t);

        img.sprite = sameDepth ? circleSprite : arrowSprite;
        img.rectTransform.sizeDelta = new Vector2(size, size);
        img.rectTransform.localRotation = sameDepth ? Quaternion.identity : Quaternion.Euler(0f, 0f, dy > 0f ? 0f : 180f);
        color.a = sameDepth ? 1f : Mathf.Lerp(0.85f, 0.3f, t);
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
            body.AppendLine($"<size=80%>Dodge the jellyfish and predators ({DashHint().ToLower()}), and stay in the deep by day.</size>");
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
        endBody.text = body.ToString();
    }

    /// <summary>Carbon is an estimate (see SharkEater), so it is shown with a "~".</summary>
    private static string Grams(float g) => $"~{g:0.0} g";
    private static string Hour(float h) => $"{Mathf.FloorToInt(h):00}:00";

    // ------------------------------------------------------------------
    private CanvasGroup[] Groups() =>
        new[] { clockGroup, bannerGroup, dangerGroup, statusGroup, factGroup, radarGroup, navigationGroup, endGroup }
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

    private void FadeNavigation(float target)
    {
        if (navigationGroups != null && navigationGroups.Length > 0)
        {
            foreach (CanvasGroup group in navigationGroups) Fade(group, target);
        }
        else
        {
            Fade(navigationGroup, target);
        }
    }

    private void Build()
    {
        // Scene references survive saving and Play-mode reloads. Reuse their layout.
        if (root != null && statusGroup != null && endGroup != null && radarArea != null)
        {
            root.SetActive(true);
            ConfigureNavigation();
            FitSharkVitals();
            ApplyStatusPalette();
            StyleSonar();
            ComposeSeabedBanner();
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
        legend.text = "<color=#73F299>GREEN</color> food  <color=#FFA833>ORANGE</color> obstacle  <color=#FF5A4D>RED</color> predator  arrow = above / below";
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

    /// <summary>Place frequently read gameplay information near visitors' lower viewing area.</summary>
    public void ApplyMuseumLayout()
    {
        if (root == null) return;
        PlacePanel(statusGroup, new Vector2(0f, 0f), new Vector2(Margin, Margin));
        if (statusGroup != null)
        {
            RectTransform status = (RectTransform)statusGroup.transform;
            if (status.sizeDelta.x > 448f)
                status.sizeDelta *= 448f / status.sizeDelta.x;
        }
        FitSharkVitals();
        ApplyStatusPalette();
        PlacePanel(radarGroup, new Vector2(1f, 0f), new Vector2(-(Margin + 152f + 30f), Margin));
        // The seabed decoration extends 12 px below the banner's panel.
        PlacePanel(bannerGroup, new Vector2(0.5f, 0f), new Vector2(0f, Margin + 12f));
        PlacePanel(dangerGroup, new Vector2(0.5f, 0f), new Vector2(0f, Margin + 202f));
        if (dangerGroup != null) ((RectTransform)dangerGroup.transform).sizeDelta = new Vector2(840f, 46f);
        if (dangerText != null) dangerText.rectTransform.sizeDelta = new Vector2(820f, 46f);
        if (radarArea != null)
        {
            ((RectTransform)radarGroup.transform).sizeDelta = new Vector2(RadarSize, 344f);
            radarArea.anchorMin = radarArea.anchorMax = radarArea.pivot = new Vector2(0.5f, 1f);
            radarArea.anchoredPosition = new Vector2(0f, -40f);
            TMP_Text radarHeading = radarGroup.transform.Find("Radar heading")?.GetComponent<TMP_Text>();
            if (radarHeading != null) radarHeading.gameObject.SetActive(false);
            RectTransform legend = radarGroup.transform.Find("Legend") as RectTransform;
            if (legend != null)
            {
                legend.anchorMin = legend.anchorMax = legend.pivot = new Vector2(0.5f, 0f);
                legend.anchoredPosition = Vector2.zero;
                legend.sizeDelta = new Vector2(RadarSize, 44f);
                TMP_Text legendText = legend.GetComponent<TMP_Text>();
                legendText.text = "<color=#73F299>Food</color>   <color=#FFA833>Obstacles</color>   <color=#FF5A4D>Predators</color>\nArrows: above / below";
                legendText.enableAutoSizing = false;
                legendText.fontSize = 12f;
                legendText.alignment = TextAlignmentOptions.Center;
                legendText.textWrappingMode = TextWrappingModes.Normal;
            }
        }
        StyleSonar();
        if (navigationHud != null) navigationHud.ApplyMuseumLayout();
        ComposeSeabedBanner();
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
        if (sharkMarker != null)
        {
            sharkMarker.sizeDelta = new Vector2(14f, 18f);
            sharkMarker.GetComponent<Image>().color = new Color(0.55f, 0.97f, 1f);
            sharkMarker.SetAsLastSibling();
        }
    }

    private void ApplyStatusPalette()
    {
        if (healthFillImage != null) healthFillImage.color = Health;
        if (staminaFillImage != null) staminaFillImage.color = Breath;
        if (stomachFillImage != null) stomachFillImage.color = Nourishment;
        if (healthBar != null) healthBar.GetComponent<Image>().color = new Color(0.24f, 0.065f, 0.095f, 0.95f);
        if (staminaBar != null) staminaBar.GetComponent<Image>().color = new Color(0.1f, 0.19f, 0.065f, 0.95f);
        if (stomachBar != null) stomachBar.GetComponent<Image>().color = new Color(0.24f, 0.17f, 0.045f, 0.95f);
    }

    private void FitSharkVitals()
    {
        // Inset the contents while preserving the lantern shark artwork's size.
        Transform vitals = statusGroup != null ? statusGroup.transform.Find("Vitals") : null;
        if (vitals != null) vitals.localScale = Vector3.one * 0.82f;
    }

    private void ComposeSeabedBanner()
    {
        if (bannerGroup == null || clockGroup == null || factGroup == null) return;
        var panel = (RectTransform)bannerGroup.transform;
        panel.sizeDelta = new Vector2(840f, 178f);
        panel.GetComponent<Image>().color = new Color(0.018f, 0.055f, 0.085f, 0.94f);
        var clock = (RectTransform)clockGroup.transform;
        clock.SetParent(panel, false);
        clock.anchorMin = clock.anchorMax = new Vector2(0f, 0.5f);
        clock.pivot = new Vector2(0f, 0.5f);
        clock.anchoredPosition = new Vector2(20f, 24f);
        clock.sizeDelta = new Vector2(156f, 86f);
        var clockBack = clock.GetComponent<Image>();
        if (clockBack != null) clockBack.color = Color.clear;
        PositionBannerText(clockTime, new Vector2(0f, 16f), new Vector2(156f, 50f), 38f);
        clockTime.alignment = TextAlignmentOptions.Center;
        PositionBannerText(clockLabel, new Vector2(0f, -22f), new Vector2(176f, 24f), 14f);
        clockLabel.alignment = TextAlignmentOptions.Center;
        clockLabel.lineSpacing = 0f;
        PositionBannerText(bannerTitle, new Vector2(90f, 51f), new Vector2(588f, 38f), 28f);
        bannerTitle.alignment = TextAlignmentOptions.Left;
        bannerTitle.enableAutoSizing = true;
        bannerTitle.fontSizeMin = 20f;
        bannerTitle.fontSizeMax = 28f;
        PositionBannerText(bannerObjective, new Vector2(90f, 10f), new Vector2(588f, 44f), 20f);
        bannerObjective.alignment = TextAlignmentOptions.Left;
        bannerObjective.textWrappingMode = TextWrappingModes.Normal;
        bannerObjective.enableAutoSizing = true;
        bannerObjective.fontSizeMin = 18f;
        bannerObjective.fontSizeMax = 20f;
        var tip = (RectTransform)factGroup.transform;
        tip.SetParent(panel, false);
        tip.anchorMin = tip.anchorMax = tip.pivot = new Vector2(0.5f, 0.5f);
        tip.anchoredPosition = new Vector2(0f, -55f);
        tip.sizeDelta = new Vector2(740f, 48f);
        PositionBannerText(factText, Vector2.zero, new Vector2(740f, 48f), 19f);
        factText.fontSizeMin = 18f;
        factText.fontSizeMax = 19f;
        factText.textWrappingMode = TextWrappingModes.Normal;
        BannerRule(panel, "Time divider", new Vector2(-222f, 24f), new Vector2(1f, 76f), 0.24f);
        BannerRule(panel, "Tip divider", new Vector2(0f, -22f), new Vector2(792f, 1f), 0.18f);
        BannerRule(panel, "Ocean rim", new Vector2(0f, 88f), new Vector2(840f, 2f), 0.45f);
        RectTransform seabed = panel.Find("Seabed") as RectTransform;
        if (seabed == null)
            seabed = Rect("Seabed", panel, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                          new Vector2(0f, -12f), new Vector2(880f, 260f));
        var art = seabed.GetComponent<RawImage>();
        if (art == null) art = seabed.gameObject.AddComponent<RawImage>();
        art.texture = Resources.Load<Texture2D>("UI/SeabedBanner");
        art.raycastTarget = false;
        seabed.SetAsFirstSibling();
    }

    private static void PositionBannerText(TMP_Text text, Vector2 position, Vector2 size, float fontSize)
    {
        var rect = text.rectTransform;
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
        text.fontSize = fontSize;
        text.textWrappingMode = TextWrappingModes.NoWrap;
    }

    private static void BannerRule(Transform panel, string name, Vector2 position, Vector2 size, float alpha)
    {
        RectTransform rect = panel.Find(name) as RectTransform;
        if (rect == null) rect = Rect(name, panel, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), position, size);
        Image image = rect.GetComponent<Image>();
        if (image == null) image = rect.gameObject.AddComponent<Image>();
        image.color = new Color(Glow.r, Glow.g, Glow.b, alpha);
        image.raycastTarget = false;
    }

    private static void PlacePanel(CanvasGroup group, Vector2 corner, Vector2 position)
    {
        if (group == null) return;
        RectTransform rect = (RectTransform)group.transform;
        rect.anchorMin = rect.anchorMax = rect.pivot = corner;
        rect.anchoredPosition = position;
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
        healthLabel.text = "HEALTH  <b>100%</b>";
        staminaLabel.text = "STAMINA  <b>100%</b>";
        stomachLabel.text = "STOMACH  <b>0/" + (eater != null ? eater.StomachCapacity : 12) + "</b>";
        carbonLabel.text = "CARBON STORED  <b>~0.0 g</b>";
        SetFill(healthFill, 1f);
        SetFill(staminaFill, 1f);
        SetFill(stomachFill, 0f);
        healthFillImage.color = Health;
        staminaFillImage.color = Breath;
        stomachFillImage.color = Nourishment;
        recoverMarker.gameObject.SetActive(false);
        surviveMarker.gameObject.SetActive(false);
        clockTime.text = "19:00";
        clockLabel.text = "DAY 1  \u00B7  NIGHT";
        bannerTitle.text = "FEEDING ZONE - EAT!";
        bannerTitle.color = Good;
        bannerObjective.text = "Eat, avoid predators, and return to the deep before daylight.";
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
