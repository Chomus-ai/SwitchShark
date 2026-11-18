using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Playback/deformation checks adapted from the source repository's animation validator.
public static class StudentModelAnimationValidation
{
    const string Pending = "SwitchShark.StudentModelValidation";

    [InitializeOnLoadMethod]
    static void Register() => EditorApplication.playModeStateChanged += OnPlayModeChanged;

    [MenuItem("SwitchShark/Student Models/Validate Animations")]
    public static void Run()
    {
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        ValidateClips(StudentModelAnimationSetup.Fbx,
            new[] { "Swim", "Glide", "SwimFast", "TurnLeft", "TurnRight", "Eat" }, "Eat");
        ValidateClips("Assets/Creatures/HDMarineLifeAssets/eel_like_fish.fbx",
            new[] { "Swim", "Glide", "TurnLeft", "TurnRight" }, null);
        ValidateClips("Assets/Creatures/HDMarineLifeAssets/deep_sea_prawn.fbx",
            new[] { "Idle", "Swim", "Feed", "TailFlip" }, "TailFlip");
        ValidateClips("Assets/Creatures/HDMarineLifeAssets/lanternfish.fbx", new[] { "Swim" }, null);
        foreach (string name in new[] { "HDShark", "HDEel", "HDPrawn" })
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Creatures/" + name + ".prefab");
            var animators = prefab.GetComponentsInChildren<Animator>(true).Where(a => a.enabled).ToArray();
            Require(animators.Length == 1 && animators[0].runtimeAnimatorController != null,
                name + " must have one active Animator with a controller.");
            Require(!animators[0].applyRootMotion, name + " must use game-controlled movement.");
            Require(prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true)
                .All(s => s.bones.All(b => b != null && b.IsChildOf(animators[0].transform))),
                name + " has skin bones outside the active Animator's hierarchy.");
        }
        string previousScene = EditorSceneManager.GetActiveScene().path;
        EditorSceneManager.OpenScene("Assets/Scenes/SwitchShark.unity");
        var bridge = UnityEngine.Object.FindFirstObjectByType<SharkSwimAnimator>();
        Require(bridge != null, "Gameplay scene is missing the shark animation bridge.");
        var references = new SerializedObject(bridge);
        var sceneAnimator = references.FindProperty("animator").objectReferenceValue as Animator;
        var movement = references.FindProperty("shark").objectReferenceValue as SharkRise;
        Require(sceneAnimator != null && sceneAnimator.enabled && sceneAnimator.runtimeAnimatorController != null &&
            sceneAnimator.runtimeAnimatorController.animationClips.Select(c => c.name).Distinct().Count() == 6,
            "Gameplay scene is not connected to the six-clip controller.");
        Require(movement != null && movement.GetComponent<SharkEater>() != null,
            "Gameplay movement/eating references are missing.");
        Debug.Log("STUDENT CHECK: existing gameplay scene references are connected.");
        // Use an empty scene: validation must not connect to or restart the Arduino.
        SessionState.SetString(Pending + ".scene", previousScene);
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetBool(Pending, true);
        EditorApplication.EnterPlaymode();
    }

    static void ValidateClips(string path, string[] expected, string oneShot)
    {
        var clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
            .Where(c => !c.name.StartsWith("__preview")).ToArray();
        Require(clips.Select(c => c.name).OrderBy(n => n).SequenceEqual(expected.OrderBy(n => n)),
            "Incorrect imported clip set: " + path);
        foreach (var clip in clips)
            Require(clip.length > 0f && clip.isLooping == (clip.name != oneShot),
                "Invalid duration/looping for " + path + ":" + clip.name);
    }

    static void OnPlayModeChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Pending, false)) return;
        if (state == PlayModeStateChange.EnteredPlayMode) EditorApplication.delayCall += ValidateRuntime;
        if (state == PlayModeStateChange.EnteredEditMode)
        {
            SessionState.SetBool(Pending, false);
            if (Application.isBatchMode) EditorApplication.Exit(0);
            else
            {
                string scene = SessionState.GetString(Pending + ".scene", "");
                if (!string.IsNullOrEmpty(scene)) EditorSceneManager.OpenScene(scene);
            }
        }
    }

    static void SetReference(UnityEngine.Object target, string property, UnityEngine.Object value)
    {
        var serialized = new SerializedObject(target);
        serialized.FindProperty(property).objectReferenceValue = value;
        serialized.ApplyModifiedPropertiesWithoutUndo();
    }

    static void ValidateRuntime()
    {
        try
        {
            var root = new GameObject("Student Animation Integration");
            root.SetActive(false);
            var manager = root.AddComponent<GameManager>();
            var movement = root.AddComponent<SharkRise>();
            var eater = root.AddComponent<SharkEater>();
            SetReference(manager, "shark", root.transform);
            SetReference(movement, "gameManager", manager);
            SetReference(eater, "gameManager", manager);
            var shark = UnityEngine.Object.Instantiate(
                AssetDatabase.LoadAssetAtPath<GameObject>(StudentModelAnimationSetup.Fbx), root.transform);
            var animator = shark.GetComponent<Animator>();
            animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/AnimationControllers/SharkAnimator.controller");
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            var driver = shark.AddComponent<SharkAnimationController>();
            var bridge = root.AddComponent<SharkSwimAnimator>();
            SetReference(bridge, "shark", movement);
            SetReference(bridge, "animator", animator);
            root.SetActive(true);
            animator.Rebind();
            animator.Update(0f);
            var position = root.transform.position;
            var rotation = root.transform.rotation;
            var jaw = shark.GetComponentsInChildren<Transform>().First(t => t.name == "jaw");

            void CheckBlend(float speed, float turn, string expected)
            {
                animator.SetFloat("Speed", speed);
                animator.SetFloat("Turn", turn);
                animator.SetFloat("SwimRate", 1f);
                animator.Play("Locomotion", 0, 0f);
                animator.Update(0f);
                var strongest = animator.GetCurrentAnimatorClipInfo(0).OrderByDescending(c => c.weight).First();
                Require(strongest.clip.name == expected && strongest.weight > 0.95f, "Wrong blend: " + expected);
            }
            CheckBlend(0f, 0f, "Glide");
            CheckBlend(0.5f, 0f, "Swim");
            CheckBlend(1f, 0f, "SwimFast");
            CheckBlend(0.5f, -1f, "TurnLeft");
            CheckBlend(0.5f, 1f, "TurnRight");
            foreach (string turn in new[] { "TurnLeft", "TurnRight" })
            {
                CheckBlend(0.5f, turn == "TurnLeft" ? -1f : 1f, turn);
                var fins = shark.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("pectoral_")).ToArray();
                Require(fins.Length == 4, "Missing independent fin roots/tips.");
                var initial = fins.Select(t => t.localRotation).ToArray();
                var excursion = new float[fins.Length];
                for (int i = 0; i < 80; i++)
                {
                    animator.Update(1f / 60f);
                    for (int j = 0; j < fins.Length; j++)
                        excursion[j] = Mathf.Max(excursion[j], Quaternion.Angle(initial[j], fins[j].localRotation));
                }
                Require(excursion.All(a => a > 8f), turn + " has static fins after import.");
            }
            Debug.Log("STUDENT CHECK: five locomotion blends and independent turning fin deformation passed.");

            CheckBlend(0f, 0f, "Glide");
            var gills = shark.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("gill_")).ToArray();
            var closedGills = gills.Select(t => t.localScale.x).ToArray();
            animator.Update(animator.runtimeAnimatorController.animationClips.First(c => c.name == "Glide").length * .25f);
            Require(gills.Length == 2 && gills.Select((t, i) => Mathf.Abs(t.localScale.x - closedGills[i])).All(d => d > .01f),
                "Gill ventilation is missing during glide.");
            CheckBlend(0f, 0f, "Glide");
            driver.SetLocomotion(0f, 0f);
            Quaternion closedJaw = jaw.localRotation;
            Require(driver.Feed() && !driver.Feed(), "Feeding must reject repeat input while queued.");
            CheckFeeding(animator, driver, jaw, closedJaw);
            manager.RequestStart();
            var food = new GameObject("Test prey");
            food.AddComponent<Edible>();
            var collider = food.AddComponent<BoxCollider>();
            eater.SendMessage("OnTriggerEnter", collider);
            Require(eater.EatenCount == 1 && driver.IsFeeding, "Consuming prey did not trigger the bite animation.");
            CheckFeeding(animator, driver, jaw, closedJaw);
            Require((root.transform.position - position).sqrMagnitude < 1e-8f &&
                Quaternion.Angle(root.transform.rotation, rotation) < 0.1f, "Animation moved the gameplay root.");
            Debug.Log("STUDENT CHECK: gills, stationary bite, jaw recovery, repeat input and actual prey-consumption event passed.");
            UnityEngine.Object.Destroy(root);
            ValidateMarine("eel_like_fish", "EelLikeFish", new[] { "Swim", "Glide", "TurnLeft", "TurnRight" });
            ValidateMarine("deep_sea_prawn", "DeepSeaPrawn", new[] { "Idle", "Swim", "Feed", "TailFlip" });
            Debug.Log("STUDENT CHECK: ALL PASSED");
            EditorApplication.ExitPlaymode();
        }
        catch (Exception error)
        {
            SessionState.SetBool(Pending, false);
            Debug.LogException(error);
            if (Application.isBatchMode) EditorApplication.Exit(1);
            else EditorApplication.ExitPlaymode();
        }
    }

    static void CheckFeeding(Animator animator, SharkAnimationController driver, Transform jaw, Quaternion closed)
    {
        float maximum = 0f;
        var tick = typeof(SharkAnimationController).GetMethod("Update",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        for (int i = 0; i < 210; i++)
        {
            animator.Update(1f / 60f);
            tick.Invoke(driver, null);
            maximum = Mathf.Max(maximum, Quaternion.Angle(closed, jaw.localRotation));
        }
        Require(maximum > 15f && !driver.IsFeeding && Quaternion.Angle(closed, jaw.localRotation) < 1f &&
            animator.GetCurrentAnimatorStateInfo(0).IsName("Locomotion"), "Bite/jaw/recovery failed.");
    }

    static void ValidateMarine(string model, string controller, string[] clips)
    {
        var animal = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Creatures/HDMarineLifeAssets/" + model + ".fbx"));
        var animator = animal.GetComponent<Animator>();
        animator.runtimeAnimatorController = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
            "Assets/AnimationControllers/" + controller + ".controller");
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var driver = animal.AddComponent<MarineAnimalAnimator>();
        driver.availableClips = clips;
        animator.Rebind();
        animator.Update(0f);
        var skin = animal.GetComponentInChildren<SkinnedMeshRenderer>();
        var before = new Mesh();
        var after = new Mesh();
        foreach (string clip in clips)
        {
            Require(driver.Play(clip, 0f), "Cannot play " + model + ":" + clip);
            animator.Update(.01f);
            Require(animator.GetCurrentAnimatorStateInfo(0).IsName(clip), "Incorrect marine animation state.");
            skin.BakeMesh(before);
            animator.Update(animator.runtimeAnimatorController.animationClips.First(c => c.name == clip).length * .23f);
            skin.BakeMesh(after);
            var a = before.vertices;
            var b = after.vertices;
            Require(a.Where((v, i) => (v - b[i]).sqrMagnitude > 1e-10f).Any(), model + ":" + clip + " has no skin deformation.");
        }
        Require(!driver.Play("Unknown"), "Unknown clip should be rejected.");
        if (clips.Contains("TailFlip"))
        {
            driver.Play("TailFlip", 0f);
            for (int i = 0; i < 300; i++) animator.Update(1f / 60f);
            Require(animator.GetCurrentAnimatorStateInfo(0).IsName("Idle"), "TailFlip did not recover to Idle.");
        }
        UnityEngine.Object.Destroy(before);
        UnityEngine.Object.Destroy(after);
        UnityEngine.Object.Destroy(animal);
        Debug.Log("STUDENT CHECK: " + model + " states, skinned deformation and recovery passed.");
    }

    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
