// RacerTN/CarPaint
// Car body / wheel shader with paintable regions. A mask picture says which part is which:
//   R = paint (gets Paint Colour)   G = windows   B = trims / tyres   A = paint brightness detail (0.5 = flat)
// Everything else keeps the colours of the Base picture.
// The CarPaint component sets these values for you; you can also change them here on the material.
Shader "RacerTN/CarPaint"
{
    Properties
    {
        _BaseMap ("Base Picture", 2D) = "white" {}
        _MaskMap ("Region Mask (R paint, G glass, B trim, A detail)", 2D) = "black" {}
        [Normal] _BumpMap ("Detail Normal Map", 2D) = "bump" {}
        _BumpScale ("Detail Strength", Range(0, 3)) = 1
        _EmissionMap ("Lights Picture", 2D) = "black" {}

        _PaintColor ("Paint Colour", Color) = (0.17, 0.35, 0.48, 1)
        _PaintMetallic ("Paint Metallic", Range(0, 1)) = 0.35
        _PaintSmoothness ("Paint Shine", Range(0, 1)) = 0.53
        _PaintDetail ("Paint Detail (light & dark spots)", Range(0, 1)) = 1

        _GlassTint ("Window Tint", Color) = (1, 1, 1, 1)
        _GlassSmoothness ("Window Shine", Range(0, 1)) = 0.85

        _TrimTint ("Trim Tint", Color) = (1, 1, 1, 1)
        _TrimSmoothness ("Trim Shine", Range(0, 1)) = 0.27

        _OtherSmoothness ("Everything Else Shine", Range(0, 1)) = 0.4

        _RoofMode ("Roof (0 glass, 1 black, 2 body colour)", Float) = 0
        _RoofArea ("Roof: front Z, back Z, lowest Y, edge softness", Vector) = (0.12, -0.95, 1.33, 0.05)
        _RoofColor ("Black Roof Colour", Color) = (0.02, 0.02, 0.022, 1)
        _RoofSmoothness ("Roof Shine (black roof)", Range(0, 1)) = 0.6

        _ArchRadius ("Wheel Arch Size (m, 0 = off)", Range(0, 0.7)) = 0.45
        _ArchAxles ("Axles: front Z, rear Z, height Y, inner X", Vector) = (1.4319, -1.4319, 0.4206, 0.5)
        _WellColor ("Wheel Well Colour", Color) = (0.005, 0.005, 0.006, 1)

        [HDR] _HeadColor ("Headlight Glow Colour", Color) = (1, 0.97, 0.9, 1)
        _HeadGlow ("Headlight Glow", Range(0, 20)) = 2.4
        [HDR] _TailColor ("Tail Light Glow Colour", Color) = (1, 0.08, 0.06, 1)
        _TailGlow ("Tail Light Glow", Range(0, 20)) = 3

        _Varnish ("Varnish (0 = off)", Range(0, 1)) = 0
        _LampGlass ("Lamp Glass (0 = flat light)", Range(0, 1)) = 0
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half _BumpScale;
        half4 _PaintColor;
        half _PaintMetallic;
        half _PaintSmoothness;
        half _PaintDetail;
        half4 _GlassTint;
        half _GlassSmoothness;
        half4 _TrimTint;
        half _TrimSmoothness;
        half _OtherSmoothness;
        half _RoofMode;
        float4 _RoofArea;
        half4 _RoofColor;
        half _RoofSmoothness;
        half _ArchRadius;
        float4 _ArchAxles;
        half4 _WellColor;
        half4 _HeadColor;
        half _HeadGlow;
        half4 _TailColor;
        half _TailGlow;
        half _Varnish;
        half _LampGlass;
    CBUFFER_END
    ENDHLSL

    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Cull Back
            ZWrite On

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile _ _FORWARD_PLUS
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_BaseMap);     SAMPLER(sampler_BaseMap);
            TEXTURE2D(_MaskMap);     SAMPLER(sampler_MaskMap);
            TEXTURE2D(_BumpMap);     SAMPLER(sampler_BumpMap);
            TEXTURE2D(_EmissionMap); SAMPLER(sampler_EmissionMap);

            // The fresh picture of the sky that SeaReflection.cs makes for the sea. The varnish uses the same one.
            TEXTURECUBE(_SeaReflection); SAMPLER(sampler_SeaReflection);
            float4 _SeaReflection_HDR;
            float _SeaReflectionOn;
            float _CarSky;               // 1 = outside, 0 = in the garage (set by CarPaint.cs)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS   : NORMAL;
                float4 tangentOS  : TANGENT;
                float2 uv         : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS   : TEXCOORD1;
                float4 tangentWS  : TEXCOORD2;
                float2 uv         : TEXCOORD3;
                half   fogFactor  : TEXCOORD4;
                float3 positionOS : TEXCOORD5;
                float3 normalOS   : TEXCOORD6;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs pos = GetVertexPositionInputs(IN.positionOS.xyz);
                VertexNormalInputs nrm = GetVertexNormalInputs(IN.normalOS, IN.tangentOS);
                OUT.positionWS = pos.positionWS;
                OUT.positionCS = pos.positionCS;
                OUT.normalWS = nrm.normalWS;
                OUT.tangentWS = float4(nrm.tangentWS, IN.tangentOS.w * GetOddNegativeScale());
                OUT.uv = TRANSFORM_TEX(IN.uv, _BaseMap);
                OUT.fogFactor = ComputeFogFactor(pos.positionCS.z);
                OUT.positionOS = IN.positionOS.xyz;
                OUT.normalOS = IN.normalOS;
                return OUT;
            }

            // 1 inside the round wheel-arch opening, 0 outside (soft, sharp edge at any distance)
            half ArchMask(float3 p)
            {
                if (_ArchRadius <= 0.001) return 0;
                float dF = length(float2(p.z - _ArchAxles.x, p.y - _ArchAxles.z));
                float dR = length(float2(p.z - _ArchAxles.y, p.y - _ArchAxles.z));
                float d = min(dF, dR);
                float aa = max(fwidth(d), 1e-4);
                half inside = saturate((_ArchRadius - d) / aa + 0.5);
                inside *= step(_ArchAxles.w, abs(p.x)) * step(0.05, p.y);
                return inside;
            }

            // 1 on the flat middle part of the roof (between windscreen and rear window)
            half RoofMask(float3 p, float3 nOS)
            {
                if (_RoofMode < 0.5) return 0;
                float soft = max(_RoofArea.w, 1e-3);
                half r = smoothstep(_RoofArea.y, _RoofArea.y + soft, p.z) * (1.0h - smoothstep(_RoofArea.x - soft, _RoofArea.x, p.z));
                r *= smoothstep(_RoofArea.z - 0.02, _RoofArea.z + 0.02, p.y);
                r *= smoothstep(0.72, 0.86, normalize(nOS).y);       // only the top, not the side windows
                return r;
            }

            // What you see in the varnish when you look in direction R: the sky above, the ground below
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
                half3 baseCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, IN.uv).rgb;
                half4 mask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, IN.uv);
                half3 lights = SAMPLE_TEXTURE2D(_EmissionMap, sampler_EmissionMap, IN.uv).rgb;

                half arch = ArchMask(IN.positionOS);
                half roof = RoofMask(IN.positionOS, IN.normalOS);
                half roofPaint = _RoofMode > 1.5 ? roof : 0.0h;
                half roofBlack = (_RoofMode > 0.5 && _RoofMode < 1.5) ? roof : 0.0h;
                half paint = max(mask.r * (1.0h - arch), roofPaint);
                half glass = mask.g * (1.0h - paint) * (1.0h - roofBlack);
                half trim = mask.b * (1.0h - paint) * (1.0h - glass);

                // colour of each region
                half detail = lerp(1.0h, lerp(mask.a * 2.0h, 1.0h, roofPaint), _PaintDetail);
                half3 albedo = baseCol;
                albedo = lerp(albedo, baseCol * _GlassTint.rgb, glass);
                albedo = lerp(albedo, baseCol * _TrimTint.rgb, trim);
                albedo = lerp(albedo, _PaintColor.rgb * detail, paint);

                albedo = lerp(albedo, _RoofColor.rgb, roofBlack);
                albedo = lerp(albedo, _WellColor.rgb, arch);
                trim = max(trim, arch);

                half metallic = _PaintMetallic * paint;
                half smoothness = _OtherSmoothness;
                smoothness = lerp(smoothness, _GlassSmoothness, glass);
                smoothness = lerp(smoothness, _TrimSmoothness, trim);
                smoothness = lerp(smoothness, _PaintSmoothness, paint);
                smoothness = lerp(smoothness, _RoofSmoothness, roofBlack);

                // lights: white parts of the lights picture = headlights, red parts = tail lights
                half head = smoothstep(0.1h, 0.9h, lights.g);
                half tail = saturate(lights.r - lights.g * 1.5h);
                half3 emission = head * _HeadColor.rgb * _HeadGlow;

                // tail lamps like red glass: a blurry copy of the lights picture is bright in the middle of a lamp and dark at its edge
                half3 blurry = SAMPLE_TEXTURE2D_LOD(_EmissionMap, sampler_EmissionMap, IN.uv, 4).rgb;
                half core = smoothstep(0.45h, 0.95h, saturate(blurry.r - blurry.g * 1.5h));
                half3 lamp = _TailColor.rgb * lerp(0.12h, 0.75h, core) + half3(0.06, 0.02, 0.012) * core * core;
                emission += tail * _TailGlow * lerp(_TailColor.rgb, lamp, _LampGlass);

                // normal with the small details (panel gaps, handles...)
                // windows stay perfectly smooth: bumps on glass make glittery dots in reflections
                half bumpScale = _BumpScale * (1.0h - saturate(glass * 1.5h));
                half3 nTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, IN.uv), bumpScale);
                float3 n = normalize(IN.normalWS);
                // Parts that use a single colour spot of the picture (wheel, mirrors, wheel wells) have no
                // usable tangent. A broken tangent gives NaN light = a huge white flash with bloom. Guard it.
                float3 t = IN.tangentWS.xyz - n * dot(IN.tangentWS.xyz, n);
                float tl = dot(t, t);
                if (!(tl > 1e-8))
                    t = normalize(cross(n, abs(n.y) < 0.99 ? float3(0, 1, 0) : float3(1, 0, 0)));
                else
                    t *= rsqrt(tl);
                float sgn = IN.tangentWS.w < 0.0 ? -1.0 : 1.0;
                float3 b = cross(n, t) * sgn;
                float3 N = normalize(TransformTangentToWorld(nTS, half3x3(t, b, n)));
                if (bumpScale <= 0.001 || any(isnan(N))) N = n;

                InputData inputData = (InputData)0;
                inputData.positionWS = IN.positionWS;
                inputData.positionCS = IN.positionCS;
                inputData.normalWS = N;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(IN.positionWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(IN.positionWS);
                inputData.fogCoord = IN.fogFactor;
                inputData.bakedGI = SampleSH(N);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(IN.positionCS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surf = (SurfaceData)0;
                surf.albedo = albedo;
                surf.metallic = metallic;
                surf.specular = half3(0, 0, 0);
                surf.smoothness = smoothness;
                surf.occlusion = 1;
                surf.emission = emission;
                surf.alpha = 1;
                surf.normalTS = nTS;

                half4 col = UniversalFragmentPBR(inputData, surf);

                // Varnish: a clear, smooth layer on the paint, the windows and the lamps. It mirrors the sky.
                // Looking straight at it you see the colour below, looking along it you see the mirror (Fresnel).
                // Matte paint (low Paint Shine) has no varnish.
                half coat = paint * smoothstep(0.15h, 0.5h, _PaintSmoothness);
                coat = max(coat, max(max(glass, roofBlack), max(head, tail)));
                coat *= _Varnish * (1.0h - arch);
                if (coat > 0.001h)
                {
                    float3 V = inputData.viewDirectionWS;
                    half edge = 1.0h - saturate(dot(n, V));
                    half fresnel = (0.05h + 0.75h * edge * edge * edge * edge) * coat;
                    Light sunLight = GetMainLight(inputData.shadowCoord);
                    float3 H = normalize(sunLight.direction + V);
                    half glint = pow(saturate(dot(n, H)), 700.0) * sunLight.shadowAttenuation * coat;
                    half3 mirror = min(Mirror(reflect(-V, n)), 8.0h);
                    col.rgb = lerp(col.rgb, mirror, fresnel) + sunLight.color * glint;
                }
                col.rgb = MixFog(col.rgb, IN.fogFactor);
                col.rgb = any(isnan(col.rgb)) ? half3(0, 0, 0) : min(col.rgb, 60.0h);   // no flashes, ever
                return half4(col.rgb, 1);
            }
            ENDHLSL
        }

        // Shadows the car casts on the road
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(IN.normalOS);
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
                return OUT;
            }
            half4 frag(Varyings IN) : SV_Target { return 0; }
            ENDHLSL
        }

        // Depth only: for the depth texture and depth priming
        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Back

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
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
