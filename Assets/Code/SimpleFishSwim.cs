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
    [SerializeField] private float fleeBurstMultiplier = 1.85f;
    [SerializeField] private float chaseBurstMultiplier = 1.55f;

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
    private float nextSenseTime;
    private float fleeUntil;
    private float fleeCommitUntil;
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
    }

    private void OnEnable()
    {
        // Don't read the rotation here: the spawner sets it right after the fish is enabled.
        initialised = false;
        hasHabitatBand = false;
        hasBounds = false;
        role = EcosystemRole.Prey;
        fleeUntil = 0f;
        fleeCommitUntil = 0f;
        huntTarget = null;
        nextHuntAllowed = Time.time + Random.Range(3f, 8f);
        nextSenseTime = Time.time + Random.Range(0.05f, 0.25f);
        currentSpeedMultiplier = 1f;
        currentPitch = 0f;
    }

    private void OnDisable()
    {
        if (role == EcosystemRole.AmbientHunter)
            OceanEcosystem.UnregisterAmbientHunter(transform);
    }

    private void OnDestroy()
    {
        if (role == EcosystemRole.AmbientHunter)
            OceanEcosystem.UnregisterAmbientHunter(transform);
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

        float dt = Time.deltaTime;
        float now = Time.time;
        float t = now + phase;
        Vector3 pos = transform.position;

        if (now >= nextSenseTime)
        {
            SenseEcosystem(pos, now);
            nextSenseTime = now + (now < fleeUntil || huntTarget != null ? 0.12f : 0.22f);
        }

        // Priority 1: Flee from nearby predators (or lantern shark for prey).
        if (now < fleeUntil)
        {
            // Keep fleeing fish curving inward if they approach the edge of the ocean.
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

            currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, fleeBurstMultiplier, dt * 10f);
            float fleeYaw = Mathf.Atan2(fleeDir.x, fleeDir.z) * Mathf.Rad2Deg;
            baseYaw = Mathf.MoveTowardsAngle(baseYaw, fleeYaw, 420f * dt);
            float fleePitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(fleeDir.y, -0.45f, 0.45f)) * Mathf.Rad2Deg, -22f, 22f);
            if (hasHabitatBand)
            {
                if (pos.y <= bandLowY + 1.0f && fleePitch < 0f) fleePitch = 10f;
                else if (pos.y >= bandHighY - 1.0f && fleePitch > 0f) fleePitch = -10f;
                preferredY = Mathf.Clamp(pos.y, bandLowY, bandHighY);
            }
            currentPitch = Mathf.MoveTowards(currentPitch, fleePitch, 200f * dt);
            MoveForward(baseYaw, currentPitch, dt);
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
                            Edible closer = OceanEcosystem.FindNearestPrey(pos, 8f, low, high, transform);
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
                        float targetYaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                        baseYaw = Mathf.MoveTowardsAngle(baseYaw, targetYaw, 185f * dt);
                        float targetPitch = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(dir.y, -0.5f, 0.5f)) * Mathf.Rad2Deg, -24f, 24f);
                        currentPitch = Mathf.MoveTowards(currentPitch, targetPitch, 120f * dt);
                        if (hasHabitatBand) preferredY = Mathf.Clamp(pos.y, bandLowY, bandHighY);
                        MoveForward(baseYaw, currentPitch, dt);
                        return;
                    }
                }
            }
        }

        // Priority 3: Calm natural swimming within habitat band and world bounds.
        currentSpeedMultiplier = Mathf.MoveTowards(currentSpeedMultiplier, 1f, dt * 1.8f);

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
        MoveForward(yaw, currentPitch, dt);
    }

    private void SenseEcosystem(Vector3 pos, float now)
    {
        if (role == EcosystemRole.Neutral) return;

        bool isPrey = role == EcosystemRole.Prey;
        bool fearAmbient = isPrey && OceanEcosystem.IsNearPlayer(pos, 55f);
        if (OceanEcosystem.TryComputeRepulsion(pos, transform, fearPlayer: isPrey, fearAmbientHunters: fearAmbient,
                                               playerRange: 8.5f, predatorRange: 11.5f, hunterRange: 6.5f,
                                               out Vector3 away))
        {
            // Commit to the escape heading briefly so fish dart cleanly away instead of twitching between two threats.
            bool newlyStartled = now >= fleeUntil;
            if (newlyStartled || now >= fleeCommitUntil)
            {
                away.y = Mathf.Clamp(away.y, -0.35f, 0.35f) + Mathf.Sin(phase * 3.7f) * 0.12f;
                Vector3 desired = away.sqrMagnitude > 0.001f ? away.normalized : transform.forward;
                fleeDir = newlyStartled ? desired : Vector3.Slerp(fleeDir, desired, 0.45f).normalized;
                fleeCommitUntil = now + 0.55f;
            }
            if (newlyStartled)
                currentSpeedMultiplier = Mathf.Max(currentSpeedMultiplier, fleeBurstMultiplier * 0.92f);
            fleeUntil = now + 1.05f;
            huntTarget = null;
            return;
        }

        // Ambient deep carnivores opportunistically hunt nearby prey when the player is within viewing range.
        if (role == EcosystemRole.AmbientHunter && huntTarget == null && now >= nextHuntAllowed && OceanEcosystem.IsNearPlayer(pos, 55f))
        {
            float low = hasHabitatBand ? bandLowY : pos.y - 6f;
            float high = hasHabitatBand ? bandHighY : pos.y + 6f;
            huntTarget = OceanEcosystem.FindNearestPrey(pos, 9.5f, low, high, transform);
            if (huntTarget != null)
            {
                huntChaseTime = 0f;
                targetLockUntil = now + 2.2f;
                nextRollTime = targetLockUntil;
            }
        }
    }

    private void MoveForward(float yaw, float pitchUp, float dt)
    {
        if (creatureAnim != null)
        {
            float urgency = Mathf.InverseLerp(1.05f, Mathf.Max(1.2f, fleeBurstMultiplier), currentSpeedMultiplier);
            creatureAnim.SetUrgency(urgency);
        }
        // In Unity a NEGATIVE X rotation tilts the nose up.
        transform.rotation = Quaternion.Euler(-pitchUp, yaw, 0f);
        transform.position += transform.forward * (speed * currentSpeedMultiplier) * dt;

        if (avoidTerrain && terrain != null)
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
