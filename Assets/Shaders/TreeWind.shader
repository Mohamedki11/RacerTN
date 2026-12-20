// RacerTN/TreeWind - trees and plants that sway in the wind.
// All the movement is done by the graphics card while drawing (no CPU work, no physics).
// The base of each tree stays still, higher parts bend more, leaves flutter a little.
// Every tree gets its own rhythm from its position, and gusts travel across the map.
// The wind itself (strength, speed, gusts, direction) comes from the "Tree Wind" object in the scene,
// so one object controls every tree. The sliders here say how this kind of plant reacts.
Shader "RacerTN/TreeWind"
{
    Properties
    {
        [Header(Look)]
        _BaseMap ("Texture (optional)", 2D) = "white" {}
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _Smoothness ("Shine", Range(0, 1)) = 0.1
        _Translucency ("Sun Through Leaves", Range(0, 1)) = 0
        _ColorBoost ("Colour Boost", Range(0.5, 2)) = 1.15
        _VertexAO ("Built-in Shading (our trees)", Range(0, 1)) = 0
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Cut Out Transparent Parts (leaf pictures)", Float) = 0
        _Cutoff ("Cut Out Level", Range(0, 1)) = 0.5
        [Enum(Both Sides,0,Front Only,2)] _Cull ("Draw Sides", Float) = 2

        [Header(How this plant moves)]
        _Sway ("Sway (meters at the top)", Range(0, 1.5)) = 0.25
        _SwayHeight ("Tree Height For Sway (m)", Range(0.5, 30)) = 8
        _BendStart ("Still Below (m)", Range(0, 5)) = 0.5
        _Flutter ("Leaf Flutter", Range(0, 2)) = 0
        _FlutterSpeed ("Leaf Flutter Speed", Range(1, 20)) = 7
        [HideInInspector] _FarColor ("Far Colour", Color) = (0.25, 0.45, 0.2, 1)
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half _Smoothness;
        half _Translucency;
        half _VertexAO;
        half _ColorBoost;
        half _Cutoff;
        half _Sway;
        half _SwayHeight;
        half _BendStart;
        half _Flutter;
        half _FlutterSpeed;
    CBUFFER_END

    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

    // Set by TreeWind.cs. x strength, y speed, z gusts, w = 1 when a Tree Wind object is in the scene.
    float4 _TreeWindParams;
    float4 _TreeWindDir;    // xz = wind direction

    float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

    // Moves one point of the tree. positionWS / normalWS in world space.
    float3 ApplyWind(float3 positionWS, float3 normalWS)
    {
        bool set = _TreeWindParams.w > 0.5;
        float strength = set ? _TreeWindParams.x : 1.0;
        float speed    = set ? _TreeWindParams.y : 1.0;
        float gustAmt  = set ? _TreeWindParams.z : 0.5;
        float2 dir     = set ? _TreeWindDir.xz : float2(0.96, 0.28);
        dir = normalize(dir + float2(1e-5, 0));

        float3 pivot = TransformObjectToWorld(float3(0, 0, 0));    // the base of this tree
        float h = max(0.0, positionWS.y - pivot.y - _BendStart);
        float b = h / max((float)_SwayHeight, 0.1);
        float bend = min(b * b, 4.0);                              // trunk stiff, top bends most

        float t = _Time.y * speed;
        float phase = Hash(pivot.xz) * 6.2831;                     // each tree has its own rhythm

        // gusts: slow waves of stronger wind travelling across the map
        float travel = dot(pivot.xz, dir) * 0.04;
        float gust = sin(t * 0.55 - travel) * 0.5 + 0.5;
        gust = gust * gust * gustAmt;

        float sway = sin(t * 1.3 + phase) * 0.6 + sin(t * 2.27 + phase * 1.7) * 0.25;
        float amount = strength * _Sway * bend;

        float2 off = dir * (0.35 + gust + sway * (0.5 + gust)) * amount;          // lean + rock with the wind
        off += float2(-dir.y, dir.x) * sin(t * 1.07 + phase * 2.3) * 0.15 * amount; // a bit of side motion

        float3 o = float3(off.x, 0, off.y);
        o.y = -dot(off, off) / max(2.0 * (h + 0.5), 0.5);         // bending pulls the top down a little, so it doesn't stretch

        // leaves flutter: small fast shake along the surface direction
        float fl = sin(_Time.y * _FlutterSpeed * (0.7 + 0.3 * speed) + dot(positionWS, float3(1.7, 2.3, 1.3)) * 2.0);
        o += normalWS * fl * _Flutter * 0.04 * strength * saturate(b) * (0.6 + gust);

        return positionWS + o;
    }

    half ClipAlpha(float2 uv)
    {
        half a = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).a * _BaseColor.a;
        #if defined(_ALPHATEST_ON)
            clip(a - _Cutoff);
        #endif
        return a;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog

            // Leaves and bark have no shiny reflections. Unity's default sky reflection puts a grey film on
            // every leaf card seen at an angle (the "washed out" look), so both are switched off here.
            #define _ENVIRONMENTREFLECTIONS_OFF 1
            #define _SPECULARHIGHLIGHTS_OFF 1
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 positionWS : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                half fogFactor : TEXCOORD3;
                half ao : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                float3 p = ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n);
                OUT.positionWS = p;
                OUT.normalWS = n;
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                OUT.ao = lerp(1.0h, IN.color.r, _VertexAO);
                return OUT;
            }

            half4 frag(Varyings IN, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv);
                #if defined(_ALPHATEST_ON)
                    clip(tex.a * _BaseColor.a - _Cutoff);
                #endif
                half3 albedo = tex.rgb * _BaseColor.rgb;
                half grey = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                albedo = saturate(lerp(grey.xxx, albedo, _ColorBoost));      // richer colour
                half ao = IN.ao;

                float3 N = normalize(IN.normalWS);
                // Leaves drawn on both sides: flip the normal on the back face. Our own trees keep their
                // rounded "crown" normals on both sides instead (that's what makes the crown look round).
                N = (front || _VertexAO > 0.5) ? N : -N;
                float3 V = GetWorldSpaceNormalizeViewDir(IN.positionWS);

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = V;
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(N);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = 0;
                surf.smoothness = _Smoothness;
                surf.occlusion = ao;
                surf.albedo *= lerp(1.0h, ao, 0.6h);     // inside of the crown darker (also in direct sun)
                surf.alpha = 1;
                surf.normalTS = half3(0, 0, 1);

                // sun shining through the leaves when you look towards it (cheap glow, no extra pass)
                if (_Translucency > 0.001)
                {
                    Light sun = GetMainLight(inputData.shadowCoord);
                    half back = pow(saturate(dot(-V, sun.direction)), 4.0h);
                    // light through a leaf is the leaf's colour, deeper (albedo squared), not white
                    surf.emission = albedo * albedo * 1.6h * ao * sun.color * back * _Translucency * (0.3h + 0.7h * sun.shadowAttenuation);
                }

                half4 col = UniversalFragmentPBR(inputData, surf);
                col.rgb = MixFog(col.rgb, IN.fogFactor);
                return half4(col.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
                float3 positionWS = ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), normalWS);
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDir = normalize(_LightPosition - positionWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir));
                #if UNITY_REVERSED_Z
                    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #else
                    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
                #endif
                OUT.positionCS = positionCS;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }
            half4 frag(Varyings IN) : SV_Target { ClipAlpha(IN.uv); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n));
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }
            half frag(Varyings IN) : SV_Target { ClipAlpha(IN.uv); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma shader_feature_local _ALPHATEST_ON
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionCS = TransformWorldToHClip(ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n));
                OUT.normalWS = n;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }
            half4 frag(Varyings IN, bool front : SV_IsFrontFace) : SV_Target
            {
                ClipAlpha(IN.uv);
                float3 n = normalize(IN.normalWS);
                n = front ? n : -n;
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
