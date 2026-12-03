using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Shark controller for the lantern shark's day. Behaviour depends on GameManager's state:
///   Intro   : the selected input source starts/skips the intro via GameManager.
///   Rise /
///   Eat /
///   Day     : hardware auto-swims along the nose; desktop uses mouse look and WASD movement.
///             Tilt the physical controller left/right to turn.
///             Tilt it up/down to pitch the nose up/down. Because the shark swims
///             along its nose, pitching up makes it climb.
///             Holding the squeeze (or Left Shift) boosts. Boosting uses STAMINA - the shark's
///             breath: squeeze = breathe out and dash, let go = breathe in and recover. At 0 the
///             shark is out of breath and can't boost until it has recovered a little.
///   Return  : the same - at dawn the player swims back down to the deep.
///             Day: above the deep sea (IsExposed), sight-hunting predators can see the shark in
///             the daylight and hunt it (DangerSpawner) - that is what sends it home, like in real life.
///             Nothing is forced. (The old invisible wall and daylight damage are optional, off by default.)
///   Surface : (GAME OVER) the shark levels out and glides forward slowly, no input.
/// GameManager's input source supplies steering and boost. Scenes without one
/// retain the original keyboard and optional physical-controller controls.
/// </summary>
public class SharkRise : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;
    [Tooltip("Legacy input source for scenes without a GameManager input provider.")]
    [SerializeField] private ControllerInputProvider joycon;
    [Tooltip("Optional. A child object holding the shark MODEL (with identity rotation). " +
             "It is pitched and banked to match the movement. Leave empty to skip.")]
    [SerializeField] private Transform visual;

    /// <summary>Mouse-look aim for the desktop follow camera, positive upward.</summary>
    public float DesktopPitch => pitchAngle;

    [Header("Desktop swimming")]
    [SerializeField, Range(10f, 85f)] private float desktopLookLimit = 70f;

    [Header("Forward movement")]
    [Tooltip("Natural lanternshark (Etmopterus) cruising speed (~0.45 m/s in nature, scaled 10x for the game ocean).")]
    [SerializeField] private float forwardSpeed = 4.5f;

    [Header("Steering (tilt left/right, or A / D)")]
    [Tooltip("Degrees per second at full tilt.")]
    [SerializeField] private float turnSpeed = 72f;
    [Tooltip("Seconds of smoothing on steering. Hides jitter from pressing the button while tilting.")]
    [SerializeField] private float turnSmoothing = 0.15f;

    [Header("Pitch (tilt up/down, or W / S)")]
    [Tooltip("Nose-up angle at full upward tilt. The shark swims along its nose, so climb speed is " +
             "roughly speed x sin(angle).")]
    [SerializeField] private float maxClimbAngle = 45f;   // was 20: W / tilt-up barely lifted the nose
    [Tooltip("Nose-down angle at full downward tilt.")]
    [SerializeField] private float maxDiveAngle = 40f;    // was 15
    [Tooltip("Seconds of smoothing on the pitch angle. Same as Turn Smoothing so up/down reacts as fast as left/right.")]
    [SerializeField] private float pitchSmoothing = 0.15f;  // was 0.25

    [Header("Boost (hold the squeeze / Left Mouse) and stamina (the shark's breath)")]
    [Tooltip("Speed multiplier at full boost (2.0 = 2x cruising speed, fast enough to catch prey and escape predators).")]
    [SerializeField, Min(1f)] private float boostMultiplier = 2f;
    [Tooltip("Seconds for a boost to reach full strength after the squeeze / Shift goes down.")]
    [SerializeField, Min(0.01f)] private float boostRampUp = 0.2f;
    [Tooltip("Seconds for a boost to fade out after letting go (or running out of breath).")]
    [SerializeField, Min(0.01f)] private float boostRampDown = 0.5f;
    [SerializeField, Min(1f)] private float maxStamina = 100f;
    [Tooltip("Stamina used per second while boosting. 100 / 14 = about 7.1 s of boost from full.")]
    [SerializeField, Min(0f)] private float staminaDrainPerSecond = 14f;
    [Tooltip("Stamina recovered per second while boost is released (breathing in).")]
    [SerializeField, Min(0f)] private float staminaRegenPerSecond = 22f;
    [Tooltip("Seconds after letting go before stamina starts to recover.")]
    [SerializeField, Min(0f)] private float staminaRegenDelay = 0.35f;
    [Tooltip("Out of breath at 0: no boost until stamina is back to this fraction of full.")]
    [SerializeField, Range(0f, 1f)] private float outOfBreathRecovery = 0.22f;

    [Header("Visual flair (only used if 'Visual' is assigned)")]
    [Tooltip("Degrees of roll at full turn. Flip the sign if it leans the wrong way.")]
    [SerializeField] private float maxBank = 25f;
    [SerializeField] private float visualSmoothing = 6f;

    [Header("Health (hurt by dangers, healed by eating)")]
    [SerializeField] private float maxHealth = 100f;
    [SerializeField] private float jellyfishDamage = 10f;
    [SerializeField] private float predatorDamage = 15f;
    [Tooltip("Health per prey at starting size. Growth reduces this by base food target / current target, so the required daily meals restore the same total HP.")]
    [SerializeField] private float healPerPrey = 10f;
    [Tooltip("Old rule, off by default: lose health above the deep sea by day. Instead, sight-hunting " +
             "predators (DangerSpawner) hunt a shark that stays up in the daylight.")]
    [SerializeField] private bool daylightHurts = false;
    [Tooltip("Old rule, off by default: an invisible wall at the top of the deep sea from 05:00 to 19:00.")]
    [SerializeField] private bool invisibleDayWall = false;
    [Tooltip("Only with Daylight Hurts: health lost per second while above the deep sea by day.")]
    [SerializeField] private float daylightDamagePerSecond = 6f;
    [Tooltip("How far above home depth the shark may drift in daytime before it starts losing health.")]
    [SerializeField] private float daylightMargin = 1f;

    [Header("Getting hurt (deep-sea dangers)")]
    [Tooltip("Seconds the shark is stunned (no control, slowed) after a sting or bite.")]
    [SerializeField] private float stunDuration = 0.6f;
    [Tooltip("Seconds protected from further bites and stings after a hit, including across swimming phases. Independent of the brief control stun.")]
    [SerializeField, Min(0f)] private float hitProtectionDuration = 2.5f;
    [Tooltip("How hard a hit knocks the shark away and back down (units/s, fades out).")]
    [SerializeField] private float knockbackSpeed = 9f;
    [Tooltip("Where rocks rise above home depth, being this close to the seafloor also counts as 'in the deep'.")]
    [SerializeField] private float homeClearance = 2.5f;

    [Header("Pose")]
    [Tooltip("Snap back to the starting position and rotation when returning to the Title")]
    [SerializeField] private bool resetPoseOnTitle = true;
    [Tooltip("Start (and come home) at the boundary between the midnight zone and the twilight zone, " +
             "instead of where the shark was placed in the scene. Static cameras framing the shark " +
             "(the title camera) move with it, so the title shot keeps its composition.")]
    [SerializeField] private bool startBetweenZones = true;
    [Tooltip("Minimum gap kept between the spawn point and the seafloor below it.")]
    [SerializeField] private float spawnFloorGap = 3f;

    /// <summary>True at the top of the twilight zone: the sunlit water above is too bright for a lantern shark.</summary>
    public bool AtLightLimit => gameManager != null && transform.position.y >= gameManager.CeilingY - 0.3f;

    /// <summary>Current swimming speed (forward speed plus any boost). Handy for animation and effects.</summary>
    public float CurrentSpeed { get; internal set; }

    /// <summary>How strong the boost is right now: 0 = none, 1 = full. Handy for camera FOV kicks or particles.</summary>
    public float BoostFraction => boostLevel;

    /// <summary>Stamina - the shark's breath. Boosting uses it; letting go of the squeeze / Shift refills it.</summary>
    public float Stamina { get; private set; } = 100f;
    public float MaxStamina => maxStamina;
    /// <summary>0 = out of breath, 1 = full.</summary>
    public float Stamina01 => maxStamina > 0f ? Mathf.Clamp01(Stamina / maxStamina) : 0f;
    /// <summary>True while the squeeze / Shift is boosting the shark.</summary>
    public bool IsBoosting { get; private set; }
    /// <summary>True from running out of stamina until it is back to OutOfBreathRecovery.</summary>
    public bool IsOutOfBreath { get; private set; }
    /// <summary>The fraction of stamina needed to boost again after running out.</summary>
    public float OutOfBreathRecovery => outOfBreathRecovery;
    /// <summary>Fired when stamina runs out.</summary>
    public event System.Action OutOfBreath;

    /// <summary>Daytime: true while the shark is above the deep sea, where sight hunters can see it in the daylight.</summary>
    public bool IsExposed { get; private set; }

    /// <summary>Daytime: true while the invisible wall at the top of the deep sea is holding the shark.</summary>
    public bool AtDayWall => dayWall && transform.position.y >= HomeY + daylightMargin * 0.5f - 0.05f;

    private bool dayWall;

    /// <summary>
    /// True while the shark is in the deep sea: at or below home depth (the midnight / twilight
    /// boundary), or close to the seafloor within the Midnight/lower-Twilight margin (tall seamounts
    /// poking up into upper Twilight never falsely count as "deep sea").
    /// </summary>
    public bool IsInDeep
    {
        get
        {
            Vector3 p = transform.position;
            if (p.y <= HomeY + daylightMargin) return true;
            if (p.y > OceanZones.MidnightTopY + 8f) return false;
            Terrain terrain = Terrain.activeTerrain;
            return terrain != null && p.y - (terrain.SampleHeight(p) + terrain.transform.position.y) <= homeClearance;
        }
    }

    /// <summary>The lowest the shark may go (the ocean seabed; TerrainGuard keeps it above the sculpted seafloor).</summary>
    public float SeabedY => seabedY;

    /// <summary>Home depth: where each night starts and where the shark returns to by sunrise.</summary>
    public float HomeY => startPosition.y;

    /// <summary>True for a moment after a sting or bite.</summary>
    public bool IsStunned => stunRemaining > 0f;

    /// <summary>Hits taken since Rise began.</summary>
    public int HitsTaken { get; private set; }

    public float Health { get; private set; } = 100f;
    public float MaxHealth => maxHealth;
    /// <summary>0 = no health left, 1 = full.</summary>
    public float Health01 => maxHealth > 0f ? Mathf.Clamp01(Health / maxHealth) : 0f;
    public float HealPerPrey => Mathf.Max(0f, healPerPrey) * (gameManager != null ? gameManager.PreyHealingMultiplier : 1f);
    public float PredatorDamage => Mathf.Max(0f, predatorDamage);
    public float JellyfishDamage => Mathf.Max(0f, jellyfishDamage);
    public float HitStunDuration => Mathf.Max(0f, stunDuration);
    public float HitProtectionDuration => Mathf.Max(HitStunDuration, hitProtectionDuration);
    public bool IsHitProtected => IsStunned || Time.time < hitProtectionUntil;

    /// <summary>Fired when the shark is stung or bitten: (what hit it, health lost).</summary>
    public event System.Action<string, float> Hurt;
    /// <summary>Fired when eating restores health: (health gained).</summary>
    public event System.Action<float> Healed;

    /// <summary>Restores health (called by SharkEater for each prey).</summary>
    public void Heal(float amount)
    {
        // A meal arriving later in the same frame as a lethal hit must not revive the shark.
        if (Health <= 0f || amount <= 0f) return;
        float before = Health;
        Health = Mathf.Min(maxHealth, Health + Mathf.Max(0f, amount));
        if (Health > before) Healed?.Invoke(Health - before);
    }

    private float stunRemaining;
    private float hitProtectionUntil;
    private Vector3 knockVelocity;
    private float externalDragMultiplier = 1f;
    private float externalDragUntil;

    /// <summary>Temporarily slows swimming speed (e.g. tangled in a ghost fishing net or coated in bunker oil).</summary>
    public void ApplyExternalDrag(float speedMultiplier, float duration)
    {
        float m = Mathf.Clamp(speedMultiplier, 0.2f, 1f);
        if (Time.time >= externalDragUntil || m < externalDragMultiplier)
            externalDragMultiplier = m;
        externalDragUntil = Mathf.Max(externalDragUntil, Time.time + Mathf.Max(0.05f, duration));
    }

    /// <summary>Drains stamina directly from environmental stress (oil plumes, breaking free of nets).</summary>
    public void DrainStamina(float amount)
    {
        if (amount <= 0f) return;
        Stamina = Mathf.Max(0f, Stamina - amount);
        if (Stamina <= 0f && !IsOutOfBreath)
        {
            IsBoosting = false;
            IsOutOfBreath = true;
            boostNeedsRelease = true;
            OutOfBreath?.Invoke();
        }
    }

    private float ActiveExternalDrag => Time.time < externalDragUntil ? externalDragMultiplier : 1f;

    /// <summary>
    /// Called by a danger (jellyfish sting, predator bite, brine, pollution, ordnance). Knocks the shark away
    /// from 'source' and takes control away for a moment. One recovery window protects against stacked hits.
    /// </summary>
    public void Hit(Vector3 source, string what)
    {
        if (Health <= 0f || IsHitProtected) return;
        bool isBrine = what == "brine";
        bool isMine = what == "mine";
        bool isRadiation = what == "radiation";
        bool isOil = what == "oil";
        bool isNet = what == "net";
        bool isPlastic = what == "plastic";

        float rawDamage = isMine ? 18f
                        : isBrine ? 12f
                        : isRadiation ? 8f
                        : isOil ? 7f
                        : (isNet || isPlastic) ? 6f
                        : what == "predator" ? PredatorDamage
                        : JellyfishDamage;

        float damage = Mathf.Min(Health, rawDamage);
        if (damage <= 0f) return;

        Vector3 away = transform.position - source;
        if (!isMine) away.y = 0f;
        away = away.sqrMagnitude > 0.001f ? away.normalized : -HorizontalForward();

        if (isMine)
        {
            // Heavy underwater blast shockwave flings the shark outward in 3D!
            knockVelocity = (away + Vector3.up * 0.25f).normalized * (knockbackSpeed * 1.55f);
            stunRemaining = HitStunDuration * 1.15f;
        }
        else if (isBrine)
        {
            // Dense anoxic hypersaline brine causes osmotic shock, drains oxygen (stamina), and bounces the shark upward!
            knockVelocity = (away * 0.45f + Vector3.up * 0.95f).normalized * knockbackSpeed;
            Stamina = Mathf.Max(0f, Stamina - 32f);
            stunRemaining = HitStunDuration * 0.72f;
        }
        else if (isPlastic)
        {
            knockVelocity = away * (knockbackSpeed * 0.25f);
            stunRemaining = HitStunDuration * 0.30f;
        }
        else if (isNet || isRadiation || isOil)
        {
            knockVelocity = (away * 0.85f + Vector3.up * 0.20f).normalized * (knockbackSpeed * 0.65f);
            if (isOil) Stamina = Mathf.Max(0f, Stamina - 15f);
            stunRemaining = HitStunDuration * 0.45f;
        }
        else
        {
            knockVelocity = (away + Vector3.down * 0.8f).normalized * knockbackSpeed;
            stunRemaining = HitStunDuration;
        }

        hitProtectionUntil = Time.time + HitProtectionDuration;
        boostLevel = 0f;
        IsBoosting = false;
        HitsTaken++;

        Health = Mathf.Max(0f, Health - damage);
        GameAudioManager.Instance?.PlayHit(what);
        Hurt?.Invoke(what, damage);   // GameManager sends the shark home when Health reaches 0
    }

    // Captured at Start: the shark is assumed to begin resting on the seabed.
    private float seabedY;
    private Vector3 startPosition;
    private Quaternion startRotation;

    private float smoothedTurn;
    private float pitchAngle;       // degrees, positive = nose up
    private float bank;
    private float boostLevel;            // 0..1, ramps up while boosting and fades after
    private float sharkBodyRadius = 0.45f;
    private float sinceHeld;             // seconds since the squeeze / Shift was last held
    // The squeeze that starts the game must be let go once before it can boost.
    private bool boostNeedsRelease = true;

    // Ignore input on the frame a state changes, so the press that starts
    // the game (Intro -> Rise) doesn't also trigger the first boost.
    private int stateChangeFrame = -1;

    private ControllerInputProvider Input => gameManager != null && gameManager.InputProvider != null
        ? gameManager.InputProvider : joycon;
    private bool ControllerReady => Input != null && Input.Connected;

    private void Awake()
    {
        if (gameManager == null)
            Debug.LogError("SharkRise: 'gameManager' is not assigned.", this);
    }

    private void Start()
    {
        if (gameManager != null && gameManager.InputProvider is PlayerInputProvider &&
            GetComponent<DesktopSwimCamera>() == null)
            gameObject.AddComponent<DesktopSwimCamera>();
        startPosition = transform.position;
        startRotation = transform.rotation;
        // Allow diving all the way into the Midnight Zone down to OceanZones.SeabedY (0 m world / 1,800 m depth),
        // even when LanternShark is pre-aligned at the Midnight/Twilight boundary in the scene.
        // STerrainGuard keeps the shark cleanly above the sculpted seafloor everywhere.
        seabedY = Mathf.Min(startPosition.y, OceanZones.SeabedY);
        sharkBodyRadius = Mathf.Clamp(MeshMeasure.Length(gameObject) * 0.22f, 0.35f, 0.7f);
        CurrentSpeed = 0f;
        ResetStamina();

        if (startBetweenZones) MoveStartBetweenZones();
    }

    /// <summary>
    /// Lantern sharks live at the edge of the midnight zone: start (and come home) at the
    /// midnight / twilight boundary. Static cameras aimed at the shark move along with it.
    /// </summary>
    private void MoveStartBetweenZones()
    {
        Vector3 target = startPosition;
        target.y = OceanZones.MidnightTopY;
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
            target.y = Mathf.Max(target.y, terrain.SampleHeight(target) + terrain.transform.position.y + spawnFloorGap);

        Vector3 delta = target - startPosition;
        if (delta.sqrMagnitude < 0.01f) return;

        foreach (Unity.Cinemachine.CinemachineCamera cam in
                 FindObjectsByType<Unity.Cinemachine.CinemachineCamera>(FindObjectsInactive.Include))
        {
            if (cam.transform.IsChildOf(transform) || cam.Target.TrackingTarget != null) continue;
            // Only cameras that are aimed at the shark's old spot (the title camera).
            Vector3 toShark = startPosition - cam.transform.position;
            float along = Vector3.Dot(toShark, cam.transform.forward);
            if (along > 0f && (toShark - cam.transform.forward * along).magnitude < 10f)
                cam.transform.position += delta;
        }

        startPosition = target;
        transform.position = target;
        NotifyTeleported();
    }

    /// <summary>Tells the terrain guard not to sweep across a jump.</summary>
    private void NotifyTeleported()
    {
        STerrainGuard guard = GetComponent<STerrainGuard>();
        if (guard != null) guard.Teleported();
    }

    private void OnEnable()
    {
        OceanEcosystem.Player = transform;
        if (gameManager != null) gameManager.StateChanged += HandleStateChanged;
    }

    private void OnDisable()
    {
        if (OceanEcosystem.Player == transform) OceanEcosystem.Player = null;
        if (gameManager != null) gameManager.StateChanged -= HandleStateChanged;
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        stateChangeFrame = Time.frameCount;

        // A new state always clears any stun / knockback / net drag in progress.
        stunRemaining = 0f;
        knockVelocity = Vector3.zero;
        externalDragMultiplier = 1f;
        externalDragUntil = 0f;

        bool newGame = previous == GameState.Intro || previous == GameState.Title;
        if (newGame)
        {
            // A new game starts in the deep (Day, 18:00): full health, level controls.
            Health = maxHealth;
            hitProtectionUntil = 0f;
            HitsTaken = 0;
            smoothedTurn = 0f;
            pitchAngle = 0f;
            ResetStamina();
        }

        if (next == GameState.Rise)
        {
            // Each night: count its hits from zero. Health carries over (GameManager adds the day's rest).
            HitsTaken = 0;
        }

        // The player's current controller pose now counts as level and straight ahead.
        if ((newGame || next == GameState.Rise) && Input != null) Input.CalibrateTilt();

        IsExposed = false;
        if (next != GameState.Day) dayWall = false;   // Return -> Day keeps the wall that already holds

        if (next == GameState.Title && resetPoseOnTitle)
        {
            transform.SetPositionAndRotation(startPosition, startRotation);
            NotifyTeleported();
            smoothedTurn = 0f;
            pitchAngle = 0f;
            ResetStamina();
        }
    }

    /// <summary>A new game: full breath, no boost, and the starting squeeze must be let go first.</summary>
    private void ResetStamina()
    {
        Stamina = maxStamina;
        IsOutOfBreath = false;
        IsBoosting = false;
        boostLevel = 0f;
        sinceHeld = staminaRegenDelay;
        boostNeedsRelease = true;
    }

    /// <summary>
    /// Hold to boost, using stamina - the shark's breath. Squeeze = breathe out and dash;
    /// let go = breathe in (stamina refills after a short delay). At 0 the shark is out of breath:
    /// no boost until stamina is back to 'outOfBreathRecovery' and the squeeze has been let go.
    /// </summary>
    private void UpdateBoost(bool held, float dt)
    {
        if (!held) boostNeedsRelease = false;
        IsBoosting = held && !boostNeedsRelease && !IsOutOfBreath && Stamina > 0f;

        if (held) sinceHeld = 0f;
        else sinceHeld += dt;

        if (IsBoosting)
        {
            Stamina = Mathf.Max(0f, Stamina - staminaDrainPerSecond * dt);
            if (Stamina <= 0f)
            {
                IsBoosting = false;
                IsOutOfBreath = true;
                boostNeedsRelease = true;
                OutOfBreath?.Invoke();
            }
        }
        else if (!held && sinceHeld >= staminaRegenDelay)
        {
            Stamina = Mathf.Min(maxStamina, Stamina + staminaRegenPerSecond * dt);
        }

        if (IsOutOfBreath && Stamina >= maxStamina * outOfBreathRecovery) IsOutOfBreath = false;

        boostLevel = IsBoosting ? Mathf.MoveTowards(boostLevel, 1f, dt / boostRampUp)
                                : Mathf.MoveTowards(boostLevel, 0f, dt / boostRampDown);
    }

    private void Update()
    {
        if (gameManager == null) return;
        if (Time.frameCount == stateChangeFrame) return;

        // The selected provider owns desktop input too; don't add keyboard input a second time.
        Keyboard keyboard = gameManager.InputProvider == null ? Keyboard.current : null;

        switch (gameManager.CurrentState)
        {
            case GameState.Title:
            case GameState.Intro:
                // Legacy scenes handle physical start here; routed input is owned by GameManager.
                if (gameManager.InputProvider == null && ControllerReady && Input.ActionPressedThisFrame)
                    gameManager.RequestStart();
                CurrentSpeed = 0f;
                UpdateVisual(0f);
                break;

            case GameState.Rise:
            case GameState.Eat:
            case GameState.Return:   // dawn: the player swims back down - nothing is automatic
            case GameState.Day:
                UpdateRise(keyboard);
                break;

            case GameState.Surface:
                UpdateSurface();
                break;
        }
    }

    private void UpdateRise(Keyboard keyboard)
    {
        float dt = Time.deltaTime;

        // --- Boost: hold the squeeze (or Left Shift). It uses stamina, the shark's breath. ---
        bool held = (keyboard != null && (keyboard.leftShiftKey.isPressed || keyboard.spaceKey.isPressed))
                    || (ControllerReady && Input.ActionHeld);

        // --- Stunned after a sting / bite: no control, slowed, knocked away and down. ---
        if (stunRemaining > 0f)
        {
            UpdateBoost(false, dt);   // no boost while stunned, but the shark keeps breathing
            stunRemaining -= dt;
            CurrentSpeed = forwardSpeed * 0.3f;
            pitchAngle = Mathf.MoveTowards(pitchAngle, -20f, 60f * dt);
            smoothedTurn = Mathf.MoveTowards(smoothedTurn, 0f, 3f * dt);

            Vector3 s = transform.position + (HorizontalForward() * CurrentSpeed + knockVelocity) * dt;
            transform.position = ConstrainSwimPosition(s);
            knockVelocity = Vector3.MoveTowards(knockVelocity, Vector3.zero, knockbackSpeed * 1.5f * dt);
            UpdateDaylightExposure(dt);
            UpdateVisual(smoothedTurn);
            return;
        }

        if (Input is PlayerInputProvider desktop && desktop.Mode == PlayerInputProvider.ControlMode.KeyboardAndMouse)
        {
            UpdateDesktopSwimming(desktop, dt);
            return;
        }

        UpdateBoost(held, dt);
        float boostBonus = forwardSpeed * Mathf.Max(0f, boostMultiplier - 1f);
        CurrentSpeed = (forwardSpeed + boostBonus * Mathf.SmoothStep(0f, 1f, boostLevel)) * ActiveExternalDrag;

        // --- Steering (left/right): tilt or A / D, smoothed. ---
        float turnInput = 0f;
        if (keyboard != null)
        {
            if (keyboard.dKey.isPressed) turnInput += 1f;
            if (keyboard.aKey.isPressed) turnInput -= 1f;
        }
        if (ControllerReady)
            turnInput += Input.Steer;
        turnInput = Mathf.Clamp(turnInput, -1f, 1f);

        float kTurn = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, turnSmoothing));
        smoothedTurn = Mathf.Lerp(smoothedTurn, turnInput, kTurn);

        // The root only ever turns around the world's up axis; pitch is tracked
        // separately (and shown on the Visual child) so cameras on the root stay level.
        transform.Rotate(0f, smoothedTurn * turnSpeed * dt, 0f, Space.World);

        // --- Pitch (up/down): tilt or W / S, smoothed. ---
        float pitchInput = 0f;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed) pitchInput += 1f;
            if (keyboard.sKey.isPressed) pitchInput -= 1f;
        }
        if (ControllerReady)
            pitchInput += Input.Pitch;
        pitchInput = Mathf.Clamp(pitchInput, -1f, 1f);

        float targetPitch = pitchInput >= 0f ? pitchInput * maxClimbAngle : pitchInput * maxDiveAngle;
        float kPitch = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, pitchSmoothing));
        pitchAngle = Mathf.Lerp(pitchAngle, targetPitch, kPitch);

        // --- Movement: swim along the nose direction (horizontal heading plus pitch). ---
        float pitchRad = pitchAngle * Mathf.Deg2Rad;
        Vector3 direction = HorizontalForward() * Mathf.Cos(pitchRad) + Vector3.up * Mathf.Sin(pitchRad);

        Vector3 p = transform.position + direction * CurrentSpeed * dt;
        transform.position = ConstrainSwimPosition(p);

        UpdateDaylightExposure(dt);
        UpdateVisual(smoothedTurn);
    }

    private void UpdateDesktopSwimming(PlayerInputProvider desktop, float dt)
    {
        Vector2 look = desktop.MouseLookDelta;
        transform.Rotate(0f, look.x, 0f, Space.World);
        pitchAngle = Mathf.Clamp(pitchAngle + look.y, -desktopLookLimit, desktopLookLimit);
        float rawTurn = dt > 0f ? Mathf.Clamp(look.x / (90f * dt), -1f, 1f) : 0f;
        float kTurn = 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, turnSmoothing));
        smoothedTurn = Mathf.Lerp(smoothedTurn, rawTurn, kTurn);
        // Auto-swim forward along the mouse-aimed direction (matching Arduino); hold Left Mouse to boost.
        UpdateBoost(desktop.DesktopControlActive && desktop.ActionHeld, dt);
        float boostBonus = forwardSpeed * Mathf.Max(0f, boostMultiplier - 1f);
        CurrentSpeed = (forwardSpeed + boostBonus * Mathf.SmoothStep(0f, 1f, boostLevel)) * ActiveExternalDrag;
        Vector3 direction = DesktopDirection(transform.eulerAngles.y, pitchAngle, Vector2.up);
        transform.position = ConstrainSwimPosition(transform.position + direction * CurrentSpeed * dt);
        UpdateDaylightExposure(dt);
        UpdateVisual(smoothedTurn);
    }

    // Pitch affects forward/back movement; strafing stays level. Clamp to avoid faster diagonals.
    internal static Vector3 DesktopDirection(float yaw, float pitch, Vector2 movement)
    {
        movement = Vector2.ClampMagnitude(movement, 1f);
        Vector3 forward = Quaternion.Euler(-pitch, yaw, 0f) * Vector3.forward;
        Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
        return forward * movement.y + right * movement.x;
    }

    private Vector3 ConstrainSwimPosition(Vector3 p)
    {
        // Slide smoothly around solid sea creatures (sea turtles, whale sharks, rays, reef fish, predators).
        p = OceanEcosystem.ResolveSolidCollisions(p, sharkBodyRadius, transform);

        p.y = Mathf.Max(seabedY, p.y); // never below the seabed
        // Up to the top of the twilight zone (200 m): lantern sharks don't enter the bright sunlit zone.
        p.y = Mathf.Min(p.y, gameManager.CeilingY);

        // 05:00 - 19:00 (dawn hour + day, not feeding time): an invisible wall at the top of the deep
        // sea - the twilight zone opens at feeding time. It holds once the shark is in the deep (a
        // late shark still up isn't trapped above it; from sunrise it loses health until it dives).
        GameState now = gameManager.CurrentState;
        if (now == GameState.Return || now == GameState.Day)
        {
            if (invisibleDayWall && IsInDeep) dayWall = true;
            if (dayWall) p.y = Mathf.Min(p.y, HomeY + daylightMargin * 0.5f);
        }
        return p;

    }

    /// <summary>
    /// Daytime is not feeding time: above the deep sea (home depth) the shark is easy to see in the
    /// daylight and keeps losing health. Dive back into the deep to stop it.
    /// </summary>
    private void UpdateDaylightExposure(float dt)
    {
        // From sunrise (Day state) the shark must be in the deep; the dawn hour (Return) is the buffer.
        IsExposed = gameManager.CurrentState == GameState.Day && !IsInDeep;
        if (IsExposed && daylightHurts) Health = Mathf.Max(0f, Health - daylightDamagePerSecond * dt);
    }

    private void UpdateSurface()
    {
        float dt = Time.deltaTime;

        // Level out and coast forward slowly for the arrival moment.
        boostLevel = Mathf.MoveTowards(boostLevel, 0f, dt / boostRampDown);
        IsBoosting = false;
        pitchAngle = Mathf.MoveTowards(pitchAngle, 0f, 30f * dt);
        smoothedTurn = Mathf.MoveTowards(smoothedTurn, 0f, 2f * dt);

        CurrentSpeed = forwardSpeed * 0.5f;
        transform.position += HorizontalForward() * CurrentSpeed * dt;

        UpdateVisual(smoothedTurn);
    }

    private Vector3 HorizontalForward()
    {
        Vector3 f = transform.forward;
        f.y = 0f;
        return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
    }

    private void UpdateVisual(float turn)
    {
        if (visual == null) return;

        // Bank into the turn (right turn = roll right); the nose pitch matches the movement.
        // In Unity a NEGATIVE X rotation lifts the nose.
        float targetBank = -turn * maxBank;
        float k = 1f - Mathf.Exp(-visualSmoothing * Time.deltaTime);
        bank = Mathf.Lerp(bank, targetBank, k);

        visual.localRotation = Quaternion.Euler(-pitchAngle, 0f, bank);
    }
}
