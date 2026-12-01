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
    [Tooltip("Gives edible prey a subtle green bioluminescent glow and aura so players immediately tell food apart from scenery.")]
    [SerializeField] private bool highlightPrey = true;
    [SerializeField] private Color preyHighlightColor = new Color(0.28f, 1f, 0.52f, 1f);
    [SerializeField, Min(0f)] private float preyEmissionStrength = 0.7f;
    [SerializeField, Range(0f, 1f)] private float preyAuraAlpha = 0.22f;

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
    private readonly HashSet<Material> generatedPreyMaterials = new HashSet<Material>();
    private Material preyAuraMaterial;
    private Texture2D preyAuraTexture;
    private Mesh preyAuraMesh;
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
        if (preyAuraMaterial != null) Destroy(preyAuraMaterial);
        if (preyAuraTexture != null) Destroy(preyAuraTexture);
        if (preyAuraMesh != null) Destroy(preyAuraMesh);
    }

    private static bool IsSwimming(GameState s) =>
        s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;

    private void HandleStateChanged(GameState previous, GameState next)
    {
        if (!IsSwimming(next))
        {
            feeding = preyUp = false;
            StopAndClear();
            return;
        }

        bool newGame = !IsSwimming(previous);
        // World populations survive ordinary phase changes and do not follow the player's heading.
        preyUp = true;
        feeding = next == GameState.Eat;
        spawning = cleaning = true;
        if (newGame)
        {
            nextTopPreyTime = Time.time + TopPreyInterval;
            nextMiddlePreyTime = Time.time + MiddlePreyInterval;
            nextResidentTime = Time.time + Mathf.Max(0.1f, deepLifeInterval);
            nextDeepPreyTime = Time.time + Random.Range(8f, 16f);
            deepRecoveryActive = false;
            for (int i = 0; i < preyCellOrders.Length; i++)
            {
                preyCellOrders[i].Clear();
                preyCellCursors[i] = 0;
            }
            seedKindCursor = 0;
            seedAttemptsRemaining = Mathf.Clamp((TopPreyTarget + MiddlePreyTarget + DeepPreyTarget + ResidentTarget) * 2, 0, 8192);
            seeding = seedAttemptsRemaining > 0;
        }
    }

    private float Abundance => gameManager != null ? Mathf.Clamp01(gameManager.PreyAbundance) : 1f;
    public float TopPreyInterval => Mathf.Max(0.1f, spawnInterval) / Mathf.Max(0.01f, Abundance);
    public float MiddlePreyInterval => TopPreyInterval / (middlePreyFraction > 0f ? Mathf.Max(0.01f, Mathf.Clamp01(middlePreyFraction)) : 1f);
    public float DeepPreyMeanInterval => deepRecoveryActive ? Mathf.Max(1f, deepRecoveryInterval) : Mathf.Max(1f, deepPreyInterval);
    public bool IsSeeding => seeding;

    // Both population targets and refill rates respond to the game's scarcity progression.
    private int Abundant(int count) =>
        Mathf.Max(0, Mathf.RoundToInt(Mathf.Max(0, count) * Abundance));

    /// <summary>Prey in the feeding zone (the most food), the same at every hour.</summary>
    public int TopPreyTarget => preyUp ? Abundant(maxAlive) : 0;

    /// <summary>
    /// Some prey in the middle water, at every hour: a riskier second chance on the hunters' patrol band.
    /// </summary>
    public int MiddlePreyTarget =>
        !preyUp ? 0 : Mathf.Max(0, Mathf.RoundToInt(Mathf.Max(0, maxAlive) * Mathf.Clamp01(middlePreyFraction) * Abundance));
    public int DeepPreyTarget => preyUp ? Mathf.Max(0, deepPreyMax) : 0;
    public int ResidentTarget => preyUp && deepLife ? Mathf.Max(0, deepLifeMax) : 0;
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

        // Build the initial world in bounded batches instead of making late layers wait several game days.
        if (seeding)
        {
            SeedWorld();
            return;
        }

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
        for (int attempt = 0; attempt < 64 && seedAttemptsRemaining > 0; attempt++)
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
        int count = 0;
        foreach (GameObject f in alive)
        {
            if (f == null || !f.activeInHierarchy) continue;
            if (KindOf(f) == kind) count++;
        }
        return count;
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
            if (prey) OceanEcosystem.RegisterPrey(edible);
            else OceanEcosystem.UnregisterPrey(edible);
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

    // ---------- Prey green highlight (shared materials + lightweight 3-axis aura) ----------

    private void ApplyPreyHighlight(GameObject fish, bool prey)
    {
        Transform existingGlow = fish.transform.Find(PreyGlowName);
        if (!prey || !highlightPrey)
        {
            if (existingGlow != null) existingGlow.gameObject.SetActive(false);
            return;
        }

        // Apply shared green-emissive material copies so edible prey read clearly in dark water.
        Bounds? bodyBounds = null;
        foreach (Renderer r in fish.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || r.transform.name == PreyGlowName) continue;
            if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
            Material[] shared = r.sharedMaterials;
            bool changed = false;
            for (int i = 0; i < shared.Length; i++)
            {
                Material m = shared[i];
                if (m == null || generatedPreyMaterials.Contains(m)) continue;
                Material highlighted = GetOrCreatePreyMaterial(m);
                if (highlighted != null) { shared[i] = highlighted; changed = true; }
            }
            if (changed) r.sharedMaterials = shared;
            if (!bodyBounds.HasValue) bodyBounds = r.bounds;
            else { Bounds b = bodyBounds.Value; b.Encapsulate(r.bounds); bodyBounds = b; }
        }

        if (preyAuraAlpha <= 0.001f)
        {
            if (existingGlow != null) existingGlow.gameObject.SetActive(false);
            return;
        }

        EnsurePreyAuraAssets();
        GameObject glowObj;
        if (existingGlow == null)
        {
            glowObj = new GameObject(PreyGlowName);
            glowObj.transform.SetParent(fish.transform, false);
            glowObj.AddComponent<MeshFilter>().sharedMesh = preyAuraMesh;
            MeshRenderer mr = glowObj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = preyAuraMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }
        else
        {
            glowObj = existingGlow.gameObject;
            glowObj.SetActive(true);
        }

        float worldSize = bodyBounds.HasValue
            ? Mathf.Clamp(Mathf.Max(bodyBounds.Value.size.x, bodyBounds.Value.size.y, bodyBounds.Value.size.z) * 0.95f, 0.65f, 1.55f)
            : 0.85f;
        Vector3 localCenter = bodyBounds.HasValue ? fish.transform.InverseTransformPoint(bodyBounds.Value.center) : Vector3.zero;
        Vector3 ls = fish.transform.lossyScale;
        glowObj.transform.localPosition = localCenter;
        glowObj.transform.localRotation = Quaternion.identity;
        glowObj.transform.localScale = new Vector3(
            worldSize / Mathf.Max(0.01f, Mathf.Abs(ls.x)),
            worldSize / Mathf.Max(0.01f, Mathf.Abs(ls.y)),
            worldSize / Mathf.Max(0.01f, Mathf.Abs(ls.z)));
    }

    private Material GetOrCreatePreyMaterial(Material source)
    {
        if (preyHighlightMaterials.TryGetValue(source, out Material cached) && cached != null)
            return cached;

        var copy = new Material(source) { name = source.name + " (PreyGlow)" };
        if (copy.HasProperty("_EmissionColor"))
        {
            Color baseEmission = copy.IsKeywordEnabled("_EMISSION") ? copy.GetColor("_EmissionColor") : Color.black;
            Color greenGlow = preyHighlightColor * preyEmissionStrength;
            bool hasMap = copy.HasProperty("_EmissionMap") && copy.GetTexture("_EmissionMap") != null;
            if (!hasMap && copy.HasProperty("_EmissionMap"))
            {
                Texture skin = copy.HasProperty("_BaseMap") ? copy.GetTexture("_BaseMap")
                             : copy.HasProperty("_MainTex") ? copy.GetTexture("_MainTex") : null;
                if (skin != null) copy.SetTexture("_EmissionMap", skin);
            }
            copy.EnableKeyword("_EMISSION");
            copy.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            copy.SetColor("_EmissionColor", hasMap ? Color.Lerp(baseEmission, greenGlow * 1.6f, 0.65f) : baseEmission + greenGlow);
        }
        preyHighlightMaterials[source] = copy;
        generatedPreyMaterials.Add(copy);
        return copy;
    }

    private void EnsurePreyAuraAssets()
    {
        if (preyAuraTexture == null)
        {
            const int size = 64;
            preyAuraTexture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float half = size * 0.5f;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f - half) / half;
                    float dy = (y + 0.5f - half) / half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    // Soft emerald bioluminescent halo, strongest around the body and fading smoothly to zero at edges.
                    float a = Mathf.Pow(Mathf.Clamp01(1f - d), 2.1f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            preyAuraTexture.SetPixels(px);
            preyAuraTexture.Apply();
        }

        if (preyAuraMaterial == null)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            preyAuraMaterial = new Material(shader) { name = "PreyFoodAura" };
            Color tint = new Color(preyHighlightColor.r, preyHighlightColor.g, preyHighlightColor.b, preyAuraAlpha);
            if (preyAuraMaterial.HasProperty("_BaseMap")) preyAuraMaterial.SetTexture("_BaseMap", preyAuraTexture);
            if (preyAuraMaterial.HasProperty("_MainTex")) preyAuraMaterial.SetTexture("_MainTex", preyAuraTexture);
            if (preyAuraMaterial.HasProperty("_BaseColor")) preyAuraMaterial.SetColor("_BaseColor", tint);
            if (preyAuraMaterial.HasProperty("_Color")) preyAuraMaterial.SetColor("_Color", tint);
            if (preyAuraMaterial.HasProperty("_Surface")) preyAuraMaterial.SetFloat("_Surface", 1f);   // Transparent
            if (preyAuraMaterial.HasProperty("_Blend")) preyAuraMaterial.SetFloat("_Blend", 2f);       // Additive
            if (preyAuraMaterial.HasProperty("_SrcBlend")) preyAuraMaterial.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (preyAuraMaterial.HasProperty("_DstBlend")) preyAuraMaterial.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (preyAuraMaterial.HasProperty("_ZWrite")) preyAuraMaterial.SetFloat("_ZWrite", 0f);
            if (preyAuraMaterial.HasProperty("_Cull")) preyAuraMaterial.SetFloat("_Cull", 0f);         // Double-sided
            preyAuraMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            preyAuraMaterial.EnableKeyword("_BLENDMODE_ADD");
            preyAuraMaterial.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }

        if (preyAuraMesh == null)
        {
            // Three perpendicular unit quads give a soft spherical aura from every angle with zero per-frame script cost.
            preyAuraMesh = new Mesh { name = "PreyFoodAuraMesh" };
            const float r = 0.5f;
            preyAuraMesh.vertices = new[]
            {
                // XY plane
                new Vector3(-r, -r, 0f), new Vector3(r, -r, 0f), new Vector3(r, r, 0f), new Vector3(-r, r, 0f),
                // ZY plane
                new Vector3(0f, -r, -r), new Vector3(0f, -r, r), new Vector3(0f, r, r), new Vector3(0f, r, -r),
                // XZ plane
                new Vector3(-r, 0f, -r), new Vector3(r, 0f, -r), new Vector3(r, 0f, r), new Vector3(-r, 0f, r),
            };
            preyAuraMesh.uv = new[]
            {
                Vector2.zero, Vector2.right, Vector2.one, Vector2.up,
                Vector2.zero, Vector2.right, Vector2.one, Vector2.up,
                Vector2.zero, Vector2.right, Vector2.one, Vector2.up,
            };
            preyAuraMesh.triangles = new[]
            {
                0, 1, 2, 0, 2, 3,
                4, 5, 6, 4, 6, 7,
                8, 9, 10, 8, 10, 11,
            };
            preyAuraMesh.RecalculateBounds();
        }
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
