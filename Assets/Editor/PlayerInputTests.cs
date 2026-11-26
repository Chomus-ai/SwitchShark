#if UNITY_INCLUDE_TESTS
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TMPro;

public class PlayerInputTestHardware : ControllerInputProvider
{
    public bool IsConnected;
    public bool Action;
    public float X = 0.4f;
    public float Y = -0.6f;
    public int Calibrations;
    public override bool Connected => IsConnected;
    public override bool ActionPressedThisFrame => Action;
    public override bool RockedThisFrame => false;
    public override float Steer => X;
    public override float Pitch => Y;
    public override float Stillness => 1f;
    public override void ResetRock() { }
    public override void CalibrateTilt() => Calibrations++;
}

public class PlayerInputTestCutscene : Cutscene
{
    public int Skips;
    public override bool IsPlaying { get; } = false;
    public override bool CanSkip => true;
    public override void Play(Action onComplete = null) { }
    public override void Skip() => Skips++;
    public override void Stop() { }
}

public class PlayerInputTests
{
    private GameObject root;
    private PlayerInputProvider input;
    private PlayerInputTestHardware hardware;
    private GameManager manager;
    private Keyboard keyboard;
    private Mouse mouse;
    private InputSettings previousSettings;
    private InputSettings testSettings;
    private HideFlags previousSettingsFlags;

    [SetUp]
    public void SetUp()
    {
        previousSettings = InputSystem.settings;
        previousSettingsFlags = previousSettings.hideFlags;
        // The Input System destroys its default temporary settings when replaced.
        previousSettings.hideFlags = HideFlags.None;
        testSettings = UnityEngine.Object.Instantiate(previousSettings);
        InputSystem.settings = testSettings;
        // Exercise real player frame transitions, including button-down edges,
        // instead of the editor's independent input state buffers.
        testSettings.SetInternalFeatureFlag("RUN_PLAYER_UPDATES_IN_EDIT_MODE", true);
        keyboard = InputSystem.AddDevice<Keyboard>();
        mouse = InputSystem.AddDevice<Mouse>();
        root = new GameObject("Input test");
        manager = root.AddComponent<GameManager>();
        input = root.AddComponent<PlayerInputProvider>();
        hardware = root.AddComponent<PlayerInputTestHardware>();
        SetField(input, "hardwareInput", hardware);
        SetField(input, "gameManager", manager);
        SetField(manager, "input", input);
        SetField(manager, "shark", root.transform);
    }

    [TearDown]
    public void TearDown()
    {
        UnityEngine.Object.DestroyImmediate(root);
        InputSystem.RemoveDevice(keyboard);
        InputSystem.RemoveDevice(mouse);
        testSettings.SetInternalFeatureFlag("RUN_PLAYER_UPDATES_IN_EDIT_MODE", false);
        InputSystem.settings = previousSettings;
        previousSettings.hideFlags = previousSettingsFlags;
        UnityEngine.Object.DestroyImmediate(testSettings);
    }

    [Test]
    public void PlayerMustChooseAControlModeBeforeStarting()
    {
        Keys(Key.Space, Key.W);
        hardware.IsConnected = hardware.Action = true;
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Unselected));
        Assert.That(input.Connected, Is.False);
        Assert.That(input.ActionPressedThisFrame, Is.False);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
        manager.RequestStart();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title));
    }

    [Test]
    public void MissingArduinoRejectsDesktopInputAndBlocksStarting()
    {
        input.Mode = PlayerInputProvider.ControlMode.Arduino;
        Keys(Key.W, Key.D, Key.Space);
        Pointer(1f, 1f, MouseButton.Right);
        Assert.That(input.Connected, Is.False);
        Assert.That(input.ActionPressedThisFrame, Is.False);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
        manager.RequestStart();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title));
    }

    [Test]
    public void ArduinoModeUsesOnlyHardwareAndDoesNotFallBackOnDisconnect()
    {
        input.Mode = PlayerInputProvider.ControlMode.Arduino;
        hardware.IsConnected = hardware.Action = true;
        Keys(Key.W, Key.D);
        Assert.That(input.Connected, Is.True);
        Assert.That(input.Steer, Is.EqualTo(hardware.X));
        Assert.That(input.Pitch, Is.EqualTo(hardware.Y));
        Assert.That(input.ActionPressedThisFrame, Is.True);
        input.CalibrateTilt();
        Assert.That(hardware.Calibrations, Is.EqualTo(1));

        hardware.IsConnected = false;
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Arduino));
        Assert.That(input.Connected, Is.False);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
        Assert.That(input.ActionPressedThisFrame, Is.False);
    }

    [Test]
    public void DesktopModeIgnoresAConnectedArduino()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        hardware.IsConnected = hardware.Action = true;
        Assert.That(input.Connected, Is.True);
        Assert.That(input.ActionPressedThisFrame, Is.False);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
        input.CalibrateTilt();
        Assert.That(hardware.Calibrations, Is.Zero);
    }

    [TestCase(Key.W, 0f, 1f)]
    [TestCase(Key.S, 0f, -1f)]
    [TestCase(Key.A, -1f, 0f)]
    [TestCase(Key.D, 1f, 0f)]
    [TestCase(Key.UpArrow, 0f, 1f)]
    [TestCase(Key.DownArrow, 0f, -1f)]
    [TestCase(Key.LeftArrow, -1f, 0f)]
    [TestCase(Key.RightArrow, 1f, 0f)]
    public void KeyboardSteersAndPitches(Key key, float steer, float pitch)
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(key);
        Assert.That(input.Steer, Is.EqualTo(steer));
        Assert.That(input.Pitch, Is.EqualTo(pitch));
    }

    [Test]
    public void OppositeKeysCancel()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(Key.W, Key.S, Key.A, Key.D);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
    }

    [TestCase(Key.Space)]
    [TestCase(Key.Enter)]
    [TestCase(Key.NumpadEnter)]
    public void KeyboardStartsTheGame(Key key)
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(key);
        Assert.That(input.ActionPressedThisFrame, Is.True);
        Invoke(manager, "Update");
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Rise));
    }

    [TestCase(0f, 0f, -1f, -1f)]
    [TestCase(1f, 1f, 1f, 1f)]
    [TestCase(0.5f, 0.5f, 0f, 0f)]
    [TestCase(0.52f, 0.48f, 0f, 0f)]
    public void RightMouseSteersWithACentreDeadzone(float x, float y, float steer, float pitch)
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Pointer(x, y, MouseButton.Right);
        Assert.That(input.Steer, Is.EqualTo(steer).Within(0.0001f));
        Assert.That(input.Pitch, Is.EqualTo(pitch).Within(0.0001f));
    }

    [Test]
    public void ReleasingRightMouseStopsMouseSteering()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Pointer(1f, 1f, MouseButton.Right);
        Assert.That(input.Steer, Is.EqualTo(1f));
        InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(Screen.width, Screen.height) });
        InputSystem.Update();
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
    }

    [Test]
    public void KeyboardAndMouseInputIsClamped()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(Key.D, Key.W);
        Pointer(1f, 1f, MouseButton.Right);
        Assert.That(input.Steer, Is.EqualTo(1f));
        Assert.That(input.Pitch, Is.EqualTo(1f));
    }

    [Test]
    public void ClickingAControlOptionDoesNotStartTheGame()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Pointer(0.5f, 0.5f, MouseButton.Left);
        Assert.That(input.ActionPressedThisFrame, Is.False);
        Invoke(manager, "Update");
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title));
    }

    [Test]
    public void LeftClickIsAnActionDuringPlay()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        manager.RequestStart();
        Pointer(0.5f, 0.5f, MouseButton.Left);
        Assert.That(input.ActionPressedThisFrame, Is.True);
    }

    [Test]
    public void AStartPressCannotSkipTheIntroOnTheSameFrame()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        var cutscene = root.AddComponent<PlayerInputTestCutscene>();
        SetField(manager, "openingCutscene", cutscene);
        manager.RequestStart();
        manager.RequestStart();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Intro));
        Assert.That(cutscene.Skips, Is.Zero);
    }

    [Test]
    public void AStartPressDoesNotAlsoBoostTheShark()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        var shark = root.AddComponent<SharkRise>();
        SetField(shark, "gameManager", manager);
        Invoke(shark, "Start");
        Invoke(shark, "OnEnable");
        try
        {
            Keys(Key.Space);
            manager.RequestStart();
            Invoke(shark, "Update");
            Assert.That(shark.BoostFraction, Is.Zero);
            Assert.That(shark.CurrentSpeed, Is.Zero);
        }
        finally { Invoke(shark, "OnDisable"); }
    }

    [Test]
    public void MainSceneHasSelectedInputAndBothOpeningGuidesWired()
    {
        Scene previous = SceneManager.GetActiveScene();
        Scene scene = EditorSceneManager.OpenScene("Assets/Scenes/SwitchShark.unity", OpenSceneMode.Additive);
        try
        {
            GameObject[] roots = scene.GetRootGameObjects();
            GameManager sceneManager = roots.SelectMany(go => go.GetComponentsInChildren<GameManager>(true)).Single();
            PlayerInputProvider sceneInput = roots.SelectMany(go => go.GetComponentsInChildren<PlayerInputProvider>(true)).Single();
            Assert.That(AssetDatabase.LoadAssetAtPath<MonoScript>("Assets/Code/ControlModeMenu.cs").GetClass(),
                        Is.EqualTo(typeof(ControlModeMenu)), "Control menu script must import as a MonoBehaviour");
            ControlModeMenu[] menus = roots.SelectMany(go => go.GetComponentsInChildren<ControlModeMenu>(true)).ToArray();
            Assert.That(menus.Length, Is.EqualTo(1), "GameManager components: " + string.Join(", ",
                        sceneManager.GetComponents<Component>().Select(component => component == null ? "Missing script" : component.GetType().FullName)));
            ControlModeMenu menu = menus.Single();
            Assert.That(sceneManager.InputProvider, Is.SameAs(sceneInput));
            Assert.That(sceneInput.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Unselected));
            var inputFields = new SerializedObject(sceneInput);
            Assert.That(inputFields.FindProperty("hardwareInput").objectReferenceValue, Is.TypeOf<ArduinoInputProvider>());
            var fields = new SerializedObject(menu);
            foreach (string field in new[] { "input", "gameManager", "steeringGuide", "boostGuide", "controlGuide", "arduinoStartPrompt" })
                Assert.That(fields.FindProperty(field).objectReferenceValue, Is.Not.Null, field);
            SerializedProperty visuals = fields.FindProperty("arduinoGuideObjects");
            Assert.That(visuals.arraySize, Is.EqualTo(4));
            for (int i = 0; i < visuals.arraySize; i++)
                Assert.That(visuals.GetArrayElementAtIndex(i).objectReferenceValue, Is.Not.Null);
        }
        finally
        {
            EditorSceneManager.CloseScene(scene, true);
            SceneManager.SetActiveScene(previous);
        }
    }

    private void Keys(params Key[] keys)
    {
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(keys));
        InputSystem.Update();
    }

    private void Pointer(float x, float y, MouseButton button)
    {
        var state = new MouseState { position = new Vector2(x * Screen.width, y * Screen.height) }.WithButton(button);
        InputSystem.QueueStateEvent(mouse, state);
        InputSystem.Update();
    }

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);

    private static void Invoke(object target, string name) =>
        target.GetType().GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
}

public class PlayerInputPlayTests
{
    [UnityTearDown]
    public IEnumerator LeavePlayMode()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator OpeningChoiceMissingArduinoAndDesktopJourneyWorkInMainScene()
    {
        yield return new EnterPlayMode(false);
        SceneManager.LoadScene("Assets/Scenes/SwitchShark.unity");
        yield return null;

        var manager = UnityEngine.Object.FindAnyObjectByType<GameManager>();
        var input = UnityEngine.Object.FindAnyObjectByType<PlayerInputProvider>();
        var menu = UnityEngine.Object.FindAnyObjectByType<ControlModeMenu>();
        var sharkTransform = (Transform)new SerializedObject(manager).FindProperty("shark").objectReferenceValue;
        var shark = sharkTransform.GetComponent<SharkRise>();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title));
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Unselected));
        GameObject canvas = GameObject.Find("Controls Canvas");
        Assert.That(canvas, Is.Not.Null);
        Button[] buttons = canvas.GetComponentsInChildren<Button>();
        Assert.That(buttons.Length, Is.EqualTo(3), "Two control choices and one Start button");
        Button arduino = buttons.Single(button => button.name == "1  Arduino");
        Button desktop = buttons.Single(button => button.name == "2  Keyboard & Mouse");
        Button start = buttons.Single(button => button.name == "START");
        Assert.That(start.interactable, Is.False);
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            ScreenCapture.CaptureScreenshot("Logs/ControlMode-Choice.png");

        // Simulate an absent controller even on a developer's machine with hardware attached.
        var inputFields = new SerializedObject(input);
        inputFields.FindProperty("hardwareInput").objectReferenceValue = null;
        inputFields.ApplyModifiedPropertiesWithoutUndo();
        arduino.onClick.Invoke();
        yield return null;
        Assert.That(start.interactable, Is.False);
        Assert.That(canvas.GetComponentsInChildren<TMP_Text>().Any(label => label.text.Contains("Arduino not detected")), Is.True);
        manager.RequestStart();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title));
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            ScreenCapture.CaptureScreenshot("Logs/ControlMode-ArduinoMissing.png");

        desktop.onClick.Invoke();
        yield return null;
        Assert.That(start.interactable, Is.True);
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.KeyboardAndMouse));
        var menuFields = new SerializedObject(menu);
        var steering = (TMP_Text)menuFields.FindProperty("steeringGuide").objectReferenceValue;
        var boost = (TMP_Text)menuFields.FindProperty("boostGuide").objectReferenceValue;
        Assert.That(steering.text, Does.Contain("W / S"));
        Assert.That(steering.text, Does.Contain("RIGHT MOUSE"));
        Assert.That(boost.text, Does.Contain("SPACE OR LEFT CLICK"));
        var visuals = menuFields.FindProperty("arduinoGuideObjects");
        for (int i = 0; i < visuals.arraySize; i++)
            Assert.That(((GameObject)visuals.GetArrayElementAtIndex(i).objectReferenceValue).activeSelf, Is.False);

        Canvas.ForceUpdateCanvases();
        var pointer = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(null, start.transform.position)
        };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        Assert.That(hits.Any(hit => hit.gameObject.GetComponent<Button>() == start), Is.True,
                    "The Start button must receive mouse clicks");
        start.onClick.Invoke();
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Intro));
        var guide = (RectTransform)menuFields.FindProperty("controlGuide").objectReferenceValue;
        float deadline = Time.realtimeSinceStartup + 25f;
        bool sawGuide = false;
        while (manager.CurrentState == GameState.Intro && Time.realtimeSinceStartup < deadline)
        {
            if (!sawGuide && guide.GetComponent<CanvasGroup>().alpha > 0.9f)
            {
                steering.ForceMeshUpdate();
                boost.ForceMeshUpdate();
                Assert.That(steering.isTextOverflowing, Is.False, "Desktop steering guide must fit");
                Assert.That(boost.isTextOverflowing, Is.False, "Desktop boost guide must fit");
                sawGuide = true;
                if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
                    ScreenCapture.CaptureScreenshot("Logs/ControlMode-DesktopGuide.png");
            }
            yield return null;
        }
        Assert.That(sawGuide, Is.True);
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Rise));
        Assert.That(shark.BoostFraction, Is.Zero, "Starting must not spend a boost");

        var previousInputBehavior = InputSystem.settings.editorInputBehaviorInPlayMode;
        var previousBackgroundBehavior = InputSystem.settings.backgroundBehavior;
        InputSystem.settings.editorInputBehaviorInPlayMode =
            InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        // Host keyboard/mouse events must not take over .current during the test.
        InputDevice[] hostDevices = InputSystem.devices.Where(device =>
            device.enabled && (device is Keyboard || device is Mouse)).ToArray();
        foreach (InputDevice device in hostDevices) InputSystem.DisableDevice(device);
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var mouse = InputSystem.AddDevice<Mouse>();
        InputSystem.EnableDevice(keyboard);
        InputSystem.EnableDevice(mouse);
        Vector3 before = shark.transform.position;
        Quaternion heading = shark.transform.rotation;
        // Editor and player updates use separate input buffers. Feed the held
        // state into each update instead of letting an editor update consume it.
        Action moveInput = () => InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.D));
        InputSystem.onBeforeUpdate += moveInput;
        try
        {
            int movementFrame = Time.frameCount + 12;
            while (Time.frameCount < movementFrame) yield return null;
        }
        finally { InputSystem.onBeforeUpdate -= moveInput; }
        Assert.That(shark.transform.position.y, Is.GreaterThan(before.y),
                    $"W must climb (mode={input.Mode}, speed={shark.CurrentSpeed}, " +
                    $"pitch={typeof(SharkRise).GetField("pitchAngle", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(shark)}, " +
                    $"keyboard={keyboard.wKey.isPressed}, current={Keyboard.current == keyboard}, active={shark.isActiveAndEnabled})");
        Assert.That(Quaternion.Angle(heading, shark.transform.rotation), Is.GreaterThan(0f), "D must turn");
        Action boostInput = () =>
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
        };
        InputSystem.onBeforeUpdate += boostInput;
        try
        {
            int boostFrame = Time.frameCount + 2;
            while (Time.frameCount < boostFrame) yield return null;
        }
        finally { InputSystem.onBeforeUpdate -= boostInput; }
        Assert.That(shark.BoostFraction, Is.GreaterThan(0f), "Left click must boost");
        InputSystem.RemoveDevice(keyboard);
        InputSystem.RemoveDevice(mouse);
        foreach (InputDevice device in hostDevices) InputSystem.EnableDevice(device);
        InputSystem.settings.editorInputBehaviorInPlayMode = previousInputBehavior;
        InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;

        manager.ResetToTitle();
        yield return null;
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Unselected));
        Assert.That(start.interactable, Is.False);
        yield return new ExitPlayMode();
    }
}
#endif
