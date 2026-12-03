using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Cross-platform URP RenderGraph feature providing:
///   - Mode 2 (Hardware Ray Tracing): Half-res Inline Ray Tracing (RayQuery) on DXR 1.1 (Windows D3D12),
///     Vulkan KHR Ray Query (Linux), and Metal 3.1+ (macOS Apple M3/M4) for real 3D cliff/overhang
///     underwater sky occlusion and wet dermal/surface Snell's-window reflections, bilaterally denoised.
///   - Mode 1 (Screen-Space Fallback): Fast (< 0.35 ms) depth-normal underwater contact occlusion and
///     upward wet surface bounce for non-RT GPUs and OpenGL Core.
///   - Mode 0 (Off): Zero GPU cost on Balanced/Performance tiers.
/// </summary>
[DisallowMultipleRendererFeature("Underwater Ray Tracing")]
public sealed class UnderwaterRayTracingFeature : ScriptableRendererFeature
{
    [SerializeField] private ComputeShader rayTracingCompute;
    [SerializeField] private Shader compositeShader;

    private Material compositeMaterial;
    private UnderwaterRtPass rtPass;
    private RayTracingAccelerationStructure accelStruct;
    private int kernelIndex = -1;
    private bool hardwareRtReady;
    private int lastAccelBuildFrame = -999;

    public void AssignShaders(ComputeShader rtCompute, Shader compShader)
    {
        rayTracingCompute = rtCompute;
        compositeShader = compShader;
    }

    public override void Create()
    {
        if (compositeMaterial != null)
        {
            CoreUtils.Destroy(compositeMaterial);
            compositeMaterial = null;
        }

        if (compositeShader == null)
            compositeShader = Shader.Find("Hidden/SwitchShark/UnderwaterRtComposite");

        if (compositeShader != null && compositeShader.isSupported)
            compositeMaterial = CoreUtils.CreateEngineMaterial(compositeShader);

        hardwareRtReady = false;
        kernelIndex = -1;

        if (SystemInfo.supportsInlineRayTracing && rayTracingCompute != null)
        {
            try
            {
                if (rayTracingCompute.HasKernel("CSUnderwaterRayTrace"))
                {
                    kernelIndex = rayTracingCompute.FindKernel("CSUnderwaterRayTrace");
                    hardwareRtReady = kernelIndex >= 0;
                }
            }
            catch
            {
                hardwareRtReady = false;
                kernelIndex = -1;
            }
        }

        rtPass = new UnderwaterRtPass(this)
        {
            renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing
        };
    }

    private RayTracingAccelerationStructure GetOrBuildAccelStruct()
    {
        if (!hardwareRtReady || !SystemInfo.supportsInlineRayTracing)
            return null;

        if (accelStruct == null)
        {
            var settings = new RayTracingAccelerationStructure.Settings
            {
                layerMask = ~0,
                managementMode = RayTracingAccelerationStructure.ManagementMode.Automatic,
                rayTracingModeMask = RayTracingAccelerationStructure.RayTracingModeMask.Everything
            };
            accelStruct = new RayTracingAccelerationStructure(settings);
            lastAccelBuildFrame = -999;
        }

        // Rebuild TLAS every 4 frames (smooth dynamic creatures with minimal CPU overhead)
        int frame = Time.frameCount;
        if (frame - lastAccelBuildFrame >= 4)
        {
            accelStruct.Build();
            lastAccelBuildFrame = frame;
        }

        return accelStruct;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (compositeMaterial == null || rtPass == null) return;

        Camera camera = renderingData.cameraData.camera;
        if (camera == null || camera.cameraType != CameraType.Game) return;

        AdaptiveGraphicsProfile.RayTracingMode mode = AdaptiveGraphicsProfile.ActiveRayTracingMode;
        if (mode == AdaptiveGraphicsProfile.RayTracingMode.Off) return;

        bool runHardwareRt = mode == AdaptiveGraphicsProfile.RayTracingMode.HardwareRayTracing && hardwareRtReady;
        RayTracingAccelerationStructure activeAccel = runHardwareRt ? GetOrBuildAccelStruct() : null;
        if (runHardwareRt && activeAccel == null)
            runHardwareRt = false;

        rtPass.Setup(compositeMaterial, rayTracingCompute, kernelIndex, activeAccel, runHardwareRt);
        rtPass.ConfigureInput(ScriptableRenderPassInput.Depth | ScriptableRenderPassInput.Normal);
        rtPass.requiresIntermediateTexture = true;
        renderer.EnqueuePass(rtPass);
    }

    protected override void Dispose(bool disposing)
    {
        if (accelStruct != null)
        {
            accelStruct.Dispose();
            accelStruct = null;
        }
        if (compositeMaterial != null)
        {
            CoreUtils.Destroy(compositeMaterial);
            compositeMaterial = null;
        }
        rtPass = null;
        base.Dispose(disposing);
    }

    private sealed class UnderwaterRtPass : ScriptableRenderPass
    {
        private static readonly int RtAccelStructId = Shader.PropertyToID("_UnderwaterAccelStruct");
        private static readonly int RtOutputId = Shader.PropertyToID("_UnderwaterRtOutput");
        private static readonly int RtTexId = Shader.PropertyToID("_UnderwaterRtTex");
        private static readonly int RtParamsId = Shader.PropertyToID("_RtParams");
        private static readonly int RtSunDirId = Shader.PropertyToID("_RtSunDir");
        private static readonly int RtWaterColorId = Shader.PropertyToID("_RtWaterColor");
        private static readonly int RtSurfaceColorId = Shader.PropertyToID("_RtSurfaceColor");
        private static readonly int RtInvViewProjId = Shader.PropertyToID("_RtInvViewProj");
        private static readonly int RtCompositeParamsId = Shader.PropertyToID("_RtCompositeParams");
        private static readonly int RtCompositeWaterId = Shader.PropertyToID("_RtCompositeWater");
        private static readonly int RtCompositeTexelId = Shader.PropertyToID("_RtCompositeTexel");
        private static readonly int RtCausticParamsId = Shader.PropertyToID("_RtCausticParams");
        private static readonly int RtCompositeInvVPId = Shader.PropertyToID("_RtCompositeInvVP");

        private readonly UnderwaterRayTracingFeature feature;
        private Material compositeMat;
        private ComputeShader rtCompute;
        private int rtKernel;
        private RayTracingAccelerationStructure accelStruct;
        private bool useHardwareRt;

        public UnderwaterRtPass(UnderwaterRayTracingFeature owner)
        {
            feature = owner;
        }

        public void Setup(Material compMat, ComputeShader compute, int kernel,
            RayTracingAccelerationStructure accel, bool hwRt)
        {
            compositeMat = compMat;
            rtCompute = compute;
            rtKernel = kernel;
            accelStruct = accel;
            useHardwareRt = hwRt;
        }

        private class RayTracePassData
        {
            public ComputeShader Compute;
            public int Kernel;
            public RayTracingAccelerationStructure AccelStruct;
            public TextureHandle DepthTex;
            public TextureHandle NormalsTex;
            public TextureHandle OutputTex;
            public int HalfW;
            public int HalfH;
            public Vector4 RtParams;
            public Vector4 SunDir;
            public Vector4 WaterColor;
            public Vector4 SurfaceColor;
            public Matrix4x4 InvViewProj;
        }

        private class CompositePassData
        {
            public Material Material;
            public TextureHandle SourceColor;
            public TextureHandle RtTex;
            public bool HasRtTex;
            public Vector4 Params;
            public Vector4 Water;
            public Vector4 Texel;
            public Vector4 CausticParams;
            public Matrix4x4 InvViewProj;
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            UniversalResourceData resources = frameData.Get<UniversalResourceData>();
            UniversalCameraData cameraData = frameData.Get<UniversalCameraData>();
            if (resources.isActiveTargetBackBuffer) return;

            TextureHandle activeColor = resources.activeColorTexture;
            if (!activeColor.IsValid()) return;

            TextureDesc colorDesc = renderGraph.GetTextureDesc(activeColor);
            int fullW = Mathf.Max(1, colorDesc.width);
            int fullH = Mathf.Max(1, colorDesc.height);
            int halfW = Mathf.Max(1, fullW / 2);
            int halfH = Mathf.Max(1, fullH / 2);

            // Evaluate current ocean depth & daylight smoothly (zero allocations)
            float camY = cameraData.camera != null ? cameraData.camera.transform.position.y : 0f;
            float depthFrac = OceanZones.DepthFraction(camY);
            float daylight = UnderwaterPhotorealFx.CurrentLightPresence;
            Color waterCol = RenderSettings.fogColor;
            Color surfaceCol = new Color(0.38f, 0.88f, 0.92f, 1f);

            Matrix4x4 view = cameraData.GetViewMatrix();
            Matrix4x4 proj = GL.GetGPUProjectionMatrix(cameraData.GetProjectionMatrix(), true);
            Matrix4x4 invVp = (proj * view).inverse;

            TextureHandle rtHandle = TextureHandle.nullHandle;

            // Pass 1 (Hardware RT GPUs only): Half-res Inline RayQuery pass
            if (useHardwareRt && rtCompute != null && rtKernel >= 0 && accelStruct != null &&
                resources.cameraDepthTexture.IsValid() && resources.cameraNormalsTexture.IsValid())
            {
                var rtDesc = new TextureDesc(halfW, halfH)
                {
                    name = "UnderwaterRayTracing_HalfRes",
                    colorFormat = GraphicsFormat.R16G16B16A16_SFloat,
                    enableRandomWrite = true,
                    clearBuffer = false,
                    filterMode = FilterMode.Bilinear
                };
                rtHandle = renderGraph.CreateTexture(rtDesc);

                using (var builder = renderGraph.AddComputePass<RayTracePassData>("Underwater Hardware RayTracing", out var data))
                {
                    data.Compute = rtCompute;
                    data.Kernel = rtKernel;
                    data.AccelStruct = accelStruct;
                    data.DepthTex = resources.cameraDepthTexture;
                    data.NormalsTex = resources.cameraNormalsTexture;
                    data.OutputTex = rtHandle;
                    data.HalfW = halfW;
                    data.HalfH = halfH;
                    data.RtParams = new Vector4(halfW, halfH, depthFrac, daylight);
                    data.SunDir = new Vector4(0.24f, 0.94f, -0.22f, OceanZones.SurfaceY);
                    data.WaterColor = new Vector4(waterCol.r, waterCol.g, waterCol.b, Time.time);
                    data.SurfaceColor = new Vector4(surfaceCol.r, surfaceCol.g, surfaceCol.b, AdaptiveGraphicsProfile.RtReflectionStrength);
                    data.InvViewProj = invVp;

                    builder.UseTexture(data.DepthTex, AccessFlags.Read);
                    builder.UseTexture(data.NormalsTex, AccessFlags.Read);
                    builder.UseTexture(data.OutputTex, AccessFlags.Write);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc((RayTracePassData d, ComputeGraphContext ctx) =>
                    {
                        ctx.cmd.SetRayTracingAccelerationStructure(d.Compute, d.Kernel, RtAccelStructId, d.AccelStruct);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, "_CameraDepthTexture", d.DepthTex);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, "_CameraNormalsTexture", d.NormalsTex);
                        ctx.cmd.SetComputeTextureParam(d.Compute, d.Kernel, RtOutputId, d.OutputTex);
                        ctx.cmd.SetComputeVectorParam(d.Compute, RtParamsId, d.RtParams);
                        ctx.cmd.SetComputeVectorParam(d.Compute, RtSunDirId, d.SunDir);
                        ctx.cmd.SetComputeVectorParam(d.Compute, RtWaterColorId, d.WaterColor);
                        ctx.cmd.SetComputeVectorParam(d.Compute, RtSurfaceColorId, d.SurfaceColor);
                        ctx.cmd.SetComputeMatrixParam(d.Compute, RtInvViewProjId, d.InvViewProj);

                        int gx = (d.HalfW + 7) / 8;
                        int gy = (d.HalfH + 7) / 8;
                        ctx.cmd.DispatchCompute(d.Compute, d.Kernel, gx, gy, 1);
                    });
                }
            }

            // Pass 2: Composite bilateral denoised RT (Mode 2) or fast Screen-Space Contact AO & Wet Bounce (Mode 1)
            TextureDesc dstDesc = colorDesc;
            dstDesc.name = "UnderwaterRtCompositedColor";
            dstDesc.clearBuffer = false;
            dstDesc.depthBufferBits = 0;
            TextureHandle dstColor = renderGraph.CreateTexture(dstDesc);

            using (var builder = renderGraph.AddRasterRenderPass<CompositePassData>("Underwater RT Composite", out var data))
            {
                data.Material = compositeMat;
                data.SourceColor = activeColor;
                data.RtTex = rtHandle;
                data.HasRtTex = rtHandle.IsValid();
                float shaderMode = data.HasRtTex ? 2.0f : 1.0f;
                data.Params = new Vector4(
                    shaderMode,
                    AdaptiveGraphicsProfile.RtAoStrength,
                    AdaptiveGraphicsProfile.RtReflectionStrength,
                    depthFrac);
                data.Water = new Vector4(surfaceCol.r, surfaceCol.g, surfaceCol.b, daylight);
                data.Texel = new Vector4(1f / halfW, 1f / halfH, 1f / fullW, 1f / fullH);
                data.CausticParams = new Vector4(Time.time, 0.46f, 0.22f, 0f);
                data.InvViewProj = invVp;

                builder.UseTexture(data.SourceColor, AccessFlags.Read);
                if (data.HasRtTex)
                    builder.UseTexture(data.RtTex, AccessFlags.Read);
                if (resources.cameraDepthTexture.IsValid())
                    builder.UseTexture(resources.cameraDepthTexture, AccessFlags.Read);
                if (resources.cameraNormalsTexture.IsValid())
                    builder.UseTexture(resources.cameraNormalsTexture, AccessFlags.Read);

                builder.SetRenderAttachment(dstColor, 0, AccessFlags.Write);
                builder.AllowPassCulling(false);

                builder.SetRenderFunc((CompositePassData d, RasterGraphContext ctx) =>
                {
                    d.Material.SetVector(RtCompositeParamsId, d.Params);
                    d.Material.SetVector(RtCompositeWaterId, d.Water);
                    d.Material.SetVector(RtCompositeTexelId, d.Texel);
                    d.Material.SetVector(RtCausticParamsId, d.CausticParams);
                    d.Material.SetMatrix(RtCompositeInvVPId, d.InvViewProj);
                    if (d.HasRtTex)
                        d.Material.SetTexture(RtTexId, d.RtTex);

                    Blitter.BlitTexture(ctx.cmd, d.SourceColor, new Vector4(1f, 1f, 0f, 0f), d.Material, 0);
                });
            }

            resources.cameraColor = dstColor;
        }
    }
}
