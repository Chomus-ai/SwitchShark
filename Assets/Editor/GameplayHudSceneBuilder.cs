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

        // Procedurally created sprites must become assets to survive closing/reopening Unity.
        if (!AssetDatabase.IsValidFolder("Assets/UI/HUD/Generated"))
            AssetDatabase.CreateFolder("Assets/UI/HUD", "Generated");
        var serialized = new SerializedObject(hud);
        foreach (string field in new[] { "circleSprite", "ringSprite", "arrowSprite" })
            Persist(serialized.FindProperty(field).objectReferenceValue as Sprite, field);
        var root = serialized.FindProperty("root").objectReferenceValue as GameObject;
        foreach (Image image in root.GetComponentsInChildren<Image>(true)) Persist(image.sprite, image.name);
        foreach (TMP_Text label in root.GetComponentsInChildren<TMP_Text>(true)) label.ForceMeshUpdate();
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
