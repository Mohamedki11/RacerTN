// RacerTN/SunFlare
// The rays and the glow you see when you look at the sun, like through a real camera. Only a drawing on top of the
// picture: it gives no light. TimeOfDay.cs makes the object and sets the colour and strength.
// It looks at the depth picture around the sun: when a house or a palm is in front, the rays fade out.
// Put this file in a folder named "Resources", so it is also in the finished game.
Shader "RacerTN/SunFlare"
{
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+900" "RenderPipeline"="UniversalPipeline" "IgnoreProjector"="True" }

        Pass
        {
            Name "SunFlare"
            Tags { "LightMode"="UniversalForward" }
            Blend One One            // only adds light to the picture
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float4 _FlareDir;        // towards the sun
            float4 _FlareColor;      // rgb = colour, a = strength
            float _FlareCircle;      // the coloured circles of a lens, 0 = none

            struct Attributes { float4 positionOS : POSITION; };      // xy = corner of the square, z = which part
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 p : TEXCOORD0;                                  // place in this part, in screen heights
                float2 info : TEXCOORD1;                               // which part, strength
            };

            // How much of the sun can be seen, 0 to 1
            float Visible(float2 ndc, float aspect)
            {
                float2 size = _ScaledScreenParams.xy;
                float seen = 0.0;
                for (int i = 0; i < 24; i++)
                {
                    float r = 0.014 * sqrt((i + 0.5) / 24.0), a = i * 2.39996;     // points spread evenly over a small disc
                    float2 q = ndc + float2(cos(a) / aspect, sin(a)) * r * 2.0;
                    #if UNITY_UV_STARTS_AT_TOP
                        q.y = -q.y;
                    #endif
                    float2 pixel = clamp((q * 0.5 + 0.5) * size, 1.0, size - 2.0);
                    float depth = LoadSceneDepth(uint2(pixel));
                    #if UNITY_REVERSED_Z
                        seen += depth < 0.0000001 ? 1.0 : 0.0;                     // nothing there = sky
                    #else
                        seen += depth > 0.9999999 ? 1.0 : 0.0;
                    #endif
                }
                return seen / 24.0;
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = float4(2, 2, 2, 1);                               // off the screen: draws nothing
                OUT.p = 0;
                OUT.info = 0;

                float4 clip = TransformWorldToHClip(GetCameraPositionWS() + _FlareDir.xyz * 100.0);
                if (_FlareColor.a <= 0.001 || clip.w <= 0.01 || unity_OrthoParams.w > 0.5) return OUT;

                float2 sun = clip.xy / clip.w;                                     // -1 to 1 on the screen
                float outside = max(abs(sun.x), abs(sun.y));
                float strength = _FlareColor.a * (1.0 - smoothstep(1.0, 1.5, outside));
                strength *= lerp(0.55, 1.0, saturate(_FlareDir.y / 0.35));         // softer at sunrise and sunset: the world is darker then
                if (strength <= 0.001) return OUT;

                float aspect = _ScreenParams.x / _ScreenParams.y;
                strength *= Visible(sun, aspect);

                // part 0 = glow and rays on the sun. The others are circles on the line from the sun through the middle.
                int part = (int)(IN.positionOS.z + 0.5);
                float along = 0.0, radius = 1.1;
                if (part == 1) { along = 1.75; radius = 0.28; }
                if (part == 2) { along = 1.38; radius = 0.05; }
                if (part == 3) { along = 1.55; radius = 0.028; }
                if (part > 0) strength *= _FlareCircle;
                if (strength <= 0.001) return OUT;

                OUT.p = IN.positionOS.xy * radius;
                OUT.positionCS = float4(sun * (1.0 - along) + OUT.p * 2.0 * float2(1.0 / aspect, 1.0), 0.5, 1.0);
                OUT.info = float2(part, strength);
                return OUT;
            }

            #define RAY_LENGTH 0.55          // 1 = rays over half the screen
            #define RAY_STRENGTH 0.75

            // One ray through the sun: thin, and thinner further out
            float Ray(float2 p, float angle, float len, float thin)
            {
                len *= RAY_LENGTH;
                float c = cos(angle), s = sin(angle);
                float along = abs(p.x * c + p.y * s), across = abs(p.y * c - p.x * s);
                return exp(-across * (thin + 420.0 * along)) * exp(-along / len);
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float2 p = IN.p;
                float r = length(p);
                float3 col;
                if (IN.info.x < 0.5)
                {
                    float glow = 0.30 * exp(-r * 5.5) + 0.9 * exp(-r * 22.0);
                    float rays = Ray(p, -1.05, 0.133, 150.0) + 0.8 * Ray(p, 0.12, 0.096, 150.0) + 0.9 * Ray(p, 1.12, 0.117, 150.0)
                               + 0.35 * (Ray(p, -0.47, 0.077, 380.0) + Ray(p, 0.62, 0.077, 380.0) + Ray(p, -1.62, 0.077, 380.0));
                    col = (glow * _FlareColor.rgb + RAY_STRENGTH * rays * (_FlareColor.rgb * 0.5 + 0.5)) * (1.0 - smoothstep(0.7, 1.1, r));
                }
                else if (IN.info.x < 1.5)
                {
                    float d = r / 0.27;
                    float ring = smoothstep(0.72, 0.97, d) * (1.0 - smoothstep(0.97, 1.02, d)) + 0.12 * (1.0 - smoothstep(0.9, 1.0, d));
                    col = ring * 0.10 * float3(1.0, 0.32, 0.10);
                }
                else
                {
                    float d = r / (IN.info.x < 2.5 ? 0.05 : 0.028);
                    col = (1.0 - smoothstep(0.75, 1.0, d)) * (0.45 + 0.55 * d) * 0.05 * (IN.info.x < 2.5 ? float3(0.45, 0.75, 1.0) : float3(0.6, 1.0, 0.5));
                }
                return half4(min(col * IN.info.y, 4.0), 0);
            }
            ENDHLSL
        }
    }
}
