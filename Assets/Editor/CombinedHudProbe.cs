using System;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// Temporary local verification harness; removed after the repair is checked.
[InitializeOnLoad]
public static class CombinedHudProbe
{
    const string Request = "Temp/combined-hud-check.request";
    const string Report = "Temp/combined-hud-check.txt";
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static CombinedHudProbe() { EditorApplication.update += CheckRequest; }
    static void CheckRequest()
    {
        if (!File.Exists(Request) || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (File.GetLastWriteTimeUtc("Library/ScriptAssemblies/Assembly-CSharp.dll") < File.GetLastWriteTimeUtc("Assets/Code/DepthHud.cs")) return;
        File.Delete(Request);
        Run();
    }
    static void Set(object target, string field, object value) => target.GetType().GetField(field, Flags).SetValue(target, value);
    static T Get<T>(object target, string field) => (T)target.GetType().GetField(field, Flags).GetValue(target);
    static void Prop(object target, string name, object value) => target.GetType().GetProperty(name, Flags).SetValue(target, value);
    static void Call(object target, string method) => target.GetType().GetMethod(method, Flags).Invoke(target, null);
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }

    static void Run()
    {
        var preview = EditorSceneManager.NewPreviewScene();
        GameObject host = null, hudRoot = null, cameraGo = null;
        RenderTexture target = null;
        Texture2D capture = null;
        LoopHud hud = null;
        try
        {
            host = new GameObject("HUD verification");
            SceneManager.MoveGameObjectToScene(host, preview);
            var manager = host.AddComponent<GameManager>();
            var shark = host.AddComponent<SharkRise>();
            var eater = host.AddComponent<SharkEater>();
            hud = host.AddComponent<LoopHud>();
            Set(manager, "shark", host.transform);
            Set(manager, "sharkRise", shark);
            Set(manager, "eater", eater);
            Set(shark, "gameManager", manager);
            Set(eater, "gameManager", manager);
            Set(hud, "gm", manager);
            Set(hud, "shark", shark);
            Set(hud, "eater", eater);
            var template = UnityEngine.Object.FindObjectsByType<DepthHud>(FindObjectsInactive.Include)
                .First(d => d.gameObject.scene.path == "Assets/Scenes/SwitchShark.unity" && d.IsConfigured);
            var navigation = UnityEngine.Object.Instantiate(template.gameObject).GetComponent<DepthHud>();
            SceneManager.MoveGameObjectToScene(navigation.gameObject, preview);
            Set(hud, "navigationHud", navigation);
            Set(manager, "maxHeight", OceanZones.TwilightTopY - 1f);
            Call(hud, "Build");
            hudRoot = Get<GameObject>(hud, "root");
            SceneManager.MoveGameObjectToScene(hudRoot, preview);
            var status = Get<CanvasGroup>(hud, "statusGroup");
            Require(status.gameObject.activeInHierarchy, "Status is inactive");
            Require(status.GetComponents<CanvasGroup>().Length == 1, "Duplicate status CanvasGroup");
            Require(status.GetComponent<RawImage>().texture != null, "Missing lantern shark artwork");
            foreach (string field in new[] { "clockGroup", "bannerGroup", "dangerGroup", "statusGroup", "factGroup", "radarGroup", "navigationGroup", "endGroup" })
                Require(Get<CanvasGroup>(hud, field) != null, "Incomplete HUD: " + field);
            foreach (GameState state in new[] { GameState.Rise, GameState.Eat, GameState.Return, GameState.Day, GameState.Surface, GameState.Title })
            {
                Prop(manager, "CurrentState", state);
                for (int i = 0; i < 160; i++) Call(hud, "Update");
                if (state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day)
                    Require(status.alpha > 0.99f, "Status invisible during " + state);
                else Require(status.alpha < 0.01f, "Status should fade out during " + state);
                var navGroup = Get<CanvasGroup>(hud, "navigationGroup");
                Require(Mathf.Abs(navGroup.alpha - status.alpha) < 0.001f, "Navigation visibility differs from shark HUD during " + state);
                Require(navigation.gameObject == hudRoot, "Navigation has a separate canvas");
            }
            Prop(shark, "Health", 75f);
            Prop(shark, "Stamina", 40f);
            Prop(eater, "StomachContents", eater.StomachCapacity * 0.5f);
            Prop(manager, "CurrentState", GameState.Eat);
            for (int i = 0; i < 160; i++) Call(hud, "Update");
            Require(Mathf.Abs(Get<RectTransform>(hud, "healthFill").anchorMax.x - 0.75f) < 0.001f, "Health fill is not live");
            Require(Mathf.Abs(Get<RectTransform>(hud, "staminaFill").anchorMax.x - 0.4f) < 0.001f, "Stamina fill is not live");
            Require(Mathf.Abs(Get<RectTransform>(hud, "stomachFill").anchorMax.x - 0.5f) < 0.001f, "Stomach fill is not live");
            Prop(shark, "IsOutOfBreath", true);
            Call(hud, "UpdateStatus");
            Require(Get<RectTransform>(hud, "recoverMarker").gameObject.activeSelf, "Recovery marker missing");
            Prop(shark, "IsOutOfBreath", false);
            Call(hud, "UpdateStatus");

            var area = Get<Rect>(navigation, "mapArea");
            host.transform.position = new Vector3(area.center.x, OceanZones.SurfaceY, area.center.y);
            Call(navigation, "LateUpdate");
            Require(Get<TMP_Text>(navigation, "depthText").text == "0 m", "Surface depth incorrect");
            Require(Mathf.Abs(Get<RectTransform>(navigation, "depthMarker").anchoredPosition.y) < 0.01f, "Surface marker incorrect");
            Require(navigation.SharkMarker.anchoredPosition.magnitude < 0.01f, "Minimap center incorrect");
            host.transform.position = new Vector3(area.xMax, OceanZones.SeabedY, area.yMax);
            host.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Call(navigation, "LateUpdate");
            Require(Get<TMP_Text>(navigation, "depthText").text == "1,800 m", "Seabed depth incorrect");
            Require(Mathf.Abs(Get<RectTransform>(navigation, "depthMarker").anchoredPosition.y + Get<RectTransform>(navigation, "gauge").rect.height) < 0.01f, "Seabed marker incorrect");
            Require((navigation.SharkMarker.anchoredPosition - navigation.Map.rect.size * 0.5f).magnitude < 0.01f, "Minimap corner incorrect");
            Require(Mathf.Abs(Mathf.DeltaAngle(navigation.SharkMarker.localEulerAngles.z, -90f)) < 0.01f, "Minimap heading incorrect");
            foreach (var field in new[] { "sunlightColor", "twilightColor", "midnightColor", "sunlitBand", "feedingBand", "middleBand", "homeBand" })
            {
                var color = Get<Color>(navigation, field);
                Require(color.b > color.g && color.g > color.r, "Non-ocean palette at " + field);
            }
            host.transform.position = new Vector3(area.center.x, OceanZones.MidnightTopY, area.center.y);
            Set(shark, "startPosition", host.transform.position);
            // Refresh the layer geometry using the final home depth, as at gameplay start.
            var gauge = Get<RectTransform>(navigation, "gauge");
            foreach (Transform child in gauge.Cast<Transform>().ToArray())
                if (child.name.StartsWith("Layer:") || child.name.StartsWith("Limit")) UnityEngine.Object.DestroyImmediate(child.gameObject);
            Set(navigation, "layersBuilt", false);
            Prop(manager, "CurrentState", GameState.Day);
            Call(hud, "Update");
            Call(navigation, "LateUpdate");
            Require(Get<TMP_Text>(navigation, "zoneText").text == "MIDNIGHT  \u00b7  HOME", "Simplified depth label is not loaded");
            cameraGo = new GameObject("HUD preview camera", typeof(Camera));
            SceneManager.MoveGameObjectToScene(cameraGo, preview);
            var camera = cameraGo.GetComponent<Camera>();
            camera.scene = preview;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.025f, 0.09f, 0.14f);
            camera.orthographic = true;
            camera.enabled = false;
            target = new RenderTexture(1920, 1080, 24);
            target.Create();
            camera.targetTexture = target;
            var canvas = hudRoot.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 5f;
            foreach (var text in hudRoot.GetComponentsInChildren<TMP_Text>()) text.ForceMeshUpdate();
            Canvas.ForceUpdateCanvases();
            var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
            RenderPipeline.SubmitRenderRequest(camera, request);
            var previous = RenderTexture.active;
            RenderTexture.active = target;
            capture = new Texture2D(1920, 1080, TextureFormat.RGB24, false);
            capture.ReadPixels(new Rect(0, 0, 1920, 1080), 0, 0);
            capture.Apply();
            RenderTexture.active = previous;
            File.WriteAllBytes("Temp/combined-hud-preview.png", capture.EncodeToPNG());
            File.WriteAllText(Report, "PASS: one shared gameplay canvas; both corners visible in all four swimming states and hidden on title/game-over; live health/stamina/stomach values; map center/corner and heading; surface/seabed depths and gauge markers; all seven depth colours are blue; full Unity preview saved.");
        }
        catch (Exception ex) { File.WriteAllText(Report, "FAIL: " + ex); }
        finally
        {
            if (hud != null) Set(hud, "root", null);
            if (hudRoot != null) UnityEngine.Object.DestroyImmediate(hudRoot);
            if (host != null) UnityEngine.Object.DestroyImmediate(host);
            if (cameraGo != null) UnityEngine.Object.DestroyImmediate(cameraGo);
            if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            if (capture != null) UnityEngine.Object.DestroyImmediate(capture);
            EditorSceneManager.ClosePreviewScene(preview);
        }
    }
}
