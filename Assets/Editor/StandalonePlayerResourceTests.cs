#if UNITY_INCLUDE_TESTS
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

public class StandalonePlayerResourceTests
{
    [Test]
    public void HazardGlintMaterialKeepsItsShaderInTheBuild()
    {
        var material = Resources.Load<Material>("OrdnanceGlint");
        Assert.That(material, Is.Not.Null);
        Assert.That(material.shader, Is.Not.Null);
        Assert.That(material.shader.name, Is.EqualTo("Universal Render Pipeline/Unlit"));
        Assert.That(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(material)),
            Has.Some.EndsWith("/Shaders/Unlit.shader"));
        Assert.That(material.HasProperty("_BaseColor"), Is.True);
    }

    [Test]
    public void RendererResourcesPassStandalonePreflight()
    {
        Assert.DoesNotThrow(StandalonePlayerBuilder.ValidatePlayerResources);
        Assert.That(PlayerSettings.companyName, Is.EqualTo("OceanX"));
    }

    [UnityTest]
    public IEnumerator MainMenuStartsWithAnInitializedRenderer()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SwitchShark.unity");
        yield return new EnterPlayMode();
        yield return new WaitForSecondsRealtime(5f);
        var menu = Object.FindAnyObjectByType<ControlModeMenu>();
        Assert.That(menu, Is.Not.Null);
        Assert.That(menu.isActiveAndEnabled, Is.True);
        Assert.That(Camera.main, Is.Not.Null);
        // Batch mode has no Game view, so explicitly render a frame rather than
        // relying on the Editor to initialize the pipeline for an open window.
        var camera = Camera.main;
        var previousTarget = camera.targetTexture;
        var previousActive = RenderTexture.active;
        var target = RenderTexture.GetTemporary(1280, 720, 24);
        var image = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        try
        {
            camera.targetTexture = target;
            camera.Render();
            Assert.That(RenderPipelineManager.currentPipeline, Is.Not.Null);
            RenderTexture.active = target;
            image.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            image.Apply();
            Directory.CreateDirectory("Builds");
            File.WriteAllBytes("Builds/StartupCheck.png", image.EncodeToPNG());
        }
        finally
        {
            camera.targetTexture = previousTarget;
            RenderTexture.active = previousActive;
            RenderTexture.ReleaseTemporary(target);
            Object.Destroy(image);
        }
        // The runner fails on unexpected errors/exceptions automatically. Normal
        // controller discovery logs are expected on machines without hardware.
        yield return null;
        yield return new ExitPlayMode();
    }

    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }
}
#endif
