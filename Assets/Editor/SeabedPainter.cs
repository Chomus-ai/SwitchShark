using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Paints the seabed with the Coral Reef Decor Pack using the Terrain's own Trees and Details,
/// the same system as the Terrain "Paint Trees" / "Paint Details" brushes. After running it you
/// can keep painting or erasing by hand: select the Terrain, open the Paint Trees or Paint Details
/// tab and pick a prototype.
///
/// Zones follow the current game's seabed and arrival heights:
///   Upper third : reef clusters, kelp, rocks, shells and starfish
///   Middle third: sea fans, tube sponges, sea pens and rock
///   Lower third : scattered corals, sea pens, rocks and pebbles
/// Pebbles and rubble are spread everywhere so no zone looks clean.
///
/// Menu: SwitchShark > Paint Seabed (Coral Reef pack). Safe to run again: it replaces the painted
/// pack placements while preserving the terrain's other painted trees and details.
/// </summary>
public static class SeabedPainter
{
    const string Pack = "Assets/Coral Reef Decor Pack/Coral Reef Decor Pack - URP/Assets/Prefabs/SM_Seabed_";
    static float shelfY, deepY, surfaceY;
    static Vector2 startPatch, startForward;

    enum Zone { Deep, Slope, Shelf }

    class Rule
    {
        public string[] prefabs;
        public Zone[] zones;
        public int count;
        public Vector2 scale;
        public float maxSlope = 35f;
        public float cluster;     // 0 = spread evenly, 1 = only in clumps
        public int clusterSeed;
    }

    // Larger pieces: terrain trees.
    static readonly Rule[] Trees =
    {
        // Sunlit reef: corals grow in clumps on the shelf.
        new Rule { prefabs = new[] { "004_a", "004_b", "020_a", "020_b" }, zones = new[] { Zone.Shelf }, count = 110, scale = new Vector2(0.8f, 1.8f), cluster = 0.7f, clusterSeed = 1 },
        new Rule { prefabs = new[] { "005_a", "005_b", "010_a", "010_b" }, zones = new[] { Zone.Shelf }, count = 90, scale = new Vector2(0.8f, 1.6f), cluster = 0.7f, clusterSeed = 1 },
        new Rule { prefabs = new[] { "003", "008", "024", "009_a", "009_b" }, zones = new[] { Zone.Shelf }, count = 160, scale = new Vector2(0.7f, 1.5f), cluster = 0.7f, clusterSeed = 1 },
        new Rule { prefabs = new[] { "001", "007" }, zones = new[] { Zone.Shelf }, count = 70, scale = new Vector2(0.7f, 1.3f), cluster = 0.6f, clusterSeed = 1 },
        new Rule { prefabs = new[] { "023_a", "023_b" }, zones = new[] { Zone.Shelf }, count = 120, scale = new Vector2(0.5f, 0.85f), cluster = 0.8f, clusterSeed = 2 }, // kelp is 2.5 m tall: keep it under the surface
        // Twilight slope: sea fans and sponges on the rocky slope.
        new Rule { prefabs = new[] { "012", "013", "014", "015", "016_a", "016_b" }, zones = new[] { Zone.Slope }, count = 170, scale = new Vector2(0.8f, 1.8f), maxSlope = 65f, cluster = 0.4f, clusterSeed = 3 },
        new Rule { prefabs = new[] { "017_a", "017_b" }, zones = new[] { Zone.Slope, Zone.Shelf }, count = 70, scale = new Vector2(0.7f, 1.4f), maxSlope = 70f, cluster = 0.5f, clusterSeed = 4 },
        new Rule { prefabs = new[] { "018_a", "018_b" }, zones = new[] { Zone.Slope, Zone.Deep }, count = 90, scale = new Vector2(0.7f, 1.3f), cluster = 0.6f, clusterSeed = 5 },
        // Midnight floor: sparse cold-water corals.
        new Rule { prefabs = new[] { "030", "006" }, zones = new[] { Zone.Deep }, count = 60, scale = new Vector2(0.8f, 1.6f), cluster = 0.5f, clusterSeed = 6 },
        // Rocks everywhere, more on the slope.
        new Rule { prefabs = new[] { "019_a", "019_b", "022_a", "022_b", "028_a", "028_b", "011" }, zones = new[] { Zone.Slope }, count = 220, scale = new Vector2(1f, 3.5f), maxSlope = 50f },
        new Rule { prefabs = new[] { "019_a", "019_b", "022_a", "022_b", "028_a", "028_b", "011" }, zones = new[] { Zone.Deep }, count = 110, scale = new Vector2(0.8f, 3f) },
        new Rule { prefabs = new[] { "022_a", "022_b", "028_a", "028_b" }, zones = new[] { Zone.Shelf }, count = 70, scale = new Vector2(0.8f, 2.5f), cluster = 0.3f, clusterSeed = 1 },
    };

    // Small pieces: terrain details (instanced meshes, very dense, drawn near the camera).
    class DetailRule
    {
        public string prefab;
        public Zone[] zones;
        public int density;       // instances per detail cell at full strength
        public Vector2 scale;
        public float patchiness;  // 0 = everywhere, 1 = only in patches
        public int seed;
    }

    static readonly DetailRule[] Details =
    {
        new DetailRule { prefab = "021_a", zones = new[] { Zone.Deep, Zone.Slope, Zone.Shelf }, density = 2, scale = new Vector2(0.5f, 1.3f), patchiness = 0.4f, seed = 11 },
        new DetailRule { prefab = "021_b", zones = new[] { Zone.Deep, Zone.Slope, Zone.Shelf }, density = 2, scale = new Vector2(0.5f, 1.3f), patchiness = 0.4f, seed = 12 },
        new DetailRule { prefab = "025",   zones = new[] { Zone.Shelf }, density = 1, scale = new Vector2(0.7f, 1.2f), patchiness = 0.6f, seed = 13 },
        new DetailRule { prefab = "026",   zones = new[] { Zone.Shelf, Zone.Slope }, density = 1, scale = new Vector2(0.7f, 1.2f), patchiness = 0.6f, seed = 14 },
        new DetailRule { prefab = "027",   zones = new[] { Zone.Shelf, Zone.Slope, Zone.Deep }, density = 1, scale = new Vector2(0.3f, 0.5f), patchiness = 0.7f, seed = 15 },
    };

    const float PlayArea = 120f * 120f; // rule counts are per play area; scaled to the terrain's size

    [MenuItem("SwitchShark/Paint Seabed (Coral Reef pack)")]
    public static void PaintMenu()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Debug.Log(Paint());
    }

    public static string Paint()
    {
        Terrain terrain = Object.FindAnyObjectByType<Terrain>();
        if (terrain == null) throw new System.InvalidOperationException("No Terrain in the open scene.");
        TerrainData data = terrain.terrainData;
        if (!AssetDatabase.IsValidFolder("Assets/Coral Reef Decor Pack"))
            throw new System.InvalidOperationException("Import the Coral Reef Decor Pack from help-student-2 before painting.");

        GameManager manager = Object.FindAnyObjectByType<GameManager>();
        var managerFields = manager != null ? new SerializedObject(manager) : null;
        float floorY = managerFields != null ? managerFields.FindProperty("minHeight").floatValue : terrain.transform.position.y;
        surfaceY = managerFields != null ? managerFields.FindProperty("maxHeight").floatValue : OceanZones.SurfaceY;
        deepY = Mathf.Lerp(floorY, surfaceY, 1f / 3f);
        shelfY = Mathf.Lerp(floorY, surfaceY, 2f / 3f);
        Transform shark = managerFields != null ? managerFields.FindProperty("shark").objectReferenceValue as Transform : null;
        startPatch = shark != null ? new Vector2(shark.position.x, shark.position.z)
                                  : new Vector2(terrain.transform.position.x + data.size.x * 0.5f,
                                                terrain.transform.position.z + data.size.z * 0.5f);
        startForward = shark != null ? new Vector2(shark.forward.x, shark.forward.z).normalized : Vector2.up;

        Undo.RegisterCompleteObjectUndo(data, "Paint seabed");
        Undo.RegisterCompleteObjectUndo(terrain, "Paint seabed");
        // The current terrain is 1 km wide. Avoid scaling the old 120 m recipe
        // into nearly 100,000 large objects; concentrate most patches near play.
        float areaScale = Mathf.Clamp(data.size.x * data.size.z / PlayArea, 1f, 8f);
        int detailResolution = data.detailResolution > 0 ? data.detailResolution : 512;

        // --- Tree prototypes: keep the original corals for hand painting, add the pack pieces ---
        TreePrototype[] oldPrototypes = data.treePrototypes;
        TreeInstance[] oldTrees = data.treeInstances;
        var treeProtos = new List<TreePrototype>();
        var retainedIndices = new Dictionary<int, int>();
        for (int i = 0; i < oldPrototypes.Length; i++)
        {
            var prefab = oldPrototypes[i].prefab;
            if (prefab == null || prefab.name.StartsWith("SM_Seabed_")) continue;
            retainedIndices[i] = treeProtos.Count;
            treeProtos.Add(oldPrototypes[i]);
        }
        int packStart = treeProtos.Count;
        var treeIndex = new Dictionary<string, int>();
        var prefabHeights = new Dictionary<string, float>();
        foreach (string id in Trees.SelectMany(r => r.prefabs).Distinct())
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Pack}{id}.prefab");
            if (prefab == null) throw new System.InvalidOperationException($"Missing seabed prefab: {id}");
            treeIndex[id] = treeProtos.Count;
            treeProtos.Add(new TreePrototype { prefab = prefab, bendFactor = 0f });
            Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
            prefabHeights[id] = renderers.Length > 0 ? renderers.Max(r => r.bounds.max.y) - prefab.transform.position.y : 0f;
        }
        data.SetTreeInstances(System.Array.Empty<TreeInstance>(), false);
        data.treePrototypes = treeProtos.ToArray();

        // --- Tree instances ---
        var trees = new List<TreeInstance>();
        foreach (TreeInstance original in oldTrees)
        {
            if (!retainedIndices.TryGetValue(original.prototypeIndex, out int retained)) continue;
            TreeInstance instance = original;
            instance.prototypeIndex = retained;
            trees.Add(instance);
        }
        int retainedTrees = trees.Count;
        var rng = new System.Random(77);
        foreach (Rule rule in Trees)
        {
            int placed = 0, wanted = Mathf.RoundToInt(rule.count * areaScale);
            for (int attempt = 0; attempt < wanted * 60 && placed < wanted; attempt++)
            {
                Sample(data, terrain, rng, out float u, out float v);
                if (!Allowed(data, terrain, u, v, rule.zones, rule.maxSlope, out float y)) continue;
                if (rule.cluster > 0f && Clump(u, v, rule.clusterSeed) < rule.cluster * (float)rng.NextDouble()) continue;

                string id = rule.prefabs[rng.Next(rule.prefabs.Length)];
                if (!treeIndex.TryGetValue(id, out int index)) continue;
                float s = Mathf.Lerp(rule.scale.x, rule.scale.y, (float)rng.NextDouble());
                float heightScale = s * Mathf.Lerp(0.85f, 1.15f, (float)rng.NextDouble());
                if (y + terrain.transform.position.y + prefabHeights[id] * heightScale > surfaceY - 0.75f) continue;
                trees.Add(new TreeInstance
                {
                    prototypeIndex = index,
                    position = new Vector3(u, y / data.size.y, v),
                    widthScale = s,
                    heightScale = heightScale,
                    rotation = (float)rng.NextDouble() * Mathf.PI * 2f,
                    color = Color.white,
                    lightmapColor = Color.white,
                });
                placed++;
            }
        }
        data.SetTreeInstances(trees.ToArray(), true);

        // --- Detail prototypes: keep the original ones, add pebbles, shells and starfish ---
        var detailProtos = new List<DetailPrototype>();
        var retainedDetails = new List<int[,]>();
        DetailPrototype[] oldDetails = data.detailPrototypes;
        for (int i = 0; i < oldDetails.Length; i++)
        {
            DetailPrototype d = oldDetails[i];
            if (d.usePrototypeMesh ? d.prototype == null : d.prototypeTexture == null) continue;
            if (d.prototype != null && d.prototype.name.StartsWith("SM_Seabed_")) continue;
            detailProtos.Add(d);
            retainedDetails.Add(data.GetDetailLayer(0, 0, data.detailWidth, data.detailHeight, i));
        }
        int keptDetails = detailProtos.Count;
        foreach (DetailRule d in Details)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{Pack}{d.prefab}.prefab");
            if (prefab == null) throw new System.InvalidOperationException($"Missing detail prefab: {d.prefab}");
            detailProtos.Add(new DetailPrototype
            {
                prototype = prefab,
                usePrototypeMesh = true,
                renderMode = DetailRenderMode.VertexLit,
                useInstancing = true,
                minWidth = d.scale.x, maxWidth = d.scale.y,
                minHeight = d.scale.x, maxHeight = d.scale.y,
                noiseSpread = 0.3f,
                healthyColor = Color.white, dryColor = new Color(0.85f, 0.85f, 0.8f),
                alignToGround = 1f,
                positionJitter = 1f,
            });
        }
        data.detailPrototypes = detailProtos.ToArray();
        if (data.detailResolution == 0) data.SetDetailResolution(detailResolution, 16);

        int detailCount = 0;
        for (int layer = 0; layer < detailProtos.Count; layer++)
        {
            var map = layer < keptDetails ? retainedDetails[layer] : new int[detailResolution, detailResolution];
            if (layer >= keptDetails)
            {
                DetailRule d = Details[layer - keptDetails];
                var detailRng = new System.Random(450 + d.seed);
                float cellArea = data.size.x * data.size.z / (detailResolution * (float)detailResolution);
                for (int z = 0; z < detailResolution; z++)
                for (int x = 0; x < detailResolution; x++)
                {
                    float u = (x + 0.5f) / detailResolution, v = (z + 0.5f) / detailResolution;
                    if (!Allowed(data, terrain, u, v, d.zones, 40f, out _)) continue;
                    float patch = Clump(u, v, d.seed);
                    if (patch < d.patchiness * 0.6f) continue;
                    // Density is measured per square metre, independent of the
                    // terrain's detail resolution. Sparse cells avoid millions
                    // of overlapping pebbles on the 1 km terrain.
                    float expected = d.density * Mathf.Clamp01(patch * 1.5f) * cellArea * 0.12f;
                    int amount = Mathf.FloorToInt(expected);
                    map[z, x] = amount + (detailRng.NextDouble() < expected - amount ? 1 : 0);
                    detailCount += map[z, x];
                }
            }
            data.SetDetailLayer(0, 0, layer, map);
        }

        var terrainFields = new SerializedObject(terrain);
        terrainFields.FindProperty("m_IgnoreQualitySettings").boolValue = true;
        terrainFields.ApplyModifiedProperties();
        terrain.detailObjectDistance = 70f;
        terrain.treeDistance = 110f;          // the fog hides everything further away
        terrain.treeBillboardDistance = 110f; // no billboards: these prefabs are meshes with LODs
        terrain.treeMaximumFullLODCount = 1500;
        terrain.Flush();
        EditorUtility.SetDirty(terrain);
        EditorUtility.SetDirty(data);
        EditorSceneManager.MarkSceneDirty(terrain.gameObject.scene);
        AssetDatabase.SaveAssets();

        return $"SeabedPainter: {trees.Count - retainedTrees} new trees, {retainedTrees} retained trees, {treeIndex.Count} pack pieces, about {detailCount} small details " +
               $"({treeProtos.Count - packStart} tree and {Details.Length} detail prototypes added).";
    }

    static bool Allowed(TerrainData data, Terrain terrain, float u, float v, Zone[] zones, float maxSlope, out float y)
    {
        if (u < 0f || u > 1f || v < 0f || v > 1f) { y = 0f; return false; }
        y = data.GetInterpolatedHeight(u, v);
        float worldY = y + terrain.transform.position.y;
        Zone zone = worldY >= shelfY ? Zone.Shelf : worldY < deepY ? Zone.Deep : Zone.Slope;
        if (System.Array.IndexOf(zones, zone) < 0) return false;
        if (data.GetSteepness(u, v) > maxSlope) return false;
        if (worldY > surfaceY - 2.5f) return false; // keep a swim gap under the surface

        var p = new Vector2(u * data.size.x, v * data.size.z) + new Vector2(terrain.transform.position.x, terrain.transform.position.z);
        Vector2 fromStart = p - startPatch;
        if (fromStart.magnitude < 8f) return false;
        float ahead = Vector2.Dot(fromStart, startForward);
        float side = Mathf.Abs(fromStart.x * startForward.y - fromStart.y * startForward.x);
        return !(ahead > 0f && ahead < 32f && side < 4f);
    }

    static void Sample(TerrainData data, Terrain terrain, System.Random rng, out float u, out float v)
    {
        if (rng.NextDouble() < 0.65)
        {
            float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
            float radius = Mathf.Sqrt((float)rng.NextDouble()) * Mathf.Min(220f, Mathf.Min(data.size.x, data.size.z) * 0.45f);
            u = (startPatch.x + Mathf.Cos(angle) * radius - terrain.transform.position.x) / data.size.x;
            v = (startPatch.y + Mathf.Sin(angle) * radius - terrain.transform.position.z) / data.size.z;
        }
        else { u = (float)rng.NextDouble(); v = (float)rng.NextDouble(); }
    }

    /// <summary>0..1 noise that makes things grow in clumps rather than evenly.</summary>
    static float Clump(float u, float v, int seed) =>
        Mathf.Clamp01((Mathf.PerlinNoise(u * 9f + seed * 17.3f, v * 9f + seed * 5.1f) - 0.3f) / 0.5f);
}
