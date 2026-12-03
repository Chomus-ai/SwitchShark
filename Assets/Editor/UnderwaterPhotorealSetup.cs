using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityRhi.Dlss.Urp;

/// <summary>
/// Configures SwitchShark's cross-platform photoreal underwater rendering pipeline:
///   - Standalone-safe Assets/Resources/UnderwaterGodRays.mat
///   - PC_Renderer.asset features with serialized shader references:
///       1. UnderwaterRayTracingFeature (Hardware Inline RT on DX12/Vulkan/Metal + Screen-Space Fallback)
///       2. DlssNrRenderFeature (NVIDIA DLSS 5 Neural Rendering on Windows D3D12)
///       3. DlssFgRenderFeature (NVIDIA DLSS Frame Generation on Windows D3D12 Standalone)
///   - Cross-platform graphics API priority:
///       Windows x64: Direct3D12 -> Direct3D11
///       Linux x64  : Vulkan -> OpenGLCore
///       macOS      : Metal
/// </summary>
[InitializeOnLoad]
public static class UnderwaterPhotorealSetup
{
    private const string GodRayMatPath = "Assets/Resources/UnderwaterGodRays.mat";
    private const string RtComputePath = "Assets/Shaders/UnderwaterRayTracing.compute";
    private const string RtCompositePath = "Assets/Shaders/UnderwaterRtComposite.shader";
    private const string DlssNrPrepPath = "Packages/top.kuanmi.dlss.urp/Shaders/DlssNrPrepareInputs.shader";
    private const string DlssFgPrepPath = "Packages/top.kuanmi.dlss.urp/Shaders/DlssFgPrepareInputs.shader";
    private const string PcRendererPath = "Assets/Settings/PC_Renderer.asset";
    private const string OceanVolumeProfilePath = "Assets/Settings/OceanDepthVolumeProfile.asset";
    private const string MainScenePath = "Assets/Scenes/SwitchShark.unity";

    private const string RequestFile = "Temp/configure-photoreal-pipeline.request";
    private const string ResultFile = "Temp/configure-photoreal-pipeline.result.txt";

    static UnderwaterPhotorealSetup()
    {
        EditorApplication.delayCall += EnsureResourcesMaterial;
        EditorApplication.update += PollAutomationRequest;
    }

    private static void PollAutomationRequest()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;
        if (!File.Exists(RequestFile))
            return;

        try
        {
            File.Delete(RequestFile);
            ConfigureFullPipeline();
            File.WriteAllText(ResultFile, "OK: Configured photoreal + RT + DLSS 5 pipeline cleanly.");
        }
        catch (Exception ex)
        {
            File.WriteAllText(ResultFile, "FAIL: " + ex);
            Debug.LogException(ex);
        }
    }

    [MenuItem("SwitchShark/Visuals/Ensure Photoreal Underwater Resources")]
    public static void EnsureResourcesMaterial()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
            return;

        Directory.CreateDirectory("Assets/Resources");

        Shader godRayShader = Shader.Find("SwitchShark/Underwater GodRays");
        if (godRayShader != null)
        {
            Material mat = EnsureMaterialAsset(GodRayMatPath, godRayShader);
            mat.SetColor("_Color", new Color(0.54f, 0.96f, 1.0f, 1f));
            mat.SetFloat("_Intensity", 0.78f);
            mat.SetFloat("_ShimmerSpeed", 0.45f);
            mat.SetFloat("_EdgePower", 2.6f);
            EditorUtility.SetDirty(mat);
        }

        Shader kelpShader = Shader.Find("SwitchShark/Underwater Kelp SSS");
        if (kelpShader != null)
        {
            Material kelp = EnsureMaterialAsset("Assets/Resources/UnderwaterKelp.mat", kelpShader);
            kelp.SetColor("_BaseColor", new Color(0.11f, 0.30f, 0.14f, 1f));
            kelp.SetColor("_TipColor", new Color(0.32f, 0.56f, 0.18f, 1f));
            kelp.SetColor("_SssColor", new Color(0.56f, 0.86f, 0.30f, 1f));
            kelp.SetFloat("_SssStrength", 1.25f);
            kelp.SetFloat("_SwayAmp", 0.58f);
            kelp.SetFloat("_SwaySpeed", 1.10f);
            kelp.SetFloat("_CausticStrength", 0.52f);
            kelp.enableInstancing = true;
            EditorUtility.SetDirty(kelp);

            Material grass = EnsureMaterialAsset("Assets/Resources/UnderwaterSeagrass.mat", kelpShader);
            grass.SetColor("_BaseColor", new Color(0.08f, 0.28f, 0.16f, 1f));
            grass.SetColor("_TipColor", new Color(0.24f, 0.54f, 0.22f, 1f));
            grass.SetColor("_SssColor", new Color(0.46f, 0.84f, 0.38f, 1f));
            grass.SetFloat("_SssStrength", 1.10f);
            grass.SetFloat("_SwayAmp", 0.34f);
            grass.SetFloat("_SwaySpeed", 1.35f);
            grass.SetFloat("_CausticStrength", 0.48f);
            grass.enableInstancing = true;
            EditorUtility.SetDirty(grass);
        }

        Shader surfaceShader = Shader.Find("SwitchShark/Underwater Ocean Surface");
        if (surfaceShader != null)
        {
            Material surf = EnsureMaterialAsset("Assets/Resources/UnderwaterOceanSurface.mat", surfaceShader);
            surf.SetColor("_ZenithColor", new Color(0.46f, 0.88f, 0.94f, 1f));
            surf.SetColor("_EdgeColor", new Color(0.12f, 0.52f, 0.62f, 1f));
            surf.SetColor("_DeepReflectColor", new Color(0.02f, 0.14f, 0.24f, 1f));
            surf.SetFloat("_WaveScale", 0.045f);
            surf.SetFloat("_WaveSpeed", 0.55f);
            surf.SetFloat("_SunIntensity", 1.45f);
            EditorUtility.SetDirty(surf);
        }

        ConfigurePhotogrammetryAssetsAndTerrain();
        AssetDatabase.SaveAssets();
    }

    private static Material EnsureMaterialAsset(string path, Shader shader)
    {
        Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }
        return mat;
    }

    private static void ConfigurePhotogrammetryAssetsAndTerrain()
    {
        // 1. Configure all downloaded 2K CC0 photogrammetry textures (proper NormalMap + 8x Aniso + Linear AO/Rough)
        string[] texSets = { "coast_sand_01", "cliff_side", "low_tide_rocks" };
        foreach (string set in texSets)
        {
            string dir = $"Assets/Environment/Photogrammetry/Textures/{set}";
            ConfigureTexImporter($"{dir}/{set}_diff_2k.jpg", isNormal: false, isLinear: false);
            ConfigureTexImporter($"{dir}/{set}_nor_gl_2k.jpg", isNormal: true, isLinear: true);
            ConfigureTexImporter($"{dir}/{set}_ao_2k.jpg", isNormal: false, isLinear: true, readable: true);
            ConfigureTexImporter($"{dir}/{set}_rough_2k.jpg", isNormal: false, isLinear: true, readable: true);
        }

        // Configure 3D photogrammetry model textures too
        ConfigureTexImporter("Assets/Environment/Photogrammetry/Models/boulder_01/textures/boulder_01_diff_2k.jpg", false, false);
        ConfigureTexImporter("Assets/Environment/Photogrammetry/Models/boulder_01/textures/boulder_01_nor_gl_2k.exr", true, true);
        ConfigureTexImporter("Assets/Environment/Photogrammetry/Models/rock_07/textures/rock_07_diff_2k.jpg", false, false);
        ConfigureTexImporter("Assets/Environment/Photogrammetry/Models/rock_07/textures/rock_07_nor_gl_2k.exr", true, true);

        // 2. Pack URP MaskMaps (R=0 Metallic, G=AO, B=0, A=Smoothness) and assign 3 distinct photogrammetry TerrainLayers!
        Texture2D sandMask = EnsurePackedMaskMap("coast_sand_01", 0.36f);
        Texture2D cliffMask = EnsurePackedMaskMap("cliff_side", 0.30f);
        Texture2D deepMask = EnsurePackedMaskMap("low_tide_rocks", 0.34f);

        UpdateTerrainLayer("Assets/Environment/OceanFloor/ShelfSand.terrainlayer",
            "Assets/Environment/Photogrammetry/Textures/coast_sand_01/coast_sand_01_diff_2k.jpg",
            "Assets/Environment/Photogrammetry/Textures/coast_sand_01/coast_sand_01_nor_gl_2k.jpg",
            sandMask, new Vector2(12f, 12f), 1.35f, 0.30f, new Color(0.82f, 0.90f, 0.90f, 1f));

        UpdateTerrainLayer("Assets/Environment/OceanFloor/SlopeRock.terrainlayer",
            "Assets/Environment/Photogrammetry/Textures/cliff_side/cliff_side_diff_2k.jpg",
            "Assets/Environment/Photogrammetry/Textures/cliff_side/cliff_side_nor_gl_2k.jpg",
            cliffMask, new Vector2(16f, 16f), 1.75f, 0.26f, new Color(0.46f, 0.52f, 0.58f, 1f));

        UpdateTerrainLayer("Assets/Environment/OceanFloor/DeepSilt.terrainlayer",
            "Assets/Environment/Photogrammetry/Textures/low_tide_rocks/low_tide_rocks_diff_2k.jpg",
            "Assets/Environment/Photogrammetry/Textures/low_tide_rocks/low_tide_rocks_nor_gl_2k.jpg",
            deepMask, new Vector2(14f, 14f), 1.45f, 0.28f, new Color(0.36f, 0.44f, 0.52f, 1f));

        // 3. Build standalone-safe URP Lit materials for Rock Arches, Tube Sponges, and Photogrammetry Boulders
        Shader litShader = Shader.Find("Universal Render Pipeline/Lit");
        if (litShader != null)
        {
            Material archMat = EnsureMaterialAsset("Assets/Resources/UnderwaterRockArch.mat", litShader);
            SetupPhotogrammetryLitMat(archMat,
                "Assets/Environment/Photogrammetry/Textures/low_tide_rocks/low_tide_rocks_diff_2k.jpg",
                "Assets/Environment/Photogrammetry/Textures/low_tide_rocks/low_tide_rocks_nor_gl_2k.jpg",
                new Color(0.42f, 0.48f, 0.54f, 1f), 1.45f, 0.26f);

            Material spongeMat = EnsureMaterialAsset("Assets/Resources/UnderwaterTubeSponge.mat", litShader);
            SetupPhotogrammetryLitMat(spongeMat,
                "Assets/Environment/Seabed/Sponge_0.png",
                "Assets/Environment/Seabed/Stone_Normal.png",
                new Color(0.76f, 0.72f, 0.62f, 1f), 1.15f, 0.22f);

            Material boulderMat = EnsureMaterialAsset("Assets/Resources/PhotogrammetryBoulder.mat", litShader);
            SetupPhotogrammetryLitMat(boulderMat,
                "Assets/Environment/Photogrammetry/Models/boulder_01/textures/boulder_01_diff_2k.jpg",
                "Assets/Environment/Photogrammetry/Models/boulder_01/textures/boulder_01_nor_gl_2k.exr",
                new Color(0.52f, 0.58f, 0.62f, 1f), 1.35f, 0.26f);

            Material rockMat = EnsureMaterialAsset("Assets/Resources/PhotogrammetryRock.mat", litShader);
            SetupPhotogrammetryLitMat(rockMat,
                "Assets/Environment/Photogrammetry/Models/rock_07/textures/rock_07_diff_2k.jpg",
                "Assets/Environment/Photogrammetry/Models/rock_07/textures/rock_07_nor_gl_2k.exr",
                new Color(0.50f, 0.56f, 0.60f, 1f), 1.35f, 0.26f);

            // Create lightweight standalone-safe Resources prefabs pointing at the FBX meshes
            EnsureModelResourcePrefab("Assets/Environment/Photogrammetry/Models/boulder_01/boulder_01_2k.fbx",
                "Assets/Resources/PhotogrammetryBoulderPrefab.prefab", boulderMat);
            EnsureModelResourcePrefab("Assets/Environment/Photogrammetry/Models/rock_07/rock_07_2k.fbx",
                "Assets/Resources/PhotogrammetryRockPrefab.prefab", rockMat);
        }

        // Standalone-safe volumetric underwater smoke/plume material (keeps SwitchShark/Underwater Smoke Plume in builds)
        Shader smokeShader = Shader.Find("SwitchShark/Underwater Smoke Plume");
        if (smokeShader != null)
        {
            Material smokeMat = EnsureMaterialAsset("Assets/Resources/UnderwaterSmokePlume.mat", smokeShader);
            smokeMat.SetColor("_BaseColor", Color.white);
            smokeMat.SetFloat("_SoftFadeDist", 2.2f);
            smokeMat.SetFloat("_Turbulence", 0.58f);
            smokeMat.SetFloat("_TopLightBoost", 0.72f);
            smokeMat.SetFloat("_RimScatter", 0.45f);
            EditorUtility.SetDirty(smokeMat);
        }
    }

    private static void ConfigureTexImporter(string path, bool isNormal, bool isLinear, bool readable = false)
    {
        TextureImporter imp = AssetImporter.GetAtPath(path) as TextureImporter;
        if (imp == null) return;
        bool changed = false;
        TextureImporterType wantType = isNormal ? TextureImporterType.NormalMap : TextureImporterType.Default;
        if (imp.textureType != wantType) { imp.textureType = wantType; changed = true; }
        if (imp.sRGBTexture != !isLinear) { imp.sRGBTexture = !isLinear; changed = true; }
        if (imp.anisoLevel != 8) { imp.anisoLevel = 8; changed = true; }
        if (imp.maxTextureSize != 2048) { imp.maxTextureSize = 2048; changed = true; }
        if (imp.isReadable != readable) { imp.isReadable = readable; changed = true; }
        if (changed) imp.SaveAndReimport();
    }

    private static Texture2D EnsurePackedMaskMap(string set, float smoothScale)
    {
        string outPath = $"Assets/Environment/Photogrammetry/Textures/{set}/{set}_maskmap_2k.png";
        Texture2D existing = AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
        if (existing != null) return existing;

        string dir = $"Assets/Environment/Photogrammetry/Textures/{set}";
        Texture2D aoTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{set}_ao_2k.jpg");
        Texture2D roughTex = AssetDatabase.LoadAssetAtPath<Texture2D>($"{dir}/{set}_rough_2k.jpg");
        if (aoTex == null || roughTex == null || !aoTex.isReadable || !roughTex.isReadable) return null;

        int w = Mathf.Min(1024, aoTex.width);
        int h = Mathf.Min(1024, aoTex.height);
        var packed = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; y++)
        {
            float v = (y + 0.5f) / h;
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w;
                float ao = aoTex.GetPixelBilinear(u, v).r;
                float rough = roughTex.GetPixelBilinear(u, v).r;
                float smooth = Mathf.Clamp((1f - rough) * smoothScale, 0.06f, 0.48f);
                pixels[y * w + x] = new Color32(0, (byte)(Mathf.Clamp01(ao) * 255f), 0, (byte)(smooth * 255f));
            }
        }
        packed.SetPixels32(pixels);
        packed.Apply();
        File.WriteAllBytes(outPath, packed.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(packed);
        AssetDatabase.ImportAsset(outPath, ImportAssetOptions.ForceUpdate);
        ConfigureTexImporter(outPath, isNormal: false, isLinear: true, readable: false);
        return AssetDatabase.LoadAssetAtPath<Texture2D>(outPath);
    }

    private static void UpdateTerrainLayer(string layerPath, string diffPath, string normPath, Texture2D maskMap,
        Vector2 tileSize, float normalScale, float smoothness, Color diffuseRemapMax)
    {
        TerrainLayer layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
        if (layer == null) return;
        Texture2D diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
        Texture2D norm = AssetDatabase.LoadAssetAtPath<Texture2D>(normPath);
        if (diff != null) layer.diffuseTexture = diff;
        if (norm != null) layer.normalMapTexture = norm;
        if (maskMap != null) layer.maskMapTexture = maskMap;
        layer.tileSize = tileSize;
        layer.normalScale = normalScale;
        layer.smoothness = smoothness;
        layer.metallic = 0f;
        layer.diffuseRemapMax = new Vector4(diffuseRemapMax.r, diffuseRemapMax.g, diffuseRemapMax.b, 1f);
        EditorUtility.SetDirty(layer);
    }

    private static void SetupPhotogrammetryLitMat(Material mat, string diffPath, string normPath,
        Color tint, float bumpScale, float smoothness)
    {
        Texture2D diff = AssetDatabase.LoadAssetAtPath<Texture2D>(diffPath);
        Texture2D norm = AssetDatabase.LoadAssetAtPath<Texture2D>(normPath);
        if (diff != null) mat.SetTexture("_BaseMap", diff);
        if (norm != null)
        {
            mat.SetTexture("_BumpMap", norm);
            mat.EnableKeyword("_NORMALMAP");
        }
        mat.SetColor("_BaseColor", tint);
        mat.SetFloat("_BumpScale", bumpScale);
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_ScreenSpaceReflections", 1f);
        mat.SetFloat("_ScreenSpaceReflectionsContributeTransparent", 1f);
        mat.enableInstancing = true;
        EditorUtility.SetDirty(mat);
    }

    private static void EnsureModelResourcePrefab(string fbxPath, string prefabPath, Material mat)
    {
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) != null) return;
        GameObject fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
        if (fbx == null) return;
        MeshFilter srcMf = fbx.GetComponentInChildren<MeshFilter>();
        if (srcMf == null || srcMf.sharedMesh == null) return;

        GameObject temp = new GameObject(Path.GetFileNameWithoutExtension(prefabPath));
        try
        {
            temp.AddComponent<MeshFilter>().sharedMesh = srcMf.sharedMesh;
            var mr = temp.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            PrefabUtility.SaveAsPrefabAsset(temp, prefabPath);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(temp);
        }
    }

    [MenuItem("SwitchShark/Visuals/Configure RT + DLSS 5 Cross-Platform Pipeline")]
    public static void ConfigureFullPipeline()
    {
        EnsureResourcesMaterial();

        // 1. Cross-platform Graphics API order so RT & DLSS 5 unlock automatically on every OS:
        //    Windows: Direct3D12 (DXR 1.1 + DLSS 5) -> Direct3D11 fallback
        //    Linux  : Vulkan (VK_KHR_ray_query) -> OpenGLCore fallback
        //    macOS  : Metal (Metal 3.1+ RT on M3/M4)
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[]
        {
            GraphicsDeviceType.Direct3D12,
            GraphicsDeviceType.Direct3D11
        });

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneLinux64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneLinux64, new[]
        {
            GraphicsDeviceType.Vulkan,
            GraphicsDeviceType.OpenGLCore
        });

        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneOSX, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneOSX, new[]
        {
            GraphicsDeviceType.Metal
        });

        // 2. Attach UnderwaterRayTracingFeature + DlssNrRenderFeature + DlssFgRenderFeature to PC_Renderer.asset
        UniversalRendererData rendererData = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(PcRendererPath);
        if (rendererData == null)
            throw new InvalidOperationException("Missing renderer data at " + PcRendererPath);

        SerializedObject rendererSo = new SerializedObject(rendererData);
        SerializedProperty featuresProp = rendererSo.FindProperty("m_RendererFeatures");
        SerializedProperty mapProp = rendererSo.FindProperty("m_RendererFeatureMap");

        // 2a. Underwater Ray Tracing Feature (Hardware Inline RT + Screen-Space Fallback)
        UnderwaterRayTracingFeature rtFeature = rendererData.rendererFeatures
            .OfType<UnderwaterRayTracingFeature>()
            .FirstOrDefault();
        if (rtFeature == null)
        {
            rtFeature = ScriptableObject.CreateInstance<UnderwaterRayTracingFeature>();
            rtFeature.name = "Underwater Ray Tracing";
            AssetDatabase.AddObjectToAsset(rtFeature, rendererData);
            AddFeatureToList(featuresProp, mapProp, rtFeature);
        }
        ComputeShader rtCompute = AssetDatabase.LoadAssetAtPath<ComputeShader>(RtComputePath);
        Shader rtComposite = AssetDatabase.LoadAssetAtPath<Shader>(RtCompositePath);
        rtFeature.AssignShaders(rtCompute, rtComposite);
        rtFeature.SetActive(true);
        EditorUtility.SetDirty(rtFeature);

        // 2b. NVIDIA DLSS 5 Neural Rendering (auto-activates ONLY on Windows D3D12 + RTX when AdaptiveGraphicsProfile enables volume)
        DlssNrRenderFeature dlssNr = rendererData.rendererFeatures
            .OfType<DlssNrRenderFeature>()
            .FirstOrDefault();
        if (dlssNr == null)
        {
            dlssNr = ScriptableObject.CreateInstance<DlssNrRenderFeature>();
            dlssNr.name = "DLSS Neural Rendering";
            dlssNr.renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing;
            dlssNr.runInSceneView = false;
            AssetDatabase.AddObjectToAsset(dlssNr, rendererData);
            AddFeatureToList(featuresProp, mapProp, dlssNr);
        }
        Shader dlssNrPrep = AssetDatabase.LoadAssetAtPath<Shader>(DlssNrPrepPath);
        if (dlssNrPrep != null)
        {
            SerializedObject nrSo = new SerializedObject(dlssNr);
            SerializedProperty prop = nrSo.FindProperty("prepareInputsShader");
            if (prop != null) prop.objectReferenceValue = dlssNrPrep;
            nrSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(dlssNr);
        }

        // 2c. NVIDIA DLSS Frame Generation (Windows D3D12 Standalone Player only, controlled by AdaptiveGraphicsProfile)
        DlssFgRenderFeature dlssFg = rendererData.rendererFeatures
            .OfType<DlssFgRenderFeature>()
            .FirstOrDefault();
        if (dlssFg == null)
        {
            dlssFg = ScriptableObject.CreateInstance<DlssFgRenderFeature>();
            dlssFg.name = "DLSS Frame Generation";
            dlssFg.renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            dlssFg.enableFrameGeneration = false; // Enabled dynamically at runtime by AdaptiveGraphicsProfile on RTX 40/50
            AssetDatabase.AddObjectToAsset(dlssFg, rendererData);
            AddFeatureToList(featuresProp, mapProp, dlssFg);
        }
        Shader dlssFgPrep = AssetDatabase.LoadAssetAtPath<Shader>(DlssFgPrepPath);
        if (dlssFgPrep != null)
        {
            SerializedObject fgSo = new SerializedObject(dlssFg);
            SerializedProperty prop = fgSo.FindProperty("prepareInputsShader");
            if (prop != null) prop.objectReferenceValue = dlssFgPrep;
            fgSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(dlssFg);
        }

        rendererSo.ApplyModifiedPropertiesWithoutUndo();
        rendererData.SetDirty();
        EditorUtility.SetDirty(rendererData);
        AssetDatabase.SaveAssets();

        UnifySceneOceanVolume();

        StandalonePlayerBuilder.ValidatePlayerResources();
        Debug.Log("[UnderwaterPhotorealSetup] Configured RT + DLSS 5 NR + DLSS FG + Unified Ocean Depth Volume cleanly.");
    }

    [MenuItem("SwitchShark/Visuals/Unify Scene Ocean Volume")]
    public static void UnifySceneOceanVolume()
    {
        VolumeProfile profile = EnsureOceanVolumeProfileAsset();

        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid() || scene.path != MainScenePath)
            scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);

        // Remove legacy 2-volume setup (ShallowVol + DeepVol) from the scene Hierarchy
        Volume[] existingVolumes = UnityEngine.Object.FindObjectsByType<Volume>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Volume unified = null;
        for (int i = 0; i < existingVolumes.Length; i++)
        {
            Volume v = existingVolumes[i];
            if (v == null) continue;

            if (v.gameObject.name == "Ocean Depth Volume")
            {
                unified = v;
                continue;
            }

            if (v.gameObject.name == "ShallowVol" || v.gameObject.name == "DeepVol")
            {
                UnityEngine.Object.DestroyImmediate(v.gameObject);
            }
        }

        if (unified == null)
        {
            var go = new GameObject("Ocean Depth Volume");
            unified = go.AddComponent<Volume>();
        }

        unified.isGlobal = true;
        unified.priority = 60f;
        unified.weight = 1f;
        unified.sharedProfile = profile;
        EditorUtility.SetDirty(unified);

        // Clear stale DeepVol / ShallowVol references on AscentAtmosphere cleanly
        AscentAtmosphere ascent = UnityEngine.Object.FindAnyObjectByType<AscentAtmosphere>();
        if (ascent != null)
        {
            SerializedObject ascentSo = new SerializedObject(ascent);
            SerializedProperty deepProp = ascentSo.FindProperty("deepVolume");
            SerializedProperty shallowProp = ascentSo.FindProperty("shallowVolume");
            if (deepProp != null) deepProp.objectReferenceValue = null;
            if (shallowProp != null) shallowProp.objectReferenceValue = null;
            ascentSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(ascent);
        }

        // Disable the legacy low-res 360 JPEG photo sphere (Skybox_mesh) so our crisp procedural
        // UnderwaterSky (crepuscular god-rays + Snell's window + true depth fog) renders cleanly behind the 3D reef.
        GameObject skyboxMesh = GameObject.Find("Skybox_mesh");
        if (skyboxMesh != null && skyboxMesh.activeSelf)
        {
            skyboxMesh.SetActive(false);
            EditorUtility.SetDirty(skyboxMesh);
        }

        // Ensure UnderwaterAtmosphere is attached and wired to UnderwaterSky + directional sun lights
        Material underwaterSky = AssetDatabase.LoadAssetAtPath<Material>("Assets/Environment/Water/UnderwaterSky.mat");
        GameManager gm = UnityEngine.Object.FindAnyObjectByType<GameManager>();
        if (gm != null)
        {
            UnderwaterAtmosphere atmo = gm.GetComponent<UnderwaterAtmosphere>();
            if (atmo == null) atmo = gm.gameObject.AddComponent<UnderwaterAtmosphere>();
            SerializedObject atmoSo = new SerializedObject(atmo);
            SerializedProperty skyProp = atmoSo.FindProperty("sky");
            if (skyProp != null && underwaterSky != null) skyProp.objectReferenceValue = underwaterSky;
            Light[] dirLights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None)
                .Where(l => l != null && l.type == LightType.Directional)
                .ToArray();
            SerializedProperty sunLightsProp = atmoSo.FindProperty("sunLights");
            if (sunLightsProp != null && dirLights.Length > 0)
            {
                sunLightsProp.arraySize = dirLights.Length;
                for (int i = 0; i < dirLights.Length; i++)
                    sunLightsProp.GetArrayElementAtIndex(i).objectReferenceValue = dirLights[i];
            }

            // Explicitly write clear, readable ocean zone looks so serialized scene values never stay dark
            WriteZoneLook(atmoSo.FindProperty("sunlightZone"), "Sunlight",
                new Color(0.10f, 0.56f, 0.64f, 1f), 0.0058f, new Color(0.64f, 0.86f, 0.92f, 1f), 1.0f, 10f, 0.26f);
            WriteZoneLook(atmoSo.FindProperty("twilightZone"), "Twilight",
                new Color(0.055f, 0.26f, 0.48f, 1f), 0.0085f, new Color(0.48f, 0.68f, 0.86f, 1f), 0.76f, 30f, 0.15f);
            WriteZoneLook(atmoSo.FindProperty("midnightZone"), "Midnight",
                new Color(0.036f, 0.125f, 0.25f, 1f), 0.0102f, new Color(0.44f, 0.58f, 0.76f, 1f), 0.54f, 58f, 0.09f);
            SerializedProperty viewerDeepProp = atmoSo.FindProperty("viewerLightDeep");
            if (viewerDeepProp != null) viewerDeepProp.floatValue = 18f;

            // Wire existing Marine Snow ParticleSystem under MainCamera so snow density adapts across all 3 ocean zones
            Camera camForSnow = Camera.main ?? UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (camForSnow != null)
            {
                Transform snowT = camForSnow.transform.Find("Marine Snow");
                ParticleSystem snowPs = snowT != null ? snowT.GetComponent<ParticleSystem>() : null;
                SerializedProperty snowProp = atmoSo.FindProperty("marineSnow");
                if (snowProp != null && snowPs != null) snowProp.objectReferenceValue = snowPs;
            }

            atmoSo.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(atmo);
        }

        // Comfortable, clear underwater Edit Mode RenderSettings so Scene View / unplayed Game View
        // stays bright and easy to work in (Play Mode smoothly shifts to Sunlight / Twilight / Midnight).
        if (underwaterSky != null)
            RenderSettings.skybox = underwaterSky;
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.ExponentialSquared;
        RenderSettings.fogColor = new Color(0.05f, 0.28f, 0.42f, 1f);
        RenderSettings.fogDensity = 0.008f;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.50f, 0.70f, 0.78f, 1f);
        RenderSettings.ambientEquatorColor = new Color(0.36f, 0.52f, 0.64f, 1f);
        RenderSettings.ambientGroundColor = new Color(0.18f, 0.26f, 0.34f, 1f);
        RenderSettings.reflectionIntensity = 0.22f;

        // Align LanternShark & static title cameras in Edit Mode with Play Mode's Midnight/Twilight boundary spawn
        SharkRise sharkRise = UnityEngine.Object.FindAnyObjectByType<SharkRise>();
        if (sharkRise != null)
        {
            Vector3 oldPos = sharkRise.transform.position;
            Vector3 target = oldPos;
            target.y = OceanZones.MidnightTopY;
            Terrain terrain = Terrain.activeTerrain ?? UnityEngine.Object.FindAnyObjectByType<Terrain>();
            if (terrain != null)
                target.y = Mathf.Max(target.y, terrain.SampleHeight(target) + terrain.transform.position.y + 3f);

            Vector3 delta = target - oldPos;
            if (delta.sqrMagnitude >= 0.01f)
            {
                foreach (Unity.Cinemachine.CinemachineCamera cam in
                         UnityEngine.Object.FindObjectsByType<Unity.Cinemachine.CinemachineCamera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                {
                    if (cam.transform.IsChildOf(sharkRise.transform) || cam.Target.TrackingTarget != null) continue;
                    Vector3 toShark = oldPos - cam.transform.position;
                    float along = Vector3.Dot(toShark, cam.transform.forward);
                    if (along > 0f && (toShark - cam.transform.forward * along).magnitude < 10f)
                    {
                        cam.transform.position += delta;
                        EditorUtility.SetDirty(cam.transform);
                    }
                }
                sharkRise.transform.position = target;
                EditorUtility.SetDirty(sharkRise.transform);
            }

            // Frame MainCamera, 3DBack, and active Scene View directly on the LanternShark's starting position
            Vector3 sharkPos = sharkRise.transform.position;
            Vector3 sharkFwd = sharkRise.transform.forward;
            Vector3 camPos = sharkPos - sharkFwd * 6.5f + Vector3.up * 1.4f;
            Quaternion camRot = Quaternion.LookRotation((sharkPos + Vector3.up * 0.35f) - camPos, Vector3.up);

            Camera mainCam = Camera.main ?? UnityEngine.Object.FindAnyObjectByType<Camera>();
            if (mainCam != null)
            {
                mainCam.transform.SetPositionAndRotation(camPos, camRot);
                EditorUtility.SetDirty(mainCam.transform);
            }

            GameObject backCam = GameObject.Find("3DBack");
            if (backCam != null)
            {
                backCam.transform.SetPositionAndRotation(camPos, camRot);
                EditorUtility.SetDirty(backCam.transform);
            }

            if (SceneView.lastActiveSceneView != null)
            {
                SceneView.lastActiveSceneView.LookAt(sharkPos, camRot, 9.5f);
                SceneView.lastActiveSceneView.Repaint();
            }
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[UnderwaterPhotorealSetup] Replaced ShallowVol + DeepVol with ONE unified 'Ocean Depth Volume' and synced underwater RenderSettings in " + MainScenePath);
    }

    private static VolumeProfile EnsureOceanVolumeProfileAsset()
    {
        VolumeProfile profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(OceanVolumeProfilePath);
        if (profile == null)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "OceanDepthVolumeProfile";
            AssetDatabase.CreateAsset(profile, OceanVolumeProfilePath);
        }

        VolumetricFogVolumeComponent volFog = GetOrAddComponent<VolumetricFogVolumeComponent>(profile);
        volFog.enabled.Override(true);
        volFog.distance.Override(210f);
        volFog.baseHeight.Override(0f);
        volFog.maximumHeight.Override(550f);
        volFog.density.Override(0.12f);
        volFog.attenuationDistance.Override(85f);
        volFog.enableMainLightContribution.Override(true);
        volFog.anisotropy.Override(0.45f);
        volFog.scattering.Override(0.38f);
        volFog.tint.Override(new Color(0.06f, 0.32f, 0.46f, 1f));
        volFog.enableAdditionalLightsContribution.Override(true);
        volFog.blurIterations.Override(2);
        volFog.maxSteps.Override(64);

        Tonemapping tone = GetOrAddComponent<Tonemapping>(profile);
        tone.mode.Override(TonemappingMode.ACES);

        Bloom bloom = GetOrAddComponent<Bloom>(profile);
        bloom.threshold.Override(0.98f);
        bloom.intensity.Override(0.42f);
        bloom.scatter.Override(0.70f);
        bloom.tint.Override(new Color(0.76f, 0.94f, 1.0f, 1f));
        bloom.highQualityFiltering.Override(false);

        ColorAdjustments colorAdj = GetOrAddComponent<ColorAdjustments>(profile);
        colorAdj.postExposure.Override(0.48f);
        colorAdj.contrast.Override(9f);
        colorAdj.saturation.Override(9f);
        colorAdj.colorFilter.Override(new Color(0.94f, 0.98f, 1.0f, 1f));

        ChromaticAberration chromAb = GetOrAddComponent<ChromaticAberration>(profile);
        chromAb.intensity.Override(0.015f);

        Vignette vignette = GetOrAddComponent<Vignette>(profile);
        vignette.color.Override(new Color(0.01f, 0.03f, 0.08f, 1f));
        vignette.intensity.Override(0.18f);
        vignette.smoothness.Override(0.50f);

        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        return profile;
    }

    private static void WriteZoneLook(SerializedProperty prop, string name, Color waterColor, float fogDensity,
        Color ambient, float sunlight, float marineSnow, float reflections)
    {
        if (prop == null) return;
        prop.FindPropertyRelative("name").stringValue = name;
        prop.FindPropertyRelative("waterColor").colorValue = waterColor;
        prop.FindPropertyRelative("fogDensity").floatValue = fogDensity;
        prop.FindPropertyRelative("ambient").colorValue = ambient;
        prop.FindPropertyRelative("sunlight").floatValue = sunlight;
        prop.FindPropertyRelative("backdrop").floatValue = 0f;
        prop.FindPropertyRelative("marineSnow").floatValue = marineSnow;
        prop.FindPropertyRelative("reflections").floatValue = reflections;
    }

    private static T GetOrAddComponent<T>(VolumeProfile profile) where T : VolumeComponent
    {
        if (profile.TryGet(out T existing))
            return existing;
        T created = profile.Add<T>(overrides: true);
        created.name = typeof(T).Name;
        AssetDatabase.AddObjectToAsset(created, profile);
        return created;
    }

    private static void AddFeatureToList(SerializedProperty featuresProp, SerializedProperty mapProp, ScriptableRendererFeature feature)
    {
        int idx = featuresProp.arraySize;
        featuresProp.InsertArrayElementAtIndex(idx);
        featuresProp.GetArrayElementAtIndex(idx).objectReferenceValue = feature;

        if (mapProp != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out string _, out long localId))
        {
            int mapIdx = mapProp.arraySize;
            mapProp.InsertArrayElementAtIndex(mapIdx);
            mapProp.GetArrayElementAtIndex(mapIdx).longValue = localId;
        }
    }
}
