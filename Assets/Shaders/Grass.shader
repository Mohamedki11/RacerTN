// RacerTN/Grass - wheat and wild grass. Same look and same wind as RacerTN/TreeWind, but much lighter to draw.
//
// A field has thousands of see-through pictures behind each other, so every pixel of the screen is painted many times.
// TreeWind calculates sun, shadow, sky and lamps again for each of those pixels, even in the empty part of a picture.
// A tuft of grass is small, so here that work is done once per corner of the picture (12 per tuft) and the graphics card
// blends it over the picture. What is left per pixel: read the picture, cut it out, multiply by the light, add the fog.
//
// Far tufts also lose the one picture (of three) that you see almost exactly from the side.
// The property names are the same as in TreeWind, so the materials keep all their values.
Shader "RacerTN/Grass"
{
    Properties
    {
        [Header(Look)]
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _Translucency ("Sun Through Leaves", Range(0, 1)) = 0.35
        _OwnShadow ("Skip Own Shadow (meters)", Range(0, 8)) = 4
        _LeafFill ("Soft Light In Leaves", Range(0, 1)) = 0.2
        _EdgeFade ("Hide Cards Seen From The Side", Range(0, 0.6)) = 0.3
        _Variation ("Every Tuft A Bit Different", Range(0, 1)) = 0.5
        _ColorBoost ("Colour Boost", Range(0.5, 2)) = 1.15
        _Cutoff ("Cut Out Level", Range(0, 1)) = 0.5
        _FarSaving ("Lighter Far Tufts", Range(0, 1)) = 1

        [Header(How this plant moves)]
        _Sway ("Sway (meters at the top)", Range(0, 1.5)) = 0.18
        _SwayHeight ("Plant Height For Sway (m)", Range(0.5, 30)) = 1
        _BendStart ("Still Below (m)", Range(0, 5)) = 0
        _Flutter ("Leaf Flutter", Range(0, 2)) = 0.3
        _FlutterSpeed ("Leaf Flutter Speed", Range(1, 20)) = 5
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half _Translucency;
        half _OwnShadow;
        half _LeafFill;
        half _EdgeFade;
        half _Variation;
        half _ColorBoost;
        half _Cutoff;
        half _FarSaving;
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

    // Moves one corner of a tuft. 'facing' = 1 when its picture is seen from the front, 0 exactly from the side.
    float3 PlaceTuft(float3 positionOS, float3 normalWS, out half facing)
    {
        float3 pivot = TransformObjectToWorld(float3(0, 0, 0));
        float3 toEye = _WorldSpaceCameraPos - pivot;
        float away = length(toEye);

        // The grass normals point up and lean a little out of the picture: the flat part tells where the picture looks
        float2 card = normalize(normalWS.xz + float2(1e-5, 0));
        half front = abs(dot(card, toEye.xz)) / max(away, 0.01);
        facing = _EdgeFade < 0.001 ? 1.0h : saturate(front / _EdgeFade);

        // far away only the pictures that look at you stay (the others fold up to nothing, no pixels)
        half hide = 0.5h * _FarSaving * saturate((away - 25.0) / 15.0);
        return front < hide ? pivot : ApplyWind(TransformObjectToWorld(positionOS), normalWS);
    }

    half4 CutOut(float2 uv, half facing)
    {
        half4 c = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
        clip(c.a * _BaseColor.a * facing - _Cutoff);
        return c;
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" "RenderPipeline"="UniversalPipeline" }
        Cull Off

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog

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
                float3 uvFacing : TEXCOORD0;       // xy = picture, z = facing
                half4 lightFog : TEXCOORD1;        // rgb = all the light on this corner, a = fog
            };

            // Everything that shines on one corner. The picture is multiplied by this.
            half3 LightOn(float3 p, float3 still, float3 N, float3 pivot, half ao, float4 positionCS)
            {
                half3 V = GetWorldSpaceNormalizeViewDir(p);

                // no two tufts have exactly the same colour
                half r1 = Hash(pivot.xz) - 0.5h, r2 = Hash(pivot.zx + 7.3) - 0.5h;
                half3 tint = half3(1.0h + 0.30h * r2 * _Variation, 1.0h, 1.0h - 0.20h * r2 * _Variation) * (1.0h + 0.45h * r1 * _Variation);

                // stems shade each other: darker near the ground
                half3 shade = half3(0.90h, 1.0h, 1.0h) * (0.64h + 0.18h * ao) * lerp(1.0h, ao, 0.6h) * 0.96h;

                // sun and shadow. The shadow is looked up where the tuft stands without wind (so shadow edges don't
                // flicker), and never lower than half its height (so the ground doesn't darken the roots).
                float3 shadowPos = float3(still.x, max(still.y, pivot.y + 0.4), still.z) + _MainLightPosition.xyz * _OwnShadow;
                Light sun = GetMainLight(TransformWorldToShadowCoord(shadowPos), p, half4(1, 1, 1, 1));
                half nl = dot(N, sun.direction);
                half3 light = shade * (SampleSH(N) * ao + sun.color * (saturate(nl) * sun.shadowAttenuation * sun.distanceAttenuation));

                // soft light inside the leaves, and the sun shining through them when you look towards it
                half wrap = saturate(nl * 0.5h + 0.5h);
                half toSun = saturate(dot(-V, sun.direction));
                half through = toSun * toSun * toSun * saturate(0.6h - nl * 0.6h) * _Translucency * 1.3h;
                half3 inside = max(0.0h, (wrap * wrap - saturate(nl) * 0.5h) * _LeafFill + half3(1.10h, 1.10h, 0.55h) * through);
                light += inside * sun.color * ((0.25h + 0.75h * sun.shadowAttenuation) * ao);

                // street lamps and headlights
                #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
                    InputData inputData = (InputData)0;
                    inputData.positionWS = p;
                    float2 screen = positionCS.xy / max(abs(positionCS.w), 0.0001) * 0.5;
                    inputData.normalizedScreenSpaceUV = saturate(float2(0.5 + screen.x, 0.5 + screen.y * _ProjectionParams.x));
                    uint lamps = GetAdditionalLightsCount();
                    LIGHT_LOOP_BEGIN(lamps)
                        Light lamp = GetAdditionalLight(lightIndex, p);
                        light += shade * lamp.color * (saturate(dot(N, lamp.direction)) * lamp.distanceAttenuation);
                    LIGHT_LOOP_END
                #endif

                return light * tint * _BaseColor.rgb;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                float3 n = TransformObjectToWorldNormal(IN.normalOS);
                half facing;
                float3 p = PlaceTuft(IN.positionOS.xyz, n, facing);
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uvFacing = float3(TRANSFORM_TEX(IN.uv, _BaseMap), facing);
                OUT.lightFog.rgb = LightOn(p, TransformObjectToWorld(IN.positionOS.xyz), n, TransformObjectToWorld(float3(0, 0, 0)), IN.color.r, OUT.positionCS);
                OUT.lightFog.a = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half3 c = CutOut(IN.uvFacing.xy, IN.uvFacing.z).rgb;
                half grey = dot(c, half3(0.299h, 0.587h, 0.114h));
                c = saturate(lerp(grey.xxx, c, _ColorBoost)) * IN.lightFog.rgb;
                return half4(MixFog(c, IN.lightFog.a), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 uvFacing : TEXCOORD0; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                half facing;
                float3 p = PlaceTuft(IN.positionOS.xyz, TransformObjectToWorldNormal(IN.normalOS), facing);
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uvFacing = float3(TRANSFORM_TEX(IN.uv, _BaseMap), facing);
                return OUT;
            }
            half frag(Varyings IN) : SV_Target { CutOut(IN.uvFacing.xy, IN.uvFacing.z); return IN.positionCS.z; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 uvFacing : TEXCOORD0; half3 normalWS : TEXCOORD1; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                half facing;
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                float3 p = PlaceTuft(IN.positionOS.xyz, OUT.normalWS, facing);
                OUT.positionCS = TransformWorldToHClip(p);
                OUT.uvFacing = float3(TRANSFORM_TEX(IN.uv, _BaseMap), facing);
                return OUT;
            }
            half4 frag(Varyings IN) : SV_Target
            {
                CutOut(IN.uvFacing.xy, IN.uvFacing.z);
                float3 n = normalize(IN.normalWS);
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
