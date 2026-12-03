using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Transforms the deep Midnight Zone seabed into a dramatic, hazardous abyssal landscape matching
/// the challenge of the Twilight Zone:
///   1. Underwater Brine Pools ("Jacuzzi of Despair") — dense hypersaline, oxygen-free lakes pooling
///      in seabed valleys with sculpted salt-crust crater rims and eerie halocline shimmer.
///   2. Underwater Brine Waterfalls — dense hypersaline cascades pouring down steep seabed cliffs,
///      dragging swimmers downward with heavy gravity currents and osmotic shock.
///   3. Erupting Cold-Seep / Sulfide Chimneys — sculpted abyssal chimneys that telegraph with a
///      bright warning glow before venting tall toxic plumes into the mid-Midnight water column.
///   4. Abyssal Basalt Formations — dark volcanic rock spires &amp; mineral outcrops giving the deep
///      floor rich 3D terrain landmarks and stealth cover.
///
/// Automatically added by GameManager; requires no manual scene setup.
/// </summary>
public class DeepSeaHazards : MonoBehaviour
{
    [Header("Seabed Hazard Density")]
    [SerializeField, Min(0)] private int brinePoolCount = 14;
    [SerializeField, Min(0)] private int brineWaterfallCount = 10;
    [SerializeField, Min(0)] private int coldSeepCount = 18;
    [SerializeField, Min(0)] private int abyssalSpireCount = 28;

    [Header("Hazard Tuning")]
    [SerializeField] private float waterfallDownwardPull = 6.2f;
    [SerializeField] private float seepDormantSeconds = 5.5f;
    [SerializeField] private float seepWarningSeconds = 2.2f;
    [SerializeField] private float seepEruptSeconds = 3.8f;

    private class BrinePool
    {
        public Vector3 center;
        public float radius;
        public float surfaceY;
    }

    private class BrineWaterfall
    {
        public Vector3 crest;
        public Vector3 plunge;
        public Vector3 mid;
        public Vector3 flowDir;
        public float width;
        public float length;
    }

    private class ColdSeep
    {
        public Vector3 basePos;
        public float plumeHeight;
        public float plumeRadius;
        public float cycleOffset;
        public ParticleSystem plumeFx;
        public ParticleSystem.EmissionModule emission;
        public Light glow;
        public bool erupting;
        public bool warning;
    }

    private GameManager gm;
    private SharkRise shark;
    private Transform sharkT;
    private Transform root;
    private Rect bounds;

    private readonly List<BrinePool> pools = new List<BrinePool>();
    private readonly List<BrineWaterfall> waterfalls = new List<BrineWaterfall>();
    private readonly List<ColdSeep> seeps = new List<ColdSeep>();
    private readonly List<Transform> solidRocks = new List<Transform>();

    private Material poolMat, waterfallMat, rockMat, crustMat, particleMat, carcassMat, eelMat;
    private Mesh poolDiscMesh, rockMesh, chimneyMesh, preservedFishMesh, preservedEelMesh;
    private readonly List<Mesh> runtimeMeshes = new List<Mesh>();
    private bool built;
    private Light[] allLights;
    private ParticleSystem[] allParticles;
    private Renderer[] allParticleRenderers;
    private float nextFxCullTime;

    /// <summary>True for a moment right when the player is pushed by a brine waterfall current.</summary>
    public bool InBrineCurrent { get; private set; }

    /// <summary>Reports nearby seabed hazard positions (brine pools, waterfalls, active cold seeps) for the sonar radar.</summary>
    public void GetHazardPositions(List<Vector3> into)
    {
        for (int i = 0; i < pools.Count; i++)
            into.Add(new Vector3(pools[i].center.x, pools[i].surfaceY, pools[i].center.z));

        for (int i = 0; i < waterfalls.Count; i++)
        {
            into.Add(waterfalls[i].mid);
            into.Add(waterfalls[i].plunge);
        }

        for (int i = 0; i < seeps.Count; i++)
        {
            if (seeps[i].erupting || seeps[i].warning)
                into.Add(seeps[i].basePos + Vector3.up * (seeps[i].plumeHeight * 0.45f));
        }
    }

    /// <summary>Returns Cold-Seep Chimney positions for risk-reward deep-sea oasis foraging.</summary>
    public void GetOasisAnchors(List<Vector3> into)
    {
        for (int i = 0; i < seeps.Count; i++)
            into.Add(seeps[i].basePos);
    }

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }
        shark = gm.Shark;
        sharkT = shark.transform;
        bounds = OceanHabitat.BoundsFor(shark);
        BuildDeepSeaLandscape();
    }

    private void OnDestroy()
    {
        foreach (Transform t in solidRocks)
            if (t != null) OceanEcosystem.UnregisterSolidBody(t);
        solidRocks.Clear();
        if (root != null) Destroy(root.gameObject);
        if (poolDiscMesh != null) Destroy(poolDiscMesh);
        if (rockMesh != null) Destroy(rockMesh);
        if (chimneyMesh != null) Destroy(chimneyMesh);
        if (preservedFishMesh != null) Destroy(preservedFishMesh);
        if (preservedEelMesh != null) Destroy(preservedEelMesh);
        for (int i = 0; i < runtimeMeshes.Count; i++)
            if (runtimeMeshes[i] != null) Destroy(runtimeMeshes[i]);
        runtimeMeshes.Clear();
        if (rockMat != null) Destroy(rockMat);
        if (crustMat != null) Destroy(crustMat);
        if (carcassMat != null) Destroy(carcassMat);
        if (eelMat != null) Destroy(eelMat);
        if (particleMat != null) Destroy(particleMat);
    }

    private void BuildDeepSeaLandscape()
    {
        if (built) return;
        built = true;

        root = new GameObject("Deep Sea Hazards & Formations").transform;
        EnsureAssets();

        // Deterministic seed so the abyssal geography feels like a crafted real ocean floor every run.
        var rng = new System.Random(330107);
        Vector3 safeStart = sharkT != null ? sharkT.position : new Vector3(bounds.center.x, 20f, bounds.center.y);
        float midnightTop = OceanZones.MidnightTopY;

        BuildBrinePools(rng, safeStart, midnightTop);
        BuildBrineWaterfalls(rng, safeStart, midnightTop);
        BuildColdSeeps(rng, safeStart, midnightTop);
        BuildAbyssalSpires(rng, safeStart, midnightTop);

        allLights = root.GetComponentsInChildren<Light>(true);
        allParticles = root.GetComponentsInChildren<ParticleSystem>(true);
        allParticleRenderers = new Renderer[allParticles.Length];
        for (int i = 0; i < allParticles.Length; i++)
            allParticleRenderers[i] = allParticles[i] != null ? allParticles[i].GetComponent<Renderer>() : null;
    }

    // ------------------------------------------------------------------ 1. Brine Pools
    private void BuildBrinePools(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        // Sample candidate low valleys across the seabed; place 2 near the start (~75-150 m) so visitors see them early.
        var candidates = new List<(Vector3 pos, float flatness, float distToStart)>();
        for (int i = 0; i < 420; i++)
        {
            float x = Mathf.Lerp(bounds.xMin + 35f, bounds.xMax - 35f, (float)rng.NextDouble());
            float z = Mathf.Lerp(bounds.yMin + 35f, bounds.yMax - 35f, (float)rng.NextDouble());
            Vector3 p = new Vector3(x, 0f, z);
            float h = OceanHabitat.SeabedAt(p);
            if (h > midnightTop - 10f) continue;

            float dStart = Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z));
            if (dStart < 45f) continue;

            // Measure local relief around a 14 m disc; flatter basins make natural pooling lakes.
            float maxDiff = 0f;
            float maxRim = h;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * 0.25f;
                float rh = OceanHabitat.SeabedAt(new Vector3(x + Mathf.Cos(a) * 14f, 0f, z + Mathf.Sin(a) * 14f));
                maxDiff = Mathf.Max(maxDiff, Mathf.Abs(rh - h));
                maxRim = Mathf.Max(maxRim, rh);
            }
            if (maxDiff > 5.5f) continue;
            p.y = h;
            candidates.Add((p, maxDiff, dStart));
        }

        // Prefer lower, flatter valleys first; guarantee a couple within discoverable distance of start.
        candidates.Sort((a, b) => (a.pos.y * 0.6f + a.flatness).CompareTo(b.pos.y * 0.6f + b.flatness));

        int nearPlaced = 0;
        for (int pass = 0; pass < 2 && pools.Count < brinePoolCount; pass++)
        {
            for (int i = 0; i < candidates.Count && pools.Count < brinePoolCount; i++)
            {
                var c = candidates[i];
                if (pass == 0 && (c.distToStart > 160f || nearPlaced >= 2)) continue;
                if (!ClearOfExistingPools(c.pos, 85f)) continue;

                float radius = Mathf.Lerp(13f, 21f, (float)rng.NextDouble());
                CreateBrinePool(c.pos, radius, rng);
                if (pass == 0) nearPlaced++;
            }
        }
    }

    private bool ClearOfExistingPools(Vector3 p, float minDist)
    {
        float d2 = minDist * minDist;
        for (int i = 0; i < pools.Count; i++)
        {
            float dx = pools[i].center.x - p.x;
            float dz = pools[i].center.z - p.z;
            if (dx * dx + dz * dz < d2) return false;
        }
        return true;
    }

    private void CreateBrinePool(Vector3 center, float radius, System.Random rng)
    {
        // Compute pool surface height slightly above the basin floor so the mirror lake sits cleanly across the valley.
        float rimAvg = center.y;
        for (int k = 0; k < 8; k++)
        {
            float a = k * Mathf.PI * 0.25f;
            rimAvg += OceanHabitat.SeabedAt(new Vector3(center.x + Mathf.Cos(a) * radius * 0.7f, 0f, center.z + Mathf.Sin(a) * radius * 0.7f));
        }
        rimAvg /= 9f;
        float surfaceY = Mathf.Max(center.y + 0.9f, rimAvg + 0.65f);

        var holder = new GameObject($"Brine Pool ({pools.Count + 1})").transform;
        holder.SetParent(root, false);
        holder.position = new Vector3(center.x, surfaceY, center.z);

        // Mirror-like animated halocline surface mesh
        var surfaceGo = new GameObject("Halocline Surface");
        surfaceGo.transform.SetParent(holder, false);
        surfaceGo.transform.localScale = new Vector3(radius, 1f, radius);
        surfaceGo.AddComponent<MeshFilter>().sharedMesh = poolDiscMesh;
        var mr = surfaceGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = poolMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // Sculpted real 2K photogrammetry basalt/mineral boulders ringing the brine lake naturally
        GameObject photoRockPrefab = Resources.Load<GameObject>("PhotogrammetryRockPrefab");
        Mesh rimMesh = rockMesh;
        Material rimMat = rockMat;
        bool usingPhotoRim = false;
        if (photoRockPrefab != null)
        {
            MeshFilter pmf = photoRockPrefab.GetComponentInChildren<MeshFilter>();
            MeshRenderer pmr = photoRockPrefab.GetComponentInChildren<MeshRenderer>();
            if (pmf != null && pmf.sharedMesh != null && pmr != null && pmr.sharedMaterial != null)
            {
                rimMesh = pmf.sharedMesh;
                rimMat = pmr.sharedMaterial;
                usingPhotoRim = true;
            }
        }

        int rockCount = 10;
        for (int i = 0; i < rockCount; i++)
        {
            float a = (i / (float)rockCount) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.28f;
            float dist = radius * Mathf.Lerp(0.90f, 1.08f, (float)rng.NextDouble());
            float rx = center.x + Mathf.Cos(a) * dist;
            float rz = center.z + Mathf.Sin(a) * dist;
            float ry = OceanHabitat.SeabedAt(new Vector3(rx, 0f, rz));
            float s = Mathf.Lerp(2.0f, 4.2f, (float)rng.NextDouble());

            var rock = new GameObject("Salt Crust Rim");
            rock.transform.SetParent(holder, false);
            rock.transform.position = new Vector3(rx, ry - s * (usingPhotoRim ? 0.18f : -0.15f), rz);
            rock.transform.rotation = Quaternion.Euler(
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()),
                (float)rng.NextDouble() * 360f,
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()));
            rock.transform.localScale = usingPhotoRim
                ? new Vector3(s * 1.15f, s * 0.78f, s * 1.05f)
                : new Vector3(s * 1.4f, s * 0.65f, s * 1.15f);
            rock.AddComponent<MeshFilter>().sharedMesh = rimMesh;
            var rmr = rock.AddComponent<MeshRenderer>();
            rmr.sharedMaterial = usingPhotoRim ? rimMat : (i % 2 == 0 ? crustMat : rockMat);
            rmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OceanEcosystem.RegisterSolidSphere(rock.transform, s * 0.85f);
            solidRocks.Add(rock.transform);
        }

        // Subtle pale ice-silver reflection light so the nearly-invisible glassy brine mirror & pickled
        // shoreline carcasses catch the player's eye naturally without glowing neon
        var lightGo = new GameObject("Brine Glow");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.localPosition = Vector3.up * 2.8f;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.46f, 0.72f, 0.78f);
        light.range = radius * 1.6f;
        light.intensity = 1.15f;
        light.shadows = LightShadows.None;

        // Real deep-sea brine pool signature: un-decomposed "pickled" fish & cutthroat eel carcasses
        // preserved intact along the anoxic, hypersaline shoreline (cannot rot because no bacteria survive!)
        ScatterPreservedCarcasses(holder, center, radius, surfaceY, count: 14, rng);

        // Delicate wispy anoxic haze creeping just above the dense halocline mirror
        CreateMistEmitter(holder, "Brine Mist", Vector3.up * 0.15f, radius * 0.65f,
                          new Color(0.32f, 0.56f, 0.62f, 0.18f), rate: 6f, speedY: 0.45f, life: 5.2f, size: 2.0f);

        pools.Add(new BrinePool { center = center, radius = radius, surfaceY = surfaceY });
    }

    // ------------------------------------------------------------------ 2. Underwater Brine Waterfalls
    private void BuildBrineWaterfalls(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        var slopes = new List<(Vector3 crest, Vector3 plunge, float drop, float distToStart)>();

        for (int i = 0; i < 650; i++)
        {
            float x = Mathf.Lerp(bounds.xMin + 40f, bounds.xMax - 40f, (float)rng.NextDouble());
            float z = Mathf.Lerp(bounds.yMin + 40f, bounds.yMax - 40f, (float)rng.NextDouble());
            float hTop = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (hTop < 11f || hTop > midnightTop + 14f) continue;

            float dStart = Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z));
            if (dStart < 45f) continue;

            // Find steepest downhill direction across 22 m horizontal run.
            float bestDrop = 0f;
            Vector3 bestPlunge = Vector3.zero;
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * 0.25f;
                float bx = x + Mathf.Cos(a) * 22f;
                float bz = z + Mathf.Sin(a) * 22f;
                if (bx < bounds.xMin + 15f || bx > bounds.xMax - 15f || bz < bounds.yMin + 15f || bz > bounds.yMax - 15f) continue;
                float hBot = OceanHabitat.SeabedAt(new Vector3(bx, 0f, bz));
                float drop = hTop - hBot;
                if (drop > bestDrop && hBot < midnightTop - 6f)
                {
                    bestDrop = drop;
                    bestPlunge = new Vector3(bx, hBot, bz);
                }
            }
            if (bestDrop >= 8.5f)
                slopes.Add((new Vector3(x, hTop, z), bestPlunge, bestDrop, dStart));
        }

        // Steepest dramatic cliffs first, while ensuring 2 waterfalls sit within ~70-180 m of start.
        slopes.Sort((a, b) => b.drop.CompareTo(a.drop));

        int nearPlaced = 0;
        for (int pass = 0; pass < 2 && waterfalls.Count < brineWaterfallCount; pass++)
        {
            for (int i = 0; i < slopes.Count && waterfalls.Count < brineWaterfallCount; i++)
            {
                var s = slopes[i];
                if (pass == 0 && (s.distToStart > 180f || nearPlaced >= 2)) continue;
                if (!ClearOfWaterfalls(s.crest, 90f)) continue;

                float width = Mathf.Lerp(8.5f, 13.5f, (float)rng.NextDouble());
                CreateBrineWaterfall(s.crest, s.plunge, width);
                if (pass == 0) nearPlaced++;
            }
        }
    }

    private bool ClearOfWaterfalls(Vector3 crest, float minDist)
    {
        float d2 = minDist * minDist;
        for (int i = 0; i < waterfalls.Count; i++)
        {
            float dx = waterfalls[i].crest.x - crest.x;
            float dz = waterfalls[i].crest.z - crest.z;
            if (dx * dx + dz * dz < d2) return false;
        }
        return true;
    }

    private void CreateBrineWaterfall(Vector3 crest, Vector3 plunge, float width)
    {
        var holder = new GameObject($"Underwater Brine Waterfall ({waterfalls.Count + 1})").transform;
        holder.SetParent(root, false);

        Vector3 horiz = new Vector3(plunge.x - crest.x, 0f, plunge.z - crest.z);
        float horizLen = horiz.magnitude;
        Vector3 forward = horizLen > 0.01f ? horiz / horizLen : Vector3.forward;
        Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;

        // Build a high-resolution terrain-hugging curved brine cascade mesh (smoothly follows cliff contours).
        const int rows = 24;
        const int cols = 14;
        var verts = new Vector3[(rows + 1) * (cols + 1)];
        var norms = new Vector3[(rows + 1) * (cols + 1)];
        var uvs = new Vector2[(rows + 1) * (cols + 1)];
        var tris = new int[rows * cols * 6];

        for (int r = 0; r <= rows; r++)
        {
            float v = r / (float)rows;
            Vector3 spine = Vector3.Lerp(crest, plunge, v);
            float rowWidth = width * Mathf.Lerp(0.68f, 1.45f, Mathf.Pow(v, 0.85f));
            // Gentle curved arch over the cliff lip, tapering cleanly back down into the seabed at the base
            float archLift = Mathf.Sin(v * Mathf.PI) * 1.15f;

            for (int c = 0; c <= cols; c++)
            {
                float u = c / (float)cols;
                float edgeTaper = Mathf.Sin(u * Mathf.PI); // hugs terrain tightly at left/right edges
                Vector3 wp = spine + right * ((u - 0.5f) * rowWidth);
                float groundY = OceanHabitat.SeabedAt(wp);
                float linearY = Mathf.Lerp(crest.y, plunge.y, v);
                wp.y = Mathf.Max(groundY + 0.35f + 0.45f * edgeTaper, linearY + archLift * 0.35f * edgeTaper);

                int idx = r * (cols + 1) + c;
                verts[idx] = wp;
                norms[idx] = (Vector3.up + forward * 0.65f).normalized;
                uvs[idx] = new Vector2(u, v);
            }
        }

        int ti = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                int a = r * (cols + 1) + c;
                int b = a + 1;
                int d = a + (cols + 1);
                int e = d + 1;
                tris[ti++] = a; tris[ti++] = d; tris[ti++] = b;
                tris[ti++] = b; tris[ti++] = d; tris[ti++] = e;
            }
        }

        var mesh = new Mesh { name = "BrineWaterfallRibbon" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        runtimeMeshes.Add(mesh);

        var sheetGo = new GameObject("Cascade Sheet");
        sheetGo.transform.SetParent(holder, false);
        sheetGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = sheetGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = waterfallMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // Terrain-hugging plunge apron (conforms to the seabed slope so it NEVER floats like a flat pancake!)
        var plungePool = new GameObject("Plunge Pool");
        plungePool.transform.SetParent(holder, false);
        Mesh plungeMesh = BuildConformingPoolMesh(plunge, width * 0.92f, 24, 5);
        runtimeMeshes.Add(plungeMesh);
        plungePool.AddComponent<MeshFilter>().sharedMesh = plungeMesh;
        var pmr = plungePool.AddComponent<MeshRenderer>();
        pmr.sharedMaterial = poolMat;
        pmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pmr.receiveShadows = false;

        // Pickled shoreline carcasses at the plunge base so players recognize the lethal anoxic brine immediately
        ScatterPreservedCarcasses(holder, plunge, width * 0.85f, plunge.y + 0.45f, count: 6, new System.Random((int)(plunge.x * 13 + plunge.z * 7)));

        // Subtle cool silvery halocline illumination along the density cataract
        Vector3 mid = Vector3.Lerp(crest, plunge, 0.5f) + Vector3.up * 2.0f;
        var lightGo = new GameObject("Waterfall Glow");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.position = mid;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.40f, 0.70f, 0.78f);
        light.range = 22f;
        light.intensity = 1.35f;
        light.shadows = LightShadows.None;

        // Billowing volumetric mist at the plunge base + cascading brine density cloud particles from crest
        CreateMistEmitter(holder, "Plunge Mist", plunge + Vector3.up * 0.8f, width * 0.52f,
                          new Color(0.38f, 0.64f, 0.70f, 0.26f), rate: 14f, speedY: 1.05f, life: 4.0f, size: 2.6f);
        CreateCascadeParticles(holder, crest + Vector3.up * 0.8f, (plunge - crest).normalized, width * 0.40f);

        waterfalls.Add(new BrineWaterfall
        {
            crest = crest,
            plunge = plunge,
            mid = mid,
            flowDir = (plunge - crest).normalized,
            width = width,
            length = Vector3.Distance(crest, plunge)
        });
    }

    // ------------------------------------------------------------------ 3. Erupting Cold-Seep Chimneys
    private void BuildColdSeeps(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        for (int attempt = 0; attempt < 320 && seeps.Count < coldSeepCount; attempt++)
        {
            float x = Mathf.Lerp(bounds.xMin + 30f, bounds.xMax - 30f, (float)rng.NextDouble());
            float z = Mathf.Lerp(bounds.yMin + 30f, bounds.yMax - 30f, (float)rng.NextDouble());
            float y = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (y > midnightTop - 12f) continue;

            Vector3 pos = new Vector3(x, y, z);
            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 38f) continue;

            bool tooClose = false;
            for (int i = 0; i < seeps.Count; i++)
                if ((seeps[i].basePos - pos).sqrMagnitude < 55f * 55f) { tooClose = true; break; }
            if (tooClose) continue;

            var holder = new GameObject($"Cold Seep Chimney ({seeps.Count + 1})").transform;
            holder.SetParent(root, false);
            holder.position = pos;

            float chimneyH = Mathf.Lerp(3.2f, 5.8f, (float)rng.NextDouble());
            var chimney = new GameObject("Vent Chimney");
            chimney.transform.SetParent(holder, false);
            chimney.transform.localPosition = Vector3.down * 1.0f;
            chimney.transform.localScale = new Vector3(chimneyH * 0.48f, chimneyH + 1.0f, chimneyH * 0.48f);
            chimney.AddComponent<MeshFilter>().sharedMesh = chimneyMesh;
            var cmr = chimney.AddComponent<MeshRenderer>();
            cmr.sharedMaterial = rockMat;
            cmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OceanEcosystem.RegisterSolidVerticalCapsule(chimney.transform, 0f, chimneyH, chimneyH * 0.48f, chimneyH * 0.14f);
            solidRocks.Add(chimney.transform);

            var lightGo = new GameObject("Seep Glow");
            lightGo.transform.SetParent(holder, false);
            lightGo.transform.localPosition = Vector3.up * (chimneyH + 0.6f);
            Light glow = lightGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(0.58f, 0.38f, 1.0f); // violet-teal cold-seep sulfide glow
            glow.range = 18f;
            glow.intensity = 0.6f;
            glow.shadows = LightShadows.None;

            float plumeH = Mathf.Min(26f, Mathf.Max(15f, midnightTop - y - 2f));
            ParticleSystem ps = CreateMistEmitter(holder, "Sulfide Plume", Vector3.up * chimneyH, 1.1f,
                                                  new Color(0.62f, 0.48f, 1.0f, 0.46f), rate: 3f, speedY: 6.8f, life: plumeH / 6.8f, size: 2.3f);

            seeps.Add(new ColdSeep
            {
                basePos = pos + Vector3.up * chimneyH,
                plumeHeight = plumeH,
                plumeRadius = 3.6f,
                cycleOffset = (float)rng.NextDouble() * (seepDormantSeconds + seepWarningSeconds + seepEruptSeconds),
                plumeFx = ps,
                emission = ps.emission,
                glow = glow
            });
        }
    }

    // ------------------------------------------------------------------ 4. Abyssal Basalt Formations
    private void BuildAbyssalSpires(System.Random rng, Vector3 safeStart, float midnightTop)
    {
        int placed = 0;
        for (int attempt = 0; attempt < 300 && placed < abyssalSpireCount; attempt++)
        {
            float x = Mathf.Lerp(bounds.xMin + 28f, bounds.xMax - 28f, (float)rng.NextDouble());
            float z = Mathf.Lerp(bounds.yMin + 28f, bounds.yMax - 28f, (float)rng.NextDouble());
            float y = OceanHabitat.SeabedAt(new Vector3(x, 0f, z));
            if (y > midnightTop - 8f) continue;
            if (Vector2.Distance(new Vector2(x, z), new Vector2(safeStart.x, safeStart.z)) < 36f) continue;

            float h = Mathf.Lerp(7.5f, 19.5f, (float)rng.NextDouble());
            float w = h * Mathf.Lerp(0.32f, 0.55f, (float)rng.NextDouble());

            var spire = new GameObject("Abyssal Basalt Spire");
            spire.transform.SetParent(root, false);
            spire.transform.position = new Vector3(x, y - 2.2f, z);
            spire.transform.rotation = Quaternion.Euler(
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()),
                (float)rng.NextDouble() * 360f,
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()));
            spire.transform.localScale = new Vector3(w, h, w * Mathf.Lerp(0.8f, 1.25f, (float)rng.NextDouble()));
            spire.AddComponent<MeshFilter>().sharedMesh = chimneyMesh;
            var smr = spire.AddComponent<MeshRenderer>();
            smr.sharedMaterial = rockMat;
            smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            OceanEcosystem.RegisterSolidVerticalCapsule(spire.transform, 0f, h, w * 1.05f, w * 0.28f);
            solidRocks.Add(spire.transform);
            placed++;
        }
    }

    // ------------------------------------------------------------------ Runtime Hazard Physics
    private void Update()
    {
        InBrineCurrent = false;
        if (gm == null || shark == null || sharkT == null) return;
        GameState state = gm.CurrentState;
        bool swimming = state == GameState.Rise || state == GameState.Eat || state == GameState.Return || state == GameState.Day;
        if (!swimming || OceanEcosystem.WorldFrozen) return;

        Vector3 sp = sharkT.position;
        float dt = Time.deltaTime;
        float cycleLen = seepDormantSeconds + seepWarningSeconds + seepEruptSeconds;

        // Cull distant deep-sea point lights (~42) and particle emitters beyond underwater fog for 120 FPS.
        if (Time.time >= nextFxCullTime)
        {
            nextFxCullTime = Time.time + 0.25f;
            const float lightDistSq = 66f * 66f;
            const float fxDistSq = 74f * 74f;
            if (allLights != null)
            {
                for (int i = 0; i < allLights.Length; i++)
                {
                    Light l = allLights[i];
                    if (l == null) continue;
                    bool on = (l.transform.position - sp).sqrMagnitude <= lightDistSq;
                    if (l.enabled != on) l.enabled = on;
                }
            }
            if (allParticles != null)
            {
                for (int i = 0; i < allParticles.Length; i++)
                {
                    ParticleSystem ps = allParticles[i];
                    if (ps == null) continue;
                    bool on = (ps.transform.position - sp).sqrMagnitude <= fxDistSq;
                    if (allParticleRenderers[i] != null && allParticleRenderers[i].enabled != on)
                        allParticleRenderers[i].enabled = on;
                    if (on) { if (!ps.isPlaying) ps.Play(true); }
                    else { if (ps.isPlaying) ps.Pause(true); }
                }
            }
        }

        // 1. Brine Pools (osmotic + anoxic shock when dipping beneath the halocline surface)
        for (int i = 0; i < pools.Count; i++)
        {
            BrinePool pool = pools[i];
            if (sp.y > pool.surfaceY + 2.5f) continue;
            float dx = sp.x - pool.center.x;
            float dz = sp.z - pool.center.z;
            float r = pool.radius * 0.92f;
            if (dx * dx + dz * dz <= r * r && sp.y <= pool.surfaceY + 0.55f)
            {
                // Dense hypersaline bounce pushes the lantern shark back up off the halocline!
                sharkT.position += Vector3.up * (4.2f * dt);
                shark.Hit(new Vector3(sp.x, pool.surfaceY - 2f, sp.z), "brine");
            }
        }

        // 2. Underwater Brine Waterfalls (heavy downward hypersaline gravity current + toxic shock)
        for (int i = 0; i < waterfalls.Count; i++)
        {
            BrineWaterfall wf = waterfalls[i];
            Vector3 ab = wf.plunge - wf.crest;
            float abSqr = ab.sqrMagnitude;
            if (abSqr < 0.01f) continue;
            float proj = Mathf.Clamp01(Vector3.Dot(sp - wf.crest, ab) / abSqr);
            Vector3 closest = wf.crest + ab * proj;
            float hitR = wf.width * 0.52f;
            if ((sp - closest).sqrMagnitude <= hitR * hitR)
            {
                InBrineCurrent = true;
                // Heavy dense salt water drags the shark down along the waterfall slope!
                sharkT.position += (wf.flowDir * 0.55f + Vector3.down * 0.75f).normalized * (waterfallDownwardPull * dt);
                shark.Hit(closest, "brine");
            }
        }

        // 3. Erupting Cold-Seep / Sulfide Chimneys (telegraphed warning -> tall mid-Midnight toxic plume)
        float now = Time.time;
        for (int i = 0; i < seeps.Count; i++)
        {
            ColdSeep seep = seeps[i];
            float phase = Mathf.Repeat(now + seep.cycleOffset, cycleLen);
            seep.warning = phase >= seepDormantSeconds && phase < seepDormantSeconds + seepWarningSeconds;
            seep.erupting = phase >= seepDormantSeconds + seepWarningSeconds;

            if (seep.glow != null)
            {
                if (seep.erupting)
                {
                    seep.glow.color = new Color(0.75f, 0.35f, 1.0f);
                    seep.glow.intensity = 4.2f + 1.1f * Mathf.Sin(now * 14f);
                }
                else if (seep.warning)
                {
                    seep.glow.color = new Color(0.28f, 0.96f, 0.88f);
                    seep.glow.intensity = 2.4f + 1.4f * Mathf.Sin(now * 18f);
                }
                else
                {
                    seep.glow.color = new Color(0.42f, 0.30f, 0.78f);
                    seep.glow.intensity = 0.55f;
                }
            }

            if (seep.plumeFx != null)
                seep.emission.rateOverTime = seep.erupting ? 26f : seep.warning ? 10f : 2.2f;

            if (seep.erupting)
            {
                float dy = sp.y - seep.basePos.y;
                if (dy >= -1f && dy <= seep.plumeHeight)
                {
                    float dx = sp.x - seep.basePos.x;
                    float dz = sp.z - seep.basePos.z;
                    float r = seep.plumeRadius * Mathf.Lerp(0.85f, 1.35f, Mathf.Clamp01(dy / seep.plumeHeight));
                    if (dx * dx + dz * dz <= r * r)
                        shark.Hit(new Vector3(seep.basePos.x, sp.y, seep.basePos.z), "brine");
                }
            }
        }
    }

    // ------------------------------------------------------------------ Procedural Assets
    private void EnsureAssets()
    {
        poolMat = Resources.Load<Material>("BrinePool");
        if (poolMat == null)
        {
            Shader s = Shader.Find("SwitchShark/Brine Hazard") ?? Shader.Find("Universal Render Pipeline/Unlit");
            poolMat = new Material(s) { name = "BrinePoolRuntime" };
        }

        waterfallMat = Resources.Load<Material>("BrineWaterfall");
        if (waterfallMat == null)
        {
            Shader s = Shader.Find("SwitchShark/Brine Hazard") ?? Shader.Find("Universal Render Pipeline/Unlit");
            waterfallMat = new Material(s) { name = "BrineWaterfallRuntime" };
            if (waterfallMat.HasProperty("_IsWaterfall")) waterfallMat.SetFloat("_IsWaterfall", 1f);
        }

        Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        // Use real 2K photogrammetry volcanic basalt PBR material on chimneys & spires instead of flat near-black!
        Material photoBasalt = Resources.Load<Material>("UnderwaterRockArch");
        if (photoBasalt != null)
        {
            rockMat = new Material(photoBasalt) { name = "AbyssalBasaltRock" };
            if (rockMat.HasProperty("_BaseColor")) rockMat.SetColor("_BaseColor", new Color(0.56f, 0.62f, 0.68f, 1f));
            if (rockMat.HasProperty("_Smoothness")) rockMat.SetFloat("_Smoothness", 0.24f);
            if (rockMat.HasProperty("_BumpScale")) rockMat.SetFloat("_BumpScale", 1.35f);
        }
        else
        {
            rockMat = new Material(lit) { name = "AbyssalBasaltRock" };
            if (rockMat.HasProperty("_BaseColor")) rockMat.SetColor("_BaseColor", new Color(0.32f, 0.37f, 0.42f, 1f));
            if (rockMat.HasProperty("_Smoothness")) rockMat.SetFloat("_Smoothness", 0.22f);
        }

        crustMat = new Material(lit) { name = "SaltCrustRim" };
        if (crustMat.HasProperty("_BaseColor")) crustMat.SetColor("_BaseColor", new Color(0.42f, 0.46f, 0.45f, 1f));
        if (crustMat.HasProperty("_Smoothness")) crustMat.SetFloat("_Smoothness", 0.22f);

        // Pale waxy brine-preserved fish & coiled cutthroat eel materials (pickled, never rotting!)
        carcassMat = new Material(lit) { name = "PreservedFishCarcass" };
        if (carcassMat.HasProperty("_BaseColor")) carcassMat.SetColor("_BaseColor", new Color(0.72f, 0.76f, 0.74f, 1f));
        if (carcassMat.HasProperty("_Smoothness")) carcassMat.SetFloat("_Smoothness", 0.34f);
        if (carcassMat.HasProperty("_Metallic")) carcassMat.SetFloat("_Metallic", 0f);
        carcassMat.enableInstancing = true;

        eelMat = new Material(lit) { name = "PreservedCutthroatEel" };
        if (eelMat.HasProperty("_BaseColor")) eelMat.SetColor("_BaseColor", new Color(0.54f, 0.58f, 0.60f, 1f));
        if (eelMat.HasProperty("_Smoothness")) eelMat.SetFloat("_Smoothness", 0.38f);
        if (eelMat.HasProperty("_Metallic")) eelMat.SetFloat("_Metallic", 0f);
        eelMat.enableInstancing = true;

        // High-detail 256x256 volumetric billowing smoke & mist shader (baked 3D puff normals + fBM edge wisps + soft-depth fade).
        particleMat = UnderwaterSmokeUtils.CreateVolumetricSmokeMaterial(
            "BrineVolumetricSmokeMat", softFadeDist: 2.4f, turbulence: 0.62f, topLightBoost: 0.78f, rimScatter: 0.52f);

        poolDiscMesh = BuildDiscMesh(28, 4);
        rockMesh = BuildJaggedRockMesh(12, 6, 0.26f, seed: 17);
        chimneyMesh = BuildChimneyMesh(16, 10);
        preservedFishMesh = BuildPreservedFishMesh();
        preservedEelMesh = BuildPreservedEelMesh();
    }

    /// <summary>Scatters intact, un-decomposed "pickled" fish & coiled eels along a brine pool shoreline.</summary>
    private void ScatterPreservedCarcasses(Transform parent, Vector3 center, float radius, float surfaceY, int count, System.Random rng)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = (i / (float)count) * Mathf.PI * 2f + Mathf.Lerp(-0.35f, 0.35f, (float)rng.NextDouble());
            // Most carcasses lie pickled right along the salt-crusted rim & shallow edge of the brine lake
            float dist = radius * Mathf.Lerp(0.45f, 1.06f, (float)rng.NextDouble());
            float cx = center.x + Mathf.Cos(angle) * dist;
            float cz = center.z + Mathf.Sin(angle) * dist;
            float cy = OceanHabitat.SeabedAt(new Vector3(cx, 0f, cz));
            // Rest cleanly on the seabed (some just below the glassy brine surface, some right on the rim!)
            float posY = Mathf.Min(cy + 0.14f, surfaceY + 0.22f);

            bool isEel = (i % 3) == 0;
            var go = new GameObject(isEel ? "Preserved Deep-Sea Eel" : "Preserved Fish Carcass");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(cx, posY, cz);

            float yaw = (float)(rng.NextDouble() * 360.0);
            if (isEel)
            {
                go.transform.rotation = Quaternion.Euler(Mathf.Lerp(-8f, 8f, (float)rng.NextDouble()), yaw, Mathf.Lerp(-8f, 8f, (float)rng.NextDouble()));
                float s = Mathf.Lerp(0.95f, 1.85f, (float)rng.NextDouble());
                go.transform.localScale = new Vector3(s, s * 0.75f, s);
            }
            else
            {
                // Lying sideways / belly-up in osmotic shock — unmistakable un-decomposed fish carcass!
                float rollSide = rng.NextDouble() < 0.5 ? Mathf.Lerp(74f, 106f, (float)rng.NextDouble()) : Mathf.Lerp(-106f, -74f, (float)rng.NextDouble());
                go.transform.rotation = Quaternion.Euler(Mathf.Lerp(-10f, 10f, (float)rng.NextDouble()), yaw, rollSide);
                float len = Mathf.Lerp(0.85f, 1.75f, (float)rng.NextDouble());
                go.transform.localScale = new Vector3(len * 0.85f, len * 0.95f, len);
            }

            go.AddComponent<MeshFilter>().sharedMesh = isEel ? preservedEelMesh : preservedFishMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = isEel ? eelMat : carcassMat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }
    }

    /// <summary>Terrain-conforming brine basin disc so plunge pools hug sloped seabeds cleanly without floating.</summary>
    private static Mesh BuildConformingPoolMesh(Vector3 center, float radius, int segments, int rings)
    {
        var mesh = new Mesh { name = "ConformingBrinePool" };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        float centerY = OceanHabitat.SeabedAt(center) + 0.42f;
        verts.Add(new Vector3(center.x, centerY, center.z));
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int r = 1; r <= rings; r++)
        {
            float frac = r / (float)rings;
            float lift = Mathf.Lerp(0.42f, 0.08f, frac * frac);
            for (int s = 0; s < segments; s++)
            {
                float a = s / (float)segments * Mathf.PI * 2f;
                float ux = Mathf.Cos(a) * frac;
                float uz = Mathf.Sin(a) * frac;
                float wx = center.x + ux * radius;
                float wz = center.z + uz * radius;
                float wy = OceanHabitat.SeabedAt(new Vector3(wx, 0f, wz)) + lift;
                verts.Add(new Vector3(wx, wy, wz));
                uvs.Add(new Vector2(0.5f + ux * 0.5f, 0.5f + uz * 0.5f));
            }
        }

        for (int s = 0; s < segments; s++)
        {
            int next = (s + 1) % segments;
            tris.Add(0); tris.Add(1 + next); tris.Add(1 + s);
        }
        for (int r = 1; r < rings; r++)
        {
            int ringStart = 1 + (r - 1) * segments;
            int nextStart = 1 + r * segments;
            for (int s = 0; s < segments; s++)
            {
                int next = (s + 1) % segments;
                int a = ringStart + s;
                int b = ringStart + next;
                int c = nextStart + s;
                int d = nextStart + next;
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Intact deep-sea fish carcass (tapered fusiform body + forked caudal tail + dorsal/pectoral fins).</summary>
    private static Mesh BuildPreservedFishMesh()
    {
        var mesh = new Mesh { name = "PreservedDeepSeaFish" };
        var verts = new List<Vector3>();
        var tris = new List<int>();

        // Fusiform fish torso along Z (-0.55 tail peduncle .. +0.55 snout)
        const int slices = 10;
        const int rings = 10;
        for (int r = 0; r <= rings; r++)
        {
            float t = r / (float)rings; // 0 = tail base, 1 = nose
            float z = Mathf.Lerp(-0.55f, 0.55f, t);
            float profile = Mathf.Sin(Mathf.Pow(t, 0.72f) * Mathf.PI);
            float rx = 0.03f + profile * 0.14f; // laterally compressed fish flank
            float ry = 0.04f + profile * 0.24f; // taller dorsal-ventral body profile
            for (int s = 0; s <= slices; s++)
            {
                float a = s / (float)slices * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(a) * rx, Mathf.Sin(a) * ry, z));
            }
        }

        int stride = slices + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < slices; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }
        }

        // Helper for thin double-sided fins
        void AddFin(Vector3 p0, Vector3 p1, Vector3 p2)
        {
            int idx = verts.Count;
            verts.Add(p0); verts.Add(p1); verts.Add(p2);
            tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
            tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 1);
        }

        // Forked caudal tail fin
        AddFin(new Vector3(0f, 0f, -0.50f), new Vector3(0f,  0.26f, -0.82f), new Vector3(0f,  0.04f, -0.66f));
        AddFin(new Vector3(0f, 0f, -0.50f), new Vector3(0f, -0.04f, -0.66f), new Vector3(0f, -0.24f, -0.80f));
        // Dorsal fin
        AddFin(new Vector3(0f, 0.19f, 0.16f), new Vector3(0f, 0.36f, -0.06f), new Vector3(0f, 0.16f, -0.24f));
        // Left & right pectoral fins
        AddFin(new Vector3( 0.12f, -0.06f, 0.18f), new Vector3( 0.30f, -0.14f, -0.04f), new Vector3( 0.10f, -0.12f, -0.02f));
        AddFin(new Vector3(-0.12f, -0.06f, 0.18f), new Vector3(-0.30f, -0.14f, -0.04f), new Vector3(-0.10f, -0.12f, -0.02f));

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Coiled, brine-shocked cutthroat eel carcass resting in an S/C-coil along the shoreline.</summary>
    private static Mesh BuildPreservedEelMesh()
    {
        var mesh = new Mesh { name = "PreservedCutthroatEel" };
        var verts = new List<Vector3>();
        var tris = new List<int>();

        const int segs = 22;
        const int sides = 7;
        for (int i = 0; i <= segs; i++)
        {
            float t = i / (float)segs;
            float ang = Mathf.Lerp(-0.3f, 4.4f, t);
            float coilR = Mathf.Lerp(0.32f, 0.56f, t);
            Vector3 center = new Vector3(Mathf.Cos(ang) * coilR, 0.06f + Mathf.Sin(t * Mathf.PI * 2f) * 0.025f, Mathf.Sin(ang) * coilR);
            Vector3 tangent = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang)).normalized;
            Vector3 right = Vector3.Cross(Vector3.up, tangent).normalized;
            float rad = Mathf.Lerp(0.085f, 0.022f, Mathf.Pow(t, 0.85f)) * (t < 0.08f ? Mathf.Lerp(0.45f, 1f, t / 0.08f) : 1f);

            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                verts.Add(center + right * (Mathf.Cos(a) * rad) + Vector3.up * (Mathf.Sin(a) * rad * 0.78f));
            }
        }

        int stride = sides + 1;
        for (int i = 0; i < segs; i++)
        {
            for (int s = 0; s < sides; s++)
            {
                int a = i * stride + s;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildDiscMesh(int segments, int rings)
    {
        var mesh = new Mesh { name = "BrinePoolDisc" };
        var verts = new List<Vector3>();
        var norms = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        verts.Add(Vector3.zero);
        norms.Add(Vector3.up);
        uvs.Add(new Vector2(0.5f, 0.5f));

        for (int r = 1; r <= rings; r++)
        {
            float rad = r / (float)rings;
            for (int s = 0; s < segments; s++)
            {
                float a = s / (float)segments * Mathf.PI * 2f;
                float x = Mathf.Cos(a) * rad;
                float z = Mathf.Sin(a) * rad;
                verts.Add(new Vector3(x, 0f, z));
                norms.Add(Vector3.up);
                uvs.Add(new Vector2(0.5f + x * 0.5f, 0.5f + z * 0.5f));
            }
        }

        for (int s = 0; s < segments; s++)
        {
            int next = (s + 1) % segments;
            tris.Add(0); tris.Add(1 + next); tris.Add(1 + s);
        }
        for (int r = 1; r < rings; r++)
        {
            int ringStart = 1 + (r - 1) * segments;
            int nextStart = 1 + r * segments;
            for (int s = 0; s < segments; s++)
            {
                int next = (s + 1) % segments;
                int a = ringStart + s;
                int b = ringStart + next;
                int c = nextStart + s;
                int d = nextStart + next;
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildJaggedRockMesh(int slices, int stacks, float roughness, int seed)
    {
        var mesh = new Mesh { name = "AbyssalRock" };
        var verts = new List<Vector3>();
        var tris = new List<int>();
        var rng = new System.Random(seed);

        for (int j = 0; j <= stacks; j++)
        {
            float phi = j / (float)stacks * Mathf.PI;
            float sinP = Mathf.Sin(phi);
            float cosP = Mathf.Cos(phi);
            for (int i = 0; i <= slices; i++)
            {
                float theta = i / (float)slices * Mathf.PI * 2f;
                Vector3 dir = new Vector3(sinP * Mathf.Cos(theta), cosP, sinP * Mathf.Sin(theta));
                float n = 1f + (float)(rng.NextDouble() * 2.0 - 1.0) * roughness;
                if (i == slices) n = 1f;
                verts.Add(dir * n);
            }
        }

        int stride = slices + 1;
        for (int j = 0; j < stacks; j++)
        {
            for (int i = 0; i < slices; i++)
            {
                int a = j * stride + i;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildChimneyMesh(int sides, int rings)
    {
        var mesh = new Mesh { name = "AbyssalChimney" };
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();

        for (int r = 0; r <= rings; r++)
        {
            float v = r / (float)rings;
            // Flared volcanic skirt at base tapering smoothly into a craggy hydrothermal vent chimney
            float radius = Mathf.Lerp(1.18f, 0.26f, Mathf.Pow(v, 0.78f));
            for (int s = 0; s <= sides; s++)
            {
                float u = s / (float)sides;
                float a = u * Mathf.PI * 2f;
                float jag = 1f + 0.14f * Mathf.Sin(a * 3f + v * 5f) + 0.06f * Mathf.Cos(a * 5f - v * 7f);
                verts.Add(new Vector3(Mathf.Cos(a) * radius * jag, v, Mathf.Sin(a) * radius * jag));
                uvs.Add(new Vector2(u * 2.0f, v * 2.5f));
            }
        }

        int stride = sides + 1;
        for (int r = 0; r < rings; r++)
        {
            for (int s = 0; s < sides; s++)
            {
                int a = r * stride + s;
                int b = a + 1;
                int c = a + stride;
                int d = c + 1;
                // Outward clockwise winding in Unity's left-handed frame so normals face outward (never inside-out/black!)
                tris.Add(a); tris.Add(c); tris.Add(d);
                tris.Add(a); tris.Add(d); tris.Add(b);
            }
        }

        // Recessed rocky crater cap at the summit so looking down from above never shows an open paper-thin hole
        int rimStart = rings * stride;
        int craterCenter = verts.Count;
        verts.Add(new Vector3(0f, 0.90f, 0f));
        uvs.Add(new Vector2(0.5f, 0.5f));
        for (int s = 0; s < sides; s++)
        {
            tris.Add(rimStart + s);
            tris.Add(craterCenter);
            tris.Add(rimStart + s + 1);
        }

        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    private ParticleSystem CreateMistEmitter(Transform parent, string name, Vector3 localPos, float radius,
                                             Color color, float rate, float speedY, float life, float size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.78f, life * 1.22f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedY * 0.72f, speedY * 1.18f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.65f, size * 1.40f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = color;
        main.maxParticles = 110;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Cone;
        shape.angle = 14f;
        shape.radius = radius * 0.85f;
        shape.rotation = new Vector3(-90f, 0f, 0f); // emit upward in a natural billowing plume

        var em = ps.emission;
        em.rateOverTime = rate;

        // Fluid buoyancy deceleration: shoots briskly from the vent mouth, then slows & billows outward
        var vel = ps.velocityOverLifetime;
        vel.enabled = true;
        vel.speedModifier = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 1.22f),
            new Keyframe(0.45f, 0.82f),
            new Keyframe(1f, 0.48f)));

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.42f),
            new Keyframe(0.35f, 0.96f),
            new Keyframe(1f, 1.78f)));

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.52f, 0.52f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.68f;
        noise.frequency = 0.28f;
        noise.scrollSpeed = 0.30f;
        noise.octaveCount = 2;
        noise.damping = true;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        Color hotCore = Color.Lerp(color, new Color(Mathf.Min(1f, color.r + 0.16f), Mathf.Min(1f, color.g + 0.14f), Mathf.Min(1f, color.b + 0.16f), 1f), 0.35f);
        Color coolEdge = Color.Lerp(color, new Color(0.14f, 0.28f, 0.44f, 1f), 0.42f);
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(hotCore, 0f), new GradientColorKey(color, 0.35f), new GradientColorKey(coolEdge, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.16f), new GradientAlphaKey(color.a * 0.62f, 0.64f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var pr = ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = particleMat;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;
        return ps;
    }

    private void CreateCascadeParticles(Transform parent, Vector3 worldCrest, Vector3 flowDir, float radius)
    {
        var go = new GameObject("Cascade Flow Particles");
        go.transform.SetParent(parent, false);
        go.transform.position = worldCrest;
        go.transform.rotation = Quaternion.LookRotation(flowDir, Vector3.up);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.loop = true;
        main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.4f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(5.5f, 8.0f);
        main.startSize = new ParticleSystem.MinMaxCurve(1.1f, 2.5f);
        main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
        main.startColor = new Color(0.58f, 0.98f, 0.94f, 0.42f);
        main.maxParticles = 80;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(radius * 2f, 0.6f, 0.6f);

        var em = ps.emission;
        em.rateOverTime = 16f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
            new Keyframe(0f, 0.50f),
            new Keyframe(0.5f, 1.05f),
            new Keyframe(1f, 1.65f)));

        var rot = ps.rotationOverLifetime;
        rot.enabled = true;
        rot.z = new ParticleSystem.MinMaxCurve(-0.65f, 0.65f);

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.48f;
        noise.frequency = 0.35f;
        noise.scrollSpeed = 0.35f;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(new Color(0.75f, 1f, 0.96f), 0f), new GradientColorKey(new Color(0.32f, 0.92f, 0.86f), 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.42f, 0.18f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var pr = ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = particleMat;
        pr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pr.receiveShadows = false;
    }
}
