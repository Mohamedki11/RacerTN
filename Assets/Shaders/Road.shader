// Road surface for the Road Mesh Builder (version 2).
// Asphalt: your own texture if you give one (for example from ambientCG, CC0), otherwise made with maths,
// with soft patches and stains so it never looks like a flat colour.
// Markings: painted from numbers stored in the mesh (distance from the edge, distance from the centre line,
// dash position), so they are sharp at any distance, follow every curve and stop before junctions.
// Lit by the sun, the moon and the street lamps; receives shadows; fog.
Shader "RacerTN/Road"
{
    Properties
    {
        [Header(Asphalt)]
        _Tint ("Asphalt Color", Color) = (0.30, 0.30, 0.31, 1)
        _BaseMap ("Asphalt Texture (optional)", 2D) = "white" {}
        [Normal] _NormalMap ("Asphalt Normal Map (optional)", 2D) = "bump" {}
        _NormalStrength ("Normal Strength", Range(0, 2)) = 1
        _TexSize ("Texture Size (m)", Range(0.5, 20)) = 4
        _Variation ("Patches And Stains", Range(0, 1)) = 0.5
        _Grain ("Fine Grain", Range(0, 1)) = 0.5
        _Smoothness ("Smoothness", Range(0, 1)) = 0.15

        [Header(Real asphalt)]
        [ToggleUI] _RealAsphalt ("Real Asphalt (off = the old road)", Float) = 1
        _Scan ("Road_Asphalt", 2D) = "black" {}
        [Normal] _ScanNormal ("Road_Asphalt_normal", 2D) = "bump" {}

        [Header(Markings)]
        _LineColor ("Line Color", Color) = (0.86, 0.86, 0.82, 1)
        _EdgeInset ("Edge Line Distance From Edge (m)", Range(0, 1.5)) = 0.35
        _EdgeWidth ("Edge Line Width (m)", Range(0.05, 0.4)) = 0.15
        _CenterWidth ("Centre Line Width (m)", Range(0.05, 0.4)) = 0.13
        _DashFraction ("Dash Length (part of the pattern)", Range(0.1, 1)) = 0.4
        _ZebraSpacing ("Zebra Stripe Spacing (m)", Range(0.6, 2)) = 1.1
        _ZebraFill ("Zebra Stripe Thickness", Range(0.2, 0.8)) = 0.5
        _Wear ("Worn Paint", Range(0, 1)) = 0.35
        _LineFade ("Lines Fade After (m)", Range(50, 1500)) = 400
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _Tint;
        half _NormalStrength;
        half _TexSize;
        half _Variation;
        half _Grain;
        half _Smoothness;
        half4 _LineColor;
        half _EdgeInset;
        half _EdgeWidth;
        half _CenterWidth;
        half _DashFraction;
        half _ZebraSpacing;
        half _ZebraFill;
        half _Wear;
        half _LineFade;
        half _RealAsphalt;
    CBUFFER_END
    ENDHLSL

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On
            Offset -1, -1          // wins against the terrain right under it, also far away

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);   SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            // Real scanned asphalt: colour, and fine cracks in the alpha channel (ambientCG, CC0)
            TEXTURE2D(_Scan);
            TEXTURE2D(_ScanNormal);
            // This name tells Unity: sharp also when you look along the road (anisotropic). Without it the stones blur away.
            SAMPLER(sampler_TrilinearRepeatAniso8);

            // The fresh picture of the sky that SeaReflection.cs makes for the sea: the wet road mirrors the same one
            TEXTURECUBE(_SeaReflection); SAMPLER(sampler_SeaReflection);
            float4 _SeaReflection_HDR;
            float _SeaReflectionOn;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 marks      : TEXCOORD1;   // edge distance, centre distance, centre line on, edge lines on
                float3 dash       : TEXCOORD2;   // dash position as cos / sin, distance to a zebra crossing
                float2 median     : TEXCOORD3;   // distance from the middle line of a joined dual carriageway, line allowed
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 marks      : TEXCOORD2;
                float3 dash       : TEXCOORD3;
                float2 median     : TEXCOORD5;
                half   fogFactor  : TEXCOORD4;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.marks = IN.marks;
                OUT.dash = IN.dash;
                OUT.median = IN.median;
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                return OUT;
            }

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                            lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
            }

            // A line of the given width around 'center', sharp at any distance
            float Stripe(float x, float center, float width)
            {
                float aa = max(fwidth(x), 1e-4);
                return saturate((width * 0.5 - abs(x - center)) / aa + 0.5);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 pos = IN.positionWS;
                // work near the map centre so the numbers stay precise
                float2 p = pos.xz - float2(5000.0, 5000.0);
                float dist = distance(pos, GetCameraPositionWS());

                float3 N = normalize(IN.normalWS);
                half3 albedo;
                half stains;

                if (_RealAsphalt < 0.5)
                {
                    // ---------------- the old road, exactly as it was
                    float2 uv = p / _TexSize;
                    half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                    albedo = _Tint.rgb * tex;

                    float patches = Noise(p * 0.09) * 0.6 + Noise(p * 0.23 + 17.0) * 0.4;      // repaired patches, old and new asphalt
                    stains = smoothstep(0.62, 0.85, Noise(p * 0.5 + 41.0));                     // oil and dirt
                    float grainFade = saturate(1.0 - dist / 60.0);
                    float grain = (Noise(p * 9.0) - 0.5) * grainFade;
                    albedo *= 1.0 + _Variation * ((patches - 0.5) * 0.45 - stains * 0.25) + _Grain * grain * 0.25;

                    // normal: the terrain's, plus the texture's bumps (they lie flat in world X / Z)
                    half3 nm = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv));
                    N = normalize(N + float3(nm.x, 0.0, nm.y) * _NormalStrength);
                }
                else
                {
                    // ---------------- real asphalt: the colour comes from the scan, no tint
                    // The same scan in three sizes, each turned another way: small stones nearby, coarser ones further
                    // away. So you see stones at every distance, and never a pattern that repeats.
                    float2 r1 = float2(p.x * 0.80 + p.y * 0.60, p.y * 0.80 - p.x * 0.60);
                    float2 r2 = float2(p.x * 0.28 - p.y * 0.96, p.y * 0.28 + p.x * 0.96);
                    half3 fine = SAMPLE_TEXTURE2D(_Scan, sampler_TrilinearRepeatAniso8, p / 1.7).rgb;
                    half3 middle = SAMPLE_TEXTURE2D(_Scan, sampler_TrilinearRepeatAniso8, r1 / 4.3).rgb;
                    half3 large = SAMPLE_TEXTURE2D(_Scan, sampler_TrilinearRepeatAniso8, r2 / 13.0).rgb;
                    float away = smoothstep(3.0, 22.0, dist);
                    float veryFar = smoothstep(25.0, 110.0, dist);
                    half3 stones = lerp(lerp(fine, middle, 0.35 + 0.4 * away), large, 0.10 + 0.40 * veryFar) / 0.18;
                    if (stones.g < 0.001) stones = half3(1, 1, 1);      // no picture in the slot: plain grey
                    stones = max(half3(0.12, 0.12, 0.12), 1.0 + (stones - 1.0) * (1.5 + 0.7 * away));

                    // Large soft light and dark areas, like years of sun and repairs
                    float areas = Noise(p * 0.045 + 3.0) * 0.5 + Noise(p * 0.16 + 17.0) * 0.3 + Noise(p * 0.6 + 41.0) * 0.2;
                    albedo = 0.082 * stones * (1.0 + 0.55 * (areas - 0.5));

                    // A few fine cracks, only in some places
                    half zone = smoothstep(0.62, 0.74, Noise(p * 0.07 + 7.0) * 0.6 + Noise(p * 0.31 + 3.0) * 0.4);
                    albedo *= 1.0 - 0.6 * zone * SAMPLE_TEXTURE2D(_Scan, sampler_TrilinearRepeatAniso8, r1 / 5.0).a;

                    // Dust on the last half metre
                    half dust = 0.55 * smoothstep(0.75, 0.0, IN.marks.x + (Noise(p * 1.3) - 0.5) * 0.7) * smoothstep(0.5, 0.9, IN.marks.w);
                    albedo = lerp(albedo, half3(0.20, 0.165, 0.12) * (0.6 + 0.8 * Noise(p * 9.0)) * stones, dust);

                    half3 nm = UnpackNormal(SAMPLE_TEXTURE2D(_ScanNormal, sampler_TrilinearRepeatAniso8, p / 1.7));
                    N = normalize(N + float3(nm.x, 0.0, nm.y) * (1.0 - 0.7 * away));
                    stains = 0;
                }

                // ---------------- markings
                float e = IN.marks.x;          // metres inside from the road edge
                float s = IN.marks.y;          // metres from the centre line (signed)
                float centreOn = smoothstep(0.98, 1.0, IN.marks.z);     // only where the whole triangle belongs to one road
                float edgesOn = smoothstep(0.5, 0.9, IN.marks.w);

                float edgeLine = Stripe(e, _EdgeInset + _EdgeWidth * 0.5, _EdgeWidth) * edgesOn;

                float a = atan2(IN.dash.y, IN.dash.x) * (0.5 / PI) + 0.5;                  // 0..1 along one dash pattern
                float aw = min(fwidth(a), fwidth(frac(a + 0.5)));                           // no seam where 1 turns back into 0
                aw = max(aw, 1e-4);
                float dashOn = saturate((_DashFraction - a) / aw + 0.5) * saturate(a / aw + 0.5);
                float centreLine = Stripe(s, 0.0, _CenterWidth) * dashOn * centreOn;

                // Zebra crossing: bars along the road, repeated across it, kept off the edges
                float zn = IN.dash.z;                                                        // < 1 = on the crossing
                float band = saturate((1.0 - zn) / max(fwidth(zn), 1e-4) + 0.5);
                float zs = s / _ZebraSpacing;
                float tri = abs(frac(zs) - 0.5);                                             // 0 .. 0.5 across one stripe
                float bar = saturate((tri - 0.5 * (1.0 - _ZebraFill)) / max(fwidth(zs), 1e-4) + 0.5);
                float inner = saturate((e - 0.55) / max(fwidth(e), 1e-4) + 0.5);
                float zebra = band * bar * inner * edgesOn;
                centreLine *= 1.0 - band;

                // Solid line down the middle of a joined dual carriageway
                float medianLine = Stripe(IN.median.x, 0.0, _CenterWidth * 1.2) * smoothstep(0.98, 1.0, IN.median.y);

                float paint = max(max(max(edgeLine, centreLine), zebra), medianLine);
                float wear = Noise(p * 1.7 + 7.0) * 0.6 + Noise(p * 6.0) * 0.4;
                paint *= 1.0 - (_RealAsphalt < 0.5 ? _Wear : 0.55) * smoothstep(0.35, 0.9, wear);
                paint *= 1.0 - smoothstep(_LineFade * 0.6, _LineFade, dist);

                albedo = lerp(albedo, _LineColor.rgb, paint);
                half smoothness = lerp(_Smoothness * (1.0 - stains * 0.3 + stains * 1.5 * _Variation), 0.3, paint);

                // ---------------- light
                InputData inputData = (InputData)0;
                inputData.positionWS = pos;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(pos);
                inputData.shadowCoord = TransformWorldToShadowCoord(pos);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(N);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = 0;
                surf.specular = half3(0, 0, 0);
                surf.smoothness = smoothness;
                surf.occlusion = 1;
                surf.alpha = 1;
                surf.normalTS = half3(0, 0, 1);

                half4 col;
                if (_RealAsphalt < 0.5) col = UniversalFragmentPBR(inputData, surf);
                else
                {
                    // Dry asphalt is rough: it scatters the light and mirrors nothing.
                    // When it rains, Rain.cs raises the smoothness: wet goes from 0 to 1.
                    half wet = saturate((_Smoothness - 0.15) / 0.5);
                    half puddle = wet * smoothstep(0.55, 0.85, Noise(p * 0.45 + 5.0) * 0.6 + Noise(p * 1.7 + 11.0) * 0.4) * (1.0 - paint * 0.7);
                    albedo *= lerp(1.0, 0.72, wet * (1.0 - paint * 0.7)) * lerp(1.0, 0.8, puddle);      // wet asphalt is darker, the white lines stay white
                    float3 smoothN = normalize(lerp(N, normalize(IN.normalWS), wet * 0.6 + puddle * 0.4));    // water fills the holes
                    float3 V = inputData.viewDirectionWS;
                    float rough = lerp(0.30, 0.10, puddle);                          // how blurry the lamps are in the water
                    float r2 = rough * rough;

                    Light sun = GetMainLight(inputData.shadowCoord, pos, half4(1, 1, 1, 1));
                    half3 light = inputData.bakedGI + sun.color * (saturate(dot(N, sun.direction)) * sun.shadowAttenuation * sun.distanceAttenuation);
                    half3 shine = 0;
                    // street lamps and headlights
                    #if defined(_ADDITIONAL_LIGHTS) || defined(_ADDITIONAL_LIGHTS_VERTEX)
                        uint lamps = GetAdditionalLightsCount();
                        LIGHT_LOOP_BEGIN(lamps)
                            Light lamp = GetAdditionalLight(lightIndex, pos);
                            float nl = saturate(dot(N, lamp.direction));
                            light += lamp.color * (pow(nl, 0.75) * lamp.distanceAttenuation);      // rough stones catch flat light, like that of headlights
                            float3 H = normalize(lamp.direction + V);
                            float nh = saturate(dot(smoothN, H));
                            float d = nh * nh * (r2 - 1.0) + 1.0;
                            shine += lamp.color * (lamp.distanceAttenuation * nl * 0.05 * r2 / (d * d));
                        LIGHT_LOOP_END
                    #endif
                    col = half4(albedo * light, 1);

                    if (wet > 0.001)
                    {
                        // The sky in the water: strong when you look far along the road, almost nothing when you look down
                        float3 R = reflect(-V, smoothN);
                        R.y = abs(R.y);
                        half3 sky = max(half3(0, 0, 0), SampleSH(float3(0, 1, 0))) * 0.5;
                        if (_SeaReflectionOn > 0.5)
                            sky = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(_SeaReflection, sampler_SeaReflection, R, lerp(3.5, 2.0, puddle)), _SeaReflection_HDR);
                        float edge = 1.0 - saturate(dot(smoothN, V));
                        float mirror = 0.02 + 0.98 * edge * edge * edge * edge * edge;
                        mirror = min(mirror, 0.55) * lerp(0.50, 0.75, puddle) * wet;
                        col.rgb = lerp(col.rgb, sky, mirror) + min(shine, 4.0) * wet;
                    }
                }
                col.rgb = MixFog(col.rgb, IN.fogFactor);
                return half4(col.rgb, 1);
            }
            ENDHLSL
        }

        // Depth only: needed for the depth texture (the sea uses it) and depth priming
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; };
            Varyings vert(Attributes IN) { Varyings OUT; OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz); return OUT; }
            half frag(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }

        // Depth + normals: for screen-space effects such as ambient occlusion
        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormals" }
            ZWrite On
            Cull Back
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; };
            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                return OUT;
            }
            half4 frag(Varyings IN) : SV_Target
            {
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
}
