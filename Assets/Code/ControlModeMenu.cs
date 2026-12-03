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
/// Keyboard: Up / Down arrows and Enter / Space, Esc = quit, 1 / 2 = start directly.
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
    [SerializeField, Range(0.2f, 0.95f)] private float tiltToMove = 0.48f;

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
        public OceanPanelGraphic Graphic;
        public TMP_Text Label;
        public TMP_Text Hint;
        public Func<bool, string> HintText;   // (highlighted) -> small line under the label
        public Action Choose;
        public bool IsStart;                  // a squeeze on any Start button starts the Arduino game
        public bool SkipArduinoTilt;          // mouse-only button: skipped by Arduino tilt so dev & museum feel identical
    }

    private GameObject canvasRoot;
    private TMP_Text playHint;
    private TMP_Text mainFooter;
    private TMP_Text highScoreBody;
    private readonly Dictionary<Page, GameObject> pages = new Dictionary<Page, GameObject>();
    private readonly Dictionary<Page, List<MenuItem>> items = new Dictionary<Page, List<MenuItem>>();
    private Page page = Page.Main;
    private int highlighted;
    private int arduinoStartIndex, highScoreIndex, creditsIndex, exitIndex;

    private bool ShowTestingOptions => !museumMode;   // START GAME (KEYBOARD & MOUSE) and EXIT

    private bool tiltAimActive;          // engages once the player moves the controller so mouse/keyboard isn't overwritten by a resting controller
    private float tiltRestAnchor;
    private float smoothedMenuPitch;
    private bool hardwareWasConnected;
    private bool hardwareImuWasReady;
    private float noArduinoUntil;        // "Arduino not detected" blinks after trying to start without it

    private TMP_Text desktopSteeringDiagram;
    private TMP_Text desktopBoostDiagram;
    private TMP_Text steeringNote, boostNote;
    private GameObject titleBrandingRoot;
    private RectTransform titleLogoRect;
    private Vector2 titleLogoBasePos;
    private PlayerInputProvider.ControlMode displayedGuide = (PlayerInputProvider.ControlMode)(-1);
    private LoopHud gameplayHud;
    private bool displayedHardwareConnected;

    private static readonly Color PanelTop = new Color(0.028f, 0.155f, 0.245f, 0.94f);
    private static readonly Color PanelBot = new Color(0.008f, 0.042f, 0.090f, 0.96f);
    private static readonly Color ButtonTop = new Color(0.045f, 0.195f, 0.295f, 0.95f);
    private static readonly Color ButtonBot = new Color(0.015f, 0.082f, 0.155f, 0.97f);
    private static readonly Color WellTop = new Color(0.007f, 0.042f, 0.082f, 0.86f);
    private static readonly Color WellBot = new Color(0.003f, 0.020f, 0.048f, 0.92f);
    private static readonly Color CyanAccent = new Color(0.28f, 0.88f, 0.98f, 1f);
    private static readonly Color AquaAccent = new Color(0.26f, 0.92f, 0.76f, 1f);
    private static readonly Color GoldAccent = new Color(0.98f, 0.84f, 0.42f, 1f);
    private static readonly Color CoralAccent = new Color(1f, 0.52f, 0.42f, 1f);
    private static readonly Color Ink = new Color(0.92f, 0.98f, 1f);
    private static readonly Color Soft = new Color(0.70f, 0.86f, 0.95f);
    private const string Warn = "#FFB35A";
    private const string DesktopHelp = "Move mouse: steer (auto-swim)";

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
        gameplayHud = gameManager.GetComponent<LoopHud>();
        if (arduinoStartPrompt != null) arduinoStartPrompt.SetActive(false);
        if (controlGuide != null)
        {
            // These share the original guide's CanvasGroup, so the existing intro
            // timing and fades apply to the desktop instructions too.
            desktopSteeringDiagram = Label("Desktop steering", controlGuide, "MOVE\nMOUSE\nTO STEER", 72f,
                                            new Vector2(-460f, -100f), new Vector2(640f, 340f));
            desktopBoostDiagram = Label("Desktop boost", controlGuide, "HOLD\nLEFT MOUSE", 64f,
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
        tiltAimActive = false;
        smoothedMenuPitch = 0f;
        tiltRestAnchor = 0f;
    }

    // ------------------------------------------------------------------ input
    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
        {
            QuitGame();
            return;
        }

        if (canvasRoot == null || gameManager.CurrentState != GameState.Title)
        {
            hardwareWasConnected = input != null && input.HardwareConnected;
            hardwareImuWasReady = input != null && input.HardwareImuReady;
            return;
        }

        // Enter / Space are handled here, so the EventSystem must not also "submit" a clicked button.
        EventSystem events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);

        int move = 0;
        bool choose = false, back = false, squeezed = false;

        if (keyboard != null)
        {
            if (keyboard.upArrowKey.wasPressedThisFrame) move = -1;
            if (keyboard.downArrowKey.wasPressedThisFrame) move = 1;
            choose = keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
                     keyboard.spaceKey.wasPressedThisFrame;
            back = keyboard.backspaceKey.wasPressedThisFrame;

            if (page == Page.Main)
            {
                if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame)
                { StartArduinoGame(); return; }
                if (ShowTestingOptions && (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame))
                { StartKeyboardGame(); return; }
            }
        }

        // The controller alone: direct tilt aim (point nose up/down at the button you want), squeeze to choose.
        bool connected = input.HardwareConnected;
        bool imuReady = input.HardwareImuReady;
        if (connected)
        {
            if (imuReady && (!hardwareWasConnected || !hardwareImuWasReady))
            {
                input.CalibrateHardwareTilt();
                smoothedMenuPitch = 0f;
                tiltRestAnchor = 0f;
                tiltAimActive = false;
            }
            if (imuReady)
            {
                UpdateDirectTiltAim();
            }
            else
            {
                smoothedMenuPitch = 0f;
                tiltAimActive = false;
            }
            squeezed = input.HardwarePressedThisFrame;
        }
        else
        {
            smoothedMenuPitch = 0f;
            tiltAimActive = false;
        }
        hardwareWasConnected = connected;
        hardwareImuWasReady = imuReady;

        if (move != 0)
        {
            tiltAimActive = false;
            tiltRestAnchor = smoothedMenuPitch;
            MoveHighlight(move);
        }
        if (squeezed) Choose(true);
        else if (choose) Choose(false);
        else if (back && page != Page.Main) ShowPage(Page.Main);
    }

    /// <summary>
    /// Direct tilt aim: smoothly maps nose pitch (+up -> top button, -down -> bottom button) across
    /// the current page's buttons with anti-flicker hysteresis so it stays rock-steady while squeezing.
    /// </summary>
    private void UpdateDirectTiltAim()
    {
        float k = 1f - Mathf.Exp(-9f * Time.unscaledDeltaTime);
        smoothedMenuPitch = Mathf.Lerp(smoothedMenuPitch, input.HardwarePitch, k);

        List<MenuItem> list = Items;
        if (list == null || list.Count <= 1) return;

        // Build the Arduino-reachable subset (skips START (MOUSE) so Dev Mode & Museum Mode always have 3 identical zones).
        var validIndices = new List<int>(list.Count);
        for (int i = 0; i < list.Count; i++)
            if (!list[i].SkipArduinoTilt) validIndices.Add(i);
        if (validIndices.Count <= 1) return;

        // Stay on the default (or mouse/keyboard-picked) option until the player actually tilts the controller.
        if (!tiltAimActive)
        {
            if (Mathf.Abs(smoothedMenuPitch - tiltRestAnchor) < 0.16f) return;
            tiltAimActive = true;
        }

        // Map comfortable nose pitch range (+22 deg up .. -22 deg down) evenly across the 3 Arduino menu buttons.
        float span = Mathf.Clamp(tiltToMove * 1.5f, 0.55f, 0.85f);
        float t = Mathf.InverseLerp(span, -span, smoothedMenuPitch);
        float continuous = t * (validIndices.Count - 1);

        int currentSlot = validIndices.IndexOf(highlighted);
        // Hysteresis (+/- 0.16 past the 0.50 midpoint) prevents flicker when holding near a boundary.
        if (currentSlot >= 0 && Mathf.Abs(continuous - currentSlot) < 0.66f) return;

        int targetSlot = Mathf.Clamp(Mathf.RoundToInt(continuous), 0, validIndices.Count - 1);
        int target = validIndices[targetSlot];
        if (target != highlighted)
        {
            highlighted = target;
            GameAudioManager.Instance?.PlayUiHover();
        }
    }

    private List<MenuItem> Items => items.TryGetValue(page, out List<MenuItem> list) ? list : null;

    private void MoveHighlight(int step)
    {
        List<MenuItem> list = Items;
        if (list == null || list.Count == 0) return;
        int next = (highlighted + step + list.Count) % list.Count;
        if (next != highlighted)
        {
            highlighted = next;
            GameAudioManager.Instance?.PlayUiHover();
        }
    }

    private void SetHighlight(Page owner, int index)
    {
        if (owner == page && index != highlighted)
        {
            highlighted = index;
            tiltAimActive = false;
            tiltRestAnchor = smoothedMenuPitch;
            GameAudioManager.Instance?.PlayUiHover();
        }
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
            highlighted = arduinoStartIndex;
            noArduinoUntil = Time.unscaledTime + 2.5f;
            GameAudioManager.Instance?.PlayUiError();
            return;
        }
        GameAudioManager.Instance?.PlayUiStart();
        input.Mode = PlayerInputProvider.ControlMode.Arduino;
        gameManager.RequestStart();
    }

    private void StartKeyboardGame()
    {
        GameAudioManager.Instance?.PlayUiStart();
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

        if (from != next)
        {
            if (next == Page.Main) GameAudioManager.Instance?.PlayUiBack();
            else GameAudioManager.Instance?.PlayUiConfirm();
        }

        // Coming back to the main menu highlights the option that was just used (defaults to Arduino START).
        highlighted = next != Page.Main ? 0
                    : from == Page.HighScore ? highScoreIndex
                    : from == Page.Credits ? creditsIndex
                    : from == Page.ConfirmExit ? exitIndex
                    : arduinoStartIndex;
        tiltAimActive = false;
        tiltRestAnchor = smoothedMenuPitch;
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
        if (titleBrandingRoot != null)
            titleBrandingRoot.SetActive(title && page == Page.Main);

        if (title)
        {
            List<MenuItem> list = Items;
            if (list != null)
                for (int i = 0; i < list.Count; i++)
                {
                    MenuItem item = list[i];
                    bool on = i == highlighted;
                    item.Graphic.Highlighted = on;
                    item.Label.color = on ? Color.white : Ink;
                    item.Label.text = item.Text;
                    if (item.Hint != null)
                    {
                        item.Hint.text = item.HintText(on);
                        item.Hint.color = on ? new Color(0.86f, 0.97f, 1f) : Soft;
                    }
                }
            if (mainFooter != null) mainFooter.text = FooterText();
            if (titleLogoRect != null)
                titleLogoRect.anchoredPosition = titleLogoBasePos + new Vector2(0f, Mathf.Sin(Time.unscaledTime * 1.4f) * 6f);
        }

        GameState state = gameManager.CurrentState;
        bool playing = state == GameState.Intro || state == GameState.Rise ||
                       state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        playHint.gameObject.SetActive(playing && (state == GameState.Intro || gameplayHud == null || !gameplayHud.UsesCompanionHud));
        playHint.text = state == GameState.Intro
            ? "Watch the control guide before your journey begins."
            : input.UsingHardware && !input.HardwareConnected
            ? "Arduino disconnected. Reconnect the controller to continue steering."
            : input.UsingHardware
            ? "Arduino: tilt to steer  |  Hold the squeeze to boost (uses stamina)"
            : DesktopHelp + "\nHold Left Mouse: boost  |  Esc: quit";

        if (displayedGuide != input.Mode || displayedHardwareConnected != input.HardwareConnected)
            RefreshOpeningGuide();
    }

    private string FooterText()
    {
        bool blink = Time.unscaledTime < noArduinoUntil && Mathf.Repeat(Time.unscaledTime * 3f, 1f) < 0.5f;
        string arduino = !input.HardwareConnected
            ? $"<color={(blink ? "#FFFFFF" : Warn)}>Arduino not detected. Please check the USB cable and controller connection.</color>"
            : !input.HardwareImuReady
            ? $"<color={Warn}>Calibrating Arduino IMU... hold controller level & still for 1 second</color>"
            : "<b>Arduino:</b> tilt up / down to choose  ·  squeeze to select";
        return ShowTestingOptions
            ? arduino + "\n<b>Mouse:</b> Point & Left Click to select  ·  <b>Esc</b> to quit"
            : arduino;
    }

    private string ArduinoStartHint(bool on)
    {
        if (!input.HardwareConnected) return $"<color={Warn}>Arduino not detected - check the USB cable</color>";
        if (!input.HardwareImuReady) return $"<color={Warn}>Hold controller still for 1 s to finish IMU calibration...</color>";
        return on ? "<b>squeeze to start</b>" : "tilt to steer  ·  hold the squeeze to boost";
    }

    private string KeyboardStartHint(bool on) =>
        on ? "<b>click to start</b>" : "Move mouse to steer  ·  hold Left Mouse to boost";

    private string BackHint(bool on) =>
        !on ? "" : input.HardwareConnected ? "squeeze to go back" : "click to go back";

    /// <summary>The top-10 board (HighScoreTable): rank, name, carbon stored, days survived.</summary>
    private static string HighScoreText()
    {
        IReadOnlyList<HighScoreTable.Entry> board = HighScoreTable.Entries;
        var text = new System.Text.StringBuilder();
        if (board.Count == 0)
        {
            text.Append("\n\n\n<align=center><color=#B8E6F7>No high scores yet.\nBe the first to store carbon in the deep sea!</color></align>\n\n\n");
        }
        else
        {
            text.Append("<size=68%><color=#7CCCE8>  #<pos=13%>NAME<pos=50%>CARBON STORED<pos=82%>DAYS</color></size>\n");
            for (int i = 0; i < board.Count; i++)
            {
                HighScoreTable.Entry e = board[i];
                string accent = i == 0 ? "<color=#FFD86B>" : i == 1 ? "<color=#DDF2FF>" : i == 2 ? "<color=#F5B682>" : "";
                string end = accent.Length > 0 ? "</color>" : "";
                text.Append($"{accent}<b>{i + 1,3}</b><pos=13%>{e.name}{end}<pos=50%><color=#73F299>~{e.carbon:0.0} g</color>" +
                            $"<pos=82%>{accent}{e.days}{end}\n");
            }
        }
        text.Append("\n<size=64%><color=#8EC4DC><align=center>Ranked by carbon stored in the deep, then days survived.\n" +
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
                ? "MOVE THE MOUSE\nTO STEER"
                : "TILT THE CONTROLLER\nTO STEER";
        }
        if (boostGuide != null)
        {
            boostGuide.text = desktop
                ? "HOLD LEFT MOUSE\nTO BOOST"
                : "HOLD THE SQUEEZE\nTO BOOST";
        }
        if (steeringNote != null) steeringNote.text = "The shark swims forward automatically.";
        if (boostNote != null) boostNote.text = "Save stamina to chase prey or escape predators. Release to recover.";

    }

    /// <summary>Keep opening intro and control instructions inside ocean-themed cards, independent of wall width.</summary>
    public void ApplyOpeningGuideLayout()
    {
        ApplyTitleLogoBranding();
        if (controlGuide == null) return;
        ApplyTitleCardOceanStyle();

        RectTransform left = GuideCard("LeftBand", -460f, CyanAccent, 0f);
        RectTransform right = GuideCard("RightBand", 460f, AquaAccent, 1.6f);
        FitGuideText(steeringGuide, left, new Vector2(0f, 234f), new Vector2(700f, 108f), 36f, 26f);
        FitGuideText(boostGuide, right, new Vector2(0f, 234f), new Vector2(700f, 108f), 36f, 26f);
        if (steeringGuide != null) steeringGuide.color = new Color(0.86f, 0.98f, 1f);
        if (boostGuide != null) boostGuide.color = new Color(0.86f, 1f, 0.95f);

        EnsureWaveDivider(left, "Header divider", new Vector2(0f, 166f), new Vector2(520f, 16f), CyanAccent, 0f);
        EnsureWaveDivider(right, "Header divider", new Vector2(0f, 166f), new Vector2(520f, 16f), AquaAccent, 1.2f);
        EnsureGuideWell(left, "Display well", new Vector2(0f, -48f), new Vector2(680f, 386f), CyanAccent);
        EnsureGuideWell(right, "Display well", new Vector2(0f, -48f), new Vector2(680f, 386f), AquaAccent);

        FitGuideVisual(FindGuideElement("Steering Demo"), left, new Vector2(632f, 356f));
        FitGuideVisual(FindGuideElement("Squeeze Demo"), right, new Vector2(632f, 356f));
        FitGuideText(desktopSteeringDiagram, left, new Vector2(0f, -48f), new Vector2(620f, 320f), 62f, 42f);
        FitGuideText(desktopBoostDiagram, right, new Vector2(0f, -48f), new Vector2(620f, 320f), 58f, 42f);
        if (desktopSteeringDiagram != null) desktopSteeringDiagram.color = new Color(0.82f, 0.97f, 1f);
        if (desktopBoostDiagram != null) desktopBoostDiagram.color = new Color(0.78f, 1f, 0.92f);

        steeringNote = left.Find("Steering note")?.GetComponent<TMP_Text>();
        if (steeringNote == null)
            steeringNote = Label("Steering note", left, "The shark swims forward automatically.", 22f, Vector2.zero, Vector2.zero);
        boostNote = right.Find("Boost note")?.GetComponent<TMP_Text>();
        if (boostNote == null)
            boostNote = Label("Boost note", right, "Save stamina to chase prey or escape predators. Release to recover.", 22f, Vector2.zero, Vector2.zero);
        FitGuideText(steeringNote, left, new Vector2(0f, -278f), new Vector2(700f, 42f), 22f, 17f);
        FitGuideText(boostNote, right, new Vector2(0f, -278f), new Vector2(700f, 42f), 22f, 17f);
        steeringNote.color = boostNote.color = Soft;
        SetOpeningGuideText(input != null && input.Mode == PlayerInputProvider.ControlMode.KeyboardAndMouse);
    }

    private void ApplyTitleLogoBranding()
    {
        Texture2D logoTex = Resources.Load<Texture2D>("UI/ResurfaceTitleLogo");
        if (logoTex == null) return;

        Transform branding = null;
        foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Include))
        {
            if (c.name == "Title Branding") { branding = c.transform; break; }
        }
        if (branding == null) return;
        titleBrandingRoot = branding.gameObject;

        Transform logo = branding.Find("Title Logo");
        if (logo == null) return;
        RawImage raw = logo.GetComponent<RawImage>();
        if (raw == null) return;

        raw.texture = logoTex;
        raw.color = Color.white;
        raw.raycastTarget = false;
        RectTransform rt = raw.rectTransform;
        float aspect = logoTex.height > 0 ? logoTex.width / (float)logoTex.height : 2.85f;
        const float targetWidth = 780f;
        PlaceGuideRect(rt, new Vector2(0f, 342f), new Vector2(targetWidth, targetWidth / aspect));
        titleLogoRect = rt;
        titleLogoBasePos = rt.anchoredPosition;
    }

    private void ApplyTitleCardOceanStyle()
    {
        Transform parent = controlGuide.parent;
        if (parent == null) return;
        RectTransform titleCard = parent.Find("TitleCard") as RectTransform;
        if (titleCard == null) return;

        RectTransform band = titleCard.Find("Band") as RectTransform;
        if (band != null)
        {
            PlaceGuideRect(band, new Vector2(0f, 35f), new Vector2(1460f, 550f));
            if (band.TryGetComponent<Image>(out var oldImage))
            {
                oldImage.color = new Color(0f, 0f, 0f, 0f);
                oldImage.enabled = false;
                oldImage.raycastTarget = false;
            }
            EnsureOceanBackdrop(band, "OceanBanner", OceanPanelGraphic.PanelStyle.Banner, CyanAccent,
                                new Color(0.026f, 0.16f, 0.255f, 0.92f), new Color(0.007f, 0.042f, 0.095f, 0.95f), 0.5f);
            EnsureWaveDivider(band, "Title divider", new Vector2(0f, 76f), new Vector2(820f, 18f), CyanAccent, 0.3f);
            band.SetAsFirstSibling();
        }

        TMP_Text title = titleCard.Find("Title")?.GetComponent<TMP_Text>();
        if (title != null)
        {
            PlaceGuideRect(title.rectTransform, new Vector2(0f, 184f), new Vector2(1260f, 108f));
            title.color = new Color(0.88f, 0.98f, 1f);
            title.fontStyle = FontStyles.Bold;
            title.characterSpacing = 2.5f;
            title.alignment = TextAlignmentOptions.Center;
            title.enableAutoSizing = true;
            title.fontSizeMin = 40f;
            title.fontSizeMax = 72f;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            title.overflowMode = TextOverflowModes.Overflow;
        }
        TMP_Text subtitle = titleCard.Find("Subtitle")?.GetComponent<TMP_Text>();
        if (subtitle != null)
        {
            PlaceGuideRect(subtitle.rectTransform, new Vector2(0f, -34f), new Vector2(1180f, 232f));
            subtitle.color = new Color(0.80f, 0.93f, 0.99f);
            subtitle.alignment = TextAlignmentOptions.Center;
            subtitle.enableAutoSizing = true;
            subtitle.fontSizeMin = 26f;
            subtitle.fontSizeMax = 44f;
            subtitle.textWrappingMode = TextWrappingModes.Normal;
            subtitle.overflowMode = TextOverflowModes.Overflow;
        }
    }

    private RectTransform GuideCard(string name, float x, Color accent, float wavePhase)
    {
        RectTransform card = controlGuide.Find(name) as RectTransform;
        if (card == null)
            card = Rect(name, controlGuide, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
        PlaceGuideRect(card, new Vector2(x, -16f), new Vector2(812f, 656f));
        if (card.TryGetComponent<Image>(out var background))
        {
            background.color = new Color(0f, 0f, 0f, 0f);
            background.enabled = false;
            background.raycastTarget = false;
        }
        EnsureOceanBackdrop(card, "OceanCard", OceanPanelGraphic.PanelStyle.Card, accent, PanelTop, PanelBot, wavePhase);
        return card;
    }

    private static OceanPanelGraphic EnsureOceanBackdrop(RectTransform parent, string name, OceanPanelGraphic.PanelStyle style,
                                                         Color accent, Color top, Color bottom, float phase)
    {
        RectTransform child = parent.Find(name) as RectTransform;
        if (child == null)
        {
            child = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            child.SetParent(parent, false);
        }
        child.anchorMin = Vector2.zero;
        child.anchorMax = Vector2.one;
        child.offsetMin = Vector2.zero;
        child.offsetMax = Vector2.zero;
        child.localScale = Vector3.one;
        child.localRotation = Quaternion.identity;
        child.SetAsFirstSibling();
        OceanPanelGraphic gfx = child.GetComponent<OceanPanelGraphic>();
        if (gfx == null) gfx = child.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(style, accent, top, bottom, pearls: true, phase: phase);
        gfx.raycastTarget = false;
        return gfx;
    }

    private static void EnsureGuideWell(RectTransform parent, string name, Vector2 position, Vector2 size, Color accent)
    {
        RectTransform well = parent.Find(name) as RectTransform;
        if (well == null)
            well = Rect(name, parent, new Vector2(0.5f, 0.5f), position, size);
        PlaceGuideRect(well, position, size);
        OceanPanelGraphic gfx = well.GetComponent<OceanPanelGraphic>();
        if (gfx == null) gfx = well.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.Well, accent, WellTop, WellBot, pearls: false);
        gfx.raycastTarget = false;
        if (parent.childCount > 1) well.SetSiblingIndex(1);
    }

    private static void EnsureWaveDivider(RectTransform parent, string name, Vector2 position, Vector2 size, Color accent, float phase)
    {
        RectTransform div = parent.Find(name) as RectTransform;
        if (div == null)
            div = Rect(name, parent, new Vector2(0.5f, 0.5f), position, size);
        PlaceGuideRect(div, position, size);
        OceanPanelGraphic gfx = div.GetComponent<OceanPanelGraphic>();
        if (gfx == null) gfx = div.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.WaveDivider, accent, PanelTop, PanelBot, pearls: true, phase: phase);
        gfx.raycastTarget = false;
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
        PlaceGuideRect(visual, new Vector2(0f, -48f), size);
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
        // Museum Mode: START, HIGH SCORE, CREDITS. Testing adds START (MOUSE). Esc closes the game.
        const float width = 656f, startHeight = 68f, itemHeight = 54f, gap = 12f;
        bool testing = ShowTestingOptions;
        int count = testing ? 4 : 3;
        float buttons = (testing ? 2 : 1) * startHeight + 2 * itemHeight + (count - 1) * gap;
        float footer = testing ? 62f : 38f;
        RectTransform panel = PagePanel(Page.Main, "Main menu",
            new Vector2(width, 28f + 46f + 22f + buttons + 16f + footer + 24f), CyanAccent, 0f);

        float y = 26f;
        TMP_Text heading = TopLabel(panel, "Heading", "MAIN MENU", 32f, ref y, 44f);
        heading.fontStyle = FontStyles.Bold;
        heading.characterSpacing = 5f;
        heading.color = new Color(0.86f, 0.98f, 1f);
        TopWaveDivider(panel, ref y, 360f, CyanAccent, 0f);

        if (testing)
            AddItem(Page.Main, panel, "START (MOUSE)", ref y, startHeight, StartKeyboardGame, KeyboardStartHint, true, 560f, AquaAccent, skipArduinoTilt: true);
        arduinoStartIndex = AddItem(Page.Main, panel, "START", ref y, startHeight, StartArduinoGame, ArduinoStartHint, true, 560f, AquaAccent);
        highScoreIndex = AddItem(Page.Main, panel, "HIGH SCORE", ref y, itemHeight, () => ShowPage(Page.HighScore), null, false, 560f, CyanAccent);
        creditsIndex = AddItem(Page.Main, panel, "CREDITS", ref y, itemHeight, () => ShowPage(Page.Credits), null, false, 560f, CyanAccent);
        exitIndex = 0;

        y += 14f - gap;
        mainFooter = TopLabel(panel, "Help", "", 18f, ref y, footer);
        mainFooter.color = Soft;
        mainFooter.enableAutoSizing = true;
        mainFooter.fontSizeMin = 12f;
        mainFooter.fontSizeMax = 18f;
    }

    private void BuildHighScorePage()
    {
        RectTransform panel = PagePanel(Page.HighScore, "High score", new Vector2(828f, 738f), GoldAccent, 0.9f);
        float y = 26f;
        TMP_Text heading = TopLabel(panel, "Heading", "HIGH SCORE", 36f, ref y, 48f);
        heading.fontStyle = FontStyles.Bold;
        heading.characterSpacing = 5f;
        heading.color = new Color(1f, 0.93f, 0.72f);
        TopWaveDivider(panel, ref y, 440f, GoldAccent, 0.6f);

        RectTransform well = TopWell(panel, "Score well", ref y, 744f, 514f, CyanAccent);
        highScoreBody = Label("Scores", well, "", 27f, Vector2.zero, new Vector2(692f, 476f));
        highScoreBody.alignment = TextAlignmentOptions.TopLeft;
        highScoreBody.enableAutoSizing = true;
        highScoreBody.fontSizeMin = 14f;
        highScoreBody.fontSizeMax = 27f;

        y += 16f;
        AddItem(Page.HighScore, panel, "BACK", ref y, 64f, () => ShowPage(Page.Main), BackHint, false, 380f, CyanAccent);
    }

    private void BuildCreditsPage()
    {
        RectTransform panel = PagePanel(Page.Credits, "Credits", new Vector2(1432f, 920f), AquaAccent, 1.8f);
        float y = 24f;
        TMP_Text heading = TopLabel(panel, "Heading", "CREDITS", 36f, ref y, 48f);
        heading.fontStyle = FontStyles.Bold;
        heading.characterSpacing = 6f;
        heading.color = new Color(0.84f, 1f, 0.96f);
        TopWaveDivider(panel, ref y, 520f, AquaAccent, 1.1f);

        TextAsset source = creditsText != null ? creditsText : Resources.Load<TextAsset>("GameCredits");
        string text = source != null ? source.text : null;
        string[] columns = SplitCredits(string.IsNullOrWhiteSpace(text) ? FallbackCredits : text);
        const float columnHeight = 708f;
        for (int c = 0; c < 2; c++)
        {
            RectTransform well = Rect(c == 0 ? "Left well" : "Right well", panel, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(666f, columnHeight));
            well.pivot = new Vector2(0.5f, 1f);
            well.anchoredPosition = new Vector2(c == 0 ? -346f : 346f, -y);
            OceanPanelGraphic wellGfx = well.gameObject.AddComponent<OceanPanelGraphic>();
            wellGfx.Configure(OceanPanelGraphic.PanelStyle.Well, c == 0 ? CyanAccent : AquaAccent, WellTop, WellBot, pearls: false);
            wellGfx.raycastTarget = false;

            TMP_Text column = Label(c == 0 ? "Left column" : "Right column", well, c < columns.Length ? columns[c] : "",
                                    20f, Vector2.zero, new Vector2(612f, columnHeight - 48f));
            column.alignment = TextAlignmentOptions.TopLeft;
            column.textWrappingMode = TextWrappingModes.Normal;
            column.overflowMode = TextOverflowModes.Truncate;
            column.lineSpacing = 10f;
            column.paragraphSpacing = 8f;
            column.enableAutoSizing = true;
            column.fontSizeMin = 13f;
            column.fontSizeMax = 20f;
        }
        y += columnHeight + 16f;
        AddItem(Page.Credits, panel, "BACK", ref y, 64f, () => ShowPage(Page.Main), BackHint, false, 380f, AquaAccent);
    }

    private void BuildConfirmExitPage()
    {
        RectTransform panel = PagePanel(Page.ConfirmExit, "Confirm exit", new Vector2(588f, 296f), CoralAccent, 2.4f);
        float y = 26f;
        TMP_Text heading = TopLabel(panel, "Heading", "QUIT THE GAME?", 32f, ref y, 44f);
        heading.fontStyle = FontStyles.Bold;
        heading.characterSpacing = 3f;
        TopWaveDivider(panel, ref y, 320f, CoralAccent, 0.5f);
        TMP_Text note = TopLabel(panel, "Note", "The game will close.", 18f, ref y, 28f);
        note.color = Soft;
        y += 12f;
        AddItem(Page.ConfirmExit, panel, "NO, GO BACK", ref y, 62f, () => ShowPage(Page.Main), BackHint, false, 440f, CyanAccent);
        AddItem(Page.ConfirmExit, panel, "YES, QUIT", ref y, 52f, QuitGame, null, false, 440f, CoralAccent);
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
    private RectTransform PagePanel(Page owner, string name, Vector2 size, Color accent, float wavePhase)
    {
        RectTransform panel = Rect(name, canvasRoot.transform, new Vector2(0.5f, 0f), Vector2.zero, size);
        panel.pivot = new Vector2(0.5f, 0f);
        panel.anchoredPosition = new Vector2(0f, 58f);
        OceanPanelGraphic gfx = panel.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.Card, accent, PanelTop, PanelBot, pearls: true, phase: wavePhase);
        gfx.raycastTarget = true;
        panel.gameObject.SetActive(false);
        pages[owner] = panel.gameObject;
        items[owner] = new List<MenuItem>();
        return panel;
    }

    private static void TopWaveDivider(RectTransform panel, ref float y, float width, Color accent, float phase)
    {
        RectTransform div = Rect("Wave divider", panel, new Vector2(0.5f, 1f), new Vector2(0f, -y - 7f), new Vector2(width, 16f));
        OceanPanelGraphic gfx = div.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.WaveDivider, accent, PanelTop, PanelBot, pearls: true, phase: phase);
        gfx.raycastTarget = false;
        y += 22f;
    }

    private static RectTransform TopWell(RectTransform panel, string name, ref float y, float width, float height, Color accent)
    {
        RectTransform well = Rect(name, panel, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(width, height));
        well.pivot = new Vector2(0.5f, 1f);
        well.anchoredPosition = new Vector2(0f, -y);
        OceanPanelGraphic gfx = well.gameObject.AddComponent<OceanPanelGraphic>();
        gfx.Configure(OceanPanelGraphic.PanelStyle.Well, accent, WellTop, WellBot, pearls: false);
        gfx.raycastTarget = false;
        y += height;
        return well;
    }

    /// <summary>A button placed down from the panel's top at 'y' (which then moves past it).</summary>
    private int AddItem(Page owner, RectTransform panel, string text, ref float y, float height, Action choose,
                        Func<bool, string> hint = null, bool isStart = false, float width = 560f, Color? accentColor = null,
                        bool skipArduinoTilt = false)
    {
        var size = new Vector2(width, height);
        RectTransform rect = Rect(text, panel, new Vector2(0.5f, 1f), Vector2.zero, size);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.anchoredPosition = new Vector2(0f, -y);
        y += height + 12f;

        Color accent = accentColor ?? CyanAccent;
        OceanPanelGraphic graphic = rect.gameObject.AddComponent<OceanPanelGraphic>();
        graphic.Configure(OceanPanelGraphic.PanelStyle.Button, accent, ButtonTop, ButtonBot, pearls: true, phase: y * 0.015f);
        graphic.raycastTarget = true;

        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = graphic;
        button.transition = Selectable.Transition.None;
        // The menu moves the highlight itself (keyboard, tilt, pointer), not the UI navigation.
        button.navigation = new Navigation { mode = Navigation.Mode.None };

        var item = new MenuItem
        {
            Text = text, Graphic = graphic, HintText = hint, Choose = choose, IsStart = isStart, SkipArduinoTilt = skipArduinoTilt,
            Label = Label("Label", rect, text, 24f, Vector2.zero, new Vector2(width - 48f, 32f)),
        };
        item.Label.fontStyle = FontStyles.Bold;
        item.Label.characterSpacing = 2.2f;
        item.Label.textWrappingMode = TextWrappingModes.NoWrap;
        item.Label.enableAutoSizing = true;
        item.Label.fontSizeMin = 16f;
        item.Label.fontSizeMax = 24f;
        if (hint != null)
        {
            item.Label.rectTransform.anchoredPosition = new Vector2(0f, height * 0.5f - 23f);
            item.Hint = Label("Hint", rect, "", 16f, new Vector2(0f, -height * 0.5f + 15f), new Vector2(width - 48f, 22f));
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
        label.textWrappingMode = TextWrappingModes.Normal;
        label.color = Ink;
        label.raycastTarget = false;
        return label;
    }
}
