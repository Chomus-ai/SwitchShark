// Photorealistic URP transparent shader for deep-sea Brine Pools (dark mirror-like hypersaline lakes)
// and Underwater Brine Waterfalls (silky multi-octave fluid cataracts with soft depth blending & fog).
Shader "SwitchShark/Brine Hazard"
{
    Properties
    {
        _BaseColor ("Brine Core Color", Color) = (0.04, 0.24, 0.28, 0.78)
        _RimColor ("Halocline Mist / Foam Color", Color) = (0.44, 0.82, 0.82, 0.85)
        _FlowSpeed ("Flow Speed (Y = waterfall, X = ripple)", Vector) = (0.35, 1.15, 0, 0)
        _IsWaterfall ("Is Waterfall (0 = Pool, 1 = Waterfall)", Range(0, 1)) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+1"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "BrineSurface"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 posWS       : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                float4 screenPos   : TEXCOORD3;
                float  fogFactor   : TEXCOORD4;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RimColor;
                float4 _FlowSpeed;
                half _IsWaterfall;
            CBUFFER_END

            float BrineHash(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.53);
                return frac(p.x * p.y);
            }

            float BrineNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = BrineHash(i);
                float b = BrineHash(i + float2(1.0, 0.0));
                float c = BrineHash(i + float2(0.0, 1.0));
                float d = BrineHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float BrineFbm(float2 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                for (int i = 0; i < 4; i++)
                {
                    sum += BrineNoise(p) * amp;
                    p = p * 2.04 + float2(17.3, 9.1);
                    amp *= 0.5;
                }
                return sum;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posOS = IN.positionOS.xyz;
                float t = _Time.y;
                if (_IsWaterfall < 0.5h)
                {
                    // Slow, heavy hypersaline halocline swell across the lake center
                    float r = length(IN.uv * 2.0 - 1.0);
                    float swell = (sin(posOS.x * 2.8 + t * 0.95) * cos(posOS.z * 2.4 - t * 0.78)
                                + 0.5 * sin((posOS.x + posOS.z) * 4.2 + t * 1.3)) * 0.035;
                    posOS.y += swell * saturate(1.0 - r * 0.9);
                }
                else
                {
                    // Gentle organic billowing undulation along the falling dense brine cascade
                    float wave = sin(IN.uv.y * 8.0 - t * 3.2 + IN.uv.x * 4.5) * 0.14
                               + cos(IN.uv.y * 14.0 - t * 4.6 - IN.uv.x * 6.0) * 0.07;
                    float env = sin(saturate(IN.uv.y) * 3.14159) * sin(saturate(IN.uv.x) * 3.14159);
                    posOS += IN.normalOS * wave * env;
                }

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.posWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.screenPos = ComputeScreenPos(posInputs.positionCS);
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y;
                float3 viewDir = normalize(GetWorldSpaceNormalizeViewDir(IN.posWS));
                float3 n = normalize(IN.normalWS);

                // Soft depth difference against underlying seabed & cliff rocks (eliminates hard clipping edges!)
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float sceneEyeZ = LinearEyeDepth(SampleSceneDepth(screenUV), _ZBufferParams);
                float surfEyeZ = LinearEyeDepth(IN.positionHCS.z, _ZBufferParams);
                float depthDiff = max(0.0, sceneEyeZ - surfEyeZ);

                if (_IsWaterfall < 0.5h)
                {
                    // ---- BRINE POOL: BBC Blue Planet II dark mirror-like hypersaline lake ----
                    float2 centered = IN.uv * 2.0 - 1.0;
                    float dist = length(centered);
                    if (dist > 1.0) discard;

                    // World-space domain-warped fBM for silky churning halocline eddies (never tiled or blotchy!)
                    float2 wp = IN.posWS.xz * 0.16;
                    float warpA = BrineFbm(wp + float2(t * 0.06, -t * 0.045));
                    float warpB = BrineFbm(wp * 1.4 + float2(-t * 0.05, t * 0.055) + warpA * 0.85);
                    float fineRipple = BrineFbm(wp * 3.6 + float2(warpB * 1.2, -t * 0.12));

                    // Perturbed liquid normal for glassy mirror-like Fresnel reflections
                    float3 rippledN = normalize(n + float3((warpA - 0.5) * 0.28, 0.0, (warpB - 0.5) * 0.28));
                    half fresnel = pow(1.0h - saturate(abs(dot(rippledN, viewDir))), 3.0h);

                    // Soft organic feathered edge using fBM + real scene-depth shoreline fade
                    float edgeNoise = (warpA - 0.5) * 0.16 + (fineRipple - 0.5) * 0.08;
                    float d = saturate(dist + edgeNoise);
                    half radialFade = smoothstep(0.99h, 0.72h, (half)d);
                    half depthEdgeFade = saturate((half)(depthDiff / 1.45));
                    // Delicate milky-blue hazy shoreline mist where brine meets seabed rock (subtle, never neon!)
                    half shoreMist = smoothstep(2.4h, 0.15h, (half)depthDiff) * depthEdgeFade * (0.45h + (half)fineRipple * 0.55h);
                    shoreMist += smoothstep(0.68h, 0.88h, (half)d) * radialFade * 0.25h;

                    // Nearly-invisible oily dark abyssal mirror: low overhead opacity so pickled carcasses & seabed
                    // remain dimly visible underneath, with an eerie grazing-angle Fresnel liquid reflection!
                    half3 darkAbyss = _BaseColor.rgb * (0.38h + (half)warpB * 0.36h);
                    half3 silkyVeil = lerp(_BaseColor.rgb * 1.15h, _RimColor.rgb, 0.52h);
                    half wisps = smoothstep(0.46h, 0.80h, (half)(warpB * 0.65 + fineRipple * 0.35));

                    // Subtle overhead specular reflection on the oily dense halocline interface
                    float3 lightDir = normalize(float3(0.24, 0.92, -0.22));
                    float3 halfVec = normalize(lightDir + viewDir);
                    half spec = pow(saturate(dot(rippledN, halfVec)), 64.0h) * 0.55h;

                    half3 col = lerp(darkAbyss, silkyVeil, saturate(wisps * 0.35h + fresnel * 0.74h + shoreMist * 0.30h));
                    col += _RimColor.rgb * (spec + fresnel * 0.28h);

                    half alpha = saturate((_BaseColor.a * (0.48h + wisps * 0.22h) + fresnel * 0.46h + shoreMist * 0.18h)
                                          * radialFade * lerp(0.25h, 1.0h, depthEdgeFade));
                    col = MixFog(col, IN.fogFactor);
                    return half4(col, alpha);
                }
                else
                {
                    // ---- UNDERWATER BRINE WATERFALL: silky, lacy cascading hypersaline density current ----
                    float u = IN.uv.x;
                    float v = IN.uv.y; // 0 = crest, 1 = plunge base
                    float spd = max(0.35, _FlowSpeed.y);

                    // Domain-warped multi-scale stretched fluid filaments (NO coarse vertical zebra stripes!)
                    float2 flowUV1 = float2(u * 4.8, v * 2.2 - t * spd * 0.42);
                    float2 flowUV2 = float2(u * 10.5, v * 4.5 - t * spd * 0.68);
                    float warp = BrineFbm(float2(u * 3.2, v * 2.4 - t * spd * 0.28));

                    float veil1 = BrineFbm(flowUV1 + float2((warp - 0.5) * 0.95, 0.0));
                    float veil2 = BrineFbm(flowUV2 + float2((veil1 - 0.5) * 1.25, -t * spd * 0.22));
                    float fineMist = BrineFbm(float2(u * 18.0 + veil1 * 1.4, v * 8.0 - t * spd * 0.92));

                    // Soft billowing fluid density + wispy lacy streaks (organic fluid, zero flat bars)
                    float fluidCore = smoothstep(0.24, 0.76, veil1 * 0.58 + veil2 * 0.42);
                    float lacyStreaks = smoothstep(0.46, 0.84, veil2 * 0.55 + fineMist * 0.45);

                    // Organic fBM-eroded sides, soft crest spill-in, soft tumbling plunge mist at bottom
                    float edgeErode = (warp - 0.5) * 0.20 + (veil2 - 0.5) * 0.10;
                    half sideFade = smoothstep(0.02h, 0.28h, (half)(u + edgeErode))
                                  * smoothstep(0.98h, 0.72h, (half)(u - edgeErode));
                    half topFade = smoothstep(0.0h, 0.18h, (half)v);
                    half botFade = smoothstep(1.0h, 0.74h, (half)v);
                    half plungeChurn = smoothstep(0.62h, 0.92h, (half)v) * botFade * (0.5h + (half)fineMist * 0.5h);

                    // Soft depth fade against rocks so the waterfall merges smoothly into cliffs & seabed
                    half depthSoft = saturate((half)(depthDiff / 1.6));
                    half camSoft = saturate((half)((surfEyeZ - 0.5) / 1.5));

                    // Volumetric liquid shading: deep misty blue-teal body + soft luminous froth on tumbling ridges
                    half fresnel = pow(1.0h - saturate(abs(dot(n, viewDir))), 2.2h);
                    half3 deepStream = _BaseColor.rgb * (0.62h + (half)fluidCore * 0.52h);
                    half3 frothCol = lerp(_BaseColor.rgb * 1.25h, _RimColor.rgb, 0.72h);
                    half3 col = lerp(deepStream, frothCol, saturate((half)lacyStreaks * 0.55h + plungeChurn * 0.65h + fresnel * 0.28h));

                    half alpha = saturate(((half)fluidCore * 0.46h + (half)lacyStreaks * 0.34h + plungeChurn * 0.32h)
                                          * _BaseColor.a * sideFade * topFade * botFade * depthSoft * camSoft);
                    if (alpha < 0.004h) discard;

                    col = MixFog(col, IN.fogFactor);
                    return half4(col, alpha);
                }
            }
            ENDHLSL
        }
    }
}
