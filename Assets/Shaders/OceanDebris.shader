// Animated URP transparent shader for human-impact marine debris:
//   _Mode = 0 : Drifting Ghost Fishing Net (swaying diamond mesh curtain with frayed tattered hem)
//   _Mode = 1 : Drifting Plastic Bag (translucent billowing polyethylene film, NO green prey glow)
Shader "SwitchShark/Ocean Debris"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.58, 0.72, 0.70, 0.82)
        _AccentColor ("Highlight / Weathered Edge Color", Color) = (0.78, 0.88, 0.85, 0.90)
        _Mode ("Mode (0 = Ghost Net, 1 = Plastic Bag)", Range(0, 1)) = 0
        _SwaySpeed ("Sway Speed", Float) = 1.4
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+2"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "OceanDebris"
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
                half4 _AccentColor;
                half _Mode;
                float _SwaySpeed;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posOS = IN.positionOS.xyz;
                float t = _Time.y * _SwaySpeed;

                if (_Mode < 0.5h)
                {
                    // Ghost fishing net curtain: anchored at top headline (uv.y = 1), billowing freely below.
                    float hang = saturate(1.0 - IN.uv.y);
                    float waveA = sin(IN.uv.x * 6.5 + t * 1.15 + IN.uv.y * 2.2);
                    float waveB = cos(IN.uv.x * 11.0 - t * 0.85 + IN.uv.y * 4.5);
                    posOS.z += (waveA * 0.55 + waveB * 0.22) * hang * hang;
                    posOS.x += sin(IN.uv.y * 4.2 - t * 0.9) * 0.14 * hang;
                }
                else
                {
                    // Drifting plastic bag: soft jellyfish-like undulating flutter in the current.
                    float flutter = sin(posOS.y * 5.0 + t * 2.1 + posOS.x * 3.5) * 0.085;
                    float ripple  = cos(posOS.z * 6.0 - t * 1.7 + posOS.y * 3.0) * 0.055;
                    posOS += IN.normalOS * (flutter + ripple);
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
                half3 viewDir = normalize(GetWorldSpaceNormalizeViewDir(IN.posWS));
                half3 n = normalize(IN.normalWS);
                half fresnel = pow(1.0h - saturate(abs(dot(n, viewDir))), 2.2h);

                if (_Mode < 0.5h)
                {
                    // ---- GHOST FISHING NET: diamond gillnet lattice + tattered bottom edge ----
                    float u = IN.uv.x;
                    float v = IN.uv.y; // 1 = top float line, 0 = ragged bottom

                    // Organic jagged tear along the bottom hem + small torn holes inside the net
                    float tearLine = 0.08 + 0.14 * (0.5 + 0.5 * sin(u * 19.0 + sin(u * 7.0) * 1.5))
                                          + 0.06 * cos(u * 37.0);
                    if (v < tearLine) discard;

                    float holeNoise = sin(u * 17.0 + 1.3) * cos(v * 13.0 - 0.7) + 0.45 * sin(u * 29.0 - v * 23.0);
                    half intact = smoothstep(-0.78h, -0.58h, (half)holeNoise);

                    // Crisscross diagonal diamond mesh strands
                    float2 grid = float2(u * 26.0, v * 16.0);
                    float d1 = abs(frac(grid.x + grid.y) - 0.5);
                    float d2 = abs(frac(grid.x - grid.y) - 0.5);
                    half strand1 = 1.0h - smoothstep(0.055h, 0.125h, (half)d1);
                    half strand2 = 1.0h - smoothstep(0.055h, 0.125h, (half)d2);
                    half mesh = saturate(max(strand1, strand2));

                    // Thick top headline rope + subtle translucent algae film trapped in knots
                    half topRope = smoothstep(0.955h, 0.985h, (half)v);
                    half knots = saturate(strand1 * strand2);
                    half sideFade = smoothstep(0.0h, 0.05h, (half)u) * smoothstep(1.0h, 0.95h, (half)u);
                    half hemFade = smoothstep((half)tearLine, (half)(tearLine + 0.06), (half)v);

                    half pattern = saturate(mesh * 0.88h + topRope + knots * 0.35h + 0.09h);
                    half alpha = saturate(pattern * _BaseColor.a * intact * sideFade * hemFade);
                    if (alpha < 0.03h) discard;

                    half3 col = lerp(_BaseColor.rgb, _AccentColor.rgb, saturate(fresnel * 0.55h + topRope * 0.65h + knots * 0.30h));
                    return half4(col, alpha);
                }
                else
                {
                    // ---- DRIFTING PLASTIC BAG: silky ghostly milky-white translucent film ----
                    float crease = sin(IN.uv.x * 16.0 + IN.uv.y * 8.0) * cos(IN.uv.y * 14.0 - IN.uv.x * 6.0);
                    half wrinkle = saturate(0.5h + (half)(crease * 0.35));

                    // Soft rim sheen typical of thin polyethylene drifting in dark seawater
                    half3 col = lerp(_BaseColor.rgb, _AccentColor.rgb, saturate(fresnel * 0.85h + wrinkle * 0.25h));
                    half alpha = saturate(_BaseColor.a * (0.28h + fresnel * 0.72h + wrinkle * 0.14h));
                    return half4(col, alpha);
                }
            }
            ENDHLSL
        }
    }
}
