using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

// Adapted from Lantern-Shark-3D-Mesh at 874eb799f4a2d0cf17135405c4cdc0851ec807b2.
// Retains SwitchShark GUIDs, model scales, material remaps and scene references.
public static class StudentModelAnimationSetup
{
    public const string Fbx = "Assets/Creatures/HDSharkAssets/lantern_shark.fbx";
    static readonly string[] Names = { "Swim", "Glide", "SwimFast", "TurnLeft", "TurnRight", "Eat" };

    [MenuItem("SwitchShark/Student Models/Import Animations")]
    public static void Build()
    {
        var shark = BuildController();
        UpdatePrefab("Assets/Creatures/HDShark.prefab", shark, Names, true);
        Marine("eel_like_fish", "EelLikeFish", "HDEel", "Swim",
            new[] { "Swim", "Glide", "TurnLeft", "TurnRight" });
        Marine("deep_sea_prawn", "DeepSeaPrawn", "HDPrawn", "Swim",
            new[] { "Idle", "Swim", "Feed", "TailFlip" });
        AssetDatabase.SaveAssets();
        Debug.Log("STUDENT MODELS: animation setup complete.");
    }

    public static AnimatorController BuildController()
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(Fbx);
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = true;
        // Use the source takes, not the old single-clip override. Preserve take names.
        var takes = importer.defaultClipAnimations;
        foreach (string name in Names)
            if (!takes.Any(t => ClipName(t.takeName) == name))
                throw new InvalidOperationException($"Missing {name} take in {Fbx}. Rebuild the model first.");
        foreach (var take in takes)
        {
            take.name = ClipName(take.takeName);
            take.loopTime = take.name != "Eat";
            take.keepOriginalOrientation = true;
            take.keepOriginalPositionXZ = true;
            take.keepOriginalPositionY = true;
        }
        importer.clipAnimations = takes;
        importer.SaveAndReimport();
        var clips = AssetDatabase.LoadAllAssetsAtPath(Fbx).OfType<AnimationClip>()
            .Where(c => Names.Contains(c.name)).ToDictionary(c => c.name);
        foreach (string name in Names)
            if (!clips.ContainsKey(name)) throw new InvalidOperationException($"Clip {name} failed to import.");

        string controllerPath = "Assets/AnimationControllers/SharkAnimator.controller";
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        // Retain the asset GUID so existing scene/prefab references continue to work.
        foreach (var sub in AssetDatabase.LoadAllAssetsAtPath(controllerPath))
            if (sub != controller) UnityEngine.Object.DestroyImmediate(sub, true);
        controller.parameters = Array.Empty<AnimatorControllerParameter>();
        var machine = new AnimatorStateMachine { name = "Base Layer", hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(machine, controller);
        controller.layers = new[] { new AnimatorControllerLayer { name = "Base Layer", stateMachine = machine, defaultWeight = 1f } };
        controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
        controller.AddParameter("Turn", AnimatorControllerParameterType.Float);
        controller.AddParameter("SwimRate", AnimatorControllerParameterType.Float);
        controller.AddParameter("Eat", AnimatorControllerParameterType.Trigger);
        var parameters = controller.parameters;
        parameters[0].defaultFloat = 0.5f;
        parameters[2].defaultFloat = 1f;
        controller.parameters = parameters;

        var locomotion = machine.AddState("Locomotion", new Vector3(280, 80));
        var blend = new BlendTree
        {
            name = "Steering", blendType = BlendTreeType.Simple1D,
            blendParameter = "Turn", useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(blend, controller);
        var speedBlend = new BlendTree
        {
            name = "Straight Swimming", blendType = BlendTreeType.Simple1D,
            blendParameter = "Speed", useAutomaticThresholds = false
        };
        AssetDatabase.AddObjectToAsset(speedBlend, controller);
        speedBlend.AddChild(clips["Glide"], 0f);
        speedBlend.AddChild(clips["Swim"], 0.5f);
        speedBlend.AddChild(clips["SwimFast"], 1f);
        // Steering retains the full fin/body turn at any movement speed.
        blend.AddChild(clips["TurnLeft"], -1f);
        blend.AddChild(speedBlend, 0f);
        blend.AddChild(clips["TurnRight"], 1f);
        locomotion.motion = blend;
        locomotion.speedParameter = "SwimRate";
        locomotion.speedParameterActive = true;
        machine.defaultState = locomotion;
        var eat = machine.AddState("Eat", new Vector3(560, 80));
        eat.motion = clips["Eat"];
        var enter = machine.AddAnyStateTransition(eat);
        enter.AddCondition(AnimatorConditionMode.If, 0, "Eat");
        enter.hasExitTime = false;
        enter.duration = 0.12f;
        enter.canTransitionToSelf = false;
        var exit = eat.AddTransition(locomotion);
        exit.hasExitTime = true;
        exit.exitTime = 1f;
        exit.duration = 0.18f;
        EditorUtility.SetDirty(controller);
        AssetDatabase.SaveAssets();
        Debug.Log("SHARK: imported " + string.Join(", ", Names));
        return controller;
    }

    static void Marine(string model, string controllerName, string prefab, string defaultState, string[] names)
    {
        string path = "Assets/Creatures/HDMarineLifeAssets/" + model + ".fbx";
        var importer = (ModelImporter)AssetImporter.GetAtPath(path);
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.importAnimation = true;
        var takes = importer.defaultClipAnimations;
        foreach (string name in names)
            if (!takes.Any(t => ClipName(t.takeName) == name))
                throw new InvalidOperationException("Missing " + name + " take in " + path);
        foreach (var take in takes)
        {
            take.name = ClipName(take.takeName);
            take.loopTime = take.name != "TailFlip";
            take.keepOriginalOrientation = true;
            take.keepOriginalPositionXZ = true;
            take.keepOriginalPositionY = true;
        }
        importer.clipAnimations = takes;
        importer.SaveAndReimport();
        var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .Where(c => names.Contains(c.name)).ToDictionary(c => c.name);
        string controllerPath = "Assets/AnimationControllers/" + controllerName + ".controller";
        var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
        if (controller == null) controller = AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(controllerPath))
            if (asset != controller) UnityEngine.Object.DestroyImmediate(asset, true);
        controller.parameters = Array.Empty<AnimatorControllerParameter>();
        var machine = new AnimatorStateMachine { name = "Base Layer", hideFlags = HideFlags.HideInHierarchy };
        AssetDatabase.AddObjectToAsset(machine, controller);
        controller.layers = new[] { new AnimatorControllerLayer
            { name = "Base Layer", stateMachine = machine, defaultWeight = 1f } };
        foreach (string name in names)
        {
            var state = machine.AddState(name);
            state.motion = clips[name];
            if (name == defaultState) machine.defaultState = state;
        }
        if (names.Contains("TailFlip"))
        {
            var flip = machine.states.First(s => s.state.name == "TailFlip").state;
            var recovery = flip.AddTransition(machine.states.First(s => s.state.name == "Idle").state);
            recovery.hasExitTime = true;
            recovery.exitTime = 1f;
            recovery.duration = 0.15f;
        }
        EditorUtility.SetDirty(controller);
        UpdatePrefab("Assets/Creatures/" + prefab + ".prefab", controller, names, false);
        Debug.Log("STUDENT MODELS: " + model + " clips: " + string.Join(", ", names));
    }

    static void UpdatePrefab(string path, AnimatorController controller, string[] clips, bool shark)
    {
        var root = PrefabUtility.LoadPrefabContents(path);
        try
        {
            // Bind at the imported model root, where the animation bone paths begin.
            var skin = root.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin == null || skin.rootBone == null)
                throw new InvalidOperationException("Missing skin/rig in " + path);
            var animator = skin.rootBone.GetComponentInParent<Animator>(true);
            if (animator == null) throw new InvalidOperationException("Missing Animator in " + path);
            foreach (var other in root.GetComponentsInChildren<Animator>(true))
                if (other != animator) other.enabled = false;
            animator.enabled = true;
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            if (shark)
            {
                if (animator.GetComponent<SharkAnimationController>() == null)
                    animator.gameObject.AddComponent<SharkAnimationController>();
            }
            else
            {
                var driver = animator.GetComponent<MarineAnimalAnimator>();
                if (driver == null) driver = animator.gameObject.AddComponent<MarineAnimalAnimator>();
                driver.availableClips = clips;
            }
            PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static string ClipName(string take) => take.Substring(take.LastIndexOf('|') + 1);
}
