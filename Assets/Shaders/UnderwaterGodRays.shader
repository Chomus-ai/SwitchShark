Shader "SwitchShark/Underwater GodRays"
{
    Properties
    {
        _Color ("Beam Color", Color) = (0.38, 0.88, 0.96, 1)
        _Intensity ("Intensity", Range(0, 3)) = 0.55
        _ShimmerSpeed ("Shimmer Speed", Range(0, 3)) = 0.45
        _EdgePower ("Edge Softness", Range(0.5, 4)) = 1.65
    }
    SubShader
    {
        Tags { "Queue" = "Transparent+5" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Blend One One
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half _Intensity;
                half _ShimmerSpeed;
                half _EdgePower;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float2 uv         : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float2 uv          : TEXCOORD0;
                float3 worldPos    : TEXCOORD1;
                float3 worldNormal : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(OUT);
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionHCS = posInputs.positionCS;
                OUT.worldPos = posInputs.positionWS;
                OUT.worldNormal = TransformObjectToWorldNormal(IN.normalOS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                // Smooth Gaussian cross-beam profile (zero sharp center peak or quad seam)
                half x = IN.uv.x * 2.0h - 1.0h;
                half horiz = exp(-x * x * 4.2h) * smoothstep(1.0h, 0.72h, abs(x));

                // Soft vertical fade: brightest near surface (v=1), fading cleanly at top & deep end (v=0)
                half vertFade = smoothstep(0.0h, 0.55h, (half)IN.uv.y) * smoothstep(1.0h, 0.86h, (half)IN.uv.y);

                // Strong grazing-angle fade so crossed quads never form vertical bright lines
                float3 viewDir = normalize(GetWorldSpaceViewDir(IN.worldPos));
                half fresnel = pow(saturate(abs(dot(normalize(IN.worldNormal), viewDir))), max(_EdgePower, 2.6h));

                // Dual-octave underwater caustic ribbon shimmer
                float t = _Time.y * (float)_ShimmerSpeed;
                float ray1 = sin(IN.uv.x * 11.0 + IN.worldPos.x * 0.08 + t * 1.1) * 0.5 + 0.5;
                float ray2 = sin(IN.uv.x * 19.0 - IN.uv.y * 4.5 + IN.worldPos.z * 0.07 - t * 0.85) * 0.5 + 0.5;
                half shimmer = (half)(0.52 + 0.48 * (ray1 * 0.65 + ray2 * 0.35));

                // Smooth fade out when camera gets super close to avoid harsh screen flash
                float camDist = length(_WorldSpaceCameraPos.xyz - IN.worldPos);
                half nearFade = (half)smoothstep(4.0, 14.0, camDist);

                half alpha = horiz * vertFade * fresnel * shimmer * nearFade * _Intensity;
                return half4(_Color.rgb * alpha, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
