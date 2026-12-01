using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Saves the gameplay HUD into the current scene so it can be edited before Play.</summary>
[InitializeOnLoad]
public static class GameplayHudSceneBuilder
{
    private const string AutoSyncRequest = "Temp/sync_hud_scene.request";

    static GameplayHudSceneBuilder()
    {
        EditorApplication.delayCall += RunPendingAutoSync;
    }

    private static void RunPendingAutoSync()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!System.IO.File.Exists(AutoSyncRequest)) return;
        System.IO.File.Delete(AutoSyncRequest);
        Build();
    }
    [MenuItem("SwitchShark/Apply Museum HUD Layout")]
    public static void UseBottomLayout()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        LoopHud hud = Object.FindObjectsByType<LoopHud>(FindObjectsInactive.Include)
            .FirstOrDefault(h => h.gameObject.scene == SceneManager.GetActiveScene());
        if (hud == null) return;
        var navigation = new SerializedObject(hud).FindProperty("navigationHud").objectReferenceValue as DepthHud;
        if (navigation != null) Undo.RegisterFullObjectHierarchyUndo(navigation.gameObject, "Move gameplay HUD to bottom");
        hud.BuildSceneLayout();
        hud.ApplyMuseumLayout();
        Build();
    }

    [MenuItem("SwitchShark/Show Gameplay HUD in Scene")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        Scene scene = SceneManager.GetActiveScene();
        LoopHud hud = Object.FindObjectsByType<LoopHud>(FindObjectsInactive.Include)
            .FirstOrDefault(h => h.gameObject.scene == scene);
        if (hud == null) { Debug.LogError("No LoopHud is assigned in the active scene."); return; }

        Undo.RegisterFullObjectHierarchyUndo(hud.gameObject, "Create scene gameplay HUD");
        var source = new SerializedObject(hud).FindProperty("navigationHud").objectReferenceValue as DepthHud;
        if (source != null) Undo.RegisterFullObjectHierarchyUndo(source.gameObject, "Create scene gameplay HUD");
        hud.BuildSceneLayout();

        foreach (var menu in Object.FindObjectsByType<ControlModeMenu>(FindObjectsInactive.Include))
        {
            if (menu.gameObject.scene != scene) continue;
            var guide = new SerializedObject(menu).FindProperty("controlGuide").objectReferenceValue as RectTransform;
            if (guide != null)
            {
                Undo.RegisterFullObjectHierarchyUndo(guide.gameObject, "Fit opening control guide");
                Transform titleCard = guide.parent != null ? guide.parent.Find("TitleCard") : null;
                if (titleCard != null) Undo.RegisterFullObjectHierarchyUndo(titleCard.gameObject, "Style intro title card");
            }
            menu.ApplyOpeningGuideLayout();
        }

        // Procedurally created sprites must become assets to survive closing/reopening Unity.
        if (!AssetDatabase.IsValidFolder("Assets/UI/HUD/Generated"))
            AssetDatabase.CreateFolder("Assets/UI/HUD", "Generated");
        var serialized = new SerializedObject(hud);
        foreach (string field in new[] { "circleSprite", "ringSprite", "arrowSprite", "companionBarSprite" })
            Persist(serialized.FindProperty(field).objectReferenceValue as Sprite, field);
        var root = serialized.FindProperty("root").objectReferenceValue as GameObject;
        foreach (Transform child in root.transform.Cast<Transform>().ToArray())
            if (child.name.Equals("MiniMap", System.StringComparison.OrdinalIgnoreCase))
                Undo.DestroyObjectImmediate(child.gameObject);
        foreach (var desktop in Object.FindObjectsByType<DesktopSwimCamera>(FindObjectsInactive.Include))
        {
            if (desktop.gameObject.scene != scene) continue;
            var cameraFields = new SerializedObject(desktop);
            cameraFields.FindProperty("lookHeight").floatValue = 0f;
            cameraFields.FindProperty("framingY").floatValue = .28f;
            cameraFields.ApplyModifiedProperties();
        }
        foreach (var shark in Object.FindObjectsByType<SharkRise>(FindObjectsInactive.Include))
        {
            if (shark.gameObject.scene != scene) continue;
            var sharkFields = new SerializedObject(shark);
            sharkFields.FindProperty("forwardSpeed").floatValue = 4.5f;
            sharkFields.FindProperty("boostMultiplier").floatValue = 2f;
            sharkFields.FindProperty("staminaDrainPerSecond").floatValue = 14f;
            sharkFields.FindProperty("staminaRegenPerSecond").floatValue = 22f;
            sharkFields.FindProperty("staminaRegenDelay").floatValue = 0.35f;
            sharkFields.FindProperty("outOfBreathRecovery").floatValue = 0.22f;
            sharkFields.ApplyModifiedProperties();
        }
        foreach (var swimFx in Object.FindObjectsByType<SharkSwimEffects>(FindObjectsInactive.Include))
        {
            if (swimFx.gameObject.scene != scene) continue;
            var fxFields = new SerializedObject(swimFx);
            fxFields.FindProperty("cruiseSpeed").floatValue = 4.5f;
            fxFields.FindProperty("sedimentHeight").floatValue = 2.2f;
            fxFields.ApplyModifiedProperties();
        }
        foreach (var swimAnim in Object.FindObjectsByType<SharkSwimAnimator>(FindObjectsInactive.Include))
        {
            if (swimAnim.gameObject.scene != scene) continue;
            var animFields = new SerializedObject(swimAnim);
            animFields.FindProperty("referenceSpeed").floatValue = 4.5f;
            animFields.ApplyModifiedProperties();
        }
        foreach (var composer in Object.FindObjectsByType<Unity.Cinemachine.CinemachineRotationComposer>(FindObjectsInactive.Include))
        {
            if (composer.gameObject.scene != scene || composer.name != "3DBack") continue;
            var cameraFields = new SerializedObject(composer);
            var position = cameraFields.FindProperty("Composition.ScreenPosition");
            if (position != null) position.vector2Value = new Vector2(0f,.22f);
            cameraFields.ApplyModifiedProperties();
        }
        var statMaterial = serialized.FindProperty("companionStatMaterial").objectReferenceValue as Material;
        if (statMaterial != null && !AssetDatabase.Contains(statMaterial))
            AssetDatabase.CreateAsset(statMaterial, AssetDatabase.GenerateUniqueAssetPath("Assets/UI/HUD/Generated/CompanionStatText.mat"));
        if (source != null) RefreshOceanDepthTexture(source, hud.GetComponent<GameManager>());
        foreach (Image image in root.GetComponentsInChildren<Image>(true)) Persist(image.sprite, image.name);
        foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true)) label.ForceMeshUpdate();
        // A wider museum wall adds horizontal space without enlarging UI vertically.
        foreach (var scaler in Object.FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include))
        {
            if (scaler.gameObject.scene != scene || scaler.GetComponent<Canvas>().renderMode == RenderMode.WorldSpace) continue;
            Undo.RecordObject(scaler, "Scale museum UI by display height");
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.matchWidthOrHeight = 1f;
            EditorUtility.SetDirty(scaler);
        }
        Canvas.ForceUpdateCanvases();

        // Preview gameplay in the editor; GameManager restores branding on the title at runtime.
        Transform branding = root.transform.parent != null ? root.transform.parent.Find("Title Branding") : null;
        if (branding != null)
        {
            Undo.RegisterFullObjectHierarchyUndo(branding.gameObject, "Update title logo branding");
            Texture2D logoTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/UI/ResurfaceTitleLogo.png");
            if (logoTex != null)
            {
                var importer = AssetImporter.GetAtPath("Assets/Resources/UI/ResurfaceTitleLogo.png") as TextureImporter;
                if (importer != null && (importer.textureType != TextureImporterType.Default || !importer.alphaIsTransparency || importer.mipmapEnabled))
                {
                    importer.textureType = TextureImporterType.Default;
                    importer.alphaIsTransparency = true;
                    importer.mipmapEnabled = false;
                    importer.SaveAndReimport();
                    logoTex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Resources/UI/ResurfaceTitleLogo.png");
                }
                Transform logo = branding.Find("Title Logo");
                if (logo != null && logo.TryGetComponent<RawImage>(out var raw))
                {
                    raw.texture = logoTex;
                    raw.color = Color.white;
                    raw.raycastTarget = false;
                    float aspect = logoTex.height > 0 ? logoTex.width / (float)logoTex.height : 2.85f;
                    raw.rectTransform.anchoredPosition = new Vector2(0f, 342f);
                    raw.rectTransform.sizeDelta = new Vector2(780f, 780f / aspect);
                    EditorUtility.SetDirty(raw);
                    EditorUtility.SetDirty(raw.rectTransform);
                }
            }
            branding.gameObject.SetActive(false);
        }
        // Ensure PreyEdgeHighlight material exists in Resources so standalone builds never strip the custom rim shader.
        const string rimMatPath = "Assets/Resources/PreyEdgeHighlight.mat";
        if (AssetDatabase.LoadAssetAtPath<Material>(rimMatPath) == null)
        {
            Shader rimShader = Shader.Find("SwitchShark/Prey Edge Highlight");
            if (rimShader != null)
            {
                var rimMat = new Material(rimShader) { name = "PreyEdgeHighlight" };
                rimMat.SetColor("_RimColor", new Color(0.28f, 1f, 0.56f, 0.42f));
                rimMat.SetFloat("_RimPower", 2.6f);
                rimMat.SetFloat("_RimThreshold", 0.22f);
                AssetDatabase.CreateAsset(rimMat, rimMatPath);
            }
        }

        EditorUtility.SetDirty(hud);
        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = root;
        Debug.Log("[GameplayHudSceneBuilder] Saved full editable HUD. Play reuses the saved UI.");
    }

    static void RefreshOceanDepthTexture(DepthHud navigation, GameManager manager)
    {
        // Match the real feeding boundary used by the prey spawner and game state.
        float maximum = OceanZones.OceanDepth(OceanZones.SeabedY);
        float sunlightEnd = 200f / maximum;
        float twilightEnd = 1000f / maximum;
        float split = OceanZones.OceanDepth(manager.MaxHeight - GameManager.FeedingZoneDepth) / maximum;
        var texture = new Texture2D(4, 256, TextureFormat.RGB24, false);
        for (int y = 0; y < texture.height; y++)
        {
            float depth = 1f - y / (texture.height - 1f);
            Color colour = depth < sunlightEnd
                ? Color.Lerp(new Color(0.42f, 0.82f, 0.92f), new Color(0.18f, 0.64f, 0.82f), depth / sunlightEnd)
                : depth < split
                ? Color.Lerp(new Color(0.12f, 0.56f, 0.76f), new Color(0.08f, 0.40f, 0.65f), Mathf.InverseLerp(sunlightEnd, split, depth))
                : depth < twilightEnd
                ? Color.Lerp(new Color(0.06f, 0.28f, 0.50f), new Color(0.025f, 0.16f, 0.32f), Mathf.InverseLerp(split, twilightEnd, depth))
                : Color.Lerp(new Color(0.02f, 0.10f, 0.22f), new Color(0.006f, 0.025f, 0.07f), Mathf.InverseLerp(twilightEnd, 1f, depth));
            for (int x = 0; x < texture.width; x++) texture.SetPixel(x, y, colour);
        }
        texture.Apply();
        const string path = "Assets/UI/HUD/DepthGauge.png";
        System.IO.File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        var fields = new SerializedObject(navigation);
        var gauge = fields.FindProperty("gauge").objectReferenceValue as RectTransform;
        if (gauge != null && gauge.TryGetComponent<RawImage>(out var image))
        {
            image.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            EditorUtility.SetDirty(image);
        }
    }

    static void Persist(Sprite sprite, string name)
    {
        if (sprite == null || AssetDatabase.Contains(sprite)) return;
        string path = AssetDatabase.GenerateUniqueAssetPath("Assets/UI/HUD/Generated/" + name + ".asset");
        Texture2D texture = sprite.texture;
        if (!AssetDatabase.Contains(texture)) AssetDatabase.CreateAsset(texture, path);
        else path = AssetDatabase.GetAssetPath(texture);
        sprite.name = name;
        AssetDatabase.AddObjectToAsset(sprite, path);
        EditorUtility.SetDirty(texture);
    }
}
