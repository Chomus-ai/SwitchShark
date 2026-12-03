#if UNITY_INCLUDE_TESTS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using TMPro;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// Virtual Arduino/controller driver used exclusively by the AI Playtest Bot.
/// Feeds Steer (-1..1), Pitch (-1..1), ActionHeld (boost), and ActionPressedThisFrame
/// into the real PlayerInputProvider -> SharkRise / ControlModeMenu / GameManager pipeline.
/// Zero teleporting, zero health edits, zero physics cheats.
/// </summary>
public sealed class BotInputProvider : ControllerInputProvider
{
    public bool BotConnected = true;
    public float BotSteer;
    public float BotPitch;
    public bool BotHeld;
    public bool BotPressedThisFrame;
    public int CalibrationCount { get; private set; }

    public override bool Connected => BotConnected;
    public override bool ActionPressedThisFrame => BotPressedThisFrame;
    public override bool ActionHeld => BotHeld;
    public override bool RockedThisFrame => false;
    public override float Steer => Mathf.Clamp(BotSteer, -1f, 1f);
    public override float Pitch => Mathf.Clamp(BotPitch, -1f, 1f);
    public override float Stillness => 1f - Mathf.Clamp01(Mathf.Max(Mathf.Abs(BotSteer), Mathf.Abs(BotPitch)));
    public override void ResetRock() { }
    public override void CalibrateTilt() => CalibrationCount++;

    public void ClearPulse()
    {
        BotPressedThisFrame = false;
    }

    public void ResetInputs()
    {
        BotSteer = 0f;
        BotPitch = 0f;
        BotHeld = false;
        BotPressedThisFrame = false;
    }
}

/// <summary>
/// Live on-screen FPS, frame time, and AI brain status overlay (attached only to the test bot GameObject).
/// </summary>
public sealed class BotStatsOverlay : MonoBehaviour
{
    public string StatusText = "Starting...";
    public float SmoothedMs = 16.6f;
    public int ActivePrey;
    public int Day = 1;
    public int PreyEaten;
    public int PreyNeeded = 3;
    public float CarbonGrams;

    private GUIStyle boxStyle;
    private GUIStyle textStyle;

    private void Update()
    {
        float ms = Time.unscaledDeltaTime * 1000f;
        if (ms > 0f && ms < 2000f)
            SmoothedMs = Mathf.Lerp(SmoothedMs, ms, 0.12f);
    }

    private void OnGUI()
    {
        if (boxStyle == null)
        {
            boxStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                padding = new RectOffset(10, 10, 6, 6)
            };
            textStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                richText = true
            };
            textStyle.normal.textColor = new Color(0.85f, 0.98f, 1f, 1f);
        }

        float fps = SmoothedMs > 0.01f ? 1000f / SmoothedMs : 0f;
        string fpsColor = fps >= 50f ? "#6BFF95" : fps >= 25f ? "#FFD166" : "#FF6B6B";
        Rect rect = new Rect(14f, Screen.height - 118f, 430f, 104f);
        GUI.color = new Color(0.02f, 0.08f, 0.14f, 0.84f);
        GUI.Box(rect, GUIContent.none, boxStyle);
        GUI.color = Color.white;

        string text =
            $"<color={fpsColor}>FPS: {fps:F1} ({SmoothedMs:F1} ms)</color>  |  Active Prey: {ActivePrey}\n" +
            $"AIBOT  ·  Day {Day}  ·  Food {PreyEaten}/{PreyNeeded}  ·  Carbon {CarbonGrams:F1}g\n" +
            $"AI Goal: {StatusText}";
        GUI.Label(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, rect.height - 12f), text, textStyle);
    }
}

/// <summary>
/// Automated AI Gameplay Testing &amp; Balancing Suite for SwitchShark (reSURFACE).
/// Plays Assets/Scenes/SwitchShark.unity like real human players across multiple personas
/// using only the real controller input axes and player-visible sonar/HUD information.
/// </summary>
public class AutoPlaytestSuite
{
    private const string ScenePath = "Assets/Scenes/SwitchShark.unity";
    private const string OutputDir = "Builds/AutoPlaytest";
    private const string HighScoreKey = "SwitchShark.HighScores";
    private const string BestCarbonKey = "SwitchShark.BestCarbonGrams";
    private const string BestDaysKey = "SwitchShark.BestDays";

    private string savedHighScores;
    private bool hadHighScores;
    private float savedBestCarbon;
    private int savedBestDays;
    private float savedTimeScale;
    private int savedVSync;
    private int savedTargetFps;
    private bool preserveHighScoreAfterTest;

    private enum BotPersona
    {
        CasualMuseumVisitor,
        SkilledDvmHunter,
        EdgeCaseStressTester
    }

    private sealed class DayTelemetry
    {
        public int Day;
        public int PreyNeeded;
        public int PreyEaten;
        public int PlasticSwallowed;
        public int DaylightCatches;
        public float CarbonStoredDeep;
        public float CarbonWastedShallow;
        public float TimeToFirstCatch = -1f;
        public float TimeToQuota = -1f;
        public float MinHealth = 100f;
        public int HitsTaken;
        public int OutOfBreathCount;
        public float PredatorChaseSeconds;
        public float DaylightExposureSeconds;
        public bool ReachedFeedingZone;
        public bool Survived;
        public string MoonPhase = "";
        public float PreyAbundance = 1f;
        public int ActivePreySample;
    }

    private sealed class AnomalyRecord
    {
        public string Category;
        public string Severity;
        public float GameTime;
        public int Day;
        public GameState State;
        public Vector3 Position;
        public string Details;
    }

    private sealed class RunReport
    {
        public string RunName;
        public BotPersona Persona;
        public int Seed;
        public float TimeScale;
        public float RealSeconds;
        public float GameSeconds;
        public string FinalOutcome;
        public int DaysSurvived;
        public int MaxDayReached;
        public int TotalPreyEaten;
        public int TotalPlasticSwallowed;
        public int TotalDaylightCatches;
        public float TotalCarbonStoredDeep;
        public float TotalCarbonWastedShallow;
        public int TotalHitsTaken;
        public int TotalOutOfBreath;
        public float MinHealth = 100f;
        public float TotalPredatorChaseSec;
        public float TotalDaylightExposureSec;
        public float TotalNetEntangleSec;
        public float TotalOilPlumeSec;
        public float TotalRadiationSec;
        public float TotalBrineSec;
        public float TimeToFirstCatch = -1f;
        public int TotalFrames;
        public float AvgFrameMs;
        public float P95FrameMs;
        public float MaxFrameMs;
        public readonly Dictionary<string, int> HitsBySource = new Dictionary<string, int>();
        public readonly Dictionary<string, int> SpeciesEaten = new Dictionary<string, int>();
        public readonly List<DayTelemetry> Days = new List<DayTelemetry>();
        public readonly List<AnomalyRecord> Anomalies = new List<AnomalyRecord>();
        public readonly List<string> Screenshots = new List<string>();
        public readonly List<string> StateTransitions = new List<string>();
        public readonly List<string> BannersObserved = new List<string>();
        public string ExtraNotes = "";
    }

    private sealed class SceneRig
    {
        public GameManager Gm;
        public PlayerInputProvider Input;
        public ControlModeMenu Menu;
        public LoopHud Hud;
        public TMP_Text BannerTitle;
        public TMP_Text BannerObjective;
        public TMP_Text DangerText;
        public CanvasGroup DangerGroup;
        public SharkRise Shark;
        public SharkEater Eater;
        public DangerSpawner Dangers;
        public FishSpawner Fish;
        public OceanPollutionHazards Pollution;
        public DeepSeaHazards DeepHazards;
        public NameEntry NameEntry;
        public BotInputProvider BotInput;
        public BotStatsOverlay Overlay;
        public Rect HabitatBounds;
        public GameObject BotHost;
    }

    [UnitySetUp]
    public IEnumerator SetUpPlaytest()
    {
        Directory.CreateDirectory(OutputDir);

        savedTimeScale = Time.timeScale;
        savedVSync = QualitySettings.vSyncCount;
        savedTargetFps = Application.targetFrameRate;

        hadHighScores = PlayerPrefs.HasKey(HighScoreKey);
        savedHighScores = PlayerPrefs.GetString(HighScoreKey, "");
        savedBestCarbon = PlayerPrefs.GetFloat(BestCarbonKey, 0f);
        savedBestDays = PlayerPrefs.GetInt(BestDaysKey, 0);
        preserveHighScoreAfterTest = false;

        yield return null;
    }

    [UnityTearDown]
    public IEnumerator TearDownPlaytest()
    {
        Time.timeScale = savedTimeScale > 0f ? savedTimeScale : 1f;
        QualitySettings.vSyncCount = savedVSync;
        Application.targetFrameRate = savedTargetFps;

        if (!preserveHighScoreAfterTest)
        {
            if (hadHighScores) PlayerPrefs.SetString(HighScoreKey, savedHighScores);
            else PlayerPrefs.DeleteKey(HighScoreKey);
            PlayerPrefs.SetFloat(BestCarbonKey, savedBestCarbon);
            PlayerPrefs.SetInt(BestDaysKey, savedBestDays);
            PlayerPrefs.Save();
        }

        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    // =========================================================================
    // TEST 0: Live Normal-Speed (1.0x) Player Until Natural Game Over + HighScore "AIBOT"
    // =========================================================================
    [UnityTest]
    [Timeout(900000)] // 15 minutes — lets AIBOT play naturally all the way to Game Over!
    public IEnumerator T00_LiveNormalPlayer_UntilGameOver()
    {
        preserveHighScoreAfterTest = true;
        AppendStatus("TEST_STARTED T00_LiveNormalPlayer_UntilGameOver");
        yield return new EnterPlayMode(false);
        var reports = new List<RunReport>();

        RunReport report = null;
        yield return RunPersonaSession(
            "AIBOT_LiveNormalPlayer",
            BotPersona.SkilledDvmHunter,
            seed: 777,
            maxDaysToPlay: 20,          // no short day cap — plays until genuine Game Over!
            maxRealSeconds: 780f,       // 13-minute safety cap (well under 15-min NUnit timeout)
            timeScale: 1.0f,            // 1.0x normal human speed!
            captureScreenshots: true,
            enterHighScoreName: "AIBOT",
            onComplete: r => report = r);
        reports.Add(report);

        WriteSummaryFile("00_live_normal_player", reports);
        CompileMasterMarkdownReport();
        AppendStatus($"TEST_FINISHED T00_LiveNormalPlayer_UntilGameOver outcome={report?.FinalOutcome} prey={report?.TotalPreyEaten} days={report?.DaysSurvived} carbon={report?.TotalCarbonStoredDeep:F1}g");
        AppendStatus("RUN_FINISHED");
        AssertNoFatalExceptions(reports);
    }

    // =========================================================================
    // TEST 1: Skilled Banner-Reading DVM Hunter (real-time 1.0x watchable, Day 1 -> Day 2)
    // =========================================================================
    [UnityTest]
    public IEnumerator T01_CasualMuseumVisitor_Playtest()
    {
        AppendStatus("TEST_STARTED T01_CasualMuseumVisitor_Playtest");
        yield return new EnterPlayMode(false);
        var reports = new List<RunReport>();

        RunReport report = null;
        yield return RunPersonaSession(
            "CasualVisitor_BannerAware",
            BotPersona.CasualMuseumVisitor,
            seed: 101,
            maxDaysToPlay: 2,
            maxRealSeconds: 165f,
            timeScale: 1.0f,
            captureScreenshots: true,
            onComplete: r => report = r);
        reports.Add(report);

        WriteSummaryFile("01_casual_visitor", reports);
        CompileMasterMarkdownReport();
        AppendStatus($"TEST_FINISHED T01_CasualMuseumVisitor_Playtest outcome={report?.FinalOutcome} prey={report?.TotalPreyEaten} days={report?.DaysSurvived}");
        AssertNoFatalExceptions(reports);
    }

    // =========================================================================
    // TEST 2: Skilled Banner-Reading DVM Hunter (multi-day progression at 1.0x -> 1.5x)
    // =========================================================================
    [UnityTest]
    public IEnumerator T02_SkilledDvmHunter_MultiDayBalance()
    {
        AppendStatus("TEST_STARTED T02_SkilledDvmHunter_MultiDayBalance");
        yield return new EnterPlayMode(false);
        var reports = new List<RunReport>();

        RunReport report = null;
        yield return RunPersonaSession(
            "SkilledDvmHunter_BannerAware",
            BotPersona.SkilledDvmHunter,
            seed: 404,
            maxDaysToPlay: 3,
            maxRealSeconds: 260f,
            timeScale: 1.25f,
            captureScreenshots: true,
            onComplete: r => report = r);
        reports.Add(report);

        WriteSummaryFile("02_skilled_hunter", reports);
        CompileMasterMarkdownReport();
        AppendStatus($"TEST_FINISHED T02_SkilledDvmHunter_MultiDayBalance outcome={report?.FinalOutcome} prey={report?.TotalPreyEaten} days={report?.DaysSurvived}");
        AssertNoFatalExceptions(reports);
    }

    // =========================================================================
    // TEST 3: Edge-Case Stress, Active Hazard Audit & GameOver->Restart Integrity
    // =========================================================================
    [UnityTest]
    public IEnumerator T03_EdgeCaseStress_HazardsAndRestart()
    {
        AppendStatus("TEST_STARTED T03_EdgeCaseStress_HazardsAndRestart");
        yield return new EnterPlayMode(false);
        var reports = new List<RunReport>();

        RunReport report = null;
        yield return RunStressAndRestartSession(
            "EdgeCaseStress_HazardsAndRestart",
            seed: 909,
            timeScale: 3.5f,
            onComplete: r => report = r);
        reports.Add(report);

        WriteSummaryFile("03_stress_and_restart", reports);
        CompileMasterMarkdownReport();
        AppendStatus($"TEST_FINISHED T03_EdgeCaseStress_HazardsAndRestart outcome={report?.FinalOutcome}");
        AppendStatus("RUN_FINISHED");
        AssertNoFatalExceptions(reports);
    }

    // =========================================================================
    // TEST 4: Fast 45s Live 1.0x FPS & Zero-Stuck Verification Benchmark
    // =========================================================================
    [UnityTest]
    public IEnumerator T04_Stage2_FpsAndStuckBenchmark()
    {
        preserveHighScoreAfterTest = true;
        AppendStatus("TEST_STARTED T04_Stage2_FpsAndStuckBenchmark");
        yield return new EnterPlayMode(false);
        var reports = new List<RunReport>();

        RunReport report = null;
        yield return RunPersonaSession(
            "Stage2_120FpsBenchmark",
            BotPersona.SkilledDvmHunter,
            seed: 555,
            maxDaysToPlay: 2,
            maxRealSeconds: 50f,
            timeScale: 1.0f,
            captureScreenshots: true,
            onComplete: r => report = r);
        reports.Add(report);

        WriteSummaryFile("04_stage2_fps_benchmark", reports);
        AppendStatus($"TEST_FINISHED T04_Stage2_FpsAndStuckBenchmark fps={(report != null && report.AvgFrameMs > 0f ? 1000f / report.AvgFrameMs : 0f):F1} avgMs={report?.AvgFrameMs:F2} p95Ms={report?.P95FrameMs:F2} maxMs={report?.MaxFrameMs:F2} prey={report?.TotalPreyEaten} anomalies={report?.Anomalies.Count}");
        AppendStatus("RUN_FINISHED");
        AssertNoFatalExceptions(reports);
    }

    // =========================================================================
    // Core Session Runner (Casual & Skilled Personas)
    // =========================================================================
    private IEnumerator RunPersonaSession(
        string runName,
        BotPersona persona,
        int seed,
        int maxDaysToPlay,
        float maxRealSeconds,
        float timeScale,
        bool captureScreenshots,
        Action<RunReport> onComplete,
        string enterHighScoreName = null)
    {
        var report = new RunReport
        {
            RunName = runName,
            Persona = persona,
            Seed = seed,
            TimeScale = timeScale,
            FinalOutcome = "InProgress"
        };

        var rng = new System.Random(seed);
        var frameTimesMs = new List<float>(4096);
        var consoleErrors = new HashSet<string>();

        SceneManager.LoadScene(ScenePath);
        yield return null;
        yield return null;

        SceneRig rig = BindSceneRig();
        Assert.That(rig.Gm, Is.Not.Null, "GameManager missing in SwitchShark scene");
        Assert.That(rig.Shark, Is.Not.Null, "SharkRise missing in SwitchShark scene");
        Assert.That(rig.Eater, Is.Not.Null, "SharkEater missing in SwitchShark scene");

        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 120;

        // Capture Title Menu screenshot on first run or Task 1 visual benchmark
        if (captureScreenshots && (persona == BotPersona.CasualMuseumVisitor || runName.Contains("Benchmark")))
            yield return CaptureShot(report, runName.Contains("Benchmark") ? "01_Task1_TitleAfter.png" : "01_TitleMenu.png");

        // Hook telemetry listeners
        var currentDayData = new DayTelemetry { Day = 1, PreyNeeded = rig.Gm.PreyNeeded };
        report.Days.Add(currentDayData);
        float dayStartGameTime = 0f;
        float totalGameTime = 0f;

        Application.LogCallback logHandler = (condition, stackTrace, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                string key = $"{type}:{condition}";
                if (consoleErrors.Add(key))
                {
                    report.Anomalies.Add(new AnomalyRecord
                    {
                        Category = $"Console{type}",
                        Severity = "Critical",
                        GameTime = totalGameTime,
                        Day = rig.Gm != null ? rig.Gm.CurrentDay : 0,
                        State = rig.Gm != null ? rig.Gm.CurrentState : GameState.Title,
                        Position = rig.Shark != null ? rig.Shark.transform.position : Vector3.zero,
                        Details = $"{condition} | {FirstLine(stackTrace)}"
                    });
                }
            }
        };
        Application.logMessageReceived += logHandler;

        Action<string, float> onHurt = (what, dmg) =>
        {
            string src = string.IsNullOrEmpty(what) ? "unknown" : what;
            report.TotalHitsTaken++;
            currentDayData.HitsTaken++;
            report.HitsBySource[src] = (report.HitsBySource.TryGetValue(src, out int c) ? c : 0) + 1;
        };
        Action onOutOfBreath = () =>
        {
            report.TotalOutOfBreath++;
            currentDayData.OutOfBreathCount++;
        };
        Action<string, int> onFishEaten = (species, pts) =>
        {
            report.TotalPreyEaten++;
            currentDayData.PreyEaten++;
            string sp = string.IsNullOrEmpty(species) ? "Unknown" : species;
            report.SpeciesEaten[sp] = (report.SpeciesEaten.TryGetValue(sp, out int c) ? c : 0) + 1;
            if (report.TimeToFirstCatch < 0f) report.TimeToFirstCatch = totalGameTime;
            if (currentDayData.TimeToFirstCatch < 0f) currentDayData.TimeToFirstCatch = totalGameTime - dayStartGameTime;
            if (currentDayData.TimeToQuota < 0f && rig.Gm.AteEnough)
                currentDayData.TimeToQuota = totalGameTime - dayStartGameTime;
        };
        Action<float, bool> onDigested = (grams, inDeep) =>
        {
            if (inDeep)
            {
                report.TotalCarbonStoredDeep += grams;
                currentDayData.CarbonStoredDeep += grams;
            }
            else
            {
                report.TotalCarbonWastedShallow += grams;
                currentDayData.CarbonWastedShallow += grams;
            }
        };
        Action<GameState, GameState> onStateChanged = (prev, next) =>
        {
            report.StateTransitions.Add($"t={totalGameTime:F1}s D{rig.Gm.CurrentDay} {rig.Gm.ClockHours:F1}h: {prev}->{next}");
        };

        rig.Shark.Hurt += onHurt;
        rig.Shark.OutOfBreath += onOutOfBreath;
        rig.Eater.FishEaten += onFishEaten;
        rig.Eater.Digested += onDigested;
        rig.Gm.StateChanged += onStateChanged;

        try
        {
            // Start the game through the REAL Title Menu using a controller squeeze!
            yield return StartGameThroughMenu(rig);
            Assert.That(IsPlaying(rig.Gm), Is.True, $"Bot failed to start game from Title screen (state={rig.Gm.CurrentState})");

            // Now accelerate simulation for gameplay testing
            Time.timeScale = timeScale;

            float realStart = Time.realtimeSinceStartup;
            int lastDay = rig.Gm.CurrentDay;
            int lastPlasticCount = rig.Eater.TotalPlasticSwallowed;
            int lastDaylightCatches = rig.Eater.DaylightCatches;

            // Stuck detector state
            Vector3 stuckAnchor = rig.Shark.transform.position;
            float stuckTimer = 0f;
            float lastStuckReportTime = -99f;

            // Bounds violation debounce
            float lastBoundsReportTime = -99f;

            // Screenshot flags
            bool shotTwilight = false;
            bool shotChaseOrHazard = false;
            bool shotDeepDigest = false;
            bool shotGameOver = false;

            // Scratch lists for sonar perception
            var predContacts = new List<DangerSpawner.PredatorRadarContact>(32);
            var obstacles = new List<Vector3>(128);
            var pollutionHazards = new List<Vector3>(128);
            var deepHazards = new List<Vector3>(128);

            // Human-like noise / personality state + prey lock-on + live HUD banner log
            float wobblePhase = (float)(rng.NextDouble() * Math.PI * 2.0);
            float wanderAngle = (float)(rng.NextDouble() * 360.0);
            float nextWanderShift = 4f;
            bool panicBoostLatch = false;
            float panicBoostEnd = 0f;
            Edible lockedPrey = null;
            float lockExpireTime = 0f;
            string lastBannerTitle = "";

            while (true)
            {
                float realElapsed = Time.realtimeSinceStartup - realStart;
                if (realElapsed >= maxRealSeconds)
                {
                    report.FinalOutcome = $"CompletedTimeCap (Alive D{rig.Gm.CurrentDay})";
                    break;
                }

                float dt = Time.deltaTime;
                float realDtMs = Time.unscaledDeltaTime * 1000f;
                if (realDtMs > 0f && realDtMs < 2000f)
                    frameTimesMs.Add(realDtMs);

                report.TotalFrames++;
                totalGameTime += dt;
                rig.BotInput.ClearPulse();

                if (rig.Gm.CurrentState == GameState.Surface || rig.Gm.IsGameOver)
                {
                    report.FinalOutcome = rig.Gm.NightOutcome.ToString();
                    if (captureScreenshots && !shotGameOver)
                    {
                        shotGameOver = true;
                        Time.timeScale = 1f;
                        yield return null;
                        yield return CaptureShot(report, $"{runName}_GameOver.png");
                    }
                    if (!string.IsNullOrEmpty(enterHighScoreName))
                        yield return EnterBotHighScoreName(rig, enterHighScoreName, report);
                    break;
                }

                // Track day rollover
                int nowDay = rig.Gm.CurrentDay;
                if (nowDay != lastDay)
                {
                    currentDayData.Survived = true;
                    currentDayData.ActivePreySample = CountActiveEdiblePrey();
                    currentDayData.MoonPhase = rig.Gm.MoonPhase;
                    currentDayData.PreyAbundance = rig.Gm.PreyAbundance;

                    lastDay = nowDay;
                    dayStartGameTime = totalGameTime;

                    if (rig.Gm.DaysSurvived >= maxDaysToPlay)
                    {
                        report.FinalOutcome = $"SurvivedAll{maxDaysToPlay}Days";
                        break;
                    }

                    currentDayData = new DayTelemetry
                    {
                        Day = nowDay,
                        PreyNeeded = rig.Gm.PreyNeeded,
                        MoonPhase = rig.Gm.MoonPhase,
                        PreyAbundance = rig.Gm.PreyAbundance
                    };
                    report.Days.Add(currentDayData);
                }

                // Track per-frame stats
                if (rig.Shark.Health < report.MinHealth) report.MinHealth = rig.Shark.Health;
                if (rig.Shark.Health < currentDayData.MinHealth) currentDayData.MinHealth = rig.Shark.Health;
                if (rig.Gm.InFeedingZone) currentDayData.ReachedFeedingZone = true;

                int plasticNow = rig.Eater.TotalPlasticSwallowed;
                if (plasticNow > lastPlasticCount)
                {
                    int delta = plasticNow - lastPlasticCount;
                    currentDayData.PlasticSwallowed += delta;
                    lastPlasticCount = plasticNow;
                }

                int dlNow = rig.Eater.DaylightCatches;
                if (dlNow > lastDaylightCatches)
                {
                    int delta = dlNow - lastDaylightCatches;
                    currentDayData.DaylightCatches += delta;
                    lastDaylightCatches = dlNow;
                }

                if (rig.Dangers != null && (rig.Dangers.PredatorHunting || rig.Dangers.HunterHunting))
                {
                    report.TotalPredatorChaseSec += dt;
                    currentDayData.PredatorChaseSeconds += dt;
                }
                if (rig.Shark.IsExposed)
                {
                    report.TotalDaylightExposureSec += dt;
                    currentDayData.DaylightExposureSeconds += dt;
                }
                if (rig.Pollution != null)
                {
                    if (rig.Pollution.IsEntangledInNet) report.TotalNetEntangleSec += dt;
                    if (rig.Pollution.InOilPlume) report.TotalOilPlumeSec += dt;
                    if (rig.Pollution.RadiationIntensity > 0.05f) report.TotalRadiationSec += dt;
                }
                if (rig.DeepHazards != null && rig.DeepHazards.InBrineCurrent)
                    report.TotalBrineSec += dt;

                // Integrity & physics checks
                CheckIntegrity(rig, report, totalGameTime, ref lastBoundsReportTime);

                // Stuck detection
                if (IsPlaying(rig.Gm) && !rig.Shark.IsStunned && rig.Shark.CurrentSpeed > 1.0f)
                {
                    stuckTimer += dt;
                    if (stuckTimer >= 3.0f)
                    {
                        float moved = Vector3.Distance(rig.Shark.transform.position, stuckAnchor);
                        if (moved < 0.75f && totalGameTime - lastStuckReportTime > 8f)
                        {
                            lastStuckReportTime = totalGameTime;
                            report.Anomalies.Add(new AnomalyRecord
                            {
                                Category = "PossibleStuck",
                                Severity = "Medium",
                                GameTime = totalGameTime,
                                Day = rig.Gm.CurrentDay,
                                State = rig.Gm.CurrentState,
                                Position = rig.Shark.transform.position,
                                Details = $"Moved only {moved:F2}u in 3.0s (speed={rig.Shark.CurrentSpeed:F2}, entangled={rig.Pollution?.IsEntangledInNet}, atLightLimit={rig.Shark.AtLightLimit}, atDayWall={rig.Shark.AtDayWall})"
                            });
                        }
                        stuckAnchor = rig.Shark.transform.position;
                        stuckTimer = 0f;
                    }
                }
                else
                {
                    stuckAnchor = rig.Shark.transform.position;
                    stuckTimer = 0f;
                }

                // =============================================================
                // AI PLAYER BRAIN: Compute Steer / Pitch / Boost from player cues
                // =============================================================
                predContacts.Clear();
                obstacles.Clear();
                pollutionHazards.Clear();
                deepHazards.Clear();

                if (rig.Dangers != null)
                {
                    rig.Dangers.GetPredatorContacts(predContacts);
                    rig.Dangers.GetObstaclePositions(obstacles);
                }
                if (rig.Pollution != null) rig.Pollution.GetHazardPositions(pollutionHazards);
                if (rig.DeepHazards != null) rig.DeepHazards.GetHazardPositions(deepHazards);

                if (totalGameTime >= nextWanderShift)
                {
                    wanderAngle += (float)(rng.NextDouble() * 140.0 - 70.0);
                    nextWanderShift = totalGameTime + (float)(3.5 + rng.NextDouble() * 4.0);
                }

                // Read live HUD Banner instructions just like a human player reading the screen!
                string bannerTitle = rig.BannerTitle != null ? (rig.BannerTitle.text ?? "") : "";
                string bannerObjective = rig.BannerObjective != null ? (rig.BannerObjective.text ?? "") : "";
                string dangerMsg = (rig.DangerGroup != null && rig.DangerGroup.alpha > 0.25f && rig.DangerText != null)
                    ? (rig.DangerText.text ?? "")
                    : "";
                if (!string.IsNullOrEmpty(bannerTitle) && bannerTitle != lastBannerTitle)
                {
                    lastBannerTitle = bannerTitle;
                    report.BannersObserved.Add($"t={totalGameTime:F1}s D{rig.Gm.CurrentDay}: [{bannerTitle}] -> {bannerObjective}");
                }

                DriveBotPersona(
                    rig, persona, bannerTitle, bannerObjective, dangerMsg,
                    predContacts, obstacles, pollutionHazards, deepHazards,
                    totalGameTime, wobblePhase, wanderAngle, rng,
                    ref panicBoostLatch, ref panicBoostEnd, ref lockedPrey, ref lockExpireTime);

                if (rig.Overlay != null)
                {
                    rig.Overlay.Day = rig.Gm.CurrentDay;
                    rig.Overlay.PreyEaten = rig.Eater.EatenCount;
                    rig.Overlay.PreyNeeded = rig.Gm.PreyNeeded;
                    rig.Overlay.CarbonGrams = rig.Gm.TotalCarbonGrams;
                    if (report.TotalFrames % 15 == 0)
                        rig.Overlay.ActivePrey = CountActiveEdiblePrey();
                    string tgt = lockedPrey != null ? $"Lock: {lockedPrey.SpeciesName} ({Vector3.Distance(rig.Shark.transform.position, lockedPrey.transform.position):F1}m)" : bannerTitle;
                    string bst = rig.Shark.IsBoosting ? " [BOOST]" : rig.Shark.IsOutOfBreath ? " [REST]" : "";
                    rig.Overlay.StatusText = $"{tgt}{bst}";
                }

                // Opportunistic gameplay screenshots (capture at normal visuals without breaking flow)
                if (captureScreenshots)
                {
                    if (!shotTwilight && rig.Gm.InFeedingZone && rig.Gm.IsFeedingTime && totalGameTime > 12f)
                    {
                        shotTwilight = true;
                        string name = persona == BotPersona.SkilledDvmHunter
                            ? "02_Skilled_TwilightHunt.png"
                            : "02_Casual_TwilightHunt.png";
                        yield return CaptureShot(report, name);
                    }
                    else if (!shotChaseOrHazard && rig.Dangers != null &&
                             (rig.Dangers.PredatorHunting || rig.Dangers.HunterHunting || rig.Dangers.PredatorThreat > 0.25f))
                    {
                        shotChaseOrHazard = true;
                        string name = persona == BotPersona.SkilledDvmHunter
                            ? "03_Skilled_PredatorChase.png"
                            : "03_Casual_PredatorChase.png";
                        yield return CaptureShot(report, name);
                    }
                    else if (!shotDeepDigest && rig.Gm.CurrentState == GameState.Day &&
                             rig.Shark.IsInDeep && rig.Eater.StomachContents > 0.5f)
                    {
                        shotDeepDigest = true;
                        string name = persona == BotPersona.SkilledDvmHunter
                            ? "04_Skilled_DeepDigestion.png"
                            : "04_Casual_DeepDigestion.png";
                        yield return CaptureShot(report, name);
                    }
                }

                yield return null;
            }

            currentDayData.ActivePreySample = CountActiveEdiblePrey();
            currentDayData.MoonPhase = rig.Gm.MoonPhase;
            currentDayData.PreyAbundance = rig.Gm.PreyAbundance;

            report.RealSeconds = Time.realtimeSinceStartup - realStart;
            report.GameSeconds = totalGameTime;
            report.DaysSurvived = rig.Gm.DaysSurvived;
            report.MaxDayReached = rig.Gm.CurrentDay;
            report.TotalPlasticSwallowed = rig.Eater.TotalPlasticSwallowed;
            report.TotalDaylightCatches = rig.Eater.DaylightCatches;
            ComputeFrameStats(frameTimesMs, report);
        }
        finally
        {
            Application.logMessageReceived -= logHandler;
            if (rig.Shark != null)
            {
                rig.Shark.Hurt -= onHurt;
                rig.Shark.OutOfBreath -= onOutOfBreath;
            }
            if (rig.Eater != null)
            {
                rig.Eater.FishEaten -= onFishEaten;
                rig.Eater.Digested -= onDigested;
            }
            if (rig.Gm != null)
                rig.Gm.StateChanged -= onStateChanged;

            Time.timeScale = 1f;
        }

        onComplete?.Invoke(report);
    }

    // =========================================================================
    // Stress, Hazard Collision & GameOver->Restart Session Runner
    // =========================================================================
    private IEnumerator RunStressAndRestartSession(
        string runName,
        int seed,
        float timeScale,
        Action<RunReport> onComplete)
    {
        var report = new RunReport
        {
            RunName = runName,
            Persona = BotPersona.EdgeCaseStressTester,
            Seed = seed,
            TimeScale = timeScale,
            FinalOutcome = "InProgress"
        };

        var frameTimesMs = new List<float>(4096);
        var consoleErrors = new HashSet<string>();
        float totalGameTime = 0f;

        SceneManager.LoadScene(ScenePath);
        yield return null;
        yield return null;

        SceneRig rig = BindSceneRig();
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 120;

        Application.LogCallback logHandler = (condition, stackTrace, type) =>
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                string key = $"{type}:{condition}";
                if (consoleErrors.Add(key))
                {
                    report.Anomalies.Add(new AnomalyRecord
                    {
                        Category = $"Console{type}",
                        Severity = "Critical",
                        GameTime = totalGameTime,
                        Day = rig.Gm != null ? rig.Gm.CurrentDay : 0,
                        State = rig.Gm != null ? rig.Gm.CurrentState : GameState.Title,
                        Position = rig.Shark != null ? rig.Shark.transform.position : Vector3.zero,
                        Details = $"{condition} | {FirstLine(stackTrace)}"
                    });
                }
            }
        };
        Application.logMessageReceived += logHandler;

        Action<string, float> onHurt = (what, dmg) =>
        {
            string src = string.IsNullOrEmpty(what) ? "unknown" : what;
            report.TotalHitsTaken++;
            report.HitsBySource[src] = (report.HitsBySource.TryGetValue(src, out int c) ? c : 0) + 1;
        };
        Action onOutOfBreath = () => report.TotalOutOfBreath++;
        Action<GameState, GameState> onStateChanged = (prev, next) =>
        {
            report.StateTransitions.Add($"t={totalGameTime:F1}s D{rig.Gm.CurrentDay} {rig.Gm.ClockHours:F1}h: {prev}->{next}");
        };

        rig.Shark.Hurt += onHurt;
        rig.Shark.OutOfBreath += onOutOfBreath;
        rig.Gm.StateChanged += onStateChanged;

        var notes = new StringBuilder();
        float realStart = Time.realtimeSinceStartup;
        float lastBoundsReportTime = -99f;

        try
        {
            yield return StartGameThroughMenu(rig);
            Time.timeScale = timeScale;

            // --- PHASE A: Wait for Nightfall (19:00) then climb straight into CeilingY (200m limit) ---
            float phaseEnd = totalGameTime + 28f;
            bool hitLightLimit = false;
            float maxObservedY = float.MinValue;
            while (totalGameTime < phaseEnd && IsPlaying(rig.Gm))
            {
                float dt = Time.deltaTime;
                totalGameTime += dt;
                frameTimesMs.Add(Time.unscaledDeltaTime * 1000f);
                report.TotalFrames++;
                rig.BotInput.ClearPulse();

                rig.BotInput.BotPitch = 1f;
                rig.BotInput.BotSteer = 0.15f;
                rig.BotInput.BotHeld = !rig.Shark.IsOutOfBreath && rig.Shark.Stamina01 > 0.25f;

                if (rig.Shark.transform.position.y > maxObservedY)
                    maxObservedY = rig.Shark.transform.position.y;
                if (rig.Shark.AtLightLimit) hitLightLimit = true;

                CheckIntegrity(rig, report, totalGameTime, ref lastBoundsReportTime);
                yield return null;
            }
            notes.AppendLine($"- **Phase A (Ceiling Stress):** MaxY=`{maxObservedY:F2}` vs CeilingY=`{rig.Gm.CeilingY:F2}`, AtLightLimitTriggered=`{hitLightLimit}`.");

            // --- PHASE B: Dive hard into Seabed & Swim into Boundary Corner ---
            phaseEnd = totalGameTime + 25f;
            Vector3 cornerTarget = new Vector3(rig.HabitatBounds.xMax + 30f, rig.Shark.SeabedY, rig.HabitatBounds.yMax + 30f);
            float minObservedY = float.MaxValue;
            float maxOutOfBoundsDist = 0f;
            while (totalGameTime < phaseEnd && IsPlaying(rig.Gm))
            {
                float dt = Time.deltaTime;
                totalGameTime += dt;
                frameTimesMs.Add(Time.unscaledDeltaTime * 1000f);
                report.TotalFrames++;
                rig.BotInput.ClearPulse();

                SteerTowardPoint(rig, cornerTarget, boost: true);

                Vector3 p = rig.Shark.transform.position;
                if (p.y < minObservedY) minObservedY = p.y;
                float oobX = Mathf.Max(rig.HabitatBounds.xMin - p.x, p.x - rig.HabitatBounds.xMax, 0f);
                float oobZ = Mathf.Max(rig.HabitatBounds.yMin - p.z, p.z - rig.HabitatBounds.yMax, 0f);
                maxOutOfBoundsDist = Mathf.Max(maxOutOfBoundsDist, Mathf.Max(oobX, oobZ));

                CheckIntegrity(rig, report, totalGameTime, ref lastBoundsReportTime);
                yield return null;
            }
            notes.AppendLine($"- **Phase B (Seabed & Boundary Corner Stress):** MinY=`{minObservedY:F2}` (SeabedY=`{rig.Shark.SeabedY:F2}`), MaxOutOfBoundsXZ=`{maxOutOfBoundsDist:F2}u`.");

            // --- PHASE C: Seek out active hazards & predators until death (testing hazard collisions + Game Over) ---
            phaseEnd = totalGameTime + 110f;
            var hazards = new List<Vector3>(256);
            var predContacts = new List<DangerSpawner.PredatorRadarContact>(32);
            bool tookHazardShot = false;

            while (totalGameTime < phaseEnd && IsPlaying(rig.Gm))
            {
                float dt = Time.deltaTime;
                totalGameTime += dt;
                frameTimesMs.Add(Time.unscaledDeltaTime * 1000f);
                report.TotalFrames++;
                rig.BotInput.ClearPulse();

                if (rig.Shark.Health < report.MinHealth) report.MinHealth = rig.Shark.Health;
                if (rig.Pollution != null)
                {
                    if (rig.Pollution.IsEntangledInNet) report.TotalNetEntangleSec += dt;
                    if (rig.Pollution.InOilPlume) report.TotalOilPlumeSec += dt;
                    if (rig.Pollution.RadiationIntensity > 0.05f) report.TotalRadiationSec += dt;
                }
                if (rig.DeepHazards != null && rig.DeepHazards.InBrineCurrent)
                    report.TotalBrineSec += dt;

                hazards.Clear();
                predContacts.Clear();
                if (rig.Dangers != null)
                {
                    rig.Dangers.GetPredatorContacts(predContacts);
                    rig.Dangers.GetObstaclePositions(hazards);
                }
                if (rig.Pollution != null) rig.Pollution.GetHazardPositions(hazards);
                if (rig.DeepHazards != null) rig.DeepHazards.GetHazardPositions(hazards);

                Vector3 pos = rig.Shark.transform.position;
                Vector3 target = pos + rig.Shark.transform.forward * 20f;
                float bestDistSq = float.MaxValue;

                // Prioritize nearest predator or hazard to deliberately stress-test hit/stun/damage
                for (int i = 0; i < predContacts.Count; i++)
                {
                    float d2 = (predContacts[i].position - pos).sqrMagnitude;
                    if (d2 < bestDistSq)
                    {
                        bestDistSq = d2;
                        target = predContacts[i].position;
                    }
                }
                for (int i = 0; i < hazards.Count; i++)
                {
                    float d2 = (hazards[i] - pos).sqrMagnitude;
                    if (d2 < bestDistSq * 0.85f)
                    {
                        bestDistSq = d2;
                        target = hazards[i];
                    }
                }

                SteerTowardPoint(rig, target, boost: rig.Shark.Stamina01 > 0.3f && !rig.Shark.IsOutOfBreath);
                CheckIntegrity(rig, report, totalGameTime, ref lastBoundsReportTime);

                if (!tookHazardShot && report.TotalHitsTaken >= 2)
                {
                    tookHazardShot = true;
                    yield return CaptureShot(report, "05_Stress_HazardEncounter.png");
                }

                yield return null;
            }

            notes.AppendLine($"- **Phase C (Active Hazard/Predator Stress):** ReachedState=`{rig.Gm.CurrentState}`, Outcome=`{rig.Gm.NightOutcome}`, Health=`{rig.Shark.Health:F1}`, Hits=`{report.TotalHitsTaken}`.");

            // --- PHASE D: GameOver -> NameEntry -> Title -> Clean Restart Check ---
            if (IsPlaying(rig.Gm))
            {
                // If shark survived all 110s of deliberate hazard seeking, note that as a balance finding too!
                notes.AppendLine("- **Phase C Finding:** Shark survived 110s of deliberately swimming into hazards/predators! Forcing Title reset to still verify clean restart.");
                rig.Gm.ResetToTitle();
                yield return null;
            }
            else if (rig.Gm.CurrentState == GameState.Surface)
            {
                // Wait briefly for NameEntry if it triggers, then test returning to Title
                Time.timeScale = 1f;
                float waitEnd = Time.realtimeSinceStartup + 3.0f;
                bool nameEntryOpened = false;
                while (Time.realtimeSinceStartup < waitEnd && rig.Gm.CurrentState == GameState.Surface)
                {
                    if (rig.NameEntry != null && rig.NameEntry.IsOpen)
                    {
                        nameEntryOpened = true;
                        break;
                    }
                    yield return null;
                }
                notes.AppendLine($"- **Phase D (GameOver & NameEntry):** NameEntryOpened=`{nameEntryOpened}`, HoldGameOver=`{rig.Gm.HoldGameOver}`.");
                rig.Gm.HoldGameOver = false;
                rig.Gm.SetGameOverTimeLeft(0.05f);
                Time.timeScale = 2f;
                float titleWait = Time.realtimeSinceStartup + 3.0f;
                while (Time.realtimeSinceStartup < titleWait && rig.Gm.CurrentState != GameState.Title)
                    yield return null;
            }

            bool returnedToTitle = rig.Gm.CurrentState == GameState.Title;
            bool modeReset = rig.Input.Mode == PlayerInputProvider.ControlMode.Unselected;
            notes.AppendLine($"- **Return to Title:** ReturnedToTitle=`{returnedToTitle}`, InputModeResetToUnselected=`{modeReset}`.");

            if (!returnedToTitle)
            {
                report.Anomalies.Add(new AnomalyRecord
                {
                    Category = "RestartFlowBug",
                    Severity = "High",
                    GameTime = totalGameTime,
                    Day = rig.Gm.CurrentDay,
                    State = rig.Gm.CurrentState,
                    Position = rig.Shark.transform.position,
                    Details = $"Failed to transition from Surface back to Title (stuck in {rig.Gm.CurrentState}, HoldGameOver={rig.Gm.HoldGameOver})."
                });
                rig.Gm.ResetToTitle();
                yield return null;
            }

            // Start a SECOND run through the real menu to verify clean state reset!
            Time.timeScale = 1f;
            yield return StartGameThroughMenu(rig);
            yield return null;

            bool restartClean =
                IsPlaying(rig.Gm) &&
                Mathf.Approximately(rig.Shark.Health, rig.Shark.MaxHealth) &&
                Mathf.Approximately(rig.Shark.Stamina, rig.Shark.MaxStamina) &&
                rig.Eater.EatenCount == 0 &&
                rig.Eater.StomachContents < 0.01f &&
                rig.Eater.PlasticUnits < 0.01f &&
                rig.Gm.DaysSurvived == 0 &&
                rig.Gm.TotalCarbonGrams < 0.01f &&
                !rig.Shark.IsStunned &&
                !rig.Shark.IsOutOfBreath;

            notes.AppendLine($"- **Second-Run Clean Reset Check:** Pass=`{restartClean}` (HP={rig.Shark.Health:F0}/{rig.Shark.MaxHealth:F0}, Stam={rig.Shark.Stamina:F0}/{rig.Shark.MaxStamina:F0}, Eaten={rig.Eater.EatenCount}, Stomach={rig.Eater.StomachContents:F2}, Plastic={rig.Eater.PlasticUnits:F2}, Days={rig.Gm.DaysSurvived}, Carbon={rig.Gm.TotalCarbonGrams:F1}, Stunned={rig.Shark.IsStunned}).");

            if (!restartClean)
            {
                report.Anomalies.Add(new AnomalyRecord
                {
                    Category = "DirtyRestartState",
                    Severity = "High",
                    GameTime = totalGameTime,
                    Day = rig.Gm.CurrentDay,
                    State = rig.Gm.CurrentState,
                    Position = rig.Shark.transform.position,
                    Details = $"State did not fully reset on second run: HP={rig.Shark.Health}, Stam={rig.Shark.Stamina}, Eaten={rig.Eater.EatenCount}, Stomach={rig.Eater.StomachContents}, Plastic={rig.Eater.PlasticUnits}, Days={rig.Gm.DaysSurvived}, Carbon={rig.Gm.TotalCarbonGrams}, Stunned={rig.Shark.IsStunned}"
                });
            }

            report.FinalOutcome = restartClean ? "StressPassed_CleanRestart" : "StressFoundRestartBug";
            report.RealSeconds = Time.realtimeSinceStartup - realStart;
            report.GameSeconds = totalGameTime;
            report.DaysSurvived = rig.Gm.DaysSurvived;
            report.MaxDayReached = rig.Gm.CurrentDay;
            report.TotalPlasticSwallowed = rig.Eater.TotalPlasticSwallowed;
            report.ExtraNotes = notes.ToString();
            ComputeFrameStats(frameTimesMs, report);
        }
        finally
        {
            Application.logMessageReceived -= logHandler;
            if (rig.Shark != null)
            {
                rig.Shark.Hurt -= onHurt;
                rig.Shark.OutOfBreath -= onOutOfBreath;
            }
            if (rig.Gm != null)
                rig.Gm.StateChanged -= onStateChanged;

            Time.timeScale = 1f;
        }

        onComplete?.Invoke(report);
    }

    // =========================================================================
    // Human-Like AI Steering & Tactical Decision Brain
    // =========================================================================
    private static void DriveBotPersona(
        SceneRig rig,
        BotPersona persona,
        string bannerTitle,
        string bannerObjective,
        string dangerMsg,
        List<DangerSpawner.PredatorRadarContact> predators,
        List<Vector3> jellies,
        List<Vector3> pollutionHazards,
        List<Vector3> deepHazards,
        float gameTime,
        float wobblePhase,
        float wanderAngle,
        System.Random rng,
        ref bool panicBoostLatch,
        ref float panicBoostEnd,
        ref Edible lockedPrey,
        ref float lockExpireTime)
    {
        bool isCasual = persona == BotPersona.CasualMuseumVisitor;
        Vector3 pos = rig.Shark.transform.position;
        Vector3 fwd = rig.Shark.transform.forward;
        string titleUp = (bannerTitle ?? "").ToUpperInvariant();
        string objUp = (bannerObjective ?? "").ToUpperInvariant();
        string dangerUp = (dangerMsg ?? "").ToUpperInvariant();

        // 1. Parse LIVE HUD BANNER instructions just like a human player reading the top of the screen!
        bool bannerGetReady = titleUp.Contains("GET READY") || titleUp.Contains("NIGHT FALLING");
        bool bannerClimb = titleUp.Contains("CLIMB") || objUp.Contains("SWIM UP");
        bool bannerFullDive = titleUp.Contains("STOMACH FULL") || titleUp.Contains("DIVE DEEP");
        bool bannerDawnReturn = titleUp.Contains("DAWN") || titleUp.Contains("DIVE TO THE DEEP") || titleUp.Contains("SAFE IN THE DEEP");
        bool bannerStillHungry = titleUp.Contains("STILL HUNGRY") || titleUp.Contains("CHECK DEEP OASES") || objUp.Contains("VENTS & WRECKS");
        bool bannerStayDeep = titleUp.Contains("STAY DEEP") || titleUp.Contains("STAY IN THE DEEP") || titleUp.Contains("SAFE IN THE DEEP");
        bool bannerFeed = (titleUp.Contains("HUNT GREEN PREY") || titleUp.Contains("QUOTA MET") || titleUp.Contains("FEEDING ZONE")) && !bannerFullDive && !bannerClimb;
        bool bannerDaylightDare = titleUp.Contains("DAYLIGHT DARE");

        // Danger banner actions (e.g. ghost net entanglement -> boost to break free!)
        bool entangled = (rig.Pollution != null && rig.Pollution.IsEntangledInNet) || dangerUp.Contains("NET") || dangerUp.Contains("TANGLE");

        // Decide high-level objective directly from the banner instructions
        bool wantClimbToTwilight = bannerClimb || (bannerFeed && !rig.Gm.InFeedingZone);
        bool wantHuntTwilight = bannerFeed || (bannerDaylightDare && !rig.Gm.AteEnough && !isCasual);
        bool wantForageDeepOases = bannerStillHungry || (bannerDawnReturn && !rig.Gm.AteEnough && rig.Shark.IsInDeep);
        bool wantDiveDeep = bannerFullDive || bannerStayDeep ||
                            (bannerDawnReturn && !wantForageDeepOases) ||
                            (bannerDaylightDare && (rig.Gm.AteEnough || isCasual));

        float sonarRange = isCasual ? 70f : 95f;
        float sonarRangeSq = sonarRange * sonarRange;

        // 2. Check Predator Threat (only evade when actively chased or very close to a predator)
        Vector3 evadeVec = Vector3.zero;
        bool activePredatorChase = false;
        float closestPredDist = float.MaxValue;

        for (int i = 0; i < predators.Count; i++)
        {
            var c = predators[i];
            Vector3 fromPred = pos - c.position;
            float distSq = fromPred.sqrMagnitude;
            if (distSq > 22f * 22f || distSq < 0.0001f) continue;

            float dist = Mathf.Sqrt(distSq);
            float dangerRadius = c.chasing ? 18f : (isCasual ? 5.0f : 7.5f);
            if (dist < dangerRadius)
            {
                if (c.chasing) activePredatorChase = true;
                if (dist < closestPredDist) closestPredDist = dist;
                float weight = (1f - dist / dangerRadius) * (c.chasing ? 3.8f : 1.0f);
                Vector3 away = fromPred / dist;
                away.y -= c.chasing ? 0.25f : 0.08f;
                evadeVec += away.normalized * weight;
            }
        }

        // 3. Tight Sonar Avoidance (dodge imminent collisions without ruining prey pursuit)
        Vector3 hazardRepel = Vector3.zero;
        float jellyAvoidR = isCasual ? 3.2f : 4.5f;
        AccumulateRepulsion(pos, jellies, jellyAvoidR, 1.3f, ref hazardRepel);
        float hazAvoidR = isCasual ? 4.2f : 6.0f;
        AccumulateRepulsion(pos, pollutionHazards, hazAvoidR, 1.4f, ref hazardRepel);
        AccumulateRepulsion(pos, deepHazards, hazAvoidR, 1.3f, ref hazardRepel);

        // Soft habitat boundary turn-back
        Rect b = rig.HabitatBounds;
        float margin = 18f;
        if (pos.x < b.xMin + margin) hazardRepel.x += (1f - (pos.x - b.xMin) / margin) * 2.5f;
        if (pos.x > b.xMax - margin) hazardRepel.x -= (1f - (b.xMax - pos.x) / margin) * 2.5f;
        if (pos.z < b.yMin + margin) hazardRepel.z += (1f - (pos.z - b.yMin) / margin) * 2.5f;
        if (pos.z > b.yMax - margin) hazardRepel.z -= (1f - (b.yMax - pos.z) / margin) * 2.5f;

        float terrainY = SampleTerrainY(pos, rig.Shark.SeabedY);
        if (pos.y < terrainY + 4.0f)
            hazardRepel.y += (terrainY + 4.0f - pos.y) * 0.55f;

        // 4. Primary Goal Vector driven by the Banner Instruction
        Vector3 goalDir = Vector3.zero;
        bool wantBoost = false;
        float targetPreyDist = float.MaxValue;

        if (entangled)
        {
            // Banner / danger warning: tangled in ghost net -> boost to tear free!
            lockedPrey = null;
            goalDir = fwd;
            wantBoost = true;
        }
        else if (activePredatorChase && evadeVec.sqrMagnitude > 0.01f)
        {
            lockedPrey = null;
            goalDir = evadeVec.normalized;
            wantBoost = closestPredDist < 15f && rig.Shark.Stamina01 > (isCasual ? 0.05f : 0.15f);
        }
        else if (bannerGetReady)
        {
            // Banner: "GET READY - NIGHT IS FALLING" -> stage near top of deep sea with full stamina
            lockedPrey = null;
            float readyY = Mathf.Max(terrainY + 6f, rig.Shark.HomeY - 1.5f);
            Vector3 cruiseHoriz = Quaternion.Euler(0f, wanderAngle, 0f) * Vector3.forward;
            float dy = readyY - pos.y;
            goalDir = (cruiseHoriz * 14f + Vector3.up * Mathf.Clamp(dy * 1.4f, -10f, 10f)).normalized;
            wantBoost = false; // save stamina for the climb!
        }
        else if (wantClimbToTwilight && !wantHuntTwilight)
        {
            // Banner: "THE DEEP SEA - SURVIVE THE CLIMB" -> climb straight up to the Twilight feeding zone!
            lockedPrey = null;
            float targetY = rig.Gm.MaxHeight - 1f;
            Vector3 climbHoriz = Quaternion.Euler(0f, wanderAngle, 0f) * Vector3.forward;
            float dy = targetY - pos.y;
            goalDir = (climbHoriz * 8f + Vector3.up * Mathf.Clamp(dy * 1.8f, 6f, 20f)).normalized;
            wantBoost = rig.Shark.Stamina01 > (isCasual ? 0.10f : 0.30f);
        }
        else if (wantDiveDeep)
        {
            // Banner: "DAWN - SWIM BACK TO THE DEEP" / "STOMACH FULL" / "DAYTIME - STAY IN THE DEEP"
            lockedPrey = null;
            float safeDeepY = Mathf.Max(terrainY + 8f, rig.Shark.HomeY - 6f);
            Vector3 cruiseHoriz = Quaternion.Euler(0f, wanderAngle, 0f) * Vector3.forward;
            float dy = safeDeepY - pos.y;
            goalDir = (cruiseHoriz * 14f + Vector3.up * Mathf.Clamp(dy * 1.5f, -16f, 10f)).normalized;
            if (!rig.Shark.IsInDeep)
                wantBoost = rig.Shark.Stamina01 > (isCasual ? 0.08f : 0.25f);
        }
        else
        {
            // Banner: "FEEDING ZONE - FOOD X/Y" OR "STILL HUNGRY" (forage deep vent/wreck oases!)
            float targetBandMinY = wantForageDeepOases ? rig.Shark.SeabedY + 1.5f : (rig.Gm.MaxHeight - 22f);
            float targetBandMaxY = wantForageDeepOases ? rig.Shark.HomeY + 4f : (rig.Gm.CeilingY - 0.5f);

            // Validate existing locked target
            if (lockedPrey != null)
            {
                if (lockedPrey.IsEaten || !lockedPrey.IsFood || !lockedPrey.gameObject.activeInHierarchy ||
                    gameTime > lockExpireTime ||
                    (lockedPrey.transform.position - pos).sqrMagnitude > 30f * 30f ||
                    lockedPrey.transform.position.y < targetBandMinY - 4f ||
                    lockedPrey.transform.position.y > targetBandMaxY + 2f)
                {
                    lockedPrey = null;
                }
            }

            if (lockedPrey == null)
            {
                float bestScore = float.MaxValue;
                var preyList = OceanEcosystem.Prey;
                for (int i = 0; i < preyList.Count; i++)
                {
                    Edible e = preyList[i];
                    if (e == null || e.IsEaten || !e.IsFood || !e.gameObject.activeInHierarchy) continue;
                    Vector3 ep = e.transform.position;
                    if (ep.y < targetBandMinY || ep.y > targetBandMaxY) continue;

                    Vector3 delta = ep - pos;
                    float d2 = delta.sqrMagnitude;
                    if (d2 > sonarRangeSq) continue;

                    float d = Mathf.Sqrt(d2);
                    float align = Vector3.Dot(fwd, delta / Mathf.Max(0.01f, d));
                    // Strongly prefer prey already in front of the nose (shark turns at 60 deg/s vs prey 380 deg/s!)
                    float turnPenalty = align > 0.5f ? (1.15f - 0.55f * align) : (2.1f - 0.8f * align);
                    float score = d * turnPenalty;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        lockedPrey = e;
                    }
                }
                if (lockedPrey != null)
                    lockExpireTime = gameTime + (isCasual ? 8.5f : 7.0f);
            }

            if (lockedPrey != null)
            {
                Vector3 preyPos = lockedPrey.transform.position;
                Vector3 toPrey = preyPos - pos;
                targetPreyDist = toPrey.magnitude;

                // Lead pursuit: predict where the fleeing prey is going!
                float leadTime = Mathf.Clamp(targetPreyDist / 11f, 0f, 0.40f);
                Vector3 aimPoint = preyPos + lockedPrey.transform.forward * (isCasual ? leadTime * 1.5f : leadTime * 3.8f);
                goalDir = (aimPoint - pos).normalized;

                float angleToPrey = Vector3.Angle(fwd, goalDir);
                // Boost ALL THE WAY THROUGH THE BITE (0m..20m) so the shark overtakes fleeing prey (4.7-5.8 u/s)!
                if (!isCasual)
                {
                    wantBoost = targetPreyDist < 20f && angleToPrey < 32f &&
                                (rig.Shark.Stamina01 > 0.10f || targetPreyDist < 6.0f);
                }
                else
                {
                    wantBoost = targetPreyDist < 18f && angleToPrey < 40f;
                }
            }
            else if (wantForageDeepOases)
            {
                // Banner says "Check deep vent/wreck oases!" -> swim toward nearest oasis anchor to find deep prey
                var oases = new List<Vector3>(32);
                if (rig.DeepHazards != null) rig.DeepHazards.GetOasisAnchors(oases);
                if (rig.Pollution != null) rig.Pollution.GetOasisAnchors(oases);
                Vector3 bestOasis = pos + Quaternion.Euler(0f, wanderAngle, 0f) * Vector3.forward * 25f;
                bestOasis.y = Mathf.Max(terrainY + 8f, rig.Shark.HomeY - 8f);
                float bestD2 = float.MaxValue;
                for (int i = 0; i < oases.Count; i++)
                {
                    Vector3 op = oases[i] + Vector3.up * 6f;
                    float d2 = (op - pos).sqrMagnitude;
                    if (d2 > 144f && d2 < bestD2) { bestD2 = d2; bestOasis = op; }
                }
                goalDir = (bestOasis - pos).normalized;
            }
            else
            {
                float desiredY = Mathf.Lerp(rig.Gm.MaxHeight - 3f, rig.Gm.CeilingY - 4f, 0.5f);
                Vector3 patrolHoriz = Quaternion.Euler(0f, wanderAngle, 0f) * Vector3.forward;
                float dy = desiredY - pos.y;
                goalDir = (patrolHoriz * 16f + Vector3.up * Mathf.Clamp(dy * 1.2f, -12f, 14f)).normalized;

                if (!rig.Gm.InFeedingZone && dy > 6f)
                    wantBoost = rig.Shark.Stamina01 > (isCasual ? 0.05f : 0.30f);
            }
        }

        // Combine goal + evasion + hazard repulsion (when locked close on prey, focus on the strike!)
        float hazardWeight = (lockedPrey != null && targetPreyDist < 7f) ? 0.25f : 1.0f;
        Vector3 desiredDir = goalDir * 3.0f + evadeVec * 1.8f + hazardRepel * hazardWeight;
        if (desiredDir.sqrMagnitude < 0.0001f) desiredDir = fwd;
        desiredDir.Normalize();

        // Casual visitor realism: mild human aim wobble + occasional panic over-boost
        float steerNoise = 0f;
        float pitchNoise = 0f;
        if (isCasual)
        {
            steerNoise = Mathf.Sin(gameTime * 1.2f + wobblePhase) * 0.12f;
            pitchNoise = Mathf.Cos(gameTime * 0.85f + wobblePhase * 1.7f) * 0.08f;
            if (!panicBoostLatch && (activePredatorChase || (targetPreyDist < 10f && rng.NextDouble() < 0.01)))
            {
                panicBoostLatch = true;
                panicBoostEnd = gameTime + 5.0f;
            }
            if (panicBoostLatch)
            {
                wantBoost = true;
                if (gameTime >= panicBoostEnd || rig.Shark.IsOutOfBreath)
                    panicBoostLatch = false;
            }
        }

        ApplyDirectionToController(rig, desiredDir, steerNoise, pitchNoise, wantBoost, lockedPrey != null && targetPreyDist < 12f);
    }

    private static void SteerTowardPoint(SceneRig rig, Vector3 target, bool boost)
    {
        Vector3 delta = target - rig.Shark.transform.position;
        if (delta.sqrMagnitude < 0.001f) delta = rig.Shark.transform.forward;
        ApplyDirectionToController(rig, delta.normalized, 0f, 0f, boost, tightPursuit: false);
    }

    private static void ApplyDirectionToController(
        SceneRig rig,
        Vector3 desiredDir,
        float steerNoise,
        float pitchNoise,
        bool wantBoost,
        bool tightPursuit = false)
    {
        Vector3 flatFwd = rig.Shark.transform.forward;
        flatFwd.y = 0f;
        if (flatFwd.sqrMagnitude < 0.0001f) flatFwd = Vector3.forward;
        flatFwd.Normalize();

        Vector3 flatDesired = new Vector3(desiredDir.x, 0f, desiredDir.z);
        float yawErr = 0f;
        if (flatDesired.sqrMagnitude > 0.0001f)
            yawErr = Vector3.SignedAngle(flatFwd, flatDesired.normalized, Vector3.up);

        float desiredPitchDeg = Mathf.Asin(Mathf.Clamp(desiredDir.y, -1f, 1f)) * Mathf.Rad2Deg;

        float yawGain = tightPursuit ? 18f : 28f;
        float pitchGain = tightPursuit ? 22f : 34f;
        float steerCmd = Mathf.Clamp(yawErr / yawGain + steerNoise, -1f, 1f);
        float pitchCmd = Mathf.Clamp(desiredPitchDeg / pitchGain + pitchNoise, -1f, 1f);

        // If out-of-breath, release squeeze so stamina can actually recover (matches SharkRise.UpdateBoost!)
        if (rig.Shark.IsOutOfBreath)
            wantBoost = false;

        rig.BotInput.BotSteer = steerCmd;
        rig.BotInput.BotPitch = pitchCmd;
        rig.BotInput.BotHeld = wantBoost;
    }

    private static void AccumulateRepulsion(
        Vector3 pos,
        List<Vector3> points,
        float radius,
        float strength,
        ref Vector3 accum)
    {
        float r2 = radius * radius;
        for (int i = 0; i < points.Count; i++)
        {
            Vector3 diff = pos - points[i];
            float d2 = diff.sqrMagnitude;
            if (d2 >= r2 || d2 < 0.0001f) continue;
            float d = Mathf.Sqrt(d2);
            accum += (diff / d) * ((1f - d / radius) * strength);
        }
    }

    // =========================================================================
    // Integrity, Bounds, and Rig Setup Helpers
    // =========================================================================
    private static SceneRig BindSceneRig()
    {
        var rig = new SceneRig
        {
            Gm = UnityEngine.Object.FindAnyObjectByType<GameManager>(),
            Input = UnityEngine.Object.FindAnyObjectByType<PlayerInputProvider>(),
            Menu = UnityEngine.Object.FindAnyObjectByType<ControlModeMenu>(),
            Hud = UnityEngine.Object.FindAnyObjectByType<LoopHud>(),
            Shark = UnityEngine.Object.FindAnyObjectByType<SharkRise>(),
            Eater = UnityEngine.Object.FindAnyObjectByType<SharkEater>(),
            Dangers = UnityEngine.Object.FindAnyObjectByType<DangerSpawner>(),
            Fish = UnityEngine.Object.FindAnyObjectByType<FishSpawner>(),
            Pollution = UnityEngine.Object.FindAnyObjectByType<OceanPollutionHazards>(),
            DeepHazards = UnityEngine.Object.FindAnyObjectByType<DeepSeaHazards>(),
            NameEntry = UnityEngine.Object.FindAnyObjectByType<NameEntry>()
        };

        // Bind live HUD Banner TMP_Text fields so the AI reads on-screen instructions just like a player!
        if (rig.Hud != null)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            rig.BannerTitle = typeof(LoopHud).GetField("bannerTitle", flags)?.GetValue(rig.Hud) as TMP_Text;
            rig.BannerObjective = typeof(LoopHud).GetField("bannerObjective", flags)?.GetValue(rig.Hud) as TMP_Text;
            rig.DangerText = typeof(LoopHud).GetField("dangerText", flags)?.GetValue(rig.Hud) as TMP_Text;
            rig.DangerGroup = typeof(LoopHud).GetField("dangerGroup", flags)?.GetValue(rig.Hud) as CanvasGroup;
        }

        rig.BotHost = new GameObject("AI_Playtest_BotController");
        rig.BotInput = rig.BotHost.AddComponent<BotInputProvider>();
        rig.Overlay = rig.BotHost.AddComponent<BotStatsOverlay>();
        EnableGameViewStats();

        // Wire BotInputProvider into PlayerInputProvider.hardwareInput (exact same slot as ArduinoInputProvider!)
        if (rig.Input != null)
        {
            var so = new SerializedObject(rig.Input);
            so.FindProperty("hardwareInput").objectReferenceValue = rig.BotInput;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        if (rig.Shark != null)
            rig.HabitatBounds = OceanHabitat.BoundsFor(rig.Shark);

        return rig;
    }

    private static IEnumerator StartGameThroughMenu(SceneRig rig)
    {
        rig.BotInput.ResetInputs();
        rig.BotInput.BotConnected = true;

        // Frame 1: let ControlModeMenu detect connected controller & calibrate tilt
        yield return null;

        // Frame 2: single squeeze on Title Screen -> selects highlighted "START GAME (ARDUINO)"
        rig.BotInput.BotPressedThisFrame = true;
        yield return null;
        rig.BotInput.ClearPulse();
        yield return null;

        // If opening cutscene is playing (GameState.Intro), wait for ShotCutscene.skipLockout (1.5s unscaledTime)
        // just like a real player, then squeeze once to skip it cleanly!
        float introStart = Time.realtimeSinceStartup;
        float nextSqueezeAt = introStart + 1.75f;
        while (rig.Gm.CurrentState == GameState.Intro && Time.realtimeSinceStartup - introStart < 15f)
        {
            if (Time.realtimeSinceStartup >= nextSqueezeAt)
            {
                rig.BotInput.BotPressedThisFrame = true;
                nextSqueezeAt = Time.realtimeSinceStartup + 0.6f;
                yield return null;
                rig.BotInput.ClearPulse();
            }
            else
            {
                rig.BotInput.ClearPulse();
                yield return null;
            }
        }
        rig.BotInput.ClearPulse();

        // Fallback check if menu highlight wasn't on index 0
        if (rig.Gm.CurrentState == GameState.Title)
        {
            rig.Input.Mode = PlayerInputProvider.ControlMode.Arduino;
            rig.Gm.RequestStart();
            yield return null;
        }

        // Release squeeze for 2 frames so SharkRise.boostNeedsRelease clears cleanly
        rig.BotInput.ResetInputs();
        yield return null;
        yield return null;
    }

    /// <summary>
    /// Waits for the arcade NameEntry keyboard on Game Over, then uses real controller Tilt + Squeeze
    /// to type the bot's name (e.g. "AIBOT") and press DONE so it appears on the real High Score board!
    /// </summary>
    private static IEnumerator EnterBotHighScoreName(SceneRig rig, string botName, RunReport report)
    {
        Time.timeScale = 1f;
        rig.BotInput.ResetInputs();

        // Wait up to 4s real time for NameEntry to open (showAfter = 1.8s)
        float waitStart = Time.realtimeSinceStartup;
        while (rig.Gm.CurrentState == GameState.Surface &&
               (rig.NameEntry == null || !rig.NameEntry.IsOpen) &&
               Time.realtimeSinceStartup - waitStart < 4.5f)
        {
            yield return null;
        }

        if (rig.NameEntry == null || !rig.NameEntry.IsOpen)
        {
            report.ExtraNotes += $"- **High Score Entry:** Did not open (score may not have made Top 10; carbon={rig.Gm.TotalCarbonGrams:F1}g, days={rig.Gm.DaysSurvived}).\n";
            yield break;
        }

        // Keyboard layout matching NameEntry.Layout
        string[][] layout =
        {
            new[] { "A", "B", "C", "D", "E", "F", "G" },
            new[] { "H", "I", "J", "K", "L", "M", "N" },
            new[] { "O", "P", "Q", "R", "S", "T", "U" },
            new[] { "V", "W", "X", "Y", "Z", "SPACE", "DEL" },
            new[] { "DONE" }
        };

        int curRow = 0, curCol = 0;

        // Arm tilt axes first (hold level for 2 frames)
        rig.BotInput.ResetInputs();
        yield return null;
        yield return null;

        var sequence = new List<string>();
        foreach (char ch in botName.ToUpperInvariant())
            sequence.Add(ch == ' ' ? "SPACE" : ch.ToString());
        sequence.Add("DONE");

        foreach (string key in sequence)
        {
            if (rig.NameEntry == null || !rig.NameEntry.IsOpen) break;

            int targetRow = 4, targetCol = 0;
            for (int r = 0; r < layout.Length; r++)
            {
                for (int c = 0; c < layout[r].Length; c++)
                {
                    if (layout[r][c] == key) { targetRow = r; targetCol = c; break; }
                }
            }

            // Move vertically first (row 4 has only 1 col, so navigate rows before columns unless already on row 4)
            while (curRow != targetRow && rig.NameEntry.IsOpen)
            {
                int dir = targetRow > curRow ? 1 : -1; // +1 = down (negative pitch), -1 = up (positive pitch)
                rig.BotInput.BotPitch = dir > 0 ? -0.9f : 0.9f;
                rig.BotInput.BotSteer = 0f;
                yield return null;
                rig.BotInput.ResetInputs();
                yield return new WaitForSecondsRealtime(0.10f);
                curRow += dir;
                if (curRow == 4) curCol = 0;
                else curCol = Mathf.Min(curCol, layout[curRow].Length - 1);
            }

            // Move horizontally
            while (curCol != targetCol && curRow < 4 && rig.NameEntry.IsOpen)
            {
                int dir = targetCol > curCol ? 1 : -1;
                rig.BotInput.BotSteer = dir > 0 ? 0.9f : -0.9f;
                rig.BotInput.BotPitch = 0f;
                yield return null;
                rig.BotInput.ResetInputs();
                yield return new WaitForSecondsRealtime(0.10f);
                curCol += dir;
            }

            // Press key with controller squeeze!
            rig.BotInput.BotPressedThisFrame = true;
            yield return null;
            rig.BotInput.ClearPulse();
            yield return new WaitForSecondsRealtime(0.14f);
        }

        // Capture screenshot right after saving so user can also see High Score entry
        yield return new WaitForSecondsRealtime(0.4f);
        report.ExtraNotes += $"- **High Score Entry:** Typed `{botName}` via controller Tilt+Squeeze on arcade NameEntry! Board entries now: `{HighScoreTable.Entries.Count}`.\n";

        // Let the Game Over screen finish returning cleanly to Title so High Score menu is ready!
        rig.Gm.SetGameOverTimeLeft(1.5f);
        float backWait = Time.realtimeSinceStartup;
        while (rig.Gm.CurrentState != GameState.Title && Time.realtimeSinceStartup - backWait < 4.0f)
            yield return null;
    }

    private static void CheckIntegrity(SceneRig rig, RunReport report, float gameTime, ref float lastBoundsReportTime)
    {
        Vector3 p = rig.Shark.transform.position;
        if (float.IsNaN(p.x) || float.IsNaN(p.y) || float.IsNaN(p.z) ||
            float.IsInfinity(p.x) || float.IsInfinity(p.y) || float.IsInfinity(p.z))
        {
            report.Anomalies.Add(new AnomalyRecord
            {
                Category = "NaNPosition",
                Severity = "Critical",
                GameTime = gameTime,
                Day = rig.Gm.CurrentDay,
                State = rig.Gm.CurrentState,
                Position = Vector3.zero,
                Details = $"Shark position became invalid: {p}"
            });
            return;
        }

        if (gameTime - lastBoundsReportTime < 4f) return;

        // Ceiling breach (e.g., while stunned in SharkRise.UpdateRise!)
        if (p.y > rig.Gm.CeilingY + 0.35f)
        {
            lastBoundsReportTime = gameTime;
            report.Anomalies.Add(new AnomalyRecord
            {
                Category = "CeilingBreach",
                Severity = "Medium",
                GameTime = gameTime,
                Day = rig.Gm.CurrentDay,
                State = rig.Gm.CurrentState,
                Position = p,
                Details = $"Shark Y={p.y:F2} exceeded CeilingY={rig.Gm.CeilingY:F2} (IsStunned={rig.Shark.IsStunned})"
            });
        }

        // Terrain penetration check
        float terrainY = SampleTerrainY(p, rig.Shark.SeabedY);
        if (p.y < terrainY - 0.55f)
        {
            lastBoundsReportTime = gameTime;
            report.Anomalies.Add(new AnomalyRecord
            {
                Category = "TerrainClip",
                Severity = "Medium",
                GameTime = gameTime,
                Day = rig.Gm.CurrentDay,
                State = rig.Gm.CurrentState,
                Position = p,
                Details = $"Shark Y={p.y:F2} dropped below terrain height {terrainY:F2} (IsStunned={rig.Shark.IsStunned})"
            });
        }

        // Habitat boundary escape check
        Rect b = rig.HabitatBounds;
        float oob = Mathf.Max(
            Mathf.Max(b.xMin - p.x, p.x - b.xMax),
            Mathf.Max(b.yMin - p.z, p.z - b.yMax));
        if (oob > 3.0f)
        {
            lastBoundsReportTime = gameTime;
            report.Anomalies.Add(new AnomalyRecord
            {
                Category = "BoundaryEscape",
                Severity = "Medium",
                GameTime = gameTime,
                Day = rig.Gm.CurrentDay,
                State = rig.Gm.CurrentState,
                Position = p,
                Details = $"Shark escaped OceanHabitat bounds by {oob:F2}u at ({p.x:F1}, {p.y:F1}, {p.z:F1})"
            });
        }

        // Stat invariants
        if (rig.Eater.StomachContents > rig.Eater.StomachCapacity + 0.05f || rig.Eater.StomachContents < -0.05f)
        {
            lastBoundsReportTime = gameTime;
            report.Anomalies.Add(new AnomalyRecord
            {
                Category = "StomachInvariant",
                Severity = "Medium",
                GameTime = gameTime,
                Day = rig.Gm.CurrentDay,
                State = rig.Gm.CurrentState,
                Position = p,
                Details = $"StomachContents={rig.Eater.StomachContents:F2} outside [0, {rig.Eater.StomachCapacity}]"
            });
        }
    }

    private static void EnableGameViewStats()
    {
        try
        {
            Type gvType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gvType == null) return;
            UnityEngine.Object[] views = Resources.FindObjectsOfTypeAll(gvType);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            FieldInfo statsField = gvType.GetField("m_Stats", flags);
            PropertyInfo statsProp = gvType.GetProperty("stats", flags);
            foreach (UnityEngine.Object v in views)
            {
                if (statsField != null) statsField.SetValue(v, true);
                else if (statsProp != null && statsProp.CanWrite) statsProp.SetValue(v, true);
                if (v is EditorWindow w) w.Repaint();
            }
        }
        catch { }
    }

    private static void AppendStatus(string line)
    {
        Directory.CreateDirectory(OutputDir);
        File.AppendAllText(Path.Combine(OutputDir, "runner_status.txt"), $"{line} {DateTime.UtcNow:O}\n");
    }

    private static bool IsPlaying(GameManager gm) =>
        gm != null && (gm.CurrentState == GameState.Rise || gm.CurrentState == GameState.Eat ||
                       gm.CurrentState == GameState.Return || gm.CurrentState == GameState.Day);

    private static float SampleTerrainY(Vector3 pos, float fallbackY)
    {
        Terrain t = Terrain.activeTerrain;
        if (t == null) return fallbackY;
        return t.SampleHeight(pos) + t.transform.position.y;
    }

    private static int CountActiveEdiblePrey()
    {
        int count = 0;
        var list = OceanEcosystem.Prey;
        for (int i = 0; i < list.Count; i++)
        {
            Edible e = list[i];
            if (e != null && !e.IsEaten && e.IsFood && e.gameObject.activeInHierarchy)
                count++;
        }
        return count;
    }

    private static IEnumerator CaptureShot(RunReport report, string fileName)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            yield break;

        string fullPath = Path.Combine(OutputDir, fileName);

        // Prefer rendering the active gameplay/title Camera via URP SingleCameraRequest so it works
        // reliably in both batchmode and interactive Editor without blank GameView issues.
        Camera cam = Camera.main;
        if (cam == null)
        {
            Camera[] cams = UnityEngine.Object.FindObjectsByType<Camera>();
            cam = cams.FirstOrDefault(c => c.isActiveAndEnabled);
        }

        // Also try ScreenCapture if a GameView exists, otherwise render Camera directly to PNG
        bool captured = false;
        if (cam != null)
        {
            RenderTexture rt = null;
            Texture2D tex = null;
            try
            {
                const int w = 1280;
                const int h = 720;
                rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
                rt.Create();

                // Temporarily draw ScreenSpaceCamera HUD if we want, or capture clean 3D view
                var req = new UniversalRenderPipeline.SingleCameraRequest { destination = rt };
                RenderPipeline.SubmitRenderRequest(cam, req);

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;

                File.WriteAllBytes(fullPath, tex.EncodeToPNG());
                captured = File.Exists(fullPath) && new FileInfo(fullPath).Length > 4096;
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[AutoPlaytest] Camera capture fallback failed for {fileName}: {ex.Message}");
            }
            finally
            {
                if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
                if (tex != null) UnityEngine.Object.DestroyImmediate(tex);
            }
        }

        if (captured)
            report.Screenshots.Add(fullPath);

        yield return null;
    }

    private static void ComputeFrameStats(List<float> samples, RunReport report)
    {
        if (samples.Count == 0) return;
        samples.Sort();
        float sum = 0f;
        for (int i = 0; i < samples.Count; i++) sum += samples[i];
        report.AvgFrameMs = sum / samples.Count;
        report.P95FrameMs = samples[Mathf.Clamp((int)(samples.Count * 0.95f), 0, samples.Count - 1)];
        report.MaxFrameMs = samples[samples.Count - 1];
    }

    private static string FirstLine(string s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        int idx = s.IndexOf('\n');
        return idx >= 0 ? s.Substring(0, idx).Trim() : s.Trim();
    }

    private static void AssertNoFatalExceptions(List<RunReport> reports)
    {
        var critical = reports
            .SelectMany(r => r.Anomalies.Where(a => a.Category == "ConsoleException" || a.Category == "NaNPosition")
                .Select(a => $"[{r.RunName}] {a.Category}: {a.Details}"))
            .ToList();

        Assert.That(critical, Is.Empty, "Fatal runtime exceptions or NaN positions detected during AI playtest:\n" + string.Join("\n", critical));
    }

    // =========================================================================
    // Markdown Report Serialization
    // =========================================================================
    private static void WriteSummaryFile(string slug, List<RunReport> reports)
    {
        var sb = new StringBuilder();
        foreach (RunReport r in reports)
            AppendRunMarkdown(sb, r);
        File.WriteAllText(Path.Combine(OutputDir, $"section_{slug}.md"), sb.ToString());
    }

    private static void CompileMasterMarkdownReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("# SwitchShark Automated AI Playtest Telemetry Report");
        sb.AppendLine();
        sb.AppendLine($"Generated (UTC): `{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}`");
        sb.AppendLine($"Unity: `{Application.unityVersion}` | GPU: `{SystemInfo.graphicsDeviceName}`");
        sb.AppendLine();

        string[] parts =
        {
            "section_00_live_normal_player.md",
            "section_01_casual_visitor.md",
            "section_02_skilled_hunter.md",
            "section_03_stress_and_restart.md"
        };
        foreach (string p in parts)
        {
            string full = Path.Combine(OutputDir, p);
            if (File.Exists(full))
            {
                sb.AppendLine(File.ReadAllText(full));
                sb.AppendLine();
            }
        }

        File.WriteAllText(Path.Combine(OutputDir, "playtest_report.md"), sb.ToString());
    }

    private static void AppendRunMarkdown(StringBuilder sb, RunReport r)
    {
        sb.AppendLine($"## Run: `{r.RunName}` ({r.Persona})");
        sb.AppendLine();
        sb.AppendLine($"- **Outcome:** `{r.FinalOutcome}` | **Days Survived:** `{r.DaysSurvived}` (Max Day Reached: `{r.MaxDayReached}`)");
        sb.AppendLine($"- **Duration:** `{r.GameSeconds:F1}s` game time (`{r.RealSeconds:F1}s` real time at `{r.TimeScale:F1}x` speed)");
        sb.AppendLine($"- **Prey Eaten:** `{r.TotalPreyEaten}` | **First Catch:** `{(r.TimeToFirstCatch >= 0f ? r.TimeToFirstCatch.ToString("F1", CultureInfo.InvariantCulture) + "s" : "Never")}` | **Plastic Swallowed:** `{r.TotalPlasticSwallowed}` | **Daylight Bonus Catches:** `{r.TotalDaylightCatches}`");
        sb.AppendLine($"- **Carbon:** Stored in Deep = `{r.TotalCarbonStoredDeep:F1} g` | Released Shallow (wasted) = `{r.TotalCarbonWastedShallow:F1} g`");
        sb.AppendLine($"- **Survival Stress:** Min Health = `{r.MinHealth:F1}` | Hits Taken = `{r.TotalHitsTaken}` | Out-of-Breath Count = `{r.TotalOutOfBreath}`");
        sb.AppendLine($"- **Hazard Exposure Time:** Predator Chase=`{r.TotalPredatorChaseSec:F1}s`, Daylight=`{r.TotalDaylightExposureSec:F1}s`, Ghost Net=`{r.TotalNetEntangleSec:F1}s`, Oil=`{r.TotalOilPlumeSec:F1}s`, Radiation=`{r.TotalRadiationSec:F1}s`, Brine=`{r.TotalBrineSec:F1}s`");
        sb.AppendLine($"- **Performance:** Frames=`{r.TotalFrames}` | Avg=`{r.AvgFrameMs:F2} ms` (`{(r.AvgFrameMs > 0f ? 1000f / r.AvgFrameMs : 0f):F0}` FPS) | P95=`{r.P95FrameMs:F2} ms` | Max Spike=`{r.MaxFrameMs:F2} ms`");

        if (r.HitsBySource.Count > 0)
            sb.AppendLine("- **Hits Breakdown:** " + string.Join(", ", r.HitsBySource.OrderByDescending(kv => kv.Value).Select(kv => $"`{kv.Key}`: {kv.Value}")));
        if (r.SpeciesEaten.Count > 0)
            sb.AppendLine("- **Species Eaten:** " + string.Join(", ", r.SpeciesEaten.OrderByDescending(kv => kv.Value).Select(kv => $"`{kv.Key}`: {kv.Value}")));
        if (r.Screenshots.Count > 0)
            sb.AppendLine("- **Screenshots:** " + string.Join(", ", r.Screenshots.Select(s => $"`{s}`")));

        if (!string.IsNullOrEmpty(r.ExtraNotes))
        {
            sb.AppendLine();
            sb.AppendLine("### Stress & Integrity Checks");
            sb.AppendLine(r.ExtraNotes.TrimEnd());
        }

        if (r.Days.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("### Per-Day Breakdown");
            sb.AppendLine("| Day | Moon | Abundance | Prey Eaten / Needed | 1st Catch | Quota Time | Plastic | Deep Carbon (g) | Shallow Carbon (g) | Min HP | Hits | OOB Breath | Chase (s) | Daylight (s) | Active Prey | Survived |");
            sb.AppendLine("|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---|");
            foreach (DayTelemetry d in r.Days)
            {
                string fc = d.TimeToFirstCatch >= 0f ? $"{d.TimeToFirstCatch:F1}s" : "-";
                string qt = d.TimeToQuota >= 0f ? $"{d.TimeToQuota:F1}s" : "-";
                sb.AppendLine($"| {d.Day} | {d.MoonPhase} | {d.PreyAbundance:P0} | {d.PreyEaten}/{d.PreyNeeded} | {fc} | {qt} | {d.PlasticSwallowed} | {d.CarbonStoredDeep:F1} | {d.CarbonWastedShallow:F1} | {d.MinHealth:F0} | {d.HitsTaken} | {d.OutOfBreathCount} | {d.PredatorChaseSeconds:F1} | {d.DaylightExposureSeconds:F1} | {d.ActivePreySample} | {(d.Survived ? "Yes" : "No")} |");
            }
        }

        sb.AppendLine();
        sb.AppendLine($"### Anomalies & Bug Flags (`{r.Anomalies.Count}`)");
        if (r.Anomalies.Count == 0)
        {
            sb.AppendLine("- None detected during this run.");
        }
        else
        {
            foreach (AnomalyRecord a in r.Anomalies.Take(40))
                sb.AppendLine($"- **[{a.Severity}] `{a.Category}`** (t=`{a.GameTime:F1}s`, D{a.Day}, `{a.State}`, pos=`({a.Position.x:F1}, {a.Position.y:F1}, {a.Position.z:F1})`): {a.Details}");
        }

        if (r.BannersObserved.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("<details><summary>HUD Banner Instructions Read by AI</summary>");
            sb.AppendLine();
            foreach (string bn in r.BannersObserved.Take(40))
                sb.AppendLine($"- {bn}");
            sb.AppendLine("</details>");
        }
        if (r.StateTransitions.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("<details><summary>State Transition Log</summary>");
            sb.AppendLine();
            foreach (string tr in r.StateTransitions.Take(60))
                sb.AppendLine($"- {tr}");
            sb.AppendLine("</details>");
        }
        sb.AppendLine();
    }
}

/// <summary>
/// Launches AutoPlaytestSuite directly inside an already-open Unity Editor via MenuItem
/// or via Temp/run-ai-playtest.request (matching SaveGameplayHudProbe.cs pattern).
/// </summary>
[InitializeOnLoad]
public static class AutoPlaytestLauncher
{
    private const string RequestFile = "Temp/run-ai-playtest.request";
    private const string LiveRequestFile = "Temp/run-live-ai.request";
    private const string VerifyRequestFile = "Temp/run-stage2-verify.request";
    private const string StatusFile = "Builds/AutoPlaytest/runner_status.txt";
    private static bool running;

    static AutoPlaytestLauncher()
    {
        EditorApplication.update += PollRequest;
    }

    [MenuItem("SwitchShark/Testing/Play Live AI Until Game Over (1x Normal Speed)")]
    public static void RunLiveNormalFromMenu()
    {
        LaunchTests(new[] { "AutoPlaytestSuite.T00_LiveNormalPlayer_UntilGameOver" });
    }

    [MenuItem("SwitchShark/Testing/Run Full AI Auto-Playtest Suite")]
    public static void RunFromMenu()
    {
        LaunchTests(new[]
        {
            "AutoPlaytestSuite.T01_CasualMuseumVisitor_Playtest",
            "AutoPlaytestSuite.T02_SkilledDvmHunter_MultiDayBalance",
            "AutoPlaytestSuite.T03_EdgeCaseStress_HazardsAndRestart"
        });
    }

    [MenuItem("SwitchShark/Testing/Open Auto-Playtest Report Folder")]
    public static void OpenReportFolder()
    {
        string dir = Path.GetFullPath("Builds/AutoPlaytest");
        Directory.CreateDirectory(dir);
        EditorUtility.RevealInFinder(dir);
    }

    private static void PollRequest()
    {
        bool wantsVerify = File.Exists(VerifyRequestFile);
        bool wantsLive = File.Exists(LiveRequestFile);
        bool wantsFull = File.Exists(RequestFile);
        if (running || (!wantsVerify && !wantsLive && !wantsFull)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.isPlaying = false;
            return;
        }

        if (wantsVerify)
        {
            File.Delete(VerifyRequestFile);
            LaunchFilter(new Filter
            {
                testMode = UnityEditor.TestTools.TestRunner.Api.TestMode.EditMode,
                groupNames = new[]
                {
                    "^PlayerInputTests\\.",
                    "^StandalonePlayerResourceTests\\.",
                    "^AutoPlaytestSuite\\.T04_Stage2_FpsAndStuckBenchmark$"
                }
            });
        }
        else if (wantsLive)
        {
            File.Delete(LiveRequestFile);
            LaunchTests(new[] { "AutoPlaytestSuite.T00_LiveNormalPlayer_UntilGameOver" });
        }
        else
        {
            File.Delete(RequestFile);
            LaunchTests(new[]
            {
                "AutoPlaytestSuite.T01_CasualMuseumVisitor_Playtest",
                "AutoPlaytestSuite.T02_SkilledDvmHunter_MultiDayBalance",
                "AutoPlaytestSuite.T03_EdgeCaseStress_HazardsAndRestart"
            });
        }
    }

    private static void LaunchTests(string[] testNames)
    {
        LaunchFilter(new Filter
        {
            testMode = UnityEditor.TestTools.TestRunner.Api.TestMode.EditMode,
            testNames = testNames
        });
    }

    private static void LaunchFilter(Filter filter)
    {
        if (running) return;
        running = true;
        Directory.CreateDirectory("Builds/AutoPlaytest");
        File.WriteAllText(StatusFile, $"STARTED {DateTime.UtcNow:O}\n");

        var api = ScriptableObject.CreateInstance<TestRunnerApi>();
        api.RegisterCallbacks(new Callbacks(api));
        api.Execute(new ExecutionSettings(filter));
    }

    private sealed class Callbacks : ICallbacks
    {
        private readonly TestRunnerApi api;

        public Callbacks(TestRunnerApi api) => this.api = api;

        public void RunStarted(ITestAdaptor testsToRun)
        {
            File.AppendAllText(StatusFile, $"RUN_STARTED count={testsToRun.TestCaseCount} {DateTime.UtcNow:O}\n");
        }

        public void TestStarted(ITestAdaptor test)
        {
            if (!test.HasChildren)
                File.AppendAllText(StatusFile, $"TEST_STARTED {test.FullName} {DateTime.UtcNow:O}\n");
        }

        public void TestFinished(ITestResultAdaptor result)
        {
            if (!result.HasChildren)
                File.AppendAllText(StatusFile, $"TEST_FINISHED {result.FullName} status={result.TestStatus} duration={result.Duration:F1}s msg={result.Message?.Replace('\n', ' ')}\n");
        }

        public void RunFinished(ITestResultAdaptor result)
        {
            running = false;
            File.AppendAllText(StatusFile, $"RUN_FINISHED status={result.TestStatus} pass={result.PassCount} fail={result.FailCount} duration={result.Duration:F1}s {DateTime.UtcNow:O}\n");
            api.UnregisterCallbacks(this);
            UnityEngine.Object.DestroyImmediate(api);
        }
    }
}
#endif
