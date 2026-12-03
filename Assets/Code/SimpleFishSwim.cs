using UnityEngine;

/// <summary>
/// Makes a fish swim naturally inside its ocean layer, flee from nearby predators
/// (including the lantern shark and larger hunters), and lets mid-size resident
/// carnivores opportunistically chase and eat smaller prey.
/// Pool-safe: re-initialises every time the fish is re-enabled.
/// </summary>
public class SimpleFishSwim : MonoBehaviour
{
    public enum EcosystemRole { Prey, AmbientHunter, Neutral }

    [Header("Movement")]
    [SerializeField] private float speed = 2.0f;

    [Header("Heading (left / right)")]
    [Tooltip("Max sideways swing from the starting heading, in degrees. 0 = perfectly straight.")]
    [SerializeField] private float weaveAmplitude = 8f;
    [SerializeField] private float weaveFrequency = 0.3f;

    [Header("Climb (up / down)")]
    [Tooltip("Each fish picks a random climb angle in this range (degrees, positive = nose up). Keep min >= 0 so fish never dive. Vertical speed = speed x sin(angle).")]
    [SerializeField] private Vector2 climbAngleRange = new Vector2(0f, 12f);
    [Tooltip("Small nose up/down wobble so the climb looks natural, in degrees.")]
    [SerializeField] private float pitchWobble = 2f;
    [SerializeField] private float wobbleFrequency = 0.4f;

    [Header("Limits")]
    [Tooltip("World height of the water surface. Fish level out as they approach it. Match GameManager maxHeight.")]
    [SerializeField] private float ceilingY = 100f;
    [Tooltip("Distance below the ceiling over which the climb fades to level.")]
    [SerializeField] private float ceilingFade = 5f;
    [SerializeField] private bool avoidTerrain = true;
    [SerializeField] private float terrainClearance = 0.5f;

    [Header("Smart AI (evasion & opportunistic hunting)")]
    [SerializeField] private float fleeBurstMultiplier = 2.2f;
    [SerializeField] private float fleeKickoffMultiplier = 2.6f;
    [SerializeField] private float minFleeSpeed = 4.1f;
    [SerializeField] private float maxFleeSpeed = 5.1f;
    [SerializeField] private float chaseBurstMultiplier = 1.85f;

    // 3-tier distance LOD & underwater fog culling (keeps 120 FPS even with hundreds of swimming creatures).
    private const float LodAnimDistSq = 32f * 32f;
    private const float LodCullDistSq = 64f * 64f;
    private const float TwilightSafeTerrainY = 48f;
    private Renderer[] cachedRenderers;
    private Animator[] cachedAnimators;
    private int currentLodTier = -1;
    private float nextLodCheckTime;
    private float pendingDt;

    private bool initialised;
    private float baseYaw;
    private float currentPitch;
    private float climbAngle;
    private float phase;
    private Terrain terrain;
    private bool hasHabitatBand;
    private float bandLowY, bandHighY, preferredY;
    private Rect habitatBounds;
    private bool hasBounds;

    private EcosystemRole role = EcosystemRole.Prey;
    private MarineLifeCatalog.ActivityCycle activityCycle = MarineLifeCatalog.ActivityCycle.Nocturnal;
    private float senseRadius = 3.0f;
    private float sightHalfAngle = OceanEcosystem.FishSightHalfAngle;
    private float sightScale = 1.0f;
    private float nextSenseTime;
    private float fleeUntil;
    private float fleeStartTime;
    private float fleeCommitUntil;
    private float cautiousUntil;
    private float cautiousStartTime;
    private float cautiousBaseYaw;
    private float cautiousScanSign = 1f;
    private float dodgeSign = 1f;
    private Vector3 fleeDir;
    private Edible huntTarget;
    private float nextHuntAllowed;
    private float targetLockUntil;
    private float nextRollTime;
    private float huntChaseTime;
    private float currentSpeedMultiplier = 1f;
    private CreatureAnimator creatureAnim;

    private void Awake()
    {
        creatureAnim = GetComponentInChildren<CreatureAnimator>();
        if (creatureAnim == null && GetComponentInChildren<Animator>() != null)
            creatureAnim = gameObject.AddComponent<CreatureAnimator>();
        CacheVisuals();
    }

    private void CacheVisuals()
    {
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
        cachedAnimators = GetComponentsInChildren<Animator>(true);
        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            Renderer r = cachedRenderers[i];
            if (r == null) continue;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (r is SkinnedMeshRenderer smr) smr.updateWhenOffscreen = false;
        }
        for (int i = 0; i < cachedAnimators.Length; i++)
        {
            if (cachedAnimators[i] != null)
                cachedAnimators[i].cullingMode = AnimatorCullingMode.CullCompletely;
        }
    }

    private void ApplyLodTier(int tier)
    {
        if (tier == currentLodTier) return;
        currentLodTier = tier;
        bool renderOn = tier < 2;
        bool animOn = tier == 0;
        if (cachedRenderers != null)
        {
            for (int i = 0; i < cachedRenderers.Length; i++)
                if (cachedRenderers[i] != null) cachedRenderers[i].enabled = renderOn;
        }
        if (cachedAnimators != null)
        {
            for (int i = 0; i < cachedAnimators.Length; i++)
                if (cachedAnimators[i] != null) cachedAnimators[i].enabled = animOn;
        }
    }

    private void OnEnable()
    {
        // Don't read the rotation here: the spawner sets it right after the fish is enabled.
        initialised = false;
        hasHabitatBand = false;
        hasBounds = false;
        role = EcosystemRole.Prey;
        senseRadius = 3.0f;
        sightHalfAngle = OceanEcosystem.FishSightHalfAngle;
        sightScale = 1.0f;
        fleeUntil = 0f;
        fleeStartTime = -10f;
        fleeCommitUntil = 0f;
        cautiousUntil = 0f;
        cautiousStartTime = -1f;
        cautiousScanSign = Random.value < 0.5f ? -1f : 1f;
        dodgeSign = Random.value < 0.5f ? -1f : 1f;
        huntTarget = null;
        nextHuntAllowed = Time.time + Random.Range(3f, 8f);
        nextSenseTime = Time.time + Random.Range(0.05f, 0.25f);
        currentSpeedMultiplier = 1f;
        currentPitch = 0f;
        pendingDt = 0f;
        currentLodTier = -1;
        nextLodCheckTime = Time.time + Random.Range(0f, 0.25f);
        if (cachedRenderers == null) CacheVisuals();
        ApplyLodTier(0);
    }

    private void OnDisable()
    {
        if (role == EcosystemRole.AmbientHunter)
            OceanEcosystem.UnregisterAmbientHunter(transform);
        OceanEcosystem.UnregisterSolidBody(transform);
    }

    private void OnDestroy()
    {
        if (role == EcosystemRole.AmbientHunter)
            OceanEcosystem.UnregisterAmbientHunter(transform);
        OceanEcosystem.UnregisterSolidBody(transform);
    }

    public void SetSpeed(float unitsPerSecond)
    {
        speed = Mathf.Max(0.2f, unitsPerSecond);
    }

    public void SetEcosystemRole(EcosystemRole ecosystemRole)
    {
        if (role == EcosystemRole.AmbientHunter && ecosystemRole != EcosystemRole.AmbientHunter)
            OceanEcosystem.UnregisterAmbientHunter(transform);
        role = ecosystemRole;
        if (role == EcosystemRole.AmbientHunter)
            OceanEcosystem.RegisterAmbientHunter(transform);
    }

    public void SetActivityCycle(MarineLifeCatalog.ActivityCycle cycle) => activityCycle = cycle;

    public void SetSenses(float nonVisualSenseRadius, float eyeSightHalfAngle, float eyeSightScale)
    {
        senseRadius = Mathf.Max(0f, nonVisualSenseRadius);
        sightHalfAngle = Mathf.Clamp(eyeSightHalfAngle, 15f, 80f);
        sightScale = Mathf.Clamp(eyeSightScale, 0.25f, 1.5f);
    }

    /// <summary>Keeps persistent world fish cruising near their spawned depth inside their layer and world bounds.</summary>
    public void SetHabitatBand(float lowY, float highY, Rect bounds)
    {
        hasHabitatBand = highY > lowY + 0.1f;
        bandLowY = lowY;
        bandHighY = highY;
        preferredY = Mathf.Clamp(transform.position.y, lowY, highY);
        habitatBounds = bounds;
        hasBounds = bounds.width > 1f && bounds.height > 1f;
        baseYaw = transform.eulerAngles.y;
        climbAngle = 0f;
        phase = Random.value * 10f;
        terrain = Terrain.activeTerrain;
        initialised = true;
    }

    private void Init()
    {
        baseYaw = transform.eulerAngles.y;
        climbAngle = Random.Range(climbAngleRange.x, climbAngleRange.y);
        phase = Random.value * 10f;          // so fish don't all sway in sync
        terrain = Terrain.activeTerrain;
        initialised = true;
    }

    private void Update()
    {
        if (!initialised) Init();
        if (OceanEcosystem.WorldFrozen) return;

        float now = Time.time;
        Vector3 pos = transform.position;

        // Distance-based LOD & fog culling (checked staggered at 4 Hz per fish)
        if (now >= nextLodCheckTime)
        {
            nextLodCheckTime = now + 0.25f;
            Transform player = OceanEcosystem.Player;
            if (player != null)
            {
                float d2 = (pos - player.position).sqrMagnitude;
                float multSq = AdaptiveGraphicsProfile.LodDistanceMultiplier * AdaptiveGraphicsProfile.LodDistanceMultiplier;
                int tier = d2 <= LodAnimDistSq * multSq ? 0 : d2 <= LodCullDistSq * multSq ? 1 : 2;
                ApplyLodTier(tier);
            }
            else
            {
                ApplyLodTier(0);
            }
        }

        // Throttle off-distance simulation (Tier 1: ~15 Hz, Tier 2 hidden in fog: ~4 Hz) while preserving travel speed
        pendingDt += Time.deltaTime;
        if (currentLodTier == 2 && pendingDt < 0.24f) return;
        if (currentLodTier == 1 && pendingDt < 0.065f) return;
        float dt = pendingDt;
        pendingDt = 0f;
        float t = now + phase;

        if (currentLodTier < 2 && now >= nextSenseTime)
        {
            SenseEcosystem(pos, now);
            bool closeToPlayer = currentLodTier == 0;
            nextSenseTime = now + (now < fleeUntil || now < cautiousUntil || huntTarget != null ? 0.09f : closeToPlayer ? 0.12f : 0.30f);
        }

        // Priority 1: Flee smoothly along an angled escape path with natural turn-banking (faster than relaxed cruise!).
        if (now < fleeUntil)
        {
            if (hasBounds)
            {
                const float edgeMargin = 12f;
                if (pos.x < habitatBounds.xMin + edgeMargin || pos.x > habitatBounds.xMax - edgeMargin ||
                    pos.z < habitatBounds.yMin + edgeMargin || pos.z > habitatBounds.yMax - edgeMargin)
                {
                    Vector3 inward = new Vector3(habitatBounds.center.x - pos.x, 0f, habitatBounds.center.y - pos.z).normalized;
                    fleeDir = Vector3.Slerp(fleeDir, inward, dt * 3f).normalized;
                }
            }

            float sinceStartle = now - fleeStartTime;
            float desiredSpeed = speed * (sinceStartle < 0.55f ? fleeKickoffMultiplier : fleeBurstMultiplier);
            float clampedSpeed = Mathf.Clamp(desiredSpeed, minFleeSpeed, maxFleeSpeed);
            float targetMult = clampedSpeed / Mathf.Max(0.2f, speed);
            currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, targetMult, dt * 16f);

            float prevYaw = baseYaw;
            float fleeYaw = Mathf.Atan2(fleeDir.x, fleeDir.z) * Mathf.Rad2Deg;
            baseYaw = Mathf.MoveTowardsAngle(baseYaw, fleeYaw, 215f * dt);
            float yawRate = dt > 0.0001f ? Mathf.DeltaAngle(prevYaw, baseYaw) / dt : 0f;
            float bankRoll = Mathf.Clamp(-yawRate * 0.14f, -24f, 24f);

            float fleePitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fleeDir.y, -0.45f, 0.45f)) * Mathf.Rad2Deg, -24f, 24f);
            if (hasHabitatBand)
            {
                if (pos.y <= bandLowY + 1.0f && fleePitch < 0f) fleePitch = 10f;
                else if (pos.y >= bandHighY - 1.0f && fleePitch > 0f) fleePitch = -10f;
                preferredY = Mathf.Clamp(pos.y, bandLowY, bandHighY);
            }
            currentPitch = Mathf.MoveTowards(currentPitch, fleePitch, 200f * dt);

            MoveForward(baseYaw, currentPitch, bankRoll, 1f, dt);
            return;
        }

        // Priority 1b: After escaping to safety, slow down and look around left & right before returning to normal swim.
        if (now < cautiousUntil)
        {
            if (cautiousStartTime < 0f)
            {
                cautiousStartTime = now;
                cautiousBaseYaw = baseYaw;
                cautiousScanSign = Random.value < 0.5f ? -1f : 1f;
            }
            currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, 0.52f, dt * 4.5f);
            float prevYaw = baseYaw;
            float scanYaw = cautiousBaseYaw + Mathf.Sin((now - cautiousStartTime) * 2.4f) * 68f * cautiousScanSign;
            baseYaw = Mathf.MoveTowardsAngle(baseYaw, scanYaw, 175f * dt);
            float yawRate = dt > 0.0001f ? Mathf.DeltaAngle(prevYaw, baseYaw) / dt : 0f;
            float bankRoll = Mathf.Clamp(-yawRate * 0.09f, -14f, 14f);
            currentPitch = Mathf.MoveTowards(currentPitch, 0f, 95f * dt);
            MoveForward(baseYaw, currentPitch, bankRoll, 0.35f, dt);
            return;
        }

        // Priority 2: Mid-size ambient carnivores chase & eat smaller prey (with lock-on, switch chance & give-up).
        if (role == EcosystemRole.AmbientHunter && huntTarget != null)
        {
            if (huntTarget.IsEaten || !huntTarget.gameObject.activeInHierarchy || huntChaseTime > 5f)
            {
                huntTarget = null;
                nextHuntAllowed = now + Random.Range(4f, 8f);
            }
            else
            {
                Vector3 toPrey = huntTarget.transform.position - pos;
                float dist = toPrey.magnitude;
                if (dist > 13f || (hasHabitatBand && (huntTarget.transform.position.y < bandLowY - 1f || huntTarget.transform.position.y > bandHighY + 1f)))
                {
                    huntTarget = null;
                    nextHuntAllowed = now + Random.Range(4f, 8f);
                }
                else if (dist < 1.25f)
                {
                    Vector3 bitePos = huntTarget.transform.position;
                    if (huntTarget.TryConsume())
                    {
                        if (creatureAnim != null) creatureAnim.Bite();
                        OceanEcosystem.SpawnMealBurst(bitePos, 0.55f);
                        nextHuntAllowed = now + Random.Range(9f, 15f);
                    }
                    huntTarget = null;
                }
                else
                {
                    huntChaseTime += dt;
                    if (now >= targetLockUntil && now >= nextRollTime)
                    {
                        nextRollTime = now + 2f;
                        if (Random.value < 0.25f)
                        {
                            float low = hasHabitatBand ? bandLowY : pos.y - 6f;
                            float high = hasHabitatBand ? bandHighY : pos.y + 6f;
                            float huntCos = Mathf.Cos(sightHalfAngle * Mathf.Deg2Rad);
                            Edible closer = OceanEcosystem.FindNearestPrey(pos, 8f * sightScale, low, high, transform, transform.forward, huntCos, senseRadius);
                            if (closer != null && closer != huntTarget)
                            {
                                huntTarget = closer;
                                targetLockUntil = now + 2f;
                            }
                        }
                        else if (dist > 3.5f && Random.value < 0.22f)
                        {
                            huntTarget = null;
                            nextHuntAllowed = now + Random.Range(5f, 9f);
                        }
                    }

                    if (huntTarget != null)
                    {
                        Vector3 dir = toPrey / Mathf.Max(0.001f, dist);
                        currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, chaseBurstMultiplier, dt * 3.5f);
                        float prevYaw = baseYaw;
                        float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                        baseYaw = Mathf.MoveTowardsAngle(baseYaw, targetYaw, 185f * dt);
                        float yawRate = dt > 0.0001f ? Mathf.DeltaAngle(prevYaw, baseYaw) / dt : 0f;
                        float bankRoll = Mathf.Clamp(-yawRate * 0.14f, -18f, 18f);
                        float targetPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.y, -0.5f, 0.5f)) * Mathf.Rad2Deg, -24f, 24f);
                        currentPitch = Mathf.MoveTowards(currentPitch, targetPitch, 120f * dt);
                        if (hasHabitatBand) preferredY = Mathf.Clamp(pos.y, bandLowY, bandHighY);
                        MoveForward(baseYaw, currentPitch, bankRoll, 0.85f, dt);
                        return;
                    }
                }
            }
        }

        // Priority 3: Calm natural swimming within habitat band and world bounds (scaled by circadian activity).
        float calmMult = Mathf.Lerp(0.68f, 1.0f, OceanEcosystem.AlertnessFor(activityCycle));
        currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, calmMult, dt * 1.8f);

        if (hasBounds)
        {
            const float edgeMargin = 15f;
            if (pos.x < habitatBounds.xMin + edgeMargin || pos.x > habitatBounds.xMax - edgeMargin ||
                pos.z < habitatBounds.yMin + edgeMargin || pos.z > habitatBounds.yMax - edgeMargin)
            {
                Vector3 inward = new Vector3(habitatBounds.center.x - pos.x, 0f, habitatBounds.center.y - pos.z);
                if (inward.sqrMagnitude > 0.01f)
                {
                    float targetYaw = Mathf.Atan2(inward.x, inward.z) * Mathf.Rad2Deg;
                    baseYaw = Mathf.MoveTowardsAngle(baseYaw, targetYaw, 55f * dt);
                }
            }
        }

        float yaw = baseYaw + Mathf.Sin(t * weaveFrequency * Mathf.PI * 2f) * weaveAmplitude;
        float pitchUp;
        if (hasHabitatBand)
        {
            float margin = Mathf.Min(0.4f, (bandHighY - bandLowY) * 0.25f);
            float targetY = Mathf.Clamp(preferredY + Mathf.Sin(t * Mathf.Max(0.15f, wobbleFrequency) * Mathf.PI) * 1.2f,
                                        bandLowY + margin, bandHighY - margin);
            float dy = targetY - pos.y;
            pitchUp = Mathf.Clamp(dy * 12f, -15f, 15f)
                      + Mathf.Sin(t * wobbleFrequency * Mathf.PI * 2f) * pitchWobble;
        }
        else
        {
            float ceilingFactor = Mathf.Clamp01((ceilingY - pos.y) / Mathf.Max(0.01f, ceilingFade));
            pitchUp = climbAngle * ceilingFactor
                      + Mathf.Sin(t * wobbleFrequency * Mathf.PI * 2f) * pitchWobble;
        }

        currentPitch = Mathf.MoveTowards(currentPitch, pitchUp, 90f * dt);
        MoveForward(yaw, currentPitch, 0f, 0f, dt);
    }

    private void SenseEcosystem(Vector3 pos, float now)
    {
        if (role == EcosystemRole.Neutral) return;

        bool isPrey = role == EcosystemRole.Prey;
        bool fearAmbient = isPrey && OceanEcosystem.IsNearPlayer(pos, 55f);
        float alert = OceanEcosystem.AlertnessFor(activityCycle);
        // All sea creatures sense threats through their species-accurate forward eye cone + 360-deg non-visual feel radius.
        float sightCos = Mathf.Cos(sightHalfAngle * Mathf.Deg2Rad);
        float closeSense = senseRadius > 0f ? (now < fleeUntil ? senseRadius * 1.25f : senseRadius) : 0f;
        float visionMult = alert * sightScale;
        if (OceanEcosystem.TryComputeRepulsion(pos, transform, fearPlayer: isPrey, fearAmbientHunters: fearAmbient,
                                               playerRange: 16f * visionMult, predatorRange: 18f * visionMult, hunterRange: 11f * visionMult,
                                               out Vector3 away, transform.forward, sightCos, closeSense))
        {
            // Commit to an angled dodge escape heading so prey visibly dart sideways/away instead of riding the shark's nose.
            bool newlyStartled = now >= fleeUntil;
            if (newlyStartled || now >= fleeCommitUntil)
            {
                if (newlyStartled)
                {
                    fleeStartTime = now;
                    dodgeSign = Random.value < 0.5f ? -1f : 1f;
                }
                Vector3 angled = Quaternion.Euler(0f, dodgeSign * Random.Range(24f, 48f), 0f) * away;
                angled.y = Mathf.Clamp(away.y, -0.35f, 0.35f) + Mathf.Sin(phase * 3.7f) * 0.22f;
                Vector3 desired = angled.sqrMagnitude > 0.001f ? angled.normalized : transform.forward;
                fleeDir = newlyStartled ? desired : Vector3.Slerp(fleeDir, desired, 0.5f).normalized;
                fleeCommitUntil = now + 0.65f;
            }
            if (newlyStartled)
            {
                float kickSpeed = Mathf.Clamp(speed * fleeKickoffMultiplier, minFleeSpeed, maxFleeSpeed);
                currentSpeedMultiplier = kickSpeed / Mathf.Max(0.2f, speed);
                if (isPrey && OceanEcosystem.IsNearPlayer(pos, 14f))
                    GameAudioManager.Instance?.PlayPreyStartle();
            }
            fleeUntil = now + 1.35f;
            cautiousUntil = fleeUntil + Random.Range(2.8f, 3.8f);
            cautiousStartTime = -1f;
            huntTarget = null;
            return;
        }

        // Ambient deep carnivores opportunistically hunt nearby prey inside their species vision cone + feel sphere.
        if (role == EcosystemRole.AmbientHunter && huntTarget == null && now >= nextHuntAllowed && OceanEcosystem.IsNearPlayer(pos, 55f))
        {
            float low = hasHabitatBand ? bandLowY : pos.y - 6f;
            float high = hasHabitatBand ? bandHighY : pos.y + 6f;
            float huntCos = Mathf.Cos(sightHalfAngle * Mathf.Deg2Rad);
            huntTarget = OceanEcosystem.FindNearestPrey(pos, 10.5f * alert * sightScale, low, high, transform, transform.forward, huntCos, senseRadius);
            if (huntTarget != null)
            {
                huntChaseTime = 0f;
                targetLockUntil = now + 2.2f;
                nextRollTime = targetLockUntil;
            }
        }
    }

    private void MoveForward(float yaw, float pitchUp, float roll, float animUrgency, float dt)
    {
        if (creatureAnim != null) creatureAnim.SetUrgency(animUrgency);
        // Move along smooth base heading while the visual rotation shows frantic tail-thrash wiggle & roll.
        Quaternion travel = Quaternion.Euler(-currentPitch, baseYaw, 0f);
        transform.rotation = Quaternion.Euler(-pitchUp, yaw, roll);
        Vector3 moveDir = animUrgency > 0.5f ? (travel * Vector3.forward) : transform.forward;
        transform.position += moveDir * (speed * currentSpeedMultiplier) * dt;

        if (avoidTerrain && terrain != null && transform.position.y < TwilightSafeTerrainY)
        {
            Vector3 p = transform.position;
            float floorY = terrain.SampleHeight(p) + terrain.transform.position.y + terrainClearance;
            if (p.y < floorY)
            {
                p.y = floorY;
                transform.position = p;
                if (hasHabitatBand && preferredY < floorY + 0.5f)
                    preferredY = Mathf.Clamp(floorY + 1.5f, bandLowY, bandHighY);
            }
        }
    }
}
