// Animated URP transparent shader for deep-sea Brine Pools (halocline lakes)
// and Underwater Brine Waterfalls (dense hypersaline cascades pouring down cliffs).
Shader "SwitchShark/Brine Hazard"
{
    Properties
    {
        _BaseColor ("Brine Core Color", Color) = (0.16, 0.78, 0.72, 0.72)
        _RimColor ("Salt Crust / Foam Color", Color) = (0.76, 0.98, 0.94, 0.92)
        _FlowSpeed ("Flow Speed (Y = waterfall, X = ripple)", Vector) = (0.4, 0.0, 0, 0)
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
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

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
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _RimColor;
                float4 _FlowSpeed;
                half _IsWaterfall;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posOS = IN.positionOS.xyz;
                float t = _Time.y;
                if (_IsWaterfall < 0.5h)
                {
                    // Gentle dense-liquid halocline waves across the brine lake surface.
                    float r = length(IN.uv * 2.0 - 1.0);
                    float swell = sin(posOS.x * 3.5 + t * 1.4) * cos(posOS.z * 3.2 - t * 1.1) * 0.045;
                    posOS.y += swell * saturate(1.0 - r * 0.85);
                }
                else
                {
                    // Subtle billowing curtain flutter on the cascading underwater waterfall.
                    float flutter = sin(IN.uv.y * 10.0 - t * 4.5 + IN.uv.x * 5.0) * 0.035;
                    posOS += IN.normalOS * flutter * sin(IN.uv.y * 3.14159);
                }

                float3 posWS = TransformObjectToWorld(posOS);
                OUT.positionHCS = TransformWorldToHClip(posWS);
                OUT.posWS = posWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float t = _Time.y;
                half3 viewDir = normalize(GetWorldSpaceNormalizeViewDir(IN.posWS));
                half3 n = normalize(IN.normalWS);
                half fresnel = pow(1.0h - saturate(abs(dot(n, viewDir))), 2.0h);

                if (_IsWaterfall < 0.5h)
                {
                    // ---- BRINE POOL: eerie mirror-like halocline + milky salt shoreline ----
                    float2 centered = IN.uv * 2.0 - 1.0;
                    float dist = length(centered);
                    if (dist > 1.0) discard;

                    float angle = atan2(centered.y, centered.x);
                    float edgeWobble = sin(angle * 5.0 + t * 0.5) * 0.04 + cos(angle * 9.0 - t * 0.35) * 0.025;
                    float d = saturate(dist + edgeWobble);

                    float wave1 = sin(centered.x * 12.0 + t * _FlowSpeed.x * 2.4 + cos(centered.y * 9.0 - t * 1.3));
                    float wave2 = cos(centered.y * 15.0 - t * _FlowSpeed.x * 1.9 + sin(centered.x * 8.0 + t * 1.1));
                    half shimmer = saturate((wave1 * wave2) * 0.5 + 0.5);

                    // Bright salty crust ring around the shoreline + glowing halocline sheen
                    half shoreRing = smoothstep(0.74h, 0.90h, (half)d) * smoothstep(1.0h, 0.92h, (half)d);
                    half fadeOuter = smoothstep(1.0h, 0.86h, (half)d);
                    half core = (0.65h + shimmer * 0.35h) * fadeOuter;

                    half3 col = lerp(_BaseColor.rgb, _RimColor.rgb, saturate(shoreRing * 0.95h + fresnel * 0.45h + shimmer * 0.22h));
                    half alpha = saturate((core * _BaseColor.a + shoreRing * _RimColor.a * 0.65h) * fadeOuter);
                    return half4(col, alpha);
                }
                else
                {
                    // ---- UNDERWATER BRINE WATERFALL: silky cascading hypersaline streams ----
                    float u = IN.uv.x;
                    float v = IN.uv.y; // 0 = crest/top, 1 = plunge base

                    float streakA = sin(u * 24.0 + sin(v * 6.0 - t * _FlowSpeed.y * 1.8) * 1.4);
                    float streakB = cos(u * 38.0 - v * 12.0 + t * _FlowSpeed.y * 2.6);
                    float flow = sin(v * 18.0 - t * _FlowSpeed.y * 3.4 + streakA * 1.1);
                    half ribbons = saturate(0.45h + (half)(streakA * 0.25 + streakB * 0.18 + flow * 0.25));

                    half sideFade = smoothstep(0.0h, 0.18h, (half)u) * smoothstep(1.0h, 0.82h, (half)u);
                    half topFade = smoothstep(0.0h, 0.12h, (half)v);
                    half botMist = smoothstep(0.72h, 0.96h, (half)v) * smoothstep(1.0h, 0.92h, (half)v);
                    half endFade = smoothstep(1.0h, 0.88h, (half)v);

                    half3 col = lerp(_BaseColor.rgb, _RimColor.rgb, saturate(ribbons * 0.55h + botMist * 0.85h + fresnel * 0.35h));
                    half alpha = saturate((ribbons * _BaseColor.a + botMist * 0.55h) * sideFade * topFade * endFade);
                    return half4(col, alpha);
                }
            }
            ENDHLSL
        }
    }
}
