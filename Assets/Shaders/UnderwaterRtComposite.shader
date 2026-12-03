Shader "Hidden/SwitchShark/UnderwaterRtComposite"
{
    Properties
    {
        _MainTex ("Source", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            Name "UnderwaterRtComposite"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareNormalsTexture.hlsl"

            TEXTURE2D(_UnderwaterRtTex);
            SAMPLER(sampler_UnderwaterRtTex);

            float4 _RtCompositeParams;   // x = mode (0=off, 1=screen-space fallback, 2=hardware RT), y = aoStrength, z = reflStrength, w = depthFrac
            float4 _RtCompositeWater;    // rgb = surface bounce/caustic tint, a = daylight
            float4 _RtCompositeTexel;    // xy = 1 / rtSize, zw = 1 / fullSize
            float4 _RtCausticParams;     // x = time, y = causticStrength, z = worldScale, w = unused
            float4x4 _RtCompositeInvVP;

            // Fast seamless procedural dual-layer underwater caustic web (zero texture fetches)
            float CausticLayer(float2 p, float t)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float minDist = 1.0;
                float secondDist = 1.0;

                [unroll]
                for (int y = -1; y <= 1; y++)
                {
                    [unroll]
                    for (int x = -1; x <= 1; x++)
                    {
                        float2 neighbor = float2(x, y);
                        float2 cell = i + neighbor;
                        float h1 = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
                        float h2 = frac(sin(dot(cell, float2(269.5, 183.3))) * 43758.5453);
                        float2 pt = 0.5 + 0.42 * sin(t + 6.28318 * float2(h1, h2));
                        float d = length(neighbor + pt - f);
                        if (d < minDist)
                        {
                            secondDist = minDist;
                            minDist = d;
                        }
                        else if (d < secondDist)
                        {
                            secondDist = d;
                        }
                    }
                }
                float ridge = saturate(1.0 - (secondDist - minDist) * 3.8);
                return pow(ridge, 2.6);
            }

            float3 ComputeWorldCaustics(float3 worldPos, float3 normalWS, float t, float depthFrac, float daylight, float occlusion)
            {
                // Caustics hit upward-facing rocks, corals, terrain & creatures from the sunlit surface above
                float sunFacing = saturate(dot(normalWS, normalize(float3(0.26, 0.94, -0.22))));
                sunFacing = pow(sunFacing, 1.35);
                if (sunFacing < 0.02) return 0.0;

                // Strong in Sunlight (0..0.33), shimmering teal ripples across Twilight (0.33..0.82), zero in abyssal Midnight
                float depthFade = saturate(1.0 - smoothstep(0.24, 0.82, depthFrac));
                float strength = _RtCausticParams.y * depthFade * daylight * sunFacing * occlusion;
                if (strength < 0.004) return 0.0;

                // Slight diagonal sun projection onto world XZ plane
                float2 projUV = (worldPos.xz - worldPos.y * float2(0.24, -0.20)) * _RtCausticParams.z;

                // Subtle RGB chromatic dispersion like real sunlit ocean refraction
                float cR = CausticLayer(projUV + float2( 0.014,  0.008), t * 0.95);
                float cG = CausticLayer(projUV,                           t * 0.95);
                float cB = CausticLayer(projUV + float2(-0.014, -0.008), t * 0.95);
                float c2 = CausticLayer(projUV * 1.45 - float2(t * 0.14, -t * 0.11), -t * 0.72);

                float3 web = float3(cR, cG, cB) * 0.68 + c2 * 0.42;
                float3 causticTint = lerp(float3(0.32, 0.84, 0.94), float3(0.76, 1.0, 0.96), daylight);
                return web * causticTint * strength;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;

                // Ultra-subtle liquid ocean current refraction shimmer (distance-gated on background water only;
                // zero UI distortion and zero foreground edge smear)
                float rawDepthCheck = SampleSceneDepth(uv);
                float eyeCheck = LinearEyeDepth(rawDepthCheck, _ZBufferParams);
                float waveMask = smoothstep(10.0, 42.0, eyeCheck) * (1.0 - smoothstep(160.0, 260.0, eyeCheck));
                float tWave = _RtCausticParams.x;
                float2 shimmerOffset = float2(
                    sin(uv.y * 26.0 + tWave * 1.45),
                    cos(uv.x * 22.0 - tWave * 1.15)) * (0.00048 * waveMask);
                float2 sampleColorUv = saturate(uv + shimmerOffset);

                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sampleColorUv);

                float mode = _RtCompositeParams.x;
                if (mode < 0.5)
                    return src;

                float rawDepth = SampleSceneDepth(uv);
            #if UNITY_REVERSED_Z
                if (rawDepth <= 0.00001)
                    return src;
            #else
                if (rawDepth >= 0.99999)
                    return src;
            #endif

                float linearEye = LinearEyeDepth(rawDepth, _ZBufferParams);
                float distFade = saturate(1.0 - (linearEye - 8.0) / 76.0);
                if (distFade <= 0.001)
                    return src;

                float aoStrength = _RtCompositeParams.y;
                float reflStrength = _RtCompositeParams.z;
                float depthFrac = _RtCompositeParams.w;
                float daylight = _RtCompositeWater.a;

                // Reconstruct world position + normal for world-space caustics & wet scatter
                float2 ndc = uv * 2.0 - 1.0;
            #if UNITY_UV_STARTS_AT_TOP
                ndc.y = -ndc.y;
            #endif
                float4 worldH = mul(_RtCompositeInvVP, float4(ndc, rawDepth, 1.0));
                float3 worldPos = worldH.xyz / max(abs(worldH.w), 1e-5);
                float3 nWS = SampleSceneNormals(uv);
                float nLen = length(nWS);
                nWS = nLen > 0.001 ? (nWS / nLen) : float3(0.0, 1.0, 0.0);

                float3 result;
                if (mode > 1.5)
                {
                    // Mode 2: Bilateral 3x3 denoised Hardware Ray Tracing composite + RT-occluded World Caustics
                    float3 accumRefl = 0.0;
                    float accumAo = 0.0;
                    float totalWeight = 0.0;
                    float2 rtTexel = _RtCompositeTexel.xy;

                    [unroll]
                    for (int oy = -1; oy <= 1; oy++)
                    {
                        [unroll]
                        for (int ox = -1; ox <= 1; ox++)
                        {
                            float2 sampleUv = uv + float2(ox, oy) * rtTexel;
                            float sampleRawDepth = SampleSceneDepth(sampleUv);
                            float sampleEye = LinearEyeDepth(sampleRawDepth, _ZBufferParams);
                            float depthDiff = abs(sampleEye - linearEye);
                            float w = exp(-depthDiff * 1.4) * (ox == 0 && oy == 0 ? 1.5 : 0.85);
                            float4 rtVal = SAMPLE_TEXTURE2D(_UnderwaterRtTex, sampler_UnderwaterRtTex, sampleUv);
                            accumRefl += rtVal.rgb * w;
                            accumAo += rtVal.a * w;
                            totalWeight += w;
                        }
                    }

                    float3 rtRefl = accumRefl / max(totalWeight, 1e-4);
                    float rtAo = accumAo / max(totalWeight, 1e-4);

                    // Real ray-traced cliff/overhang occlusion masks the sunlit caustics!
                    float3 caustics = ComputeWorldCaustics(worldPos, nWS, _RtCausticParams.x, depthFrac, daylight, rtAo);
                    float aoFactor = lerp(1.0, rtAo, aoStrength * distFade);
                    result = src.rgb * aoFactor + (rtRefl * reflStrength + caustics) * distFade;
                }
                else
                {
                    // Mode 1: Fast cross-platform Screen-Space Underwater Contact AO + World Caustics + Soft Scatter
                    float2 texel = _RtCompositeTexel.zw;
                    float radius = lerp(2.8, 1.3, saturate(linearEye / 48.0));

                    float occluded = 0.0;
                    const float2 offsets[4] = {
                        float2( 1.0,  0.6),
                        float2(-1.0, -0.6),
                        float2(-0.6,  1.0),
                        float2( 0.6, -1.0)
                    };

                    [unroll]
                    for (int i = 0; i < 4; i++)
                    {
                        float sDepth = SampleSceneDepth(uv + offsets[i] * texel * radius);
                        float sEye = LinearEyeDepth(sDepth, _ZBufferParams);
                        float diff = linearEye - sEye;
                        occluded += smoothstep(0.08, 1.05, diff) * (1.0 - smoothstep(1.3, 4.8, diff));
                    }
                    float ssao = 1.0 - saturate(occluded * 0.25) * aoStrength * distFade;

                    float3 caustics = ComputeWorldCaustics(worldPos, nWS, _RtCausticParams.x, depthFrac, daylight, ssao);
                    float upGlow = saturate(nWS.y * 0.5 + 0.5);
                    float upperWater = saturate(1.0 - depthFrac * 0.95);
                    float3 wetBounce = _RtCompositeWater.rgb * (upGlow * upGlow) * (0.032 + 0.045 * daylight) * upperWater * reflStrength * distFade;

                    result = src.rgb * ssao + wetBounce + caustics * distFade;
                }

                // Depth-gated 3D surface micro-detail crispness (enhances coral fronds, rocks & seabed ripples
                // without haloing silhouette edges or adding distant fog noise)
                float detailMask = saturate(1.0 - (linearEye - 4.0) / 38.0);
                if (detailMask > 0.01)
                {
                    float2 px = _RtCompositeTexel.zw;
                    float3 nCol = 0.0;
                    float wSum = 0.0;
                    const float2 dOff[4] = { float2(1, 0), float2(-1, 0), float2(0, 1), float2(0, -1) };
                    [unroll]
                    for (int k = 0; k < 4; k++)
                    {
                        float2 sUv = uv + dOff[k] * px;
                        float sEye = LinearEyeDepth(SampleSceneDepth(sUv), _ZBufferParams);
                        // Reject samples across depth discontinuities to guarantee zero silhouette halos
                        float w = step(abs(sEye - linearEye), 0.35);
                        nCol += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, sUv).rgb * w;
                        wSum += w;
                    }
                    if (wSum > 0.5)
                    {
                        float3 localAvg = nCol / wSum;
                        float3 microDetail = clamp(src.rgb - localAvg, -0.14, 0.14);
                        result = max(0.0, result + microDetail * (0.42 * detailMask));
                    }
                }

                return half4(result, src.a);
            }
            ENDHLSL
        }
    }
}
