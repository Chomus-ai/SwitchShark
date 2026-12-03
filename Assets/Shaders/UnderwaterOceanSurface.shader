Shader "SwitchShark/Underwater Ocean Surface"
{
    Properties
    {
        _ZenithColor ("Snell Window Sky Color", Color) = (0.48, 0.88, 0.94, 1)
        _EdgeColor ("Snell Rim Turquoise", Color) = (0.14, 0.54, 0.62, 1)
        _DeepReflectColor ("Total Internal Reflection Deep", Color) = (0.02, 0.14, 0.24, 1)
        _WaveScale ("Wave Scale", Float) = 0.045
        _WaveSpeed ("Wave Speed", Float) = 0.55
        _SunIntensity ("Sun Glint Intensity", Range(0, 3)) = 1.4
        _Daylight ("Daylight Factor", Range(0, 1)) = 0.85
    }

    SubShader
    {
        Tags { "Queue"="Transparent-10" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Name "UnderwaterSurfaceUnderside"

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _EdgeColor;
                half4 _DeepReflectColor;
                float _WaveScale;
                float _WaveSpeed;
                half _SunIntensity;
                half _Daylight;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 positionWS  : TEXCOORD0;
                float  fogFactor   : TEXCOORD1;
            };

            float WaveHeight(float2 p, float t)
            {
                float w1 = sin(p.x * 1.1 + p.y * 0.7 + t * 1.25);
                float w2 = cos(p.x * 0.65 - p.y * 1.35 - t * 0.92);
                float w3 = sin(p.x * 2.35 - p.y * 1.85 + t * 1.75) * 0.45;
                float w4 = cos(p.x * 3.7 + p.y * 2.9 - t * 2.10) * 0.22;
                return (w1 + w2 + w3 + w4) * 0.35;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                float t = _Time.y * _WaveSpeed;
                posWS.y += WaveHeight(posWS.xz * _WaveScale, t) * 1.25;
                OUT.positionWS = posWS;
                OUT.positionHCS = TransformWorldToHClip(posWS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionHCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.positionWS.xz * _WaveScale;
                float t = _Time.y * _WaveSpeed;

                // Analytical wave normal via finite differences for crisp rippling refraction
                float eps = 0.08;
                float hC = WaveHeight(p, t);
                float hX = WaveHeight(p + float2(eps, 0.0), t);
                float hZ = WaveHeight(p + float2(0.0, eps), t);
                float3 waveN = normalize(float3(-(hX - hC) * 2.2, -1.0, -(hZ - hC) * 2.2));

                float3 viewToSurface = normalize(IN.positionWS - _WorldSpaceCameraPos.xyz);
                float upDot = saturate(viewToSurface.y);

                // Perturb view angle with surface wave normal for authentic shimmering Snell's window
                float perturbedUp = saturate(upDot + dot(waveN.xz, viewToSurface.xz) * 0.28);

                // Critical angle for water-air interface (~48.6 deg -> cos ~ 0.66)
                float snellMask = smoothstep(0.36, 0.78, perturbedUp);
                float snellRim = smoothstep(0.28, 0.62, perturbedUp) * (1.0 - smoothstep(0.62, 0.88, perturbedUp));

                float3 sunDir = normalize(float3(0.24, 0.94, -0.22));
                float3 refracted = normalize(viewToSurface + waveN * 0.32);
                float sunDisc = pow(saturate(dot(refracted, sunDir)), 28.0);
                float rippleGlint = pow(saturate(dot(normalize(waveN + float3(0, -1, 0)), -sunDir)), 12.0);

                float lightMult = lerp(0.32, 1.0, (float)_Daylight);
                half3 deepCol = _DeepReflectColor.rgb * (half)(0.45 + 0.55 * lightMult);
                half3 skyCol = lerp(_EdgeColor.rgb, _ZenithColor.rgb, (half)smoothstep(0.55, 0.96, perturbedUp)) * (half)lightMult;

                half3 color = lerp(deepCol, skyCol, (half)snellMask);
                color += _EdgeColor.rgb * (half)(snellRim * 0.45 * lightMult);
                color += half3(0.82h, 0.98h, 1.0h) * (half)((sunDisc * 1.45 + rippleGlint * 0.35) * lightMult) * _SunIntensity;

                // Smoothly fade distant ocean surface into horizon fog
                float camDist = length(IN.positionWS - _WorldSpaceCameraPos.xyz);
                half alpha = (half)(saturate(1.0 - smoothstep(220.0, 680.0, camDist)) * 0.92);
                color = MixFog(color, IN.fogFactor);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
