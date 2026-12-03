using System;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityRhi;
using UnityRhi.Dlss.Urp;

/// <summary>
/// Cross-platform automatic hardware detection and adaptive visual quality controller.
/// Detects at startup:
///   - Operating System : Windows, macOS, Linux
///   - Graphics API     : Direct3D 12, Direct3D 11, Vulkan, Metal, OpenGL Core
///   - GPU Vendor & Tier: NVIDIA (RTX 50/40/30/20, GTX), AMD (Radeon RX 9000/7000/6000/5000, iGPU),
///                        Apple Silicon (M4/M3/M2/M1), Intel (Arc, Iris Xe, UHD), or generic VRAM fallback
///   - Ray Tracing      : Hardware Inline Ray Tracing (DXR 1.1 / Vulkan Ray Query / Metal RT) when supported,
///                        with seamless Screen-Space Contact AO & Wet Bounce fallback when unsupported
///   - Upscaling / AI   : NVIDIA DLSS 5 Neural Rendering & DLSS Frame Generation (Windows D3D12 + RTX),
///                        AMD FidelityFX Super Resolution 1.0 (FSR) on AMD / fallback GPUs,
///                        Unity 6 Spatial-Temporal Post-Processing (STP) on Metal / Vulkan / Intel / Linux NVIDIA
///
/// Includes a live dynamic FPS guardrail (keeps museum exhibits >= 60 FPS) and F8 staff cycling toast.
/// </summary>
public sealed class AdaptiveGraphicsProfile : MonoBehaviour
{
    public enum OperatingPlatform { Windows, macOS, Linux, Other }
    public enum GpuVendor { Nvidia, Amd, Apple, Intel, Unknown }
    public enum VisualQualityTier { Performance = 0, Balanced = 1, High = 2, Ultra = 3 }
    public enum RayTracingMode { Off = 0, ScreenSpaceFallback = 1, HardwareRayTracing = 2 }
    public enum UpscalerMode { Native = 0, UnityStp = 1, AmdFsr = 2, NvidiaDlss5 = 3 }

    public struct ProfileSettings
    {
        public VisualQualityTier tier;
        public float renderScale;
        public float shadowDistance;
        public int shadowCascades;
        public int godRayCount;
        public bool highQualityBloom;
        public float lodDistanceMultiplier;
        public RayTracingMode rayTracingMode;
        public float rtAoStrength;
        public float rtReflectionStrength;
        public UpscalerMode upscalerMode;
        public bool dlssNrActive;
        public bool dlssFrameGenActive;
    }

    public static AdaptiveGraphicsProfile Instance { get; private set; }

    public static OperatingPlatform DetectedOS { get; private set; }
    public static GraphicsDeviceType DetectedApi { get; private set; }
    public static GpuVendor DetectedVendor { get; private set; }
    public static string DetectedGpuName { get; private set; } = "Unknown GPU";
    public static int DetectedVramMb { get; private set; }
    public static bool HardwareRayTracingSupported { get; private set; }
    public static bool DlssNrHardwareAvailable { get; private set; }
    public static bool DlssFrameGenHardwareAvailable { get; private set; }

    public static VisualQualityTier AutoDetectedTier { get; private set; } = VisualQualityTier.High;
    public static ProfileSettings ActiveSettings { get; private set; } = BuildDefaultSettings();

    // Fast static accessors for render features and gameplay LOD systems
    public static VisualQualityTier CurrentTier => ActiveSettings.tier;
    public static int GodRayCount => ActiveSettings.godRayCount;
    public static bool HighQualityBloom => ActiveSettings.highQualityBloom;
    public static float LodDistanceMultiplier => ActiveSettings.lodDistanceMultiplier;
    public static RayTracingMode ActiveRayTracingMode => ActiveSettings.rayTracingMode;
    public static float RtAoStrength => ActiveSettings.rtAoStrength;
    public static float RtReflectionStrength => ActiveSettings.rtReflectionStrength;
    public static bool UseHardwareRayTracing => ActiveSettings.rayTracingMode == RayTracingMode.HardwareRayTracing;
    public static bool UseScreenSpaceRtFallback => ActiveSettings.rayTracingMode == RayTracingMode.ScreenSpaceFallback;

    private bool manualOverride;
    private VisualQualityTier currentTier;
    private Volume dlssVolume;
    private VolumeProfile dlssVolumeProfile;
    private DlssNrVolume dlssNrOverride;

    // Dynamic FPS guardrail (protects museum 60 FPS floor without oscillating)
    private float smoothedFps = 60f;
    private float lowFpsAccumSeconds;
    private float startupGraceSeconds = 8f;
    private bool guardrailSteppedDown;

    // Optional F8 staff toast (never shown during normal gameplay)
    private float toastTimer;
    private string toastText = string.Empty;
    private GUIStyle toastStyle;

    private static ProfileSettings BuildDefaultSettings() => new ProfileSettings
    {
        tier = VisualQualityTier.High,
        renderScale = 1.0f,
        shadowDistance = 68f,
        shadowCascades = 4,
        godRayCount = 10,
        highQualityBloom = false,
        lodDistanceMultiplier = 1.0f,
        rayTracingMode = RayTracingMode.ScreenSpaceFallback,
        rtAoStrength = 0.65f,
        rtReflectionStrength = 0.75f,
        upscalerMode = UpscalerMode.Native,
        dlssNrActive = false,
        dlssFrameGenActive = false,
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        EnsureExists();
    }

    public static AdaptiveGraphicsProfile EnsureExists()
    {
        if (Instance != null) return Instance;
        var existing = FindAnyObjectByType<AdaptiveGraphicsProfile>();
        if (existing != null)
        {
            Instance = existing;
            return existing;
        }
        var go = new GameObject("AdaptiveGraphicsProfile");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<AdaptiveGraphicsProfile>();
        return Instance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;

        DetectHardware();
        SetupDlssVolume();
        ApplyTier(AutoDetectedTier, isAuto: true);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (dlssVolumeProfile != null) Destroy(dlssVolumeProfile);
        if (dlssVolume != null) Destroy(dlssVolume.gameObject);
    }

    private void DetectHardware()
    {
        DetectedOS = DetectOperatingPlatform();
        DetectedApi = SystemInfo.graphicsDeviceType;
        DetectedGpuName = string.IsNullOrWhiteSpace(SystemInfo.graphicsDeviceName)
            ? "Unknown GPU"
            : SystemInfo.graphicsDeviceName.Trim();
        DetectedVramMb = Mathf.Max(0, SystemInfo.graphicsMemorySize);
        DetectedVendor = DetectGpuVendor(DetectedGpuName, SystemInfo.graphicsDeviceVendor);

        // Hardware Inline Ray Tracing (RayQuery) works across DX12 (RTX/RDNA2+/Arc),
        // Vulkan (RTX/RDNA2+), and Metal 3.1+ (Apple M3/M4) without needing custom hit shaders.
        HardwareRayTracingSupported = SystemInfo.supportsInlineRayTracing;

        // DLSS 5 Neural Rendering & Frame Generation require Windows D3D12 + NVIDIA RTX + NGX
        bool isWinD3D12Nvidia = DetectedOS == OperatingPlatform.Windows &&
                                DetectedApi == GraphicsDeviceType.Direct3D12 &&
                                DetectedVendor == GpuVendor.Nvidia;
        DlssNrHardwareAvailable = isWinD3D12Nvidia && RhiCore.IsD3D12Active && RhiCore.IsDlssNrAvailable;
        DlssFrameGenHardwareAvailable = isWinD3D12Nvidia && !Application.isEditor &&
                                        RhiCore.IsD3D12Active && RhiCore.IsNgxFrameGenerationAvailable;

        AutoDetectedTier = ClassifyTier(DetectedVendor, DetectedGpuName, DetectedVramMb, HardwareRayTracingSupported);
    }

    private static OperatingPlatform DetectOperatingPlatform()
    {
        switch (Application.platform)
        {
            case RuntimePlatform.WindowsPlayer:
            case RuntimePlatform.WindowsEditor:
                return OperatingPlatform.Windows;
            case RuntimePlatform.OSXPlayer:
            case RuntimePlatform.OSXEditor:
                return OperatingPlatform.macOS;
            case RuntimePlatform.LinuxPlayer:
            case RuntimePlatform.LinuxEditor:
                return OperatingPlatform.Linux;
            default:
                return OperatingPlatform.Other;
        }
    }

    private static GpuVendor DetectGpuVendor(string gpuName, string vendorName)
    {
        string combined = $"{gpuName} {vendorName}".ToUpperInvariant();
        if (combined.Contains("NVIDIA") || combined.Contains("GEFORCE") || combined.Contains("RTX") || combined.Contains("GTX") || combined.Contains("QUADRO"))
            return GpuVendor.Nvidia;
        if (combined.Contains("AMD") || combined.Contains("RADEON") || combined.Contains("ATI"))
            return GpuVendor.Amd;
        if (combined.Contains("APPLE"))
            return GpuVendor.Apple;
        if (combined.Contains("INTEL") || combined.Contains("ARC") || combined.Contains("IRIS") || combined.Contains("UHD"))
            return GpuVendor.Intel;
        return GpuVendor.Unknown;
    }

    private static VisualQualityTier ClassifyTier(GpuVendor vendor, string gpuName, int vramMb, bool hwRt)
    {
        string upper = gpuName.ToUpperInvariant();

        // Integrated / software renderer quick checks
        if (upper.Contains("LLVMPIPE") || upper.Contains("SWIFTSHADER") || upper.Contains("MICROSOFT BASIC") ||
            upper.Contains("UHD GRAPHICS") || upper.Contains("HD GRAPHICS"))
            return VisualQualityTier.Performance;

        switch (vendor)
        {
            case GpuVendor.Nvidia:
            {
                // Parse RTX / GTX model numbers (e.g. RTX 5090, RTX 4090 Laptop, RTX 3070 Ti, GTX 1660)
                Match rtx = Regex.Match(upper, @"RTX\s*(?:A?\s*)?(\d{4})");
                if (rtx.Success && int.TryParse(rtx.Groups[1].Value, out int model))
                {
                    // Flagship & Enthusiast: RTX 5090/5080/5070 Ti, RTX 4090/4080, RTX 3090
                    if (model >= 5080 || model == 4090 || model == 4080 || model == 3090)
                        return VisualQualityTier.Ultra;
                    // High-End: RTX 5070/5060, RTX 4070/4060 Ti, RTX 3080/3070 Ti/3070, RTX 2080 Ti
                    if (model >= 4070 || model == 3080 || model == 3070 || (model == 4060 && upper.Contains("TI")) ||
                        (model == 2080 && upper.Contains("TI")))
                        return VisualQualityTier.High;
                    // Mid-range RTX: RTX 4060/4050, RTX 3060/3050, RTX 2070/2060
                    return VisualQualityTier.Balanced;
                }
                if (upper.Contains("GTX"))
                    return vramMb >= 6000 ? VisualQualityTier.Balanced : VisualQualityTier.Performance;
                break;
            }

            case GpuVendor.Amd:
            {
                Match rx = Regex.Match(upper, @"RX\s*(\d{4})");
                if (rx.Success && int.TryParse(rx.Groups[1].Value, out int model))
                {
                    // Enthusiast RDNA3/4: RX 9070 XT, RX 7900 XTX/XT, RX 6950/6900 XT
                    if (model >= 9070 || model >= 7900 || model >= 6900)
                        return VisualQualityTier.Ultra;
                    // High: RX 7800/7700 XT, RX 6800/6700 XT
                    if (model >= 7700 || (model >= 6700 && model < 7000))
                        return VisualQualityTier.High;
                    // Mid-range: RX 7600, RX 6600, RX 5700/5600
                    if (model >= 5600)
                        return VisualQualityTier.Balanced;
                }
                // Integrated Radeon Graphics (APU)
                if (upper.Contains("RADEON(TM) GRAPHICS") || upper.Contains("VEGA") || vramMb < 4000)
                    return VisualQualityTier.Performance;
                break;
            }

            case GpuVendor.Apple:
            {
                if (upper.Contains("ULTRA") || upper.Contains("MAX"))
                    return VisualQualityTier.Ultra;
                if (upper.Contains("PRO") || upper.Contains("M4") || upper.Contains("M3"))
                    return VisualQualityTier.High;
                return VisualQualityTier.Balanced; // M1 / M2 base
            }

            case GpuVendor.Intel:
            {
                if (upper.Contains("ARC"))
                    return (upper.Contains("B580") || upper.Contains("A770") || upper.Contains("A750") || vramMb >= 7500)
                        ? VisualQualityTier.High
                        : VisualQualityTier.Balanced;
                return VisualQualityTier.Performance; // Iris Xe / UHD
            }
        }

        // Generic VRAM + Ray Tracing fallback for workstation/unknown cards
        if (vramMb >= 15000 && hwRt) return VisualQualityTier.Ultra;
        if (vramMb >= 7500) return VisualQualityTier.High;
        if (vramMb >= 3800) return VisualQualityTier.Balanced;
        return VisualQualityTier.Performance;
    }

    private void SetupDlssVolume()
    {
        var go = new GameObject("DLSS5_AdaptiveVolume");
        go.transform.SetParent(transform, false);
        dlssVolume = go.AddComponent<Volume>();
        dlssVolume.isGlobal = true;
        dlssVolume.priority = 55f;

        dlssVolumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        dlssVolumeProfile.name = "DLSS5_RuntimeAdaptiveProfile";
        dlssNrOverride = dlssVolumeProfile.Add<DlssNrVolume>(overrides: true);
        dlssNrOverride.enabled.Override(false);
        dlssNrOverride.intensity.Override(0.85f);
        dlssNrOverride.localToneStrength.Override(0.82f);
        dlssNrOverride.localStructureStrength.Override(1.05f);
        dlssNrOverride.useAutoMask.Override(true);
        dlssNrOverride.uiCorrection.Override(true);
        dlssVolume.sharedProfile = dlssVolumeProfile;
    }

    public void ApplyTier(VisualQualityTier tier, bool isAuto)
    {
        currentTier = tier;
        manualOverride = !isAuto;

        // Decide Ray Tracing mode based on actual hardware + tier
        RayTracingMode rtMode;
        if (tier >= VisualQualityTier.High)
        {
            rtMode = HardwareRayTracingSupported
                ? RayTracingMode.HardwareRayTracing
                : RayTracingMode.ScreenSpaceFallback;
        }
        else
        {
            rtMode = RayTracingMode.Off;
        }

        // Decide DLSS 5 Neural Rendering & Frame Gen (NVIDIA Windows D3D12 only)
        bool enableDlssNr = DlssNrHardwareAvailable && tier >= VisualQualityTier.Balanced;
        bool enableDlssFg = DlssFrameGenHardwareAvailable && tier >= VisualQualityTier.High;

        // Decide URP upscaling filter (FSR for AMD / Performance, STP for Apple/Intel/Vulkan, Native at 1.0)
        float renderScale;
        float shadowDist;
        int cascades;
        int godRays;
        bool hqBloom;
        float lodMult;
        float rtAo;
        float rtRefl;

        switch (tier)
        {
            case VisualQualityTier.Ultra:
                renderScale = 1.0f;
                shadowDist = 92f;
                cascades = 4;
                godRays = 14;
                // Keep fast dual-filter bloom on OpenGL to protect 75+ FPS Editor smoothness
                hqBloom = DetectedApi != GraphicsDeviceType.OpenGLCore;
                lodMult = 1.15f;
                rtAo = 0.72f;
                rtRefl = 0.85f;
                break;

            case VisualQualityTier.High:
                renderScale = 1.0f;
                shadowDist = 68f;
                cascades = 4;
                godRays = 10;
                hqBloom = false;
                lodMult = 1.0f;
                rtAo = 0.62f;
                rtRefl = 0.72f;
                break;

            case VisualQualityTier.Balanced:
                renderScale = 0.88f;
                shadowDist = 48f;
                cascades = 2;
                godRays = 6;
                hqBloom = false;
                lodMult = 0.82f;
                rtAo = 0f;
                rtRefl = 0f;
                break;

            default: // Performance
                renderScale = 0.75f;
                shadowDist = 32f;
                cascades = 1;
                godRays = 4;
                hqBloom = false;
                lodMult = 0.65f;
                rtAo = 0f;
                rtRefl = 0f;
                break;
        }

        UpscalerMode upscalerMode;
        UpscalingFilterSelection urpFilter;
        if (enableDlssNr)
        {
            upscalerMode = UpscalerMode.NvidiaDlss5;
            urpFilter = UpscalingFilterSelection.Auto;
        }
        else if (renderScale < 0.999f)
        {
            if (DetectedVendor == GpuVendor.Amd || !SystemInfo.supportsComputeShaders ||
                DetectedApi == GraphicsDeviceType.OpenGLCore)
            {
                upscalerMode = UpscalerMode.AmdFsr;
                urpFilter = UpscalingFilterSelection.FSR;
            }
            else
            {
                upscalerMode = UpscalerMode.UnityStp;
                urpFilter = UpscalingFilterSelection.STP;
            }
        }
        else
        {
            upscalerMode = DetectedVendor == GpuVendor.Amd ? UpscalerMode.AmdFsr : UpscalerMode.Native;
            urpFilter = DetectedVendor == GpuVendor.Amd ? UpscalingFilterSelection.FSR : UpscalingFilterSelection.Auto;
        }

        ActiveSettings = new ProfileSettings
        {
            tier = tier,
            renderScale = renderScale,
            shadowDistance = shadowDist,
            shadowCascades = cascades,
            godRayCount = godRays,
            highQualityBloom = hqBloom,
            lodDistanceMultiplier = lodMult,
            rayTracingMode = rtMode,
            rtAoStrength = rtAo,
            rtReflectionStrength = rtRefl,
            upscalerMode = upscalerMode,
            dlssNrActive = enableDlssNr,
            dlssFrameGenActive = enableDlssFg,
        };

        // Apply to active URP asset + crisp anisotropic texture filtering for seabed/corals/plants
        QualitySettings.anisotropicFiltering = tier >= VisualQualityTier.High
            ? AnisotropicFiltering.ForceEnable
            : (tier == VisualQualityTier.Balanced ? AnisotropicFiltering.Enable : AnisotropicFiltering.Disable);

        if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
        {
            urp.renderScale = renderScale;
            urp.upscalingFilter = urpFilter;
            urp.shadowDistance = shadowDist;
            urp.shadowCascadeCount = cascades;
        }

        // Apply DLSS 5 Neural Rendering Volume + DLSS Frame Generation safely
        if (dlssNrOverride != null)
        {
            dlssNrOverride.enabled.Override(enableDlssNr);
            if (enableDlssNr)
            {
                dlssNrOverride.intensity.Override(tier == VisualQualityTier.Ultra ? 0.92f : 0.78f);
                dlssNrOverride.localStructureStrength.Override(tier == VisualQualityTier.Ultra ? 1.08f : 0.96f);
            }
        }
        if (DlssFrameGenHardwareAvailable)
            DlssFgRenderFeature.SetFrameGenerationEnabled(enableDlssFg);

        Debug.Log($"[AdaptiveGraphicsProfile] {BuildSummaryString()}");
    }

    public string BuildSummaryString()
    {
        string rtLabel = ActiveSettings.rayTracingMode switch
        {
            RayTracingMode.HardwareRayTracing => "HW Ray Tracing ON",
            RayTracingMode.ScreenSpaceFallback => "Screen-Space AO/Bounce",
            _ => "RT Off"
        };
        string aiLabel = ActiveSettings.dlssNrActive
            ? (ActiveSettings.dlssFrameGenActive ? "DLSS 5 NR + FG" : "DLSS 5 NR")
            : ActiveSettings.upscalerMode switch
            {
                UpscalerMode.AmdFsr => "AMD FSR 1.0",
                UpscalerMode.UnityStp => "Unity STP",
                _ => "Native URP"
            };
        string modeTag = manualOverride ? "Manual" : (guardrailSteppedDown ? "Auto-FPS" : "Auto");
        return $"{DetectedOS} ({DetectedApi}) | {DetectedVendor}: {DetectedGpuName} ({DetectedVramMb} MB) | " +
               $"Tier: {ActiveSettings.tier} ({modeTag}) | Scale: {ActiveSettings.renderScale:0.00}x | " +
               $"RT: {rtLabel} | Upscaler: {aiLabel}";
    }

    private void Update()
    {
        HandleStaffHotkey();
        UpdateDynamicFpsGuardrail();

        if (toastTimer > 0f)
            toastTimer -= Time.unscaledDeltaTime;
    }

    private void HandleStaffHotkey()
    {
        Keyboard kb = Keyboard.current;
        if (kb == null || !kb.f8Key.wasPressedThisFrame) return;

        if (!manualOverride)
        {
            ApplyTier(VisualQualityTier.Ultra, isAuto: false);
        }
        else if (currentTier > VisualQualityTier.Performance)
        {
            ApplyTier(currentTier - 1, isAuto: false);
        }
        else
        {
            guardrailSteppedDown = false;
            ApplyTier(AutoDetectedTier, isAuto: true);
        }

        toastText = $"GRAPHICS: {BuildSummaryString()}  (F8: Cycle)";
        toastTimer = 4.5f;
    }

    private void UpdateDynamicFpsGuardrail()
    {
        if (manualOverride || currentTier == VisualQualityTier.Performance) return;
        float dt = Time.unscaledDeltaTime;
        if (dt <= 0.0001f || dt > 0.25f) return;

        if (startupGraceSeconds > 0f)
        {
            startupGraceSeconds -= dt;
            return;
        }

        float instFps = 1f / dt;
        smoothedFps = Mathf.Lerp(smoothedFps, instFps, dt * 1.5f);

        if (smoothedFps < 54f)
        {
            lowFpsAccumSeconds += dt;
            if (lowFpsAccumSeconds >= 5.0f)
            {
                lowFpsAccumSeconds = 0f;
                guardrailSteppedDown = true;
                VisualQualityTier next = currentTier - 1;
                Debug.Log($"[AdaptiveGraphicsProfile] Live FPS guardrail ({smoothedFps:0.0} FPS < 54) stepping {currentTier} -> {next}.");
                ApplyTier(next, isAuto: true);
            }
        }
        else
        {
            lowFpsAccumSeconds = Mathf.Max(0f, lowFpsAccumSeconds - dt * 0.5f);
        }
    }

    private void OnGUI()
    {
        if (toastTimer <= 0f || string.IsNullOrEmpty(toastText)) return;

        if (toastStyle == null)
        {
            toastStyle = new GUIStyle(GUI.skin.box)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                wordWrap = true,
                padding = new RectOffset(12, 12, 8, 8)
            };
            toastStyle.normal.textColor = new Color(0.86f, 0.97f, 1f, 1f);
        }

        float width = Mathf.Min(Screen.width - 40f, 820f);
        GUI.Box(new Rect(20f, Screen.height - 62f, width, 42f), toastText, toastStyle);
    }
}
