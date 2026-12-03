using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Pool;

[System.Serializable]
public class FishSpecies
{
    public string name = "Species";
    public GameObject prefab;
    [Tooltip("Relative chance of being picked. 2 is twice as common as 1. 0 disables the species.")]
    [Min(0f)] public float spawnWeight = 1f;
    [Tooltip("Each fish gets a random scale multiplier between X and Y.")]
    public Vector2 scaleRange = new Vector2(1f, 1f);

    [Header("Height band (world Y)")]
    [Tooltip("This species spawns between X (min) and Y (max) world height.")]
    public Vector2 heightRange = new Vector2(0f, 1000f);
    [Tooltip("Outside the band, spawn weight tapers to zero over this distance. 0 = hard cutoff.")]
    [Min(0f)] public float fadeMargin = 5f;

    /// <summary>Spawn weight at a given world height (0 if the species can't live there).</summary>
    public float WeightAt(float y)
    {
        if (prefab == null || spawnWeight <= 0f) return 0f;
        float outside = Mathf.Max(heightRange.x - y, y - heightRange.y, 0f);
        if (outside <= 0f) return spawnWeight;
        if (fadeMargin <= 0f) return 0f;
        return spawnWeight * Mathf.Clamp01(1f - outside / fadeMargin);
    }
}

/// <summary>
/// Maintains separate prey populations across the level's feeding, middle and deep layers.
/// Each layer has its own refill timer. Prey remain in the world when the shark swims away;
/// decorative residents also occupy fixed world habitat bands. Title / game over clears all life.
/// </summary>
public class FishSpawner : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private GameManager gameManager;
    [SerializeField] private Transform shark;
    [Tooltip("Optional. Spawned fish are parented here to keep the Hierarchy tidy.")]
    [SerializeField] private Transform fishParent;

    [Header("Species")]
    [SerializeField] private List<FishSpecies> species = new List<FishSpecies>();

    [Header("Global feeding-layer population")]
    [Tooltip("Seconds between feeding-layer refill attempts before scarcity. Each other layer has an independent timer.")]
    [SerializeField] private float spawnInterval = 0.5f;
    [Tooltip("Maximum prey across the entire feeding layer before scarcity; not the number surrounding the shark.")]
    [SerializeField] private int maxAlive = 1200;

    [Header("Prey across the whole level")]
    [Tooltip("Minimum horizontal separation between prey, so the sonar does not become a solid food cloud.")]
    [SerializeField, Min(0f)] private float preySpacing = 8f;
    [Tooltip("Fallback feeding height when no GameManager is assigned.")]
    [SerializeField] private float surfaceHeight = 100f;

    [Header("Prey food highlight")]
    [Tooltip("Gives edible prey a subtle green Fresnel edge/rim highlight so food stands out cleanly without looking like a fuzzy particle.")]
    [SerializeField] private bool highlightPrey = true;
    [SerializeField] private Color preyHighlightColor = new Color(0.28f, 1f, 0.56f, 1f);
    [SerializeField, Range(0f, 1f)] private float preyEdgeAlpha = 0.42f;
    [SerializeField, Range(1f, 6f)] private float preyEdgePower = 2.6f;
    [SerializeField, Range(0f, 0.4f)] private float preyEdgeTint = 0.05f;

    [Header("Creature size tuning")]
    [Tooltip("Multiplies prey scale so krill, prawns, fish and squid are clearly visible as creatures instead of tiny glowing dots.")]
    [SerializeField, Min(0.1f)] private float preyScaleMultiplier = 1.9f;
    [Tooltip("Minimum length for decorative residents compared with the lantern shark (lifts small deep residents like Vampire Squid without oversizing eels).")]
    [SerializeField, Min(0f)] private float minResidentLengthVsShark = 1.0f;

    [Header("Feeding phase (Eat)")]
    [Tooltip("Species that migrate up at night like the lantern shark (krill/shrimp, lanternfish, squid). " +
             "In the feeding zone ONLY these spawn, at any height (their Height Band is ignored there). " +
             "Names must match the species list above. Empty = use available species.")]
    [SerializeField] private List<string> nightMigrants = new List<string> { "Prawn", "Lanternfish", "Squid" };

    [Header("Three prey layers")]
    [Tooltip("A few prey also wait in the middle water (twilight zone, below the feeding zone): a riskier second " +
             "chance - fewer, spread out, and on the hunters' patrol band. Fraction of the feeding zone's prey.")]
    [SerializeField, Range(0f, 1f)] private float middlePreyFraction = 0.25f;
    [Tooltip("Prey species of the middle water (empty = the night migrants). Hatchetfish and bristlemouths " +
             "stay deeper than most migrants.")]
    [SerializeField] private List<string> middleWaterSpecies = new List<string> { "Hatchetfish", "Bristlemouth", "Prawn" };
    [Tooltip("Prey species distributed through the deep layer (empty = the night migrants). Not decorative residents.")]
    [SerializeField] private List<string> deepSeaSpecies = new List<string> { "Glass Squid", "Prawn" };
    [Tooltip("Maximum prey in the whole deep layer. These are spread across the level, not spawned beside the player.")]
    [SerializeField, Min(0)] private int deepPreyMax = 100;
    [Tooltip("Average seconds between deep-layer refills, with +/-30% variation.")]
    [SerializeField, Min(1f)] private float deepPreyInterval = 45f;
    [Tooltip("Seconds between world deep-layer refills during a daytime food shortfall. Does not grant food automatically.")]
    [SerializeField, Min(1f)] private float deepRecoveryInterval = 10f;

    [Header("Decorative residents across the whole level")]
    [Tooltip("Non-migrating species (vampire squid, eels...) occupy their height bands throughout the level. They are scenery, not food.")]
    [SerializeField] private bool deepLife = true;
    [SerializeField] private float deepLifeInterval = 0.6f;
    [SerializeField] private int deepLifeMax = 240;
    [Tooltip("Species never used as deep-sea life (the stinging jellyfish are dangers - harmless look-alikes would confuse).")]
    [SerializeField] private List<string> deepLifeExclude = new List<string> { "Jellyfish" };

    [Header("Spacing & terrain")]
    [Tooltip("Spawn attempts are retried if a fish would appear closer than this to another.")]
    [SerializeField] private float minSpacing = 3f;
    [Tooltip("Minimum distance between a fish and the terrain floor so it never clips.")]
    [SerializeField] private float terrainBufferHeight = 1.5f;

    private readonly List<GameObject> alive = new List<GameObject>();

    /// <summary>The fish currently out (for the HUD radar). Some may have just been eaten (inactive).</summary>
    public IReadOnlyList<GameObject> AliveFish => alive;

    /// <summary>Whether the shark is currently in its feeding phase. Use IsPrey for individual fish.</summary>
    public bool FishAreFood => feeding;
    private bool spawning;     // new fish appear
    private bool cleaning;     // eaten or invalid animals are removed, regardless of player distance
    private bool feeding;      // the shark is in the feeding phase
    private bool preyUp;       // world prey populations are enabled while playing
    private readonly HashSet<GameObject> topPrey = new HashSet<GameObject>();
    private readonly HashSet<GameObject> middlePrey = new HashSet<GameObject>();
    private readonly HashSet<GameObject> deepPrey = new HashSet<GameObject>();
    private float nextTopPreyTime, nextMiddlePreyTime, nextResidentTime, nextDeepPreyTime, nextMaintainTime;
    private bool deepRecoveryActive;
    private bool seeding;
    private int seedAttemptsRemaining, seedKindCursor;
    private readonly List<int>[] preyCellOrders = { new List<int>(), new List<int>(), new List<int>(), new List<int>() };
    private readonly int[] preyCellCursors = new int[4];
    private enum Kind { Resident, Top, Middle, Deep }

    /// <summary>True for any of the three edible prey layers. Decorative residents are not food.</summary>
    public bool IsPrey(GameObject fish) =>
        fish != null && (topPrey.Contains(fish) || middlePrey.Contains(fish) || deepPrey.Contains(fish));

    private readonly Dictionary<EntityId, ObjectPool<GameObject>> poolDictionary =
        new Dictionary<EntityId, ObjectPool<GameObject>>();
    private readonly Dictionary<GameObject, ObjectPool<GameObject>> fishToPoolMap =
        new Dictionary<GameObject, ObjectPool<GameObject>>();
    private readonly Dictionary<GameObject, Vector2> residentBands = new Dictionary<GameObject, Vector2>();
    private readonly Plane[] retirementFrustum = new Plane[6];
    private readonly List<Renderer> retirementRenderers = new List<Renderer>();
    private readonly Dictionary<Material, Material> preyHighlightMaterials = new Dictionary<Material, Material>();
    private readonly Dictionary<Material, Material> consolidatedPreyMaterials = new Dictionary<Material, Material>();
    private readonly HashSet<Material> generatedPreyMaterials = new HashSet<Material>();
    private Material preyEdgeMaterial;
    private float sharkLength = 1f;
    private const string PreyGlowName = "PreyFoodGlow";

    private void Awake()
    {
        if (gameManager == null) Debug.LogError("FishSpawner: 'gameManager' is not assigned.", this);
        if (shark == null) Debug.LogError("FishSpawner: 'shark' is not assigned.", this);
        if (shark != null) sharkLength = Mathf.Max(0.2f, MeshMeasure.Length(shark.gameObject));

        if (fishParent == null)
            fishParent = new GameObject("Spawned Fish").transform;

        InitializePools();
    }

    private void Start()
    {
        if (shark != null) BeginWorldSeed();
    }

    private void OnValidate()
    {
        foreach (FishSpecies s in species)
        {
            if (s.heightRange.x > s.heightRange.y)
                s.heightRange = new Vector2(s.heightRange.y, s.heightRange.x);
        }
    }

    private void InitializePools()
    {
        foreach (FishSpecies s in species)
        {
            if (s.prefab == null)
            {
                Debug.LogWarning($"FishSpawner: species '{s.name}' has no prefab and will be skipped.", this);
                continue;
            }

            GameObject prefabReference = s.prefab;
            EntityId prefabID = prefabReference.GetEntityId();

            if (!poolDictionary.ContainsKey(prefabID))
            {
                var pool = new ObjectPool<GameObject>(
                    createFunc: () => Instantiate(prefabReference, fishParent),
                    actionOnGet: obj => obj.SetActive(true),
                    actionOnRelease: obj => obj.SetActive(false),
                    actionOnDestroy: obj => { if (obj != null) Destroy(obj); },
                    collectionCheck: false,
                    defaultCapacity: Mathf.Clamp(maxAlive, 0, 50),
                    maxSize: 50
                );
                poolDictionary.Add(prefabID, pool);
            }
        }
    }

    private void OnEnable()
    {
        if (gameManager != null) gameManager.StateChanged += HandleStateChanged;
    }

    private void OnDisable()
    {
        if (gameManager != null) gameManager.StateChanged -= HandleStateChanged;
    }

    private void OnDestroy()
    {
        foreach (Material m in generatedPreyMaterials)
            if (m != null) Destroy(m);
        generatedPreyMaterials.Clear();
        preyHighlightMaterials.Clear();
        consolidatedPreyMaterials.Clear();
        if (preyEdgeMaterial != null) Destroy(preyEdgeMaterial);
    }

    private static bool IsSwimming(GameState s) =>
        s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;

    private void BeginWorldSeed()
    {
        preyUp = true;
        spawning = cleaning = true;
        deepRecoveryActive = false;
        nextTopPreyTime = Time.time + TopPreyInterval;
        nextMiddlePreyTime = Time.time + MiddlePreyInterval;
        nextResidentTime = Time.time + Mathf.Max(0.1f, deepLifeInterval);
        nextDeepPreyTime = Time.time + Random.Range(8f, 16f);
        int missing = Mathf.Max(0, TopPreyTarget - Count(Kind.Top))
                    + Mathf.Max(0, MiddlePreyTarget - Count(Kind.Middle))
                    + Mathf.Max(0, DeepPreyTarget - Count(Kind.Deep))
                    + Mathf.Max(0, ResidentTarget - Count(Kind.Resident));
        if (missing > 0)
        {
            for (int i = 0; i < preyCellOrders.Length; i++)
            {
                preyCellOrders[i].Clear();
                preyCellCursors[i] = 0;
            }
            seedKindCursor = 0;
            seedAttemptsRemaining = Mathf.Clamp(missing * 2, 0, 8192);
            seeding = true;
        }
    }

    private void HandleStateChanged(GameState previous, GameState next)
    {
        // Keep pre-loaded creatures alive (frozen via OceanEcosystem.WorldFrozen) on Main Menu / Intro / Game Over
        // so starting a run has zero spawn lag; just top up anything missing in gentle background batches.
        if (!IsSwimming(next))
        {
            feeding = false;
            preyUp = true;
            spawning = cleaning = true;
            if (!seeding && shark != null) BeginWorldSeed();
            return;
        }

        bool newGame = !IsSwimming(previous);
        preyUp = true;
        feeding = next == GameState.Eat;
        spawning = cleaning = true;
        if (newGame) BeginWorldSeed();
    }

    private float Abundance => gameManager != null ? Mathf.Clamp01(gameManager.PreyAbundance) : 1f;
    public float TopPreyInterval => Mathf.Max(0.1f, spawnInterval) / Mathf.Max(0.01f, Abundance);
    public float MiddlePreyInterval => TopPreyInterval / (middlePreyFraction > 0f ? Mathf.Max(0.01f, Mathf.Clamp01(middlePreyFraction)) : 1f);
    public float DeepPreyMeanInterval => deepRecoveryActive ? Mathf.Max(1f, deepRecoveryInterval) : Mathf.Max(1f, deepPreyInterval);
    public bool IsSeeding => seeding;

    // Cap runtime populations for 120 FPS performance while keeping nearby playable water dense and lively.
    private int EffectiveMaxAlive => Mathf.Min(Mathf.Max(0, maxAlive), 420);
    private int EffectiveDeepPreyMax => Mathf.Min(Mathf.Max(0, deepPreyMax), 65);
    private int EffectiveDeepLifeMax => Mathf.Min(Mathf.Max(0, deepLifeMax), 90);

    // Both population targets and refill rates respond to the game's scarcity progression.
    private int Abundant(int count) =>
        Mathf.Max(0, Mathf.RoundToInt(Mathf.Max(0, count) * Abundance));

    /// <summary>Prey in the feeding zone (the most food), the same at every hour.</summary>
    public int TopPreyTarget => preyUp ? Abundant(EffectiveMaxAlive) : 0;

    /// <summary>
    /// Some prey in the middle water, at every hour: a riskier second chance on the hunters' patrol band.
    /// </summary>
    public int MiddlePreyTarget =>
        !preyUp ? 0 : Mathf.Max(0, Mathf.RoundToInt(EffectiveMaxAlive * Mathf.Clamp01(middlePreyFraction) * Abundance));
    public int DeepPreyTarget => preyUp ? EffectiveDeepPreyMax : 0;
    public int ResidentTarget => preyUp && deepLife ? EffectiveDeepLifeMax : 0;
    public int TopPreyCount => Count(Kind.Top);
    public int MiddlePreyCount => Count(Kind.Middle);
    public int DeepPreyCount => Count(Kind.Deep);
    public int ResidentCount => Count(Kind.Resident);

    private void StopAndClear()
    {
        spawning = cleaning = false;
        deepRecoveryActive = false;
        seeding = false;
        ClearAll();
    }

    private void Update()
    {
        if (!cleaning || shark == null) return;

        PruneEatenFish();
        if (Time.time >= nextMaintainTime)
        {
            nextMaintainTime = Time.time + 0.25f;
            MaintainWorldFish();
        }
        if (!spawning) return;

        // Build the initial world in gentle batches (even during Main Menu / Intro) so game start has zero lag.
        if (seeding)
        {
            SeedWorld();
            return;
        }

        if (OceanEcosystem.WorldFrozen) return;

        // Separate clocks prevent decorative fish or another prey layer from stealing refill opportunities.
        float now = Time.time;
        if (preyUp && now >= nextTopPreyTime)
        {
            nextTopPreyTime = now + TopPreyInterval;
            RebalanceLayer(Kind.Top, TopPreyTarget);
        }
        if (preyUp && now >= nextMiddlePreyTime)
        {
            nextMiddlePreyTime = now + MiddlePreyInterval;
            RebalanceLayer(Kind.Middle, MiddlePreyTarget);
        }
        if (preyUp && now >= nextResidentTime)
        {
            nextResidentTime = now + Mathf.Max(0.1f, deepLifeInterval);
            RebalanceLayer(Kind.Resident, ResidentTarget);
        }

        bool recovery = gameManager != null && gameManager.NeedsDeepRecovery;
        if (recovery && !deepRecoveryActive)
            nextDeepPreyTime = Mathf.Min(nextDeepPreyTime, now + 3f);
        else if (!recovery && deepRecoveryActive)
            nextDeepPreyTime = now + NormalDeepInterval();
        deepRecoveryActive = recovery;

        if (preyUp && now >= nextDeepPreyTime)
        {
            // Recovery changes world supply; it never places a guaranteed meal beside the shark.
            int count = Count(Kind.Deep);
            if (count > DeepPreyTarget)
            {
                RetireOneUnseen(Kind.Deep);
                nextDeepPreyTime = now + (recovery ? Mathf.Max(1f, deepRecoveryInterval) : NormalDeepInterval());
            }
            else if (count < DeepPreyTarget)
            {
                bool spawned = Spawn(Kind.Deep);
                nextDeepPreyTime = now + (spawned ? (recovery ? Mathf.Max(1f, deepRecoveryInterval) : NormalDeepInterval()) : 1f);
            }
        }
    }

    private void RebalanceLayer(Kind kind, int target)
    {
        int count = Count(kind);
        if (count < target) Spawn(kind);
        else if (count > target) RetireOneUnseen(kind);
    }

    /// <summary>Scarcity gently reduces the actual world population, at most one animal per layer tick.</summary>
    private bool RetireOneUnseen(Kind kind)
    {
        if (alive.Count == 0) return false;
        Camera view = Camera.main;
        bool protectVisible = view != null && view.isActiveAndEnabled;
        if (protectVisible) GeometryUtility.CalculateFrustumPlanes(view, retirementFrustum);
        int start = Random.Range(0, alive.Count);
        for (int offset = 0; offset < alive.Count; offset++)
        {
            int index = (start + offset) % alive.Count;
            GameObject fish = alive[index];
            if (fish == null || !fish.activeInHierarchy || KindOf(fish) != kind) continue;
            if (protectVisible && IsInGameView(fish)) continue;
            DespawnFish(fish);
            alive.RemoveAt(index);
            return true;
        }
        return false; // A visible animal can retire on a later tick after it has left the game camera.
    }

    private bool IsInGameView(GameObject fish)
    {
        retirementRenderers.Clear();
        fish.GetComponentsInChildren<Renderer>(false, retirementRenderers);
        foreach (Renderer renderer in retirementRenderers)
            if (renderer != null && renderer.enabled && GeometryUtility.TestPlanesAABB(retirementFrustum, renderer.bounds))
                return true;
        return false;
    }

    private float NormalDeepInterval() => Mathf.Max(1f, deepPreyInterval) * Random.Range(0.7f, 1.3f);

    private int Target(Kind kind) => kind == Kind.Top ? TopPreyTarget : kind == Kind.Middle ? MiddlePreyTarget
                                 : kind == Kind.Deep ? DeepPreyTarget : ResidentTarget;

    private void SeedWorld()
    {
        // Keep per-frame instantiation gentle so Main Menu, Intro, and gameplay start stay smooth.
        int budget = OceanEcosystem.WorldFrozen ? 14 : 24;
        for (int attempt = 0; attempt < budget && seedAttemptsRemaining > 0; attempt++)
        {
            bool wanted = false;
            for (int group = 0; group < 4; group++)
            {
                Kind kind = (Kind)(seedKindCursor++ % 4);
                if (Count(kind) >= Target(kind)) continue;
                seedAttemptsRemaining--;
                Spawn(kind); // Failed terrain/species attempts still consume the finite initial budget.
                wanted = true;
                break;
            }
            if (!wanted) { seedAttemptsRemaining = 0; break; }
        }
        if (seedAttemptsRemaining > 0) return;
        seeding = false;
        nextTopPreyTime = Time.time + TopPreyInterval;
        nextMiddlePreyTime = Time.time + MiddlePreyInterval;
        nextResidentTime = Time.time + Mathf.Max(0.1f, deepLifeInterval);
        nextDeepPreyTime = Time.time + Random.Range(8f, 16f);
    }

    // ---------- Spawning ----------

    private Kind KindOf(GameObject fish) => topPrey.Contains(fish) ? Kind.Top : middlePrey.Contains(fish) ? Kind.Middle
                                          : deepPrey.Contains(fish) ? Kind.Deep : Kind.Resident;

    private int Count(Kind kind)
    {
        switch (kind)
        {
            case Kind.Top: return topPrey.Count;
            case Kind.Middle: return middlePrey.Count;
            case Kind.Deep: return deepPrey.Count;
            default: return residentBands.Count;
        }
    }

    private bool Spawn(Kind kind)
    {
        bool prey = kind != Kind.Resident;
        // Position first, then pick a species that lives at that height.
        for (int attempt = 0; attempt < 24; attempt++)
        {
            Vector3 pos;
            if (!TryWorldSpawnPosition(kind, out pos)) continue;
            if (IsTooClose(pos, prey)) continue;

            FishSpecies chosen = PickSpecies(pos.y, kind);
            if (chosen == null) continue; // nothing lives at this height, try a new spot

            if (!poolDictionary.TryGetValue(chosen.prefab.GetEntityId(), out ObjectPool<GameObject> pool))
                continue;

            GameObject fish = GetFromPool(pool);
            if (fish == null) continue;

            Quaternion rot = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            fish.transform.SetPositionAndRotation(pos, rot);

            LayerRange(kind, out float low, out float high);
            if (!prey)
            {
                low = Mathf.Max(low, chosen.heightRange.x - Mathf.Max(0f, chosen.fadeMargin));
                high = Mathf.Min(high, chosen.heightRange.y + Mathf.Max(0f, chosen.fadeMargin));
            }
            SimpleFishSwim swim = fish.GetComponent<SimpleFishSwim>();
            if (swim != null)
            {
                swim.SetSpeed(MarineLifeCatalog.DeepSpeciesSpeed(chosen.name) * Random.Range(0.85f, 1.15f));
                swim.SetEcosystemRole(prey ? SimpleFishSwim.EcosystemRole.Prey : SimpleFishSwim.EcosystemRole.AmbientHunter);
                swim.SetActivityCycle(MarineLifeCatalog.DeepSpeciesCycle(chosen.name, prey));
                MarineLifeCatalog.GetSpeciesSenses(chosen.name, isPredator: false, out float senseR, out float sightHalf, out float sightScale);
                swim.SetSenses(senseR, sightHalf, sightScale);
                swim.SetHabitatBand(low, high, WorldBounds);
            }

            // Reset to the prefab's base scale, then apply the random multiplier and visibility sizing.
            float scale = Random.Range(chosen.scaleRange.x, chosen.scaleRange.y);
            if (prey) scale *= Mathf.Max(0.1f, preyScaleMultiplier);
            fish.transform.localScale = chosen.prefab.transform.localScale * scale;
            if (!prey && minResidentLengthVsShark > 0f && sharkLength > 0.1f)
            {
                float len = MeshMeasure.Length(fish);
                float minLen = sharkLength * minResidentLengthVsShark;
                if (len > 0.01f && len < minLen) fish.transform.localScale *= minLen / len;
            }

            Edible edible = fish.GetComponent<Edible>();
            if (edible == null) edible = fish.AddComponent<Edible>();
            edible.SpeciesName = chosen.name;
            edible.IsFood = prey;   // deep residents are scenery
            if (prey)
            {
                foreach (Collider col in fish.GetComponentsInChildren<Collider>(true))
                    col.isTrigger = true;
                OceanEcosystem.UnregisterSolidBody(fish.transform);
                OceanEcosystem.RegisterPrey(edible);
            }
            else
            {
                OceanEcosystem.UnregisterPrey(edible);
                OceanEcosystem.RegisterSolidBody(fish.transform, MeshMeasure.Length(fish), wideBody: false);
            }
            foreach (Animator anim in fish.GetComponentsInChildren<Animator>(true))
                anim.cullingMode = AnimatorCullingMode.CullCompletely;
            ApplyPreyHighlight(fish, prey);

            fishToPoolMap[fish] = pool;
            if (!prey)
                residentBands[fish] = new Vector2(chosen.heightRange.x - Mathf.Max(0f, chosen.fadeMargin),
                                                  chosen.heightRange.y + Mathf.Max(0f, chosen.fadeMargin));
            alive.Add(fish);
            if (kind == Kind.Top) topPrey.Add(fish);
            else if (kind == Kind.Middle) middlePrey.Add(fish);
            else if (kind == Kind.Deep) deepPrey.Add(fish);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Spawns a single real edible deep-sea prey near a Midnight Zone oasis landmark (Cold-Seep Chimney
    /// or Sunken Shipwreck) using the standard pools, green Fresnel highlight, and sonar tracking.
    /// </summary>
    public GameObject SpawnDeepOasisPrey(Vector3 worldPos)
    {
        FishSpecies chosen = PickSpecies(worldPos.y, Kind.Deep);
        if (chosen == null || chosen.prefab == null) return null;
        if (!poolDictionary.TryGetValue(chosen.prefab.GetEntityId(), out ObjectPool<GameObject> pool)) return null;

        GameObject fish = GetFromPool(pool);
        if (fish == null) return null;

        fish.transform.SetPositionAndRotation(worldPos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
        float scale = Random.Range(chosen.scaleRange.x, chosen.scaleRange.y) * Mathf.Max(0.1f, preyScaleMultiplier);
        fish.transform.localScale = chosen.prefab.transform.localScale * scale;

        Edible edible = fish.GetComponent<Edible>();
        if (edible == null) edible = fish.AddComponent<Edible>();
        edible.SpeciesName = chosen.name;
        edible.IsFood = true;
        foreach (Collider col in fish.GetComponentsInChildren<Collider>(true))
            col.isTrigger = true;
        OceanEcosystem.UnregisterSolidBody(fish.transform);
        OceanEcosystem.RegisterPrey(edible);
        foreach (Animator anim in fish.GetComponentsInChildren<Animator>(true))
            anim.cullingMode = AnimatorCullingMode.CullCompletely;
        ApplyPreyHighlight(fish, true);

        fishToPoolMap[fish] = pool;
        alive.Add(fish);
        deepPrey.Add(fish);
        return fish;
    }

    /// <summary>Gets a live fish from the pool, skipping any that were destroyed externally.</summary>
    private GameObject GetFromPool(ObjectPool<GameObject> pool)
    {
        for (int i = 0; i < 3; i++)
        {
            GameObject fish = pool.Get();
            if (fish != null) return fish;
        }
        return null;
    }

    private FishSpecies PickSpecies(float y, Kind kind)
    {
        float total = 0f;
        foreach (FishSpecies s in species)
            total += Weight(s, y, kind);

        if (total <= 0f) return null;

        float roll = Random.Range(0f, total);
        foreach (FishSpecies s in species)
        {
            float w = Weight(s, y, kind);
            if (w <= 0f) continue;
            roll -= w;
            if (roll <= 0f) return s;
        }
        return null;
    }

    /// <summary>
    /// Prey are the night migrants, whatever their usual height band (they rise at night - that's why the
    /// lantern shark follows them up). Deep residents are everything else (minus the excluded ones).
    /// </summary>
    private float Weight(FishSpecies s, float y, Kind kind)
    {
        if (s.prefab == null) return 0f;
        if (kind == Kind.Resident)
            return nightMigrants.Contains(s.name) || deepSeaSpecies.Contains(s.name) || deepLifeExclude.Contains(s.name)
                ? 0f : s.WeightAt(y);

        // Each level has its own prey list; an empty list (or one with no models yet) means the night migrants.
        List<string> list = kind == Kind.Middle ? middleWaterSpecies : kind == Kind.Deep ? deepSeaSpecies : nightMigrants;
        if (!HasAny(list)) list = nightMigrants;
        if (!HasAny(list)) return Mathf.Max(0f, s.spawnWeight);   // no migrants set up: anything is prey
        return list.Contains(s.name) ? Mathf.Max(0f, s.spawnWeight) : 0f;
    }

    private bool HasAny(List<string> names)
    {
        if (names == null || names.Count == 0) return false;
        foreach (FishSpecies s in species)
            if (s.prefab != null && s.spawnWeight > 0f && names.Contains(s.name)) return true;
        return false;
    }

    private Rect WorldBounds => OceanHabitat.BoundsFor(gameManager != null ? gameManager.Shark : null);

    private void LayerRange(Kind kind, out float low, out float high)
    {
        float feedingBottom = (gameManager != null ? gameManager.MaxHeight : surfaceHeight) - GameManager.FeedingZoneDepth;
        float ceiling = gameManager != null ? gameManager.CeilingY : surfaceHeight;
        low = kind == Kind.Top ? feedingBottom : kind == Kind.Middle ? OceanZones.MidnightTopY + 0.5f : OceanZones.SeabedY;
        high = kind == Kind.Top ? ceiling - 0.5f : kind == Kind.Deep ? OceanZones.MidnightTopY - 0.5f : feedingBottom - 0.5f;
    }

    /// <summary>Shuffled habitat cells give every part of the level opportunities without chasing the player.</summary>
    private bool TryWorldSpawnPosition(Kind kind, out Vector3 pos)
    {
        int index = (int)kind;
        int population = Mathf.Max(1, Target(kind));
        List<int> order = preyCellOrders[index];
        if (order.Count != population || preyCellCursors[index] >= order.Count)
        {
            order.Clear();
            for (int i = 0; i < population; i++) order.Add(i);
            for (int i = order.Count - 1; i > 0; i--)
            {
                int other = Random.Range(0, i + 1);
                int swap = order[i]; order[i] = order[other]; order[other] = swap;
            }
            preyCellCursors[index] = 0;
        }
        pos = OceanHabitat.SampleCell(WorldBounds, order[preyCellCursors[index]++], population);
        LayerRange(kind, out float low, out float high);
        low = Mathf.Max(low, OceanHabitat.SeabedAt(pos) + Mathf.Max(0f, terrainBufferHeight));
        if (high - low < 0.5f) return false; // A cliff cannot push food above its intended layer.
        pos.y = Random.Range(low, high);
        return true;
    }

    private bool IsTooClose(Vector3 pos, bool prey)
    {
        float sqr = Mathf.Max(0f, minSpacing) * Mathf.Max(0f, minSpacing);
        float preySqr = Mathf.Max(0f, preySpacing) * Mathf.Max(0f, preySpacing);
        foreach (GameObject f in alive)
        {
            if (f == null || !f.activeInHierarchy) continue;
            Vector3 separation = f.transform.position - pos;
            if (separation.sqrMagnitude < sqr) return true;
            if (prey && IsPrey(f))
            {
                separation.y = 0f;
                if (separation.sqrMagnitude < preySqr) return true;
            }
        }
        return false;
    }

    // ---------- Cleanup ----------

    /// <summary>Drops destroyed fish and recycles fish that were deactivated (eaten).</summary>
    private void PruneEatenFish()
    {
        for (int i = alive.Count - 1; i >= 0; i--)
        {
            GameObject f = alive[i];
            if (f == null)
            {
                ForgetDestroyedFish(f);
                alive.RemoveAt(i);
                continue;
            }
            if (!f.activeInHierarchy) { DespawnFish(f); alive.RemoveAt(i); }
        }
    }

    private void ForgetDestroyedFish(GameObject fish)
    {
        topPrey.Remove(fish);
        middlePrey.Remove(fish);
        deepPrey.Remove(fish);
        if (ReferenceEquals(fish, null)) return;
        fishToPoolMap.Remove(fish);
        residentBands.Remove(fish);
    }

    private void MaintainWorldFish()
    {
        Rect bounds = WorldBounds;
        for (int i = alive.Count - 1; i >= 0; i--)
        {
            GameObject f = alive[i];
            if (f == null) { alive.RemoveAt(i); continue; }

            Vector3 pos = f.transform.position;
            Kind kind = KindOf(f);
            LayerRange(kind, out float low, out float high);
            if (kind == Kind.Resident && residentBands.TryGetValue(f, out Vector2 band))
            {
                low = Mathf.Max(low, band.x);
                high = Mathf.Min(high, band.y);
            }
            low = Mathf.Max(low, OceanHabitat.SeabedAt(pos) + Mathf.Max(0f, terrainBufferHeight));
            if (!bounds.Contains(new Vector2(pos.x, pos.z)) || high - low < 0.5f)
            {
                DespawnFish(f);
                alive.RemoveAt(i);
            }
            else
            {
                // Swimming scripts may drift upwards; keep the animal in its assigned world habitat.
                float y = Mathf.Clamp(pos.y, low, high);
                if (!Mathf.Approximately(y, pos.y))
                {
                    pos.y = y;
                    f.transform.position = pos;
                }
            }
        }
    }

    private void ClearAll()
    {
        for (int i = alive.Count - 1; i >= 0; i--)
            if (alive[i] != null) DespawnFish(alive[i]);
        alive.Clear();
        topPrey.Clear();
        middlePrey.Clear();
        deepPrey.Clear();
        residentBands.Clear();

        // Forget map entries for fish that were destroyed externally.
        var dead = new List<GameObject>();
        foreach (var kv in fishToPoolMap)
            if (kv.Key == null) dead.Add(kv.Key);
        foreach (var k in dead) fishToPoolMap.Remove(k);
    }

    private void DespawnFish(GameObject fish)
    {
        topPrey.Remove(fish);
        middlePrey.Remove(fish);
        deepPrey.Remove(fish);
        residentBands.Remove(fish);
        if (fishToPoolMap.TryGetValue(fish, out ObjectPool<GameObject> sourcePool))
        {
            // Pooled objects are registered again on spawn. Removing this now also covers a full pool destroying it.
            fishToPoolMap.Remove(fish);
            sourcePool.Release(fish);
        }
        else
            Destroy(fish);
    }

    // ---------- Prey green edge highlight (subtle Fresnel silhouette rim, no fuzzy particle blob) ----------

    private void ApplyPreyHighlight(GameObject fish, bool prey)
    {
        // Hide any legacy crossed-quad blob if present on pooled objects.
        Transform existingGlow = fish.transform.Find(PreyGlowName);
        if (existingGlow != null) existingGlow.gameObject.SetActive(false);

        if (!prey || !highlightPrey)
        {
            StripPreyEdgeMaterial(fish);
            return;
        }

        Material rimMat = GetOrCreatePreyEdgeMaterial();
        Renderer[] renderers = fish.GetComponentsInChildren<Renderer>(true);
        // High-submesh prefabs like Krill (56 separate materials!) skip the extra transparent rim pass
        // and share a single instanced green-emissive material to avoid massive draw-call spikes.
        bool heavyMultiMatPrefab = renderers.Length > 4;
        if (!heavyMultiMatPrefab)
        {
            for (int ri = 0; ri < renderers.Length; ri++)
            {
                if (renderers[ri] != null && renderers[ri].sharedMaterials.Length > 4)
                {
                    heavyMultiMatPrefab = true;
                    break;
                }
            }
        }

        Material consolidatedMat = null;
        if (heavyMultiMatPrefab)
        {
            for (int ri = 0; ri < renderers.Length && consolidatedMat == null; ri++)
            {
                Renderer r = renderers[ri];
                if (r == null || r.transform.name == PreyGlowName) continue;
                Material[] mats = r.sharedMaterials;
                for (int mi = 0; mi < mats.Length; mi++)
                {
                    if (mats[mi] != null && mats[mi] != rimMat)
                    {
                        consolidatedMat = GetOrCreatePreyMaterial(mats[mi], boostEmission: 2.2f);
                        break;
                    }
                }
            }
        }

        foreach (Renderer r in renderers)
        {
            if (r == null || r.transform.name == PreyGlowName) continue;
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;

            Material[] shared = r.sharedMaterials;
            if (heavyMultiMatPrefab && consolidatedMat != null)
            {
                bool alreadySame = true;
                for (int i = 0; i < shared.Length; i++)
                    if (shared[i] != consolidatedMat) { alreadySame = false; break; }
                if (!alreadySame)
                {
                    var unified = new Material[shared.Length];
                    for (int i = 0; i < unified.Length; i++) unified[i] = consolidatedMat;
                    r.sharedMaterials = unified;
                }
                continue;
            }

            bool hasRim = false;
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                Material m = shared[i];
                if (m == null) continue;
                if (m == rimMat) { hasRim = true; continue; }
                if (preyEdgeTint > 0.001f && !generatedPreyMaterials.Contains(m))
                {
                    Material tinted = GetOrCreatePreyMaterial(m);
                    if (tinted != null) { shared[i] = tinted; changed = true; }
                }
            }

            if (rimMat != null && !hasRim)
            {
                var expanded = new Material[shared.Length + 1];
                for (int i = 0; i < shared.Length; i++) expanded[i] = shared[i];
                expanded[shared.Length] = rimMat;
                r.sharedMaterials = expanded;
            }
            else if (changed)
            {
                r.sharedMaterials = shared;
            }
        }
    }

    private void StripPreyEdgeMaterial(GameObject fish)
    {
        if (preyEdgeMaterial == null) return;
        foreach (Renderer r in fish.GetComponentsInChildren<Renderer>(true))
        {
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            Material[] shared = r.sharedMaterials;
            int keep = 0;
            for (int i = 0; i < shared.Length; i++) if (shared[i] != preyEdgeMaterial) keep++;
            if (keep == shared.Length) continue;
            var trimmed = new Material[keep];
            int idx = 0;
            for (int i = 0; i < shared.Length; i++) if (shared[i] != preyEdgeMaterial) trimmed[idx++] = shared[i];
            r.sharedMaterials = trimmed;
        }
    }

    private Material GetOrCreatePreyEdgeMaterial()
    {
        if (preyEdgeMaterial != null) return preyEdgeMaterial;
        Material asset = Resources.Load<Material>("PreyEdgeHighlight");
        if (asset != null)
        {
            preyEdgeMaterial = new Material(asset) { name = "PreyEdgeHighlight (Runtime)" };
        }
        else
        {
            Shader shader = Shader.Find("SwitchShark/Prey Edge Highlight");
            if (shader == null) return null;
            preyEdgeMaterial = new Material(shader) { name = "PreyEdgeHighlight (Runtime)" };
        }
        Color rimColor = new Color(preyHighlightColor.r, preyHighlightColor.g, preyHighlightColor.b, preyEdgeAlpha);
        if (preyEdgeMaterial.HasProperty("_RimColor")) preyEdgeMaterial.SetColor("_RimColor", rimColor);
        if (preyEdgeMaterial.HasProperty("_RimPower")) preyEdgeMaterial.SetFloat("_RimPower", preyEdgePower);
        if (preyEdgeMaterial.HasProperty("_RimThreshold")) preyEdgeMaterial.SetFloat("_RimThreshold", 0.22f);
        return preyEdgeMaterial;
    }

    private Material GetOrCreatePreyMaterial(Material source, float boostEmission = 1f)
    {
        var cache = boostEmission > 1.01f ? consolidatedPreyMaterials : preyHighlightMaterials;
        if (cache.TryGetValue(source, out Material cached) && cached != null)
            return cached;

        var copy = new Material(source) { name = source.name + (boostEmission > 1.01f ? " (PreyUnified)" : " (PreyTint)"), enableInstancing = true };
        if (copy.HasProperty("_EmissionColor"))
        {
            Color baseEmission = copy.IsKeywordEnabled("_EMISSION") ? copy.GetColor("_EmissionColor") : Color.black;
            Color greenGlow = preyHighlightColor * (preyEdgeTint * boostEmission);
            copy.EnableKeyword("_EMISSION");
            copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            copy.SetColor("_EmissionColor", baseEmission + greenGlow);
        }
        cache[source] = copy;
        generatedPreyMaterials.Add(copy);
        return copy;
    }

    // Draws the three persistent world habitats, not a box attached to the player's direction.
    private void OnDrawGizmosSelected()
    {
        Rect bounds = WorldBounds;
        Matrix4x4 previous = Gizmos.matrix;
        Gizmos.matrix = Matrix4x4.identity;
        for (int layer = (int)Kind.Top; layer <= (int)Kind.Deep; layer++)
        {
            LayerRange((Kind)layer, out float low, out float high);
            Gizmos.color = layer == (int)Kind.Top ? new Color(0.2f, 0.9f, 0.7f, 0.8f)
                         : layer == (int)Kind.Middle ? new Color(0.2f, 0.7f, 1f, 0.8f)
                         : new Color(0.15f, 0.4f, 0.8f, 0.8f);
            Gizmos.DrawWireCube(new Vector3(bounds.center.x, (low + high) * 0.5f, bounds.center.y),
                               new Vector3(bounds.width, Mathf.Max(0f, high - low), bounds.height));
        }
        Gizmos.matrix = previous;
    }
}
