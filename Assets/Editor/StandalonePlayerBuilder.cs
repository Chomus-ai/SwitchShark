using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Cross-platform standalone player builder for Windows (x64), Linux (x64), and macOS (Universal).
/// Supports native borderless fullscreen on 16:9 / 16:10 displays, clean Alt+Enter windowed fallback,
/// automatic GPU/OS/RT/DLSS tiering via AdaptiveGraphicsProfile, and Git LFS native DLL preflight checks.
/// </summary>
public static class StandalonePlayerBuilder
{
    private const string WindowsOutputDir = "Builds/reSURFACE_Windows";
    private const string LinuxOutputDir   = "Builds/reSURFACE_Linux";
    private const string MacOutputDir     = "Builds/reSURFACE_macOS";
    private const string MainScenePath    = "Assets/Scenes/SwitchShark.unity";

    private static readonly string[] RequiredWindowsNativeDlls =
    {
        "Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/UnityRHI.dll",
        "Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/NRI.dll",
        "Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/nvngx_dlss.dll",
        "Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/nvngx_dlssd.dll",
        "Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/nvngx_dlssg.dll",
    };

    [MenuItem("SwitchShark/Build Windows (16:9 & 16:10 Laptop)")]
    public static void BuildWindowsLaptop()
    {
        BuildForTarget(BuildTarget.StandaloneWindows64, WindowsOutputDir, "reSURFACE.exe", "Builds/build_windows.result.txt");
    }

    [MenuItem("SwitchShark/Build Linux (64-bit)")]
    public static void BuildLinux64()
    {
        BuildForTarget(BuildTarget.StandaloneLinux64, LinuxOutputDir, "reSURFACE.x86_64", "Builds/build_linux.result.txt");
    }

    [MenuItem("SwitchShark/Build macOS (Universal)")]
    public static void BuildMacOS()
    {
        BuildForTarget(BuildTarget.StandaloneOSX, MacOutputDir, "reSURFACE.app", "Builds/build_macos.result.txt");
    }

    [MenuItem("SwitchShark/Build All OS (Windows + Linux + macOS)")]
    public static void BuildAllInstalledPlatforms()
    {
        var targets = new[]
        {
            (BuildTarget.StandaloneWindows64, WindowsOutputDir, "reSURFACE.exe", "Builds/build_windows.result.txt", "Windows"),
            (BuildTarget.StandaloneLinux64,   LinuxOutputDir,   "reSURFACE.x86_64", "Builds/build_linux.result.txt", "Linux"),
            (BuildTarget.StandaloneOSX,       MacOutputDir,     "reSURFACE.app", "Builds/build_macos.result.txt", "macOS"),
        };

        var summary = new StringBuilder();
        int built = 0;
        int failed = 0;

        foreach (var (target, outDir, exeName, logPath, label) in targets)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
            {
                string skipMsg = $"[StandalonePlayerBuilder] Skipping {label} ({target}): module not installed in Unity Hub.";
                Debug.LogWarning(skipMsg);
                summary.AppendLine(skipMsg);
                continue;
            }

            bool ok = BuildForTarget(target, outDir, exeName, logPath, exitOnBatchFailure: false);
            summary.AppendLine($"{label}: {(ok ? "SUCCEEDED" : "FAILED")} -> {Path.GetFullPath(outDir)}");
            if (ok) built++;
            else failed++;
        }

        Directory.CreateDirectory("Builds");
        File.WriteAllText("Builds/build_all.result.txt", summary.ToString());
        Debug.Log($"[StandalonePlayerBuilder] Multi-OS build complete: {built} succeeded, {failed} failed.\n{summary}");
        if (Application.isBatchMode && failed > 0)
            EditorApplication.Exit(1);
    }

    private static bool BuildForTarget(BuildTarget target, string outputDir, string executableName,
        string resultLogPath, bool exitOnBatchFailure = true)
    {
        var sb = new StringBuilder();
        bool succeeded = false;
        try
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
                throw new InvalidOperationException($"Build target {target} is not installed in Unity Hub (Add Modules -> {target}).");

            ValidatePlayerResources();
            if (target == BuildTarget.StandaloneWindows64)
                ValidateWindowsNativeDlls();

            PlayerSettings.companyName = "OceanX";
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;

            if (!File.Exists(MainScenePath))
                throw new FileNotFoundException("Main scene not found: " + MainScenePath);

            // Ensure output directory is fresh so stale files don't linger in the share folder.
            if (Directory.Exists(outputDir))
                Directory.Delete(outputDir, true);
            Directory.CreateDirectory(outputDir);

            string locationPath = Path.Combine(outputDir, executableName);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScenePath },
                locationPathName = locationPath,
                target = target,
                options = BuildOptions.DetailedBuildReport
            };

            Debug.Log($"[StandalonePlayerBuilder] Starting {target} build -> {Path.GetFullPath(locationPath)}");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            sb.AppendLine($"Target: {target}");
            sb.AppendLine($"Result: {summary.result}");
            sb.AppendLine($"Output: {Path.GetFullPath(locationPath)}");
            sb.AppendLine($"Duration: {summary.totalTime.TotalSeconds:F1}s");
            sb.AppendLine($"TotalSizeBytes: {summary.totalSize}");
            sb.AppendLine($"Errors: {summary.totalErrors}");
            sb.AppendLine($"Warnings: {summary.totalWarnings}");

            if (summary.result == BuildResult.Succeeded)
            {
                bool includedGlintShader = false;
                foreach (PackedAssets packed in report.packedAssets)
                    foreach (PackedAssetInfo asset in packed.contents)
                        if (asset.sourceAssetPath.EndsWith("/Shaders/Unlit.shader", StringComparison.Ordinal))
                            includedGlintShader = true;
                if (!includedGlintShader)
                    throw new InvalidOperationException("The player build did not include the URP Unlit shader required by hazard glints.");

                if (target == BuildTarget.StandaloneWindows64)
                    EnsureWindowsD3D12AgilitySubfolder(outputDir);

                WriteHowToPlay(outputDir, target, executableName);
                succeeded = true;
                Debug.Log($"[StandalonePlayerBuilder] {target} Build SUCCEEDED ({summary.totalSize / (1024f * 1024f):F1} MB in {summary.totalTime.TotalSeconds:F1}s)");
            }
            else
            {
                foreach (BuildStep step in report.steps)
                {
                    foreach (BuildStepMessage msg in step.messages)
                    {
                        if (msg.type == LogType.Error || msg.type == LogType.Exception || msg.type == LogType.Assert)
                            sb.AppendLine($"ERROR [{step.name}]: {msg.content}");
                    }
                }
                Debug.LogError($"[StandalonePlayerBuilder] {target} Build FAILED: {summary.result}");
            }
        }
        catch (Exception ex)
        {
            sb.AppendLine("Result: Exception");
            sb.AppendLine(ex.ToString());
            Debug.LogException(ex);
        }
        finally
        {
            Directory.CreateDirectory("Builds");
            File.WriteAllText(resultLogPath, sb.ToString());
            if (Application.isBatchMode && exitOnBatchFailure && !succeeded)
                EditorApplication.Exit(1);
        }

        return succeeded;
    }

    public static void ValidatePlayerResources()
    {
        Material glint = Resources.Load<Material>("OrdnanceGlint");
        if (glint == null || glint.shader == null ||
            glint.shader.name != "Universal Render Pipeline/Unlit")
            throw new InvalidOperationException("Resources/OrdnanceGlint must reference the URP Unlit shader.");

        foreach (string guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets/Settings" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
            foreach (var feature in renderer.rendererFeatures)
            {
                // Unity 6000.6 calls Create even for disabled renderer features,
                // but strips disabled SSAO resources. Remove unused SSAO features
                // from the renderer rather than shipping a renderer that cannot start.
                if (feature is ScreenSpaceAmbientOcclusion && !feature.isActive)
                    throw new InvalidOperationException("Remove the disabled SSAO feature from " + path + " before building; its stripped resources prevent player rendering.");
            }
        }
    }

    /// <summary>
    /// Verifies that Git LFS Windows native DLLs (UnityRHI + NVIDIA DLSS) are real PE binaries on disk
    /// before starting a Windows Standalone build (catches unpulled 130-byte LFS text pointers immediately).
    /// </summary>
    public static void ValidateWindowsNativeDlls()
    {
        var problems = new List<string>();
        foreach (string relPath in RequiredWindowsNativeDlls)
        {
            string fullPath = Path.GetFullPath(relPath);
            if (!File.Exists(fullPath))
            {
                problems.Add($"Missing: {relPath}");
                continue;
            }
            var info = new FileInfo(fullPath);
            if (info.Length < 1024)
            {
                string head = File.ReadAllText(fullPath);
                if (head.StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal))
                    problems.Add($"Unpulled Git LFS pointer ({info.Length} bytes): {relPath}");
                else
                    problems.Add($"Corrupt/truncated DLL ({info.Length} bytes): {relPath}");
            }
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                "Windows DLSS / UnityRHI native DLL preflight failed:\n  - " +
                string.Join("\n  - ", problems) +
                "\nFix: run 'git lfs install && git lfs pull' in the repository root, then re-import or rebuild.");
        }
    }

    /// <summary>
    /// Ensures the D3D12 Agility SDK subfolder (D3D12/D3D12Core.dll) exists beside UnityRHI.dll in Windows exports.
    /// </summary>
    private static void EnsureWindowsD3D12AgilitySubfolder(string outputDir)
    {
        string pluginsDir = Path.Combine(outputDir, "reSURFACE_Data", "Plugins", "x86_64");
        if (!Directory.Exists(pluginsDir)) return;

        string srcD3D12 = Path.GetFullPath("Packages/top.kuanmi.unityrhi.native/Plugins/x86_64/D3D12");
        string dstD3D12 = Path.Combine(pluginsDir, "D3D12");
        if (!Directory.Exists(srcD3D12)) return;

        Directory.CreateDirectory(dstD3D12);
        foreach (string dll in Directory.GetFiles(srcD3D12, "*.dll"))
        {
            string targetFile = Path.Combine(dstD3D12, Path.GetFileName(dll));
            if (!File.Exists(targetFile))
                File.Copy(dll, targetFile, overwrite: false);
        }
    }

    private static void WriteHowToPlay(string folder, BuildTarget target, string exeName)
    {
        string osLabel = target == BuildTarget.StandaloneWindows64 ? "Windows 64-bit"
                       : target == BuildTarget.StandaloneLinux64   ? "Linux 64-bit"
                       : "macOS";
        string launchStep = target == BuildTarget.StandaloneLinux64
            ? $"1. Run chmod +x {exeName} && ./{exeName} to launch."
            : $"1. Double-click {exeName} to launch.";

        string text =
            $"reSURFACE: A Lantern Shark's Night ({osLabel} Build)\r\n" +
            "==========================================================\r\n\r\n" +
            "HOW TO PLAY (MOUSE MODE)\r\n" +
            launchStep + "\r\n" +
            "   (Supports 16:9 and 16:10 displays at native resolution automatically.)\r\n" +
            "2. Click 'START (MOUSE)' on the Main Menu.\r\n" +
            "3. Move the mouse to steer (the lantern shark swims forward automatically).\r\n" +
            "4. Hold Left Mouse to boost (2x speed, uses stamina - release to recover).\r\n" +
            "5. Press Alt+Enter anytime to toggle Fullscreen / Resizable Window.\r\n" +
            "6. Press F8 to cycle Adaptive Graphics Quality tiers (Auto-detected by GPU).\r\n" +
            "7. Press Esc anytime to quit.\r\n\r\n" +
            "GOAL\r\n" +
            "- Rise at night (19:00 - 05:00) to hunt glowing green-edged prey in the twilight zone.\r\n" +
            "- Return to the dark midnight zone before dawn (05:00 - 07:00) to escape sight hunters.\r\n" +
            "- Digest your catch in the deep to store carbon and survive as many days as you can!\r\n";
        File.WriteAllText(Path.Combine(folder, "HOW_TO_PLAY.txt"), text);
    }
}
