using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// Arcade-style name entry after GAME OVER, when the run makes the top 10 (HighScoreTable).
/// An on-screen keyboard that works with the controller alone:
///   Arduino  : TILT up / down / left / right to move, SQUEEZE to press the key. Pick DONE to save.
///   Keyboard : type the name (Enter = done), or arrow keys + Enter. Backspace deletes.
///   Mouse    : click the keys.
/// While it is open the GAME OVER screen waits (GameManager.HoldGameOver). Left alone for
/// 'idleTimeout' seconds (the visitor walked away), it saves what was typed, or the default name.
/// GameManager adds this automatically.
/// </summary>
public class NameEntry : MonoBehaviour
{
    [Tooltip("Seconds of the GAME OVER screen before the name entry opens.")]
    [SerializeField] private float showAfter = 1.8f;
    [Tooltip("Saves automatically after this many seconds with no input (the player walked away).")]
    [SerializeField] private float idleTimeout = 45f;
    [Tooltip("Name used when nothing was entered.")]
    [SerializeField] private string defaultName = "SHARK";
    [Tooltip("How far the controller must be tilted (0-1 of full tilt) to move between keys.")]
    [SerializeField, Range(0.2f, 0.95f)] private float tiltToMove = 0.48f;

    private const string SpaceKey = "SPACE", DeleteKey = "DEL", DoneKey = "DONE";
    private static readonly string[][] Layout =
    {
        new[] { "A", "B", "C", "D", "E", "F", "G" },
        new[] { "H", "I", "J", "K", "L", "M", "N" },
        new[] { "O", "P", "Q", "R", "S", "T", "U" },
        new[] { "V", "W", "X", "Y", "Z", SpaceKey, DeleteKey },
        new[] { DoneKey },
    };

    private static readonly Color PanelTop = new Color(0.025f, 0.145f, 0.235f, 0.96f);
    private static readonly Color PanelBot = new Color(0.007f, 0.04f, 0.088f, 0.98f);
    private static readonly Color KeyTop = new Color(0.045f, 0.185f, 0.28f, 0.95f);
    private static readonly Color KeyBot = new Color(0.016f, 0.082f, 0.155f, 0.97f);
    private static readonly Color WellTop = new Color(0.005f, 0.032f, 0.068f, 0.96f);
    private static readonly Color WellBot = new Color(0.002f, 0.016f, 0.04f, 0.98f);
    private static readonly Color CyanAccent = new Color(0.28f, 0.88f, 0.98f, 1f);
    private static readonly Color DoneAccent = new Color(0.28f, 0.92f, 0.64f, 1f);
    private static readonly Color DeleteAccent = new Color(1f, 0.58f, 0.44f, 1f);
    private static readonly Color Ink = new Color(0.92f, 0.98f, 1f);
    private static readonly Color Soft = new Color(0.70f, 0.86f, 0.95f);
    private static readonly Color Good = new Color(0.45f, 0.96f, 0.66f);

    private GameManager gm;
    private PlayerInputProvider input;
    private GameObject canvasRoot;
    private TMP_Text titleText, scoreText, nameText, hintText;
    private OceanPanelGraphic[][] keyGraphics;
    private TMP_Text[][] keyLabels;

    private readonly StringBuilder typed = new StringBuilder();
    private bool pending, open;
    private float openAt, lastInput;
    private int row, col, rememberedCol;
    private int rank;
    private float carbon;
    private int days;

    // Direct tilt aim: nose pitch -> row (up=top, down=DONE), nose steer -> col (left..right) with anti-flicker hysteresis.
    private bool tiltAimActive;
    private float restPitch, restSteer;
    private float smoothedPitch, smoothedSteer;
    private float rowLockUntil, colLockUntil;

    /// <summary>True while the player is entering a name.</summary>
    public bool IsOpen => open;

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null) { enabled = false; return; }
        input = gm.InputProvider as PlayerInputProvider;
        Build();
        canvasRoot.SetActive(false);
        gm.StateChanged += HandleStateChanged;
    }

    private void OnDestroy()
    {
        if (gm != null) gm.StateChanged -= HandleStateChanged;
        if (open && Keyboard.current != null) Keyboard.current.onTextInput -= HandleText;
        if (canvasRoot != null) Destroy(canvasRoot);
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        if (next == GameState.Surface)
        {
            // GAME OVER: does this run make the top 10?
            carbon = gm.TotalCarbonGrams;
            days = gm.DaysSurvived;
            rank = HighScoreTable.RankFor(carbon, days);
            pending = rank > 0;
            if (pending)
            {
                openAt = Time.unscaledTime + showAfter;
                gm.HoldGameOver = true;
            }
        }
        else if (pending || open)
        {
            Close();   // left the GAME OVER screen another way (e.g. reset to the title)
        }
    }

    private void Update()
    {
        if (pending && !open && Time.unscaledTime >= openAt) Open();
        if (!open) return;

        EventSystem events = EventSystem.current;
        if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);

        int dx = 0, dy = 0;
        bool press = false;
        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.leftArrowKey.wasPressedThisFrame) dx = -1;
            if (keyboard.rightArrowKey.wasPressedThisFrame) dx = 1;
            if (keyboard.upArrowKey.wasPressedThisFrame) dy = -1;
            if (keyboard.downArrowKey.wasPressedThisFrame) dy = 1;
            // Space is also the hidden backup for the squeeze, so it presses the highlighted key.
            press = keyboard.enterKey.wasPressedThisFrame || keyboard.numpadEnterKey.wasPressedThisFrame ||
                    keyboard.spaceKey.wasPressedThisFrame;
            if (keyboard.backspaceKey.wasPressedThisFrame) { Type(DeleteKey); Touched(); }
        }

        if (input != null && input.HardwareImuReady)
        {
            UpdateDirectTiltAim();
            if (input.HardwarePressedThisFrame) press = true;
        }

        if (dx != 0 || dy != 0)
        {
            tiltAimActive = false;
            restPitch = smoothedPitch;
            restSteer = smoothedSteer;
            Move(dx, dy);
            Touched();
        }
        if (press) { Type(Layout[row][col]); Touched(); }
        if (!open) return;   // DONE was pressed

        if (Time.unscaledTime - lastInput > idleTimeout) { Submit(); return; }
        Refresh();
    }

    /// <summary>
    /// Direct tilt aim for the virtual keyboard: nose up/down picks the row (A-G down to DONE)
    /// and nose left/right picks the column. Zero auto-repeat, so stopping your hand stops the cursor immediately.
    /// </summary>
    private void UpdateDirectTiltAim()
    {
        float k = 1f - Mathf.Exp(-10f * Time.unscaledDeltaTime);
        float prevPitch = smoothedPitch;
        float prevSteer = smoothedSteer;
        smoothedPitch = Mathf.Lerp(smoothedPitch, input.HardwarePitch, k);
        smoothedSteer = Mathf.Lerp(smoothedSteer, input.HardwareSteer, k);

        if (!tiltAimActive)
        {
            if (Mathf.Abs(smoothedPitch - restPitch) < 0.16f && Mathf.Abs(smoothedSteer - restSteer) < 0.16f)
                return;
            tiltAimActive = true;
        }

        // Cross-axis stabilization + brief post-step settle lock: prevents trailing L-shaped hooks
        // when your wrist slightly twists or dips right at the end of a vertical or horizontal sweep.
        float now = Time.unscaledTime;
        float dPitch = Mathf.Abs(smoothedPitch - prevPitch);
        float dSteer = Mathf.Abs(smoothedSteer - prevSteer);
        bool rowLocked = now < rowLockUntil;
        bool colLocked = now < colLockUntil;
        float rowMargin = rowLocked ? 1.15f : (dSteer > dPitch * 1.5f && dSteer > 0.002f ? 0.90f : 0.68f);
        float colMargin = colLocked ? 1.15f : (dPitch > dSteer * 1.5f && dPitch > 0.002f ? 0.90f : 0.68f);

        float pitchSpan = Mathf.Clamp(tiltToMove * 1.6f, 0.55f, 0.85f); // comfortable ~23 deg up .. ~23 deg down across 5 rows
        float steerSpan = Mathf.Clamp(tiltToMove * 1.5f, 0.52f, 0.80f); // comfortable ~32 deg left .. ~32 deg right across 7 cols

        float rowCont = Mathf.InverseLerp(pitchSpan, -pitchSpan, smoothedPitch) * (Layout.Length - 1);
        int targetRow = row;
        if (Mathf.Abs(rowCont - row) >= rowMargin)
            targetRow = Mathf.Clamp(Mathf.RoundToInt(rowCont), 0, Layout.Length - 1);

        int maxCol = Layout[targetRow].Length - 1;
        // Leaving the 1-wide DONE row restores the last remembered column cleanly instead of snapping sideways.
        int baseCol = row == Layout.Length - 1 && targetRow < Layout.Length - 1
            ? Mathf.Min(rememberedCol, maxCol)
            : Mathf.Min(col, maxCol);
        int targetCol = maxCol == 0 ? 0 : baseCol;
        if (maxCol > 0)
        {
            float colCont = Mathf.InverseLerp(-steerSpan, steerSpan, smoothedSteer) * maxCol;
            if (Mathf.Abs(colCont - baseCol) >= colMargin)
                targetCol = Mathf.Clamp(Mathf.RoundToInt(colCont), 0, maxCol);
        }

        if (targetRow != row || targetCol != col)
        {
            bool movedRow = targetRow != row;
            bool movedCol = targetCol != col && !(row == Layout.Length - 1 || targetRow == Layout.Length - 1);
            if (movedRow && !movedCol) colLockUntil = now + 0.24f;
            else if (movedCol && !movedRow) rowLockUntil = now + 0.24f;

            row = targetRow;
            col = targetCol;
            if (row < Layout.Length - 1) rememberedCol = col;
            GameAudioManager.Instance?.PlayUiHover();
            Touched();
        }
    }

    private void Touched() => lastInput = Time.unscaledTime;

    private void Move(int dx, int dy)
    {
        int prevRow = row, prevCol = col;
        if (dy != 0)
        {
            int last = Layout.Length - 1;
            if (row < last) rememberedCol = col;
            row = (row + dy + Layout.Length) % Layout.Length;
            col = row == last ? 0 : Mathf.Min(rememberedCol, Layout[row].Length - 1);
        }
        if (dx != 0 && Layout[row].Length > 1)
        {
            col = (col + dx + Layout[row].Length) % Layout[row].Length;
            rememberedCol = col;
        }
        if (row != prevRow || col != prevCol)
            GameAudioManager.Instance?.PlayUiHover();
    }

    private void Type(string key)
    {
        switch (key)
        {
            case DoneKey:
                GameAudioManager.Instance?.PlayKeyDone();
                Submit();
                return;
            case DeleteKey:
                if (typed.Length > 0) typed.Length--;
                GameAudioManager.Instance?.PlayKeyDelete();
                return;
            case SpaceKey:
                if (typed.Length > 0 && typed.Length < HighScoreTable.MaxNameLength && typed[typed.Length - 1] != ' ')
                    typed.Append(' ');
                GameAudioManager.Instance?.PlayKeyTap();
                return;
            default:
                if (typed.Length < HighScoreTable.MaxNameLength) typed.Append(key);
                GameAudioManager.Instance?.PlayKeyTap();
                return;
        }
    }

    // A real keyboard can just type the name; the highlight then jumps to DONE, so Enter saves.
    private void HandleText(char c)
    {
        if (!open || !char.IsLetterOrDigit(c) || c > 127) return;
        Type(char.ToUpperInvariant(c).ToString());
        row = Layout.Length - 1;
        col = 0;
        Touched();
    }

    private void Open()
    {
        pending = false;
        open = true;
        typed.Clear();
        row = col = rememberedCol = 0;
        tiltAimActive = false;
        smoothedPitch = smoothedSteer = 0f;
        restPitch = restSteer = 0f;
        rowLockUntil = colLockUntil = 0f;
        lastInput = Time.unscaledTime;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        if (input != null) input.CalibrateHardwareTilt();   // the current hold counts as level
        if (Keyboard.current != null) Keyboard.current.onTextInput += HandleText;
        if (titleText != null) titleText.text = rank == 1 ? "NEW HIGH SCORE!" : "ENTER YOUR NAME";
        scoreText.text = $"You are <b>#{rank}</b> on the board  ·  carbon stored <b><color=#73F299>~{carbon:0.0} g</color></b>  ·  <b>{days}</b> days survived";
        bool arduino = input != null && input.UsingHardware;
        hintText.text = arduino
            ? "<b>Tilt</b> to move  ·  <b>squeeze</b> to pick a letter  ·  pick <b>DONE</b> when finished"
            : "Click keys on the virtual keyboard  ·  or type your name and press <b>Enter</b>";
        canvasRoot.SetActive(true);
        GameAudioManager.Instance?.PlayHighScoreFanfare();
        Refresh();
    }

    private void Submit()
    {
        string name = typed.ToString().Trim();
        HighScoreTable.Add(string.IsNullOrEmpty(name) ? defaultName : name, carbon, days);
        Close();
        if (gm.CurrentState == GameState.Surface) gm.ResetToTitle();
    }

    private void Close()
    {
        if (open && Keyboard.current != null) Keyboard.current.onTextInput -= HandleText;
        pending = open = false;
        if (canvasRoot != null) canvasRoot.SetActive(false);
        gm.HoldGameOver = false;
    }

    private void Refresh()
    {
        bool blink = Mathf.Repeat(Time.unscaledTime * 2f, 1f) < 0.6f;
        int left = HighScoreTable.MaxNameLength - typed.Length;
        string cursor = left > 0 ? (blink ? "_" : " ") : "";
        string rest = left > 1 ? new string('_', left - 1) : "";
        nameText.text = $"<mspace=0.75em>{typed}<color=#73F299>{cursor}</color><color=#2F5368>{rest}</color></mspace>";

        for (int r = 0; r < Layout.Length; r++)
            for (int c = 0; c < Layout[r].Length; c++)
            {
                bool on = r == row && c == col;
                keyGraphics[r][c].Highlighted = on;
                string key = Layout[r][c];
                if (key == DoneKey) keyLabels[r][c].color = on ? Color.white : Good;
                else if (key == DeleteKey) keyLabels[r][c].color = on ? Color.white : new Color(1f, 0.76f, 0.66f);
                else keyLabels[r][c].color = on ? Color.white : Ink;
            }
    }

    // ------------------------------------------------------------------ building
    private void Build()
    {
        canvasRoot = new GameObject("Name Entry Canvas", typeof(RectTransform), typeof(Canvas),
                                    typeof(CanvasScaler), typeof(GraphicRaycaster));
        Canvas canvas = canvasRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 35;   // over the GAME OVER panel (HUD 25) and the menu (30)
        CanvasScaler scaler = canvasRoot.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        scaler.matchWidthOrHeight = 1f;

        const float keyW = 108f, keyH = 66f, gap = 12f;
        float gridW = 7 * keyW + 6 * gap;
        RectTransform panel = Rect("Name entry", canvasRoot.transform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1010f, 756f));
        OceanPanelGraphic panelBg = panel.gameObject.AddComponent<OceanPanelGraphic>();
        panelBg.Configure(OceanPanelGraphic.PanelStyle.Card, DoneAccent, PanelTop, PanelBot, pearls: true, phase: 0.4f);
        panelBg.raycastTarget = true;

        float y = 26f;
        titleText = Top(panel, "Title", "ENTER YOUR NAME", 44f, ref y, 54f);
        titleText.fontStyle = FontStyles.Bold;
        titleText.color = Good;
        titleText.characterSpacing = 3f;

        RectTransform divider = Rect("Wave divider", panel, new Vector2(0.5f, 1f), new Vector2(0f, -y - 6f), new Vector2(540f, 16f));
        OceanPanelGraphic dividerGfx = divider.gameObject.AddComponent<OceanPanelGraphic>();
        dividerGfx.Configure(OceanPanelGraphic.PanelStyle.WaveDivider, DoneAccent, PanelTop, PanelBot, pearls: true, phase: 0.2f);
        dividerGfx.raycastTarget = false;
        y += 18f;

        scoreText = Top(panel, "Score", "", 22f, ref y, 36f);
        scoreText.color = Soft;
        y += 10f;

        RectTransform nameBox = Rect("Name box", panel, new Vector2(0.5f, 1f), new Vector2(0f, -y), new Vector2(640f, 92f));
        nameBox.pivot = new Vector2(0.5f, 1f);
        nameBox.anchoredPosition = new Vector2(0f, -y);
        OceanPanelGraphic nameBg = nameBox.gameObject.AddComponent<OceanPanelGraphic>();
        nameBg.Configure(OceanPanelGraphic.PanelStyle.Well, CyanAccent, WellTop, WellBot, pearls: false);
        nameBg.raycastTarget = false;
        nameText = Label("Name", nameBox, "", 60f, Vector2.zero, new Vector2(600f, 88f));
        nameText.fontStyle = FontStyles.Bold;
        y += 92f + 22f;

        keyGraphics = new OceanPanelGraphic[Layout.Length][];
        keyLabels = new TMP_Text[Layout.Length][];
        for (int r = 0; r < Layout.Length; r++)
        {
            int count = Layout[r].Length;
            keyGraphics[r] = new OceanPanelGraphic[count];
            keyLabels[r] = new TMP_Text[count];
            for (int c = 0; c < count; c++)
            {
                float w = count == 1 ? gridW : keyW;
                float x = count == 1 ? 0f : -gridW * 0.5f + keyW * 0.5f + c * (keyW + gap);
                string key = Layout[r][c];
                RectTransform rect = Rect(key, panel, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(w, keyH));
                rect.pivot = new Vector2(0.5f, 1f);
                rect.anchoredPosition = new Vector2(x, -y);

                Color keyAccent = key == DoneKey ? DoneAccent : key == DeleteKey ? DeleteAccent : CyanAccent;
                OceanPanelGraphic gfx = rect.gameObject.AddComponent<OceanPanelGraphic>();
                gfx.Configure(OceanPanelGraphic.PanelStyle.Button, keyAccent, KeyTop, KeyBot,
                              pearls: key == DoneKey, phase: (r * 0.7f + c * 0.35f));
                gfx.raycastTarget = true;

                Button button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = gfx;
                button.transition = Selectable.Transition.None;
                button.navigation = new Navigation { mode = Navigation.Mode.None };

                TMP_Text label = Label("Label", rect, key, key.Length > 1 ? 24f : 34f, Vector2.zero, new Vector2(w - 10f, keyH));
                label.fontStyle = FontStyles.Bold;
                if (key == DoneKey) { label.color = Good; label.characterSpacing = 4f; }
                else if (key == DeleteKey) label.color = new Color(1f, 0.76f, 0.66f);

                int kr = r, kc = c;
                button.onClick.AddListener(() => { row = kr; col = kc; Touched(); Type(key); });
                EventTrigger trigger = rect.gameObject.AddComponent<EventTrigger>();
                var enter = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
                enter.callback.AddListener(_ =>
                {
                    if (row != kr || col != kc) GameAudioManager.Instance?.PlayUiHover();
                    row = kr; col = kc;
                    tiltAimActive = false;
                    restPitch = smoothedPitch;
                    restSteer = smoothedSteer;
                    Touched();
                });
                trigger.triggers.Add(enter);

                keyGraphics[r][c] = gfx;
                keyLabels[r][c] = label;
            }
            y += keyH + gap;
        }

        y += 6f;
        hintText = Top(panel, "Hint", "", 20f, ref y, 46f);
        hintText.color = Soft;
        hintText.enableAutoSizing = true;
        hintText.fontSizeMin = 12f;
        hintText.fontSizeMax = 20f;
    }

    private static TMP_Text Top(RectTransform panel, string name, string text, float size, ref float y, float height)
    {
        TMP_Text label = Label(name, panel, text, size, Vector2.zero, new Vector2(panel.sizeDelta.x - 40f, height));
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
