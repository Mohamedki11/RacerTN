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

                // ---------------- asphalt
                float2 uv = p / _TexSize;
                half3 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb;
                half3 albedo = _Tint.rgb * tex;

                float patches = Noise(p * 0.09) * 0.6 + Noise(p * 0.23 + 17.0) * 0.4;      // repaired patches, old and new asphalt
                float stains = smoothstep(0.62, 0.85, Noise(p * 0.5 + 41.0));               // oil and dirt
                float grainFade = saturate(1.0 - dist / 60.0);
                float grain = (Noise(p * 9.0) - 0.5) * grainFade;
                albedo *= 1.0 + _Variation * ((patches - 0.5) * 0.45 - stains * 0.25) + _Grain * grain * 0.25;

                // normal: the terrain's, plus the texture's bumps (they lie flat in world X / Z)
                float3 N = normalize(IN.normalWS);
                half3 nm = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uv));
                N = normalize(N + float3(nm.x, 0.0, nm.y) * _NormalStrength);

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
                paint *= 1.0 - _Wear * smoothstep(0.35, 0.9, wear);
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

                half4 col = UniversalFragmentPBR(inputData, surf);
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
