// RacerTN/SpeedBlur - at high speed the sides of the picture stretch away from the middle. The car and the road ahead stay sharp.
// SpeedFeel.cs draws it, and only when the car is fast. Keep this file in a "Resources" folder, so the .exe has it too.
Shader "RacerTN/SpeedBlur"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "SpeedBlur"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _SpeedBlur;      // 0 = nothing, 1 = full

            half4 frag(Varyings IN) : SV_Target
            {
                float2 uv = IN.texcoord;
                float2 middle = float2(0.5, 0.52);                 // where the road disappears
                float2 away = uv - middle;

                // 0 in the middle (car and road), 1 at the edges
                float side = smoothstep(0.24, 0.62, length(away * float2(1.0, 0.8)));
                if (side <= 0.0) return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv);

                // the average of 7 pixels on the line towards the middle
                float2 line_ = away * (side * _SpeedBlur * 0.085);
                float start = frac(52.9829189 * frac(dot(IN.positionCS.xy, float2(0.06711056, 0.00583715))));     // a little noise hides the steps
                half3 sum = 0;
                for (int i = 0; i < 7; i++)
                    sum += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv - line_ * ((i + start) / 7.0), 0).rgb;
                return half4(sum / 7.0, 1);
            }
            ENDHLSL
        }
    }
}
