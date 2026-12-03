using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// High-performance, GPU-instanced photorealistic underwater world enrichment (60-120+ FPS):
///   1. GPU-Instanced Giant Kelp Forests (backlit translucent SSS + organic current sway, 1 draw call).
///   2. GPU-Instanced Seagrass & Sea-Fan Reef Carpets (1 draw call).
///   3. GPU-Instanced Hollow Barrel/Tube Sponge Colonies clinging to rock arches & cliffs (1 draw call).
///   4. Sculpted 3D Volcanic Basalt Rock Arches & Cliff Overhangs framing sunlit diagonal god-rays.
///   5. Animated 3D Overhead Ocean Surface at Y = 125 m with rippling Snell's Window refraction.
///   6. Rising micro-bubble curtains, sunlit plankton motes, and shark boost micro-bubbles.
///
/// Automatically attached by UnderwaterPhotorealFx and scaled by AdaptiveGraphicsProfile.
/// </summary>
public class UnderwaterEcosystemProps : MonoBehaviour
{
    private const int BatchSize = 1023;
    private static readonly int DaylightId = Shader.PropertyToID("_Daylight");

    private GameManager gm;
    private Transform sharkT;
    private SharkRise sharkRise;
    private Transform propsRoot;

    // Shared procedural meshes & standalone-safe materials
    private Mesh kelpMesh;
    private Mesh seagrassMesh;
    private Mesh tubeSpongeMesh;
    private Mesh rockArchMesh;
    private Mesh oceanSurfaceMesh;
    private Mesh photoBoulderMesh;
    private Mesh photoRockMesh;

    private Material kelpMat;
    private Material seagrassMat;
    private Material tubeSpongeMat;
    private Material rockArchMat;
    private Material oceanSurfaceMat;
    private Material photoBoulderMat;
    private Material photoRockMat;

    // GPU-instanced matrix batches (zero per-frame allocations)
    private readonly List<Matrix4x4[]> kelpBatches = new List<Matrix4x4[]>();
    private readonly List<Matrix4x4[]> seagrassBatches = new List<Matrix4x4[]>();
    private readonly List<Matrix4x4[]> spongeBatches = new List<Matrix4x4[]>();
    private readonly List<Matrix4x4> archMatrices = new List<Matrix4x4>();
    private readonly List<Matrix4x4> photoBoulderMatrices = new List<Matrix4x4>();
    private readonly List<Matrix4x4> photoRockMatrices = new List<Matrix4x4>();

    // Animated overhead ocean surface
    private Transform oceanSurfaceT;

    // Underwater immersion particle systems
    private ParticleSystem risingBubbles;
    private ParticleSystem sunlitMotes;
    private ParticleSystem boostBubbles;
    private Texture2D softBubbleTex;
    private Material bubbleMat;
    private Material moteMat;

    // Arch & reef landmark anchors (used to spawn rising bubble columns near nearby reefs)
    private readonly List<Vector3> bubbleVentAnchors = new List<Vector3>();
    private float nextVentEmitTime;
    private float nextBoostBubbleTime;

    private void Start()
    {
        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        sharkT = gm.Shark.transform;
        sharkRise = sharkT.GetComponent<SharkRise>();
        propsRoot = new GameObject("Underwater Ecosystem Props").transform;

        LoadMaterials();
        BuildProceduralMeshes();
        PopulateReefWorld();
        SetupOverheadOceanSurface();
        SetupBubblesAndPlankton();
    }

    private void OnDestroy()
    {
        if (kelpMesh != null) Destroy(kelpMesh);
        if (seagrassMesh != null) Destroy(seagrassMesh);
        if (tubeSpongeMesh != null) Destroy(tubeSpongeMesh);
        if (rockArchMesh != null) Destroy(rockArchMesh);
        if (oceanSurfaceMesh != null) Destroy(oceanSurfaceMesh);
        if (oceanSurfaceMat != null) Destroy(oceanSurfaceMat);
        if (bubbleMat != null) Destroy(bubbleMat);
        if (moteMat != null) Destroy(moteMat);
        if (softBubbleTex != null) Destroy(softBubbleTex);
        if (propsRoot != null) Destroy(propsRoot.gameObject);
    }

    private void LoadMaterials()
    {
        kelpMat = LoadOrFallbackMat("UnderwaterKelp", "SwitchShark/Underwater Kelp SSS",
            new Color(0.11f, 0.30f, 0.14f), new Color(0.32f, 0.56f, 0.18f), new Color(0.56f, 0.86f, 0.30f));
        if (kelpMat != null) kelpMat.enableInstancing = true;

        seagrassMat = LoadOrFallbackMat("UnderwaterSeagrass", "SwitchShark/Underwater Kelp SSS",
            new Color(0.08f, 0.28f, 0.16f), new Color(0.24f, 0.54f, 0.24f), new Color(0.42f, 0.84f, 0.42f));
        if (seagrassMat != null) seagrassMat.enableInstancing = true;

        tubeSpongeMat = Resources.Load<Material>("UnderwaterTubeSponge");
        if (tubeSpongeMat == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit != null)
            {
                tubeSpongeMat = new Material(lit) { name = "UnderwaterTubeSponge (Runtime)" };
                tubeSpongeMat.SetColor("_BaseColor", new Color(0.42f, 0.38f, 0.30f, 1f));
                tubeSpongeMat.SetFloat("_Smoothness", 0.24f);
            }
        }
        if (tubeSpongeMat != null) tubeSpongeMat.enableInstancing = true;

        rockArchMat = Resources.Load<Material>("UnderwaterRockArch");
        if (rockArchMat == null)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit != null)
            {
                rockArchMat = new Material(lit) { name = "UnderwaterRockArch (Runtime)" };
                rockArchMat.SetColor("_BaseColor", new Color(0.24f, 0.27f, 0.30f, 1f));
                rockArchMat.SetFloat("_Smoothness", 0.25f);
            }
        }
        if (rockArchMat != null) rockArchMat.enableInstancing = true;

        Material surfRes = Resources.Load<Material>("UnderwaterOceanSurface");
        if (surfRes != null)
        {
            oceanSurfaceMat = new Material(surfRes) { name = "UnderwaterOceanSurface (Runtime)" };
        }
        else
        {
            Shader surfShader = Shader.Find("SwitchShark/Underwater Ocean Surface");
            if (surfShader != null)
                oceanSurfaceMat = new Material(surfShader) { name = "UnderwaterOceanSurface (Runtime)" };
        }

        // Real 2K CC0 photogrammetry coastal boulder & cliff rock meshes/materials (standalone-safe via Resources)
        photoBoulderMat = Resources.Load<Material>("PhotogrammetryBoulder");
        if (photoBoulderMat != null) photoBoulderMat.enableInstancing = true;
        photoRockMat = Resources.Load<Material>("PhotogrammetryRock");
        if (photoRockMat != null) photoRockMat.enableInstancing = true;

        GameObject boulderPrefab = Resources.Load<GameObject>("PhotogrammetryBoulderPrefab");
        if (boulderPrefab != null)
        {
            MeshFilter mf = boulderPrefab.GetComponentInChildren<MeshFilter>();
            if (mf != null) photoBoulderMesh = mf.sharedMesh;
        }
        GameObject rockPrefab = Resources.Load<GameObject>("PhotogrammetryRockPrefab");
        if (rockPrefab != null)
        {
            MeshFilter mf = rockPrefab.GetComponentInChildren<MeshFilter>();
            if (mf != null) photoRockMesh = mf.sharedMesh;
        }
    }

    private static Material LoadOrFallbackMat(string resName, string shaderName, Color baseCol, Color tipCol, Color sssCol)
    {
        Material res = Resources.Load<Material>(resName);
        if (res != null) return res;
        Shader s = Shader.Find(shaderName);
        if (s == null) return null;
        var m = new Material(s) { name = resName + " (Runtime)" };
        m.SetColor("_BaseColor", baseCol);
        m.SetColor("_TipColor", tipCol);
        m.SetColor("_SssColor", sssCol);
        return m;
    }

    private void BuildProceduralMeshes()
    {
        kelpMesh = BuildGiantKelpMesh();
        seagrassMesh = BuildSeagrassTuftMesh();
        tubeSpongeMesh = BuildTubeSpongeClusterMesh();
        rockArchMesh = BuildBasaltRockArchMesh();
        oceanSurfaceMesh = BuildOceanSurfaceGridMesh(42, 1300f);
    }

    // ------------------------------------------------------------------ 1. Populate World Ecosystem
    private void PopulateReefWorld()
    {
        Terrain terrain = Terrain.activeTerrain ?? FindAnyObjectByType<Terrain>();
        if (terrain == null || terrain.terrainData == null) return;

        Rect bounds = OceanHabitat.BoundsFor(sharkRise);
        Vector3 sharkPos = sharkT.position;
        var rng = new System.Random(202608);

        // Scale prop density cleanly by AdaptiveGraphicsProfile tier
        float densityMult = AdaptiveGraphicsProfile.CurrentTier switch
        {
            AdaptiveGraphicsProfile.VisualQualityTier.Ultra => 1.0f,
            AdaptiveGraphicsProfile.VisualQualityTier.High => 0.78f,
            AdaptiveGraphicsProfile.VisualQualityTier.Balanced => 0.50f,
            _ => 0.28f
        };

        int targetArches = Mathf.RoundToInt(16 * densityMult);
        int targetKelp = Mathf.RoundToInt(480 * densityMult);
        int targetSeagrass = Mathf.RoundToInt(620 * densityMult);
        int targetSponges = Mathf.RoundToInt(320 * densityMult);

        var kelpList = new List<Matrix4x4>(targetKelp);
        var grassList = new List<Matrix4x4>(targetSeagrass);
        var spongeList = new List<Matrix4x4>(targetSponges);

        // A. Place dramatic 3D Volcanic Basalt Rock Arches along seamount ridges & swim corridors
        //    (generous 18-26m span, always >= 18m from shark start so title & spawn stay clear)
        var archCenters = new List<Vector3>(targetArches);
        for (int attempt = 0; attempt < targetArches * 14 && archCenters.Count < targetArches; attempt++)
        {
            float rx = Mathf.Lerp(bounds.xMin + 35f, bounds.xMax - 35f, (float)rng.NextDouble());
            float rz = Mathf.Lerp(bounds.yMin + 35f, bounds.yMax - 35f, (float)rng.NextDouble());
            float ry = terrain.SampleHeight(new Vector3(rx, 0f, rz)) + terrain.transform.position.y;

            // Favor dramatic mid-water seamount benches & Twilight ridges (Y = 12..62 m)
            if (ry < 10f || ry > 66f) continue;
            Vector3 candidate = new Vector3(rx, ry - 1.5f, rz);
            if (Vector3.Distance(candidate, sharkPos) < 22f) continue;

            bool tooClose = false;
            for (int j = 0; j < archCenters.Count; j++)
            {
                if ((archCenters[j] - candidate).sqrMagnitude < 42f * 42f) { tooClose = true; break; }
            }
            if (tooClose) continue;

            float yaw = (float)(rng.NextDouble() * 360.0);
            float scaleXZ = Mathf.Lerp(1.05f, 1.65f, (float)rng.NextDouble());
            float scaleY = Mathf.Lerp(0.95f, 1.45f, (float)rng.NextDouble());
            Quaternion rot = Quaternion.Euler(Mathf.Lerp(-6f, 6f, (float)rng.NextDouble()), yaw, Mathf.Lerp(-6f, 6f, (float)rng.NextDouble()));
            Vector3 scl = new Vector3(scaleXZ, scaleY, scaleXZ * Mathf.Lerp(0.85f, 1.25f, (float)rng.NextDouble()));

            archCenters.Add(candidate);
            archMatrices.Add(Matrix4x4.TRS(candidate, rot, scl));
            bubbleVentAnchors.Add(candidate + Vector3.up * 2.5f);

            // Cling 5-7 hollow tube sponge colonies & swaying kelp directly onto each rock arch's shoulders!
            for (int s = 0; s < 6 && spongeList.Count < targetSponges; s++)
            {
                float tArch = Mathf.Lerp(0.12f, 0.88f, (float)rng.NextDouble());
                float ang = tArch * Mathf.PI;
                Vector3 localPt = new Vector3(Mathf.Cos(ang) * 10.5f, Mathf.Sin(ang) * 8.2f + 0.5f, Mathf.Lerp(-2.5f, 2.5f, (float)rng.NextDouble()));
                Vector3 worldPt = candidate + rot * Vector3.Scale(localPt, scl);
                Vector3 outward = (rot * new Vector3(Mathf.Cos(ang), Mathf.Sin(ang) * 0.6f + 0.4f, Mathf.Lerp(-0.5f, 0.5f, (float)rng.NextDouble()))).normalized;
                Quaternion spRot = Quaternion.FromToRotation(Vector3.up, outward) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                float spScale = Mathf.Lerp(0.65f, 1.45f, (float)rng.NextDouble());
                spongeList.Add(Matrix4x4.TRS(worldPt, spRot, Vector3.one * spScale));
            }
        }

        // B. Place lush Swaying Giant Kelp Groves on seamount slopes & rocky ledges (Y = 12..82 m)
        int groveCount = Mathf.Max(8, targetKelp / 14);
        for (int g = 0; g < groveCount && kelpList.Count < targetKelp; g++)
        {
            // Half the groves hug our rock arches or nearby seamount ridges for cinematic GTA 6 / Crimson Desert framing
            Vector3 groveCenter;
            if (g < archCenters.Count)
            {
                groveCenter = archCenters[g] + new Vector3(Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()), 0f, Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()));
            }
            else if (g < archCenters.Count + 6)
            {
                // Ensure visible groves within 25-75m of starting seamount so players see kelp early!
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float dist = Mathf.Lerp(24f, 75f, (float)rng.NextDouble());
                groveCenter = new Vector3(sharkPos.x + Mathf.Cos(a) * dist, 0f, sharkPos.z + Mathf.Sin(a) * dist);
            }
            else
            {
                groveCenter = new Vector3(
                    Mathf.Lerp(bounds.xMin + 20f, bounds.xMax - 20f, (float)rng.NextDouble()),
                    0f,
                    Mathf.Lerp(bounds.yMin + 20f, bounds.yMax - 20f, (float)rng.NextDouble()));
            }

            float centerY = terrain.SampleHeight(groveCenter) + terrain.transform.position.y;
            if (centerY < 8f || centerY > 82f) continue;
            if (bubbleVentAnchors.Count < 48)
                bubbleVentAnchors.Add(new Vector3(groveCenter.x, centerY + 0.5f, groveCenter.z));

            int stalksInGrove = rng.Next(9, 18);
            for (int k = 0; k < stalksInGrove && kelpList.Count < targetKelp; k++)
            {
                float r = Mathf.Lerp(1.5f, 13.5f, (float)rng.NextDouble());
                float th = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float kx = Mathf.Clamp(groveCenter.x + Mathf.Cos(th) * r, bounds.xMin + 5f, bounds.xMax - 5f);
                float kz = Mathf.Clamp(groveCenter.z + Mathf.Sin(th) * r, bounds.yMin + 5f, bounds.yMax - 5f);
                float ky = terrain.SampleHeight(new Vector3(kx, 0f, kz)) + terrain.transform.position.y;
                if (ky < 6f || ky > 86f) continue;

                // Keep tall kelp below the ocean surface
                float maxH = Mathf.Clamp(OceanZones.SurfaceY - ky - 6f, 4f, 18f);
                float heightScale = Mathf.Lerp(0.65f, Mathf.Min(1.55f, maxH / 10f), (float)rng.NextDouble());
                float widthScale = Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble());
                Quaternion kRot = Quaternion.Euler(Mathf.Lerp(-5f, 5f, (float)rng.NextDouble()), (float)(rng.NextDouble() * 360.0), Mathf.Lerp(-5f, 5f, (float)rng.NextDouble()));
                kelpList.Add(Matrix4x4.TRS(new Vector3(kx, ky - 0.35f, kz), kRot, new Vector3(widthScale, heightScale, widthScale)));
            }
        }

        // C. Carpet rocky shelves & coral ridges with Swaying Seagrass Tufts + additional Tube Sponges
        for (int i = 0; i < targetSeagrass * 3 && grassList.Count < targetSeagrass; i++)
        {
            float gx, gz;
            if (i < targetSeagrass / 3)
            {
                // Concentrate vibrant foreground seagrass near the starting seamount & surrounding canyons
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float d = Mathf.Lerp(10f, 85f, (float)rng.NextDouble());
                gx = Mathf.Clamp(sharkPos.x + Mathf.Cos(a) * d, bounds.xMin + 5f, bounds.xMax - 5f);
                gz = Mathf.Clamp(sharkPos.z + Mathf.Sin(a) * d, bounds.yMin + 5f, bounds.yMax - 5f);
            }
            else
            {
                gx = Mathf.Lerp(bounds.xMin + 12f, bounds.xMax - 12f, (float)rng.NextDouble());
                gz = Mathf.Lerp(bounds.yMin + 12f, bounds.yMax - 12f, (float)rng.NextDouble());
            }

            float gy = terrain.SampleHeight(new Vector3(gx, 0f, gz)) + terrain.transform.position.y;
            if (gy < 6f || gy > 92f) continue;

            Vector3 n = terrain.terrainData.GetInterpolatedNormal(
                Mathf.InverseLerp(terrain.transform.position.x, terrain.transform.position.x + terrain.terrainData.size.x, gx),
                Mathf.InverseLerp(terrain.transform.position.z, terrain.transform.position.z + terrain.terrainData.size.z, gz));
            if (n.y < 0.45f) continue;

            Quaternion gRot = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, n, 0.5f)) *
                              Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
            float gs = Mathf.Lerp(0.85f, 2.2f, (float)rng.NextDouble());
            grassList.Add(Matrix4x4.TRS(new Vector3(gx, gy - 0.15f, gz), gRot, new Vector3(gs, gs * Mathf.Lerp(0.8f, 1.4f, (float)rng.NextDouble()), gs)));

            // Scatter additional tube sponge colonies along steeper rocky reef ledges
            if (spongeList.Count < targetSponges && rng.NextDouble() < 0.28)
            {
                Quaternion sRot = Quaternion.FromToRotation(Vector3.up, n) * Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                float ss = Mathf.Lerp(0.65f, 1.55f, (float)rng.NextDouble());
                spongeList.Add(Matrix4x4.TRS(new Vector3(gx, gy - 0.1f, gz), sRot, Vector3.one * ss));
            }
        }

        PackBatches(kelpList, kelpBatches);
        PackBatches(grassList, seagrassBatches);
        PackBatches(spongeList, spongeBatches);

        // D. Scatter real 3D photogrammetry coastal boulders & craggy reef rocks along seamounts & arch bases
        int targetPhotoRocks = Mathf.RoundToInt(64 * densityMult);
        for (int i = 0; i < targetPhotoRocks * 2 && (photoBoulderMatrices.Count + photoRockMatrices.Count) < targetPhotoRocks; i++)
        {
            float px, pz;
            if (i < targetPhotoRocks / 2)
            {
                // Keep rich scanned outcrops within 16-90m of the starting seamount & swim corridors
                float a = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float d = Mathf.Lerp(16f, 92f, (float)rng.NextDouble());
                px = Mathf.Clamp(sharkPos.x + Mathf.Cos(a) * d, bounds.xMin + 12f, bounds.xMax - 12f);
                pz = Mathf.Clamp(sharkPos.z + Mathf.Sin(a) * d, bounds.yMin + 12f, bounds.yMax - 12f);
            }
            else
            {
                px = Mathf.Lerp(bounds.xMin + 18f, bounds.xMax - 18f, (float)rng.NextDouble());
                pz = Mathf.Lerp(bounds.yMin + 18f, bounds.yMax - 18f, (float)rng.NextDouble());
            }

            float py = terrain.SampleHeight(new Vector3(px, 0f, pz)) + terrain.transform.position.y;
            if (py < 4f || py > 84f) continue;

            Quaternion rRot = Quaternion.Euler(
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()),
                (float)(rng.NextDouble() * 360.0),
                Mathf.Lerp(-12f, 12f, (float)rng.NextDouble()));
            float rScale = Mathf.Lerp(2.4f, 6.2f, (float)rng.NextDouble());
            Vector3 pos = new Vector3(px, py - rScale * 0.22f, pz);
            Matrix4x4 mtx = Matrix4x4.TRS(pos, rRot, new Vector3(rScale, rScale * Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble()), rScale));

            if ((i & 1) == 0 && photoBoulderMesh != null)
                photoBoulderMatrices.Add(mtx);
            else if (photoRockMesh != null)
                photoRockMatrices.Add(mtx);
        }
    }

    private static void PackBatches(List<Matrix4x4> src, List<Matrix4x4[]> dst)
    {
        dst.Clear();
        for (int i = 0; i < src.Count; i += BatchSize)
        {
            int count = Mathf.Min(BatchSize, src.Count - i);
            var batch = new Matrix4x4[count];
            src.CopyTo(i, batch, 0, count);
            dst.Add(batch);
        }
    }

    // ------------------------------------------------------------------ 2. Animated 3D Overhead Ocean Surface
    private void SetupOverheadOceanSurface()
    {
        if (oceanSurfaceMesh == null || oceanSurfaceMat == null) return;

        var go = new GameObject("Animated Ocean Surface");
        go.transform.SetParent(propsRoot, false);
        go.transform.position = new Vector3(sharkT.position.x, OceanZones.SurfaceY, sharkT.position.z);
        go.AddComponent<MeshFilter>().sharedMesh = oceanSurfaceMesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = oceanSurfaceMat;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = false;
        mr.lightProbeUsage = LightProbeUsage.Off;
        mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        oceanSurfaceT = go.transform;
    }

    // ------------------------------------------------------------------ 3. Bubbles & Sunlit Plankton Motes
    private void SetupBubblesAndPlankton()
    {
        softBubbleTex = GenerateSoftBubbleTexture(128);

        // Sprites/Default guarantees clean alpha-blended circular bubbles in URP (never opaque squares!)
        Shader alphaParticleShader = Shader.Find("Sprites/Default")
                                  ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
        Shader additiveParticleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                                     ?? alphaParticleShader;
        if (alphaParticleShader == null) return;

        // Crisp refractive rimmed micro-bubble material (pure circular alpha, zero square border)
        bubbleMat = new Material(alphaParticleShader) { name = "UnderwaterBubbles (Runtime)" };
        bubbleMat.mainTexture = softBubbleTex;
        if (bubbleMat.HasProperty("_BaseMap")) bubbleMat.SetTexture("_BaseMap", softBubbleTex);
        if (bubbleMat.HasProperty("_MainTex")) bubbleMat.SetTexture("_MainTex", softBubbleTex);
        Color bubbleTint = new Color(0.80f, 0.97f, 1.0f, 0.72f);
        if (bubbleMat.HasProperty("_BaseColor")) bubbleMat.SetColor("_BaseColor", bubbleTint);
        if (bubbleMat.HasProperty("_Color")) bubbleMat.SetColor("_Color", bubbleTint);
        ConfigureAdditiveOrAlphaParticle(bubbleMat, additive: false);

        // Sparkling sunlit plankton motes material
        moteMat = new Material(additiveParticleShader) { name = "SunlitPlanktonMotes (Runtime)" };
        moteMat.mainTexture = softBubbleTex;
        if (moteMat.HasProperty("_BaseMap")) moteMat.SetTexture("_BaseMap", softBubbleTex);
        if (moteMat.HasProperty("_MainTex")) moteMat.SetTexture("_MainTex", softBubbleTex);
        Color moteTint = new Color(0.55f, 0.96f, 0.94f, 0.45f);
        if (moteMat.HasProperty("_BaseColor")) moteMat.SetColor("_BaseColor", moteTint);
        if (moteMat.HasProperty("_Color")) moteMat.SetColor("_Color", moteTint);
        ConfigureAdditiveOrAlphaParticle(moteMat, additive: true);

        risingBubbles = CreateParticleSystem("Reef Rising Bubbles", bubbleMat, maxParticles: 240,
            lifetime: new Vector2(5.5f, 10.5f), size: new Vector2(0.05f, 0.16f), gravity: -0.32f, noiseStrength: 0.42f);

        sunlitMotes = CreateParticleSystem("Sunlit Plankton Motes", moteMat, maxParticles: 160,
            lifetime: new Vector2(4.0f, 8.0f), size: new Vector2(0.03f, 0.08f), gravity: -0.02f, noiseStrength: 0.25f);
        var moteEmit = sunlitMotes.emission;
        moteEmit.rateOverTime = 24f;
        var moteShape = sunlitMotes.shape;
        moteShape.enabled = true;
        moteShape.shapeType = ParticleSystemShapeType.Sphere;
        moteShape.radius = 22f;

        boostBubbles = CreateParticleSystem("Shark Boost Micro-Bubbles", bubbleMat, maxParticles: 180,
            lifetime: new Vector2(1.4f, 3.2f), size: new Vector2(0.03f, 0.09f), gravity: -0.25f, noiseStrength: 0.35f);
    }

    private static void ConfigureAdditiveOrAlphaParticle(Material mat, bool additive)
    {
        mat.SetOverrideTag("RenderType", "Transparent");
        if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
        if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f);
        if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
        if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
        if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
        if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        if (additive) mat.EnableKeyword("_BLENDMODE_ADD");
        else mat.DisableKeyword("_BLENDMODE_ADD");
        mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        mat.renderQueue = 3050;
    }

    private ParticleSystem CreateParticleSystem(string psName, Material mat, int maxParticles,
        Vector2 lifetime, Vector2 size, float gravity, float noiseStrength)
    {
        var go = new GameObject(psName);
        go.transform.SetParent(propsRoot, false);
        var ps = go.AddComponent<ParticleSystem>();
        var main = ps.main;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.maxParticles = maxParticles;
        main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
        main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
        main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.55f);
        main.gravityModifier = gravity;
        main.playOnAwake = true;

        var emission = ps.emission;
        emission.rateOverTime = 0f;

        var noise = ps.noise;
        noise.enabled = true;
        noise.strength = noiseStrength;
        noise.frequency = 0.45f;

        var colLife = ps.colorOverLifetime;
        colLife.enabled = true;
        var grad = new Gradient();
        grad.SetKeys(
            new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
            new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.15f), new GradientAlphaKey(0.75f, 0.78f), new GradientAlphaKey(0f, 1f) });
        colLife.color = grad;

        var pr = ps.GetComponent<ParticleSystemRenderer>();
        pr.sharedMaterial = mat;
        pr.shadowCastingMode = ShadowCastingMode.Off;
        pr.receiveShadows = false;
        return ps;
    }

    private static Texture2D GenerateSoftBubbleTexture(int size)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "ProceduralBubbleSprite",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];
        float half = size * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half;
                float dy = (y + 0.5f - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r >= 0.94f)
                {
                    pixels[y * size + x] = new Color32(0, 0, 0, 0);
                    continue;
                }
                float nr = r / 0.94f;
                // Crisp Fresnel bubble rim + tiny specular glint in upper-left, soft anti-aliased edge
                float outerFade = 1f - Mathf.SmoothStep(0.76f, 1f, nr);
                float rim = Mathf.Pow(Mathf.Clamp01(nr), 2.4f) * outerFade;
                float core = (1f - nr) * 0.20f * outerFade;
                float glint = Mathf.Exp(-((dx + 0.28f) * (dx + 0.28f) + (dy - 0.30f) * (dy - 0.30f)) * 22f) * outerFade;
                float alpha = Mathf.Clamp01(core + rim * 0.92f + glint * 0.95f);
                byte v = (byte)(Mathf.Clamp01(0.80f + glint * 0.20f) * 255f);
                pixels[y * size + x] = new Color32(v, 255, 255, (byte)(alpha * 255f));
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(true);
        return tex;
    }

    private void Update()
    {
        if (sharkT == null || gm == null) return;

        // 1. Render all GPU-instanced underwater reef foliage, tube sponges, and 3D basalt arches (4 draw calls total!)
        DrawBatches(kelpMesh, kelpMat, kelpBatches, castShadows: false);
        DrawBatches(seagrassMesh, seagrassMat, seagrassBatches, castShadows: false);
        DrawBatches(tubeSpongeMesh, tubeSpongeMat, spongeBatches, castShadows: false);
        if (rockArchMesh != null && rockArchMat != null && archMatrices.Count > 0)
            Graphics.DrawMeshInstanced(rockArchMesh, 0, rockArchMat, archMatrices, null, ShadowCastingMode.Off, true);
        if (photoBoulderMesh != null && photoBoulderMat != null && photoBoulderMatrices.Count > 0)
            Graphics.DrawMeshInstanced(photoBoulderMesh, 0, photoBoulderMat, photoBoulderMatrices, null, ShadowCastingMode.Off, true);
        if (photoRockMesh != null && photoRockMat != null && photoRockMatrices.Count > 0)
            Graphics.DrawMeshInstanced(photoRockMesh, 0, photoRockMat, photoRockMatrices, null, ShadowCastingMode.Off, true);

        // 2. Keep overhead 3D ocean surface centered above player & synced with daylight/moonlight
        if (oceanSurfaceT != null && oceanSurfaceMat != null)
        {
            oceanSurfaceT.position = new Vector3(sharkT.position.x, OceanZones.SurfaceY, sharkT.position.z);
            oceanSurfaceMat.SetFloat(DaylightId, Mathf.Max(gm.Daylight, 0.22f + 0.35f * gm.MoonLight));
        }

        // 3. Move sunlit plankton motes smoothly with camera & emit rising reef/boost bubbles
        float now = Time.time;
        if (sunlitMotes != null)
        {
            Transform camT = Camera.main != null ? Camera.main.transform : sharkT;
            sunlitMotes.transform.position = camT.position + camT.forward * 10f;
            float depthFrac = OceanZones.DepthFraction(camT.position.y);
            var em = sunlitMotes.emission;
            em.rateOverTime = Mathf.Lerp(32f, 6f, depthFrac);
        }

        if (risingBubbles != null && now >= nextVentEmitTime && bubbleVentAnchors.Count > 0)
        {
            nextVentEmitTime = now + 0.16f;
            Vector3 p = sharkT.position;
            int emitted = 0;
            for (int i = 0; i < bubbleVentAnchors.Count && emitted < 4; i++)
            {
                Vector3 v = bubbleVentAnchors[i];
                if ((v - p).sqrMagnitude > 68f * 68f) continue;
                risingBubbles.Emit(new ParticleSystem.EmitParams
                {
                    position = v + new Vector3(Random.Range(-1.4f, 1.4f), Random.Range(0f, 0.6f), Random.Range(-1.4f, 1.4f)),
                    velocity = new Vector3(Random.Range(-0.12f, 0.12f), Random.Range(0.75f, 1.55f), Random.Range(-0.12f, 0.12f)),
                    startSize = Random.Range(0.05f, 0.15f),
                    applyShapeToPosition = false
                }, 1);
                emitted++;
            }
        }

        if (boostBubbles != null && sharkRise != null && sharkRise.IsBoosting && now >= nextBoostBubbleTime)
        {
            nextBoostBubbleTime = now + 0.045f;
            Vector3 tailPos = sharkT.position - sharkT.forward * 1.15f + Random.insideUnitSphere * 0.22f;
            boostBubbles.Emit(new ParticleSystem.EmitParams
            {
                position = tailPos,
                velocity = -sharkT.forward * 0.8f + Vector3.up * Random.Range(0.4f, 0.9f) + Random.insideUnitSphere * 0.25f,
                startSize = Random.Range(0.03f, 0.085f),
                applyShapeToPosition = false
            }, 2);
        }
    }

    private static void DrawBatches(Mesh mesh, Material mat, List<Matrix4x4[]> batches, bool castShadows)
    {
        if (mesh == null || mat == null) return;
        ShadowCastingMode mode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
        for (int i = 0; i < batches.Count; i++)
            Graphics.DrawMeshInstanced(mesh, 0, mat, batches[i], batches[i].Length, null, mode, true);
    }

    // ------------------------------------------------------------------ Procedural Organic Geometry Builders

    /// <summary>Builds a lush multi-frond Giant Kelp stalk (10m nominal height, ribbed stipe + 14 wavy tapered blades).</summary>
    private static Mesh BuildGiantKelpMesh()
    {
        var verts = new List<Vector3>(256);
        var norms = new List<Vector3>(256);
        var uvs = new List<Vector2>(256);
        var cols = new List<Color>(256);
        var tris = new List<int>(512);

        const float height = 10.0f;
        const int stalkSegs = 10;

        // 1. Slender central kelp stipe (2 crossed vertical ribbons)
        for (int cross = 0; cross < 2; cross++)
        {
            float ang = cross * Mathf.PI * 0.5f;
            Vector3 side = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
            Vector3 nrm = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            int baseIdx = verts.Count;
            for (int i = 0; i <= stalkSegs; i++)
            {
                float t = i / (float)stalkSegs;
                float y = t * height;
                float w = Mathf.Lerp(0.11f, 0.045f, t);
                Vector3 bend = new Vector3(Mathf.Sin(t * 2.4f) * 0.22f, 0f, Mathf.Cos(t * 1.9f) * 0.16f);
                verts.Add(bend - side * w + Vector3.up * y);
                verts.Add(bend + side * w + Vector3.up * y);
                norms.Add(nrm);
                norms.Add(nrm);
                uvs.Add(new Vector2(0f, t));
                uvs.Add(new Vector2(1f, t));
                cols.Add(new Color(0.8f, t, 0.8f, 1f));
                cols.Add(new Color(0.8f, t, 0.8f, 1f));
            }
            for (int i = 0; i < stalkSegs; i++)
            {
                int a = baseIdx + i * 2;
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
            }
        }

        // 2. 14 alternating gracefully curved translucent kelp fronds radiating outward along the stalk
        const int frondCount = 14;
        const int frondSegs = 4;
        for (int f = 0; f < frondCount; f++)
        {
            float ht = Mathf.Lerp(0.14f, 0.96f, f / (float)(frondCount - 1));
            float baseY = ht * height;
            float yaw = f * 2.39996f; // golden angle spiral for natural 360-degree organic foliage
            Vector3 dir = new Vector3(Mathf.Cos(yaw), 0f, Mathf.Sin(yaw));
            Vector3 perp = new Vector3(-dir.z, 0f, dir.x);
            Vector3 stalkOffset = new Vector3(Mathf.Sin(ht * 2.4f) * 0.22f, baseY, Mathf.Cos(ht * 1.9f) * 0.16f);

            float bladeLen = Mathf.Lerp(1.65f, 2.55f, Mathf.Sin(ht * Mathf.PI));
            float bladeMaxW = Mathf.Lerp(0.28f, 0.44f, Mathf.Sin(ht * Mathf.PI));

            int baseIdx = verts.Count;
            for (int s = 0; s <= frondSegs; s++)
            {
                float u = s / (float)frondSegs;
                float reach = u * bladeLen;
                // Fronds arch upward near the base then droop slightly like real Macrocystis pyrifera kelp
                float lift = Mathf.Sin(u * Mathf.PI * 0.85f) * 0.65f - u * u * 0.25f;
                float waveRipple = Mathf.Sin(u * 5.2f + f) * 0.09f;
                float halfW = bladeMaxW * Mathf.Sin(u * Mathf.PI) + (u < 0.15f ? 0.05f : 0f);
                Vector3 center = stalkOffset + dir * reach + Vector3.up * lift + perp * waveRipple;
                Vector3 normal = Vector3.Normalize(Vector3.up + dir * 0.35f);

                verts.Add(center - perp * halfW);
                verts.Add(center + perp * halfW);
                norms.Add(normal);
                norms.Add(normal);
                uvs.Add(new Vector2(u, Mathf.Clamp01(ht + u * 0.12f)));
                uvs.Add(new Vector2(u, Mathf.Clamp01(ht + u * 0.12f)));
                cols.Add(new Color(1f, Mathf.Clamp01(ht * 0.6f + u * 0.5f), 1f, 1f));
                cols.Add(new Color(1f, Mathf.Clamp01(ht * 0.6f + u * 0.5f), 1f, 1f));
            }
            for (int s = 0; s < frondSegs; s++)
            {
                int a = baseIdx + s * 2;
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
            }
        }

        var mesh = new Mesh { name = "ProceduralGiantKelp" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Builds a swaying 7-blade Seagrass & Sea-Fan reef tuft.</summary>
    private static Mesh BuildSeagrassTuftMesh()
    {
        var verts = new List<Vector3>(128);
        var uvs = new List<Vector2>(128);
        var cols = new List<Color>(128);
        var tris = new List<int>(192);

        const int blades = 7;
        const int segs = 3;
        for (int b = 0; b < blades; b++)
        {
            float ang = (b / (float)blades) * Mathf.PI * 2f + b * 0.41f;
            Vector3 outDir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
            Vector3 side = new Vector3(-outDir.z, 0f, outDir.x);
            float h = 1.25f + (b % 3) * 0.42f;
            float lean = 0.25f + (b % 2) * 0.30f;

            int baseIdx = verts.Count;
            for (int s = 0; s <= segs; s++)
            {
                float t = s / (float)segs;
                float w = Mathf.Lerp(0.11f, 0.015f, t);
                Vector3 c = outDir * (0.15f + t * t * lean) + Vector3.up * (t * h);
                verts.Add(c - side * w);
                verts.Add(c + side * w);
                uvs.Add(new Vector2(0f, t));
                uvs.Add(new Vector2(1f, t));
                cols.Add(new Color(0.9f, t, 0.9f, 1f));
                cols.Add(new Color(0.9f, t, 0.9f, 1f));
            }
            for (int s = 0; s < segs; s++)
            {
                int a = baseIdx + s * 2;
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(a + 2); tris.Add(a + 3);
            }
        }

        var mesh = new Mesh { name = "ProceduralSeagrassTuft" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Builds a multi-chimney hollow Barrel / Tube Sponge colony (iconic GTA 6 scuba cave silhouette).</summary>
    private static Mesh BuildTubeSpongeClusterMesh()
    {
        var verts = new List<Vector3>(320);
        var uvs = new List<Vector2>(320);
        var tris = new List<int>(640);

        // 4 clustered organic tubes at varying heights & natural tilts
        Vector3[] offsets = { Vector3.zero, new Vector3(0.45f, 0f, 0.22f), new Vector3(-0.42f, 0f, 0.28f), new Vector3(0.08f, 0f, -0.45f) };
        Vector3[] tilts = { new Vector3(0.05f, 1f, 0.04f), new Vector3(0.28f, 1f, 0.14f), new Vector3(-0.26f, 1f, 0.18f), new Vector3(0.06f, 1f, -0.32f) };
        float[] heights = { 2.35f, 1.75f, 1.50f, 1.25f };
        float[] radii = { 0.34f, 0.27f, 0.24f, 0.22f };

        const int ringSegs = 8;
        const int heightSegs = 5;

        for (int t = 0; t < offsets.Length; t++)
        {
            Vector3 axis = tilts[t].normalized;
            Vector3 right = Vector3.Cross(axis, Vector3.forward);
            if (right.sqrMagnitude < 0.01f) right = Vector3.right;
            right.Normalize();
            Vector3 fwd = Vector3.Cross(right, axis).normalized;

            int baseIdx = verts.Count;
            for (int hs = 0; hs <= heightSegs; hs++)
            {
                float v = hs / (float)heightSegs;
                // Slightly bulge mid-barrel, flare slightly at osculum rim, then dip inward for hollow lip
                bool innerLip = hs == heightSegs;
                float hNorm = innerLip ? 0.88f : v / ((heightSegs - 1f) / heightSegs);
                float rProfile = innerLip
                    ? radii[t] * 0.62f
                    : radii[t] * (0.78f + 0.32f * Mathf.Sin(hNorm * Mathf.PI * 0.85f));
                Vector3 center = offsets[t] + axis * (hNorm * heights[t]);

                for (int rs = 0; rs <= ringSegs; rs++)
                {
                    float u = rs / (float)ringSegs;
                    float ang = u * Mathf.PI * 2f;
                    float rib = 1f + 0.08f * Mathf.Sin(ang * 5f + t) * Mathf.Sin(hNorm * 7f);
                    Vector3 radial = (right * Mathf.Cos(ang) + fwd * Mathf.Sin(ang)) * (rProfile * rib);
                    verts.Add(center + radial);
                    uvs.Add(new Vector2(u * 2f, v * 2f));
                }
            }

            int stride = ringSegs + 1;
            for (int hs = 0; hs < heightSegs; hs++)
            {
                for (int rs = 0; rs < ringSegs; rs++)
                {
                    int a = baseIdx + hs * stride + rs;
                    int b = a + stride;
                    tris.Add(a); tris.Add(b); tris.Add(a + 1);
                    tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
                }
            }
        }

        var mesh = new Mesh { name = "ProceduralTubeSpongeCluster" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Builds a sculpted, craggy 3D Volcanic Basalt Archway (~21m span, ~11m tall) with organic rock ridges.</summary>
    private static Mesh BuildBasaltRockArchMesh()
    {
        var verts = new List<Vector3>(512);
        var uvs = new List<Vector2>(512);
        var tris = new List<int>(1536);

        const int arcSteps = 18;
        const int tubeSteps = 10;
        const float spanX = 11.5f;  // ~23m outer span, ~16m clear swim-through opening
        const float archH = 10.5f;

        for (int i = 0; i <= arcSteps; i++)
        {
            float t = i / (float)arcSteps;
            float ang = t * Mathf.PI; // 0 (right pillar) -> PI/2 (crown) -> PI (left pillar)
            Vector3 center = new Vector3(Mathf.Cos(ang) * spanX, Mathf.Sin(ang) * archH - 1.0f, 0f);
            Vector3 tangent = new Vector3(-Mathf.Sin(ang) * spanX, Mathf.Cos(ang) * archH, 0f).normalized;
            Vector3 radialOut = new Vector3(tangent.y, -tangent.x, 0f).normalized;
            Vector3 sideZ = Vector3.forward;

            // Thick sturdy rock pillars tapering slightly into a rugged bridge crown
            float baseRadius = Mathf.Lerp(3.6f, 2.25f, Mathf.Sin(ang));

            for (int j = 0; j <= tubeSteps; j++)
            {
                float u = j / (float)tubeSteps;
                float phi = u * Mathf.PI * 2f;
                Vector3 localDir = radialOut * Mathf.Cos(phi) + sideZ * (Mathf.Sin(phi) * 1.25f);

                // Multi-octave organic basalt crag displacement
                Vector3 rawPos = center + localDir * baseRadius;
                float crag =
                    Mathf.PerlinNoise(rawPos.x * 0.22f + 13.7f, rawPos.y * 0.22f + rawPos.z * 0.22f) * 0.95f +
                    Mathf.PerlinNoise(rawPos.x * 0.55f + 41.2f, rawPos.z * 0.55f - rawPos.y * 0.35f) * 0.42f;
                float disp = (crag - 0.68f) * 2.15f;

                verts.Add(rawPos + localDir.normalized * disp);
                uvs.Add(new Vector2(t * 4.5f, u * 2.5f));
            }
        }

        int stride = tubeSteps + 1;
        for (int i = 0; i < arcSteps; i++)
        {
            for (int j = 0; j < tubeSteps; j++)
            {
                int a = i * stride + j;
                int b = a + stride;
                tris.Add(a); tris.Add(a + 1); tris.Add(b);
                tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
            }
        }

        var mesh = new Mesh { name = "ProceduralBasaltRockArch" };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static Mesh BuildOceanSurfaceGridMesh(int segments, float size)
    {
        int stride = segments + 1;
        var verts = new Vector3[stride * stride];
        var uvs = new Vector2[stride * stride];
        var tris = new int[segments * segments * 6];
        float half = size * 0.5f;

        for (int z = 0; z < stride; z++)
        {
            float vz = z / (float)segments;
            for (int x = 0; x < stride; x++)
            {
                float vx = x / (float)segments;
                int idx = z * stride + x;
                verts[idx] = new Vector3(vx * size - half, 0f, vz * size - half);
                uvs[idx] = new Vector2(vx, vz);
            }
        }

        int t = 0;
        for (int z = 0; z < segments; z++)
        {
            for (int x = 0; x < segments; x++)
            {
                int a = z * stride + x;
                int b = a + stride;
                tris[t++] = a; tris[t++] = a + 1; tris[t++] = b;
                tris[t++] = a + 1; tris[t++] = b + 1; tris[t++] = b;
            }
        }

        var mesh = new Mesh { name = "ProceduralOceanSurfaceGrid" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
