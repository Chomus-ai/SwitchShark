using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Builds a standalone Windows 64-bit player configured for regular 16:9 and 16:10 laptops (1K & 2K).
/// Supports native borderless fullscreen, clean Alt+Enter windowed fallback, and Expand UI scaling.
/// </summary>
public static class StandalonePlayerBuilder
{
    private const string OutputDir = "Builds/reSURFACE_Windows";
    private const string ExeName = "reSURFACE.exe";
    private const string MainScenePath = "Assets/Scenes/SwitchShark.unity";

    [MenuItem("SwitchShark/Build Windows (16:9 & 16:10 Laptop)")]
    public static void BuildWindowsLaptop()
    {
        var sb = new StringBuilder();
        bool succeeded = false;
        try
        {
            ValidatePlayerResources();
            PlayerSettings.companyName = "OceanX";
            // Configure display settings for 16:9 & 16:10 laptops (1K & 2K).
            // Borderless fullscreen launches at exact native laptop resolution;
            // windowed fallback (Alt+Enter) opens at a safe resizable 1280x720 window.
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.defaultIsNativeResolution = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 720;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.allowFullscreenSwitch = true;

            if (!File.Exists(MainScenePath))
                throw new FileNotFoundException("Main scene not found: " + MainScenePath);

            // Ensure output directory is fresh so stale files don't linger in the share folder.
            if (Directory.Exists(OutputDir))
                Directory.Delete(OutputDir, true);
            Directory.CreateDirectory(OutputDir);

            string locationPath = Path.Combine(OutputDir, ExeName);
            var options = new BuildPlayerOptions
            {
                scenes = new[] { MainScenePath },
                locationPathName = locationPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.DetailedBuildReport
            };

            Debug.Log("[StandalonePlayerBuilder] Starting Windows 64-bit build -> " + Path.GetFullPath(locationPath));
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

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

                WriteHowToPlay(OutputDir);
                succeeded = true;
                Debug.Log($"[StandalonePlayerBuilder] Build SUCCEEDED ({summary.totalSize / (1024f * 1024f):F1} MB in {summary.totalTime.TotalSeconds:F1}s)");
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
                Debug.LogError("[StandalonePlayerBuilder] Build FAILED: " + summary.result);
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
            File.WriteAllText("Builds/build_windows.result.txt", sb.ToString());
            if (Application.isBatchMode && !succeeded)
                EditorApplication.Exit(1);
        }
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

    private static void WriteHowToPlay(string folder)
    {
        string text =
            "reSURFACE: A Lantern Shark's Night (Windows Preview Build)\r\n" +
            "==========================================================\r\n\r\n" +
            "HOW TO PLAY (MOUSE MODE)\r\n" +
            "1. Double-click reSURFACE.exe to launch.\r\n" +
            "   (Supports 16:9 and 16:10 laptops at 1K / 2K native resolution automatically.)\r\n" +
            "2. Click 'START (MOUSE)' on the Main Menu.\r\n" +
            "3. Move the mouse to steer (the lantern shark swims forward automatically).\r\n" +
            "4. Hold Left Mouse to boost (2x speed, uses stamina - release to recover).\r\n" +
            "5. Press Alt+Enter anytime to toggle Fullscreen / Resizable Window.\r\n" +
            "6. Press Esc anytime to quit.\r\n\r\n" +
            "GOAL\r\n" +
            "- Rise at night (19:00 - 05:00) to hunt glowing green-edged prey in the twilight zone.\r\n" +
            "- Return to the dark midnight zone before dawn (05:00 - 07:00) to escape sight hunters.\r\n" +
            "- Digest your catch in the deep to store carbon and survive as many days as you can!\r\n";
        File.WriteAllText(Path.Combine(folder, "HOW_TO_PLAY.txt"), text);
    }
}
