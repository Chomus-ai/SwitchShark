// Subtle Fresnel silhouette edge highlight for edible prey in URP.
// Keeps the creature's natural body colors clear in the center while softly glowing along its outer rim.
Shader "SwitchShark/Prey Edge Highlight"
{
    Properties
    {
        _RimColor ("Edge Color", Color) = (0.28, 1.0, 0.56, 0.42)
        _RimPower ("Edge Sharpness", Range(1.0, 6.0)) = 2.6
        _RimThreshold ("Edge Start", Range(0.0, 0.8)) = 0.22
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+5"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "PreyEdgeRim"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS    : TEXCOORD0;
                float3 viewDirWS   : TEXCOORD1;
            };

            CBUFFER_START(UnityPerMaterial)
                half4 _RimColor;
                half _RimPower;
                half _RimThreshold;
            CBUFFER_END

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 n = normalize(IN.normalWS);
                half3 v = normalize(IN.viewDirWS);
                half fresnel = 1.0h - saturate(abs(dot(n, v)));
                half rim = smoothstep(_RimThreshold, 1.0h, fresnel);
                rim = pow(rim, _RimPower);
                return half4(_RimColor.rgb, rim * _RimColor.a);
            }
            ENDHLSL
        }
    }
}
