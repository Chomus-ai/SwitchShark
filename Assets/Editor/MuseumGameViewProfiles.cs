using System;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>Editor previews for laptop testing and the museum's single three-monitor display surface.</summary>
public static class MuseumGameViewProfiles
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string Laptop = "Laptop - 2K 16:10";
    private const string Museum = "Museum monitor - 3 x 4K";
    private const string OldMuseum = "Museum wall - three 4K screens";

    [MenuItem("SwitchShark/Preview Display/Laptop - 2K 16:10 (2560 x 1600)")]
    public static void UseLaptop() => Select(false);

    [MenuItem("SwitchShark/Preview Display/Museum monitor - 3 x 4K (11520 x 2160)")]
    public static void UseMuseum() => Select(true);

    private static void Select(bool museum)
    {
        // Unity exposes custom Game view sizes through its editor API, which is internal.
        Assembly editor = typeof(Editor).Assembly;
        Type sizesType = editor.GetType("UnityEditor.GameViewSizes", true);
        Type singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType);
        object sizes = singleton.GetProperty("instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).GetValue(null);
        Type groupType = editor.GetType("UnityEditor.GameViewSizeGroupType", true);
        object group = sizesType.GetMethod("GetGroup").Invoke(sizes, new[] { Enum.Parse(groupType, "Standalone") });

        EnsureProfile(editor, group, Museum, 11520, 2160, OldMuseum);
        EnsureProfile(editor, group, Laptop, 2560, 1600, null);
        singleton.GetMethod("Save", Flags).Invoke(sizes, new object[] { true });

        string[] texts = (string[])group.GetType().GetMethod("GetDisplayTexts").Invoke(group, null);
        int index = Array.FindIndex(texts, text => text.Contains(museum ? Museum : Laptop));
        Type viewType = editor.GetType("UnityEditor.GameView", true);
        EditorWindow view = Resources.FindObjectsOfTypeAll(viewType).Cast<EditorWindow>().FirstOrDefault()
            ?? EditorWindow.GetWindow(viewType);
        viewType.GetProperty("selectedSizeIndex", Flags).SetValue(view, index);
        view.Repaint();
        Debug.Log(museum ? "Museum preview: one 11520 x 2160 picture across three 4K monitors."
                         : "Laptop play-test preview: 2560 x 1600 (16:10).");
    }

    private static void EnsureProfile(Assembly editor, object group, string label, int width, int height, string oldLabel)
    {
        Type groupType = group.GetType();
        string[] texts = (string[])groupType.GetMethod("GetDisplayTexts").Invoke(group, null);
        if (texts.Any(text => text.Contains(label))) return;
        int oldIndex = oldLabel != null ? Array.FindIndex(texts, text => text.Contains(oldLabel)) : -1;
        if (oldIndex >= 0)
        {
            int builtins = (int)groupType.GetMethod("GetBuiltinCount").Invoke(group, null);
            if (oldIndex >= builtins) groupType.GetMethod("RemoveCustomSize").Invoke(group, new object[] { oldIndex - builtins });
        }
        Type sizeType = editor.GetType("UnityEditor.GameViewSize", true);
        Type kindType = editor.GetType("UnityEditor.GameViewSizeType", true);
        ConstructorInfo constructor = sizeType.GetConstructor(Flags, null,
            new[] { kindType, typeof(int), typeof(int), typeof(string) }, null);
        object item = constructor.Invoke(new object[] { Enum.Parse(kindType, "FixedResolution"), width, height, label });
        groupType.GetMethod("AddCustomSize").Invoke(group, new[] { item });
    }
}
