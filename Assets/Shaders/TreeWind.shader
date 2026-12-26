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
        _OwnShadow ("Skip Own Shadow (meters)", Range(0, 8)) = 4
        _LeafFill ("Soft Light In Leaves", Range(0, 1)) = 0.2
        _EdgeFade ("Hide Leaf Cards Seen From The Side", Range(0, 0.6)) = 0.3
        _Variation ("Every Tree A Bit Different", Range(0, 1)) = 0.5
        _Crisp ("Fine Twigs Far Away", Range(0, 1)) = 0
        _Vivid ("Vivid Leaves", Range(0, 1)) = 0
        _Thin ("Fewer Leaf Pictures On Far Trees", Range(0, 0.8)) = 0
        _Glow ("Softer Dark Side + Sunset Glow", Range(0, 1)) = 0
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
        float4 _BaseMap_TexelSize;     // Unity fills this in: z = width of the picture in pixels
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
        half _OwnShadow;
        half _LeafFill;
        half _EdgeFade;
        half _Variation;
        half _Crisp;
        half _Vivid;
        half _Glow;
        half _Thin;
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

    // Far trees don't need every leaf picture: some fold up to nothing, one by one, between 25 and 80 meters.
    // 'card' = a random number that all corners of one leaf picture share (0 = bark, always drawn).
    float3 ThinOut(float3 positionWS, half card)
    {
        float3 pivot = TransformObjectToWorld(float3(0, 0, 0));
        float away = saturate((distance(pivot, _WorldSpaceCameraPos) - 25.0) / 55.0);
        return (_Thin > 0.001 && card > 1.0 - _Thin * away) ? pivot : positionWS;
    }

    // Leaves are pictures on flat cards. A card seen exactly from the side looks like a long smear, so it shrinks away.
    // (1 = seen from the front. Bark and everything without "Sun Through Leaves" is never touched.)
    half CardFacing(float3 positionWS)
    {
        if (_EdgeFade < 0.001 || _Translucency < 0.001) return 1.0h;
        float3 flatNormal = cross(ddy(positionWS), ddx(positionWS));
        flatNormal /= max(length(flatNormal), 1e-12);
        float3 v = normalize(_WorldSpaceCameraPos - positionWS);
        return saturate(abs(dot(flatNormal, v)) / _EdgeFade);
    }

    // Far away, Unity shrinks a leaf picture until its twigs melt into one smooth blob with chunky edges.
    // Two things bring them back (only for trees with "Fine Twigs Far Away" above 0):
    //   1. use a sharper version of the picture,
    //   2. add a small repeating twig pattern (from the same picture) that appears only when the tree is far.
    // Returns the picture; 'twig' = the pattern (0 when the tree is close).
    half4 LeafSample(float2 uv, out half twig)
    {
        twig = 0.0h;
        half4 c = SAMPLE_TEXTURE2D_BIAS(_BaseMap, sampler_BaseMap, uv, -_Crisp);
        #if defined(_ALPHATEST_ON)
            float2 px = uv * _BaseMap_TexelSize.z, dx = ddx(px), dy = ddy(px);
            if (_Crisp > 0.001)
            {
                float level = 0.5 * log2(max(max(dot(dx, dx), dot(dy, dy)), 1e-6));
                half farAmount = saturate((level - 1.6) * 0.5) * _Crisp;
                float2 smallUV = frac(uv * 7.0) * 0.5;
                if (farAmount > 0.001h) twig = (SAMPLE_TEXTURE2D_LOD(_BaseMap, sampler_BaseMap, smallUV, max(level - 2.2, 0.0)).a - 0.45h) * farAmount;
                c.a += twig * 0.75h;
            }
        #endif
        return c;
    }

    half ClipAlpha(float2 uv, half facing)
    {
        half twig;
        half a = LeafSample(uv, twig).a * _BaseColor.a * facing;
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
                half2 ao : TEXCOORD4;      // x = shade inside the crown, y = 0 at the start of a branch, 1 at its tip
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                float3 p = ThinOut(ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n), IN.color.b);
                OUT.positionWS = p;
                OUT.normalWS = n;
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                OUT.ao = half2(lerp(1.0h, IN.color.r, _VertexAO), IN.color.g);
                return OUT;
            }

            half4 frag(Varyings IN, bool front : SV_IsFrontFace) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half twig;
                half4 tex = LeafSample(IN.uv, twig);
                #if defined(_ALPHATEST_ON)
                    clip(tex.a * _BaseColor.a * CardFacing(IN.positionWS) - _Cutoff);
                #endif
                half3 albedo = tex.rgb * _BaseColor.rgb;
                half grey = dot(albedo, half3(0.299h, 0.587h, 0.114h));
                albedo = saturate(lerp(grey.xxx, albedo, _ColorBoost + 0.22h * _Vivid));      // richer colour
                half ao = IN.ao.x;
                bool leaf = _Translucency > 0.001;

                // young leaves at the tips are lighter and fresher than the old ones inside
                if (leaf) albedo *= lerp(half3(1, 1, 1), half3(0.62h, 0.72h, 0.72h) + IN.ao.y * half3(0.32h, 0.38h, 0.26h), _Vivid) * (1.0h + 0.55h * twig);

                // no two trees have exactly the same green
                float3 pivot = TransformObjectToWorld(float3(0, 0, 0));
                half r1 = Hash(pivot.xz) - 0.5h, r2 = Hash(pivot.zx + 7.3) - 0.5h;
                if (leaf) albedo *= half3(1 + 0.30h * r2 * _Variation, 1, 1 - 0.20h * r2 * _Variation) * (1 + 0.45h * r1 * _Variation);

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
                // The simple shadow shape of a tree sits around its own leaves. Leaves look for their shadow a few meters
                // closer to the sun, so they skip their own tree but still get the shadow of houses, hills and other trees.
                float3 shadowPos = IN.positionWS + (leaf ? _MainLightPosition.xyz * _OwnShadow : float3(0, 0, 0));
                inputData.shadowCoord = TransformWorldToShadowCoord(shadowPos);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(N) * (1.0h + (leaf ? 0.6h : 0.9h) * _Glow);      // the dark side of leaves and bark gets a bit more sky light
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = 0;
                surf.smoothness = _Smoothness;
                surf.occlusion = ao;
                if (leaf) surf.albedo *= lerp(half3(0.90h, 1.0h, 1.0h) * (0.64h + 0.18h * ao), half3(0.93h, 1.0h, 0.98h) * (0.72h + 0.18h * ao), _Glow);      // needles and leaves shade each other a little everywhere
                surf.albedo *= lerp(1.0h, ao, 0.6h);     // inside of the crown darker (also in direct sun)
                surf.alpha = 1;
                surf.normalTS = half3(0, 0, 1);

                if (leaf)
                {
                    Light sun = GetMainLight(inputData.shadowCoord);
                    half lit = 0.25h + 0.75h * sun.shadowAttenuation;
                    half nl = dot(N, sun.direction);

                    // Light bounces around inside a crown: the side away from the sun is soft, never a flat dark wall
                    half wrap = saturate(nl * 0.5h + 0.5h);
                    half3 fill = albedo * (wrap * wrap - saturate(nl) * 0.5h) * (_LeafFill + 0.15h * _Glow);

                    // Sun shining through the leaves when you look towards it. Light through a leaf is warmer and greener.
                    half toSun = saturate(dot(-V, sun.direction));
                    half back = lerp(toSun * toSun * toSun, 0.18h + 0.82h * toSun * toSun, _Glow) * saturate(0.6h - nl * 0.6h);
                    half3 through = albedo * half3(1.10h, 1.10h, 0.55h) * back * _Translucency * 1.3h * (1.0h + 1.4h * _Glow);

                    surf.emission = max(0.0h, fill + through) * sun.color * lit * ao;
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

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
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
            half4 frag(Varyings IN) : SV_Target { ClipAlpha(IN.uv, 1.0h); return 0; }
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
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionWS = ThinOut(ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n), IN.color.b);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }
            half frag(Varyings IN) : SV_Target { ClipAlpha(IN.uv, CardFacing(IN.positionWS)); return 0; }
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
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; float3 positionWS : TEXCOORD2; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                OUT.positionWS = ThinOut(ApplyWind(TransformObjectToWorld(IN.positionOS.xyz), n), IN.color.b);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = n;
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                return OUT;
            }
            half4 frag(Varyings IN, bool front : SV_IsFrontFace) : SV_Target
            {
                ClipAlpha(IN.uv, CardFacing(IN.positionWS));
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
