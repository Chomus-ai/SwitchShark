using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Selects desktop or physical-controller input without mixing the two sources.
/// The player explicitly chooses a source on the title screen. Missing hardware
/// never switches to desktop input silently.
/// </summary>
[DefaultExecutionOrder(-100)]
public class PlayerInputProvider : ControllerInputProvider
{
    public enum ControlMode { Unselected, Arduino, KeyboardAndMouse }

    [SerializeField] private ControlMode mode = ControlMode.Unselected;
    [SerializeField] private ControllerInputProvider hardwareInput;
    [SerializeField] private GameManager gameManager;

    [Header("Desktop mouse look")]
    [Tooltip("Degrees of look rotation per mouse pixel, matching the student 2 controls.")]
    [SerializeField, Min(0.001f)] private float mouseSensitivity = 0.12f;
    [SerializeField] private bool invertMousePitch;

    public ControlMode Mode
    {
        get => mode;
        set
        {
            if (mode == value) return;
            ReleaseCursor();
            desktopWasSwimming = false;
            mode = value;
        }
    }

    public bool HardwareConnected => hardwareInput != null && hardwareInput != this &&
                                     hardwareInput.isActiveAndEnabled && hardwareInput.Connected;

    public bool UsingHardware => mode == ControlMode.Arduino;

    /// <summary>
    /// True on the frame the physical controller is squeezed, whatever mode is selected.
    /// Lets the title screen pick Arduino automatically when someone squeezes it.
    /// </summary>
    public bool HardwarePressedThisFrame => HardwareConnected && hardwareInput.ActionPressedThisFrame;

    /// <summary>The controller's tilt, whatever mode is selected (the main menu uses it before a mode is chosen).</summary>
    public float HardwarePitch => HardwareConnected ? hardwareInput.Pitch : 0f;
    public float HardwareSteer => HardwareConnected ? hardwareInput.Steer : 0f;

    /// <summary>The controller's current hold counts as level, whatever mode is selected (main menu).</summary>
    public void CalibrateHardwareTilt()
    {
        if (HardwareConnected) hardwareInput.CalibrateTilt();
    }

    public override bool Connected => UsingHardware
        ? HardwareConnected
        : mode == ControlMode.KeyboardAndMouse && (Keyboard.current != null || Mouse.current != null);

    public override bool ActionPressedThisFrame
    {
        get
        {
            if (mode == ControlMode.Unselected) return false;
            Keyboard keyboard = Keyboard.current;

            if (UsingHardware)
            {
                // Like the students' original version, Space always works as a backup to the
                // squeeze: start, skip the intro, boost. It is never shown to players.
                bool spaceBackup = keyboard != null && keyboard.spaceKey.wasPressedThisFrame;
                return HardwareConnected && (hardwareInput.ActionPressedThisFrame || spaceBackup);
            }

            bool keyPressed = keyboard != null &&
                (keyboard.spaceKey.wasPressedThisFrame || keyboard.enterKey.wasPressedThisFrame ||
                 keyboard.numpadEnterKey.wasPressedThisFrame);

            // Title clicks belong to the control selector and its Start button.
            // They must never start the game just by selecting a different mode.
            bool mouseAllowed = gameManager != null && gameManager.CurrentState != GameState.Title;
            return keyPressed || (mouseAllowed && Mouse.current != null &&
                                  Mouse.current.leftButton.wasPressedThisFrame);
        }
    }

    /// <summary>
    /// Hold to boost. Arduino: the squeeze is held (Space is the hidden backup).
    /// Keyboard and mouse: Left Shift is held.
    /// </summary>
    public override bool ActionHeld
    {
        get
        {
            if (mode == ControlMode.Unselected) return false;
            Keyboard keyboard = Keyboard.current;
            if (UsingHardware)
                return HardwareConnected &&
                       (hardwareInput.ActionHeld || (keyboard != null && keyboard.spaceKey.isPressed));
            return keyboard != null && keyboard.leftShiftKey.isPressed;
        }
    }

    public override float Steer => UsingHardware
        ? (HardwareConnected ? hardwareInput.Steer : 0f)
        : 0f;

    public override float Pitch => UsingHardware
        ? (HardwareConnected ? hardwareInput.Pitch : 0f)
        : 0f;

    public override bool RockedThisFrame => UsingHardware && HardwareConnected && hardwareInput.RockedThisFrame;

    public override float Stillness => UsingHardware
        ? (HardwareConnected ? hardwareInput.Stillness : 0f)
        : (Connected && DesktopMove.sqrMagnitude + MouseLookDelta.sqrMagnitude < 0.001f ? 1f : 0f);

    public override void ResetRock()
    {
        if (UsingHardware && HardwareConnected) hardwareInput.ResetRock();
    }

    public override void CalibrateTilt()
    {
        if (UsingHardware && HardwareConnected) hardwareInput.CalibrateTilt();
    }

    public bool DesktopSwimming => mode == ControlMode.KeyboardAndMouse && gameManager != null &&
        (gameManager.CurrentState == GameState.Rise || gameManager.CurrentState == GameState.Eat ||
         gameManager.CurrentState == GameState.Return || gameManager.CurrentState == GameState.Day);

    public bool DesktopControlActive => DesktopSwimming && Application.isFocused &&
        Cursor.lockState == CursorLockMode.Locked;

    /// <summary>X = strafe, Y = forward/back. Diagonal input has the same speed as a single key.</summary>
    public Vector2 DesktopMove => mode == ControlMode.KeyboardAndMouse
        ? Vector2.ClampMagnitude(KeyboardMove(), 1f) : Vector2.zero;

    /// <summary>Mouse movement in degrees for this frame. No right-button hold or screen-edge steering.</summary>
    public Vector2 MouseLookDelta
    {
        get
        {
            if (!DesktopControlActive || suppressLookFrame == Time.frameCount || Mouse.current == null)
                return Vector2.zero;
            Vector2 delta = Mouse.current.delta.ReadValue() * mouseSensitivity;
            if (invertMousePitch) delta.y = -delta.y;
            return delta;
        }
    }

    private bool desktopWasSwimming, capturedCursor;
    private int suppressLookFrame = -1;

    private void Update()
    {
        bool swimming = DesktopSwimming;
        if (!swimming) ReleaseCursor();
        else if (!desktopWasSwimming && Application.isFocused) CaptureCursor();
        else if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) ReleaseCursor();
        else if (Cursor.lockState != CursorLockMode.Locked && Application.isFocused &&
                 Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame) CaptureCursor();
        desktopWasSwimming = swimming;
    }

    private void CaptureCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        capturedCursor = true;
        suppressLookFrame = Time.frameCount; // Discard the click/warp delta on capture.
    }

    private void ReleaseCursor()
    {
        if (!capturedCursor) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        capturedCursor = false;
    }

    private void OnApplicationFocus(bool focused) { if (!focused) ReleaseCursor(); }
    private void OnDisable() => ReleaseCursor();

    private static Vector2 KeyboardMove()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return Vector2.zero;
        float strafe = 0f, forward = 0f;
        if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) strafe += 1f;
        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) strafe -= 1f;
        if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) forward += 1f;
        if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) forward -= 1f;
        return new Vector2(strafe, forward);
    }
}
