using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>A title-screen control selector and a small reminder during play.</summary>
[DefaultExecutionOrder(-50)] // apply number-key selection before GameManager reads input
public class ControlModeMenu : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;
    [SerializeField] private PlayerInputProvider input;

    [Header("Existing opening control guide")]
    [SerializeField] private TMP_Text steeringGuide;
    [SerializeField] private TMP_Text boostGuide;
    [SerializeField] private RectTransform controlGuide;
    [SerializeField] private GameObject arduinoStartPrompt;
    [SerializeField] private GameObject[] arduinoGuideObjects;

    private GameObject canvasRoot;
    private GameObject titlePanel;
    private TMP_Text status;
    private TMP_Text instructions;
    private TMP_Text playHint;
    private TMP_Text startHint;
    private Button startButton;
    private readonly Image[] modeButtons = new Image[2];
    private TMP_Text desktopSteeringDiagram;
    private TMP_Text desktopBoostDiagram;
    private PlayerInputProvider.ControlMode displayedGuide = (PlayerInputProvider.ControlMode)(-1);
    private bool displayedHardwareConnected;

    private static readonly Color PanelColor = new Color(0.02f, 0.06f, 0.1f, 0.92f);
    private static readonly Color ButtonColor = new Color(0.06f, 0.17f, 0.24f, 1f);
    private static readonly Color SelectedColor = new Color(0.08f, 0.42f, 0.48f, 1f);
    private const string DesktopHelp = "W / S: climb / dive    A / D: turn    Hold right mouse + point: steer";

    private void Start()
    {
        if (gameManager == null || input == null)
        {
            Debug.LogError("ControlModeMenu: assign GameManager and PlayerInputProvider.", this);
            enabled = false;
            return;
        }

        BuildMenu();
        if (arduinoStartPrompt != null) arduinoStartPrompt.SetActive(false);
        if (controlGuide != null)
        {
            // These share the original guide's CanvasGroup, so the existing intro
            // timing and fades apply to the desktop instructions too.
            desktopSteeringDiagram = Label("Desktop steering", controlGuide, "W\nA    S    D\nOR RIGHT MOUSE", 72f,
                                            new Vector2(-620f, -100f), new Vector2(750f, 400f));
            desktopBoostDiagram = Label("Desktop boost", controlGuide, "SPACE\nOR LEFT CLICK", 64f,
                                        new Vector2(638f, -100f), new Vector2(750f, 400f));
        }
        Refresh();
    }

    private void LateUpdate()
    {
        if (titlePanel != null) Refresh();
    }

    private void Update()
    {
        if (titlePanel == null) return;

        if (gameManager.CurrentState == GameState.Title)
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame)
                    input.Mode = PlayerInputProvider.ControlMode.Arduino;
                if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame)
                    input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
            }
        }
    }

    private void OnEnable()
    {
        if (canvasRoot != null) canvasRoot.SetActive(true);
        if (gameManager != null) gameManager.StateChanged += HandleStateChanged;
    }

    private void OnDisable()
    {
        if (canvasRoot != null) canvasRoot.SetActive(false);
        if (gameManager != null) gameManager.StateChanged -= HandleStateChanged;
    }

    private void OnDestroy()
    {
        if (canvasRoot != null) Destroy(canvasRoot);
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        if (next == GameState.Title) input.Mode = PlayerInputProvider.ControlMode.Unselected;
    }

    private void Refresh()
    {
        bool title = gameManager.CurrentState == GameState.Title;
        titlePanel.SetActive(title);

        for (int i = 0; i < modeButtons.Length; i++)
            modeButtons[i].color = (int)input.Mode == i + 1 ? SelectedColor : ButtonColor;

        bool selected = input.Mode != PlayerInputProvider.ControlMode.Unselected;
        status.text = !selected ? "Select Arduino or Keyboard & Mouse to begin." : input.UsingHardware
            ? (input.HardwareConnected ? "Arduino connected. Tilt to steer; squeeze to start or boost."
                                      : "Arduino not detected. Please check the USB cable and controller connection.")
            : "Keyboard & mouse selected.";
        status.color = selected && !input.Connected ? new Color(1f, 0.7f, 0.35f) : new Color(0.9f, 0.96f, 1f);
        instructions.text = !selected ? "" : input.UsingHardware
            ? "Tilt left / right to turn. Tilt up / down to climb / dive."
            : DesktopHelp;
        startButton.interactable = input.Connected;
        startHint.text = !selected ? "Choose a control option first" : input.UsingHardware
            ? (input.HardwareConnected ? "Squeeze to start" : "Waiting for controller")
            : "Space / Enter to start";

        bool playing = gameManager.CurrentState == GameState.Rise || gameManager.CurrentState == GameState.Intro;
        playHint.gameObject.SetActive(playing);
        playHint.text = gameManager.CurrentState == GameState.Intro
            ? "Watch the control guide before your journey begins."
            : input.UsingHardware
            ? (input.HardwareConnected ? "Arduino: tilt to steer | Squeeze to boost"
                                      : "Arduino disconnected. Reconnect the controller to continue steering.")
            : DesktopHelp + "\nSpace / Enter / left click: boost";

        if (displayedGuide != input.Mode || displayedHardwareConnected != input.HardwareConnected)
            RefreshOpeningGuide();
    }

    private void RefreshOpeningGuide()
    {
        displayedGuide = input.Mode;
        displayedHardwareConnected = input.HardwareConnected;
        bool desktop = input.Mode == PlayerInputProvider.ControlMode.KeyboardAndMouse;
        if (steeringGuide != null)
        {
            steeringGuide.enableAutoSizing = desktop;
            steeringGuide.fontSizeMin = 24f;
            steeringGuide.fontSizeMax = 48f;
            steeringGuide.text = desktop
                ? "USE W / S TO CLIMB / DIVE AND A / D TO TURN\nOR HOLD RIGHT MOUSE AND POINT TO STEER"
                : "POINT IN A DIRECTION TO STEER THE SHARK";
        }
        if (boostGuide != null)
        {
            boostGuide.enableAutoSizing = desktop;
            boostGuide.fontSizeMin = 24f;
            boostGuide.fontSizeMax = 48f;
            boostGuide.text = desktop
                ? "PRESS SPACE OR LEFT CLICK TO GIVE THE SHARK A BOOST"
                : "SQUEEZE THE SHARK TO GIVE THE SHARK A BOOST";
        }

        if (arduinoGuideObjects != null)
            foreach (GameObject guideObject in arduinoGuideObjects)
                if (guideObject != null) guideObject.SetActive(input.UsingHardware && input.HardwareConnected);

        if (desktopSteeringDiagram != null) desktopSteeringDiagram.gameObject.SetActive(desktop);
        if (desktopBoostDiagram != null) desktopBoostDiagram.gameObject.SetActive(desktop);
    }

    private void BuildMenu()
    {
        if (FindAnyObjectByType<EventSystem>() == null)
            new GameObject("Controls EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        canvasRoot = new GameObject("Controls Canvas", typeof(RectTransform), typeof(Canvas),
                                    typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 30;
        CanvasScaler scaler = canvasRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform panel = Rect("Control selector", canvasRoot.transform, new Vector2(0.5f, 0f),
                                   new Vector2(0f, 176f), new Vector2(1120f, 292f));
        titlePanel = panel.gameObject;
        panel.gameObject.AddComponent<Image>().color = PanelColor;
        Label("Heading", panel, "CHOOSE YOUR CONTROLS", 25f, new Vector2(0f, 109f), new Vector2(1000f, 34f));

        string[] labels = { "1  Arduino", "2  Keyboard & Mouse" };
        for (int i = 0; i < labels.Length; i++)
        {
            PlayerInputProvider.ControlMode selectedMode = (PlayerInputProvider.ControlMode)(i + 1);
            Button button = Button(labels[i], panel, new Vector2((i - 0.5f) * 480f, 57f), new Vector2(450f, 52f));
            button.onClick.AddListener(() => input.Mode = selectedMode);
            modeButtons[i] = button.GetComponent<Image>();
        }

        status = Label("Connection", panel, "", 22f, new Vector2(0f, 7f), new Vector2(1060f, 34f));
        instructions = Label("Instructions", panel, "", 21f, new Vector2(0f, -37f), new Vector2(1060f, 48f));
        startButton = Button("START", panel, new Vector2(0f, -103f), new Vector2(324f, 48f));
        startButton.onClick.AddListener(gameManager.RequestStart);
        startHint = Label("Start hint", panel, "", 18f,
                          new Vector2(368f, -103f), new Vector2(380f, 44f));

        playHint = Label("Play controls", canvasRoot.transform, "", 21f, Vector2.zero, new Vector2(1180f, 68f));
        playHint.rectTransform.anchorMin = playHint.rectTransform.anchorMax = new Vector2(0f, 0f);
        playHint.rectTransform.pivot = Vector2.zero;
        playHint.rectTransform.anchoredPosition = new Vector2(24f, 20f);
        playHint.alignment = TextAlignmentOptions.BottomLeft;
    }

    private static RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 position, Vector2 size)
    {
        var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = anchor;
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return rect;
    }

    private static TMP_Text Label(string name, Transform parent, string text, float size, Vector2 position, Vector2 bounds)
    {
        RectTransform rect = Rect(name, parent, new Vector2(0.5f, 0.5f), position, bounds);
        TMP_Text label = rect.gameObject.AddComponent<TextMeshProUGUI>();
        label.font = TMP_Settings.defaultFontAsset;
        label.text = text;
        label.fontSize = size;
        label.alignment = TextAlignmentOptions.Center;
        label.color = new Color(0.9f, 0.96f, 1f);
        label.raycastTarget = false;
        return label;
    }

    private static Button Button(string label, Transform parent, Vector2 position, Vector2 size)
    {
        RectTransform rect = Rect(label, parent, new Vector2(0.5f, 0.5f), position, size);
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        // Space and Enter start the game; number keys select modes independently of UI focus.
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        Label("Label", rect, label, 23f, Vector2.zero, size);
        return button;
    }
}
