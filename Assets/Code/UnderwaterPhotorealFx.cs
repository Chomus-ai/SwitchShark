using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Cross-platform URP-native photorealistic underwater rendering layer (Windows D3D12 + macOS Metal + Linux Vulkan/OpenGL):
///   1. ONE Unified Height-Driven 3-Zone Ocean Volume (Sunlight -> Twilight -> Midnight) controlling
///      VolumetricFogVolumeComponent, HDR ACES Tonemapping, Bioluminescent Bloom, ColorAdjustments,
///      ChromaticAberration, and Vignette smoothly from camera world Y — eliminating conflicting 2-volume seams.
///   2. Up to 14 real 3D Volumetric Underwater God-Ray Shafts slicing down from the surface (scaled by AdaptiveGraphicsProfile).
///   3. Procedural seamless Voronoi Underwater Caustics Light Cookie projected over creatures and seabed canyons.
///   4. Subtle Lantern Shark ventral bioluminescent bounce light (zero metallic specular glare, zero shadows).
///
/// Automatically added by GameManager; requires zero manual scene setup.
/// </summary>
public class UnderwaterPhotorealFx : MonoBehaviour
{
    private const int MaxBeamCount = 14;
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private static readonly int IntensityId = Shader.PropertyToID("_Intensity");

    /// <summary>Cached 0..1 surface light presence read by UnderwaterRayTracingFeature with zero GC.</summary>
    public static float CurrentLightPresence { get; private set; } = 0.85f;

    private struct OceanZoneVolumeLook
    {
        public Color volFogTint;
        public float volFogDensity;
        public float volFogAttenuation;
        public float volFogScattering;
        public float postExposure;
        public float contrast;
        public float saturation;
        public Color colorFilter;
        public float bloomThreshold;
        public float bloomIntensity;
        public float bloomScatter;
        public float vignetteIntensity;
    }

    // UX-balanced 3-layer ocean optical absorption (distinct depth progression, always readable down to 1,800 m):
    private static readonly OceanZoneVolumeLook SunlightLook = new OceanZoneVolumeLook
    {
        volFogTint = new Color(0.12f, 0.54f, 0.60f, 1f),
        volFogDensity = 0.08f,
        volFogAttenuation = 115f,
        volFogScattering = 0.42f,
        postExposure = 0.58f,
        contrast = 9f,
        saturation = 12f,
        colorFilter = new Color(0.96f, 1.0f, 0.99f, 1f),
        bloomThreshold = 1.08f,
        bloomIntensity = 0.30f,
        bloomScatter = 0.65f,
        vignetteIntensity = 0.07f,
    };

    private static readonly OceanZoneVolumeLook TwilightLook = new OceanZoneVolumeLook
    {
        volFogTint = new Color(0.055f, 0.24f, 0.44f, 1f),
        volFogDensity = 0.11f,
        volFogAttenuation = 82f,
        volFogScattering = 0.45f,
        postExposure = 0.54f,
        contrast = 10f,
        saturation = 10f,
        colorFilter = new Color(0.92f, 0.97f, 1.0f, 1f),
        bloomThreshold = 1.00f,
        bloomIntensity = 0.38f,
        bloomScatter = 0.68f,
        vignetteIntensity = 0.11f,
    };

    private static readonly OceanZoneVolumeLook MidnightLook = new OceanZoneVolumeLook
    {
        volFogTint = new Color(0.034f, 0.11f, 0.22f, 1f),
        volFogDensity = 0.13f,
        volFogAttenuation = 62f,
        volFogScattering = 0.46f,
        postExposure = 0.62f,
        contrast = 8f,
        saturation = 10f,
        colorFilter = new Color(0.90f, 0.96f, 1.0f, 1f),
        bloomThreshold = 0.94f,
        bloomIntensity = 0.48f,
        bloomScatter = 0.70f,
        vignetteIntensity = 0.14f,
    };

    private GameManager gm;
    private Transform sharkT;
    private Transform fxRoot;

    // ONE unified height-driven 3-zone Global Volume (binds to scene's "Ocean Depth Volume" when present)
    private Volume unifiedVolume;
    private bool ownsVolumeGo;
    private VolumeProfile originalSharedProfile;
    private VolumeProfile volumeProfile;
    private VolumetricFogVolumeComponent volFog;
    private Bloom bloom;
    private ColorAdjustments colorAdj;
    private Vignette vignette;
    private ChromaticAberration chromAb;

    // 3D volumetric god-ray light shafts
    private Transform beamRing;
    private Material beamMat;
    private Mesh beamMesh;
    private Transform[] beams;
    private float[] beamPhases;

    // Animated underwater caustic cookie
    private Texture2D causticCookie;
    private Light primarySunLight;
    private bool ownsSunCookie;

    // Subtle forward ventral photophore bounce (no tail light, zero metallic glare)
    private Light bellyGlowLight;

    private void Start()
    {
        AdaptiveGraphicsProfile.EnsureExists();

        gm = GetComponent<GameManager>();
        if (gm == null) gm = FindAnyObjectByType<GameManager>();
        if (gm == null || gm.Shark == null) { enabled = false; return; }

        sharkT = gm.Shark.transform;
        fxRoot = new GameObject("Underwater Photoreal FX").transform;

        SetupUnifiedOceanVolume();
        SetupVolumetricGodRays();
        SetupCausticLightCookie();
        SetupHeroSharkBioluminescence();

        if (GetComponent<UnderwaterEcosystemProps>() == null)
            gameObject.AddComponent<UnderwaterEcosystemProps>();
    }

    private void OnDestroy()
    {
        if (ownsSunCookie && primarySunLight != null && primarySunLight.cookie == causticCookie)
            primarySunLight.cookie = null;
        if (causticCookie != null) Destroy(causticCookie);
        if (beamMat != null) Destroy(beamMat);
        if (beamMesh != null) Destroy(beamMesh);
        if (unifiedVolume != null)
        {
            if (ownsVolumeGo)
                Destroy(unifiedVolume.gameObject);
            else
                unifiedVolume.sharedProfile = originalSharedProfile;
        }
        if (volumeProfile != null) Destroy(volumeProfile);
        if (bellyGlowLight != null) Destroy(bellyGlowLight.gameObject);
        if (fxRoot != null) Destroy(fxRoot.gameObject);
    }

    // ------------------------------------------------------------------ 1. ONE Unified Height-Driven 3-Zone Volume
    private void SetupUnifiedOceanVolume()
    {
        // Reuse the single scene "Ocean Depth Volume" when present so the Hierarchy stays clean (1 Volume total)
        Volume[] sceneVolumes = FindObjectsByType<Volume>(FindObjectsSortMode.None);
        for (int i = 0; i < sceneVolumes.Length; i++)
        {
            Volume v = sceneVolumes[i];
            if (v != null && v.isGlobal && v.gameObject.name == "Ocean Depth Volume")
            {
                unifiedVolume = v;
                break;
            }
        }

        if (unifiedVolume != null)
        {
            ownsVolumeGo = false;
            originalSharedProfile = unifiedVolume.sharedProfile;
            unifiedVolume.priority = 60f;
            unifiedVolume.weight = 1f;
        }
        else
        {
            var volumeGo = new GameObject("Ocean Depth Volume");
            volumeGo.transform.SetParent(fxRoot, false);
            unifiedVolume = volumeGo.AddComponent<Volume>();
            unifiedVolume.isGlobal = true;
            unifiedVolume.priority = 60f;
            unifiedVolume.weight = 1f;
            ownsVolumeGo = true;
        }

        // Runtime profile instance so Play Mode never modifies the serialized asset on disk
        volumeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
        volumeProfile.name = "OceanDepthVolumeProfile (Runtime)";
        unifiedVolume.sharedProfile = volumeProfile;

        // Volumetric Fog driven seamlessly across Sunlight -> Twilight -> Midnight
        volFog = volumeProfile.Add<VolumetricFogVolumeComponent>(true);
        volFog.enabled.Override(true);
        volFog.distance.Override(210f);
        volFog.baseHeight.Override(0f);
        volFog.maximumHeight.Override(550f);
        volFog.density.Override(TwilightLook.volFogDensity);
        volFog.attenuationDistance.Override(TwilightLook.volFogAttenuation);
        volFog.enableMainLightContribution.Override(true);
        volFog.anisotropy.Override(0.48f);
        volFog.scattering.Override(TwilightLook.volFogScattering);
        volFog.tint.Override(TwilightLook.volFogTint);
        volFog.enableAdditionalLightsContribution.Override(true);
        volFog.blurIterations.Override(2);
        volFog.maxSteps.Override(GetVolumetricFogSteps());

        var tone = volumeProfile.Add<Tonemapping>(true);
        tone.mode.overrideState = true;
        tone.mode.value = TonemappingMode.ACES;

        // Crisp edges (overrides legacy Global Volume's blurry 0.115 chromatic aberration)
        chromAb = volumeProfile.Add<ChromaticAberration>(true);
        chromAb.intensity.overrideState = true;
        chromAb.intensity.value = 0.015f;

        // True HDR Bioluminescent Bloom (soft glow around shark photophores, firefly squid, lanternfish & vents)
        bloom = volumeProfile.Add<Bloom>(true);
        bloom.threshold.overrideState = true;
        bloom.threshold.value = TwilightLook.bloomThreshold;
        bloom.intensity.overrideState = true;
        bloom.intensity.value = TwilightLook.bloomIntensity;
        bloom.scatter.overrideState = true;
        bloom.scatter.value = TwilightLook.bloomScatter;
        bloom.tint.overrideState = true;
        bloom.tint.value = new Color(0.76f, 0.94f, 1.0f, 1f);
        bloom.highQualityFiltering.overrideState = true;
        bloom.highQualityFiltering.value = AdaptiveGraphicsProfile.HighQualityBloom;

        colorAdj = volumeProfile.Add<ColorAdjustments>(true);
        colorAdj.postExposure.overrideState = true;
        colorAdj.postExposure.value = TwilightLook.postExposure;
        colorAdj.contrast.overrideState = true;
        colorAdj.contrast.value = TwilightLook.contrast;
        colorAdj.saturation.overrideState = true;
        colorAdj.saturation.value = TwilightLook.saturation;
        colorAdj.colorFilter.overrideState = true;
        colorAdj.colorFilter.value = TwilightLook.colorFilter;

        vignette = volumeProfile.Add<Vignette>(true);
        vignette.color.overrideState = true;
        vignette.color.value = new Color(0.01f, 0.03f, 0.08f, 1f);
        vignette.intensity.overrideState = true;
        vignette.intensity.value = TwilightLook.vignetteIntensity;
        vignette.smoothness.overrideState = true;
        vignette.smoothness.value = 0.50f;
    }

    private static int GetVolumetricFogSteps() => AdaptiveGraphicsProfile.CurrentTier switch
    {
        AdaptiveGraphicsProfile.VisualQualityTier.Ultra => 96,
        AdaptiveGraphicsProfile.VisualQualityTier.High => 64,
        AdaptiveGraphicsProfile.VisualQualityTier.Balanced => 40,
        _ => 24
    };

    private static OceanZoneVolumeLook EvaluateZoneVolume(float worldY)
    {
        // Matches UnderwaterAtmosphere.Evaluate(worldY) 1:1 so fog, volume & sky stay perfectly unified
        float t = Mathf.Clamp(OceanZones.DepthFraction(worldY) * 3f - 0.5f, 0f, 2f);
        return t < 1f
            ? LerpLook(SunlightLook, TwilightLook, Smooth(t))
            : LerpLook(TwilightLook, MidnightLook, Smooth(t - 1f));
    }

    private static float Smooth(float t) => t * t * (3f - 2f * t);

    private static OceanZoneVolumeLook LerpLook(OceanZoneVolumeLook a, OceanZoneVolumeLook b, float t) => new OceanZoneVolumeLook
    {
        volFogTint = Color.Lerp(a.volFogTint, b.volFogTint, t),
        volFogDensity = Mathf.Lerp(a.volFogDensity, b.volFogDensity, t),
        volFogAttenuation = Mathf.Lerp(a.volFogAttenuation, b.volFogAttenuation, t),
        volFogScattering = Mathf.Lerp(a.volFogScattering, b.volFogScattering, t),
        postExposure = Mathf.Lerp(a.postExposure, b.postExposure, t),
        contrast = Mathf.Lerp(a.contrast, b.contrast, t),
        saturation = Mathf.Lerp(a.saturation, b.saturation, t),
        colorFilter = Color.Lerp(a.colorFilter, b.colorFilter, t),
        bloomThreshold = Mathf.Lerp(a.bloomThreshold, b.bloomThreshold, t),
        bloomIntensity = Mathf.Lerp(a.bloomIntensity, b.bloomIntensity, t),
        bloomScatter = Mathf.Lerp(a.bloomScatter, b.bloomScatter, t),
        vignetteIntensity = Mathf.Lerp(a.vignetteIntensity, b.vignetteIntensity, t),
    };

    // ------------------------------------------------------------------ 2. Volumetric 3D God-Rays
    private void SetupVolumetricGodRays()
    {
        Material resMat = Resources.Load<Material>("UnderwaterGodRays");
        if (resMat != null)
        {
            beamMat = new Material(resMat) { name = "UnderwaterGodRays (Runtime)" };
        }
        else
        {
            Shader s = Shader.Find("SwitchShark/Underwater GodRays");
            if (s == null) return;
            beamMat = new Material(s) { name = "UnderwaterGodRays (Runtime)" };
        }

        beamMesh = BuildCrossedShaftMesh();
        beamRing = new GameObject("Volumetric GodRays").transform;
        beamRing.SetParent(fxRoot, false);

        beams = new Transform[MaxBeamCount];
        beamPhases = new float[MaxBeamCount];
        var rng = new System.Random(202607);

        for (int i = 0; i < MaxBeamCount; i++)
        {
            float angle = (i / (float)MaxBeamCount) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.35);
            float radius = Mathf.Lerp(15f, 44f, (float)rng.NextDouble());
            float width = Mathf.Lerp(8.5f, 15.5f, (float)rng.NextDouble());
            float height = Mathf.Lerp(52f, 80f, (float)rng.NextDouble());

            var go = new GameObject($"GodRay_{i:00}");
            go.transform.SetParent(beamRing, false);
            go.transform.localPosition = new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            go.transform.localRotation = Quaternion.Euler(
                Mathf.Lerp(9f, 16f, (float)rng.NextDouble()),
                (float)(rng.NextDouble() * 180.0),
                Mathf.Lerp(-8f, 8f, (float)rng.NextDouble()));
            go.transform.localScale = new Vector3(width, height, width);

            go.AddComponent<MeshFilter>().sharedMesh = beamMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = beamMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;

            beams[i] = go.transform;
            beamPhases[i] = (float)(rng.NextDouble() * 100.0);
        }
    }

    private static Mesh BuildCrossedShaftMesh()
    {
        var mesh = new Mesh { name = "VolumetricShaftQuad" };
        mesh.vertices = new[]
        {
            new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
            new Vector3(0.5f,  0.5f, 0f),  new Vector3(-0.5f, 0.5f, 0f),
            new Vector3(0f, -0.5f, -0.5f), new Vector3(0f, -0.5f, 0.5f),
            new Vector3(0f,  0.5f, 0.5f),  new Vector3(0f,  0.5f, -0.5f),
        };
        mesh.normals = new[]
        {
            Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward,
            Vector3.right,   Vector3.right,   Vector3.right,   Vector3.right,
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
            new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f),
        };
        mesh.triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5, 4, 7, 6 };
        mesh.RecalculateBounds();
        return mesh;
    }

    // ------------------------------------------------------------------ 3. Seamless Voronoi Caustics Cookie
    private void SetupCausticLightCookie()
    {
        Light[] lights = FindObjectsByType<Light>();
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] != null && lights[i].type == LightType.Directional && lights[i].isActiveAndEnabled)
            {
                primarySunLight = lights[i];
                break;
            }
        }
        if (primarySunLight == null || primarySunLight.cookie != null) return;

        causticCookie = GenerateSeamlessCausticCookie(256);
        primarySunLight.cookie = causticCookie;
        primarySunLight.cookieSize = 15f;
        ownsSunCookie = true;
    }

    private static Texture2D GenerateSeamlessCausticCookie(int size)
    {
        const int cells = 7;
        var rng = new System.Random(1337);
        var pts = new Vector2[cells * cells];
        for (int cy = 0; cy < cells; cy++)
        {
            for (int cx = 0; cx < cells; cx++)
            {
                pts[cy * cells + cx] = new Vector2(
                    cx + 0.15f + 0.70f * (float)rng.NextDouble(),
                    cy + 0.15f + 0.70f * (float)rng.NextDouble());
            }
        }

        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
        {
            name = "ProceduralCausticsCookie",
            wrapMode = TextureWrapMode.Repeat,
            filterMode = FilterMode.Bilinear
        };
        var pixels = new Color32[size * size];

        for (int y = 0; y < size; y++)
        {
            float v = (y / (float)size) * cells;
            int icy = Mathf.FloorToInt(v);
            for (int x = 0; x < size; x++)
            {
                float u = (x / (float)size) * cells;
                int icx = Mathf.FloorToInt(u);

                float d1 = 99f, d2 = 99f;
                for (int oy = -1; oy <= 1; oy++)
                {
                    int ny = (icy + oy + cells) % cells;
                    for (int ox = -1; ox <= 1; ox++)
                    {
                        int nx = (icx + ox + cells) % cells;
                        Vector2 p = pts[ny * cells + nx];
                        float dx = (icx + ox) - nx;
                        float dy = (icy + oy) - ny;
                        float dist = Vector2.Distance(new Vector2(u, v), new Vector2(p.x + dx, p.y + dy));
                        if (dist < d1) { d2 = d1; d1 = dist; }
                        else if (dist < d2) { d2 = dist; }
                    }
                }

                float edge = Mathf.Clamp01(1f - (d2 - d1) * 3.6f);
                float caustic = Mathf.Pow(edge, 2.3f);
                float val = Mathf.Lerp(0.42f, 1.0f, caustic);
                byte r = (byte)(Mathf.Clamp01(val * 0.90f) * 255f);
                byte g = (byte)(Mathf.Clamp01(val * 0.99f) * 255f);
                byte b = (byte)(Mathf.Clamp01(val) * 255f);
                pixels[y * size + x] = new Color32(r, g, b, 255);
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(true);
        return tex;
    }

    // ------------------------------------------------------------------ 4. Organic Bioluminescent Bounce
    private void SetupHeroSharkBioluminescence()
    {
        // Very subtle downward photophore bounce positioned 2.6m below the shark (lights nearby seabed rocks, never glares on shark skin)
        var bellyGo = new GameObject("LanternShark Belly Bioluminescence");
        bellyGo.transform.SetParent(sharkT, false);
        bellyGo.transform.localPosition = new Vector3(0f, -2.6f, 0.4f);
        bellyGlowLight = bellyGo.AddComponent<Light>();
        bellyGlowLight.type = LightType.Point;
        bellyGlowLight.color = new Color(0.22f, 0.82f, 0.84f);
        bellyGlowLight.range = 6.0f;
        bellyGlowLight.intensity = 0.28f;
        bellyGlowLight.shadows = LightShadows.None;
    }

    private void LateUpdate()
    {
        if (sharkT == null || gm == null) return;

        float now = Time.time;
        Transform camT = Camera.main != null ? Camera.main.transform : sharkT;
        float sampleY = camT.position.y;
        float depthFrac = OceanZones.DepthFraction(sampleY); // 0 = surface, 1 = seabed
        float daylight = gm.Daylight;
        float moonlight = gm.MoonLight;
        float lightPresence = Mathf.Max(daylight, 0.34f + 0.42f * moonlight);
        CurrentLightPresence = lightPresence;

        // 1. Update ONE unified height-driven 3-zone Ocean Volume (Sunlight / Twilight / Midnight)
        OceanZoneVolumeLook zoneLook = EvaluateZoneVolume(sampleY);

        if (volFog != null)
        {
            // Slightly soften volumetric tint at night while keeping all 3 zones clearly readable
            float nightDim = Mathf.Lerp(0.76f, 1.0f, lightPresence);
            volFog.tint.value = zoneLook.volFogTint * Mathf.Lerp(nightDim, 1.0f, depthFrac);
            volFog.density.value = zoneLook.volFogDensity;
            volFog.attenuationDistance.value = zoneLook.volFogAttenuation;
            volFog.scattering.value = zoneLook.volFogScattering;
            volFog.maxSteps.value = GetVolumetricFogSteps();
        }
        if (bloom != null)
        {
            bloom.threshold.value = zoneLook.bloomThreshold;
            bloom.intensity.value = zoneLook.bloomIntensity;
            bloom.scatter.value = zoneLook.bloomScatter;
            bloom.highQualityFiltering.value = AdaptiveGraphicsProfile.HighQualityBloom;
        }
        if (colorAdj != null)
        {
            colorAdj.postExposure.value = zoneLook.postExposure;
            colorAdj.contrast.value = zoneLook.contrast;
            colorAdj.saturation.value = zoneLook.saturation;
            colorAdj.colorFilter.value = zoneLook.colorFilter;
        }
        if (vignette != null)
            vignette.intensity.value = zoneLook.vignetteIntensity;

        // 2. Update volumetric god-ray ring (diagonal sunlit curtains anchored near upper water column)
        float upperFactor = Mathf.Clamp01(1f - Mathf.InverseLerp(0.14f, 0.74f, depthFrac));
        if (beamRing != null && beamMat != null)
        {
            int activeBeamBudget = Mathf.Clamp(AdaptiveGraphicsProfile.GodRayCount, 0, beams.Length);
            float intensity = upperFactor * lightPresence * 0.56f;
            bool showBeams = intensity > 0.015f && activeBeamBudget > 0;
            if (beamRing.gameObject.activeSelf != showBeams)
                beamRing.gameObject.SetActive(showBeams);

            if (showBeams)
            {
                float anchorY = Mathf.Clamp(sharkT.position.y + 18f, 44f, OceanZones.SurfaceY - 12f);
                beamRing.position = new Vector3(sharkT.position.x, anchorY, sharkT.position.z);
                Color dayCol = new Color(0.38f, 0.90f, 0.88f, 1f);
                Color moonCol = new Color(0.24f, 0.62f, 0.82f, 1f);
                beamMat.SetColor(ColorId, Color.Lerp(moonCol, dayCol, daylight));
                beamMat.SetFloat(IntensityId, intensity);

                for (int i = 0; i < beams.Length; i++)
                {
                    if (beams[i] == null) continue;
                    bool beamOn = i < activeBeamBudget;
                    if (beams[i].gameObject.activeSelf != beamOn)
                        beams[i].gameObject.SetActive(beamOn);
                    if (!beamOn) continue;

                    float sway = Mathf.Sin(now * 0.28f + beamPhases[i]) * 2.2f;
                    // Diagonal crepuscular shafts (~24 deg slant) matching GTA 6 & Crimson Desert ocean sunbeams
                    beams[i].localRotation = Quaternion.Euler(24f + sway * 0.35f, i * (180f / MaxBeamCount) + sway, -12f + sway * 0.5f);
                }
            }
        }

        // 3. Gentle downward ventral photophore pulse (no harsh tail glare)
        if (bellyGlowLight != null)
        {
            float pulse = 0.90f + 0.10f * Mathf.Sin(now * 1.9f);
            float bioStrength = Mathf.Lerp(0.26f, 0.46f, Mathf.Max(depthFrac, 1f - daylight * 0.65f));
            bellyGlowLight.intensity = bioStrength * pulse;
        }

        // 4. Gently drift caustic cookie projection on the primary sun light
        if (ownsSunCookie && primarySunLight != null)
        {
            primarySunLight.transform.position = new Vector3(
                Mathf.Sin(now * 0.25f) * 3.5f,
                primarySunLight.transform.position.y,
                Mathf.Cos(now * 0.21f) * 3.5f);
        }
    }
}
