// Sky that blends three HDRI photos (day / sunrise-sunset / night) and adds drifting clouds
// plus a sun and moon disc that follow your light. Controlled by TimeOfDay.cs (Sky Mode = BlendedHdri).
// The textures are normal lat-long HDRI images (.hdr or .exr), the same kind Skybox/Panoramic uses.
// Horizon haze: the bottom of the sky fades into the fog colour, so trees or buildings in the photo
// don't show behind the sea, and the sea and sky meet softly like over real water.
Shader "RacerTN/SkyBlend"
{
    Properties
    {
        _TexDay ("Day sky (HDRI)", 2D) = "gray" {}
        _TexDusk ("Sunrise / sunset sky (HDRI)", 2D) = "gray" {}
        _TexNight ("Night sky (HDRI)", 2D) = "black" {}
        _Weights ("Weights (day, dusk, night)", Vector) = (1, 0, 0, 0)
        _Yaws ("Rotation in degrees (day, dusk, night)", Vector) = (0, 0, 0, 0)
        _Exposure ("Exposure", Float) = 1
        [HDR] _SunColor ("Sun / moon disc colour", Color) = (1, 0.95, 0.85, 1)
        _SunDir ("Direction to the sun / moon", Vector) = (0, 1, 0, 0)
        _SunSize ("Disc size (degrees)", Float) = 1.2
        _SunGlow ("Glow around the disc", Float) = 0.25
        [HDR] _CloudColor ("Cloud colour", Color) = (1, 1, 1, 1)
        _CloudAmount ("Cloud amount", Range(0, 1)) = 0.4
        _CloudScale ("Cloud size", Float) = 1.5
        _CloudOpacity ("Cloud opacity", Range(0, 1)) = 0.85
        _CloudOffset ("Cloud offset (set by script)", Vector) = (0, 0, 0, 0)
        _Real ("1 = real sky photos by the hour, 0 = day / dusk / night photos", Float) = 0
        _RealNight ("How much of the night photo (set by script)", Float) = 0
        _DayScale ("Keeps the new photos apart from the old exposure", Float) = 1
        _TexA ("Sky of this hour (HDRI)", 2D) = "gray" {}
        _TexB ("Next sky (HDRI)", 2D) = "gray" {}
        _TexRain ("Rain sky (HDRI)", 2D) = "gray" {}
        _RealMix ("Next sky, rain, rain brightness", Vector) = (0, 0, 1, 0)
        _RealYaw ("Rotation in degrees (sun side, rain)", Vector) = (0, 0, 0, 0)
        _RealWind ("Wind x, z, moment of the drift, how far it goes", Vector) = (1, 0, 0, 0)
        _RealSunDir ("Direction to the sun", Vector) = (0, 1, 0, 0)
        _RealSunColor ("Sun colour, and its size in degrees", Vector) = (1, 0.9, 0.8, 0.8)
        _HorizonHaze ("Horizon haze", Range(0, 1)) = 0.9
        _HazeHeight ("Haze height (0.1 = about 6 degrees)", Range(0.01, 0.4)) = 0.1
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _TexDay, _TexDusk, _TexNight;
            float4 _Weights, _Yaws, _SunDir, _CloudOffset;
            float4 _SunColor, _CloudColor;
            float _Exposure, _SunSize, _SunGlow, _CloudAmount, _CloudScale, _CloudOpacity;
            float _HorizonHaze, _HazeHeight;
            sampler2D _TexA, _TexB, _TexRain;
            float4 _RealWind, _RealMix, _RealYaw, _RealSunDir, _RealSunColor;
            float _Real, _RealNight, _DayScale;

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;          // on a skybox mesh the vertex position is the view direction
                return o;
            }

            // Direction -> position in a lat-long image (same layout as Unity's Skybox/Panoramic)
            float2 LatLong (float3 d, float yaw)
            {
                float u = 0.5 - atan2(d.z, d.x) * (0.5 / UNITY_PI);
                float v = 1.0 - acos(clamp(d.y, -1.0, 1.0)) / UNITY_PI;
                return float2(frac(u + yaw / 360.0), saturate(v));
            }

            float3 SampleSky (sampler2D t, float3 d, float yaw)
            {
                return tex2Dlod(t, float4(LatLong(d, yaw), 0, 0)).rgb;
            }

            float Hash (float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise (float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash(i);
                float b = Hash(i + float2(1, 0));
                float c = Hash(i + float2(0, 1));
                float d = Hash(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm (float2 p)
            {
                float v = 0.0;
                float a = 0.5;
                for (int i = 0; i < 5; i++)
                {
                    v += a * Noise(p);
                    p = p * 2.03 + 17.3;
                    a *= 0.5;
                }
                return v;
            }

            // A photo whose clouds drift: two copies slide with the wind, and while one jumps back the other one is shown
            float3 DriftSky (sampler2D t, float3 d, float yaw)
            {
                float reach = _RealWind.w * saturate(d.y * 3.0);
                float a = _RealWind.z, b = frac(a + 0.5);
                float3 w = float3(_RealWind.x, 0.0, _RealWind.y) * reach;
                float k = smoothstep(0.25, 0.75, abs(a * 2.0 - 1.0));
                float3 col = float3(0, 0, 0);
                if (k < 0.999) col = SampleSky(t, normalize(d - w * (a - 0.5)), yaw) * (1.0 - k);
                if (k > 0.001) col += SampleSky(t, normalize(d - w * (b - 0.5)), yaw) * k;
                return col;
            }

            // How much cloud there is at this point: clouds are white or grey, the sky is blue
            float Cloudy (float3 c)
            {
                return smoothstep(0.30, 0.95, c.r / max(0.001, c.b));
            }

            // Real sky: the photo of this hour melts into the next one, or into the rain. The photos have no sun of their own
            // and are turned so their bright side is where the sun of the game is.
            float3 RealSky (float3 d)
            {
                float3 col = float3(0, 0, 0);
                if (_RealMix.y < 0.999)
                {
                    if (_RealMix.x < 0.001) col = DriftSky(_TexA, d, _RealYaw.x);
                    else if (_RealMix.x > 0.999) col = DriftSky(_TexB, d, _RealYaw.x);
                    else
                    {
                        // New clouds grow from their middle to their edges, they do not fade in all at once
                        float3 ca = DriftSky(_TexA, d, _RealYaw.x), cb = DriftSky(_TexB, d, _RealYaw.x);
                        float late = 1.0 - Cloudy(cb);
                        float k = smoothstep(0.0, 1.0, saturate(_RealMix.x * 1.8 - late * 0.8));
                        k = lerp(k, _RealMix.x, Cloudy(ca));                  // where clouds already are, a simple melt looks best
                        col = lerp(ca, cb, k);
                    }

                    // The sun, with a soft edge and a small glow
                    float sd = dot(d, normalize(_RealSunDir.xyz));
                    float disc = smoothstep(cos(radians(_RealSunColor.w)), cos(radians(_RealSunColor.w * 0.7)), sd);
                    float glow = pow(saturate(sd), 900.0) * 0.06 + pow(saturate(sd), 60.0) * 0.006;
                    col += _RealSunColor.rgb * (disc + glow) * smoothstep(-0.012, 0.004, d.y);
                }
                if (_RealMix.y > 0.001) col = lerp(col, DriftSky(_TexRain, d, _RealYaw.y) * _RealMix.z, _RealMix.y);
                return col;
            }

            float4 frag (v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);

                // The three skies, mixed by the weights the script sets from the time of day
                float3 col = float3(0, 0, 0);
                if (_Weights.x > 0.001) col += SampleSky(_TexDay, d, _Yaws.x) * _Weights.x;
                if (_Weights.y > 0.001) col += SampleSky(_TexDusk, d, _Yaws.y) * _Weights.y;
                if (_Weights.z > 0.001) col += SampleSky(_TexNight, d, _Yaws.z) * _Weights.z;
                col *= _Exposure;

                // Clouds on a flat layer high above, so they get smaller toward the horizon
                float cloudCover = 0.0;
                bool real = _Real > 0.5;
                if (_CloudAmount > 0.001 && d.y > 0.0 && (!real || _RealNight > 0.001))
                {
                    float2 uv = d.xz / (d.y + 0.2) * _CloudScale + _CloudOffset.xy;
                    float n = Fbm(uv);
                    cloudCover = smoothstep(1.0 - _CloudAmount, 1.0 - _CloudAmount + 0.3, n);
                    cloudCover *= smoothstep(0.0, 0.25, d.y) * _CloudOpacity;
                    col = lerp(col, _CloudColor.rgb, cloudCover);
                }

                // Real sky by day, which melts into the night photo after sunset
                if (real)
                {
                    float3 dayCol = float3(0, 0, 0);
                    if (_RealNight < 0.999) dayCol = RealSky(d) * _Exposure * _DayScale;
                    col = lerp(dayCol, col, _RealNight);
                }

                // Haze near the horizon (and below it): the fog colour, which TimeOfDay sets for the hour
                float haze = (1.0 - smoothstep(-0.02, _HazeHeight, d.y)) * _HorizonHaze;
                col = lerp(col, unity_FogColor.rgb, haze);

                // Sun / moon disc with a soft glow, partly hidden by clouds
                float sd = dot(d, normalize(_SunDir.xyz));
                float cosR = cos(radians(_SunSize));
                float disc = smoothstep(cosR - 0.0004, cosR + 0.0004, sd);
                float glow = pow(saturate(sd), 64.0) * _SunGlow;
                float above = smoothstep(-0.03, 0.03, d.y);
                col += _SunColor.rgb * (disc + glow) * above * (1.0 - cloudCover * 0.85);

                return float4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
