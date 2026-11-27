using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The busy sunlit ocean above the lantern shark's dark home (Saltwater Fish pack, see MarineLifeCatalog):
///   Open water : whale sharks, basking sharks, rays, turtles, tarpon... cruise the sunlit zone.
///   Reef       : angelfish, groupers, parrotfish, nurse sharks... stay close to shallow seabed.
/// Scenery only - harmless and not food. Animals appear around the shark (out of sight), wander slowly
/// and are removed when far away. GameManager adds this automatically; the models come from its
/// Marine Life list (filled from the pack in the editor).
/// </summary>
public class SunlitLife : MonoBehaviour
{
    [SerializeField] private int maxOpenWater = 8;
    [SerializeField] private int maxReef = 14;
    [SerializeField] private float spawnInterval = 1.2f;
    [Tooltip("Horizontal distance from the shark where animals appear (beyond what it can see clearly).")]
    [SerializeField] private Vector2 spawnDistance = new Vector2(28f, 60f);
    [SerializeField] private float despawnDistance = 90f;
    [Tooltip("Reef fish appear only over seabed at least this high (world Y): the shallows.")]
    [SerializeField] private float reefMinSeabedY = 78f;

    private class Animal
    {
        public Transform t;
        public bool reef;
        public float speed, yaw, targetYaw, turnTimer, size;
    }

    private GameManager gm;
    private Transform sharkT;
    private Transform parent;
    private float sharkLength = 1f;
    private readonly List<GameObject> openWater = new List<GameObject>();
    private readonly List<GameObject> reef = new List<GameObject>();
    private readonly List<Animal> animals = new List<Animal>();
    private float nextSpawn;

    private static float SunlitTopOfTwilight => OceanZones.SurfaceY - (OceanZones.SurfaceY - OceanZones.SeabedY) / 3f;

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

        sharkT = gm.Shark.transform;
        sharkLength = Mathf.Max(0.2f, MeshMeasure.Length(gm.Shark.gameObject));
        parent = new GameObject("Sunlit Life").transform;
    }

    private void Update()
    {
        GameState s = gm.CurrentState;
        bool swimming = s == GameState.Rise || s == GameState.Eat || s == GameState.Return || s == GameState.Day;
        if (!swimming) { if (animals.Count > 0) ClearAll(); return; }

        if (Time.time >= nextSpawn)
        {
            nextSpawn = Time.time + spawnInterval;
            int open = 0;
            foreach (Animal a in animals) if (!a.reef) open++;
            if (open < maxOpenWater && openWater.Count > 0) TrySpawn(false);
            if (animals.Count - open < maxReef && reef.Count > 0) TrySpawn(true);
        }

        float dt = Time.deltaTime;
        for (int i = animals.Count - 1; i >= 0; i--)
        {
            Animal a = animals[i];
            if (a.t == null) { animals.RemoveAt(i); continue; }
            Vector3 flat = a.t.position - sharkT.position;
            flat.y = 0f;
            if (flat.magnitude > despawnDistance) { Destroy(a.t.gameObject); animals.RemoveAt(i); continue; }
            Swim(a, dt);
        }
    }

    private void TrySpawn(bool isReef)
    {
        List<GameObject> pool = isReef ? reef : openWater;
        GameObject prefab = pool[Random.Range(0, pool.Count)];
        MarineLifeCatalog.TryGet(prefab, out MarineLifeCatalog.Info info);

        for (int attempt = 0; attempt < 6; attempt++)
        {
            Vector3 dir = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f) * Vector3.forward;
            Vector3 pos = sharkT.position + dir * Random.Range(spawnDistance.x, spawnDistance.y);
            float floor = SeabedY(pos);
            if (isReef)
            {
                // Only over shallow seabed: reefs grow where sunlight reaches.
                if (floor < reefMinSeabedY || floor > OceanZones.SurfaceY - 3f) continue;
                pos.y = Mathf.Min(floor + Random.Range(0.8f, 3f) + info.size * 0.3f, OceanZones.SurfaceY - 2f);
            }
            else
            {
                float low = Mathf.Max(SunlitTopOfTwilight + 3f, floor + 4f);
                float high = OceanZones.SurfaceY - 6f;
                if (low >= high) continue;
                pos.y = Random.Range(low, high);
            }
            Spawn(prefab, info, pos, isReef);
            return;
        }
    }

    private void Spawn(GameObject prefab, MarineLifeCatalog.Info info, Vector3 pos, bool isReef)
    {
        float yaw = Random.Range(0f, 360f);
        GameObject go = Instantiate(prefab, pos, Quaternion.Euler(0f, yaw, 0f), parent);
        go.name = prefab.name;
        MarineLifeCatalog.RemovePackScripts(go);
        foreach (Collider c in go.GetComponentsInChildren<Collider>()) c.enabled = false;
        foreach (Rigidbody rb in go.GetComponentsInChildren<Rigidbody>()) rb.isKinematic = true;
        float length = MeshMeasure.Length(go);
        float size = Mathf.Max(0.3f, info.size);
        if (length > 0.01f) go.transform.localScale *= sharkLength * size / length;

        animals.Add(new Animal
        {
            t = go.transform, reef = isReef, size = size,
            speed = info.speed * Random.Range(0.8f, 1.2f),
            yaw = yaw, targetYaw = yaw, turnTimer = Random.Range(2f, 6f),
        });
    }

    /// <summary>Slow wandering: gentle turns, staying in its band (reef: near the seabed; open water: sunlit zone).</summary>
    private void Swim(Animal a, float dt)
    {
        a.turnTimer -= dt;
        if (a.turnTimer <= 0f)
        {
            a.turnTimer = Random.Range(3f, 8f);
            a.targetYaw = a.yaw + Random.Range(-70f, 70f);
        }
        a.yaw = Mathf.MoveTowardsAngle(a.yaw, a.targetYaw, 18f * dt);

        Vector3 p = a.t.position;
        Vector3 forward = Quaternion.Euler(0f, a.yaw, 0f) * Vector3.forward;
        Vector3 next = p + forward * a.speed * dt;

        float floor = SeabedY(next);
        float low, high;
        if (a.reef) { low = floor + 0.6f; high = floor + 2.5f + a.size * 0.6f; }
        else { low = Mathf.Max(SunlitTopOfTwilight + 2f, floor + 3f); high = OceanZones.SurfaceY - 4f; }

        // Drift back into the band; if the seabed rises into the way (or a reef ends), turn around.
        if (next.y < low) next.y = Mathf.MoveTowards(next.y, low, 1.5f * dt + (low - next.y) * dt);
        else if (next.y > high) next.y = Mathf.MoveTowards(next.y, high, 0.6f * dt);
        if ((a.reef && floor < reefMinSeabedY - 2f) || (!a.reef && floor > low - 3f))
            a.targetYaw = a.yaw + 180f;

        a.t.SetPositionAndRotation(next, Quaternion.Euler(0f, a.yaw, 0f));
    }

    private static float SeabedY(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain != null ? terrain.SampleHeight(p) + terrain.transform.position.y : OceanZones.SeabedY;
    }

    private void ClearAll()
    {
        foreach (Animal a in animals) if (a.t != null) Destroy(a.t.gameObject);
        animals.Clear();
    }
}
