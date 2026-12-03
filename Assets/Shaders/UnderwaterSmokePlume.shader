Shader "SwitchShark/Underwater Smoke Plume"
{
    Properties
    {
        _BaseMap ("Volumetric Smoke Atlas (RG=Normal B=Detail A=Mask)", 2D) = "white" {}
        _BaseColor ("Tint Color", Color) = (1, 1, 1, 1)
        _SoftFadeDist ("Soft Depth Fade Distance", Range(0.2, 6.0)) = 2.2
        _Turbulence ("Wisp Erosion Turbulence", Range(0.0, 1.0)) = 0.55
        _TopLightBoost ("Overhead Volumetric Shading", Range(0.0, 1.5)) = 0.72
        _RimScatter ("Edge Rim Light Scattering", Range(0.0, 1.5)) = 0.45
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+2"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "UnderwaterSmokeForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float _SoftFadeDist;
                float _Turbulence;
                float _TopLightBoost;
                float _RimScatter;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv         : TEXCOORD0;
                half4  color      : COLOR;
                float4 screenPos  : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
                float  fogFactor  : TEXCOORD3;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.screenPos  = ComputeScreenPos(posInputs.positionCS);
                OUT.uv         = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.color      = IN.color * _BaseColor;
                OUT.fogFactor  = ComputeFogFactor(posInputs.positionCS.z);
                return OUT;
            }

            // Lightweight procedural hash & smooth value noise for animated edge-erosion wisps
            float SmokeHash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float SmokeNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = SmokeHash(i);
                float b = SmokeHash(i + float2(1.0, 0.0));
                float c = SmokeHash(i + float2(0.0, 1.0));
                float d = SmokeHash(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y;

                // Subtle animated UV swirl so smoke wisps curl organically instead of looking static
                float2 swirlUV = IN.uv;
                float n1 = SmokeNoise(swirlUV * 3.4 + float2(t * 0.14, -t * 0.24));
                float n2 = SmokeNoise(swirlUV * 6.8 + float2(-t * 0.19, -t * 0.34));
                float wispNoise = n1 * 0.65 + n2 * 0.35;
                float2 warpedUV = swirlUV + (float2(n1, n2) - 0.5) * 0.085 * _Turbulence;

                half4 puff = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, warpedUV);

                // Decode baked 3D puff normal (RG), internal billowing density (B), soft mask (A)
                float2 nXY = puff.rg * 2.0 - 1.0;
                float nZ = sqrt(saturate(1.0 - dot(nXY, nXY)));
                float3 puffN = normalize(float3(nXY, nZ));

                // Erode outer edges with curling wisps as particle fades out (using vertex alpha)
                float edgeMask = puff.a;
                float detail = lerp(1.0, saturate(puff.b * 0.72 + wispNoise * 0.58), _Turbulence);
                float fadeErosion = smoothstep(0.04, 0.55, edgeMask * detail * (0.45 + 0.75 * IN.color.a));
                float alpha = saturate(edgeMask * detail * fadeErosion * IN.color.a * 1.35);

                // Soft depth blending against rocks, chimneys, shipwrecks & seabed (zero hard clipping seams)
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 1e-4);
                float rawSceneDepth = SampleSceneDepth(screenUV);
                float sceneEyeZ = LinearEyeDepth(rawSceneDepth, _ZBufferParams);
                float partEyeZ = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                float depthDelta = sceneEyeZ - partEyeZ;
                float softDepth = saturate(depthDelta / max(_SoftFadeDist, 0.05));
                // Also soften gently right in front of the camera lens so swimming through smoke feels silky
                float camSoft = saturate((partEyeZ - 0.45) / 1.8);
                alpha *= softDepth * camSoft;

                if (alpha < 0.004) discard;

                // Volumetric 3D lighting: top-lit billowing crests + deep shadowed core + translucent rim scatter
                float3 lightDir = normalize(float3(0.22, 0.88, 0.42));
                float topLit = saturate(dot(puffN, lightDir) * 0.5 + 0.5);
                float thickness = saturate(edgeMask * puff.b);
                float rim = pow(saturate(1.0 - nZ), 1.6) * (0.55 + 0.45 * topLit);

                half3 baseCol = IN.color.rgb;
                // Dense inner core is slightly deeper/moodier; sunlit crests & wispy edges brighten organically
                half3 coreCol = baseCol * lerp(0.58h, 1.0h + (half)_TopLightBoost * 0.45h, (half)topLit);
                half3 scatterTint = lerp(baseCol * 1.35h + half3(0.06h, 0.14h, 0.18h), half3(0.42h, 0.80h, 0.92h), 0.28h);
                half3 finalCol = coreCol + scatterTint * (half)(rim * _RimScatter * (1.0 - thickness * 0.45));

                // Blend naturally into underwater ocean fog
                finalCol = MixFog(finalCol, IN.fogFactor);
                return half4(finalCol, (half)alpha);
            }
            ENDHLSL
        }
    }
    Fallback "Sprites/Default"
}
