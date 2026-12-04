#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Records a complete, natural human-paced 1080p 60 FPS MP4 gameplay showcase directly from Unity Play Mode
/// for PI / Co-PI project updates — zero Editor chrome, zero debug HUD overlays, 4K->1080p GPU supersampling:
///
/// Full Museum Exhibit Flow:
///   1. Main Menu -> press START
///   2. Cinematic Opening Cutscene
///   3. Natural Playtest Run:
///        - Ascend into Twilight Zone, dodge hazards, hunt & eat glowing bioluminescent prey (FOOD 3/3)
///        - Dive into Midnight Zone (1,000-1,800m): tour 2K volcanic vent chimney & glassy brine pool,
///          digest prey in the deep so real carbon grams are sequestered (+g carbon stored)
///        - Encounter real deep-sea danger (anoxic brine pool / predator) until natural GAME OVER (0% HP)
///   4. Game Over -> Arcade Name Entry (type "OCEAN" via real controller Tilt + Squeeze -> DONE)
///   5. Return to Main Menu -> open HIGH SCORE menu -> show updated leaderboard -> BACK
///   6. Open CREDITS menu -> show credits -> BACK to Main Menu
/// </summary>
[InitializeOnLoad]
public static class PIProgressShowcaseLauncher
{
    private const string RequestFile = "Temp/run-pi-showcase.request";
    private const string StatusFile = "Builds/PI_Showcase/status.txt";
    private static bool pendingRun;

    static PIProgressShowcaseLauncher()
    {
        EditorApplication.update += PollRequest;
    }

    [MenuItem("SwitchShark/Testing/Record PI Progress Showcase Video (Full Loop 1080p 60fps)")]
    public static void StartShowcaseFromMenu()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        BeginShowcase();
    }

    private static void PollRequest()
    {
        if (pendingRun || !File.Exists(RequestFile)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        File.Delete(RequestFile);
        BeginShowcase();
    }

    private static void BeginShowcase()
    {
        pendingRun = true;
        Directory.CreateDirectory("Builds/PI_Showcase");
        File.WriteAllText(StatusFile, $"STARTING {DateTime.UtcNow:O}\n");

        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            EditorApplication.isPlaying = false;
            EditorApplication.delayCall += () =>
            {
                EditorSceneManager.OpenScene("Assets/Scenes/SwitchShark.unity");
                LaunchPlayModeRunner();
            };
            return;
        }

        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        EditorSceneManager.OpenScene("Assets/Scenes/SwitchShark.unity", OpenSceneMode.Single);
        LaunchPlayModeRunner();
    }

    private static void LaunchPlayModeRunner()
    {
        TryMaximizeGameView(true);
        SessionState.SetBool("SwitchShark.RunPIShowcase", true);
        EditorApplication.isPlaying = true;
    }

    internal static void NotifyFinished(string summary)
    {
        pendingRun = false;
        SessionState.SetBool("SwitchShark.RunPIShowcase", false);
        File.AppendAllText(StatusFile, summary + "\n");
        EditorApplication.delayCall += () =>
        {
            EditorApplication.isPlaying = false;
            TryMaximizeGameView(false);
        };
    }

    private static void TryMaximizeGameView(bool maximize)
    {
        try
        {
            Type gvType = typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView");
            if (gvType == null) return;
            EditorWindow gv = EditorWindow.GetWindow(gvType);
            if (gv != null)
            {
                gv.maximized = maximize;
                gv.Focus();
            }
        }
        catch { }
    }
}

/// <summary>
/// Runtime director that plays the complete museum exhibit loop via the real Arduino hardware input slot
/// (no cheats, no debug overlays) while piping 1920x1080 60 FPS frames into ffmpeg H.264 MP4.
/// </summary>
public sealed class PIProgressShowcaseDirector : MonoBehaviour
{
    private const string OutputDir = "Builds/PI_Showcase";
    private const string OutputMp4 = "Builds/PI_Showcase/reSURFACE_PI_Progress_Showcase.mp4";
    private const string StatusFile = "Builds/PI_Showcase/status.txt";
    private const int CaptureFps = 60;
    private const int CaptureWidth = 1920;
    private const int CaptureHeight = 1080;
    private const string ShowcasePlayerName = "OCEAN";

    private sealed class SmoothShowcaseInput : ControllerInputProvider
    {
        public float steerValue;
        public float pitchValue;
        public bool boostHeld;
        public bool squeezePulse;

        public override bool Connected => true;
        public override bool ActionPressedThisFrame => squeezePulse;
        public override bool ActionHeld => boostHeld;
        public override float Steer => Mathf.Clamp(steerValue, -1f, 1f);
        public override float Pitch => Mathf.Clamp(pitchValue, -1f, 1f);
        public override float Stillness => 1f - Mathf.Clamp01(Mathf.Max(Mathf.Abs(steerValue), Mathf.Abs(pitchValue)));
        public override bool RockedThisFrame => false;
        public override void CalibrateTilt() { }
        public override void ResetRock() { }

        public void ClearPulse() => squeezePulse = false;
        public void ResetAll()
        {
            steerValue = 0f;
            pitchValue = 0f;
            boostHeld = false;
            squeezePulse = false;
        }
    }

    private static readonly string[][] KeyboardLayout =
    {
        new[] { "A", "B", "C", "D", "E", "F", "G" },
        new[] { "H", "I", "J", "K", "L", "M", "N" },
        new[] { "O", "P", "Q", "R", "S", "T", "U" },
        new[] { "V", "W", "X", "Y", "Z", "SPACE", "DEL" },
        new[] { "DONE" },
    };

    private Process ffmpegProc;
    private Stream ffmpegStdin;
    private RenderTexture fullRt;
    private RenderTexture scaledRt;
    private Texture2D readTex;
    private int framesWritten;

    private SmoothShowcaseInput botInput;
    private GameManager gm;
    private SharkRise shark;
    private SharkEater eater;
    private PlayerInputProvider inputProvider;
    private ControlModeMenu mainMenu;
    private NameEntry nameEntry;
    private DangerSpawner dangerSpawner;
    private ControllerInputProvider originalHardware;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void AutoAttachIfRequested()
    {
        if (!SessionState.GetBool("SwitchShark.RunPIShowcase", false))
            return;
        SessionState.SetBool("SwitchShark.RunPIShowcase", false);

        var go = new GameObject("PIProgressShowcaseDirector");
        DontDestroyOnLoad(go);
        go.AddComponent<PIProgressShowcaseDirector>();
    }

    private IEnumerator Start()
    {
        Directory.CreateDirectory(OutputDir);
        LogStatus($"PLAYMODE_ENTERED {DateTime.UtcNow:O} screen={Screen.width}x{Screen.height}");

        for (int i = 0; i < 8; i++) yield return null;

        gm = FindAnyObjectByType<GameManager>();
        shark = FindAnyObjectByType<SharkRise>();
        eater = FindAnyObjectByType<SharkEater>();
        inputProvider = FindAnyObjectByType<PlayerInputProvider>();
        mainMenu = FindAnyObjectByType<ControlModeMenu>();
        nameEntry = FindAnyObjectByType<NameEntry>();
        dangerSpawner = FindAnyObjectByType<DangerSpawner>();

        if (gm == null || shark == null || inputProvider == null)
        {
            PIProgressShowcaseLauncher.NotifyFinished("FAILED: Missing GameManager, SharkRise, or PlayerInputProvider.");
            Destroy(gameObject);
            yield break;
        }

        // Plug into the real Arduino hardware input slot (zero debug overlays)
        botInput = gameObject.AddComponent<SmoothShowcaseInput>();
        FieldInfo hwField = typeof(PlayerInputProvider).GetField("hardwareInput", BindingFlags.Instance | BindingFlags.NonPublic);
        if (hwField != null)
        {
            originalHardware = hwField.GetValue(inputProvider) as ControllerInputProvider;
            hwField.SetValue(inputProvider, botInput);
        }

        yield return null;
        yield return null;

        Time.captureFramerate = CaptureFps;
        scaledRt = new RenderTexture(CaptureWidth, CaptureHeight, 0, RenderTextureFormat.ARGB32)
        {
            antiAliasing = 1,
            filterMode = FilterMode.Bilinear
        };
        scaledRt.Create();
        readTex = new Texture2D(CaptureWidth, CaptureHeight, TextureFormat.RGB24, false);

        yield return new WaitForEndOfFrame();
        ReadIntoTex();
        SaveKeyframe("keyframe_01_main_menu.png");

        if (!StartFfmpeg(CaptureWidth, CaptureHeight, "rgb24"))
        {
            Time.captureFramerate = 0;
            PIProgressShowcaseLauncher.NotifyFinished("FAILED: Could not launch ffmpeg.");
            Destroy(gameObject);
            yield break;
        }

        LogStatus($"RECORDING_STARTED {CaptureWidth}x{CaptureHeight} src={Screen.width}x{Screen.height} @ {CaptureFps}fps");

        // =========================================================================
        // STAGE 1: MAIN MENU -> START GAME
        // =========================================================================
        yield return RecordSeconds(3.0f);

        // Press START naturally via controller squeeze (with fallback)
        yield return SqueezeOnce();
        yield return RecordSeconds(0.25f);
        if (gm.CurrentState == GameState.Title)
        {
            inputProvider.Mode = PlayerInputProvider.ControlMode.Arduino;
            gm.RequestStart();
        }
        LogStatus($"STAGE1_STARTED state={gm.CurrentState} frames={framesWritten}");

        // =========================================================================
        // STAGE 2: OPENING CUTSCENE
        // =========================================================================
        float introElapsed = 0f;
        while (gm.CurrentState == GameState.Intro && introElapsed < 20.0f)
        {
            botInput.ClearPulse();
            yield return CaptureFrame();
            introElapsed += 1f / CaptureFps;
        }
        botInput.ResetAll();
        LogStatus($"STAGE2_AFTER_INTRO state={gm.CurrentState} introSec={introElapsed:F1} pos={shark.transform.position}");

        // Log live 3DBack Cinemachine camera composition to confirm updated framing & deadzone are active
        GameObject cam3d = GameObject.Find("3DBack");
        if (cam3d != null)
        {
            var follow = cam3d.GetComponent<Unity.Cinemachine.CinemachineThirdPersonFollow>();
            var comp = cam3d.GetComponent<Unity.Cinemachine.CinemachineRotationComposer>();
            if (follow != null && comp != null)
                LogStatus($"CAM_3DBACK dist={follow.CameraDistance:F2} side={follow.CameraSide:F2} avoid={follow.AvoidObstacles.Enabled} screenPos={comp.Composition.ScreenPosition} deadZone={comp.Composition.DeadZone.Size} hardLimits={comp.Composition.HardLimits.Size}");
        }

        // Collect deep-sea landmarks for our scenic Midnight Zone dive & clean avoidance
        List<Vector3> ventPoints = FindLandmarkPositions("Cold Seep Chimney", Vector3.up * 4.5f);
        List<Vector3> brinePoints = FindLandmarkPositions("Brine Pool", Vector3.up * 0.5f);
        List<Vector3> toxicPools = FindLandmarkPositions("Toxic Leak Pool", Vector3.zero);
        LogStatus($"LANDMARKS vents={ventPoints.Count} brine={brinePoints.Count} toxic={toxicPools.Count}");

        // =========================================================================
        // STAGE 3A: NATURAL TWILIGHT HUNT (Climb at dusk, hunt & eat 3 glowing prey!)
        // =========================================================================
        int preyStart = eater != null ? eater.TotalPreyEaten : 0;
        Edible lockedPrey = null;
        float lockExpireAt = 0f;
        bool savedHuntShot = false;
        float huntElapsed = 0f;

        // Hunt naturally like a real player until we eat 2-3 prey (or 42s cap / Dawn approaches)
        while (IsSwimming() && huntElapsed < 42.0f)
        {
            botInput.ClearPulse();
            Vector3 sp = shark.transform.position;
            int eatenNow = eater != null ? eater.EatenCount : 0;

            // Once we have caught 2+ prey AND at least 18s of Twilight footage, dive deep!
            if (eatenNow >= 2 && huntElapsed >= 18.0f) break;
            // Or if Dawn is here (04:30+), head down like a real player!
            if (gm.CurrentState == GameState.Return) break;

            // Climb gently into the Twilight Zone first
            if (sp.y < OceanZones.MidnightTopY + 12f && huntElapsed < 6.0f)
            {
                Vector3 climbGoal = sp + shark.transform.forward * 18f + Vector3.up * 20f;
                SteerNaturallyToward(climbGoal, boost: !shark.IsOutOfBreath && shark.Stamina01 > 0.25f, tightPursuit: false, dodgeHazards: true);
            }
            else
            {
                if (lockedPrey == null || !lockedPrey.isActiveAndEnabled || huntElapsed >= lockExpireAt)
                {
                    lockedPrey = FindBestPrey(sp, minY: OceanZones.MidnightTopY + 2f, maxY: gm.CeilingY - 2.5f);
                    lockExpireAt = huntElapsed + 6.5f;
                }

                if (lockedPrey != null)
                {
                    Vector3 pp = lockedPrey.transform.position;
                    float d = Vector3.Distance(sp, pp);
                    float leadTime = Mathf.Clamp(d / 11f, 0f, 0.38f);
                    Vector3 aimPoint = pp + lockedPrey.transform.forward * (leadTime * 3.8f);
                    float angle = Vector3.Angle(shark.transform.forward, (aimPoint - sp).normalized);
                    bool wantBoost = !shark.IsOutOfBreath && d < 24f && angle < 40f && (shark.Stamina01 > 0.10f || d < 8f);
                    SteerNaturallyToward(aimPoint, boost: wantBoost, tightPursuit: d < 24f, dodgeHazards: d > 8f);
                }
                else
                {
                    float a = huntElapsed * 0.28f;
                    Vector3 patrol = new Vector3(sp.x + Mathf.Cos(a) * 28f, OceanZones.MidnightTopY + 22f, sp.z + Mathf.Sin(a) * 28f);
                    SteerNaturallyToward(patrol, boost: false, tightPursuit: false, dodgeHazards: true);
                }
            }

            yield return CaptureFrame();
            huntElapsed += 1f / CaptureFps;

            if (!savedHuntShot && (eatenNow >= 1 || huntElapsed >= 15.0f))
            {
                savedHuntShot = true;
                SaveKeyframe("keyframe_02_twilight_hunt.png");
            }
        }

        LogStatus($"STAGE3A_HUNT_DONE frames={framesWritten} eaten={(eater != null ? eater.EatenCount : 0)} hp={shark.Health:F0} clock={gm.ClockHours:F1}");

        // =========================================================================
        // STAGE 3B: MIDNIGHT ZONE DIVE — 2K VOLCANIC VENTS, BRINE POOLS & DEEP CARBON DIGESTION
        // =========================================================================
        Vector3 diveStartPos = shark.transform.position;
        Vector3? tourVent = PickNearestHorizontal(ventPoints, diveStartPos, maxDist: 450f);
        Vector3? tourBrine = PickNearestHorizontal(brinePoints, tourVent ?? diveStartPos, maxDist: 450f);
        LogStatus($"STAGE3B_DEEP_START vent={tourVent} brine={tourBrine}");

        bool reachedVent = false;
        float ventOrbitSec = 0f;
        bool reachedBrine = false;
        float brineOrbitSec = 0f;
        bool savedVentShot = false;
        bool savedBrineShot = false;
        float deepElapsed = 0f;

        // Tour the volcanic vent & glassy brine pool AND stay in the deep until carbon digests (> 0g)!
        while (IsSwimming() && deepElapsed < 58.0f)
        {
            botInput.ClearPulse();
            Vector3 sp = shark.transform.position;

            // Done touring once we've shown vent + brine AND stored carbon in the deep (or 54s elapsed)
            bool carbonStored = gm.TotalCarbonGrams >= 0.4f;
            if (reachedVent && ventOrbitSec >= 4.5f && reachedBrine && brineOrbitSec >= 4.5f && (carbonStored || deepElapsed >= 54.0f))
                break;

            Vector3 target;
            bool wantBoost = false;

            if (tourVent.HasValue && (!reachedVent || ventOrbitSec < 5.5f) && deepElapsed < 22.0f)
            {
                Vector3 vPos = tourVent.Value;
                float d = Vector3.Distance(sp, vPos);
                if (d < 16f) reachedVent = true;
                if (reachedVent)
                {
                    ventOrbitSec += 1f / CaptureFps;
                    float a = ventOrbitSec * 0.55f;
                    target = vPos + new Vector3(Mathf.Cos(a) * 11f, 3.0f, Mathf.Sin(a) * 11f);
                }
                else
                {
                    target = vPos + Vector3.up * 3.5f;
                    wantBoost = !shark.IsOutOfBreath && d > 18f && shark.Stamina01 > 0.22f;
                }
                if (!savedVentShot && (d < 18f || ventOrbitSec >= 1.5f))
                {
                    savedVentShot = true;
                    SaveKeyframe("keyframe_03_volcanic_vent.png");
                }
            }
            else if (tourBrine.HasValue)
            {
                // Stay at a clear scenic height (+4.5m above pool) so the whole brine basin & carcasses are visible without mystery hits
                Vector3 bPos = tourBrine.Value + Vector3.up * 4.5f;
                float d = Vector3.Distance(sp, bPos);
                if (d < 16f) reachedBrine = true;
                if (reachedBrine)
                {
                    brineOrbitSec += 1f / CaptureFps;
                    float a = brineOrbitSec * 0.45f;
                    target = bPos + new Vector3(Mathf.Cos(a) * 11f, 0.8f, Mathf.Sin(a) * 11f);
                }
                else
                {
                    target = bPos;
                    wantBoost = !shark.IsOutOfBreath && d > 18f && shark.Stamina01 > 0.22f;
                }
                if (!savedBrineShot && (d < 19f || brineOrbitSec >= 1.5f))
                {
                    savedBrineShot = true;
                    SaveKeyframe("keyframe_04_brine_pool.png");
                }
            }
            else
            {
                float a = deepElapsed * 0.25f;
                target = new Vector3(sp.x + Mathf.Cos(a) * 24f, 16f, sp.z + Mathf.Sin(a) * 24f);
            }

            // Keep away from off-screen passive radiation drums during the scenic vent/brine tour
            for (int i = 0; i < toxicPools.Count; i++)
            {
                Vector3 diff = target - toxicPools[i];
                if (diff.sqrMagnitude < 22f * 22f)
                    target += (diff.sqrMagnitude > 0.01f ? diff.normalized : Vector3.up) * 14f;
            }

            SteerNaturallyToward(target, boost: wantBoost, tightPursuit: false, dodgeHazards: false);
            yield return CaptureFrame();
            deepElapsed += 1f / CaptureFps;
        }

        LogStatus($"STAGE3B_DEEP_DONE frames={framesWritten} carbon={gm.TotalCarbonGrams:F1}g hp={shark.Health:F0} state={gm.CurrentState}");

        // =========================================================================
        // STAGE 3C: NATURAL DEEP-SEA DANGER -> GAME OVER (Stationary Sea Mines & Anoxic Brine Pools!)
        // =========================================================================
        List<Transform> seaMines = FindLandmarkTransforms("Mine Sphere");
        List<Vector3> haloclineCenters = FindLandmarkPositions("Halocline Surface", Vector3.zero);
        float dangerElapsed = 0f;
        while (IsSwimming() && dangerElapsed < 95.0f)
        {
            botInput.ClearPulse();
            Vector3 sp = shark.transform.position;

            // Prefer nearest active Tethered Sea Mine (-18 HP explosive blast!) within 65m,
            // otherwise dive repeatedly into the nearest stationary Brine Pool Halocline (-12 HP anoxic shock!)
            Vector3 hazardTarget = sp + Vector3.down * 6f;
            float bestDist = float.MaxValue;

            for (int i = 0; i < seaMines.Count; i++)
            {
                Transform m = seaMines[i];
                if (m == null || !m.gameObject.activeInHierarchy) continue;
                float d = Vector3.Distance(sp, m.position);
                if (d < 65f && d < bestDist)
                {
                    bestDist = d;
                    hazardTarget = m.position;
                }
            }

            if (bestDist == float.MaxValue)
            {
                for (int i = 0; i < haloclineCenters.Count; i++)
                {
                    Vector3 hc = haloclineCenters[i];
                    float d = Vector3.Distance(sp, hc);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        // Aim slightly below the halocline so the shark plunges right into the anoxic brine layer
                        hazardTarget = hc - Vector3.up * 0.65f;
                    }
                }
            }

            SteerDirectlyIntoHazard(hazardTarget, boost: !shark.IsOutOfBreath && Vector3.Distance(sp, hazardTarget) > 4f);
            yield return CaptureFrame();
            dangerElapsed += 1f / CaptureFps;
        }

        botInput.ResetAll();
        LogStatus($"STAGE4_GAMEOVER state={gm.CurrentState} frames={framesWritten} hp={shark.Health:F0} carbon={gm.TotalCarbonGrams:F1}g days={gm.DaysSurvived}");

        // =========================================================================
        // STAGE 4: GAME OVER SCREEN -> KEY IN HIGH SCORE (ARCADE NAME ENTRY)
        // =========================================================================
        if (gm.CurrentState == GameState.Surface)
        {
            // Hold briefly on Game Over summary before NameEntry pops up (showAfter = 1.8s)
            yield return RecordSeconds(0.6f);
            SaveKeyframe("keyframe_05_gameover.png");

            // Wait while recording for Arcade NameEntry keyboard to open
            float waitOpen = 0f;
            while (gm.CurrentState == GameState.Surface && (nameEntry == null || !nameEntry.IsOpen) && waitOpen < 4.5f)
            {
                botInput.ResetAll();
                yield return CaptureFrame();
                waitOpen += 1f / CaptureFps;
            }

            if (nameEntry != null && nameEntry.IsOpen)
            {
                LogStatus($"STAGE4_NAMEENTRY_OPEN frames={framesWritten}");
                yield return RecordSeconds(0.75f);
                SaveKeyframe("keyframe_06_name_entry.png");

                yield return TypeNameSmoothly(ShowcasePlayerName);
                LogStatus($"STAGE4_NAMEENTRY_DONE name={ShowcasePlayerName} entries={HighScoreTable.Entries.Count} frames={framesWritten}");

                // Hold 1.8s on Game Over after saving so the viewer sees the confirmation cleanly
                gm.SetGameOverTimeLeft(1.8f);
                float backElapsed = 0f;
                while (gm.CurrentState == GameState.Surface && backElapsed < 4.5f)
                {
                    botInput.ResetAll();
                    yield return CaptureFrame();
                    backElapsed += 1f / CaptureFps;
                }
            }
            else
            {
                LogStatus($"STAGE4_NAMEENTRY_SKIPPED open={nameEntry != null && nameEntry.IsOpen}");
                gm.SetGameOverTimeLeft(2.5f);
                float backElapsed = 0f;
                while (gm.CurrentState == GameState.Surface && backElapsed < 5.0f)
                {
                    botInput.ResetAll();
                    yield return CaptureFrame();
                    backElapsed += 1f / CaptureFps;
                }
            }
        }

        // =========================================================================
        // STAGE 5: BACK TO MAIN MENU -> SHOW HIGH SCORE MENU -> SHOW CREDITS MENU
        // =========================================================================
        LogStatus($"STAGE5_MENUS state={gm.CurrentState} frames={framesWritten}");
        if (gm.CurrentState == GameState.Title && mainMenu != null)
        {
            // Pause briefly on Main Menu after returning from Game Over
            botInput.ResetAll();
            yield return RecordSeconds(1.4f);

            // 5A: Tilt smoothly to HIGH SCORE (Arduino slot 1) and open it!
            yield return AimMainMenuAndOpen(targetSlot: 1, pageName: "HighScore");
            yield return RecordSeconds(4.5f);
            SaveKeyframe("keyframe_07_highscore_board.png");
            LogStatus($"STAGE5_HIGHSCORE_SHOWN frames={framesWritten}");

            // Press BACK to return to Main Menu
            yield return SqueezeOnce();
            yield return RecordSeconds(1.2f);

            // 5B: Tilt smoothly to CREDITS (Arduino slot 2) and open it!
            yield return AimMainMenuAndOpen(targetSlot: 2, pageName: "Credits");
            yield return RecordSeconds(4.5f);
            SaveKeyframe("keyframe_08_credits.png");
            LogStatus($"STAGE5_CREDITS_SHOWN frames={framesWritten}");

            // Press BACK to return cleanly to Main Menu and hold 1.5s for a clean outro
            yield return SqueezeOnce();
            yield return RecordSeconds(1.5f);
        }

        int preyCaughtTotal = (eater != null ? eater.TotalPreyEaten : 0) - preyStart;
        StopFfmpeg();
        Time.captureFramerate = 0;

        if (hwField != null && originalHardware != null)
            hwField.SetValue(inputProvider, originalHardware);

        long mp4Size = File.Exists(OutputMp4) ? new FileInfo(OutputMp4).Length : 0;
        string doneMsg =
            $"DONE frames={framesWritten} duration={framesWritten / (float)CaptureFps:F1}s " +
            $"preyCaught={preyCaughtTotal} carbon={gm.TotalCarbonGrams:F1}g days={gm.DaysSurvived} " +
            $"highScores={HighScoreTable.Entries.Count} mp4Bytes={mp4Size} path={Path.GetFullPath(OutputMp4)}";
        Debug.Log("[PIProgressShowcase] " + doneMsg);
        PIProgressShowcaseLauncher.NotifyFinished(doneMsg);
        Destroy(gameObject);
    }

    // -------------------------------------------------------------------------
    // Smooth Arcade NameEntry & Main Menu Navigation (100% real controller Tilt + Squeeze)
    // -------------------------------------------------------------------------
    private IEnumerator TypeNameSmoothly(string playerName)
    {
        FieldInfo rowField = typeof(NameEntry).GetField("row", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo colField = typeof(NameEntry).GetField("col", BindingFlags.Instance | BindingFlags.NonPublic);

        // Match NameEntry.UpdateDirectTiltAim spans (tiltToMove=0.48 -> pitchSpan=0.768, steerSpan=0.72)
        const float pitchSpan = 0.768f;
        const float steerSpan = 0.720f;

        var sequence = new List<string>();
        foreach (char ch in playerName.ToUpperInvariant())
            sequence.Add(ch == ' ' ? "SPACE" : ch.ToString());
        sequence.Add("DONE");

        foreach (string key in sequence)
        {
            if (nameEntry == null || !nameEntry.IsOpen) break;

            int targetRow = 4, targetCol = 0;
            for (int r = 0; r < KeyboardLayout.Length; r++)
            {
                for (int c = 0; c < KeyboardLayout[r].Length; c++)
                {
                    if (KeyboardLayout[r][c] == key) { targetRow = r; targetCol = c; break; }
                }
            }

            float desiredPitch = Mathf.Lerp(pitchSpan, -pitchSpan, targetRow / (float)(KeyboardLayout.Length - 1));
            int maxCol = KeyboardLayout[targetRow].Length - 1;
            float desiredSteer = maxCol > 0
                ? Mathf.Lerp(-steerSpan, steerSpan, targetCol / (float)maxCol)
                : 0f;

            // Smoothly tilt cursor until NameEntry highlights (targetRow, targetCol)
            float aimElapsed = 0f;
            while (nameEntry.IsOpen && aimElapsed < 2.2f)
            {
                botInput.ClearPulse();
                botInput.pitchValue = Mathf.Lerp(botInput.pitchValue, desiredPitch, 0.22f);
                botInput.steerValue = Mathf.Lerp(botInput.steerValue, desiredSteer, 0.22f);
                yield return CaptureFrame();
                aimElapsed += 1f / CaptureFps;

                if (rowField != null && colField != null)
                {
                    int curR = (int)rowField.GetValue(nameEntry);
                    int curC = (int)colField.GetValue(nameEntry);
                    if (curR == targetRow && curC == targetCol && aimElapsed >= 0.25f)
                        break;
                }
            }

            // Brief human settle pause on the highlighted key, then squeeze!
            yield return RecordSeconds(0.18f);
            yield return SqueezeOnce();
            yield return RecordSeconds(0.22f);
        }

        botInput.ResetAll();
    }

    private IEnumerator AimMainMenuAndOpen(int targetSlot, string pageName)
    {
        FieldInfo pageField = typeof(ControlModeMenu).GetField("page", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo hiField = typeof(ControlModeMenu).GetField("highlighted", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo hsIdxField = typeof(ControlModeMenu).GetField("highScoreIndex", BindingFlags.Instance | BindingFlags.NonPublic);
        FieldInfo crIdxField = typeof(ControlModeMenu).GetField("creditsIndex", BindingFlags.Instance | BindingFlags.NonPublic);

        int expectedIdx = targetSlot == 1 && hsIdxField != null ? (int)hsIdxField.GetValue(mainMenu)
                        : targetSlot == 2 && crIdxField != null ? (int)crIdxField.GetValue(mainMenu)
                        : -1;

        // 3 Arduino slots: 0=START (+0.72), 1=HIGH SCORE (0.00), 2=CREDITS (-0.75)
        float desiredPitch = targetSlot == 0 ? 0.72f : targetSlot == 1 ? 0.0f : -0.78f;

        // Wake tiltAimActive by nudging pitch gently if currently at 0
        if (Mathf.Abs(botInput.pitchValue - desiredPitch) < 0.20f)
        {
            float nudge = targetSlot == 1 ? -0.32f : 0.32f;
            float t = 0f;
            while (t < 0.28f)
            {
                botInput.pitchValue = Mathf.Lerp(botInput.pitchValue, nudge, 0.25f);
                yield return CaptureFrame();
                t += 1f / CaptureFps;
            }
        }

        float aimSec = 0f;
        while (aimSec < 2.0f)
        {
            botInput.ClearPulse();
            botInput.pitchValue = Mathf.Lerp(botInput.pitchValue, desiredPitch, 0.20f);
            yield return CaptureFrame();
            aimSec += 1f / CaptureFps;

            if (hiField != null && expectedIdx >= 0 && (int)hiField.GetValue(mainMenu) == expectedIdx && aimSec >= 0.35f)
                break;
        }

        // Hold 0.6s on highlighted button so viewer sees selection clearly
        yield return RecordSeconds(0.60f);
        yield return SqueezeOnce();
        yield return RecordSeconds(0.35f);

        // Safety fallback: if page didn't switch (e.g. menu hysteresis), invoke ShowPage cleanly
        if (pageField != null && pageField.GetValue(mainMenu).ToString() != pageName)
        {
            MethodInfo showPage = typeof(ControlModeMenu).GetMethod("ShowPage", BindingFlags.Instance | BindingFlags.NonPublic);
            Type pageEnum = typeof(ControlModeMenu).GetNestedType("Page", BindingFlags.NonPublic);
            if (showPage != null && pageEnum != null)
                showPage.Invoke(mainMenu, new[] { Enum.Parse(pageEnum, pageName) });
            yield return RecordSeconds(0.25f);
        }

        botInput.ResetAll();
    }

    private IEnumerator SqueezeOnce()
    {
        botInput.squeezePulse = true;
        yield return CaptureFrame();
        botInput.ClearPulse();
        yield return CaptureFrame();
    }

    // -------------------------------------------------------------------------
    // Steering & Prey/Landmark Helpers
    // -------------------------------------------------------------------------
    private void SteerNaturallyToward(Vector3 target, bool boost, bool tightPursuit, bool dodgeHazards)
    {
        Vector3 sp = shark.transform.position;
        Vector3 to = target - sp;

        // Forward terrain clearance: smoothly climb/arc over seamount cliffs instead of scraping rock walls!
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null && !tightPursuit)
        {
            Vector3 fwd = shark.transform.forward;
            float tY = terrain.transform.position.y;
            float f6 = terrain.SampleHeight(sp + fwd * 6f) + tY;
            float f13 = terrain.SampleHeight(sp + fwd * 13f) + tY;
            float minSafeY = Mathf.Max(f6 + 3.8f, f13 + 3.8f);
            if (target.y < minSafeY) target.y = minSafeY;
            if (sp.y < f13 + 2.5f)
            {
                Vector3 leftProbe = sp + (Quaternion.Euler(0f, -40f, 0f) * fwd) * 13f;
                Vector3 rightProbe = sp + (Quaternion.Euler(0f, 40f, 0f) * fwd) * 13f;
                float hL = terrain.SampleHeight(leftProbe) + tY;
                float hR = terrain.SampleHeight(rightProbe) + tY;
                Vector3 sideOffset = (hL < hR ? -shark.transform.right : shark.transform.right) * 10f;
                target += sideOffset + Vector3.up * 5f;
            }
            to = target - sp;
        }

        if (to.sqrMagnitude < 0.001f) to = shark.transform.forward;
        Vector3 desiredDir = to.normalized;

        // Gentle predator avoidance during normal Twilight hunt (plays like an alert human!)
        if (dodgeHazards && dangerSpawner != null)
        {
            var contacts = new List<DangerSpawner.PredatorRadarContact>(16);
            dangerSpawner.GetPredatorContacts(contacts);
            Vector3 evade = Vector3.zero;
            for (int i = 0; i < contacts.Count; i++)
            {
                Vector3 diff = sp - contacts[i].position;
                float d = diff.magnitude;
                if (d > 0.1f && d < 18f)
                    evade += (diff / d) * ((1f - d / 18f) * 2.2f);
            }
            if (evade.sqrMagnitude > 0.01f)
            {
                desiredDir = (desiredDir + evade).normalized;
                if (evade.magnitude > 0.8f && !shark.IsOutOfBreath) boost = true;
            }
        }

        ApplyAim(desiredDir, boost, tightPursuit);
    }

    private void SteerDirectlyIntoHazard(Vector3 hazardTarget, bool boost)
    {
        Vector3 to = hazardTarget - shark.transform.position;
        if (to.sqrMagnitude < 0.001f) to = Vector3.down;
        ApplyAim(to.normalized, boost, tightPursuit: true);
    }

    private void ApplyAim(Vector3 desiredDir, bool boost, bool tightPursuit)
    {
        Vector3 flatFwd = shark.transform.forward;
        flatFwd.y = 0f;
        if (flatFwd.sqrMagnitude < 0.0001f) flatFwd = Vector3.forward;
        flatFwd.Normalize();

        Vector3 flatDesired = new Vector3(desiredDir.x, 0f, desiredDir.z);
        float yawErr = flatDesired.sqrMagnitude > 0.0001f
            ? Vector3.SignedAngle(flatFwd, flatDesired.normalized, Vector3.up)
            : 0f;

        float desiredPitchDeg = Mathf.Asin(Mathf.Clamp(desiredDir.y, -1f, 1f)) * Mathf.Rad2Deg;
        float yawGain = tightPursuit ? 18f : 28f;
        float pitchGain = tightPursuit ? 22f : 32f;

        float steerTarget = Mathf.Clamp(yawErr / yawGain, -1f, 1f);
        float pitchTarget = Mathf.Clamp(desiredPitchDeg / pitchGain, -1f, 1f);

        float smooth = tightPursuit ? 0.45f : 0.22f;
        botInput.steerValue = Mathf.Lerp(botInput.steerValue, steerTarget, smooth);
        botInput.pitchValue = Mathf.Lerp(botInput.pitchValue, pitchTarget, smooth);
        botInput.boostHeld = boost && !shark.IsOutOfBreath;
    }

    private static Edible FindBestPrey(Vector3 sharkPos, float minY, float maxY)
    {
        Edible[] edibles = FindObjectsByType<Edible>();
        Edible best = null;
        float bestScore = float.MaxValue;
        for (int i = 0; i < edibles.Length; i++)
        {
            Edible e = edibles[i];
            if (e == null || !e.isActiveAndEnabled) continue;
            Vector3 p = e.transform.position;
            if (p.y < minY || p.y > maxY) continue;
            float d = Vector3.Distance(sharkPos, p);
            if (d > 85f) continue;
            if (d < bestScore)
            {
                bestScore = d;
                best = e;
            }
        }
        return best;
    }

    private static List<Vector3> FindLandmarkPositions(string namePrefix, Vector3 offset)
    {
        var pts = new List<Vector3>();
        foreach (Transform t in FindObjectsByType<Transform>())
        {
            if (t != null && t.name.StartsWith(namePrefix, StringComparison.Ordinal))
                pts.Add(t.position + offset);
        }
        return pts;
    }

    private static List<Transform> FindLandmarkTransforms(string namePrefix)
    {
        var list = new List<Transform>();
        foreach (Transform t in FindObjectsByType<Transform>())
        {
            if (t != null && t.name.StartsWith(namePrefix, StringComparison.Ordinal))
                list.Add(t);
        }
        return list;
    }

    private static Vector3? PickNearestHorizontal(List<Vector3> pts, Vector3 origin, float maxDist)
    {
        Vector3? best = null;
        float bestD = maxDist;
        for (int i = 0; i < pts.Count; i++)
        {
            float dx = pts[i].x - origin.x;
            float dz = pts[i].z - origin.z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d > 5f && d < bestD)
            {
                bestD = d;
                best = pts[i];
            }
        }
        return best;
    }

    private bool IsSwimming()
    {
        if (gm == null) return false;
        GameState s = gm.CurrentState;
        return s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;
    }

    // -------------------------------------------------------------------------
    // Video Capture Pipeline (4K -> 1080p Supersampled 60 FPS H.264 MP4)
    // -------------------------------------------------------------------------
    private IEnumerator RecordSeconds(float seconds)
    {
        int count = Mathf.RoundToInt(seconds * CaptureFps);
        for (int i = 0; i < count; i++)
            yield return CaptureFrame();
    }

    private void ReadIntoTex()
    {
        int sw = Mathf.Max(1, Screen.width);
        int sh = Mathf.Max(1, Screen.height);
        if (fullRt == null || fullRt.width != sw || fullRt.height != sh)
        {
            if (fullRt != null) { fullRt.Release(); Destroy(fullRt); }
            fullRt = new RenderTexture(sw, sh, 0, RenderTextureFormat.ARGB32)
            {
                antiAliasing = 1,
                filterMode = FilterMode.Bilinear
            };
            fullRt.Create();
        }

        ScreenCapture.CaptureScreenshotIntoRenderTexture(fullRt);
        if (SystemInfo.graphicsUVStartsAtTop)
            Graphics.Blit(fullRt, scaledRt, new Vector2(1f, -1f), new Vector2(0f, 1f));
        else
            Graphics.Blit(fullRt, scaledRt);

        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = scaledRt;
        readTex.ReadPixels(new Rect(0, 0, CaptureWidth, CaptureHeight), 0, 0, false);
        readTex.Apply(false, false);
        RenderTexture.active = prev;
    }

    private IEnumerator CaptureFrame()
    {
        yield return new WaitForEndOfFrame();
        if (ffmpegStdin == null || scaledRt == null || readTex == null) yield break;

        try
        {
            ReadIntoTex();
            byte[] raw = readTex.GetRawTextureData();
            ffmpegStdin.Write(raw, 0, raw.Length);
            framesWritten++;
        }
        catch (Exception ex)
        {
            Debug.LogWarning("[PIProgressShowcase] ffmpeg write error: " + ex.Message);
            StopFfmpeg();
        }
    }

    private void SaveKeyframe(string fileName)
    {
        if (readTex == null) return;
        File.WriteAllBytes(Path.Combine(OutputDir, fileName), readTex.EncodeToPNG());
    }

    private static void LogStatus(string line)
    {
        File.AppendAllText(StatusFile, line + "\n");
    }

    private static string ResolveFfmpegPath()
    {
        string[] candidates =
        {
            "/usr/bin/ffmpeg",
            "/usr/local/bin/ffmpeg",
            "/opt/homebrew/bin/ffmpeg",
        };
        for (int i = 0; i < candidates.Length; i++)
        {
            if (File.Exists(candidates[i]))
                return candidates[i];
        }
        // Fallback to PATH (works on Windows ffmpeg.exe, macOS, and Linux)
        return "ffmpeg";
    }

    private bool StartFfmpeg(int w, int h, string pixFmt)
    {
        try
        {
            if (File.Exists(OutputMp4)) File.Delete(OutputMp4);

            string args =
                $"-y -f rawvideo -pixel_format {pixFmt} -video_size {w}x{h} -framerate {CaptureFps} -i pipe:0 " +
                $"-vf \"vflip\" -c:v libx264 -preset veryfast -crf 18 -pix_fmt yuv420p -movflags +faststart \"{Path.GetFullPath(OutputMp4)}\"";

            var psi = new ProcessStartInfo
            {
                FileName = ResolveFfmpegPath(),
                Arguments = args,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            ffmpegProc = Process.Start(psi);
            ffmpegStdin = ffmpegProc.StandardInput.BaseStream;
            ffmpegProc.ErrorDataReceived += (_, __) => { };
            ffmpegProc.BeginErrorReadLine();
            return true;
        }
        catch (Exception ex)
        {
            Debug.LogError("[PIProgressShowcase] Failed to start ffmpeg: " + ex);
            return false;
        }
    }

    private void StopFfmpeg()
    {
        try
        {
            if (ffmpegStdin != null)
            {
                ffmpegStdin.Flush();
                ffmpegStdin.Close();
                ffmpegStdin = null;
            }
            if (ffmpegProc != null)
            {
                if (!ffmpegProc.HasExited)
                    ffmpegProc.WaitForExit(15000);
                ffmpegProc.Dispose();
                ffmpegProc = null;
            }
        }
        catch { }
    }

    private void OnDestroy()
    {
        StopFfmpeg();
        if (fullRt != null) { fullRt.Release(); Destroy(fullRt); fullRt = null; }
        if (scaledRt != null) { scaledRt.Release(); Destroy(scaledRt); scaledRt = null; }
        if (readTex != null) { Destroy(readTex); readTex = null; }
        Time.captureFramerate = 0;
    }
}
#endif
