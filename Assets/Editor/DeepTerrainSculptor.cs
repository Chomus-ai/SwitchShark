using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Sculpts dramatic abyssal relief into the Midnight Zone terrain:
///   - Natural volcanic canyon ridges and seabed gullies (breaks up flat deep plains)
///   - Sunken Brine Crater Basins with raised salt/carbonate lips (where DeepSeaHazards fills mirror-like Brine Pools)
///   - Steep terraced cliff drop-offs plunging into deep basins (where DeepSeaHazards pours Underwater Brine Waterfalls)
/// Leaves the player's starting corridor and all Twilight / Sunlit slopes untouched.
///
/// Menu: SwitchShark > Sculpt Deep Sea Brine Basins &amp; Canyons
/// </summary>
[InitializeOnLoad]
public static class DeepTerrainSculptor
{
    private const string AutoRequest = "Temp/sculpt_deep_terrain.request";
    private const string DoneMarker = "Temp/sculpt_deep_terrain.done";

    static DeepTerrainSculptor()
    {
        EditorApplication.delayCall += RunPending;
    }

    private static void RunPending()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
        {
            if (File.Exists(AutoRequest)) EditorApplication.delayCall += RunPending;
            return;
        }
        if (!File.Exists(AutoRequest)) return;
        File.Delete(AutoRequest);
        SculptDeepTerrain();
    }

    [MenuItem("SwitchShark/Sculpt Deep Sea Brine Basins & Canyons")]
    public static void SculptDeepTerrain()
    {
        Terrain terrain = UnityEngine.Object.FindAnyObjectByType<Terrain>();
        if (terrain == null || terrain.terrainData == null)
        {
            Debug.LogError("[DeepTerrainSculptor] No active Terrain found in the scene.");
            return;
        }

        TerrainData data = terrain.terrainData;
        Undo.RegisterCompleteObjectUndo(data, "Sculpt Deep Sea Brine Basins & Canyons");

        int res = data.heightmapResolution;
        float[,] heights = data.GetHeights(0, 0, res, res);
        Vector3 tPos = terrain.transform.position;
        Vector3 tSize = data.size;
        float invMaxH = tSize.y > 0.01f ? 1f / tSize.y : 1f;

        SharkRise shark = UnityEngine.Object.FindAnyObjectByType<SharkRise>();
        Vector2 startXZ = shark != null
            ? new Vector2(shark.transform.position.x, shark.transform.position.z)
            : new Vector2(tPos.x + tSize.x * 0.5f, tPos.z + tSize.z * 0.5f);

        float midnightTop = OceanZones.MidnightTopY;
        var rng = new System.Random(330199);

        // 1. Add natural abyssal ridged seabed relief across deep flats (y < MidnightTopY - 6 m).
        for (int z = 0; z < res; z++)
        {
            float wz = tPos.z + (z / (float)(res - 1)) * tSize.z;
            for (int x = 0; x < res; x++)
            {
                float wx = tPos.x + (x / (float)(res - 1)) * tSize.x;
                float worldY = tPos.y + heights[z, x] * tSize.y;
                if (worldY >= midnightTop - 4f) continue;

                float dStart = Vector2.Distance(new Vector2(wx, wz), startXZ);
                float startMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(32f, 68f, dStart));
                float depthMask = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(midnightTop - 4f, midnightTop - 16f, worldY));
                float mask = startMask * depthMask;
                if (mask <= 0.001f) continue;

                // Multi-octave abyssal canyon ridges + seabed ripples
                float n1 = Mathf.PerlinNoise(wx * 0.012f + 13.7f, wz * 0.012f + 41.2f);
                float ridge = 1f - Mathf.Abs(n1 * 2f - 1f);
                ridge = ridge * ridge;
                float n2 = Mathf.PerlinNoise(wx * 0.036f + 77.1f, wz * 0.036f + 19.4f) - 0.5f;
                float delta = ((ridge - 0.35f) * 7.5f + n2 * 2.4f) * mask;

                float nextY = Mathf.Clamp(worldY + delta, tPos.y + 0.3f, midnightTop - 4.5f);
                heights[z, x] = Mathf.Clamp01((nextY - tPos.y) * invMaxH);
            }
        }

        // 2. Carve 12 sunken Brine Pool crater basins (depressed lake floor + raised rim lip).
        int basinsCarved = 0;
        for (int attempt = 0; attempt < 260 && basinsCarved < 12; attempt++)
        {
            float cx = Mathf.Lerp(tPos.x + 55f, tPos.x + tSize.x - 55f, (float)rng.NextDouble());
            float cz = Mathf.Lerp(tPos.z + 55f, tPos.z + tSize.z - 55f, (float)rng.NextDouble());
            float dStart = Vector2.Distance(new Vector2(cx, cz), startXZ);
            if (dStart < 55f) continue;
            if (basinsCarved < 2 && dStart > 165f) continue; // put 2 discoverable basins near start

            int gx = Mathf.Clamp(Mathf.RoundToInt((cx - tPos.x) / tSize.x * (res - 1)), 0, res - 1);
            int gz = Mathf.Clamp(Mathf.RoundToInt((cz - tPos.z) / tSize.z * (res - 1)), 0, res - 1);
            float baseY = tPos.y + heights[gz, gx] * tSize.y;
            if (baseY < tPos.y + 3.5f || baseY > midnightTop - 13f) continue;

            float radius = Mathf.Lerp(16f, 24f, (float)rng.NextDouble());
            float bowlDepth = Mathf.Lerp(3.2f, 4.8f, (float)rng.NextDouble());
            float rimLift = Mathf.Lerp(1.6f, 2.6f, (float)rng.NextDouble());
            StampBrineBasin(heights, res, tPos, tSize, invMaxH, cx, cz, radius, bowlDepth, rimLift, midnightTop - 5f);
            basinsCarved++;
        }

        // 3. Sculpt 8 steep terraced cliff drop-offs for dramatic Underwater Brine Waterfalls.
        int cliffsCarved = 0;
        for (int attempt = 0; attempt < 260 && cliffsCarved < 8; attempt++)
        {
            float cx = Mathf.Lerp(tPos.x + 70f, tPos.x + tSize.x - 70f, (float)rng.NextDouble());
            float cz = Mathf.Lerp(tPos.z + 70f, tPos.z + tSize.z - 70f, (float)rng.NextDouble());
            float dStart = Vector2.Distance(new Vector2(cx, cz), startXZ);
            if (dStart < 60f) continue;
            if (cliffsCarved < 2 && dStart > 180f) continue;

            int gx = Mathf.Clamp(Mathf.RoundToInt((cx - tPos.x) / tSize.x * (res - 1)), 0, res - 1);
            int gz = Mathf.Clamp(Mathf.RoundToInt((cz - tPos.z) / tSize.z * (res - 1)), 0, res - 1);
            float baseY = tPos.y + heights[gz, gx] * tSize.y;
            if (baseY > midnightTop - 15f) continue;

            float dirAngle = (float)rng.NextDouble() * Mathf.PI * 2f;
            Vector2 flowDir = new Vector2(Mathf.Cos(dirAngle), Mathf.Sin(dirAngle));
            StampWaterfallCliff(heights, res, tPos, tSize, invMaxH, cx, cz, flowDir, midnightTop - 4f);
            cliffsCarved++;
        }

        data.SetHeights(0, 0, heights);
        EditorUtility.SetDirty(data);
        AssetDatabase.SaveAssets();

        string summary = $"Sculpted deep-sea terrain: {basinsCarved} brine crater basins, {cliffsCarved} waterfall cliffs (res={res}).";
        Debug.Log("[DeepTerrainSculptor] " + summary);
        Directory.CreateDirectory("Temp");
        File.WriteAllText(DoneMarker, summary);
    }

    private static void StampBrineBasin(float[,] heights, int res, Vector3 tPos, Vector3 tSize, float invMaxH,
                                        float cx, float cz, float radius, float bowlDepth, float rimLift, float maxY)
    {
        float outerR = radius * 1.55f;
        int minX = Mathf.Max(0, Mathf.FloorToInt((cx - outerR - tPos.x) / tSize.x * (res - 1)));
        int maxX = Mathf.Min(res - 1, Mathf.CeilToInt((cx + outerR - tPos.x) / tSize.x * (res - 1)));
        int minZ = Mathf.Max(0, Mathf.FloorToInt((cz - outerR - tPos.z) / tSize.z * (res - 1)));
        int maxZ = Mathf.Min(res - 1, Mathf.CeilToInt((cz + outerR - tPos.z) / tSize.z * (res - 1)));

        for (int z = minZ; z <= maxZ; z++)
        {
            float wz = tPos.z + (z / (float)(res - 1)) * tSize.z;
            for (int x = minX; x <= maxX; x++)
            {
                float wx = tPos.x + (x / (float)(res - 1)) * tSize.x;
                float dist = Vector2.Distance(new Vector2(wx, wz), new Vector2(cx, cz));
                if (dist >= outerR) continue;

                float worldY = tPos.y + heights[z, x] * tSize.y;
                float u = dist / radius;
                float delta;
                if (u < 1.0f)
                {
                    // Smooth bowl depression in the center, rising into crater lip near u = 1.0
                    float bowl = Mathf.Cos(u * Mathf.PI * 0.5f);
                    delta = -bowlDepth * bowl * bowl + rimLift * Mathf.Pow(u, 3f);
                }
                else
                {
                    float rimT = Mathf.Clamp01((outerR - dist) / (outerR - radius));
                    delta = rimLift * Mathf.SmoothStep(0f, 1f, rimT);
                }
                float nextY = Mathf.Clamp(worldY + delta, tPos.y + 0.25f, maxY);
                heights[z, x] = Mathf.Clamp01((nextY - tPos.y) * invMaxH);
            }
        }
    }

    private static void StampWaterfallCliff(float[,] heights, int res, Vector3 tPos, Vector3 tSize, float invMaxH,
                                            float cx, float cz, Vector2 flowDir, float maxY)
    {
        // Raised cliff terrace behind (cx, cz) dropping sharply into a sunken plunge basin 22 m ahead along flowDir.
        Vector2 crest = new Vector2(cx, cz) - flowDir * 11f;
        Vector2 plunge = new Vector2(cx, cz) + flowDir * 13f;
        float span = 34f;
        int minX = Mathf.Max(0, Mathf.FloorToInt((cx - span - tPos.x) / tSize.x * (res - 1)));
        int maxX = Mathf.Min(res - 1, Mathf.CeilToInt((cx + span - tPos.x) / tSize.x * (res - 1)));
        int minZ = Mathf.Max(0, Mathf.FloorToInt((cz - span - tPos.z) / tSize.z * (res - 1)));
        int maxZ = Mathf.Min(res - 1, Mathf.CeilToInt((cz + span - tPos.z) / tSize.z * (res - 1)));

        for (int z = minZ; z <= maxZ; z++)
        {
            float wz = tPos.z + (z / (float)(res - 1)) * tSize.z;
            for (int x = minX; x <= maxX; x++)
            {
                float wx = tPos.x + (x / (float)(res - 1)) * tSize.x;
                Vector2 p = new Vector2(wx, wz);
                float worldY = tPos.y + heights[z, x] * tSize.y;

                float dCrest = Vector2.Distance(p, crest);
                float dPlunge = Vector2.Distance(p, plunge);
                float delta = 0f;
                if (dCrest < 22f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, 1f - dCrest / 22f);
                    delta += 12.5f * t;
                }
                if (dPlunge < 18f)
                {
                    float t = Mathf.SmoothStep(0f, 1f, 1f - dPlunge / 18f);
                    delta -= 4.2f * t;
                }
                if (Mathf.Abs(delta) < 0.01f) continue;

                float nextY = Mathf.Clamp(worldY + delta, tPos.y + 0.25f, maxY);
                heights[z, x] = Mathf.Clamp01((nextY - tPos.y) * invMaxH);
            }
        }
    }
}
