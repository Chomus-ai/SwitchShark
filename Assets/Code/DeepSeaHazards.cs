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

    private Material poolMat, waterfallMat, rockMat, crustMat, particleMat;
    private Texture2D mistTexture;
    private Mesh poolDiscMesh, rockMesh, chimneyMesh;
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
        if (rockMat != null) Destroy(rockMat);
        if (crustMat != null) Destroy(crustMat);
        if (particleMat != null) Destroy(particleMat);
        if (mistTexture != null) Destroy(mistTexture);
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

        // Sculpted mineral / salt-crust crater rim ringing the brine lake
        int rockCount = 12;
        for (int i = 0; i < rockCount; i++)
        {
            float a = (i / (float)rockCount) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.25f;
            float dist = radius * Mathf.Lerp(0.88f, 1.06f, (float)rng.NextDouble());
            float rx = center.x + Mathf.Cos(a) * dist;
            float rz = center.z + Mathf.Sin(a) * dist;
            float ry = OceanHabitat.SeabedAt(new Vector3(rx, 0f, rz));
            float s = Mathf.Lerp(2.0f, 4.4f, (float)rng.NextDouble());

            var rock = new GameObject("Salt Crust Rim");
            rock.transform.SetParent(holder, false);
            rock.transform.position = new Vector3(rx, ry + s * 0.25f, rz);
            rock.transform.rotation = Quaternion.Euler(
                Mathf.Lerp(-18f, 18f, (float)rng.NextDouble()),
                (float)rng.NextDouble() * 360f,
                Mathf.Lerp(-18f, 18f, (float)rng.NextDouble()));
            rock.transform.localScale = new Vector3(s * 1.4f, s * 0.72f, s * 1.15f);
            rock.AddComponent<MeshFilter>().sharedMesh = rockMesh;
            var rmr = rock.AddComponent<MeshRenderer>();
            rmr.sharedMaterial = i % 2 == 0 ? crustMat : rockMat;
            rmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            OceanEcosystem.RegisterSolidSphere(rock.transform, s * 0.92f);
            solidRocks.Add(rock.transform);
        }

        // Eerie teal-sulfide glow illuminating the brine lake in the dark midnight zone
        var lightGo = new GameObject("Brine Glow");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.localPosition = Vector3.up * 2.5f;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.18f, 0.92f, 0.80f);
        light.range = radius * 1.9f;
        light.intensity = 2.6f;
        light.shadows = LightShadows.None;

        // Rising toxic methane / sulfide bubbles along the halocline
        CreateMistEmitter(holder, "Brine Mist", Vector3.up * 0.2f, radius * 0.72f,
                          new Color(0.28f, 0.92f, 0.82f, 0.36f), rate: 10f, speedY: 0.95f, life: 4.5f, size: 1.8f);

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

        // Build a terrain-hugging curved ribbon mesh pouring down the underwater cliff face.
        const int rows = 14;
        const int cols = 6;
        var verts = new Vector3[(rows + 1) * (cols + 1)];
        var norms = new Vector3[(rows + 1) * (cols + 1)];
        var uvs = new Vector2[(rows + 1) * (cols + 1)];
        var tris = new int[rows * cols * 6];

        for (int r = 0; r <= rows; r++)
        {
            float v = r / (float)rows;
            Vector3 spine = Vector3.Lerp(crest, plunge, v);
            float rowWidth = width * Mathf.Lerp(0.75f, 1.35f, v); // fans out smoothly at the plunge base
            float lift = Mathf.Lerp(1.1f, 0.85f, v) + Mathf.Sin(v * Mathf.PI) * 1.4f; // arcs gracefully off cliff lip

            for (int c = 0; c <= cols; c++)
            {
                float u = c / (float)cols;
                Vector3 wp = spine + right * ((u - 0.5f) * rowWidth);
                float groundY = OceanHabitat.SeabedAt(wp);
                float linearY = Mathf.Lerp(crest.y, plunge.y, v);
                wp.y = Mathf.Max(groundY + 0.7f, linearY + lift * 0.45f);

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
        mesh.RecalculateBounds();

        var sheetGo = new GameObject("Cascade Sheet");
        sheetGo.transform.SetParent(holder, false);
        sheetGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = sheetGo.AddComponent<MeshRenderer>();
        mr.sharedMaterial = waterfallMat;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        // Plunge brine pool disc at the bottom of the waterfall
        var plungePool = new GameObject("Plunge Pool");
        plungePool.transform.SetParent(holder, false);
        plungePool.transform.position = new Vector3(plunge.x, plunge.y + 0.85f, plunge.z);
        plungePool.transform.localScale = new Vector3(width * 0.95f, 1f, width * 0.95f);
        plungePool.AddComponent<MeshFilter>().sharedMesh = poolDiscMesh;
        var pmr = plungePool.AddComponent<MeshRenderer>();
        pmr.sharedMaterial = poolMat;
        pmr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        pmr.receiveShadows = false;

        // Glow at the cascade crest & plunge base so the waterfall is unmistakable in deep darkness
        Vector3 mid = Vector3.Lerp(crest, plunge, 0.5f) + Vector3.up * 2.0f;
        var lightGo = new GameObject("Waterfall Glow");
        lightGo.transform.SetParent(holder, false);
        lightGo.transform.position = mid;
        Light light = lightGo.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = new Color(0.28f, 0.95f, 0.88f);
        light.range = 28f;
        light.intensity = 3.2f;
        light.shadows = LightShadows.None;

        // Billowing mist at the plunge base + falling dense brine cascade particles from the crest
        CreateMistEmitter(holder, "Plunge Mist", plunge + Vector3.up * 1.2f, width * 0.55f,
                          new Color(0.55f, 0.98f, 0.92f, 0.42f), rate: 14f, speedY: 1.4f, life: 3.4f, size: 2.4f);
        CreateCascadeParticles(holder, crest + Vector3.up * 1.2f, (plunge - crest).normalized, width * 0.45f);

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
            chimney.transform.localPosition = Vector3.zero;
            chimney.transform.localScale = new Vector3(chimneyH * 0.45f, chimneyH, chimneyH * 0.45f);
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
            spire.transform.position = new Vector3(x, y - 0.8f, z);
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
        rockMat = new Material(lit) { name = "AbyssalBasaltRock" };
        if (rockMat.HasProperty("_BaseColor")) rockMat.SetColor("_BaseColor", new Color(0.08f, 0.11f, 0.14f, 1f));
        if (rockMat.HasProperty("_Smoothness")) rockMat.SetFloat("_Smoothness", 0.18f);

        crustMat = new Material(lit) { name = "SaltCrustRim" };
        if (crustMat.HasProperty("_BaseColor")) crustMat.SetColor("_BaseColor", new Color(0.32f, 0.56f, 0.54f, 1f));
        if (crustMat.HasProperty("_EmissionColor"))
        {
            crustMat.EnableKeyword("_EMISSION");
            crustMat.SetColor("_EmissionColor", new Color(0.06f, 0.24f, 0.22f));
        }

        // Soft radial mist texture + Sprites/Default guarantees clean alpha-blended underwater clouds in URP (never opaque squares).
        mistTexture = BuildSoftMistTexture(64);
        Shader particleShader = Shader.Find("Sprites/Default")
                             ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
        particleMat = new Material(particleShader) { name = "BrineSoftMistMat" };
        particleMat.mainTexture = mistTexture;
        if (particleMat.HasProperty("_BaseMap")) particleMat.SetTexture("_BaseMap", mistTexture);
        if (particleMat.HasProperty("_BaseColor")) particleMat.SetColor("_BaseColor", Color.white);
        if (particleMat.HasProperty("_Color")) particleMat.SetColor("_Color", Color.white);
        particleMat.renderQueue = 3002;

        poolDiscMesh = BuildDiscMesh(28, 4);
        rockMesh = BuildJaggedRockMesh(12, 6, 0.26f, seed: 17);
        chimneyMesh = BuildChimneyMesh(10, 6);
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
        var tris = new List<int>();

        for (int r = 0; r <= rings; r++)
        {
            float v = r / (float)rings;
            float radius = Mathf.Lerp(1.0f, 0.24f, Mathf.Pow(v, 0.85f));
            for (int s = 0; s <= sides; s++)
            {
                float a = s / (float)sides * Mathf.PI * 2f;
                float jag = 1f + 0.14f * Mathf.Sin(a * 3f + v * 5f);
                verts.Add(new Vector3(Mathf.Cos(a) * radius * jag, v, Mathf.Sin(a) * radius * jag));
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
                tris.Add(a); tris.Add(b); tris.Add(d);
                tris.Add(a); tris.Add(d); tris.Add(c);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Texture2D BuildSoftMistTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = "BrineSoftMistTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];
        float invHalf = 2f / size;
        for (int y = 0; y < size; y++)
        {
            float dy = (y + 0.5f) * invHalf - 1f;
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) * invHalf - 1f;
                float r2 = dx * dx + dy * dy;
                float r = Mathf.Sqrt(r2);
                float edge = Mathf.SmoothStep(1f, 0.25f, r);
                float gauss = Mathf.Exp(-3.4f * r2);
                float a = Mathf.Clamp01(gauss * edge);
                pixels[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply();
        return tex;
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
        main.startLifetime = new ParticleSystem.MinMaxCurve(life * 0.75f, life * 1.15f);
        main.startSpeed = new ParticleSystem.MinMaxCurve(speedY * 0.7f, speedY * 1.15f);
        main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size * 1.45f);
        main.startColor = color;
        main.maxParticles = 90;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = radius;
        shape.rotation = new Vector3(-90f, 0f, 0f); // emit upward

        var em = ps.emission;
        em.rateOverTime = rate;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.55f, 1f, 1.55f));

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = 0.45f;
        noise.frequency = 0.35f;
        noise.scrollSpeed = 0.25f;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(color, 0f), new GradientColorKey(color, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(color.a, 0.22f), new GradientAlphaKey(color.a * 0.55f, 0.7f), new GradientAlphaKey(0f, 1f) });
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
        main.startSize = new ParticleSystem.MinMaxCurve(1.0f, 2.4f);
        main.startColor = new Color(0.58f, 0.98f, 0.94f, 0.42f);
        main.maxParticles = 70;
        main.simulationSpace = ParticleSystemSimulationSpace.World;

        var shape = ps.shape;
        shape.shapeType = ParticleSystemShapeType.Box;
        shape.scale = new Vector3(radius * 2f, 0.6f, 0.6f);

        var em = ps.emission;
        em.rateOverTime = 16f;

        var sol = ps.sizeOverLifetime;
        sol.enabled = true;
        sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.5f));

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
