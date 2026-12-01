using UnityEditor;

/// <summary>Builds the shared gameplay HUD without creating a separate map canvas.</summary>
public static class HudBuilder
{
    [MenuItem("SwitchShark/Build gameplay HUD")]
    public static void BuildMenu() => GameplayHudSceneBuilder.UseBottomLayout();
}
