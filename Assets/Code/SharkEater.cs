using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Put this on the shark's ROOT object (the one with the Rigidbody).
/// When the shark's trigger collider (e.g. a "Mouth" child) touches a fish that has
/// an Edible component in the feeding zone (Eat state), the fish is eaten.
///
/// STOMACH: holds up to 'stomachCapacity' prey and DIGESTS SLOWLY, following the game clock: the
/// contents are spread evenly over the hours left until the next feeding time (19:00), so the stomach
/// is exactly empty when the night starts again (anything left is finished then, DigestRemaining).
/// A full stomach can't take more until some is digested.
/// Each digested prey leaves a sinking FECAL PELLET and fires Digested(grams, inDeep):
/// digested in the deep, its carbon is stored there (GameManager counts it); in shallow water
/// it is recycled near the surface. That's how migrating animals move carbon to the deep sea.
///
/// EATING: prey (night migrants, Edible.IsFood) can be eaten at any time - in the feeding zone at the top,
/// or the few in the middle water (a riskier second chance). By day it is a risky snack: the sight hunters
/// can see the shark. Deep-sea residents are scenery, not food.
/// EatenCount / species counts are per 24-hour cycle: GameManager checks "ate enough?" at 18:00 and then
/// calls StartNewCycle().
/// </summary>
public class SharkEater : MonoBehaviour
{
    [SerializeField] private GameManager gameManager;

    [Header("Stomach")]
    [Tooltip("Gameplay capacity in equal prey units, not a biological prey-count limit. Real meal size depends on " +
             "shark size and prey mass. Digestion is spread evenly over the hours left " +
             "until the next feeding time (19:00), so the stomach is exactly empty when the night starts again.")]
    [SerializeField, Min(1)] private int stomachCapacity = 12;

    [Header("Carbon (the learning score)")]
    [Tooltip("Estimated grams of carbon in one prey animal. Rough guide: small deep-sea prey weigh a few " +
             "grams and are ~10% carbon, so ~0.5 g each. Shown in game as an estimate.")]
    [SerializeField, Min(0f)] private float carbonPerPreyGrams = 0.5f;

    [Header("Fecal pellets (digestion)")]
    [SerializeField] private Color pelletColor = new Color(0.32f, 0.22f, 0.12f);
    [Tooltip("Pellet size compared with the shark's length.")]
    [SerializeField] private float pelletSizeVsShark = 0.05f;
    [Tooltip("How fast pellets sink (units/s) - they carry carbon down.")]
    [SerializeField] private float pelletSinkSpeed = 1.2f;
    [SerializeField] private float pelletLifetime = 8f;

    [Header("Bite assist")]
    [Tooltip("Prey within this distance (x the shark's length) in front of the mouth is eaten too - " +
             "a near miss still counts. 0 = only the mouth trigger.")]
    [SerializeField, Min(0f)] private float biteAssistVsShark = 0.5f;

    [Header("Feedback (all optional)")]
    [Tooltip("Particle effect or object spawned where the fish was eaten. Destroyed after 3 seconds.")]
    [SerializeField] private GameObject eatEffectPrefab;
    [SerializeField] private AudioClip eatSound;
    [SerializeField, Range(0f, 1f)] private float eatSoundVolume = 0.8f;

    private readonly Dictionary<string, int> speciesCounts = new Dictionary<string, int>();
    private SharkRise shark;
    private Material pelletMaterial;
    private float sharkLength = 1f;
    private Vector3 prevMouthPos;
    private bool hasPrevMouthPos;

    public int Score { get; private set; }
    /// <summary>Prey eaten tonight (since midnight).</summary>
    public int EatenCount { get; private set; }
    /// <summary>Total real prey eaten across the entire run (for the Game Over Ocean Impact Card).</summary>
    public int TotalPreyEaten { get; private set; }
    /// <summary>Total drifting plastic bags accidentally swallowed across the entire run.</summary>
    public int TotalPlasticSwallowed { get; private set; }
    /// <summary>Risky prey caught while exposed in bright Daylight Twilight (1.5x carbon &amp; bonus heal).</summary>
    public int DaylightCatches { get; private set; }
    /// <summary>True immediately after a risky Daylight Twilight catch (read by LoopHud).</summary>
    public bool LastCatchWasDaylightBonus { get; private set; }

    /// <summary>Extra stomach room as the shark grows (GameManager.Growth).</summary>
    public int ExtraCapacity { get; set; }
    public int StomachCapacity => stomachCapacity + ExtraCapacity;
    /// <summary>Prey currently in the stomach (goes down slowly as it is digested).</summary>
    public float StomachContents { get; private set; }
    /// <summary>Indigestible plastic currently taking up stomach room (yields zero carbon &amp; zero healing).</summary>
    public float PlasticUnits { get; private set; }
    /// <summary>Extra bonus carbon (grams) carried in stomach from risky Daylight Twilight catches.</summary>
    private float bonusCarbonInStomach;
    /// <summary>0 = empty, 1 = full.</summary>
    public float Fullness => Mathf.Clamp01(StomachContents / StomachCapacity);
    public bool IsFull => StomachContents >= StomachCapacity - 0.001f;
    /// <summary>A prey occupies one complete gameplay unit; a tiny digestion gap cannot hold another whole meal.</summary>
    public bool HasRoomForPrey => StomachCapacity - StomachContents >= 1f - 0.0001f;
    public bool IsDigesting => StomachContents > 0.001f;

    /// <summary>Estimated grams of carbon in the stomach right now (plastic carries zero organic carbon).</summary>
    public float CarbonGrams => Mathf.Max(0f, StomachContents - PlasticUnits) * carbonPerPreyGrams + bonusCarbonInStomach;

    /// <summary>How many of each species were eaten tonight (species name -> count).</summary>
    public IReadOnlyDictionary<string, int> SpeciesCounts => speciesCounts;

    /// <summary>Fired after each fish is eaten: (species name, points).</summary>
    public event Action<string, int> FishEaten;
    /// <summary>Fired when one prey has been digested: (grams of carbon, was the shark in the deep?).</summary>
    public event Action<float, bool> Digested;

    private float digestProgress;

    private void Awake()
    {
        shark = GetComponentInParent<SharkRise>();
        if (shark == null) shark = GetComponentInChildren<SharkRise>();
        if (gameManager == null) gameManager = FindAnyObjectByType<GameManager>();
        if (gameManager == null)
            Debug.LogError("SharkEater: 'gameManager' is not assigned.", this);
    }

    private void Start()
    {
        sharkLength = Mathf.Max(0.2f, MeshMeasure.Length(shark != null ? shark.gameObject : gameObject));
        if (eatEffectPrefab != null) OceanEcosystem.EatBurstPrefab = eatEffectPrefab;
    }

    private void OnEnable()
    {
        if (gameManager != null) gameManager.StateChanged += HandleStateChanged;
    }

    private void OnDisable()
    {
        if (gameManager != null) gameManager.StateChanged -= HandleStateChanged;
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        bool newGame = previous == GameState.Title || previous == GameState.Intro;
        if (newGame)
        {
            StomachContents = 0f;   // a brand-new game starts with an empty stomach
            PlasticUnits = 0f;
            bonusCarbonInStomach = 0f;
            digestProgress = 0f;
            TotalPreyEaten = 0;
            TotalPlasticSwallowed = 0;
            DaylightCatches = 0;
            LastCatchWasDaylightBonus = false;
        }

        if (newGame) StartNewCycle();
    }

    /// <summary>A new 24-hour cycle (18:00): meals count from zero again. The stomach carries over (still digesting).</summary>
    public void StartNewCycle()
    {
        Score = 0;
        EatenCount = 0;
        speciesCounts.Clear();
    }

    private bool Swimming =>
        gameManager != null &&
        (gameManager.CurrentState == GameState.Rise || gameManager.CurrentState == GameState.Eat ||
         gameManager.CurrentState == GameState.Return || gameManager.CurrentState == GameState.Day);

    // Prey can be eaten whenever the shark is swimming and has room (TryEat also checks Edible.IsFood).
    private bool CanEatNow => Swimming && HasRoomForPrey && (shark == null || shark.Health > 0f);

    private readonly Collider[] nearby = new Collider[16];

    private void Update()
    {
        if (CanEatNow && biteAssistVsShark > 0f) BiteAssist();
        if (!Swimming || !IsDigesting) return;

        // Hold the night's catch in the stomach while hunting so every prey clearly fills the bar (toward FULL);
        // once heading home / resting by day (Return / Day), digest evenly until next feeding (19:00).
        bool huntingAtNight = gameManager.CurrentState == GameState.Rise || gameManager.CurrentState == GameState.Eat;
        if (huntingAtNight) return;
        float hoursLeft = Mathf.Max(0.05f, gameManager.HoursUntilFeedingStart);
        float perGameHour = StomachContents / hoursLeft;
        float amount = Mathf.Min(StomachContents, perGameHour * gameManager.GameHoursPerSecond * Time.deltaTime);
        float organicBefore = Mathf.Max(0f, StomachContents - PlasticUnits);
        float organicRatio = StomachContents > 0.0001f ? Mathf.Clamp01(organicBefore / StomachContents) : 1f;
        float organicDigested = amount * organicRatio;
        StomachContents -= amount;
        PlasticUnits = Mathf.Max(0f, PlasticUnits - amount * (1f - organicRatio));
        digestProgress += organicDigested;

        while (digestProgress >= 1f)
        {
            digestProgress -= 1f;
            float bonusShare = TakeBonusCarbonShare(1f, organicBefore);
            ReleasePellet(carbonPerPreyGrams + bonusShare);
        }
    }

    /// <summary>Called at feeding time (19:00): yesterday's meal is digested completely - the stomach is empty again.</summary>
    public void DigestRemaining()
    {
        float organicLeft = Mathf.Max(0f, StomachContents - PlasticUnits);
        float totalBonus = bonusCarbonInStomach;
        digestProgress += organicLeft;
        StomachContents = 0f;
        PlasticUnits = 0f;
        bonusCarbonInStomach = 0f;
        while (digestProgress >= 1f)
        {
            digestProgress -= 1f;
            ReleasePellet(carbonPerPreyGrams);
        }
        float leftoverGrams = (digestProgress > 0.01f ? carbonPerPreyGrams * digestProgress : 0f) + totalBonus;
        if (leftoverGrams > 0.01f) ReleasePellet(leftoverGrams);
        digestProgress = 0f;
    }

    private float TakeBonusCarbonShare(float unitsDigested, float organicPool)
    {
        if (bonusCarbonInStomach <= 0.0001f) return 0f;
        float frac = organicPool > 0.01f ? Mathf.Clamp01(unitsDigested / organicPool) : 1f;
        float share = Mathf.Min(bonusCarbonInStomach, bonusCarbonInStomach * frac);
        bonusCarbonInStomach -= share;
        return share;
    }

    /// <summary>
    /// Accidentally swallowing a drifting plastic bag fills 1 stomach unit with indigestible waste:
    /// zero healing, zero food-quota credit, and zero carbon stored!
    /// </summary>
    public bool SwallowPlastic()
    {
        if (!Swimming || (shark != null && shark.Health <= 0f)) return false;
        TotalPlasticSwallowed++;
        float room = Mathf.Max(0f, StomachCapacity - StomachContents);
        float added = Mathf.Min(1f, room);
        if (added > 0.01f)
        {
            StomachContents += added;
            PlasticUnits += added;
        }
        return true;
    }

    private void ReleasePellet(float grams)
    {
        bool inDeep = shark != null && shark.IsInDeep;
        DropPellet();
        Digested?.Invoke(grams, inDeep);
    }

    /// <summary>Eats prey close in front of the mouth (swept from last frame so boosts or low FPS never tunnel past prey).</summary>
    private void BiteAssist()
    {
        Transform t = shark != null ? shark.transform : transform;
        float radius = sharkLength * Mathf.Max(biteAssistVsShark, 0.62f);
        Vector3 mouth = t.position + t.forward * sharkLength * 0.45f;
        Vector3 sweepFrom = hasPrevMouthPos && (mouth - prevMouthPos).sqrMagnitude < 25f * 25f ? prevMouthPos : mouth;
        prevMouthPos = mouth;
        hasPrevMouthPos = true;

        int n = Physics.OverlapCapsuleNonAlloc(sweepFrom, mouth, radius, nearby, ~0, QueryTriggerInteraction.Collide);
        for (int i = 0; i < n; i++)
        {
            Edible e = nearby[i] != null ? nearby[i].GetComponentInParent<Edible>() : null;
            if (e != null && !e.IsEaten && TryEat(e)) return;   // one bite per frame
        }

        // Direct swept-segment proximity fallback for prey with tiny or offset colliders (e.g. Firefly/Glass Squid).
        float directRadius = Mathf.Max(radius, sharkLength * 0.72f);
        float directR2 = directRadius * directRadius;
        float bodyR2 = (sharkLength * 0.58f) * (sharkLength * 0.58f);
        Vector3 seg = mouth - sweepFrom;
        float segLenSq = seg.sqrMagnitude;
        var preyList = OceanEcosystem.Prey;
        for (int i = preyList.Count - 1; i >= 0; i--)
        {
            Edible e = preyList[i];
            if (e == null || e.IsEaten || !e.IsFood || !e.gameObject.activeInHierarchy) continue;
            Vector3 p = e.transform.position;
            float tSeg = segLenSq > 1e-5f ? Mathf.Clamp01(Vector3.Dot(p - sweepFrom, seg) / segLenSq) : 1f;
            Vector3 closestMouth = sweepFrom + seg * tSeg;
            if ((p - closestMouth).sqrMagnitude <= directR2 || (p - t.position).sqrMagnitude <= bodyR2)
            {
                if (TryEat(e)) return;
            }
        }
    }

    private void OnTriggerEnter(Collider other)
    {
        // The collider may be on a child of the fish, so look up the hierarchy.
        Edible edible = other.GetComponentInParent<Edible>();
        if (edible == null || !edible.IsFood) return;
        if (!HasRoomForPrey && Swimming && (shark == null || shark.Health > 0f))
        {
            GameAudioManager.Instance?.PlayStomachFull();
            return;
        }
        if (!CanEatNow) return;
        TryEat(edible);
    }

    private bool TryEat(Edible edible)
    {
        if (!CanEatNow || !edible.IsFood) return false;   // deep-sea residents are scenery

        // Read everything we need first, because eating destroys the fish.
        Vector3 position = edible.transform.position;
        string species = edible.SpeciesName;
        int points = edible.Points;

        if (!edible.TryConsume()) return false;

        Score += points;
        EatenCount++;
        TotalPreyEaten++;
        StomachContents = Mathf.Min(StomachCapacity, StomachContents + 1f);
        speciesCounts[species] = (speciesCounts.TryGetValue(species, out int n) ? n : 0) + 1;

        // High-risk / high-reward: daring to hunt up in bright Daylight Twilight yields 1.5x carbon & +40% heal!
        bool daylightRiskReward = gameManager != null && gameManager.CurrentState == GameState.Day &&
                                  shark != null && shark.IsExposed;
        LastCatchWasDaylightBonus = daylightRiskReward;
        if (daylightRiskReward)
        {
            DaylightCatches++;
            bonusCarbonInStomach += carbonPerPreyGrams * 0.5f;
        }

        // Food heals the wounds from the deep (extra recovery on risky daylight catches).
        if (shark != null) shark.Heal(shark.HealPerPrey * (daylightRiskReward ? 1.4f : 1f));

        if (eatEffectPrefab != null)
            Destroy(Instantiate(eatEffectPrefab, position, Quaternion.identity), 3f);

        if (eatSound != null)
            AudioSource.PlayClipAtPoint(eatSound, position, eatSoundVolume);

        FishEaten?.Invoke(species, points);
        Debug.Log($"[SharkEater] Ate {species}. Stomach {StomachContents:0.0}/{StomachCapacity}, this cycle: {EatenCount}");
        return true;
    }

    /// <summary>A small sinking fecal pellet behind the shark: the carbon heading down.</summary>
    private void DropPellet()
    {
        var pellet = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        pellet.name = "Fecal pellet";
        Destroy(pellet.GetComponent<Collider>());

        if (pelletMaterial == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            pelletMaterial = lit != null ? new Material(lit) : new Material(pellet.GetComponent<Renderer>().sharedMaterial);
            pelletMaterial.color = pelletColor;
            if (pelletMaterial.HasProperty("_BaseColor")) pelletMaterial.SetColor("_BaseColor", pelletColor);
        }
        pellet.GetComponent<Renderer>().sharedMaterial = pelletMaterial;

        Transform t = shark != null ? shark.transform : transform;
        float size = sharkLength * pelletSizeVsShark;
        pellet.transform.localScale = new Vector3(size, size * 1.4f, size);
        pellet.transform.SetPositionAndRotation(t.position - t.forward * sharkLength * 0.55f,
                                                Quaternion.Euler(90f, t.eulerAngles.y, 0f));
        pellet.AddComponent<SinkingPellet>().Init(pelletSinkSpeed, pelletLifetime);
    }
}
