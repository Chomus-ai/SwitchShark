using UnityEngine;

/// <summary>
/// Central audio controller for SwitchShark / reSURFACE:
///   - Seamless depth-layered underwater ambience (Midnight deep rumble <-> Twilight shimmer)
///   - Dynamic boost hydro-rush loop driven by SharkRise.BoostFraction
///   - Stealth tension audio: Predator Spotted sting, dynamic 72-152 BPM racing heartbeat during Chase,
///     hollow sonar search pings during Search, and calm relief cue when escaped
///   - Feeding, quota-met chime, deep carbon digestion bubble-chime, stamina gasp/recovery
///   - 24-hour cycle cues (19:00 dusk rise, 05:00 dawn return, 18:00 day survived)
///   - Full UI, Intro cutscene card whoosh, Game Over, High Score fanfare &amp; virtual keyboard SFX
///
/// Automatically added by GameManager and loads default .wav clips from Resources/Audio/.
/// Any clip slot can be overridden in the Inspector with custom / Asset Store audio.
/// </summary>
public class GameAudioManager : MonoBehaviour
{
    public static GameAudioManager Instance { get; private set; }

    [Header("Master Volumes")]
    [SerializeField, Range(0f, 1f)] private float masterVolume = 0.85f;
    [SerializeField, Range(0f, 1f)] private float ambienceVolume = 0f;
    [SerializeField, Range(0f, 1f)] private float sfxVolume = 0.85f;
    [SerializeField, Range(0f, 1f)] private float uiVolume = 0.72f;

    [Header("Optional Clip Overrides (leave empty to use Resources/Audio/*.wav)")]
    [SerializeField] private AudioClip deepAmbienceLoop;
    [SerializeField] private AudioClip twilightAmbienceLoop;
    [SerializeField] private AudioClip boostLoop;
    [SerializeField] private AudioClip shipRumbleLoop;
    [SerializeField] private AudioClip uiHoverClip;
    [SerializeField] private AudioClip uiConfirmClip;
    [SerializeField] private AudioClip uiStartClip;
    [SerializeField] private AudioClip uiBackClip;
    [SerializeField] private AudioClip uiErrorClip;
    [SerializeField] private AudioClip cardWhooshClip;
    [SerializeField] private AudioClip biteClip;
    [SerializeField] private AudioClip quotaMetClip;
    [SerializeField] private AudioClip carbonPelletClip;
    [SerializeField] private AudioClip outOfBreathClip;
    [SerializeField] private AudioClip breathReadyClip;
    [SerializeField] private AudioClip predatorSpottedClip;
    [SerializeField] private AudioClip heartbeatBeatClip;
    [SerializeField] private AudioClip searchPingClip;
    [SerializeField] private AudioClip stealthClearClip;
    [SerializeField] private AudioClip hitPredatorClip;
    [SerializeField] private AudioClip hitJellyfishClip;
    [SerializeField] private AudioClip hitBrineClip;
    [SerializeField] private AudioClip netTangleClip;
    [SerializeField] private AudioClip plasticSickClip;
    [SerializeField] private AudioClip geigerTickClip;
    [SerializeField] private AudioClip mineBoomClip;
    [SerializeField] private AudioClip lightWarningClip;
    [SerializeField] private AudioClip duskRiseClip;
    [SerializeField] private AudioClip dawnReturnClip;
    [SerializeField] private AudioClip daySurvivedClip;
    [SerializeField] private AudioClip gameOverClip;
    [SerializeField] private AudioClip highScoreClip;
    [SerializeField] private AudioClip keyTapClip;
    [SerializeField] private AudioClip keyDelClip;
    [SerializeField] private AudioClip keyDoneClip;
    [SerializeField] private AudioClip enterDeepClip;
    [SerializeField] private AudioClip enterFeedingClip;
    [SerializeField] private AudioClip lowHealthClip;
    [SerializeField] private AudioClip stomachFullClip;
    [SerializeField] private AudioClip preyStartleClip;
    [SerializeField] private AudioClip giantPassClip;

    private GameManager gm;
    private SharkRise shark;
    private SharkEater eater;
    private DangerSpawner dangers;
    private OceanAtmosphereEvents atmosphere;

    private AudioSource deepSource;
    private AudioSource twilightSource;
    private AudioSource boostSource;
    private AudioSource shipRumbleSource;
    private AudioSource sceneBgmSource;
    private float sceneBgmBaseVolume;
    private AudioSource[] sfxPool;
    private int poolIndex;

    private bool wasHunting;
    private bool wasSearching;
    private bool wasOutOfBreath;
    private bool inLowHealth;
    private bool quotaMetThisDay;
    private int lastDaysSurvived;
    private int currentDepthZone = -1; // 0 = Midnight, 1 = Lower Twilight, 2 = Upper Feeding

    private float nextHeartbeatTime;
    private float nextSearchPingTime;
    private float nextLightWarnTime;
    private float lastSpottedTime = -10f;
    private float lastHoverTime = -10f;
    private float lastPelletTime = -10f;
    private float lastDepthCueTime = -10f;
    private float lastStomachFullTime = -10f;
    private float lastPreyStartleTime = -10f;
    private float lastGiantPassTime = -20f;
    private float lastNetTangleTime = -10f;
    private float bgmDuckUntil = -10f;
    private float pendingQuotaChimeAt = -1f;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(this);
            return;
        }
        Instance = this;
        LoadDefaultClips();
        BuildSources();
    }

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm != null)
        {
            shark = gm.Shark;
            eater = gm.Eater;
            gm.StateChanged += HandleStateChanged;
            lastDaysSurvived = gm.DaysSurvived;
        }
        dangers = FindAnyObjectByType<DangerSpawner>();
        atmosphere = FindAnyObjectByType<OceanAtmosphereEvents>();
        if (eater != null)
        {
            eater.FishEaten += HandleFishEaten;
            eater.Digested += HandleDigested;
        }
        FindSceneBgm();
        StartLoops();
    }

    private void FindSceneBgm()
    {
        foreach (AudioSource src in FindObjectsByType<AudioSource>(FindObjectsInactive.Include))
        {
            if (src == null || src.transform.IsChildOf(transform)) continue;
            if (src.loop && src.playOnAwake)
            {
                sceneBgmSource = src;
                sceneBgmBaseVolume = src.volume;
                return;
            }
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (gm != null) gm.StateChanged -= HandleStateChanged;
        if (eater != null)
        {
            eater.FishEaten -= HandleFishEaten;
            eater.Digested -= HandleDigested;
        }
    }

    private void LoadDefaultClips()
    {
        // Normal swimming stays quiet so the scene's ocean soundtrack stays clean;
        // deepAmbienceLoop / twilightAmbienceLoop remain available as optional Inspector overrides.
        boostLoop = OrLoad(boostLoop, "Audio/swim_boost_loop");
        shipRumbleLoop = OrLoad(shipRumbleLoop, "Audio/sfx_ship_rumble");
        uiHoverClip = OrLoad(uiHoverClip, "Audio/ui_hover");
        uiConfirmClip = OrLoad(uiConfirmClip, "Audio/ui_confirm");
        uiStartClip = OrLoad(uiStartClip, "Audio/ui_start");
        uiBackClip = OrLoad(uiBackClip, "Audio/ui_back");
        uiErrorClip = OrLoad(uiErrorClip, "Audio/ui_error");
        cardWhooshClip = OrLoad(cardWhooshClip, "Audio/ui_card_whoosh");
        biteClip = OrLoad(biteClip, "Audio/sfx_bite");
        quotaMetClip = OrLoad(quotaMetClip, "Audio/sfx_quota_met");
        carbonPelletClip = OrLoad(carbonPelletClip, "Audio/sfx_carbon_pellet");
        outOfBreathClip = OrLoad(outOfBreathClip, "Audio/sfx_out_of_breath");
        breathReadyClip = OrLoad(breathReadyClip, "Audio/sfx_breath_ready");
        predatorSpottedClip = OrLoad(predatorSpottedClip, "Audio/sfx_predator_spotted");
        heartbeatBeatClip = OrLoad(heartbeatBeatClip, "Audio/sfx_heartbeat_beat");
        searchPingClip = OrLoad(searchPingClip, "Audio/sfx_search_ping");
        stealthClearClip = OrLoad(stealthClearClip, "Audio/sfx_stealth_clear");
        hitPredatorClip = OrLoad(hitPredatorClip, "Audio/sfx_hit_predator");
        hitJellyfishClip = OrLoad(hitJellyfishClip, "Audio/sfx_hit_jellyfish");
        hitBrineClip = OrLoad(hitBrineClip, "Audio/sfx_hit_brine");
        netTangleClip = OrLoad(netTangleClip, "Audio/sfx_net_tangle");
        plasticSickClip = OrLoad(plasticSickClip, "Audio/sfx_plastic_sick");
        geigerTickClip = OrLoad(geigerTickClip, "Audio/sfx_geiger_tick");
        mineBoomClip = OrLoad(mineBoomClip, "Audio/sfx_mine_boom");
        lightWarningClip = OrLoad(lightWarningClip, "Audio/sfx_light_warning");
        duskRiseClip = OrLoad(duskRiseClip, "Audio/sfx_dusk_rise");
        dawnReturnClip = OrLoad(dawnReturnClip, "Audio/sfx_dawn_return");
        daySurvivedClip = OrLoad(daySurvivedClip, "Audio/sfx_day_survived");
        gameOverClip = OrLoad(gameOverClip, "Audio/sfx_game_over");
        highScoreClip = OrLoad(highScoreClip, "Audio/sfx_high_score");
        keyTapClip = OrLoad(keyTapClip, "Audio/sfx_key_tap");
        keyDelClip = OrLoad(keyDelClip, "Audio/sfx_key_del");
        keyDoneClip = OrLoad(keyDoneClip, "Audio/sfx_key_done");
        enterDeepClip = OrLoad(enterDeepClip, "Audio/sfx_enter_deep");
        enterFeedingClip = OrLoad(enterFeedingClip, "Audio/sfx_enter_feeding");
        lowHealthClip = OrLoad(lowHealthClip, "Audio/sfx_low_health");
        stomachFullClip = OrLoad(stomachFullClip, "Audio/sfx_stomach_full");
        preyStartleClip = OrLoad(preyStartleClip, "Audio/sfx_prey_startle");
        giantPassClip = OrLoad(giantPassClip, "Audio/sfx_giant_pass");
    }

    private static AudioClip OrLoad(AudioClip existing, string resourcePath) =>
        existing != null ? existing : Resources.Load<AudioClip>(resourcePath);

    private void BuildSources()
    {
        deepSource = CreateChannel("Ambience Deep", loop: true);
        twilightSource = CreateChannel("Ambience Twilight", loop: true);
        boostSource = CreateChannel("Swim Boost", loop: true);
        shipRumbleSource = CreateChannel("Cargo Ship Rumble", loop: true);

        const int poolSize = 8;
        sfxPool = new AudioSource[poolSize];
        for (int i = 0; i < poolSize; i++)
            sfxPool[i] = CreateChannel("SFX " + i, loop: false);
    }

    private AudioSource CreateChannel(string childName, bool loop)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        src.loop = loop;
        src.spatialBlend = 0f; // crisp 2D exhibit audio
        src.volume = 0f;
        return src;
    }

    private void StartLoops()
    {
        if (deepAmbienceLoop != null) { deepSource.clip = deepAmbienceLoop; deepSource.Play(); }
        if (twilightAmbienceLoop != null) { twilightSource.clip = twilightAmbienceLoop; twilightSource.Play(); }
        if (boostLoop != null) { boostSource.clip = boostLoop; boostSource.Play(); }
        if (shipRumbleLoop != null) { shipRumbleSource.clip = shipRumbleLoop; shipRumbleSource.Play(); }
    }

    private static bool IsSwimming(GameState s) =>
        s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;

    private void HandleStateChanged(GameState previous, GameState next)
    {
        if (next == GameState.Title)
        {
            ResetStealthAudio();
            quotaMetThisDay = false;
            lastDaysSurvived = 0;
            return;
        }

        if (next == GameState.Intro)
        {
            ResetStealthAudio();
            quotaMetThisDay = false;
            lastDaysSurvived = 0;
            return;
        }

        if (next == GameState.Surface)
        {
            ResetStealthAudio();
            bgmDuckUntil = Time.unscaledTime + 2.8f;
            PlaySfx(gameOverClip, 0.72f);
            return;
        }

        if (next == GameState.Rise && previous == GameState.Day)
        {
            PlaySfx(duskRiseClip, 0.62f);
        }
        else if (next == GameState.Return && (previous == GameState.Eat || previous == GameState.Rise))
        {
            PlaySfx(dawnReturnClip, 0.68f);
        }
    }

    private void ResetStealthAudio()
    {
        wasHunting = false;
        wasSearching = false;
        wasOutOfBreath = false;
        inLowHealth = false;
        currentDepthZone = -1;
        pendingQuotaChimeAt = -1f;
    }

    private void HandleFishEaten(string species, int points)
    {
        // Play crisp bite chomp.
        PlaySfx(biteClip, 0.72f, Random.Range(0.92f, 1.09f));

        int eaten = eater != null ? eater.EatenCount : points;
        if (gm != null && !quotaMetThisDay && gm.PreyNeeded > 0 && eaten >= gm.PreyNeeded)
        {
            quotaMetThisDay = true;
            pendingQuotaChimeAt = Time.unscaledTime + 0.22f;
        }
    }

    private void HandleDigested(float grams, bool inDeep)
    {
        if (!inDeep) return;
        float now = Time.unscaledTime;
        if (now - lastPelletTime < 1.25f) return;
        lastPelletTime = now;
        PlaySfx(carbonPelletClip, 0.42f, Random.Range(0.95f, 1.06f));
    }

    private void Update()
    {
        if (gm == null) return;
        if (dangers == null) dangers = FindAnyObjectByType<DangerSpawner>();

        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;
        GameState state = gm.CurrentState;
        bool swimming = IsSwimming(state);

        // Delayed quota-met fanfare so it follows cleanly right after the bite crunch.
        if (pendingQuotaChimeAt > 0f && now >= pendingQuotaChimeAt)
        {
            pendingQuotaChimeAt = -1f;
            if (swimming) PlaySfx(quotaMetClip, 0.75f);
        }

        // Day survived celebration (at 18:00 cycle rollover).
        if (swimming && gm.DaysSurvived > lastDaysSurvived)
        {
            lastDaysSurvived = gm.DaysSurvived;
            quotaMetThisDay = false;
            PlaySfx(daySurvivedClip, 0.78f);
        }

        // ---- 1. Depth-layered underwater ambience ----
        float deepTarget;
        float twilightTarget;
        if (state == GameState.Intro)
        {
            // Duck smoothly while ShotCutscene plays migration.wav so they never clash.
            deepTarget = 0.08f;
            twilightTarget = 0f;
        }
        else if (!swimming)
        {
            // Main Menu / Game Over: calm abyssal presence.
            deepTarget = 0.46f;
            twilightTarget = 0.08f;
        }
        else
        {
            float y = shark != null ? shark.transform.position.y : OceanZones.MidnightTopY;
            float twilightBlend = Mathf.InverseLerp(OceanZones.MidnightTopY - 8f, OceanZones.TwilightTopY - 12f, y);
            deepTarget = Mathf.Lerp(0.58f, 0.18f, twilightBlend);
            twilightTarget = Mathf.Lerp(0.05f, 0.46f, twilightBlend);
        }

        float ambScale = masterVolume * ambienceVolume;
        deepSource.volume = Mathf.MoveTowards(deepSource.volume, deepTarget * ambScale, dt * 0.65f);
        twilightSource.volume = Mathf.MoveTowards(twilightSource.volume, twilightTarget * ambScale, dt * 0.65f);

        // ---- 2. Dynamic boost hydro-rush & overhead shipping noise rumble ----
        float boostFrac = swimming && shark != null ? shark.BoostFraction : 0f;
        float boostTargetVol = boostFrac > 0.02f ? Mathf.Lerp(0.06f, 0.48f, boostFrac) * masterVolume * sfxVolume : 0f;
        boostSource.volume = Mathf.MoveTowards(boostSource.volume, boostTargetVol, dt * 2.4f);
        boostSource.pitch = Mathf.Lerp(0.88f, 1.18f, boostFrac);

        if (atmosphere == null) atmosphere = FindAnyObjectByType<OceanAtmosphereEvents>();
        float shipFrac = swimming && atmosphere != null ? atmosphere.ShipRumble01 : 0f;
        float shipTargetVol = shipFrac > 0.02f ? Mathf.Lerp(0.03f, 0.44f, shipFrac) * masterVolume * sfxVolume : 0f;
        shipRumbleSource.volume = Mathf.MoveTowards(shipRumbleSource.volume, shipTargetVol, dt * 1.4f);
        shipRumbleSource.pitch = Mathf.Lerp(0.86f, 1.04f, shipFrac);

        // ---- 2b. Dynamic music ducking (lets chases, Game Over, and High Score fanfares shine cleanly) ----
        bool huntingNow = swimming && dangers != null && dangers.PredatorHunting;
        bool searchingNow = swimming && !huntingNow && dangers != null && dangers.PredatorSearching;
        if (sceneBgmSource != null)
        {
            float duckMult = now < bgmDuckUntil ? 0.28f
                           : huntingNow ? 0.38f
                           : searchingNow ? 0.72f
                           : 1.0f;
            float duckSpeed = duckMult < 0.99f ? 1.8f : 0.65f;
            sceneBgmSource.volume = Mathf.MoveTowards(sceneBgmSource.volume, sceneBgmBaseVolume * duckMult, dt * duckSpeed * sceneBgmBaseVolume);
        }

        if (!swimming) return;

        // ---- 3. Stamina breath cues, low-health critical alert & depth-zone transitions ----
        if (shark != null)
        {
            bool outOfBreath = shark.IsOutOfBreath;
            if (outOfBreath && !wasOutOfBreath) PlaySfx(outOfBreathClip, 0.68f);
            else if (!outOfBreath && wasOutOfBreath) PlaySfx(breathReadyClip, 0.52f);
            wasOutOfBreath = outOfBreath;

            float hp01 = shark.Health01;
            if (!inLowHealth && hp01 > 0f && hp01 <= 0.22f)
            {
                inLowHealth = true;
                PlaySfx(lowHealthClip, 0.66f);
            }
            else if (inLowHealth && hp01 >= 0.30f)
            {
                inLowHealth = false;
            }

            UpdateDepthZoneCue(shark.transform.position.y, now);
        }

        // ---- 4. Predator stealth state audio (Spotted -> Racing Heartbeat -> Search Ping -> Clear) ----
        bool hunting = huntingNow;
        bool searching = searchingNow;

        if (hunting && !wasHunting)
        {
            if (now - lastSpottedTime >= 2.2f)
            {
                lastSpottedTime = now;
                PlaySfx(predatorSpottedClip, 0.78f);
            }
            nextHeartbeatTime = now + 0.35f;
        }
        else if (searching && !wasSearching)
        {
            PlaySfx(searchPingClip, 0.50f, 1.0f);
            nextSearchPingTime = now + 2.4f;
        }
        else if (!hunting && !searching && (wasHunting || wasSearching))
        {
            PlaySfx(stealthClearClip, 0.48f);
        }

        if (hunting)
        {
            float threat = dangers != null ? dangers.PredatorThreat : 0.55f;
            float bpm = Mathf.Lerp(74f, 152f, threat);
            if (now >= nextHeartbeatTime)
            {
                float vol = Mathf.Lerp(0.45f, 0.88f, threat);
                PlaySfx(heartbeatBeatClip, vol, Random.Range(0.98f, 1.02f));
                nextHeartbeatTime = now + 60f / bpm;
            }
        }
        else if (searching && now >= nextSearchPingTime)
        {
            float sThreat = dangers != null ? dangers.SearchThreat : 0.4f;
            PlaySfx(searchPingClip, Mathf.Lerp(0.32f, 0.56f, sThreat), Random.Range(0.96f, 1.04f));
            nextSearchPingTime = now + 2.5f;
        }

        wasHunting = hunting;
        wasSearching = searching;

        // ---- 5. Sunlit / daylight exposure caution ----
        if (!hunting && shark != null && (shark.AtLightLimit || shark.IsExposed))
        {
            if (now >= nextLightWarnTime)
            {
                PlaySfx(lightWarningClip, 0.42f);
                nextLightWarnTime = now + 3.4f;
            }
        }
    }

    // ---- Public triggers called by UI, Cutscene, NameEntry & SharkRise ----

    public void PlayHit(string source)
    {
        string s = string.IsNullOrEmpty(source) ? "" : source.ToLowerInvariant();
        if (s.Contains("mine"))
        {
            bgmDuckUntil = Time.unscaledTime + 1.8f;
            PlaySfx(mineBoomClip, 0.96f, Random.Range(0.95f, 1.04f));
        }
        else if (s.Contains("net"))
            PlaySfx(netTangleClip, 0.80f, Random.Range(0.92f, 1.08f));
        else if (s.Contains("plastic"))
            PlaySfx(plasticSickClip, 0.78f, Random.Range(0.94f, 1.06f));
        else if (s.Contains("radiation"))
            PlaySfx(hitBrineClip, 0.78f, Random.Range(0.80f, 0.90f));
        else if (s.Contains("oil") || s.Contains("brine"))
            PlaySfx(hitBrineClip, 0.86f, Random.Range(0.94f, 1.06f));
        else if (s.Contains("jelly"))
            PlaySfx(hitJellyfishClip, 0.82f, Random.Range(0.95f, 1.08f));
        else
            PlaySfx(hitPredatorClip, 0.88f, Random.Range(0.92f, 1.05f));
    }

    public void PlayNetTangle()
    {
        float now = Time.unscaledTime;
        if (now - lastNetTangleTime < 1.15f) return;
        lastNetTangleTime = now;
        PlaySfx(netTangleClip, 0.62f, Random.Range(0.90f, 1.10f));
    }

    public void PlayGeigerTick(float intensity01)
    {
        float vol = Mathf.Lerp(0.18f, 0.56f, Mathf.Clamp01(intensity01));
        PlaySfx(geigerTickClip, vol, Random.Range(0.92f, 1.12f));
    }

    public void PlayUiHover()
    {
        float now = Time.unscaledTime;
        if (now - lastHoverTime < 0.045f) return;
        lastHoverTime = now;
        PlayUi(uiHoverClip, 0.45f, Random.Range(0.96f, 1.06f));
    }

    public void PlayUiConfirm() => PlayUi(uiConfirmClip, 0.68f);
    public void PlayUiStart() => PlayUi(uiStartClip, 0.82f);
    public void PlayUiBack() => PlayUi(uiBackClip, 0.60f);
    public void PlayUiError() => PlayUi(uiErrorClip, 0.72f);
    public void PlayCardWhoosh() => PlayUi(cardWhooshClip, 0.52f);
    private void UpdateDepthZoneCue(float y, float now)
    {
        float midnightTop = OceanZones.MidnightTopY;
        float feedingBottom = gm != null ? gm.MaxHeight - GameManager.FeedingZoneDepth : OceanZones.TwilightTopY - 22f;

        if (currentDepthZone < 0)
        {
            currentDepthZone = y <= midnightTop ? 0 : y >= feedingBottom ? 2 : 1;
            return;
        }

        // Hysteresis (+/- 2 m) + 5 s cooldown prevents chatter when cruising right along a zone line.
        int nextZone = currentDepthZone;
        if (currentDepthZone == 0 && y > midnightTop + 2f) nextZone = y >= feedingBottom ? 2 : 1;
        else if (currentDepthZone == 2 && y < feedingBottom - 2f) nextZone = y <= midnightTop ? 0 : 1;
        else if (currentDepthZone == 1)
        {
            if (y <= midnightTop - 2f) nextZone = 0;
            else if (y >= feedingBottom + 2f) nextZone = 2;
        }

        if (nextZone != currentDepthZone)
        {
            currentDepthZone = nextZone;
            if (now - lastDepthCueTime >= 5f)
            {
                if (nextZone == 0) { lastDepthCueTime = now; PlaySfx(enterDeepClip, 0.44f); }
                else if (nextZone == 2) { lastDepthCueTime = now; PlaySfx(enterFeedingClip, 0.44f); }
            }
        }
    }

    public void PlayHighScoreFanfare()
    {
        bgmDuckUntil = Time.unscaledTime + 2.6f;
        PlayUi(highScoreClip, 0.82f);
    }

    public void PlayStomachFull()
    {
        float now = Time.unscaledTime;
        if (now - lastStomachFullTime < 2.2f) return;
        lastStomachFullTime = now;
        PlaySfx(stomachFullClip, 0.52f);
    }

    public void PlayPreyStartle()
    {
        float now = Time.unscaledTime;
        if (now - lastPreyStartleTime < 0.38f) return;
        lastPreyStartleTime = now;
        PlaySfx(preyStartleClip, 0.34f, Random.Range(0.90f, 1.14f));
    }

    public void PlayGiantPass()
    {
        float now = Time.unscaledTime;
        if (now - lastGiantPassTime < 12f) return;
        lastGiantPassTime = now;
        PlaySfx(giantPassClip, 0.48f, Random.Range(0.96f, 1.04f));
    }

    public void PlayKeyTap() => PlayUi(keyTapClip, 0.55f, Random.Range(0.94f, 1.08f));
    public void PlayKeyDelete() => PlayUi(keyDelClip, 0.58f);
    public void PlayKeyDone() => PlayUi(keyDoneClip, 0.76f);

    private void PlaySfx(AudioClip clip, float volume, float pitch = 1f) =>
        PlayPooled(clip, volume * masterVolume * sfxVolume, pitch);

    private void PlayUi(AudioClip clip, float volume, float pitch = 1f) =>
        PlayPooled(clip, volume * masterVolume * uiVolume, pitch);

    private void PlayPooled(AudioClip clip, float volume, float pitch)
    {
        if (clip == null || volume <= 0.001f || sfxPool == null || sfxPool.Length == 0) return;
        AudioSource src = sfxPool[poolIndex];
        poolIndex = (poolIndex + 1) % sfxPool.Length;
        src.pitch = pitch;
        src.volume = Mathf.Clamp01(volume);
        src.PlayOneShot(clip, 1f);
    }
}
