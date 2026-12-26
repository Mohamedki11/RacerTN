// RacerTN/TreeFar - a far-away tree: ONE flat picture (2 triangles) instead of thousands.
// Each tree was photographed from 16 sides. The picture always faces you and shows the side you are looking at.
// A second picture remembers which way every leaf faces, so the sun, sunset and night light it like the real model.
// Set up by RacerTN -> Trees -> Set Up Our Trees.
Shader "RacerTN/TreeFar"
{
    Properties
    {
        [NoScaleOffset] _BaseMap ("16 Pictures Of The Tree", 2D) = "white" {}
        [NoScaleOffset] _LightMap ("Which Way The Leaves Face", 2D) = "bump" {}
        _Brightness ("Brightness", Range(0.5, 1.6)) = 0.85
        _Glow ("Softer Dark Side (same as the close tree)", Range(0, 1)) = 1
        _Translucency ("Sun Through Leaves", Range(0, 1)) = 0.25
        _LeafFill ("Soft Light In Leaves", Range(0, 1)) = 0.2
        _Variation ("Every Tree A Bit Different", Range(0, 1)) = 0.5
        _Cutoff ("Cut Out Level", Range(0, 1)) = 0.5
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        half _Brightness;
        half _Glow;
        half _Translucency;
        half _LeafFill;
        half _Variation;
        half _Cutoff;
    CBUFFER_END

    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
    TEXTURE2D(_LightMap); SAMPLER(sampler_LightMap);

    float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

    // positionOS: x = metres left / right of the trunk, y = height. uv: 0..1 inside one picture.
    void Billboard(float3 positionOS, float2 uvIn, out float3 positionWS, out float2 uv, out float3 toCam)
    {
        float3 pivot = TransformObjectToWorld(float3(0, 0, 0));
        float sideways = distance(TransformObjectToWorld(float3(1, 0, 0)), pivot);     // size of this tree
        float upwards  = distance(TransformObjectToWorld(float3(0, 1, 0)), pivot);

        toCam = _WorldSpaceCameraPos - pivot;
        toCam.y = 0;
        toCam /= max(length(toCam), 0.001);
        float3 right = float3(-toCam.z, 0, toCam.x);
        positionWS = pivot + right * (positionOS.x * sideways) + float3(0, 1, 0) * (positionOS.y * upwards);

        // which of the 16 sides are we looking at? (the tree itself can be turned)
        float3 axisX = (TransformObjectToWorld(float3(1, 0, 0)) - pivot) / max(sideways, 0.0001);
        float3 axisZ = TransformObjectToWorld(float3(0, 0, 1)) - pivot;
        axisZ /= max(length(axisZ), 0.0001);
        float turn = atan2(dot(toCam, axisX), dot(toCam, axisZ)) / 6.2831853;
        float side = fmod(floor(frac(turn + 1.0) * 16.0 + 0.5), 16.0);
        float row = floor(side / 4.0);
        float column = side - row * 4.0;
        uv = float2((column + uvIn.x) * 0.25, 1.0 - (row + 1.0 - uvIn.y) * 0.25);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" "DisableBatching"="True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 toCam : TEXCOORD2;
                half3 tint : TEXCOORD3;
                half fogFactor : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                Billboard(IN.positionOS.xyz, IN.uv, OUT.positionWS, OUT.uv, OUT.toCam);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                // the same small colour difference per tree as the close model, so nothing changes when they swap
                float3 pivot = TransformObjectToWorld(float3(0, 0, 0));
                half r1 = Hash(pivot.xz) - 0.5h, r2 = Hash(pivot.zx + 7.3) - 0.5h;
                OUT.tint = half3(1 + 0.30h * r2 * _Variation, 1, 1 - 0.20h * r2 * _Variation) * (1 + 0.45h * r1 * _Variation) * _Brightness;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, -0.7);
                clip(tex.a - _Cutoff);
                half3 albedo = tex.rgb * IN.tint * 0.96h;

                half4 side = SAMPLE_TEXTURE2D(_LightMap, sampler_LightMap, IN.uv);
                half3 n = side.rgb * 2.0h - 1.0h;
                half leaf = side.a;                       // 1 = leaf, 0 = wood (no sun shines through wood)
                float3 right = float3(-IN.toCam.z, 0, IN.toCam.x);
                float3 N = normalize(right * n.x + float3(0, 1, 0) * n.y + IN.toCam * n.z);
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);

                Light sun = GetMainLight();
                half nl = dot(N, sun.direction);
                half3 light = SampleSH(N) * (1.0h + lerp(0.9h, 0.6h, leaf) * _Glow) * 0.85h + sun.color * saturate(nl);

                // same soft light and sun-through-leaves as the close tree
                half wrap = saturate(nl * 0.5h + 0.5h);
                half fill = (wrap * wrap - saturate(nl) * 0.5h) * (_LeafFill + 0.15h * _Glow);
                half toSun = saturate(dot(-V, sun.direction));
                half back = lerp(toSun * toSun * toSun, 0.18h + 0.82h * toSun * toSun, _Glow) * saturate(0.6h - nl * 0.6h);
                half3 through = half3(1.10h, 1.10h, 0.55h) * (back * _Translucency * 1.3h * (1.0h + 1.4h * _Glow));

                half3 col = albedo * (light + max(0.0h, fill + through) * sun.color * (0.85h * leaf));
                return half4(MixFog(col, IN.fogFactor), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 ws, toCam;
                Billboard(IN.positionOS.xyz, IN.uv, ws, OUT.uv, toCam);
                OUT.positionCS = TransformWorldToHClip(ws);
                return OUT;
            }
            half frag(Varyings IN) : SV_Target { clip(SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, -0.7).a - _Cutoff); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 toCam : TEXCOORD1; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 ws;
                Billboard(IN.positionOS.xyz, IN.uv, ws, OUT.uv, OUT.toCam);
                OUT.positionCS = TransformWorldToHClip(ws);
                return OUT;
            }
            half4 frag(Varyings IN) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, IN.uv, -0.7).a - _Cutoff);
                float3 n = normalize(IN.toCam);
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 oct = PackNormalOctQuadEncode(n);
                    return half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0.0);
                #else
                    return half4(n, 0.0);
                #endif
            }
            ENDHLSL
        }
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
