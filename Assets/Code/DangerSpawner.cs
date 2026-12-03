using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A persistent population of dangers distributed across the level, independent of the player's position.
/// Day one has one deep predator and one twilight sight hunter; later days add a few more animals.
/// Predators wander through their own depth band until they detect the shark. Escape ends a chase,
/// followed by a short cooldown and a return to patrol, without despawning the animal.
/// Daylight changes twilight hunters' eyesight and chase speed, not their population or bite damage.
/// Jellyfish drift around world-distributed homes in the deep and lower twilight.
///
/// GameManager adds this automatically and supplies the prefabs (its Predator / Jellyfish slots),
/// so any model works, e.g. fish bought from the Asset Store. Models are scaled relative to the
/// lantern shark, so their own size doesn't matter. Hits are distance checks: no colliders needed.
/// Input-agnostic: works the same with the Arduino and keyboard/mouse.
/// </summary>
public class DangerSpawner : MonoBehaviour
{
    [Header("Predator")]
    [Tooltip("Base deep predators on day 1 (scales up to 12 to match twilight challenge).")]
    [SerializeField, Min(0)] private int baseDeepPredators = 8;
    [Tooltip("Base twilight sight hunters on day 1 (more join as difficulty rises).")]
    [SerializeField, Min(0)] private int baseTwilightHunters = 9;
    [Tooltip("Attack grace after a run starts (Day 1 -> max difficulty) for deep predators.")]
    [SerializeField] private Vector2 deepGraceRange = new Vector2(6f, 2f);
    [Tooltip("Attack grace after a run starts (Day 1 -> max difficulty) for twilight hunters.")]
    [SerializeField] private Vector2 hunterGraceRange = new Vector2(4f, 1.5f);
    [Tooltip("Length of the predator compared with the lantern shark.")]
    [SerializeField] private float sizeVsShark = 2.6f;
    [SerializeField] private float patrolSpeed = 3.1f;
    [Tooltip("Faster than the lantern shark's cruise (4.5) so it pressures the player, slower than 2x boost (9.0).")]
    [SerializeField] private float chaseSpeed = 5.8f;
    [SerializeField] private float leaveSpeed = 4.2f;
    [SerializeField] private float detectRadius = 26f;
    [Tooltip("How long a predator can chase before getting tired (Day 1 -> max difficulty).")]
    [SerializeField] private Vector2 chaseDurationRange = new Vector2(8f, 18f);
    [Tooltip("Seconds between bites while chasing (Day 1 -> max difficulty).")]
    [SerializeField] private Vector2 biteCooldownRange = new Vector2(3.6f, 1.8f);
    [Tooltip("The predator loses the shark (gives up) beyond this distance - escape by dashing away.")]
    [SerializeField] private float loseSightRadius = 40f;
    [Tooltip("Seconds spent resting/peeling away after tiring or losing sight (Day 1 -> max difficulty).")]
    [SerializeField] private Vector2 recoveryTimeRange = new Vector2(9f, 4f);
    [Tooltip("Seconds a predator stays locked onto a target before considering a target switch.")]
    [SerializeField] private float targetLockSeconds = 3.0f;
    [Tooltip("Chance (0-1) after lock-on to switch targets when a closer prey darts across its path.")]
    [SerializeField, Range(0f, 1f)] private float targetSwitchChance = 0.25f;
    [Tooltip("Chance (0-1) after lock-on to give up an unsuccessful chase early (decreases with difficulty).")]
    [SerializeField, Range(0f, 1f)] private float earlyGiveUpChance = 0.16f;
    [SerializeField] private float turnRate = 85f;
    [Tooltip("Degrees to add if the predator model swims sideways/backwards (its nose isn't +Z).")]
    [SerializeField] private float modelYawOffset = 0f;

    [Header("Hunters (sight hunters above the deep sea: alert by day, nearly blind at night)")]
    [Tooltip("Models for hunters. Empty = the hunters in GameManager's Marine Life list (Saltwater Fish pack: " +
             "swordfish, tuna, mako...), or else the main Predator Prefab (the big shark).")]
    [SerializeField] private List<GameObject> hunterPrefabs = new List<GameObject>();
    [Tooltip("How far a hunter sees the lantern shark on a dark night (new moon: darkness protects the lantern shark).")]
    [SerializeField] private float hunterNightSight = 19f;
    [Tooltip("How far a hunter sees on a full-moon night (GameManager.MoonLight).")]
    [SerializeField] private float hunterMoonSight = 34f;
    [Tooltip("How far a hunter sees at night near the surface: the sunlit zone is brighter even at night (moon, stars).")]
    [SerializeField] private float hunterSurfaceNightSight = 32f;
    [Tooltip("How far a hunter sees the lantern shark in full daylight.")]
    [SerializeField] private float hunterDaySight = 55f;
    [Tooltip("Chase speed at night / in full daylight. Strictly slower than lantern shark's 2x boost (9.0 u/s).")]
    [SerializeField] private Vector2 hunterChaseSpeed = new Vector2(5.4f, 7.6f);
    [Tooltip("Length of a hunter compared with the lantern shark (when its prefab isn't sized).")]
    [SerializeField] private float hunterSizeVsShark = 3f;

    [Header("Predator look (seen in the dark, and not mistaken for the player)")]
    [Tooltip("Predators glow this colour: a light around them and a tint / glow on the body.")]
    [SerializeField] private Color predatorGlow = new Color(1f, 0.22f, 0.15f);
    [SerializeField] private float predatorLightIntensity = 3f;
    [Tooltip("Light reach compared with the predator's length.")]
    [SerializeField] private float predatorLightRange = 1.6f;

    [Header("Vision cone & feel sphere (species-accurate stealth AI on sonar)")]
    [Tooltip("Fallback half-angle of a predator's forward sight cone in degrees if not listed in MarineLifeCatalog.")]
    [SerializeField, Range(15f, 75f)] private float sightHalfAngle = OceanEcosystem.PredatorSightHalfAngle;
    [Tooltip("Seconds a chasing predator keeps pushing after losing sight before switching to Search.")]
    [SerializeField, Min(0.2f)] private float chaseMemorySeconds = 1.6f;
    [Tooltip("Seconds a predator checks its surroundings (sweeping left/right) before returning to normal patrol.")]
    [SerializeField, Min(1f)] private float searchDuration = 4.5f;

    [Header("Jellyfish")]
    [Tooltip("Total jellyfish distributed throughout the deep and lower twilight, not around the player.")]
    [SerializeField, Min(0)] private int maxJellies = 90;
    [Tooltip("Length of a jellyfish compared with the lantern shark.")]
    [SerializeField] private float jellySizeVsShark = 1.1f;

    private enum Mode { Patrol, Chase, Search, Leave }

    private class Predator
    {
        public Transform t;
        public SharkAnimationController anim;
        public CreatureAnimator creature;   // imported models (anglerfish...)
        public Light glow;
        public float glowBase;
        public float nextBiteTime;
        public List<Material> tinted = new List<Material>();
        public Mode mode;
        public Vector3 dir;
        public float chaseTime;
        public float lostSightTime;
        public Vector3 lastKnownPos;
        public float searchTime;
        public bool searchReachedPoint;
        public float searchBaseYaw;
        public float searchScanSign;
        public float recoveryUntil;
        public Vector3 patrolTarget;
        public float nextPatrolTargetTime;
        public float biteRadius;
        public float senseRadius;    // species-specific 360-deg non-visual feel sphere (electroreception / lateral line)
        public float sightHalfAngle; // species-specific forward eye FOV half-angle (deg)
        public float sightScale;     // species-specific multiplier on base sight distance
        public bool hunter;          // a sight hunter above the deep sea
        public bool tired;    // broke off chase from exhaustion -> slower recovery swim
        public Edible ambientPrey;
        public float ambientChaseTime;
        public float targetLockUntil;
        public float nextTargetRollTime;
        public float nextAmbientMealTime;
    }

    private class Jelly
    {
        public Transform t;
        public float stingRadius;
        public Vector3 home;
        public float driftSeed;
        public Renderer[] renderers;
        public Animator[] animators;
        public bool visible = true;
    }

    private GameManager gm;
    private SharkRise shark;
    private Transform sharkT;
    private List<GameObject> predatorPrefabs = new List<GameObject>();
    private readonly List<GameObject> hunterPool = new List<GameObject>();
    private GameObject jellyPrefab;
    private Transform parent;
    private float sharkLength = 1f;
    private Rect habitatBounds;

    private readonly List<Predator> predators = new List<Predator>();
    private readonly List<Jelly> jellies = new List<Jelly>();
    private bool active;
    private float nextPopulationCheck, deepAttackAfter, hunterAttackAfter;

    /// <summary>Snapshot of a predator's live pose and stealth vision state for the HUD sonar.</summary>
    public struct PredatorRadarContact
    {
        public Vector3 position;
        public Vector3 forward;
        public float sightRange;
        public float sightHalfAngle;
        public float senseRadius;
        public bool chasing;
        public bool searching;
        public bool recovering;
    }

    /// <summary>True while a predator is chasing the shark (the HUD shows a red warning).</summary>
    public bool PredatorHunting { get; private set; }
    /// <summary>True while a sight hunter (above the deep sea) is chasing the shark.</summary>
    public bool HunterHunting { get; private set; }
    /// <summary>True while a predator has lost sight of the shark and is actively searching nearby.</summary>
    public bool PredatorSearching { get; private set; }

    /// <summary>How far a hunter can see the lantern shark right now (follows the daylight).</summary>
    public float HunterSight
    {
        get
        {
            if (gm == null) return hunterNightSight;
            float night = Mathf.Lerp(hunterNightSight, hunterMoonSight, gm.MoonLight);
            night = Mathf.Lerp(night, hunterSurfaceNightSight, Shallowness);      // brighter near the surface
            return Mathf.Lerp(night, hunterDaySight * (1f + 0.3f * Shallowness), gm.Daylight);
        }
    }

    /// <summary>0 at the top of the feeding zone (or deeper), 1 at the water surface: how bright the shark's water is.</summary>
    public float Shallowness => gm == null || sharkT == null ? 0f
        : Mathf.InverseLerp(gm.MaxHeight, OceanZones.SurfaceY, sharkT.position.y);

    /// <summary>0..1: how close the nearest chasing predator is (1 = about to bite). Drives the racing red screen edges.</summary>
    public float PredatorThreat { get; private set; }
    /// <summary>0..1: how close a searching predator is. Drives the subtle amber stealth screen border.</summary>
    public float SearchThreat { get; private set; }
    /// <summary>Where the most threatening predator is (valid when PredatorThreat > 0).</summary>
    public Vector3 PredatorThreatPosition { get; private set; }
    /// <summary>0..1: how close the nearest obstacle (jellyfish) is.</summary>
    public float ObstacleThreat { get; private set; }

    /// <summary>Adds all persistent predators; the HUD chooses which are within sonar range.</summary>
    public void GetPredatorPositions(List<Vector3> into)
    {
        foreach (Predator p in predators) if (p.t != null) into.Add(p.t.position);
    }

    /// <summary>Adds live pose and forward vision cone info for every active predator.</summary>
    public void GetPredatorContacts(List<PredatorRadarContact> into)
    {
        float sight = HunterSight;
        foreach (Predator p in predators)
        {
            if (p.t == null) continue;
            into.Add(new PredatorRadarContact
            {
                position = p.t.position,
                forward = p.dir.sqrMagnitude > 1e-4f ? p.dir : p.t.forward,
                sightRange = (p.hunter ? sight : detectRadius) * p.sightScale,
                sightHalfAngle = p.sightHalfAngle,
                senseRadius = p.senseRadius,
                chasing = p.mode == Mode.Chase,
                searching = p.mode == Mode.Search,
                recovering = p.mode == Mode.Leave
            });
        }
    }

    /// <summary>Adds the position of every obstacle, e.g. stinging jellyfish (purple on the HUD radar).</summary>
    public void GetObstaclePositions(List<Vector3> into)
    {
        foreach (Jelly j in jellies) if (j.t != null) into.Add(j.t.position);
    }

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        shark = gm.Shark;
        sharkT = shark.transform;
        foreach (GameObject prefab in gm.PredatorPrefabs)
            if (prefab != null) predatorPrefabs.Add(prefab);
        foreach (GameObject prefab in hunterPrefabs)
            if (prefab != null) hunterPool.Add(prefab);
        if (hunterPool.Count == 0)
            foreach (GameObject prefab in gm.MarineLifePrefabs)
                if (prefab != null && MarineLifeCatalog.Is(prefab, MarineLifeCatalog.Role.Hunter)) hunterPool.Add(prefab);
        if (hunterPool.Count == 0 && predatorPrefabs.Count > 0) hunterPool.Add(predatorPrefabs[0]);
        jellyPrefab = gm.JellyfishPrefab;
        sharkLength = Mathf.Max(0.2f, ModelLength(shark.gameObject));
        habitatBounds = OceanHabitat.BoundsFor(shark);
        parent = new GameObject("Ocean Dangers").transform;

        gm.StateChanged += HandleStateChanged;
        HandleStateChanged(GameState.Title, gm.CurrentState);
    }

    private void OnDestroy()
    {
        if (gm != null) gm.StateChanged -= HandleStateChanged;
        ClearAll();
        if (parent != null) Destroy(parent.gameObject);
    }

    private static bool IsSwimming(GameState s) => s == GameState.Rise || s == GameState.Return || s == GameState.Day || s == GameState.Eat;

    private float Difficulty => gm != null ? gm.DifficultyProgress : 0f;
    private float CurrentChaseDuration => Mathf.Lerp(chaseDurationRange.x, chaseDurationRange.y, Difficulty);
    private float CurrentRecoveryTime => Mathf.Lerp(recoveryTimeRange.x, recoveryTimeRange.y, Difficulty);
    private float CurrentBiteCooldown => Mathf.Lerp(biteCooldownRange.x, biteCooldownRange.y, Difficulty);

    private void HandleStateChanged(GameState previous, GameState next)
    {
        bool swimming = IsSwimming(next);
        bool beginningSwim = swimming && !IsSwimming(previous);
        if (beginningSwim)
        {
            deepAttackAfter = Time.time + Mathf.Lerp(deepGraceRange.x, deepGraceRange.y, Difficulty);
            hunterAttackAfter = Time.time + Mathf.Lerp(hunterGraceRange.x, hunterGraceRange.y, Difficulty);
            ResetPredatorsForNewRun();
            nextPopulationCheck = Time.time;
        }
        active = swimming;
        if (!swimming)
        {
            PredatorHunting = HunterHunting = PredatorSearching = false;
            PredatorThreat = SearchThreat = ObstacleThreat = 0f;
            foreach (Predator p in predators)
            {
                p.mode = Mode.Patrol;
                p.tired = false;
                p.ambientPrey = null;
                p.chaseTime = 0f;
            }
        }
    }

    private void ResetPredatorsForNewRun()
    {
        int deepTarget = baseDeepPredators + Mathf.Clamp(gm.DeepPredatorPopulationBonus, 0, 4);
        int hunterTarget = baseTwilightHunters + Mathf.Clamp(gm.HunterPopulationBonus, 0, 6);
        int deepSeen = 0, hunterSeen = 0;
        for (int i = predators.Count - 1; i >= 0; i--)
        {
            Predator p = predators[i];
            if (p.t == null) { DestroyPredator(p); predators.RemoveAt(i); continue; }
            bool keep = p.hunter ? ++hunterSeen <= hunterTarget : ++deepSeen <= deepTarget;
            if (!keep)
            {
                DestroyPredator(p);
                predators.RemoveAt(i);
                continue;
            }
            p.mode = Mode.Patrol;
            p.tired = false;
            p.ambientPrey = null;
            p.chaseTime = 0f;
            p.nextBiteTime = 0f;
            p.nextAmbientMealTime = Time.time + Random.Range(2f, 6f);
            // Make sure no pre-loaded predator starts right on top of the shark at run start.
            if (sharkT != null && (p.t.position - sharkT.position).sqrMagnitude < 225f &&
                SampleHabitat(p.hunter, i, p.hunter ? hunterTarget : deepTarget, out Vector3 safePos))
            {
                p.t.position = safePos;
            }
            PickPatrolTarget(p);
        }
    }

    private void Update()
    {
        if (sharkT == null) return;

        // Pre-load predators and jellyfish gradually on Main Menu / Intro (frozen in place) so game start has zero lag.
        if (OceanEcosystem.WorldFrozen || !active)
        {
            PreloadPopulationStep(maxPredatorsPerFrame: 1, maxJelliesPerFrame: 6);
            return;
        }

        UpdatePredators(true);
        UpdateJellies(true);
        if (Time.time >= nextPopulationCheck)
        {
            PreloadPopulationStep(maxPredatorsPerFrame: 2, maxJelliesPerFrame: 8);
            nextPopulationCheck = Time.time + 2f;
        }
    }

    private void PreloadPopulationStep(int maxPredatorsPerFrame, int maxJelliesPerFrame)
    {
        int deepTarget = baseDeepPredators + Mathf.Clamp(gm.DeepPredatorPopulationBonus, 0, 4);
        int hunterTarget = baseTwilightHunters + Mathf.Clamp(gm.HunterPopulationBonus, 0, 6);
        int spawnedPreds = 0;
        for (int i = CountPredators(false); i < deepTarget && spawnedPreds < maxPredatorsPerFrame; i++)
        {
            if (!SpawnPredator(false, i, deepTarget)) break;
            spawnedPreds++;
        }
        for (int i = CountPredators(true); i < hunterTarget && spawnedPreds < maxPredatorsPerFrame; i++)
        {
            if (!SpawnPredator(true, i, hunterTarget)) break;
            spawnedPreds++;
        }
        if (jellyPrefab != null)
        {
            int spawnedJellies = 0;
            for (int i = jellies.Count; i < maxJellies && spawnedJellies < maxJelliesPerFrame; i++)
            {
                if (!SpawnJelly(i)) break;
                spawnedJellies++;
            }
        }
    }

    private int CountPredators(bool hunters)
    {
        int n = 0;
        foreach (Predator p in predators)
        {
            if (p.hunter == hunters && p.t != null) n++;
        }
        return n;
    }

    // ---------- Predator ----------

    private bool SpawnPredator(bool hunter, int slot, int population)
    {
        List<GameObject> pool = hunter ? hunterPool : predatorPrefabs;
        if (pool.Count == 0 || !SampleHabitat(hunter, slot, population, out Vector3 pos)) return false;
        Spawn(pool[Random.Range(0, pool.Count)], pos, hunter);
        return true;
    }

    private void Spawn(GameObject prefab, Vector3 pos, bool hunter)
    {
        GameObject go = Instantiate(prefab, pos, Quaternion.identity, parent);
        go.name = hunter ? "Hunter" : "Predator";
        StripPhysics(go);
        PredatorSize own = go.GetComponentInChildren<PredatorSize>();
        float size = own != null ? own.lengthVsShark
                   : hunter ? (MarineLifeCatalog.TryGet(prefab, out MarineLifeCatalog.Info info) ? info.size : hunterSizeVsShark)
                   : sizeVsShark;
        if (own == null || !own.sizedInPrefab)
        {
            float length = ModelLength(go);
            if (length > 0.01f) go.transform.localScale *= sharkLength * size / length;
        }

        // The initial patrol route is sampled from the habitat, never aimed at the player.
        Vector3 target = SampleHabitat(hunter, -1, 1, out Vector3 waypoint) ? waypoint : pos;
        Vector3 dir = target - pos;
        if (dir.sqrMagnitude < .001f) dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;

        // Make it read as a threat in the dark: a red light around it, and a red tint / glow on the body.
        float predatorLength = Mathf.Max(0.5f, MeshMeasure.Length(go));
        var lightGo = new GameObject("Predator glow");
        lightGo.transform.SetParent(go.transform, false);
        Light glow = lightGo.AddComponent<Light>();
        glow.type = LightType.Point;
        glow.color = predatorGlow;
        glow.range = predatorLength * predatorLightRange;
        glow.intensity = predatorLightIntensity;
        glow.shadows = LightShadows.None;
        var tinted = new List<Material>();
        foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            foreach (Material m in r.materials)   // per-predator copies (destroyed with it)
            {
                tinted.Add(m);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", m.GetColor("_BaseColor") * new Color(1f, 0.8f, 0.75f));
                if (m.HasProperty("_EmissionColor"))
                {
                    // The red glow follows the animal's own texture (its skin pattern stays visible),
                    // instead of a flat red that would hide it.
                    Texture skin = m.HasProperty("_BaseMap") ? m.GetTexture("_BaseMap")
                                 : m.HasProperty("_MainTex") ? m.GetTexture("_MainTex") : null;
                    bool ownGlow = m.HasProperty("_EmissionMap") && m.GetTexture("_EmissionMap") != null;
                    if (!ownGlow && skin != null && m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", skin);
                    m.EnableKeyword("_EMISSION");
                    m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    m.SetColor("_EmissionColor", predatorGlow * (skin != null || ownGlow ? 0.5f : 0.35f));
                }
            }
        }

        SharkAnimationController sharkAnim = go.GetComponentInChildren<SharkAnimationController>();
        if (sharkAnim != null) sharkAnim.cruiseSpeed = Mathf.Max(0.5f, patrolSpeed);
        CreatureAnimator creatureAnim = go.GetComponentInChildren<CreatureAnimator>();
        if (sharkAnim == null && creatureAnim == null && go.GetComponentInChildren<Animator>() != null)
            creatureAnim = go.AddComponent<CreatureAnimator>();
        OceanEcosystem.RegisterPredator(go.transform);
        OceanEcosystem.RegisterSolidBody(go.transform, predatorLength, wideBody: false);

        MarineLifeCatalog.GetSpeciesSenses(prefab.name, isPredator: true, out float bioSense, out float speciesHalfAngle, out float speciesSightScale);
        float effectiveSense = bioSense > 0f ? Mathf.Max(bioSense, predatorLength * 0.68f) : 0f;

        predators.Add(new Predator
        {
            glow = glow,
            glowBase = predatorLightIntensity,
            tinted = tinted,
            t = go.transform,
            anim = sharkAnim,
            creature = creatureAnim,
            mode = Mode.Patrol,
            dir = dir.normalized,
            patrolTarget = target,
            nextPatrolTargetTime = Time.time + Random.Range(14f, 25f),
            nextAmbientMealTime = Time.time + Random.Range(2f, 6f),
            biteRadius = Mathf.Max(1.6f, sharkLength * Mathf.Min(0.6f + size * 0.35f, 2.2f)),   // big jaws, capped
            senseRadius = effectiveSense,
            sightHalfAngle = speciesHalfAngle > 1f ? speciesHalfAngle : sightHalfAngle,
            sightScale = speciesSightScale > 0.05f ? speciesSightScale : 1f,
            hunter = hunter,
        });
    }

    private void UpdatePredators(bool canHurt)
    {
        float dt = Time.deltaTime;
        PredatorHunting = HunterHunting = PredatorSearching = false;
        PredatorThreat = SearchThreat = 0f;
        bool sharkDeep = shark.IsInDeep;
        float sight = HunterSight;

        for (int i = predators.Count - 1; i >= 0; i--)
        {
            Predator p = predators[i];
            if (p.t == null)
            {
                DestroyPredator(p);
                predators.RemoveAt(i);
                continue;
            }

            Vector3 toShark = sharkT.position - p.t.position;
            float dist = toShark.magnitude;
            // A hunter chases anywhere above the deep midnight refuge (twilight & sunlit); deep predators guard the deep.
            bool sameHabitat = p.hunter
                ? !sharkDeep && sharkT.position.y > OceanZones.MidnightTopY
                : sharkT.position.y <= OceanZones.MidnightTopY + 2f;
            bool hurts = canHurt && sameHabitat && Time.time >= (p.hunter ? hunterAttackAfter : deepAttackAfter);
            float detect = (p.hunter ? sight : detectRadius) * p.sightScale;
            float lose = p.hunter ? Mathf.Max(22f, detect * 1.45f) : Mathf.Max(22f, loseSightRadius * p.sightScale);
            float chaseLimit = CurrentChaseDuration;
            float recoveryTime = CurrentRecoveryTime;
            float attackCooldown = CurrentBiteCooldown;
            float now = Time.time;
            HabitatBand(p.hunter, out float bottom, out float top);

            float sightCos = Mathf.Cos(p.sightHalfAngle * Mathf.Deg2Rad);
            float chaseSightCos = Mathf.Cos(Mathf.Min(80f, p.sightHalfAngle + 14f) * Mathf.Deg2Rad);
            float sense = p.senseRadius;
            bool seesPlayer = hurts && OceanEcosystem.CanSeeTarget(p.t.position, p.dir, sharkT.position, detect, sightCos, sense);

            if (p.mode == Mode.Chase)
            {
                bool keepsVisual = hurts && dist <= Mathf.Max(lose, sense) &&
                    OceanEcosystem.CanSeeTarget(p.t.position, p.dir, sharkT.position, lose, chaseSightCos, sense * 1.15f);
                if (keepsVisual)
                {
                    p.lastKnownPos = sharkT.position;
                    p.lostSightTime = 0f;
                }
                else
                {
                    p.lostSightTime += dt;
                }

                if (p.chaseTime >= chaseLimit)
                {
                    // Chased to exhaustion -> peel away and recover.
                    p.tired = true;
                    p.mode = Mode.Leave;
                    p.ambientPrey = null;
                    p.recoveryUntil = now + recoveryTime;
                }
                else if (!hurts || dist > lose * 1.15f || p.lostSightTime >= chaseMemorySeconds)
                {
                    // Lost sight or player pulled far away -> check surroundings around last known position before calming down.
                    p.mode = Mode.Search;
                    p.ambientPrey = null;
                    p.searchTime = 0f;
                    p.searchReachedPoint = !hurts; // if player fled to deep refuge, scan right from the boundary
                    if (ClampToHabitat(p.lastKnownPos, bottom, top, 1.5f, out Vector3 clampedLast))
                        p.lastKnownPos = clampedLast;
                    p.searchBaseYaw = Mathf.Atan2(p.dir.x, p.dir.z) * Mathf.Rad2Deg;
                    p.searchScanSign = Random.value < 0.5f ? 1f : -1f;
                }
            }
            if (p.mode == Mode.Leave && now >= p.recoveryUntil)
            {
                p.tired = false;
                p.mode = Mode.Patrol;
                PickPatrolTarget(p);
            }
            if ((p.mode == Mode.Patrol || p.mode == Mode.Search) && seesPlayer)
            {
                // During Search, spotting the player again immediately re-aggros.
                // During Patrol, switch onto the player if not locked onto ambient prey or player gets close.
                if (p.mode == Mode.Search || p.ambientPrey == null || now >= p.targetLockUntil || dist < detect * 0.65f)
                {
                    p.tired = false;
                    p.ambientPrey = null;
                    p.mode = Mode.Chase;
                    p.chaseTime = 0f;
                    p.lostSightTime = 0f;
                    p.lastKnownPos = sharkT.position;
                    p.targetLockUntil = now + targetLockSeconds;
                    p.nextTargetRollTime = p.targetLockUntil;
                }
            }

            float speed;
            float urgency = 0f;
            Vector3 before = p.dir;
            switch (p.mode)
            {
                case Mode.Patrol:
                    // Opportunistically chase & eat nearby smaller fish when within viewing range of the player.
                    if (p.ambientPrey != null && (p.ambientPrey.IsEaten || !p.ambientPrey.gameObject.activeInHierarchy || p.ambientChaseTime > 5.5f))
                        p.ambientPrey = null;

                    if (p.ambientPrey == null && now >= p.nextAmbientMealTime && dist < 65f)
                    {
                        Edible candidate = OceanEcosystem.FindNearestPrey(p.t.position, 14f, bottom, top, p.t, p.dir, sightCos, sense);
                        if (candidate != null)
                        {
                            p.ambientPrey = candidate;
                            p.ambientChaseTime = 0f;
                            p.targetLockUntil = now + Mathf.Min(2.4f, targetLockSeconds);
                            p.nextTargetRollTime = p.targetLockUntil;
                        }
                    }

                    if (p.ambientPrey != null)
                    {
                        // After lock window, chance to switch onto an even closer fish crossing its nose.
                        if (now >= p.targetLockUntil && now >= p.nextTargetRollTime)
                        {
                            p.nextTargetRollTime = now + 2f;
                            if (Random.value < targetSwitchChance)
                            {
                                Edible closer = OceanEcosystem.FindNearestPrey(p.t.position, 9f, bottom, top, p.t, p.dir, sightCos, sense);
                                if (closer != null && closer != p.ambientPrey)
                                {
                                    p.ambientPrey = closer;
                                    p.targetLockUntil = now + 2f;
                                }
                            }
                        }

                        Vector3 toPrey = p.ambientPrey.transform.position - p.t.position;
                        float preyDist = toPrey.magnitude;
                        if (preyDist > 20f)
                        {
                            p.ambientPrey = null;
                            speed = patrolSpeed;
                        }
                        else if (preyDist < Mathf.Max(1.4f, p.biteRadius * 0.85f))
                        {
                            Vector3 bitePos = p.ambientPrey.transform.position;
                            if (p.ambientPrey.TryConsume())
                            {
                                if (p.anim != null) p.anim.Feed();
                                if (p.creature != null) p.creature.Bite();
                                OceanEcosystem.SpawnMealBurst(bitePos, 0.8f);
                            }
                            p.ambientPrey = null;
                            p.nextAmbientMealTime = now + Random.Range(6f, 11f);
                            speed = patrolSpeed;
                        }
                        else
                        {
                            p.ambientChaseTime += dt;
                            speed = (p.hunter ? Mathf.Lerp(hunterChaseSpeed.x, hunterChaseSpeed.y, gm.Daylight) : chaseSpeed) * 0.85f;
                            urgency = 0.85f;
                            p.dir = Vector3.RotateTowards(p.dir, toPrey / Mathf.Max(0.001f, preyDist), turnRate * 1.15f * Mathf.Deg2Rad * dt, 0f);
                        }
                    }
                    else
                    {
                        // Daylight makes twilight patrols livelier; a distant player does not steer them.
                        speed = p.hunter ? patrolSpeed * Mathf.Lerp(.75f, 1.35f, gm.Daylight) : patrolSpeed;
                        if ((p.patrolTarget - p.t.position).sqrMagnitude < 16f || now >= p.nextPatrolTargetTime)
                            PickPatrolTarget(p);
                        Vector3 toWaypoint = p.patrolTarget - p.t.position;
                        if (toWaypoint.sqrMagnitude > .001f)
                            p.dir = Vector3.RotateTowards(p.dir, toWaypoint.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    }
                    break;

                case Mode.Chase:
                    // Lock onto the player for a while, then occasionally get distracted by a closer fish or give up early.
                    if (now >= p.targetLockUntil && now >= p.nextTargetRollTime)
                    {
                        p.nextTargetRollTime = now + 2.2f;
                        float switchChance = Mathf.Lerp(targetSwitchChance, targetSwitchChance * 0.6f, Difficulty);
                        if (Random.value < switchChance)
                        {
                            Edible distraction = OceanEcosystem.FindNearestPrey(p.t.position, Mathf.Min(7f, dist * 0.85f), bottom, top, p.t);
                            if (distraction != null)
                            {
                                p.ambientPrey = distraction;
                                p.ambientChaseTime = 0f;
                                p.mode = Mode.Patrol;
                                p.targetLockUntil = now + 2.4f;
                                p.nextTargetRollTime = p.targetLockUntil;
                                speed = chaseSpeed * 0.85f;
                                urgency = 0.85f;
                                break;
                            }
                        }

                        float giveUp = Mathf.Lerp(earlyGiveUpChance, earlyGiveUpChance * 0.35f, Difficulty);
                        if (dist > p.biteRadius * 2.5f && Random.value < giveUp)
                        {
                            p.tired = true;
                            p.mode = Mode.Leave;
                            p.recoveryUntil = now + recoveryTime * 0.8f;
                            speed = leaveSpeed * 0.72f;
                            urgency = 0.15f;
                            break;
                        }
                    }

                    speed = p.hunter ? Mathf.Lerp(hunterChaseSpeed.x, hunterChaseSpeed.y, gm.Daylight) : chaseSpeed;
                    urgency = 1f;
                    Vector3 chaseTarget = p.lostSightTime <= 0.01f ? sharkT.position : p.lastKnownPos;
                    Vector3 toChase = chaseTarget - p.t.position;
                    if (toChase.sqrMagnitude > 0.001f)
                        p.dir = Vector3.RotateTowards(p.dir, toChase.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    p.chaseTime += dt;
                    PredatorHunting = true;
                    if (p.hunter) HunterHunting = true;

                    if (dist < p.biteRadius && now >= p.nextBiteTime)
                    {
                        shark.Hit(p.t.position, "predator");
                        if (p.anim != null) p.anim.Feed();
                        if (p.creature != null) p.creature.Bite();
                        p.nextBiteTime = now + attackCooldown;
                    }

                    break;

                case Mode.Search:
                    // Stealth Search state: investigate the last known position, then sweep left & right checking surroundings before returning to normal patrol.
                    p.searchTime += dt;
                    Vector3 toLast = p.lastKnownPos - p.t.position;
                    if (!p.searchReachedPoint && (toLast.sqrMagnitude <= 16f || p.searchTime >= 2.2f))
                    {
                        p.searchReachedPoint = true;
                        p.searchBaseYaw = Mathf.Atan2(p.dir.x, p.dir.z) * Mathf.Rad2Deg;
                    }

                    if (!p.searchReachedPoint && toLast.sqrMagnitude > 0.01f)
                    {
                        speed = patrolSpeed * 1.3f;
                        urgency = 0.65f;
                        p.dir = Vector3.RotateTowards(p.dir, toLast.normalized, turnRate * 1.15f * Mathf.Deg2Rad * dt, 0f);
                    }
                    else
                    {
                        speed = patrolSpeed * 0.58f;
                        urgency = 0.35f;
                        float scanAngle = Mathf.Sin(p.searchTime * 2.1f) * 72f * p.searchScanSign;
                        Vector3 scanDir = Quaternion.Euler(0f, p.searchBaseYaw + scanAngle, 0f) * Vector3.forward;
                        p.dir = Vector3.RotateTowards(p.dir, scanDir, turnRate * 1.25f * Mathf.Deg2Rad * dt, 0f);
                    }

                    if (p.searchTime >= searchDuration)
                    {
                        p.mode = Mode.Patrol;
                        p.tired = false;
                        PickPatrolTarget(p);
                    }
                    break;

                default: // Recovery swim: winded predators peel away slower while catching their breath.
                    speed = p.tired ? leaveSpeed * 0.72f : leaveSpeed;
                    urgency = p.tired ? 0.15f : 0.45f;
                    Vector3 away = -toShark; away.y = 0f;
                    if (away.sqrMagnitude > 0.01f)
                        p.dir = Vector3.RotateTowards(p.dir, away.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    break;
            }

            Vector3 next = p.t.position + p.dir * speed * dt;
            if (ClampToHabitat(next, bottom, top, 1.5f, out Vector3 valid))
            {
                p.t.position = valid;
                if ((valid - next).sqrMagnitude > .01f && p.mode == Mode.Patrol) PickPatrolTarget(p);
            }
            else
            {
                // A ridge reaches above this depth band: turn away instead of entering the rock or teleporting.
                p.dir = -p.dir;
                if (p.mode == Mode.Patrol) PickPatrolTarget(p);
            }
            if (p.dir.sqrMagnitude > 0.0001f)
                p.t.rotation = Quaternion.LookRotation(p.dir, Vector3.up) * Quaternion.Euler(0f, modelYawOffset, 0f);
            if (p.anim != null) p.anim.SetLocomotion(speed, Vector3.SignedAngle(before, p.dir, Vector3.up) / Mathf.Max(dt, 1e-4f));
            if (p.creature != null) p.creature.SetUrgency(urgency);

            // The red glow throbs while chasing, pulses gently while searching, and dims during recovery.
            // Distance-cull predator point lights beyond 74m (hidden behind underwater fog) for 120 FPS.
            if (p.glow != null)
            {
                bool lightOn = dist <= 74f;
                if (p.glow.enabled != lightOn) p.glow.enabled = lightOn;
                if (lightOn)
                    p.glow.intensity = p.glowBase * (p.mode == Mode.Chase ? 1.7f + 0.7f * Mathf.Sin(Time.time * 10f)
                                                    : p.mode == Mode.Search ? 1.15f + 0.3f * Mathf.Sin(Time.time * 5f)
                                                    : p.mode == Mode.Leave ? 0.5f : 1f);
            }

            // Threat for the HUD screen border:
            //   Chase  -> urgent racing red border (stronger as jaws close in)
            //   Search -> subtle slow-breathing amber stealth border while checking nearby surroundings
            //   Patrol / Leave -> none (clear ocean view)
            if (hurts && p.mode == Mode.Chase)
            {
                float threat = Mathf.Clamp01(1f - dist / (Mathf.Max(detect, 8f) * 1.6f));
                threat = Mathf.Max(0.55f, threat);
                if (threat > PredatorThreat) { PredatorThreat = threat; PredatorThreatPosition = p.t.position; }
            }
            else if (p.mode == Mode.Search && dist <= Mathf.Max(detect, 16f) * 1.45f)
            {
                PredatorSearching = true;
                float sThreat = Mathf.Clamp01(1f - dist / (Mathf.Max(detect, 16f) * 1.45f));
                SearchThreat = Mathf.Max(SearchThreat, Mathf.Max(0.35f, sThreat));
            }
        }
    }

    private void PickPatrolTarget(Predator predator)
    {
        // Bias ~65% of patrol waypoints to a loose ring (34-80 m) around the shark's current region
        // so players regularly encounter & outplay predator stealth cones instead of an empty 400x400m ocean.
        if (sharkT != null && Random.value < 0.65f)
        {
            HabitatBand(predator.hunter, out float bottom, out float top);
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float dist = Random.Range(34f, 80f);
            Vector3 candidate = new Vector3(
                sharkT.position.x + Mathf.Cos(angle) * dist,
                Random.Range(bottom, top),
                sharkT.position.z + Mathf.Sin(angle) * dist);
            if (ClampToHabitat(candidate, bottom, top, 1.5f, out Vector3 valid))
            {
                predator.patrolTarget = valid;
                predator.nextPatrolTargetTime = Time.time + Random.Range(12f, 20f);
                return;
            }
        }
        if (SampleHabitat(predator.hunter, -1, 1, out Vector3 waypoint)) predator.patrolTarget = waypoint;
        predator.nextPatrolTargetTime = Time.time + Random.Range(14f, 25f);
    }

    // ---------- Jellyfish ----------

    private bool SpawnJelly(int slot)
    {
        if (!SampleBand(OceanZones.SeabedY + 2f, JellyCeiling, slot, maxJellies, out Vector3 pos)) return false;

        GameObject go = Instantiate(jellyPrefab, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), parent);
        go.name = "Stinging Jellyfish";
        StripPhysics(go);
        float length = ModelLength(go);
        if (length > 0.01f) go.transform.localScale *= sharkLength * jellySizeVsShark / length;
        // This owner applies the same gentle drift while keeping it inside the ocean and above terrain.
        foreach (JellyDrift drift in go.GetComponentsInChildren<JellyDrift>()) drift.enabled = false;
        Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            if (rends[i] == null) continue;
            rends[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rends[i].receiveShadows = false;
            if (rends[i] is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
        }
        Animator[] anims = go.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < anims.Length; i++)
            if (anims[i] != null) anims[i].cullingMode = AnimatorCullingMode.CullCompletely;

        jellies.Add(new Jelly
        {
            t = go.transform,
            stingRadius = Mathf.Max(1.2f, sharkLength * (0.35f + jellySizeVsShark * 0.6f)),
            home = pos,
            driftSeed = Random.Range(0f, 100f),
            renderers = rends,
            animators = anims,
            visible = true,
        });
        return true;
    }

    private void UpdateJellies(bool canHurt)
    {
        ObstacleThreat = 0f;
        const float cullDistSq = 68f * 68f;
        Vector3 sharkPos = sharkT.position;
        for (int i = jellies.Count - 1; i >= 0; i--)
        {
            Jelly j = jellies[i];
            if (j.t == null) { jellies.RemoveAt(i); continue; }

            // Fog-distance cull far jellies (invisible beyond ~68m) to keep frame times at 120 FPS.
            float homeDistSq = (j.home - sharkPos).sqrMagnitude;
            bool shouldShow = homeDistSq <= cullDistSq;
            if (shouldShow != j.visible)
            {
                j.visible = shouldShow;
                if (j.renderers != null)
                    for (int r = 0; r < j.renderers.Length; r++)
                        if (j.renderers[r] != null) j.renderers[r].enabled = shouldShow;
                if (j.animators != null)
                    for (int a = 0; a < j.animators.Length; a++)
                        if (j.animators[a] != null) j.animators[a].enabled = shouldShow;
            }
            if (!shouldShow) continue;

            float t = Time.time * .03f + j.driftSeed;
            Vector3 drift = j.home + new Vector3(
                (Mathf.PerlinNoise(t, j.driftSeed) - .5f) * 8f,
                Mathf.Sin(Time.time * 2f + j.driftSeed) * .2f,
                (Mathf.PerlinNoise(j.driftSeed, t) - .5f) * 8f);
            j.t.position = ClampToHabitat(drift, OceanZones.SeabedY + 2f, JellyCeiling, 1.5f, out Vector3 valid) ? valid : j.home;
            j.t.Rotate(0f, 6f * Time.deltaTime * Mathf.Sin(t), 0f, Space.World);
            Vector3 toJelly = j.t.position - sharkPos;
            float distSq = toJelly.sqrMagnitude;
            if (canHurt && distSq < j.stingRadius * j.stingRadius)
                shark.Hit(j.t.position, "jellyfish");

            // Threat for the HUD's orange screen edges: rises as the shark nears the sting range.
            if (canHurt && distSq < j.stingRadius * j.stingRadius * 16f)
            {
                float dist = Mathf.Sqrt(distSq);
                ObstacleThreat = Mathf.Max(ObstacleThreat,
                    Mathf.Clamp01(1f - (dist - j.stingRadius) / (j.stingRadius * 2.5f)));
            }
        }
    }

    // ---------- Helpers ----------

    private void ClearAll()
    {
        foreach (Predator p in predators) DestroyPredator(p);
        foreach (Jelly j in jellies) if (j.t != null) Destroy(j.t.gameObject);
        predators.Clear();
        jellies.Clear();
        PredatorHunting = HunterHunting = false;
        PredatorThreat = ObstacleThreat = 0f;
    }

    private static void DestroyPredator(Predator p)
    {
        if (p.t != null)
        {
            OceanEcosystem.UnregisterPredator(p.t);
            OceanEcosystem.UnregisterSolidBody(p.t);
        }
        foreach (Material m in p.tinted) if (m != null) Destroy(m);   // its red-tinted material copies
        if (p.t != null) Destroy(p.t.gameObject);
    }

    private float JellyCeiling => Mathf.Max(OceanZones.MidnightTopY, gm.MaxHeight - GameManager.FeedingZoneDepth - 1f);

    private static void HabitatBand(bool hunter, out float bottom, out float top)
    {
        bottom = hunter ? OceanZones.MidnightTopY + 1.5f : OceanZones.SeabedY + 2f;
        top = hunter ? OceanZones.TwilightTopY - 1.5f : OceanZones.MidnightTopY - 1.5f;
    }

    private bool SampleHabitat(bool hunter, int slot, int population, out Vector3 point)
    {
        HabitatBand(hunter, out float bottom, out float top);
        return SampleBand(bottom, top, slot, population, out point);
    }

    private bool SampleBand(float bottom, float top, int slot, int population, out Vector3 point)
    {
        for (int attempt = 0; attempt < 96; attempt++)
        {
            Vector3 candidate = slot >= 0 && attempt < 12
                ? OceanHabitat.SampleCell(habitatBounds, slot, Mathf.Max(1, population))
                : OceanHabitat.Sample(habitatBounds);
            float floor = Mathf.Max(bottom, OceanHabitat.SeabedAt(candidate) + 2f);
            if (floor >= top) continue;
            candidate.y = Random.Range(floor, top);
            point = candidate;
            return true;
        }
        point = Vector3.zero;
        return false;
    }

    private bool ClampToHabitat(Vector3 point, float bottom, float top, float floorGap, out Vector3 result)
    {
        result = OceanHabitat.ClampToBounds(habitatBounds, point);
        float floor = Mathf.Max(bottom, OceanHabitat.SeabedAt(result) + floorGap);
        if (floor > top) return false;
        result.y = Mathf.Clamp(result.y, floor, top);
        return true;
    }

    /// <summary>Longest side of the model, from its actual mesh vertices (see MeshMeasure).</summary>
    private static float ModelLength(GameObject go) => MeshMeasure.Length(go);

    /// <summary>Dangers are moved by code; their colliders/rigidbodies must not push the shark.</summary>
    private static void StripPhysics(GameObject go)
    {
        foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        foreach (Edible e in go.GetComponentsInChildren<Edible>()) Destroy(e);   // dangers aren't food
        MarineLifeCatalog.RemovePackScripts(go);   // Saltwater Fish pack animals swim with their own demo script
    }
}
