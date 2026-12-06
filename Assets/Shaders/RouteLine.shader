// The GPS line on the road (used by RouteGuide.cs, which sets everything at runtime).
// A thin, soft-edged see-through ribbon with bright arrows flowing toward the destination.
// It is hidden around the car (so the car never looks like it sits in it) and fades out far away.
Shader "RacerTN/RouteLine"
{
    Properties
    {
        _Color ("Color", Color) = (0.4, 0.85, 1, 1)
        _Length ("Line length in metres (set by script)", Float) = 100
        _Spacing ("Arrow spacing (m)", Float) = 3.5
        _Speed ("Arrow speed (m/s)", Float) = 5
        _FadeCenter ("Car position (set by script)", Vector) = (0, 0, 0, 0)
        _FadeNear ("Hidden around the car (m)", Float) = 3.5
        _FadeFar ("Fades out after (m)", Float) = 250
        _BodyOpacity ("Line opacity", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Name "RouteLine"
            Tags { "LightMode"="UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -1, -1          // pulled slightly toward the camera: no flicker against the road

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _Length;
                float _Spacing;
                float _Speed;
                float4 _FadeCenter;
                float _FadeNear;
                float _FadeFar;
                float _BodyOpacity;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; float3 positionWS : TEXCOORD1; };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionCS = TransformWorldToHClip(OUT.positionWS);
                OUT.uv = IN.uv;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                float along = IN.uv.x * _Length;                    // metres from the car along the line
                float across = abs(IN.uv.y - 0.5) * 2.0;            // 0 = middle, 1 = edge

                // Soft see-through body with a slightly stronger middle
                float edge = 1.0 - smoothstep(0.5, 1.0, across);
                float body = saturate(edge * (0.22 + 0.12 * (1.0 - across)) * _BodyOpacity);

                // Arrows ( > ) flowing toward the destination
                float phase = (along - _Time.y * _Speed) / max(0.5, _Spacing) + across * 0.45;
                float f = frac(phase);
                float arrow = smoothstep(0.0, 0.06, f) * (1.0 - smoothstep(0.22, 0.3, f));
                arrow *= 1.0 - smoothstep(0.7, 0.95, across);
                arrow *= saturate(1.0 - fwidth(phase) * 4.0);       // far away they blend into the line (no flicker)

                float alpha = max(body, arrow * 0.9);
                half3 col = lerp(_Color.rgb, half3(1, 1, 1), arrow * 0.45);

                // Hidden under and around the car, fades in a few metres ahead
                float dCar = distance(IN.positionWS.xz, _FadeCenter.xz);
                alpha *= smoothstep(_FadeNear, _FadeNear + 4.0, dCar);

                // Fades out far from the camera, so it doesn't clutter the view
                float dCam = distance(IN.positionWS, GetCameraPositionWS());
                alpha *= 1.0 - smoothstep(_FadeFar * 0.6, _FadeFar, dCam);

                return half4(col, alpha * _Color.a);
            }
            ENDHLSL
        }
    }
}
