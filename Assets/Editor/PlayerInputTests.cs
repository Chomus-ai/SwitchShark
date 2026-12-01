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
    public bool Held;
    public float X = 0.4f;
    public float Y = -0.6f;
    public int Calibrations;
    public override bool Connected => IsConnected;
    public override bool ActionPressedThisFrame => Action;
    public override bool ActionHeld => Held;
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

    [TestCase(Key.W)]
    [TestCase(Key.S)]
    [TestCase(Key.A)]
    [TestCase(Key.D)]
    [TestCase(Key.UpArrow)]
    [TestCase(Key.DownArrow)]
    [TestCase(Key.LeftArrow)]
    [TestCase(Key.RightArrow)]
    public void WasdKeysAreDisabledInDesktopAutoSwim(Key key)
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(key);
        Assert.That(input.DesktopMove, Is.EqualTo(Vector2.zero));
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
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
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Day), "A new game starts in the deep at 18:00");
    }

    [Test]
    public void DesktopBoostIsHoldingLeftMouse()
    {
        Assert.That(input.ActionHeld, Is.False, "Nothing is held before a mode is chosen");
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        manager.RequestStart();
        Pointer(0.5f, 0.5f, MouseButton.Left);
        Assert.That(input.ActionHeld, Is.True);
        InputSystem.QueueStateEvent(mouse, new MouseState());
        InputSystem.Update();
        Keys(Key.LeftShift);
        Assert.That(input.ActionHeld, Is.False, "Left Shift no longer boosts with keyboard & mouse");
        Keys(Key.Space);
        Assert.That(input.ActionHeld, Is.False, "Space does not boost with keyboard & mouse");
        Keys();
        Assert.That(input.ActionHeld, Is.False);
    }

    [Test]
    public void ArduinoBoostIsHoldingTheSqueeze()
    {
        input.Mode = PlayerInputProvider.ControlMode.Arduino;
        hardware.IsConnected = true;
        Keys(Key.LeftShift);
        Assert.That(input.ActionHeld, Is.False, "Arduino players have no keyboard: Shift does nothing");
        hardware.Held = true;
        Assert.That(input.ActionHeld, Is.True);
        hardware.Held = false;
        Keys(Key.Space);
        Assert.That(input.ActionHeld, Is.True, "Space stays the hidden backup for the squeeze");
        hardware.IsConnected = false;
        Assert.That(input.ActionHeld, Is.False);
    }

    [Test]
    public void BoostingUsesStaminaAndLettingGoRefillsIt()
    {
        var shark = root.AddComponent<SharkRise>();
        SetField(shark, "gameManager", manager);
        Invoke(shark, "Start");
        int outOfBreath = 0;
        shark.OutOfBreath += () => outOfBreath++;

        Boost(shark, true, 0.1f);
        Assert.That(shark.IsBoosting, Is.False, "The squeeze that starts the game must be let go first");
        Assert.That(shark.Stamina01, Is.EqualTo(1f));

        Boost(shark, false, 0.1f);
        Boost(shark, true, 0.5f);
        Assert.That(shark.IsBoosting, Is.True);
        Assert.That(shark.Stamina, Is.EqualTo(shark.MaxStamina - 7f).Within(0.01f), "14 per second");

        Boost(shark, true, 10f);
        Assert.That(shark.Stamina, Is.Zero);
        Assert.That(shark.IsOutOfBreath, Is.True);
        Assert.That(shark.IsBoosting, Is.False);
        Assert.That(outOfBreath, Is.EqualTo(1));

        Boost(shark, true, 5f);
        Assert.That(shark.Stamina, Is.Zero, "Holding on does not let the shark breathe");

        Boost(shark, false, 0.35f);  // the short pause before breathing in (0.35 s)
        Boost(shark, false, 0.5f);
        Assert.That(shark.Stamina, Is.EqualTo(11f).Within(0.01f));
        Assert.That(shark.IsOutOfBreath, Is.True, "Still out of breath below 22%");
        Boost(shark, true, 0.1f);
        Assert.That(shark.IsBoosting, Is.False);

        Boost(shark, false, 0.35f);
        Boost(shark, false, 1f);
        Assert.That(shark.IsOutOfBreath, Is.False);
        Boost(shark, true, 0.1f);
        Assert.That(shark.IsBoosting, Is.True, "Recovered: boosting works again");
    }

    private static void Boost(SharkRise shark, bool held, float dt) =>
        typeof(SharkRise).GetMethod("UpdateBoost", BindingFlags.Instance | BindingFlags.NonPublic)
                         .Invoke(shark, new object[] { held, dt });

    [Test]
    public void DiagonalMovementIsNormalizedAndOppositeKeysCancel()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Keys(Key.D, Key.W);
        Assert.That(input.DesktopMove.magnitude, Is.EqualTo(1f).Within(0.0001f));
        Keys(Key.W, Key.S, Key.A, Key.D);
        Assert.That(input.DesktopMove, Is.EqualTo(Vector2.zero));
    }

    [Test]
    public void MousePositionAndRightButtonDoNotSteerOrPitch()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        Pointer(1f, 1f, MouseButton.Right);
        Assert.That(input.Steer, Is.Zero);
        Assert.That(input.Pitch, Is.Zero);
        Assert.That(input.MouseLookDelta, Is.EqualTo(Vector2.zero), "Mouse look requires active gameplay and capture");
    }

    [TestCase(0f, 0f, 0f, 1f, 0f, 0f, 1f)]
    [TestCase(0f, 0f, 0f, -1f, 0f, 0f, -1f)]
    [TestCase(0f, 0f, 1f, 0f, 1f, 0f, 0f)]
    [TestCase(0f, 0f, -1f, 0f, -1f, 0f, 0f)]
    [TestCase(90f, 0f, 0f, 1f, 1f, 0f, 0f)]
    [TestCase(90f, 0f, 1f, 0f, 0f, 0f, -1f)]
    [TestCase(0f, 30f, 0f, 1f, 0f, 0.5f, 0.8660254f)]
    [TestCase(0f, 30f, 0f, -1f, 0f, -0.5f, -0.8660254f)]
    [TestCase(0f, 60f, 1f, 0f, 1f, 0f, 0f)]
    public void DesktopMovementFollowsAimAndStrafesLevel(float yaw, float pitch, float x, float y,
                                                       float vx, float vy, float vz)
    {
        var method = typeof(SharkRise).GetMethod("DesktopDirection", BindingFlags.Static | BindingFlags.NonPublic);
        var direction = (Vector3)method.Invoke(null, new object[] { yaw, pitch, new Vector2(x, y) });
        Assert.That(Vector3.Distance(direction, new Vector3(vx, vy, vz)), Is.LessThan(0.0001f));
        Assert.That(direction.magnitude, Is.LessThanOrEqualTo(1.0001f));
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
            Keys(Key.Space, Key.LeftShift);
            manager.RequestStart();
            Invoke(shark, "Update");
            Assert.That(shark.BoostFraction, Is.Zero);
            Assert.That(shark.CurrentSpeed, Is.Zero);
            Assert.That(shark.Stamina01, Is.EqualTo(1f), "A new game starts with full stamina");
        }
        finally { Invoke(shark, "OnDisable"); }
    }

    [Test]
    public void MainSceneHasSelectedInputAndBothOpeningGuidesWired()
    {
        Scene previous = SceneManager.GetActiveScene();
        Scene scene = EditorSceneManager.OpenPreviewScene("Assets/Scenes/SwitchShark.unity");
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
            foreach (string field in new[] { "input", "gameManager", "steeringGuide", "boostGuide", "controlGuide" })
                Assert.That(fields.FindProperty(field).objectReferenceValue, Is.Not.Null, field);
            SerializedProperty visuals = fields.FindProperty("arduinoGuideObjects");
            Assert.That(visuals.arraySize, Is.EqualTo(4));
            for (int i = 0; i < visuals.arraySize; i++)
                Assert.That(visuals.GetArrayElementAtIndex(i).objectReferenceValue, Is.Not.Null);
        }
        finally
        {
            EditorSceneManager.ClosePreviewScene(scene);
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
    public IEnumerator MainMenuMissingArduinoAndDesktopJourneyWorkInMainScene()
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

        // Main menu: START, START (MOUSE), HIGH SCORE, CREDITS (Esc closes the game).
        Button[] visible = canvas.GetComponentsInChildren<Button>();
        Assert.That(visible.Select(b => b.name), Is.EqualTo(new[]
            { "START", "START (MOUSE)", "HIGH SCORE", "CREDITS" }));
        Button arduino = visible[0], desktop = visible[1], highScore = visible[2], credits = visible[3];
        Func<string, bool> showing = text => canvas.GetComponentsInChildren<TMP_Text>().Any(label => label.text.Contains(text));
        if (SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null)
            ScreenCapture.CaptureScreenshot("Logs/MainMenu.png");

        // Simulate an absent controller even on a developer's machine with hardware attached.
        var inputFields = new SerializedObject(input);
        inputFields.FindProperty("hardwareInput").objectReferenceValue = null;
        inputFields.ApplyModifiedPropertiesWithoutUndo();
        arduino.onClick.Invoke();
        yield return null;
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Title), "No Arduino: the Arduino game can't start");
        Assert.That(showing("Arduino not detected"), Is.True);

        highScore.onClick.Invoke();
        yield return null;
        Assert.That(showing("Ranked by carbon stored in the deep"), Is.True);
        Assert.That(showing("then days survived"), Is.True);
        canvas.GetComponentsInChildren<Button>().Single(b => b.name == "BACK").onClick.Invoke();
        yield return null;

        credits.onClick.Invoke();
        yield return null;
        Assert.That(showing("Crystal Jellyfish"), Is.True, "Credits come from Resources/GameCredits.txt");
        canvas.GetComponentsInChildren<Button>().Single(b => b.name == "BACK").onClick.Invoke();
        yield return null;
        Assert.That(canvas.GetComponentsInChildren<Button>().Length, Is.EqualTo(4), "Back on the main menu");

        Canvas.ForceUpdateCanvases();
        var pointer = new PointerEventData(EventSystem.current)
        {
            position = RectTransformUtility.WorldToScreenPoint(null, desktop.transform.position)
        };
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer, hits);
        Assert.That(hits.Any(hit => hit.gameObject.GetComponent<Button>() == desktop), Is.True,
                    "The Start button must receive mouse clicks");
        desktop.onClick.Invoke();
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.KeyboardAndMouse));
        Assert.That(manager.CurrentState, Is.Not.EqualTo(GameState.Title));

        var menuFields = new SerializedObject(menu);
        var steering = (TMP_Text)menuFields.FindProperty("steeringGuide").objectReferenceValue;
        var boost = (TMP_Text)menuFields.FindProperty("boostGuide").objectReferenceValue;
        yield return null;
        Assert.That(steering.text, Does.Contain("MOUSE"));
        Assert.That(boost.text, Does.Contain("HOLD LEFT MOUSE"));

        // With an opening cutscene the guide is shown first; either way the game starts in the deep (Day).
        float deadline = Time.realtimeSinceStartup + 25f;
        while (manager.CurrentState == GameState.Intro && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(manager.CurrentState, Is.EqualTo(GameState.Day));
        Assert.That(shark.BoostFraction, Is.Zero, "Starting must not spend a boost");
        Assert.That(shark.Stamina01, Is.EqualTo(1f));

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
        Quaternion heading = shark.transform.rotation;
        Vector3 moveStart = shark.transform.position;
        Cursor.lockState = CursorLockMode.Locked;
        // Desktop mode auto-swims forward without WASD keys.
        Action idleInput = () => InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
        InputSystem.onBeforeUpdate += idleInput;
        try
        {
            int movementFrame = Time.frameCount + 12;
            while (Time.frameCount < movementFrame) yield return null;
        }
        finally { InputSystem.onBeforeUpdate -= idleInput; }
        Assert.That(Vector3.Dot(shark.transform.position - moveStart, heading * Vector3.forward), Is.GreaterThan(0f), "Desktop mode must auto-swim forward");
        Assert.That(Mathf.Abs(Vector3.Dot(shark.transform.position - moveStart, heading * Vector3.right)), Is.LessThan(0.1f), "D must not strafe");

        Action boostInput = () => InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
        InputSystem.onBeforeUpdate += boostInput;
        try
        {
            int boostFrame = Time.frameCount + 10;
            while (Time.frameCount < boostFrame) yield return null;
        }
        finally { InputSystem.onBeforeUpdate -= boostInput; }
        Assert.That(shark.BoostFraction, Is.GreaterThan(0f), "Holding Left Mouse must boost");
        Assert.That(shark.Stamina01, Is.LessThan(1f), "Boosting uses stamina");
        InputSystem.QueueStateEvent(mouse, new MouseState());
        InputSystem.Update();
        var cameraBrain = Camera.main.GetComponent<Unity.Cinemachine.CinemachineBrain>();
        Assert.That(cameraBrain.enabled, Is.False, "Desktop follow camera owns the gameplay view");
        float previousYaw = shark.transform.eulerAngles.y;
        Action aimInput = () => InputSystem.QueueStateEvent(mouse, new MouseState { delta = new Vector2(3f, 3f) });
        InputSystem.onBeforeUpdate += aimInput;
        try { int until = Time.frameCount + 10; while (Time.frameCount < until) yield return null; }
        finally { InputSystem.onBeforeUpdate -= aimInput; }
        Assert.That(Mathf.DeltaAngle(previousYaw, shark.transform.eulerAngles.y), Is.GreaterThan(0f), "Mouse right aims right");
        Assert.That(shark.DesktopPitch, Is.GreaterThan(0f), "Mouse up aims upward");
        Assert.That(Camera.main.transform.forward.y, Is.GreaterThan(0f), "Camera follows upward aim");

        InputSystem.RemoveDevice(keyboard);
        InputSystem.RemoveDevice(mouse);
        foreach (InputDevice device in hostDevices) InputSystem.EnableDevice(device);
        InputSystem.settings.editorInputBehaviorInPlayMode = previousInputBehavior;
        InputSystem.settings.backgroundBehavior = previousBackgroundBehavior;

        manager.ResetToTitle();
        yield return null;
        Assert.That(input.Mode, Is.EqualTo(PlayerInputProvider.ControlMode.Unselected));
        Assert.That(canvas.GetComponentsInChildren<Button>().Length, Is.EqualTo(4), "Back on the main menu");
        yield return new ExitPlayMode();
    }
}
#endif
