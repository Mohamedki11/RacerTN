Shader "RacerTN/Ocean"
{
    // Same properties as before (your material keeps its values) plus a few new ones at the bottom.
    // Version 4:
    //  - reflects a fresh picture of the real sky (from SeaReflection.cs), so sunsets and clouds show in the water
    //  - haze at the horizon, so the sea melts into the sky instead of reflecting the trees in the sky photo
    //  - a real ripple texture (T_OceanNormal), two copies drifting in different directions
    //  - waves are stronger in some patches and calmer in others, so no long straight stripes from above
    //  - the minimap (top-down camera) sees calm water without white sun squiggles
    // Older changes:
    //  - waves: 8 waves in "golden angle" directions with uneven lengths, so no grid / dot pattern;
    //    small waves fade out by how many metres one pixel covers, so the distance stays calm
    //  - small ripples from noise on top, also faded by distance
    //  - sun glitter gets softer and dimmer far away (no sparkling dots at the horizon)
    //  - colour depth is capped, and blends to open sea near the edge of the map (no straight dark line)
    //  - foam: a stable noise (the old one turned to speckle at big coordinates), softer, and a soft band far away
    Properties
    {
        _ShallowColor ("Shallow Color", Color) = (0.25, 0.75, 0.72, 1)
        _DeepColor ("Deep Color", Color) = (0.02, 0.17, 0.30, 1)
        _Absorption ("Color Depth (1 / meters)", Range(0.02, 0.6)) = 0.12
        _ClearDepth ("Seabed Visibility (m)", Range(0.5, 12)) = 3
        _WaveLength ("Main Wavelength (m)", Range(8, 200)) = 40
        _WaveSlope ("Wave Roughness", Range(0, 0.6)) = 0.18
        _Sharpness ("Reflection Sharpness", Range(0, 1)) = 0.92
        _SunGlitter ("Sun Glitter", Range(0, 6)) = 2
        _FoamWidth ("Shore Foam Width (m)", Range(0.05, 3)) = 0.8
        _FoamAmount ("Shore Foam", Range(0, 1)) = 0.55
        _Refraction ("Refraction", Range(0, 0.1)) = 0.02

        [Header(New)]
        _RippleStrength ("Small Ripples", Range(0, 0.4)) = 0.12
        _RippleSize ("Ripple Size (m)", Range(0.5, 8)) = 2.5
        _FoamSize ("Foam Size (m)", Range(0.5, 10)) = 3
        _MaxDepth ("Open Sea Depth (m)", Range(5, 80)) = 30
        _LandRect ("Map Area (minX, minZ, maxX, maxZ)", Vector) = (4000, 4000, 6000, 6000)
        _EdgeFade ("Map Edge Blend (m)", Range(10, 1000)) = 300

        [Header(Realism)]
        _SwellHeight ("Swell Height (m)", Range(0, 2)) = 0.35
        _SwellLength ("Swell Length (m)", Range(10, 300)) = 55
        _SwellAngle ("Swell Direction (degrees)", Range(0, 360)) = 210
        _Translucency ("Light Through Waves", Range(0, 2)) = 0.8
        _Caustics ("Seabed Light Patterns", Range(0, 2)) = 0.8
        _CausticSize ("Light Pattern Size (m)", Range(0.5, 8)) = 2.5
        _ShoreWaves ("Waves Rolling Onto Shore", Range(0, 1)) = 0.6
        _Whitecaps ("Foam On Wave Tops", Range(0, 1)) = 0.15

        [Header(Version 4)]
        [NoScaleOffset] _NormalMap ("Ripple Texture (T_OceanNormal)", 2D) = "bump" {}
        _NormalStrength ("Ripple Texture Strength", Range(0, 1.5)) = 0.45
        _NormalSize ("Ripple Texture Size (m)", Range(2, 60)) = 14
        _ReflectionStrength ("Reflection Strength", Range(0, 1.5)) = 1
        _HorizonHaze ("Horizon Haze", Range(0, 1)) = 0.7
        _WaveVariety ("Calm And Rough Patches", Range(0, 1)) = 0.6
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ShallowColor;
                half4 _DeepColor;
                half _Absorption;
                half _ClearDepth;
                half _WaveLength;
                half _WaveSlope;
                half _Sharpness;
                half _SunGlitter;
                half _FoamWidth;
                half _FoamAmount;
                half _Refraction;
                half _RippleStrength;
                half _RippleSize;
                half _FoamSize;
                half _MaxDepth;
                float4 _LandRect;
                half _EdgeFade;
                half _SwellHeight;
                half _SwellLength;
                half _SwellAngle;
                half _Translucency;
                half _Caustics;
                half _CausticSize;
                half _ShoreWaves;
                half _Whitecaps;
                half _NormalStrength;
                half _NormalSize;
                half _ReflectionStrength;
                half _HorizonHaze;
                half _WaveVariety;
            CBUFFER_END

            TEXTURE2D(_NormalMap);
            SAMPLER(sampler_NormalMap);

            // Set by SeaReflection.cs: a fresh picture of the sky. If the script is missing, the old one is used.
            TEXTURECUBE(_SeaReflection);
            SAMPLER(sampler_SeaReflection);
            float4 _SeaReflection_HDR;
            float _SeaReflectionOn;

            struct Attributes { float4 positionOS : POSITION; };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos  : TEXCOORD1;
                half   fogFactor  : TEXCOORD2;
                half   crest      : TEXCOORD3;     // 0 = trough, 1 = top of a swell
            };

            // Three long swells (Gerstner waves): they really move the surface up and down.
            // Returns the offset; slope gets dh/dx, dh/dz for the normal; crest is 0..1.
            float3 Swell(float2 pos, float t, out float2 slope, out float crest)
            {
                float3 offset = float3(0, 0, 0);
                slope = float2(0, 0);
                float h = 0.0, hMax = 0.0;
                float baseAngle = radians(_SwellAngle);
                [unroll]
                for (int i = 0; i < 3; i++)
                {
                    float L = _SwellLength * (i == 0 ? 1.0 : (i == 1 ? 0.62 : 0.41));
                    float ang = baseAngle + (i == 0 ? 0.0 : (i == 1 ? 0.45 : -0.6));
                    float2 dir = float2(cos(ang), sin(ang));
                    float k = 6.2831853 / L;
                    float c = sqrt(9.81 / k);
                    float a = _SwellHeight * (i == 0 ? 0.55 : (i == 1 ? 0.3 : 0.15));
                    float f = k * (dot(dir, pos) - c * t) + i * 2.1;
                    float q = 0.6;                                   // how pointy the crests are
                    offset.xz += dir * (q * a * cos(f));
                    offset.y += a * sin(f);
                    slope += dir * (a * k * cos(f));
                    h += a * sin(f);
                    hMax += a;
                }
                crest = saturate(h / max(0.001, hMax) * 0.5 + 0.5);
                return offset;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 ws = TransformObjectToWorld(IN.positionOS.xyz);
                float2 centre = (_LandRect.xy + _LandRect.zw) * 0.5;
                float2 slope; float crest;
                float3 off = Swell(ws.xz - centre, _Time.y, slope, crest);
                // swells fade out far away (the mesh is coarse there and it saves work)
                float camDist = distance(ws, GetCameraPositionWS());
                float fade = saturate(1.0 - camDist / (_SwellLength * 12.0));
                ws += off * fade;
                OUT.positionWS = ws;
                OUT.positionCS = TransformWorldToHClip(ws);
                OUT.screenPos = ComputeScreenPos(OUT.positionCS);
                OUT.fogFactor = ComputeFogFactor(OUT.positionCS.z);
                OUT.crest = lerp(0.5, crest, fade);
                return OUT;
            }

            // Bright net-like light patterns on a shallow seabed
            float Caustic(float2 p, float t);

            // Hash without sin(): stays clean at large coordinates (the old one turned into speckle)
            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1, 0));
                float c = Hash21(i + float2(0, 1));
                float d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Caustic(float2 p, float t)
            {
                float a = 1.0 - abs(ValueNoise(p + float2(t * 0.30, t * 0.17)) * 2.0 - 1.0);
                float b = 1.0 - abs(ValueNoise(p * 1.3 - float2(t * 0.21, -t * 0.26)) * 2.0 - 1.0);
                return pow(min(a, b), 6.0);
            }

            // Gradient of the noise (for ripple normals), by small differences
            float2 NoiseGrad(float2 p)
            {
                const float e = 0.15;
                float n = ValueNoise(p);
                return float2(ValueNoise(p + float2(e, 0)) - n, ValueNoise(p + float2(0, e)) - n) / e;
            }

            // Eight travelling waves. Directions step by the golden angle and lengths shrink unevenly,
            // so they never line up into a grid. Each wave fades out when it gets smaller than ~10 pixels.
            float2 WaveSlope(float2 pos, float t, float footprint)
            {
                float2 slope = float2(0, 0);
                // Wind is uneven: some patches are rougher, some calmer. Even and odd waves follow
                // different patches, so the main direction changes from place to place.
                float m1 = ValueNoise(pos / 170.0 + float2(11.3, 4.7) + t * 0.004) * 1.6 + 0.2;
                float m2 = ValueNoise(pos / 95.0 - float2(7.1, 2.9) - t * 0.006) * 1.6 + 0.2;
                float L = _WaveLength;
                float angle = 0.4;
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float k = 6.2831853 / L;
                    float w = sqrt(9.81 * k);
                    float2 dir = float2(cos(angle), sin(angle));
                    float phase = k * dot(dir, pos) - w * t + i * 1.7;
                    float aa = saturate(L / (footprint * 10.0) - 1.0);
                    float amp = _WaveSlope * pow(0.8, i) * aa * lerp(1.0, (i % 2 == 0) ? m1 : m2, _WaveVariety);
                    slope += dir * (amp * cos(phase));
                    L *= 0.69 + 0.06 * sin(i * 3.1);
                    angle += 2.39996;
                }
                return slope;
            }

            // The ripple texture, twice: turned, scaled and drifting differently, so it never looks repeated.
            // Far away the texture's own smaller versions (mipmaps) flatten it, so no flicker.
            float2 TextureSlope(float2 pos, float t)
            {
                const float2x2 turn = float2x2(0.6, -0.8, 0.8, 0.6);
                float2 posB = mul(turn, pos);
                float2 uvA = pos / _NormalSize + float2(t * 0.021, t * 0.012);
                float2 uvB = posB / (_NormalSize * 0.43) - float2(t * 0.033, -t * 0.018);
                float3 a = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvA));
                float3 b = UnpackNormal(SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, uvB));
                float2 ga = -a.xy / max(a.z, 0.2);
                float2 gb = mul(transpose(turn), -b.xy / max(b.z, 0.2));
                return (ga * 0.55 + gb * 0.45) * _NormalStrength;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float3 toCam = GetCameraPositionWS() - IN.positionWS;
                float camDist = length(toCam);
                float3 V = toCam / camDist;
                float t = _Time.y;

                // Work near the map centre so the numbers stay small and precise
                float2 centre = (_LandRect.xy + _LandRect.zw) * 0.5;
                float2 pos = IN.positionWS.xz - centre;

                // Metres covered by one pixel here: used to calm everything far away
                float footprint = max(length(ddx(IN.positionWS.xz)), length(ddy(IN.positionWS.xz)));
                float far = saturate(footprint * 0.6);

                // Normal: big waves + small ripples
                float2 swellSlope; float crestPx;
                Swell(pos, t, swellSlope, crestPx);
                float2 slope = WaveSlope(pos, t, footprint) + swellSlope * saturate(1.0 - camDist / (_SwellLength * 40.0));
                float rippleFade = saturate(_RippleSize / (footprint * 12.0) - 1.0);
                float2 rp = pos / _RippleSize;
                float2 ripple = NoiseGrad(rp + float2(t * 0.35, t * 0.2)) * 0.6
                              + NoiseGrad(rp * 2.3 - float2(t * 0.3, -t * 0.45)) * 0.4;
                slope += ripple * (_RippleStrength * rippleFade);
                slope += TextureSlope(pos, t);

                // Top-down cameras (the minimap) see calm water, without sun squiggles
                bool topDown = unity_OrthoParams.w > 0.5;
                if (topDown) slope *= 0.15;
                float3 N = normalize(float3(-slope.x, 1.0, -slope.y));

                // Water depth above the seabed
                float2 uv = IN.screenPos.xy / IN.screenPos.w;
                float rawDepth = SampleSceneDepth(uv);
                #if !UNITY_REVERSED_Z
                    rawDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1, rawDepth);
                #endif
                float3 scenePos = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                float depth = max(0.0, IN.positionWS.y - scenePos.y);

                // Outside the map there is no seabed: blend smoothly to open sea near the map edge
                float2 wp = IN.positionWS.xz;
                float edgeDist = min(min(wp.x - _LandRect.x, _LandRect.z - wp.x), min(wp.y - _LandRect.y, _LandRect.w - wp.y));
                float openSea = 1.0 - saturate(edgeDist / max(1.0, _EdgeFade));
                float colorDepth = lerp(min(depth, _MaxDepth), _MaxDepth, openSea);

                // Body colour
                Light sun = GetMainLight();
                float daylight = lerp(0.3, 1.0, saturate(sun.direction.y * 2.0));
                float shallowAmount = exp(-colorDepth * _Absorption);
                half3 tint = lerp(_DeepColor.rgb, _ShallowColor.rgb, shallowAmount) * daylight;

                half3 seabed = SampleSceneColor(uv + N.xz * _Refraction * (1.0 - far));
                float causticFade = (1.0 - far) * exp(-depth * 0.35) * saturate(depth * 4.0);
                float caust = Caustic(scenePos.xz / _CausticSize, t) * causticFade;
                seabed += sun.color * (caust * _Caustics * daylight);
                float clarity = exp(-colorDepth / max(0.1, _ClearDepth)) * (1.0 - openSea);
                half3 body = lerp(tint, seabed * lerp(half3(1, 1, 1), tint * 1.6, 1.0 - clarity), clarity);

                // Sky reflection
                float fres = 0.02 + 0.98 * pow(1.0 - saturate(dot(N, V)), 5.0);
                float3 R = reflect(-V, N);
                R.y = abs(R.y);
                float lod = (1.0 - _Sharpness) * 6.0 + far * 2.0;
                half3 sky;
                if (_SeaReflectionOn > 0.5)
                    sky = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(_SeaReflection, sampler_SeaReflection, R, lod), _SeaReflection_HDR);
                else
                    sky = DecodeHDREnvironment(SAMPLE_TEXTURECUBE_LOD(unity_SpecCube0, samplerunity_SpecCube0, R, lod), unity_SpecCube0_HDR);
                // Near the horizon the air is hazy: the reflection turns to the fog colour (it follows the time of day)
                float haze = (1.0 - saturate(R.y * 5.0)) * _HorizonHaze;
                sky = lerp(sky, unity_FogColor.rgb, haze) * _ReflectionStrength;

                // Sun glitter: sharp up close, softer and dimmer far away (no sparkling dots)
                float3 H = normalize(sun.direction + V);
                float ndh = saturate(dot(N, H));
                float specPow = lerp(900.0, 120.0, far);
                float spec = (pow(ndh, specPow) * lerp(1.0, 0.35, far) + pow(ndh, 60.0) * 0.1) * _SunGlitter;
                half3 glitter = sun.color * spec * (topDown ? 0.0 : 1.0);

                // Shore foam: patchy up close, a soft band far away
                float foamBand = (1.0 - smoothstep(0.0, _FoamWidth, depth)) * (1.0 - openSea);
                float2 fp = pos / _FoamSize;
                float n = ValueNoise(fp + float2(t * 0.12, -t * 0.08)) * 0.6
                        + ValueNoise(fp * 2.4 - float2(t * 0.15, t * 0.1)) * 0.4;
                float patchy = smoothstep(0.35, 0.7, n);
                float pulse = 0.5 + 0.5 * sin(t * 0.8 + depth * 5.0);
                float foam = foamBand * lerp(patchy, 0.55, far) * _FoamAmount * (0.75 + 0.25 * pulse);

                // Light shining through the tops of the waves (strong when looking toward the sun)
                float toSun = pow(saturate(dot(-V, -sun.direction) * 0.5 + 0.5), 4.0);
                float through = toSun * IN.crest * IN.crest * _Translucency * daylight * (1.0 - far * 0.7);
                body += _ShallowColor.rgb * through * 0.6;

                // Lines of foam rolling toward the beach
                float shoreBand = (1.0 - smoothstep(0.0, _FoamWidth * 4.0, depth)) * (1.0 - openSea);
                float lines = smoothstep(0.82, 1.0, sin(depth * 3.0 - t * 1.4 + n * 2.0) * 0.5 + 0.5);
                foam += shoreBand * lines * patchy * _ShoreWaves * (1.0 - far);

                // A little white foam on the highest swells
                foam += smoothstep(0.82, 1.0, IN.crest) * patchy * _Whitecaps * (1.0 - far);

                half3 col = body * (1.0 - fres) + sky * fres + glitter;
                col = lerp(col, half3(0.95, 0.97, 0.97), saturate(foam));
                col = MixFog(col, IN.fogFactor);

                float alpha = saturate(max(max(colorDepth, depth) * 3.0, foam));
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
}
