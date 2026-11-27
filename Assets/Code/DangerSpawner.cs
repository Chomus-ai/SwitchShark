using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Deep-sea dangers on the night's climb (Rise) and all through the day in the deep (Day):
/// the "survive" half of the game.
///   Predator  : a bigger shark/fish patrols nearby. Get close and it hunts you for a few seconds;
///               if it catches you it bites (knocked back down, stunned). Dash away with a squeeze
///               (Arduino) or Space, and steer away. After a chase it gives up and swims off.
///   Jellyfish : drift in the shark's climbing path and sting on contact.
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
    [SerializeField] private float maxChaseTime = 4f;
    [SerializeField] private float turnRate = 75f;
    [Tooltip("Degrees to add if the predator model swims sideways/backwards (its nose isn't +Z).")]
    [SerializeField] private float modelYawOffset = 0f;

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
        public Mode mode;
        public Vector3 dir;
        public float chaseTime;
        public float biteRadius;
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
    private float nextPredatorTime, nextJellyTime;

    /// <summary>True while a predator is chasing the shark (the HUD shows a warning).</summary>
    public bool PredatorHunting { get; private set; }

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
            foreach (Predator p in predators) p.mode = Mode.Leave;   // swim off rather than vanish
            if (next == GameState.Title || next == GameState.Surface) ClearAll();
        }
    }

    private void Update()
    {
        if (sharkT == null) return;
        bool canHurt = IsDangerous(gm.CurrentState);

        if (active)
        {
            if (predators.Count == 0 && predatorPrefabs.Count > 0 && Time.time >= nextPredatorTime)
                SpawnPredator();
            if (jellyPrefab != null && Time.time >= nextJellyTime && jellies.Count < maxJellies)
            {
                nextJellyTime = Time.time + jellyInterval;
                SpawnJelly();
            }
        }

        UpdatePredators(canHurt);
        UpdateJellies(canHurt);
    }

    // ---------- Predator ----------

    private void SpawnPredator()
    {
        Vector3 fwd = FlatForward();
        float side = Random.value < 0.5f ? -1f : 1f;
        Vector3 offsetDir = Quaternion.Euler(0f, side * Random.Range(40f, 100f), 0f) * fwd;
        Vector3 pos = sharkT.position + offsetDir * spawnDistance
                      + Vector3.up * (InDaytime ? Random.Range(-4f, 1f) : Random.Range(-3f, 6f));
        pos = KeepInWater(pos, 2f);

        GameObject prefab = predatorPrefabs[Random.Range(0, predatorPrefabs.Count)];
        GameObject go = Instantiate(prefab, pos, Quaternion.identity, parent);
        go.name = "Predator";
        StripPhysics(go);
        PredatorSize own = go.GetComponentInChildren<PredatorSize>();
        float size = own != null ? own.lengthVsShark : sizeVsShark;
        if (own == null || !own.sizedInPrefab)
        {
            float length = ModelLength(go);
            if (length > 0.01f) go.transform.localScale *= sharkLength * size / length;
        }

        // Swim across in front of the shark, passing close enough to be noticed.
        Vector3 target = sharkT.position + fwd * 12f + Vector3.Cross(Vector3.up, fwd) * (-side * 6f);
        Vector3 dir = target - pos;
        dir.y *= 0.3f;

        predators.Add(new Predator
        {
            t = go.transform,
            anim = go.GetComponentInChildren<SharkAnimationController>(),
            creature = go.GetComponentInChildren<CreatureAnimator>(),
            mode = Mode.Patrol,
            dir = dir.normalized,
            biteRadius = Mathf.Max(1.6f, sharkLength * (0.6f + size * 0.35f)),
        });
    }

    private void UpdatePredators(bool canHurt)
    {
        float dt = Time.deltaTime;
        PredatorHunting = false;

        for (int i = predators.Count - 1; i >= 0; i--)
        {
            Predator p = predators[i];
            if (p.t == null) { predators.RemoveAt(i); continue; }

            Vector3 toShark = sharkT.position - p.t.position;
            float dist = toShark.magnitude;
            float speed;

            switch (p.mode)
            {
                case Mode.Patrol:
                    speed = patrolSpeed;
                    if (canHurt && dist < detectRadius) { p.mode = Mode.Chase; p.chaseTime = 0f; }
                    break;

                case Mode.Chase:
                    speed = chaseSpeed;
                    p.dir = Vector3.RotateTowards(p.dir, toShark.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    p.chaseTime += dt;
                    PredatorHunting = true;

                    if (canHurt && dist < p.biteRadius)
                    {
                        shark.Hit(p.t.position, "predator");
                        if (p.anim != null) p.anim.Feed();
                        if (p.creature != null) p.creature.Bite();
                        p.mode = Mode.Leave;
                    }
                    else if (p.chaseTime > maxChaseTime || !canHurt)
                    {
                        p.mode = Mode.Leave;   // gave up
                    }
                    break;

                default: // Leave
                    speed = leaveSpeed;
                    Vector3 away = -toShark; away.y = 0f;
                    if (away.sqrMagnitude > 0.01f)
                        p.dir = Vector3.RotateTowards(p.dir, away.normalized, turnRate * Mathf.Deg2Rad * dt, 0f);
                    break;
            }

            Vector3 before = p.dir;
            p.t.position = KeepInWater(p.t.position + p.dir * speed * dt, 1.5f);
            if (p.dir.sqrMagnitude > 0.0001f)
                p.t.rotation = Quaternion.LookRotation(p.dir, Vector3.up) * Quaternion.Euler(0f, modelYawOffset, 0f);
            if (p.anim != null) p.anim.SetLocomotion(speed, Vector3.SignedAngle(before, p.dir, Vector3.up) / Mathf.Max(dt, 1e-4f));

            // Gone: swam far away (after leaving), or never came near.
            if ((p.mode == Mode.Leave && dist > 55f) || dist > 90f)
            {
                Destroy(p.t.gameObject);
                predators.RemoveAt(i);
                nextPredatorTime = Time.time + Random.Range(predatorInterval.x, predatorInterval.y);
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
        for (int i = jellies.Count - 1; i >= 0; i--)
        {
            Jelly j = jellies[i];
            if (j.t == null) { jellies.RemoveAt(i); continue; }

            Vector3 toJelly = j.t.position - sharkT.position;
            if (canHurt && toJelly.magnitude < j.stingRadius)
                shark.Hit(j.t.position, "jellyfish");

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
        foreach (Predator p in predators) if (p.t != null) Destroy(p.t.gameObject);
        foreach (Jelly j in jellies) if (j.t != null) Destroy(j.t.gameObject);
        predators.Clear();
        jellies.Clear();
        PredatorHunting = false;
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
    }
}
