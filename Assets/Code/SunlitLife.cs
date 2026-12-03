using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The busy sunlit & reef ocean above the lantern shark's dark home (Saltwater Fish pack, MarineLifeCatalog):
///   Tier 0 (Gentle giants)    : whale sharks, basking sharks, manta rays, sea turtles cruise peacefully.
///   Tier 2 (Small reef fish)  : tangs, butterflyfish, angelfish, bream... graze & flee from nearby carnivores.
///   Tier 3 (Mid carnivores)   : groupers, snappers, wrasse, tarpon, bass, nurse sharks... hunt smaller fish
///                               with lock-on chases, occasional target switches or early give-ups, and flee
///                               from larger apex predators.
/// Populations replenish naturally over time so the living food web never empties the ocean.
/// </summary>
public class SunlitLife : MonoBehaviour
{
    [Tooltip("Whole-level population, not a crowd following the player.")]
    [SerializeField, Min(0)] private int maxOpenWater = 160;
    [SerializeField, Min(0)] private int maxReef = 160;
    [Tooltip("Seconds between replacement attempts for each population after the initial world fill.")]
    [SerializeField, Min(0.1f)] private float spawnInterval = 0.6f;
    [Tooltip("Minimum separation between scenery animals when they first appear.")]
    [SerializeField, Min(0f)] private float spawnSpacing = 8f;
    [Tooltip("Reef fish appear over seabed/ridges at least this high (world Y): upper slopes and shallows.")]
    [SerializeField] private float reefMinSeabedY = 45f;

    private class Animal
    {
        public Transform t;
        public CreatureAnimator anim;
        public Renderer[] renderers;
        public Animator[] animators;
        public int lodTier = -1;
        public float nextLodCheck;
        public float pendingDt;
        public bool reef, avoiding, alive = true;
        public int trophic; // 0 = gentle giant, 2 = small reef prey, 3 = mid carnivore
        public MarineLifeCatalog.ActivityCycle cycle;
        public float speed, speedMult = 1f, yaw, targetYaw, turnTimer, size, senseRadius, sightHalfAngle, sightScale;
        public float nextSenseTime, fleeUntil, cautiousUntil, cautiousStartTime, cautiousBaseYaw, cautiousScanSign;
        public float targetLockUntil, nextRollTime, nextHuntAllowed, chaseTime;
        public float fleeYaw;
        public Animal huntTarget;
    }

    private const float SunlitAnimDistSq = 55f * 55f;
    private const float SunlitCullDistSq = 108f * 108f;

    private GameManager gm;
    private Transform parent;
    private Rect worldBounds;
    private float sharkLength = 1f;
    private readonly List<GameObject> openWater = new List<GameObject>();
    private readonly List<GameObject> reef = new List<GameObject>();
    private readonly List<Animal> animals = new List<Animal>();
    private float nextOpenSpawn, nextReefSpawn;
    private int openCell, reefCell, openSeedAttempts, reefSeedAttempts;
    private bool wasSwimming, seedReefNext;

    public int OpenWaterCount { get; private set; }
    public int ReefCount { get; private set; }
    // Cap sunlit scenery counts for 120 FPS while keeping the sunlit canopy lush overhead.
    public int OpenWaterTarget => Mathf.Min(Mathf.Max(0, maxOpenWater), 80);
    public int ReefTarget => Mathf.Min(Mathf.Max(0, maxReef), 80);

    private static float SunlitTopOfTwilight => OceanZones.TwilightTopY;   // above the lantern shark's ceiling

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        foreach (GameObject prefab in gm.MarineLifePrefabs)
        {
            if (MarineLifeCatalog.Is(prefab, MarineLifeCatalog.Role.OpenWater)) openWater.Add(prefab);
            else if (MarineLifeCatalog.Is(prefab, MarineLifeCatalog.Role.Reef)) reef.Add(prefab);
        }
        if (openWater.Count == 0 && reef.Count == 0) { enabled = false; return; }

        worldBounds = OceanHabitat.BoundsFor(gm.Shark);
        sharkLength = Mathf.Max(0.2f, MeshMeasure.Length(gm.Shark.gameObject));
        parent = new GameObject("Sunlit Life").transform;
        BeginSeed();
    }

    private void BeginSeed()
    {
        openSeedAttempts = Mathf.Max(0, OpenWaterTarget - OpenWaterCount) * 2;
        reefSeedAttempts = Mathf.Max(0, ReefTarget - ReefCount) * 2;
        openCell = Random.Range(0, Mathf.Max(1, OpenWaterTarget));
        reefCell = Random.Range(0, Mathf.Max(1, ReefTarget));
        nextOpenSpawn = nextReefSpawn = Time.time;
    }

    private void OnDestroy() => ClearAll();

    private void Update()
    {
        GameState s = gm.CurrentState;
        bool swimming = s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;
        if (swimming && !wasSwimming)
            BeginSeed();
        wasSwimming = swimming;

        float dt = Time.deltaTime;
        float now = Time.time;
        bool frozen = OceanEcosystem.WorldFrozen;
        Transform playerT = OceanEcosystem.Player;
        Vector3 playerPos = playerT != null ? playerT.position : Vector3.zero;
        bool hasPlayer = playerT != null;
        OpenWaterCount = ReefCount = 0;
        for (int i = animals.Count - 1; i >= 0; i--)
        {
            Animal a = animals[i];
            if (!a.alive || a.t == null)
            {
                if (a.t != null)
                {
                    if (a.trophic == 3) OceanEcosystem.UnregisterAmbientHunter(a.t);
                    OceanEcosystem.UnregisterSolidBody(a.t);
                    Destroy(a.t.gameObject);
                }
                animals.RemoveAt(i);
                continue;
            }

            // 3-tier distance LOD & fog culling for sunlit canopy life
            if (hasPlayer && now >= a.nextLodCheck)
            {
                a.nextLodCheck = now + 0.30f;
                float d2 = (a.t.position - playerPos).sqrMagnitude;
                float multSq = AdaptiveGraphicsProfile.LodDistanceMultiplier * AdaptiveGraphicsProfile.LodDistanceMultiplier;
                int tier = d2 <= SunlitAnimDistSq * multSq ? 0 : d2 <= SunlitCullDistSq * multSq ? 1 : 2;
                if (tier != a.lodTier)
                {
                    a.lodTier = tier;
                    bool renderOn = tier < 2;
                    bool animOn = tier == 0;
                    if (a.renderers != null)
                        for (int r = 0; r < a.renderers.Length; r++)
                            if (a.renderers[r] != null) a.renderers[r].enabled = renderOn;
                    if (a.animators != null)
                        for (int an = 0; an < a.animators.Length; an++)
                            if (a.animators[an] != null) a.animators[an].enabled = animOn;
                }
            }

            if (!frozen)
            {
                a.pendingDt += dt;
                bool tickNow = a.lodTier <= 0 || (a.lodTier == 1 && a.pendingDt >= 0.09f) || (a.lodTier == 2 && a.pendingDt >= 0.38f);
                if (tickNow)
                {
                    float stepDt = a.pendingDt;
                    a.pendingDt = 0f;
                    if (!Swim(a, stepDt, now))
                    {
                        if (a.trophic == 3) OceanEcosystem.UnregisterAmbientHunter(a.t);
                        OceanEcosystem.UnregisterSolidBody(a.t);
                        Destroy(a.t.gameObject);
                        animals.RemoveAt(i);
                        continue;
                    }
                }
            }
            if (a.reef) ReefCount++; else OpenWaterCount++;
        }

        if (OpenWaterCount >= OpenWaterTarget || openWater.Count == 0) openSeedAttempts = 0;
        if (ReefCount >= ReefTarget || reef.Count == 0) reefSeedAttempts = 0;
        int seedBatch = frozen ? 6 : 12;
        for (int attempt = 0; attempt < seedBatch && (openSeedAttempts > 0 || reefSeedAttempts > 0); attempt++)
        {
            bool isReef = reefSeedAttempts > 0 && (seedReefNext || openSeedAttempts == 0);
            seedReefNext = !isReef;
            if (isReef)
            {
                reefSeedAttempts--;
                if (ReefCount < ReefTarget && TrySpawn(true)) ReefCount++;
                if (ReefCount >= ReefTarget) reefSeedAttempts = 0;
            }
            else
            {
                openSeedAttempts--;
                if (OpenWaterCount < OpenWaterTarget && TrySpawn(false)) OpenWaterCount++;
                if (OpenWaterCount >= OpenWaterTarget) openSeedAttempts = 0;
            }
        }

        if (frozen) return;

        if (openSeedAttempts == 0 && now >= nextOpenSpawn)
        {
            nextOpenSpawn = now + Mathf.Max(0.1f, spawnInterval);
            if (OpenWaterCount < OpenWaterTarget && openWater.Count > 0 && TrySpawn(false)) OpenWaterCount++;
        }
        if (reefSeedAttempts == 0 && now >= nextReefSpawn)
        {
            nextReefSpawn = now + Mathf.Max(0.1f, spawnInterval);
            if (ReefCount < ReefTarget && reef.Count > 0 && TrySpawn(true)) ReefCount++;
        }
    }

    private bool TrySpawn(bool isReef)
    {
        List<GameObject> pool = isReef ? reef : openWater;
        GameObject prefab = pool[Random.Range(0, pool.Count)];
        MarineLifeCatalog.TryGet(prefab, out MarineLifeCatalog.Info info);

        for (int attempt = 0; attempt < 12; attempt++)
        {
            int cell = isReef ? reefCell++ : openCell++;
            int cells = Mathf.Max(1, isReef ? ReefTarget : OpenWaterTarget);
            Vector3 pos = OceanHabitat.SampleCell(worldBounds, cell, cells);
            if (!HabitatBand(pos, isReef, Mathf.Max(0.3f, info.size), out float low, out float high)) continue;
            pos.y = Random.Range(low, high);
            if (!HasSpace(pos)) continue;
            Spawn(prefab, info, pos, isReef);
            return true;
        }
        return false;
    }

    private void Spawn(GameObject prefab, MarineLifeCatalog.Info info, Vector3 pos, bool isReef)
    {
        float yaw = Random.Range(0f, 360f);
        GameObject go = Instantiate(prefab, pos, Quaternion.Euler(0f, yaw, 0f), parent);
        go.name = prefab.name;
        MarineLifeCatalog.RemovePackScripts(go);
        foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        foreach (Edible e in go.GetComponentsInChildren<Edible>()) e.IsFood = false;
        Animator[] anims = go.GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < anims.Length; i++)
            if (anims[i] != null) anims[i].cullingMode = AnimatorCullingMode.CullCompletely;
        Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < rends.Length; i++)
        {
            Renderer r = rends[i];
            if (r == null) continue;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
        }
        CreatureAnimator creatureAnim = go.GetComponentInChildren<CreatureAnimator>();
        if (creatureAnim == null && anims.Length > 0)
            creatureAnim = go.AddComponent<CreatureAnimator>();

        float length = MeshMeasure.Length(go);
        float size = Mathf.Max(0.3f, info.size);
        if (length > 0.01f) go.transform.localScale *= sharkLength * size / length;
        float finalLen = sharkLength * size;
        string lowerName = prefab.name.ToLowerInvariant();
        bool wide = lowerName.Contains("turtle") || lowerName.Contains("leatherback") || lowerName.Contains("loggerhead")
                 || lowerName.Contains("ridley") || lowerName.Contains("ray");
        OceanEcosystem.RegisterSolidBody(go.transform, finalLen, wideBody: wide);
        if (info.trophic == 3) OceanEcosystem.RegisterAmbientHunter(go.transform);

        animals.Add(new Animal
        {
            t = go.transform, anim = creatureAnim, renderers = rends, animators = anims,
            nextLodCheck = Time.time + Random.Range(0f, 0.30f),
            reef = isReef, size = size, trophic = info.trophic, cycle = info.cycle,
            speed = info.speed * Random.Range(0.85f, 1.15f),
            senseRadius = info.senseRadius,
            sightHalfAngle = info.sightHalfAngle > 1f ? info.sightHalfAngle : OceanEcosystem.FishSightHalfAngle,
            sightScale = info.sightScale > 0.05f ? info.sightScale : 1f,
            yaw = yaw, targetYaw = yaw, turnTimer = Random.Range(2f, 6f),
            nextSenseTime = Time.time + Random.Range(0.1f, 0.5f),
            nextHuntAllowed = Time.time + Random.Range(4f, 10f),
        });
    }

    private bool Swim(Animal a, float dt, float now)
    {
        Vector3 p = OceanHabitat.ClampToBounds(worldBounds, a.t.position);
        if (!HabitatBand(p, a.reef, a.size, out float currentLow, out float currentHigh)) return false;

        if (now >= a.nextSenseTime)
        {
            SenseSunlitFoodWeb(a, p, now);
            a.nextSenseTime = now + (now < a.fleeUntil || now < a.cautiousUntil || a.huntTarget != null ? 0.12f : 0.2f);
        }

        float alert = OceanEcosystem.AlertnessFor(a.cycle);
        float turnRate = 22f * Mathf.Clamp(alert, 0.55f, 1.15f);
        float desiredMult = Mathf.Lerp(0.55f, 1.05f, alert);
        float targetY = p.y;

        if (now < a.fleeUntil)
        {
            // Alert escape: small fish dart briskly; gentle giants (turtles/rays) steer calmly aside.
            a.targetYaw = a.fleeYaw;
            turnRate = a.trophic == 0 ? 55f : 220f;
            desiredMult = a.trophic == 0 ? 1.25f : 1.85f;
        }
        else if (a.trophic != 0 && now < a.cautiousUntil)
        {
            // After escaping, slow down and look around left & right before resuming normal swimming.
            if (a.cautiousStartTime < 0f)
            {
                a.cautiousStartTime = now;
                a.cautiousBaseYaw = a.yaw;
                a.cautiousScanSign = Random.value < 0.5f ? -1f : 1f;
            }
            a.targetYaw = a.cautiousBaseYaw + Mathf.Sin((now - a.cautiousStartTime) * 2.2f) * 65f * a.cautiousScanSign;
            turnRate = 150f;
            desiredMult = 0.45f;
        }
        else if (a.trophic == 3 && a.huntTarget != null)
        {
            if (!a.huntTarget.alive || a.huntTarget.t == null || a.chaseTime > 5.5f)
            {
                a.huntTarget = null;
            }
            else
            {
                Vector3 toPrey = a.huntTarget.t.position - p;
                float dist = toPrey.magnitude;
                if (dist > 14f)
                {
                    a.huntTarget = null;
                }
                else if (dist < Mathf.Max(1.2f, sharkLength * a.size * 0.45f))
                {
                    Vector3 bitePos = a.huntTarget.t.position;
                    a.huntTarget.alive = false;
                    a.huntTarget = null;
                    if (a.anim != null) a.anim.Bite();
                    OceanEcosystem.SpawnMealBurst(bitePos, 0.65f);
                    a.nextHuntAllowed = now + Random.Range(10f, 18f);
                }
                else
                {
                    a.chaseTime += dt;
                    a.targetYaw = Mathf.Atan2(toPrey.x, toPrey.z) * Mathf.Rad2Deg;
                    targetY = Mathf.MoveTowards(p.y, a.huntTarget.t.position.y, a.speed * 0.8f * dt);
                    turnRate = 135f;
                    desiredMult = 1.5f;

                    // After lock-on window: occasional switch to a closer prey, or give up early.
                    if (now >= a.targetLockUntil && now >= a.nextRollTime)
                    {
                        a.nextRollTime = now + 2f;
                        if (Random.value < 0.25f)
                        {
                            Animal closer = FindNearbyReefPrey(a, p, 8f);
                            if (closer != null && closer != a.huntTarget)
                            {
                                a.huntTarget = closer;
                                a.targetLockUntil = now + 2f;
                            }
                        }
                        else if (dist > 4f && Random.value < 0.20f)
                        {
                            a.huntTarget = null;
                            a.nextHuntAllowed = now + Random.Range(5f, 9f);
                        }
                    }
                }
            }
        }
        else
        {
            a.turnTimer -= dt;
            if (a.turnTimer <= 0f)
            {
                a.turnTimer = Random.Range(3f, 8f);
                a.targetYaw = a.yaw + Random.Range(-70f, 70f);
            }
        }

        if (a.avoiding) turnRate = Mathf.Max(turnRate, 150f);
        a.speedMult = Mathf.MoveTowards(a.speedMult, desiredMult, dt * 6f);
        float urgency = now < a.fleeUntil ? 1f : a.huntTarget != null ? 0.85f : 0f;
        if (a.anim != null) a.anim.SetUrgency(urgency);
        float prevYaw = a.yaw;
        a.yaw = Mathf.MoveTowardsAngle(a.yaw, a.targetYaw, turnRate * dt);
        float yawRate = dt > 0.0001f ? Mathf.DeltaAngle(prevYaw, a.yaw) / dt : 0f;
        float bankRoll = Mathf.Clamp(-yawRate * 0.14f, -20f, 20f);

        Vector3 forward = Quaternion.Euler(0f, a.yaw, 0f) * Vector3.forward;
        Vector3 next = p + forward * (a.speed * a.speedMult) * dt;
        bool inside = next.x >= worldBounds.xMin && next.x <= worldBounds.xMax &&
                      next.z >= worldBounds.yMin && next.z <= worldBounds.yMax;
        bool valid = HabitatBand(next, a.reef, a.size, out float low, out float high);
        if (!inside || !valid || low > p.y + 2f)
        {
            if (!a.avoiding) a.targetYaw = a.yaw + 180f + Random.Range(-25f, 25f);
            a.avoiding = true;
            a.huntTarget = null;
            a.turnTimer = 2f;
            next = p;
            low = currentLow;
            high = currentHigh;
        }
        else a.avoiding = false;
        next.y = Mathf.Clamp(targetY, low, high);
        a.t.SetPositionAndRotation(next, Quaternion.Euler(0f, a.yaw, bankRoll));
        return true;
    }

    private void SenseSunlitFoodWeb(Animal a, Vector3 p, float now)
    {
        if (!OceanEcosystem.IsNearPlayer(p, 65f)) return;

        // Circadian day/night alertness + species-accurate eye cone + species-accurate 360-deg feel radius
        // (e.g., sea turtles = 0 m reptile sight-only; whale shark/rays = 7.5-8.5 m electroreception; reef fish = 2.8-6 m lateral line).
        float alert = OceanEcosystem.AlertnessFor(a.cycle);
        float visionMult = alert * a.sightScale;
        Vector3 fwd = a.t.forward;
        float sightCos = Mathf.Cos(a.sightHalfAngle * Mathf.Deg2Rad);
        float sense = a.senseRadius;
        if (a.trophic == 0)
        {
            // Museum awe moment: gentle ocean swell when swimming close past a massive whale shark, basking shark, or manta ray.
            if (a.size >= 4.5f && OceanEcosystem.IsNearPlayer(p, 16f))
                GameAudioManager.Instance?.PlayGiantPass();

            if (OceanEcosystem.TryFindNearestThreat(p, a.t, fearPlayer: true, fearAmbientHunters: false,
                                                    playerRange: 7.5f * visionMult, predatorRange: 14f * visionMult, hunterRange: 0f,
                                                    out Vector3 nearPos, out _, fwd, sightCos, sense))
            {
                Vector3 away = p - nearPos;
                away.y = 0f;
                if (away.sqrMagnitude > 0.001f)
                {
                    a.fleeYaw = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg + Random.Range(-15f, 15f);
                    a.fleeUntil = now + 0.9f;
                }
            }
            return;
        }

        bool fearAmbient = a.trophic == 2;
        if (OceanEcosystem.TryFindNearestThreat(p, a.t, fearPlayer: a.trophic == 2, fearAmbientHunters: fearAmbient,
                                                playerRange: 13f * visionMult, predatorRange: 20f * visionMult, hunterRange: 12f * visionMult,
                                                out Vector3 threatPos, out _, fwd, sightCos, sense))
        {
            Vector3 away = p - threatPos;
            away.y = 0f;
            if (away.sqrMagnitude > 0.001f)
            {
                a.fleeYaw = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg + Random.Range(-25f, 25f);
                a.fleeUntil = now + 1.25f;
                a.cautiousUntil = a.fleeUntil + Random.Range(2.6f, 3.6f);
                a.cautiousStartTime = -1f;
                a.huntTarget = null;
                return;
            }
        }

        // Tier 3 carnivores opportunistically lock onto smaller Tier 2 reef fish nearby (stronger during their peak active window).
        if (a.trophic == 3 && a.huntTarget == null && now >= a.nextHuntAllowed && alert >= 0.65f)
        {
            Animal prey = FindNearbyReefPrey(a, p, 12.5f * visionMult);
            if (prey != null)
            {
                a.huntTarget = prey;
                a.chaseTime = 0f;
                a.targetLockUntil = now + 2.4f;
                a.nextRollTime = a.targetLockUntil;
            }
        }
    }

    private Animal FindNearbyReefPrey(Animal hunter, Vector3 pos, float maxRange)
    {
        Animal best = null;
        float bestD2 = maxRange * maxRange;
        Vector3 fwd = hunter.t != null ? hunter.t.forward : Vector3.forward;
        float huntCos = Mathf.Cos(hunter.sightHalfAngle * Mathf.Deg2Rad);
        for (int i = 0; i < animals.Count; i++)
        {
            Animal other = animals[i];
            if (other == hunter || !other.alive || other.t == null || other.trophic != 2) continue;
            if (other.size >= hunter.size * 0.85f) continue;
            float d2 = (other.t.position - pos).sqrMagnitude;
            if (d2 < bestD2 && OceanEcosystem.CanSeeTarget(pos, fwd, other.t.position, maxRange, huntCos, hunter.senseRadius))
            {
                bestD2 = d2;
                best = other;
            }
        }
        return best;
    }

    private bool HabitatBand(Vector3 p, bool isReef, float size, out float low, out float high)
    {
        float floor = OceanHabitat.SeabedAt(p);
        if (isReef)
        {
            low = floor + 0.8f;
            high = Mathf.Min(floor + 3f + size * 0.3f, OceanZones.SurfaceY - 2f);
            return floor >= reefMinSeabedY && low < high;
        }
        low = Mathf.Max(SunlitTopOfTwilight + 3f, floor + 4f);
        high = OceanZones.SurfaceY - 6f;
        return low < high;
    }

    private bool HasSpace(Vector3 pos)
    {
        float distanceSquared = Mathf.Max(0f, spawnSpacing) * Mathf.Max(0f, spawnSpacing);
        foreach (Animal a in animals)
            if (a.t != null && (a.t.position - pos).sqrMagnitude < distanceSquared) return false;
        return true;
    }

    private void ClearAll()
    {
        foreach (Animal a in animals)
        {
            if (a.t != null)
            {
                if (a.trophic == 3) OceanEcosystem.UnregisterAmbientHunter(a.t);
                OceanEcosystem.UnregisterSolidBody(a.t);
                Destroy(a.t.gameObject);
            }
        }
        animals.Clear();
        OpenWaterCount = ReefCount = 0;
        openSeedAttempts = reefSeedAttempts = 0;
    }
}
