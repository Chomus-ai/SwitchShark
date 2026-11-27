using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Deep-sea dangers on the night's climb (Rise) and all through the day in the deep (Day):
/// the "survive" half of the game.
///   Predator  : a bigger shark/fish (glowing red) patrols nearby. Get close and it hunts you - and
///               keeps hunting: it bites when it catches you (knocked back, stunned), then again after
///               a cooldown (never continuously). It only gives up when you get out of sight
///               (loseSightRadius), reach the safe feeding zone, or after maxChaseTime. Dash away by
///               holding the squeeze (Arduino) or Left Shift - it uses stamina - and steer away.
///   Jellyfish : drift in the shark's climbing path and sting on contact.
///   Hunters   : sight-hunting predators (big sharks, tuna...) in the twilight and sunlit water, above the
///               deep sea. How far they see follows the daylight: by day they spot the lantern shark from
///               far away and chase fast; at night their eyesight is poor and they only notice it up close.
///               They never follow it down into the dark deep. That is why lantern sharks rise only at
///               night and dive home at dawn - in the game, nothing else forces the shark back down.
/// A hit costs height and time - and the night is one clock, so less time to feed.
///
/// GameManager adds this automatically and supplies the prefabs (its Predator / Jellyfish slots),
/// so any model works, e.g. fish bought from the Asset Store. Models are scaled relative to the
/// lantern shark, so their own size doesn't matter. Hits are distance checks: no colliders needed.
/// Input-agnostic: works the same with the Arduino and keyboard/mouse.
/// </summary>
public class DangerSpawner : MonoBehaviour
{
    [Header("Predator")]
    [SerializeField] private float firstPredatorDelay = 12f;
    [Tooltip("Seconds between one predator leaving and the next appearing (random in range).")]
    [SerializeField] private Vector2 predatorInterval = new Vector2(16f, 26f);
    [SerializeField] private float spawnDistance = 32f;
    [Tooltip("Length of the predator compared with the lantern shark.")]
    [SerializeField] private float sizeVsShark = 2.2f;
    [SerializeField] private float patrolSpeed = 3f;
    [Tooltip("Faster than the shark's cruise (5) but slower than a boost - so dashing away works.")]
    [SerializeField] private float chaseSpeed = 5.3f;
    [SerializeField] private float leaveSpeed = 5f;
    [SerializeField] private float detectRadius = 12f;
    [Tooltip("Fail-safe: a chase ends after this long even if the shark is still close.")]
    [SerializeField] private float maxChaseTime = 20f;
    [Tooltip("Seconds between bites while it keeps chasing.")]
    [SerializeField] private float biteCooldown = 3f;
    [Tooltip("The predator loses the shark (gives up) beyond this distance - escape by dashing away.")]
    [SerializeField] private float loseSightRadius = 24f;
    [SerializeField] private float turnRate = 75f;
    [Tooltip("Degrees to add if the predator model swims sideways/backwards (its nose isn't +Z).")]
    [SerializeField] private float modelYawOffset = 0f;

    [Header("Hunters (sight hunters above the deep sea: alert by day, nearly blind at night)")]
    [Tooltip("Models for hunters. Empty = the hunters in GameManager's Marine Life list (Saltwater Fish pack: " +
             "swordfish, tuna, mako...), or else the main Predator Prefab (the big shark).")]
    [SerializeField] private List<GameObject> hunterPrefabs = new List<GameObject>();
    [Tooltip("How far a hunter sees the lantern shark on a dark night (new moon: poor eyesight in the dark).")]
    [SerializeField] private float hunterNightSight = 5f;
    [Tooltip("How far a hunter sees on a full-moon night (GameManager.MoonLight).")]
    [SerializeField] private float hunterMoonSight = 12f;
    [Tooltip("How far a hunter sees at night near the surface: the sunlit zone is brighter even at night (moon, stars).")]
    [SerializeField] private float hunterSurfaceNightSight = 18f;
    [Tooltip("How far a hunter sees the lantern shark in full daylight.")]
    [SerializeField] private float hunterDaySight = 30f;
    [Tooltip("Chase speed at night / in full daylight. A boost (hold squeeze / Shift) outruns both for a while.")]
    [SerializeField] private Vector2 hunterChaseSpeed = new Vector2(4.6f, 8f);
    [Tooltip("Seconds between hunters appearing at night / in full daylight (random +-30%).")]
    [SerializeField] private Vector2 hunterInterval = new Vector2(22f, 7f);
    [Tooltip("Most hunters around at once at night / in full daylight.")]
    [SerializeField] private Vector2Int maxHunters = new Vector2Int(1, 3);
    [Tooltip("Length of a hunter compared with the lantern shark (when its prefab isn't sized).")]
    [SerializeField] private float hunterSizeVsShark = 3f;

    [Header("Predator look (seen in the dark, and not mistaken for the player)")]
    [Tooltip("Predators glow this colour: a light around them and a tint / glow on the body.")]
    [SerializeField] private Color predatorGlow = new Color(1f, 0.22f, 0.15f);
    [SerializeField] private float predatorLightIntensity = 3f;
    [Tooltip("Light reach compared with the predator's length.")]
    [SerializeField] private float predatorLightRange = 1.6f;

    [Header("Jellyfish")]
    [SerializeField] private float jellyInterval = 3.2f;
    [SerializeField] private int maxJellies = 5;
    [SerializeField] private Vector2 jellyAhead = new Vector2(22f, 38f);
    [SerializeField] private float jellyLateral = 10f;
    [Tooltip("Height range relative to the shark - mostly above, in its climbing path.")]
    [SerializeField] private Vector2 jellyAbove = new Vector2(-2f, 12f);
    [Tooltip("Length of a jellyfish compared with the lantern shark.")]
    [SerializeField] private float jellySizeVsShark = 0.6f;

    private enum Mode { Patrol, Chase, Leave }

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
        public float biteRadius;
        public bool hunter;   // a sight hunter above the deep sea
    }

    private class Jelly
    {
        public Transform t;
        public float stingRadius;
    }

    private GameManager gm;
    private SharkRise shark;
    private Transform sharkT;
    private List<GameObject> predatorPrefabs = new List<GameObject>();
    private GameObject jellyPrefab;
    private Transform parent;
    private float sharkLength = 1f;

    private readonly List<Predator> predators = new List<Predator>();
    private readonly List<Jelly> jellies = new List<Jelly>();
    private bool active;
    private float nextPredatorTime, nextJellyTime, nextHunterTime;

    /// <summary>True while a predator is chasing the shark (the HUD shows a warning).</summary>
    public bool PredatorHunting { get; private set; }
    /// <summary>True while a sight hunter (above the deep sea) is chasing the shark.</summary>
    public bool HunterHunting { get; private set; }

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

    /// <summary>0..1: how close the nearest predator is (1 = about to bite). Drives the red screen edges.</summary>
    public float PredatorThreat { get; private set; }
    /// <summary>Where the most threatening predator is (valid when PredatorThreat > 0).</summary>
    public Vector3 PredatorThreatPosition { get; private set; }
    /// <summary>0..1: how close the nearest obstacle (jellyfish) is. Drives the orange screen edges.</summary>
    public float ObstacleThreat { get; private set; }

    /// <summary>Adds the position of every predator still around the shark (red on the HUD radar).</summary>
    public void GetPredatorPositions(List<Vector3> into)
    {
        foreach (Predator p in predators) if (p.t != null && p.mode != Mode.Leave) into.Add(p.t.position);
    }

    /// <summary>Adds the position of every obstacle, e.g. stinging jellyfish (orange on the HUD radar).</summary>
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
        predatorPrefabs = gm.PredatorPrefabs;
        jellyPrefab = gm.JellyfishPrefab;
        sharkLength = Mathf.Max(0.2f, ModelLength(shark.gameObject));
        parent = new GameObject("Deep-Sea Dangers").transform;

        gm.StateChanged += HandleStateChanged;
    }

    private void OnDestroy()
    {
        if (gm != null) gm.StateChanged -= HandleStateChanged;
    }

    // Dangers are out in the deep: the night's climb (Rise), the trip back down at dawn (Return)
    // and all day (Day). Only the feeding zone is safe.
    private static bool IsDangerous(GameState s) => s == GameState.Rise || s == GameState.Return || s == GameState.Day;
    // Hunters are above the deep sea at any time of the swim - including the feeding zone at night.
    private static bool IsSwimming(GameState s) => IsDangerous(s) || s == GameState.Eat;
    private bool InDaytime => gm.CurrentState == GameState.Day;

    private void HandleStateChanged(GameState previous, GameState next)
    {
        if (IsDangerous(next))
        {
            if (!IsDangerous(previous)) ClearAll();
            active = true;
            nextPredatorTime = Time.time + firstPredatorDelay;
            nextJellyTime = Time.time + 1f;
        }
        else
        {
            active = false;
            foreach (Predator p in predators)
                if (!p.hunter || !IsSwimming(next)) p.mode = Mode.Leave;   // swim off rather than vanish
            if (next == GameState.Title || next == GameState.Surface) ClearAll();
        }
        if (IsSwimming(next) && !IsSwimming(previous)) nextHunterTime = Time.time + 4f;
    }

    private void Update()
    {
        if (sharkT == null) return;
        bool canHurt = IsDangerous(gm.CurrentState);

        if (active)
        {
            if (CountPredators(false) == 0 && predatorPrefabs.Count > 0 && Time.time >= nextPredatorTime)
                SpawnPredator();
            if (jellyPrefab != null && Time.time >= nextJellyTime && jellies.Count < maxJellies)
            {
                nextJellyTime = Time.time + jellyInterval;
                SpawnJelly();
            }
        }

        // Hunters: only while the shark is up above the deep sea, more of them in daylight.
        float day = gm.Daylight;
        if (IsSwimming(gm.CurrentState) && !shark.IsInDeep && Time.time >= nextHunterTime)
        {
            float pressure = Mathf.Max(day, Shallowness * 0.7f);   // more hunters by day, and in the bright sunlit water
            float interval = Mathf.Lerp(hunterInterval.x, hunterInterval.y, pressure);
            nextHunterTime = Time.time + interval * Random.Range(0.7f, 1.3f);
            int most = Mathf.RoundToInt(Mathf.Lerp(maxHunters.x, maxHunters.y, pressure));
            if (CountPredators(true) < most) SpawnHunter();
        }

        UpdatePredators(canHurt);
        UpdateJellies(canHurt);
    }

    private int CountPredators(bool hunters)
    {
        int n = 0;
        foreach (Predator p in predators) if (p.hunter == hunters && p.mode != Mode.Leave) n++;
        return n;
    }

    // ---------- Predator ----------

    private void SpawnPredator()
    {
        float side = Random.value < 0.5f ? -1f : 1f;
        Vector3 offsetDir = Quaternion.Euler(0f, side * Random.Range(40f, 100f), 0f) * FlatForward();
        Vector3 pos = sharkT.position + offsetDir * spawnDistance
                      + Vector3.up * (InDaytime ? Random.Range(-4f, 1f) : Random.Range(-3f, 6f));
        pos = KeepInWater(pos, 2f);
        Spawn(predatorPrefabs[Random.Range(0, predatorPrefabs.Count)], pos, side, false);
    }

    /// <summary>A sight hunter at the shark's depth (never below the top of the deep sea), off to one side.</summary>
    private void SpawnHunter()
    {
        var pool = new List<GameObject>();
        foreach (GameObject h in hunterPrefabs) if (h != null) pool.Add(h);
        if (pool.Count == 0)
            foreach (GameObject h in gm.MarineLifePrefabs)
                if (MarineLifeCatalog.Is(h, MarineLifeCatalog.Role.Hunter)) pool.Add(h);
        if (pool.Count == 0 && predatorPrefabs.Count > 0) pool.Add(predatorPrefabs[0]);   // the big shark
        if (pool.Count == 0) return;

        float side = Random.value < 0.5f ? -1f : 1f;
        Vector3 offsetDir = Quaternion.Euler(0f, side * Random.Range(35f, 110f), 0f) * FlatForward();
        Vector3 pos = sharkT.position + offsetDir * spawnDistance + Vector3.up * Random.Range(-2f, 3f);
        pos = KeepInHunterWater(pos);
        Spawn(pool[Random.Range(0, pool.Count)], pos, side, true);
    }

    private void Spawn(GameObject prefab, Vector3 pos, float side, bool hunter)
    {
        Vector3 fwd = FlatForward();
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

        // Swim across in front of the shark, passing close enough to be noticed.
        Vector3 target = sharkT.position + fwd * 12f + Vector3.Cross(Vector3.up, fwd) * (-side * 6f);
        Vector3 dir = target - pos;
        dir.y *= 0.3f;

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

        predators.Add(new Predator
        {
            glow = glow,
            glowBase = predatorLightIntensity,
            tinted = tinted,
            t = go.transform,
            anim = go.GetComponentInChildren<SharkAnimationController>(),
            creature = go.GetComponentInChildren<CreatureAnimator>(),
            mode = Mode.Patrol,
            dir = dir.normalized,
            biteRadius = Mathf.Max(1.6f, sharkLength * Mathf.Min(0.6f + size * 0.35f, 2.2f)),   // big jaws, capped
            hunter = hunter,
        });
    }

    private void UpdatePredators(bool canHurt)
    {
        float dt = Time.deltaTime;
        PredatorHunting = HunterHunting = false;
        PredatorThreat = 0f;
        bool swimming = IsSwimming(gm.CurrentState);
        bool sharkDeep = shark.IsInDeep;
        float sight = HunterSight;

        for (int i = predators.Count - 1; i >= 0; i--)
        {
            Predator p = predators[i];
            if (p.t == null) { predators.RemoveAt(i); continue; }

            Vector3 toShark = sharkT.position - p.t.position;
            float dist = toShark.magnitude;
            float speed;
            // Hunters bite anywhere above the deep sea (feeding zone too), but can't see into the dark deep.
            bool hurts = p.hunter ? swimming && !sharkDeep : canHurt;
            float detect = p.hunter ? sight : detectRadius;

            switch (p.mode)
            {
                case Mode.Patrol:
                    speed = patrolSpeed;
                    if (hurts && dist < detect) { p.mode = Mode.Chase; p.chaseTime = 0f; }
                    if (p.hunter && (!swimming || sharkDeep) && dist > 20f) p.mode = Mode.Leave;   // nothing to hunt up here
                    break;

                case Mode.Chase:
                    speed = p.hunter ? Mathf.Lerp(hunterChaseSpeed.x, hunterChaseSpeed.y, gm.Daylight) : chaseSpeed;
                    p.dir = Vector3.RotateTowards(p.dir, toShark.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    p.chaseTime += dt;
                    PredatorHunting = true;
                    if (p.hunter) HunterHunting = true;

                    // Keeps hunting after a bite - the bite just has a cooldown.
                    if (hurts && dist < p.biteRadius && Time.time >= p.nextBiteTime)
                    {
                        shark.Hit(p.t.position, "predator");
                        if (p.anim != null) p.anim.Feed();
                        if (p.creature != null) p.creature.Bite();
                        p.nextBiteTime = Time.time + biteCooldown;
                    }

                    // Gives up only when the shark gets away (out of sight), reaches safety,
                    // or after a long chase (fail-safe).
                    // A hunter loses the shark once it is down in the dark deep, or out of its sight.
                    float lose = p.hunter ? Mathf.Max(10f, sight * 1.5f) : loseSightRadius;
                    if (dist > lose || !hurts || p.chaseTime > maxChaseTime)
                        p.mode = Mode.Leave;
                    break;

                default: // Leave
                    speed = leaveSpeed;
                    Vector3 away = -toShark; away.y = 0f;
                    if (away.sqrMagnitude > 0.01f)
                        p.dir = Vector3.RotateTowards(p.dir, away.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    break;
            }

            Vector3 before = p.dir;
            Vector3 next = p.t.position + p.dir * speed * dt;
            p.t.position = p.hunter ? KeepInHunterWater(next) : KeepInWater(next, 1.5f);
            if (p.dir.sqrMagnitude > 0.0001f)
                p.t.rotation = Quaternion.LookRotation(p.dir, Vector3.up) * Quaternion.Euler(0f, modelYawOffset, 0f);
            if (p.anim != null) p.anim.SetLocomotion(speed, Vector3.SignedAngle(before, p.dir, Vector3.up) / Mathf.Max(dt, 1e-4f));

            // The red glow throbs while it hunts, and dims as it leaves.
            if (p.glow != null)
                p.glow.intensity = p.glowBase * (p.mode == Mode.Chase ? 1.7f + 0.7f * Mathf.Sin(Time.time * 10f)
                                                : p.mode == Mode.Leave ? 0.5f : 1f);

            // Threat for the HUD's red screen edges: near = high, hunting = at least 0.55.
            if (p.mode != Mode.Leave)
            {
                float threat = Mathf.Clamp01(1f - dist / (Mathf.Max(detect, 8f) * 1.6f));
                threat = p.mode == Mode.Chase ? Mathf.Max(0.55f, threat) : threat * 0.6f;
                if (threat > PredatorThreat) { PredatorThreat = threat; PredatorThreatPosition = p.t.position; }
            }

            // Gone: swam far away (after leaving), or never came near.
            if ((p.mode == Mode.Leave && dist > 55f) || dist > 90f)
            {
                DestroyPredator(p);
                predators.RemoveAt(i);
                if (!p.hunter) nextPredatorTime = Time.time + Random.Range(predatorInterval.x, predatorInterval.y);
            }
        }
    }

    // ---------- Jellyfish ----------

    private void SpawnJelly()
    {
        Vector3 fwd = FlatForward();
        Vector3 right = Vector3.Cross(Vector3.up, fwd);
        Vector3 pos = sharkT.position
                      + fwd * Random.Range(jellyAhead.x, jellyAhead.y)
                      + right * Random.Range(-jellyLateral, jellyLateral)
                      + Vector3.up * (InDaytime ? Random.Range(-6f, 2f) : Random.Range(jellyAbove.x, jellyAbove.y));
        pos = KeepInWater(pos, 2f);

        GameObject go = Instantiate(jellyPrefab, pos, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), parent);
        go.name = "Stinging Jellyfish";
        StripPhysics(go);
        float length = ModelLength(go);
        if (length > 0.01f) go.transform.localScale *= sharkLength * jellySizeVsShark / length;
        if (go.GetComponent<JellyDrift>() == null) go.AddComponent<JellyDrift>();

        jellies.Add(new Jelly { t = go.transform, stingRadius = Mathf.Max(1.2f, sharkLength * (0.35f + jellySizeVsShark * 0.6f)) });
    }

    private void UpdateJellies(bool canHurt)
    {
        Vector3 fwd = FlatForward();
        ObstacleThreat = 0f;
        for (int i = jellies.Count - 1; i >= 0; i--)
        {
            Jelly j = jellies[i];
            if (j.t == null) { jellies.RemoveAt(i); continue; }

            Vector3 toJelly = j.t.position - sharkT.position;
            if (canHurt && toJelly.magnitude < j.stingRadius)
                shark.Hit(j.t.position, "jellyfish");

            // Threat for the HUD's orange screen edges: rises as the shark nears the sting range.
            if (canHurt)
                ObstacleThreat = Mathf.Max(ObstacleThreat,
                    Mathf.Clamp01(1f - (toJelly.magnitude - j.stingRadius) / (j.stingRadius * 2.5f)));

            bool behind = Vector3.Dot(toJelly, fwd) < -20f;
            if (behind || toJelly.magnitude > 60f || (!active && toJelly.magnitude > 30f))
            {
                Destroy(j.t.gameObject);
                jellies.RemoveAt(i);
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
        PredatorHunting = false;
        PredatorThreat = ObstacleThreat = 0f;
    }

    private static void DestroyPredator(Predator p)
    {
        foreach (Material m in p.tinted) if (m != null) Destroy(m);   // its red-tinted material copies
        if (p.t != null) Destroy(p.t.gameObject);
    }

    /// <summary>Above the seafloor and below the ceiling (the deep sea's top in daytime, else the feeding zone).</summary>
    private Vector3 KeepInWater(Vector3 p, float floorGap)
    {
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
            p.y = Mathf.Max(p.y, terrain.SampleHeight(p) + terrain.transform.position.y + floorGap);
        float ceiling = InDaytime ? shark.HomeY + 2f : gm.MaxHeight - 1f;
        p.y = Mathf.Min(p.y, ceiling);
        return p;
    }

    /// <summary>Hunters stay above the deep sea (they hunt by sight), anywhere up to the surface.</summary>
    private Vector3 KeepInHunterWater(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
            p.y = Mathf.Max(p.y, terrain.SampleHeight(p) + terrain.transform.position.y + 2f);
        p.y = Mathf.Clamp(p.y, shark.HomeY + 1.5f, OceanZones.SurfaceY - 2f);   // up to the surface, never into the deep
        return p;
    }

    private Vector3 FlatForward()
    {
        Vector3 f = sharkT.forward;
        f.y = 0f;
        return f.sqrMagnitude > 0.0001f ? f.normalized : Vector3.forward;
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
