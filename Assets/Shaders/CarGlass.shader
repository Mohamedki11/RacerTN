// RacerTN/CarGlass
// See-through car windows: a dark tint + the sky mirrored on top (more mirror when you look along the glass).
// The garage's window tint (Clear / Dark / Black) works on it: CarPaint sends the same _GlassTint value.
Shader "RacerTN/CarGlass"
{
    Properties
    {
        _GlassTint ("Window Tint (set by Car Paint)", Color) = (1, 1, 1, 1)
        _LetThrough ("Light Let Through (clear glass)", Range(0, 1)) = 0.62
        _Reflection ("Reflection", Range(0, 1)) = 0.8
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite Off
            Blend One OneMinusSrcAlpha          // colour = mirror, alpha = how much is hidden behind

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlassTint;
                half _LetThrough;
                half _Reflection;
            CBUFFER_END

            // The fresh picture of the sky that SeaReflection.cs makes (the same one as on the paint)
            TEXTURECUBE(_SeaReflection); SAMPLER(sampler_SeaReflection);
            float4 _SeaReflection_HDR;
            float _SeaReflectionOn;
            float _CarSky;               // 1 = outside, 0 = in the garage

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }

            half3 Mirror(float3 R)
            {
                if (_SeaReflectionOn > 0.5 && _CarSky > 0.5)
                {
                    half3 sky = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(_SeaReflection, sampler_SeaReflection, R, 0.5), _SeaReflection_HDR);
                    half3 ground = max(half3(0, 0, 0), SampleSH(float3(0, 1, 0))) * 0.25h;
                    return lerp(ground, sky, smoothstep(-0.08, 0.12, R.y));
                }
                return DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(_GlossyEnvironmentCubeMap, sampler_GlossyEnvironmentCubeMap, R, 0.5), _GlossyEnvironmentCubeMap_HDR);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 n = normalize(IN.normalWS);
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                half edge = 1.0h - saturate(dot(n, V));
                half fresnel = (0.05h + 0.75h * edge * edge * edge * edge) * _Reflection;

                Light sunLight = GetMainLight(TransformWorldToShadowCoord(IN.positionWS));
                float3 H = normalize(sunLight.direction + V);
                half3 glint = sunLight.color * (pow(saturate(dot(n, H)), 700.0) * sunLight.shadowAttenuation * _Reflection);

                half3 col = min(Mirror(reflect(-V, n)), 8.0h) * fresnel + glint;
                half through = saturate(_LetThrough * _GlassTint.r) * (1.0h - fresnel);
                col = any(isnan(col)) ? half3(0, 0, 0) : min(col, 60.0h);
                return half4(col, 1.0h - through);
            }
            ENDHLSL
        }
    }
}
