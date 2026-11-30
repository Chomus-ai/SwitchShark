using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// The MAIN MENU on the title screen, and a small controls reminder during play.
///
///   START GAME (ARDUINO)
///   START GAME (KEYBOARD &amp; MOUSE)   - for testing; hidden in Museum Mode
///   HIGH SCORE                      - best carbon stored and most days survived
///   CREDITS                         - text from Resources/GameCredits.txt (easy to edit)
///   EXIT                            - asks "Quit the game?" first; hidden in Museum Mode
///
/// Arduino players have no keyboard or mouse, so the whole menu works with the controller alone:
/// TILT up / down to move the highlight, SQUEEZE to choose. A squeeze on either Start button starts
/// the Arduino game (whoever squeezes is holding the controller).
/// Keyboard: Up / Down (or W / S) and Enter / Space, Esc = back, 1 / 2 = start directly.
/// Mouse: point to highlight, click to choose.
/// </summary>
[DefaultExecutionOrder(-50)] // handle the menu before GameManager reads input
public class ControlModeMenu : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;
    [SerializeField] private PlayerInputProvider input;

    [Header("Main menu")]
    [Tooltip("Tick for the museum exhibit: hides START GAME (KEYBOARD & MOUSE) and EXIT, so visitors " +
             "only see the Arduino game, High Score and Credits. The keyboard can still move around the menu (for staff).")]
    [SerializeField] private bool museumMode;
    [Tooltip("Ask 'Quit the game?' before EXIT closes the game (when EXIT is shown).")]
    [SerializeField] private bool confirmExit = true;
    [Tooltip("Credits (TextMeshPro rich text). A line with only ||| splits it into two columns; " +
             "lines starting with // are notes and not shown. Empty = Resources/GameCredits.")]
    [SerializeField] private TextAsset creditsText;
    [Tooltip("How far the controller must be tilted up / down (0-1 of full tilt) to move the menu highlight.")]
    [SerializeField, Range(0.2f, 0.95f)] private float tiltToMove = 0.55f;

    [Header("Existing opening control guide")]
    [SerializeField] private TMP_Text steeringGuide;
    [SerializeField] private TMP_Text boostGuide;
    [SerializeField] private RectTransform controlGuide;
    [SerializeField] private GameObject arduinoStartPrompt;
    [SerializeField] private GameObject[] arduinoGuideObjects;

    private enum Page { Main, HighScore, Credits, ConfirmExit }

    private sealed class MenuItem
    {
        public string Text;
        public Image Image;
        public Outline Outline;
        public TMP_Text Label;
        public TMP_Text Hint;
        public Func<bool, string> HintText;   // (highlighted) -> small line under the label
        public Action Choose;
        public bool IsStart;                  // a squeeze on any Start button starts the Arduino game
    }

    private GameObject canvasRoot;
    private TMP_Text playHint;
    private TMP_Text mainFooter;
    private TMP_Text highScoreBody;
    private readonly Dictionary<Page, GameObject> pages = new Dictionary<Page, GameObject>();
    private readonly Dictionary<Page, List<MenuItem>> items = new Dictionary<Page, List<MenuItem>>();
    private Page page = Page.Main;
    private int highlighted;
    private int highScoreIndex, creditsIndex, exitIndex;

    private bool ShowTestingOptions => !museumMode;   // START GAME (KEYBOARD & MOUSE) and EXIT

    private bool tiltArmed;              // the controller must come back to level before the next tilt step
    private bool hardwareWasConnected;
    private float noArduinoUntil;        // "Arduino not detected" blinks after trying to start without it

    private TMP_Text desktopSteeringDiagram;
    private TMP_Text desktopBoostDiagram;
    private TMP_Text steeringNote, boostNote;
    private PlayerInputProvider.ControlMode displayedGuide = (PlayerInputProvider.ControlMode)(-1);
    private bool displayedHardwareConnected;

    private static readonly Color PanelColor = new Color(0.02f, 0.06f, 0.1f, 0.92f);
    private static readonly Color ButtonColor = new Color(0.06f, 0.17f, 0.24f, 1f);
    private static readonly Color SelectedColor = new Color(0.08f, 0.42f, 0.48f, 1f);
    private static readonly Color Ink = new Color(0.9f, 0.96f, 1f);
    private static readonly Color Soft = new Color(0.72f, 0.84f, 0.92f);
    private const string Warn = "#FFB35A";
    private const string DesktopHelp = "Mouse: look / aim    W / S: forward / back    A / D: strafe";

    private const string FallbackCredits =
        "<b>reSURFACE</b>\nA lantern shark's night\nNUS College of Design and Engineering (CDE)\n" +
        "CDE3301 Ideas to Proof-of-Concept\n\n" +
        "Asset credits: see Assets/MarineAssetCredits.txt";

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
            desktopSteeringDiagram = Label("Desktop steering", controlGuide, "W\nA    S    D\n+ MOUSE LOOK", 72f,
                                            new Vector2(-460f, -100f), new Vector2(640f, 340f));
            desktopBoostDiagram = Label("Desktop boost", controlGuide, "HOLD\nLEFT SHIFT", 64f,
                                        new Vector2(460f, -100f), new Vector2(640f, 340f));
        }
        ApplyOpeningGuideLayout();
        ShowPage(Page.Main);
        Refresh();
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
        if (next != GameState.Title) return;
        // Back on the menu for the next player: nothing chosen yet, START GAME (ARDUINO) highlighted.
        input.Mode = PlayerInputProvider.ControlMode.Unselected;
        ShowPage(Page.Main);
        input.CalibrateHardwareTilt();   // the controller's current hold counts as level
        tiltArmed = false;
    }

    // ------------------------------------------------------------------ input
    private void Update()
    {
        if (canvasRoot == null || gameManager.CurrentState != GameState.Title)
        {
            hardwareWasConnected = input != null && input.HardwareConnected;
            return;
        }

        // Enter / Space are handled here, so the EventSystem must not also "submit" a clicked button.
        EventSystem events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);

        int move = 0;
        bool choose = false, back = false, squeezed = false;

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.upArrowKey.wasPressedThisFrame || keyboard.wKey.wasPressedThisFrame) move = -1;
            if (keyboard.downArrowKey.wasPressedThisFrame || keyboard.sKey.wasPressedThisFrame) move = 1;
            choose = keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
                     keyboard.spaceKey.wasPressedThisFrame;
            back = keyboard.escapeKey.wasPressedThisFrame || keyboard.backspaceKey.wasPressedThisFrame;

            if (page == Page.Main)
            {
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame)
                { StartArduinoGame(); return; }
                if (ShowTestingOptions && (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame))
                { StartKeyboardGame(); return; }
            }
        }

        // The controller alone: tilt up / down to move, squeeze to choose.
        bool connected = input.HardwareConnected;
        if (connected)
        {
            if (!hardwareWasConnected) { input.CalibrateHardwareTilt(); tiltArmed = false; }
            int tilt = TiltStep();
            if (tilt != 0) move = tilt;
            squeezed = input.HardwarePressedThisFrame;
        }
        hardwareWasConnected = connected;

        if (move != 0) MoveHighlight(move);
        if (squeezed) Choose(true);
        else if (choose) Choose(false);
        else if (back && page != Page.Main) ShowPage(Page.Main);
    }

    /// <summary>-1 = tilted up (previous item), +1 = tilted down (next item), 0 = no new step.</summary>
    private int TiltStep()
    {
        float pitch = input.HardwarePitch;
        float amount = Mathf.Abs(pitch);
        if (amount < tiltToMove * 0.5f) { tiltArmed = true; return 0; }   // back to level: ready again
        if (!tiltArmed || amount < tiltToMove) return 0;
        tiltArmed = false;
        return pitch > 0f ? -1 : 1;
    }

    private List<MenuItem> Items => items.TryGetValue(page, out List<MenuItem> list) ? list : null;

    private void MoveHighlight(int step)
    {
        List<MenuItem> list = Items;
        if (list == null || list.Count == 0) return;
        highlighted = (highlighted + step + list.Count) % list.Count;
    }

    private void SetHighlight(Page owner, int index)
    {
        if (owner == page) highlighted = index;
    }

    private void Choose(bool viaSqueeze)
    {
        List<MenuItem> list = Items;
        if (list == null || highlighted < 0 || highlighted >= list.Count) return;
        MenuItem item = list[highlighted];
        if (viaSqueeze && item.IsStart) StartArduinoGame();   // whoever squeezes is holding the Arduino
        else item.Choose();
    }

    // ------------------------------------------------------------------ actions
    private void StartArduinoGame()
    {
        if (!input.HardwareConnected)
        {
            ShowPage(Page.Main);
            highlighted = 0;
            noArduinoUntil = Time.unscaledTime + 2.5f;
            return;
        }
        input.Mode = PlayerInputProvider.ControlMode.Arduino;
        gameManager.RequestStart();
    }

    private void StartKeyboardGame()
    {
        input.Mode = PlayerInputProvider.ControlMode.KeyboardAndMouse;
        gameManager.RequestStart();
    }

    private void ChooseExit()
    {
        if (confirmExit) ShowPage(Page.ConfirmExit);
        else QuitGame();
    }

    private static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void ShowPage(Page next)
    {
        Page from = page;
        page = next;
        foreach (KeyValuePair<Page, GameObject> p in pages) p.Value.SetActive(p.Key == next);

        // Coming back to the main menu highlights the option that was just used.
        highlighted = next != Page.Main ? 0
                    : from == Page.HighScore ? highScoreIndex
                    : from == Page.Credits ? creditsIndex
                    : from == Page.ConfirmExit ? exitIndex
                    : 0;
        if (next == Page.HighScore && highScoreBody != null) highScoreBody.text = HighScoreText();
    }

    // ------------------------------------------------------------------ display
    private void LateUpdate()
    {
        if (canvasRoot != null) Refresh();
    }

    private void Refresh()
    {
        bool title = gameManager.CurrentState == GameState.Title;
        foreach (KeyValuePair<Page, GameObject> p in pages) p.Value.SetActive(title && p.Key == page);

        if (title)
        {
            List<MenuItem> list = Items;
            if (list != null)
                for (int i = 0; i < list.Count; i++)
                {
                    MenuItem item = list[i];
                    bool on = i == highlighted;
                    item.Image.color = on ? SelectedColor : ButtonColor;
                    item.Outline.enabled = on;
                    item.Label.text = on ? "> " + item.Text + " <" : item.Text;
                    if (item.Hint != null) item.Hint.text = item.HintText(on);
                }
            if (mainFooter != null) mainFooter.text = FooterText();
        }

        GameState state = gameManager.CurrentState;
        bool playing = state == GameState.Intro || state == GameState.Rise ||
                       state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        playHint.gameObject.SetActive(playing);
        playHint.text = state == GameState.Intro
            ? "Watch the control guide before your journey begins."
            : input.UsingHardware && !input.HardwareConnected
            ? "Arduino disconnected. Reconnect the controller to continue steering."
            : input.UsingHardware
            ? "Arduino: tilt to steer  |  Hold the squeeze to dash (uses stamina)"
            : DesktopHelp + "\nHold Left Shift: dash  |  Scroll: zoom  |  Esc: release mouse  |  Click: resume";

        if (displayedGuide != input.Mode || displayedHardwareConnected != input.HardwareConnected)
            RefreshOpeningGuide();
    }

    private string FooterText()
    {
        bool blink = Time.unscaledTime < noArduinoUntil && Mathf.Repeat(Time.unscaledTime * 3f, 1f) < 0.5f;
        string arduino = input.HardwareConnected
            ? "<b>Arduino:</b> tilt up / down to choose  ·  squeeze to select"
            : $"<color={(blink ? "#FFFFFF" : Warn)}>Arduino not detected. Please check the USB cable and controller connection.</color>";
        return ShowTestingOptions
            ? arduino + "\n<b>Keyboard:</b> Up / Down to choose  ·  Enter to select  ·  or click"
            : arduino;
    }

    private string ArduinoStartHint(bool on)
    {
        if (!input.HardwareConnected) return $"<color={Warn}>Arduino not detected - check the USB cable</color>";
        return on ? "<b>squeeze to start</b>" : "tilt to steer  ·  hold the squeeze to dash";
    }

    private string KeyboardStartHint(bool on) =>
        on ? "<b>press Enter or click to start</b>" : "W A S D to swim  ·  hold Left Shift to dash";

    private string BackHint(bool on) =>
        !on ? "" : input.HardwareConnected ? "squeeze to go back" : "Enter, Esc or click to go back";

    /// <summary>The top-10 board (HighScoreTable): rank, name, carbon stored, days survived.</summary>
    private static string HighScoreText()
    {
        IReadOnlyList<HighScoreTable.Entry> board = HighScoreTable.Entries;
        var text = new System.Text.StringBuilder();
        if (board.Count == 0)
        {
            text.Append("\n\n<align=center>No high scores yet.\nBe the first to store carbon in the deep sea!</align>\n\n\n");
        }
        else
        {
            text.Append("<size=70%><color=#B8D6EB>  #<pos=12%>NAME<pos=50%>CARBON STORED<pos=82%>DAYS</color></size>\n");
            for (int i = 0; i < board.Count; i++)
            {
                HighScoreTable.Entry e = board[i];
                string top = i == 0 ? "<color=#FFD66B>" : "";
                string end = i == 0 ? "</color>" : "";
                text.Append($"{top}<b>{i + 1,3}</b><pos=12%>{e.name}<pos=50%>{end}<color=#73F299>~{e.carbon:0.0} g</color>" +
                            $"<pos=82%>{top}{e.days}{end}\n");
            }
        }
        text.Append("\n<size=65%><color=#B8D6EB><align=center>Ranked by carbon stored in the deep, then days survived.\n" +
                    "Carbon is an estimate: about 0.5 g for each prey digested in the deep.</align></color></size>");
        return text.ToString();
    }

    private void RefreshOpeningGuide()
    {
        displayedGuide = input.Mode;
        displayedHardwareConnected = input.HardwareConnected;
        bool desktop = input.Mode == PlayerInputProvider.ControlMode.KeyboardAndMouse;
        SetOpeningGuideText(desktop);

        if (arduinoGuideObjects != null)
            foreach (GameObject guideObject in arduinoGuideObjects)
                if (guideObject != null) guideObject.SetActive(input.UsingHardware && input.HardwareConnected);

        if (desktopSteeringDiagram != null) desktopSteeringDiagram.gameObject.SetActive(desktop);
        if (desktopBoostDiagram != null) desktopBoostDiagram.gameObject.SetActive(desktop);
    }

    private void SetOpeningGuideText(bool desktop)
    {
        if (steeringGuide != null)
        {
            steeringGuide.text = desktop
                ? "LOOK WITH THE MOUSE\nMOVE WITH W A S D"
                : "TILT THE CONTROLLER\nTO STEER";
        }
        if (boostGuide != null)
        {
            boostGuide.text = desktop
                ? "HOLD LEFT SHIFT\nTO BOOST"
                : "HOLD THE SQUEEZE\nTO BOOST";
        }
        if (steeringNote != null) steeringNote.text = desktop
            ? "W / S: forward / back   \u00B7   A / D: strafe"
            : "The shark swims forward automatically.";
        if (boostNote != null) boostNote.text = "Boost uses stamina. Release to recover.";

    }

    /// <summary>Keep opening instructions inside two cards, independent of the display wall's width.</summary>
    public void ApplyOpeningGuideLayout()
    {
        if (controlGuide == null) return;
        RectTransform left = GuideCard("LeftBand", -460f);
        RectTransform right = GuideCard("RightBand", 460f);
        FitGuideText(steeringGuide, left, new Vector2(0f, 230f), new Vector2(720f, 112f), 36f, 28f);
        FitGuideText(boostGuide, right, new Vector2(0f, 230f), new Vector2(720f, 112f), 36f, 28f);
        FitGuideVisual(FindGuideElement("Steering Demo"), left, new Vector2(640f, 360f));
        FitGuideVisual(FindGuideElement("Squeeze Demo"), right, new Vector2(640f, 360f));
        FitGuideText(desktopSteeringDiagram, left, new Vector2(0f, -50f), new Vector2(640f, 340f), 64f, 44f);
        FitGuideText(desktopBoostDiagram, right, new Vector2(0f, -50f), new Vector2(640f, 340f), 60f, 44f);
        steeringNote = left.Find("Steering note")?.GetComponent<TMP_Text>();
        if (steeringNote == null)
            steeringNote = Label("Steering note", left, "The shark swims forward automatically.", 22f, Vector2.zero, Vector2.zero);
        boostNote = right.Find("Boost note")?.GetComponent<TMP_Text>();
        if (boostNote == null)
            boostNote = Label("Boost note", right, "Boost uses stamina. Release to recover.", 22f, Vector2.zero, Vector2.zero);
        FitGuideText(steeringNote, left, new Vector2(0f, -280f), new Vector2(720f, 40f), 22f, 18f);
        FitGuideText(boostNote, right, new Vector2(0f, -280f), new Vector2(720f, 40f), 22f, 18f);
        steeringNote.color = boostNote.color = Soft;
        SetOpeningGuideText(input != null && input.Mode == PlayerInputProvider.ControlMode.KeyboardAndMouse);
    }

    private RectTransform GuideCard(string name, float x)
    {
        RectTransform card = controlGuide.Find(name) as RectTransform;
        if (card == null)
        {
            card = Rect(name, controlGuide, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            card.gameObject.AddComponent<Image>();
        }
        PlaceGuideRect(card, new Vector2(x, -20f), new Vector2(800f, 640f));
        Image background = card.GetComponent<Image>();
        background.color = new Color(0.015f, 0.06f, 0.09f, 0.9f);
        background.raycastTarget = false;
        return card;
    }

    private RectTransform FindGuideElement(string name)
    {
        foreach (RectTransform child in controlGuide.GetComponentsInChildren<RectTransform>(true))
            if (child.name == name) return child;
        return null;
    }

    private static void FitGuideVisual(RectTransform visual, Transform card, Vector2 size)
    {
        if (visual == null) return;
        visual.SetParent(card, false);
        RawImage image = visual.GetComponent<RawImage>();
        if (image != null && image.texture != null && image.texture.height > 0)
        {
            float aspect = image.texture.width / (float)image.texture.height;
            if (size.x / size.y > aspect) size.x = size.y * aspect;
            else size.y = size.x / aspect;
        }
        PlaceGuideRect(visual, new Vector2(0f, -50f), size);
    }

    private static void FitGuideText(TMP_Text label, Transform card, Vector2 position, Vector2 size, float maximum, float minimum)
    {
        if (label == null) return;
        label.rectTransform.SetParent(card, false);
        PlaceGuideRect(label.rectTransform, position, size);
        label.margin = Vector4.zero;
        label.characterSpacing = label.wordSpacing = label.lineSpacing = label.paragraphSpacing = 0f;
        label.alignment = TextAlignmentOptions.Center;
        label.enableAutoSizing = true;
        label.fontSizeMin = minimum;
        label.fontSizeMax = label.fontSize = maximum;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.overflowMode = TextOverflowModes.Overflow;
        label.raycastTarget = false;
    }

    private static void PlaceGuideRect(RectTransform rect, Vector2 position, Vector2 size)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
        rect.localScale = Vector3.one;
        rect.localRotation = Quaternion.identity;
        rect.anchoredPosition = position;
        rect.sizeDelta = size;
    }

    // ------------------------------------------------------------------ building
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
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.matchWidthOrHeight = 1f;

        BuildMainPage();
        BuildHighScorePage();
        BuildCreditsPage();
        BuildConfirmExitPage();

        // Secondary guidance stays at the top; the lower centre is reserved for gameplay objectives.
        playHint = Label("Play controls", canvasRoot.transform, "", 21f, Vector2.zero, new Vector2(1040f, 68f));
        playHint.rectTransform.anchorMin = playHint.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        playHint.rectTransform.pivot = new Vector2(0.5f, 1f);
        playHint.rectTransform.anchoredPosition = new Vector2(0f, -48f);
        playHint.alignment = TextAlignmentOptions.Top;
    }

    private void BuildMainPage()
    {
        // Museum Mode: START GAME (ARDUINO), HIGH SCORE, CREDITS. Testing: all five.
        const float width = 600f, startHeight = 62f, itemHeight = 50f, gap = 10f;
        bool testing = ShowTestingOptions;
        int count = testing ? 5 : 3;
        float buttons = (testing ? 2 : 1) * startHeight + (testing ? 3 : 2) * itemHeight + (count - 1) * gap;
        float footer = testing ? 62f : 36f;
        RectTransform panel = PagePanel(Page.Main, "Main menu", new Vector2(width, 18f + 44f + 14f + buttons + 16f + footer + 14f));

        float y = 18f;
        TMP_Text heading = TopLabel(panel, "Heading", "MAIN MENU", 30f, ref y, 44f);
        heading.fontStyle = FontStyles.Bold;
        y += 14f;

        AddItem(Page.Main, panel, "START GAME (ARDUINO)", ref y, startHeight, StartArduinoGame, ArduinoStartHint, true);
        if (testing)
            AddItem(Page.Main, panel, "START GAME (KEYBOARD & MOUSE)", ref y, startHeight, StartKeyboardGame, KeyboardStartHint, true);
        highScoreIndex = AddItem(Page.Main, panel, "HIGH SCORE", ref y, itemHeight, () => ShowPage(Page.HighScore));
        creditsIndex = AddItem(Page.Main, panel, "CREDITS", ref y, itemHeight, () => ShowPage(Page.Credits));
        exitIndex = testing ? AddItem(Page.Main, panel, "EXIT", ref y, itemHeight, ChooseExit) : 0;

        y += 16f - gap;
        mainFooter = TopLabel(panel, "Help", "", 18f, ref y, footer);
        mainFooter.color = Soft;
        mainFooter.enableAutoSizing = true;
        mainFooter.fontSizeMin = 12f;
        mainFooter.fontSizeMax = 18f;
    }

    private void BuildHighScorePage()
    {
        RectTransform panel = PagePanel(Page.HighScore, "High score", new Vector2(760f, 700f));
        float y = 18f;
        TMP_Text heading = TopLabel(panel, "Heading", "HIGH SCORE", 34f, ref y, 48f);
        heading.fontStyle = FontStyles.Bold;
        y += 6f;
        highScoreBody = TopLabel(panel, "Scores", "", 28f, ref y, 520f);
        highScoreBody.alignment = TextAlignmentOptions.TopLeft;
        highScoreBody.enableAutoSizing = true;
        highScoreBody.fontSizeMin = 14f;
        highScoreBody.fontSizeMax = 28f;
        y += 10f;
        AddItem(Page.HighScore, panel, "BACK", ref y, 62f, () => ShowPage(Page.Main), BackHint, false, 360f);
    }

    private void BuildCreditsPage()
    {
        RectTransform panel = PagePanel(Page.Credits, "Credits", new Vector2(1400f, 900f));
        float y = 18f;
        TMP_Text heading = TopLabel(panel, "Heading", "CREDITS", 34f, ref y, 48f);
        heading.fontStyle = FontStyles.Bold;
        y += 8f;

        TextAsset source = creditsText != null ? creditsText : Resources.Load<TextAsset>("GameCredits");
        string text = source != null ? source.text : null;
        string[] columns = SplitCredits(string.IsNullOrWhiteSpace(text) ? FallbackCredits : text);
        const float columnHeight = 720f;
        for (int c = 0; c < 2; c++)
        {
            TMP_Text column = Label(c == 0 ? "Left column" : "Right column", panel, c < columns.Length ? columns[c] : "",
                                    19f, Vector2.zero, new Vector2(660f, columnHeight));
            RectTransform r = column.rectTransform;
            r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
            r.pivot = new Vector2(0.5f, 1f);
            r.anchoredPosition = new Vector2(c == 0 ? -345f : 345f, -y);
            column.alignment = TextAlignmentOptions.TopLeft;
            column.enableAutoSizing = true;
            column.fontSizeMin = 11f;
            column.fontSizeMax = 19f;
        }
        y += columnHeight + 10f;
        AddItem(Page.Credits, panel, "BACK", ref y, 62f, () => ShowPage(Page.Main), BackHint, false, 360f);
    }

    private void BuildConfirmExitPage()
    {
        RectTransform panel = PagePanel(Page.ConfirmExit, "Confirm exit", new Vector2(560f, 262f));
        float y = 18f;
        TMP_Text heading = TopLabel(panel, "Heading", "QUIT THE GAME?", 32f, ref y, 46f);
        heading.fontStyle = FontStyles.Bold;
        TMP_Text note = TopLabel(panel, "Note", "The game will close.", 18f, ref y, 30f);
        note.color = Soft;
        y += 14f;
        AddItem(Page.ConfirmExit, panel, "NO, GO BACK", ref y, 62f, () => ShowPage(Page.Main), BackHint, false, 420f);
        AddItem(Page.ConfirmExit, panel, "YES, QUIT", ref y, 50f, QuitGame, null, false, 420f);
    }

    /// <summary>Splits the credits at a line holding only |||, and drops // note lines.</summary>
    private static string[] SplitCredits(string text)
    {
        var left = new System.Text.StringBuilder();
        var right = new System.Text.StringBuilder();
        System.Text.StringBuilder current = left;
        foreach (string raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            string line = raw.TrimEnd();
            if (line.TrimStart().StartsWith("//")) continue;
            if (line.Trim() == "|||") { current = right; continue; }
            current.Append(line).Append('\n');
        }
        return new[] { left.ToString().Trim('\n'), right.ToString().Trim('\n') };
    }

    // All pages sit in the same place: bottom centre, above the play hint.
    private RectTransform PagePanel(Page owner, string name, Vector2 size)
    {
        RectTransform panel = Rect(name, canvasRoot.transform, new Vector2(0.5f, 0f), Vector2.zero, size);
        panel.pivot = new Vector2(0.5f, 0f);
        panel.anchoredPosition = new Vector2(0f, 64f);
        panel.gameObject.AddComponent<Image>().color = PanelColor;
        panel.gameObject.SetActive(false);
        pages[owner] = panel.gameObject;
        items[owner] = new List<MenuItem>();
        return panel;
    }

    /// <summary>A button placed down from the panel's top at 'y' (which then moves past it).</summary>
    private int AddItem(Page owner, RectTransform panel, string text, ref float y, float height, Action choose,
                        Func<bool, string> hint = null, bool isStart = false, float width = 540f)
    {
        var size = new Vector2(width, height);
        RectTransform rect = Rect(text, panel, new Vector2(0.5f, 1f), Vector2.zero, size);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -y);
        y += height + 10f;

        Image image = rect.gameObject.AddComponent<Image>();
        image.color = ButtonColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        // The menu moves the highlight itself (keyboard, tilt, pointer), not the UI navigation.
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        Outline outline = rect.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0.55f, 0.95f, 1f, 1f);
        outline.effectDistance = new Vector2(4f, -4f);
        outline.enabled = false;

        var item = new MenuItem
        {
            Text = text, Image = image, Outline = outline, HintText = hint, Choose = choose, IsStart = isStart,
            Label = Label("Label", rect, text, 24f, Vector2.zero, new Vector2(width - 20f, 32f)),
        };
        item.Label.fontStyle = FontStyles.Bold;
        item.Label.textWrappingMode = TextWrappingModes.NoWrap;
        item.Label.enableAutoSizing = true;
        item.Label.fontSizeMin = 16f;
        item.Label.fontSizeMax = 24f;
        if (hint != null)
        {
            item.Label.rectTransform.anchoredPosition = new Vector2(0f, height * 0.5f - 22f);
            item.Hint = Label("Hint", rect, "", 16f, new Vector2(0f, -height * 0.5f + 14f), new Vector2(width - 20f, 22f));
            item.Hint.color = Soft;
            item.Hint.enableAutoSizing = true;
            item.Hint.fontSizeMin = 11f;
            item.Hint.fontSizeMax = 16f;
        }

        List<MenuItem> list = items[owner];
        int index = list.Count;
        list.Add(item);

        // Mouse: pointing at a button highlights it, clicking chooses it.
        button.onClick.AddListener(() => { SetHighlight(owner, index); choose(); });
        EventTrigger trigger = rect.gameObject.AddComponent<EventTrigger>();
        var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enter.callback.AddListener(_ => SetHighlight(owner, index));
        trigger.triggers.Add(enter);
        return index;
    }

    /// <summary>A label placed down from the panel's top at 'y' (which then moves past it).</summary>
    private static TMP_Text TopLabel(RectTransform panel, string name, string text, float size, ref float y, float height)
    {
        float width = panel.sizeDelta.x - 40f;
        TMP_Text label = Label(name, panel, text, size, Vector2.zero, new Vector2(width, height));
        RectTransform r = label.rectTransform;
        r.anchorMin = r.anchorMax = new Vector2(0.5f, 1f);
        r.pivot = new Vector2(0.5f, 1f);
        r.anchoredPosition = new Vector2(0f, -y);
        y += height;
        return label;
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
        label.color = Ink;
        label.raycastTarget = false;
        return label;
    }
}
