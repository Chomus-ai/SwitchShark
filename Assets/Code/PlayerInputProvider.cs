using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Selects desktop or physical-controller input without mixing the two sources.
/// The player explicitly chooses a source on the title screen. Missing hardware
/// never switches to desktop input silently.
/// </summary>
public class PlayerInputProvider : ControllerInputProvider
{
    public enum ControlMode { Unselected, Arduino, KeyboardAndMouse }

    [SerializeField] private ControlMode mode = ControlMode.Unselected;
    [SerializeField] private ControllerInputProvider hardwareInput;
    [SerializeField] private GameManager gameManager;

    [Header("Mouse steering")]
    [Tooltip("Hold the right mouse button and point away from the screen centre to steer.")]
    [SerializeField, Range(0f, 0.9f)] private float mouseDeadzone = 0.08f;
    [SerializeField] private bool invertMousePitch;

    public ControlMode Mode
    {
        get => mode;
        set => mode = value;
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
        : (mode == ControlMode.KeyboardAndMouse ? Mathf.Clamp(KeyboardAxes().x + MouseAxes().x, -1f, 1f) : 0f);

    public override float Pitch => UsingHardware
        ? (HardwareConnected ? hardwareInput.Pitch : 0f)
        : (mode == ControlMode.KeyboardAndMouse ? Mathf.Clamp(KeyboardAxes().y + MouseAxes().y, -1f, 1f) : 0f);

    public override bool RockedThisFrame => UsingHardware && HardwareConnected && hardwareInput.RockedThisFrame;

    public override float Stillness => UsingHardware
        ? (HardwareConnected ? hardwareInput.Stillness : 0f)
        : (Connected && KeyboardAxes().sqrMagnitude + MouseAxes().sqrMagnitude < 0.001f ? 1f : 0f);

    public override void ResetRock()
    {
        if (UsingHardware && HardwareConnected) hardwareInput.ResetRock();
    }

    public override void CalibrateTilt()
    {
        if (UsingHardware && HardwareConnected) hardwareInput.CalibrateTilt();
    }

    private static Vector2 KeyboardAxes()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return Vector2.zero;

        float steer = 0f, pitch = 0f;
        if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) steer += 1f;
        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) steer -= 1f;
        if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) pitch += 1f;
        if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) pitch -= 1f;
        return new Vector2(steer, pitch);
    }

    private Vector2 MouseAxes()
    {
        Mouse mouse = Mouse.current;
        if (mouse == null || !mouse.rightButton.isPressed) return Vector2.zero;

        Vector2 position = mouse.position.ReadValue();
        float x = position.x / Mathf.Max(1f, Screen.width) * 2f - 1f;
        float y = position.y / Mathf.Max(1f, Screen.height) * 2f - 1f;
        return new Vector2(ApplyDeadzone(x), ApplyDeadzone(invertMousePitch ? -y : y));
    }

    private float ApplyDeadzone(float value)
    {
        float deadzone = Mathf.Clamp(mouseDeadzone, 0f, 0.9f);
        return Mathf.Sign(value) * Mathf.Clamp01((Mathf.Abs(value) - deadzone) / (1f - deadzone));
    }
}
