using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Saves the gameplay HUD into the current scene so it can be edited before Play.</summary>
public static class GameplayHudSceneBuilder
{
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
            if (guide != null) Undo.RegisterFullObjectHierarchyUndo(guide.gameObject, "Fit opening control guide");
            menu.ApplyOpeningGuideLayout();
        }

        // Procedurally created sprites must become assets to survive closing/reopening Unity.
        if (!AssetDatabase.IsValidFolder("Assets/UI/HUD/Generated"))
            AssetDatabase.CreateFolder("Assets/UI/HUD", "Generated");
        var serialized = new SerializedObject(hud);
        foreach (string field in new[] { "circleSprite", "ringSprite", "arrowSprite" })
            Persist(serialized.FindProperty(field).objectReferenceValue as Sprite, field);
        var root = serialized.FindProperty("root").objectReferenceValue as GameObject;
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
            Undo.RecordObject(branding.gameObject, "Preview gameplay UI");
            branding.gameObject.SetActive(false);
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
