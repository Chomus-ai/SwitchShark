using UnityEngine;

/// <summary>
/// Shared generator for high-detail 256x256 volumetric billowing underwater smoke textures and materials.
/// Packs baked 3D puff normals (RG), multi-octave billowing fBM wisp detail (B), and an organic soft
/// cloud silhouette (A) consumed by SwitchShark/Underwater Smoke Plume (with soft-depth blending).
/// </summary>
public static class UnderwaterSmokeUtils
{
    private static Texture2D sharedSmokeTex;

    /// <summary>Returns a shared, cached 256x256 volumetric smoke puff texture (RG=Normal, B=Detail, A=Mask).</summary>
    public static Texture2D GetOrCreateVolumetricSmokeTexture(int size = 256)
    {
        if (sharedSmokeTex != null) return sharedSmokeTex;

        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: true)
        {
            name = "VolumetricUnderwaterSmokeTex",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };

        float[,] height = new float[size, size];
        float[,] detail = new float[size, size];
        float invHalf = 2f / size;

        // Multi-lobe billowing cloud lobes (irregular puffy smoke silhouette instead of a flat circle!)
        Vector3[] lobes =
        {
            new Vector3( 0.00f,  0.02f, 0.62f),
            new Vector3(-0.24f,  0.16f, 0.44f),
            new Vector3( 0.25f,  0.12f, 0.42f),
            new Vector3(-0.18f, -0.22f, 0.42f),
            new Vector3( 0.20f, -0.18f, 0.40f),
            new Vector3( 0.02f,  0.28f, 0.36f),
            new Vector3(-0.04f, -0.28f, 0.34f),
        };

        for (int y = 0; y < size; y++)
        {
            float py = (y + 0.5f) * invHalf - 1f;
            for (int x = 0; x < size; x++)
            {
                float px = (x + 0.5f) * invHalf - 1f;

                // Domain-warped 4-octave billowing fBM for curling smoke filaments
                float wx = Fbm(px * 2.4f + 4.1f, py * 2.4f + 1.7f, 3) - 0.5f;
                float wy = Fbm(px * 2.4f + 9.3f, py * 2.4f + 6.2f, 3) - 0.5f;
                float fbm = Fbm((px + wx * 0.42f) * 3.2f + 12.7f, (py + wy * 0.42f) * 3.2f + 5.4f, 4);
                float billow = 1f - Mathf.Abs(fbm * 2f - 1f); // soft puffy ridges
                float fine = Fbm(px * 7.5f + 21.3f, py * 7.5f + 14.8f, 3);

                float lobeField = 0f;
                for (int i = 0; i < lobes.Length; i++)
                {
                    float dx = px - lobes[i].x;
                    float dy = py - lobes[i].y;
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / lobes[i].z;
                    float w = Mathf.Clamp01(1f - d * d);
                    lobeField = Mathf.Max(lobeField, w * w);
                }

                // Smooth radial safety falloff so UV borders are strictly 0 (zero quad seams)
                float r = Mathf.Sqrt(px * px + py * py);
                float borderFade = Mathf.SmoothStep(0.98f, 0.58f, r);

                float dVal = Mathf.Clamp01(billow * 0.68f + fine * 0.32f);
                float hVal = Mathf.Clamp01((lobeField * 0.72f + lobeField * dVal * 0.52f) * borderFade);

                height[y, x] = hVal;
                detail[y, x] = dVal;
            }
        }

        // Compute smooth 3D surface normals from the cloud heightfield (RG = Normal XY, B = Detail, A = Mask)
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            int ym = Mathf.Max(0, y - 2);
            int yp = Mathf.Min(size - 1, y + 2);
            for (int x = 0; x < size; x++)
            {
                int xm = Mathf.Max(0, x - 2);
                int xp = Mathf.Min(size - 1, x + 2);

                float dhdx = (height[y, xp] - height[y, xm]) * 3.8f;
                float dhdy = (height[yp, x] - height[ym, x]) * 3.8f;
                Vector3 n = new Vector3(-dhdx, -dhdy, 1f).normalized;

                byte rByte = (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255);
                byte gByte = (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255);
                byte bByte = (byte)Mathf.Clamp(Mathf.RoundToInt(detail[y, x] * 255f), 0, 255);
                byte aByte = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Pow(height[y, x], 0.85f) * 255f), 0, 255);
                pixels[y * size + x] = new Color32(rByte, gByte, bByte, aByte);
            }
        }

        tex.SetPixels32(pixels);
        tex.Apply(updateMipmaps: true, makeNoLongerReadable: false);
        sharedSmokeTex = tex;
        return tex;
    }

    /// <summary>Creates a standalone-safe volumetric underwater smoke material using SwitchShark/Underwater Smoke Plume.</summary>
    public static Material CreateVolumetricSmokeMaterial(string name, float softFadeDist = 2.2f,
        float turbulence = 0.58f, float topLightBoost = 0.72f, float rimScatter = 0.45f)
    {
        Texture2D tex = GetOrCreateVolumetricSmokeTexture(256);

        // Prefer Resources material so Standalone Builds never strip the custom shader!
        Material res = Resources.Load<Material>("UnderwaterSmokePlume");
        Material mat;
        if (res != null && res.shader != null && res.shader.isSupported)
        {
            mat = new Material(res) { name = name };
        }
        else
        {
            Shader s = Shader.Find("SwitchShark/Underwater Smoke Plume");
            if (s == null || !s.isSupported)
                s = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Particles/Unlit");
            mat = new Material(s) { name = name };
        }

        mat.mainTexture = tex;
        if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);
        if (mat.HasProperty("_SoftFadeDist")) mat.SetFloat("_SoftFadeDist", softFadeDist);
        if (mat.HasProperty("_Turbulence")) mat.SetFloat("_Turbulence", turbulence);
        if (mat.HasProperty("_TopLightBoost")) mat.SetFloat("_TopLightBoost", topLightBoost);
        if (mat.HasProperty("_RimScatter")) mat.SetFloat("_RimScatter", rimScatter);
        mat.renderQueue = 3002;
        return mat;
    }

    private static float Hash2D(int x, int y)
    {
        uint h = (uint)(x * 374761393 + y * 668265263);
        h = (h ^ (h >> 13)) * 1274126177u;
        return ((h ^ (h >> 16)) & 0x00FFFFFFu) / 16777215f;
    }

    private static float ValueNoise(float x, float y)
    {
        int ix = Mathf.FloorToInt(x);
        int iy = Mathf.FloorToInt(y);
        float fx = x - ix;
        float fy = y - iy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);

        float a = Hash2D(ix, iy);
        float b = Hash2D(ix + 1, iy);
        float c = Hash2D(ix, iy + 1);
        float d = Hash2D(ix + 1, iy + 1);
        return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
    }

    private static float Fbm(float x, float y, int octaves)
    {
        float sum = 0f;
        float amp = 0.5f;
        float freq = 1f;
        float norm = 0f;
        for (int i = 0; i < octaves; i++)
        {
            sum += ValueNoise(x * freq, y * freq) * amp;
            norm += amp;
            freq *= 2.05f;
            amp *= 0.5f;
        }
        return sum / Mathf.Max(norm, 1e-4f);
    }
}
