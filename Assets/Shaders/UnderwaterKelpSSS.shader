Shader "SwitchShark/Underwater Kelp SSS"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.14, 0.34, 0.16, 1)
        _TipColor ("Tip Color", Color) = (0.34, 0.56, 0.20, 1)
        _SssColor ("Subsurface Backlit Color", Color) = (0.58, 0.86, 0.32, 1)
        _SssStrength ("Subsurface Strength", Range(0, 2.5)) = 1.15
        _SwayAmp ("Current Sway Amplitude", Range(0, 2)) = 0.55
        _SwaySpeed ("Current Sway Speed", Range(0, 4)) = 1.15
        _CausticStrength ("Caustic Shimmer", Range(0, 1.5)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" }
        Cull Off
        ZWrite On

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _TipColor;
                half4 _SssColor;
                half _SssStrength;
                half _SwayAmp;
                half _SwaySpeed;
                half _CausticStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                float4 color      : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float3 normalWS    : TEXCOORD1;
                float2 uv          : TEXCOORD2;
                float  fogFactor   : TEXCOORD3;
                half4  color       : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);

                // World-space anchor phase so every kelp stalk sways smoothly with the ocean current
                float3 rootWS = TransformObjectToWorld(float3(0, 0, 0));
                float phase = rootWS.x * 0.17 + rootWS.z * 0.13;
                float h = saturate(IN.uv.y);
                float bend = h * h;

                float t = _Time.y * (float)_SwaySpeed;
                float primaryWave = sin(t + phase + IN.positionOS.y * 0.35);
                float secondaryFlutter = sin(t * 2.15 + phase * 1.9 + IN.positionOS.x * 2.5 + IN.positionOS.y * 1.1) * 0.22;

                float3 posOS = IN.positionOS.xyz;
                posOS.x += (primaryWave + secondaryFlutter) * (float)_SwayAmp * bend;
                posOS.z += cos(t * 0.82 + phase * 1.3 + IN.positionOS.y * 0.28) * (float)_SwayAmp * 0.65 * bend;

                VertexPositionInputs posInputs = GetVertexPositionInputs(posOS);
                OUT.positionHCS = posInputs.positionCS;
                OUT.positionWS = posInputs.positionWS;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN, half facing : VFACE) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(IN);

                float3 N = normalize(IN.normalWS) * (facing >= 0.0h ? 1.0h : -1.0h);
                float3 V = normalize(GetWorldSpaceViewDir(IN.positionWS));

                // Organic frond rib & mottled bio-variation from UV + world position
                float vein = 0.88 + 0.12 * sin(IN.uv.x * 22.0) * cos(IN.uv.y * 34.0);
                float blotch = 0.86 + 0.14 * sin(IN.positionWS.x * 0.9 + IN.positionWS.y * 0.7) * cos(IN.positionWS.z * 0.85);
                half3 albedo = lerp(_BaseColor.rgb, _TipColor.rgb, saturate(IN.uv.y * 0.9 + IN.color.g * 0.25)) * (half)(vein * blotch);

                // Depth-based light attenuation matching SwitchShark's 125m water column
                float upperWater = saturate((IN.positionWS.y - 18.0) / 85.0);

                Light mainLight = GetMainLight();
                float3 L = normalize(float3(0.24, 0.94, -0.22));
                if (length(mainLight.direction) > 0.01)
                    L = normalize(mainLight.direction);

                half ndl = saturate(dot(N, L) * 0.5h + 0.5h); // wrapped diffuse for organic plant fronds
                half3 directDiffuse = albedo * mainLight.color * (ndl * 0.85h);

                // Backlit Subsurface Scattering (SSS): golden-emerald translucency when light shines through fronds
                float backLight = pow(saturate(dot(V, -L + N * 0.35)), 2.4);
                float edgeRim = pow(1.0 - saturate(abs(dot(N, V))), 2.2);
                half thinness = (half)(0.35 + 0.65 * IN.uv.y);
                half3 sss = _SssColor.rgb * (half)((backLight * 0.85 + edgeRim * 0.35) * (0.25 + 0.75 * upperWater)) * _SssStrength * thinness;

                // Subtle moving sunlit caustic shimmer on upper blades
                float ct = _Time.y * 1.1;
                float c1 = sin(IN.positionWS.x * 0.9 + IN.positionWS.y * 0.4 + ct) * cos(IN.positionWS.z * 0.85 - ct * 0.8);
                half caustic = pow(saturate(c1 * 0.5h + 0.5h), 3.0h) * _CausticStrength * (half)upperWater * (half)IN.uv.y;

                // Trilight underwater ambient
                half3 ambient = albedo * SampleSH(N) * 0.95h;

                half3 color = ambient + directDiffuse + sss + _SssColor.rgb * caustic * 0.45h;
                color = MixFog(color, IN.fogFactor);
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
