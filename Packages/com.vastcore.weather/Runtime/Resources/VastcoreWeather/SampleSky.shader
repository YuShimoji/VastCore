Shader "Vastcore/Weather/Sample Sky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.04,0.17,0.40,1)
        _Horizon ("Horizon", Color) = (0.51,0.65,0.77,1)
        _Sun ("Sunlight", Color) = (1,0.90,0.75,1)
        _SunDirection ("Sun direction", Vector) = (-0.7,0.35,0.6,0)
        _CirrusStrength ("Cirrus strength", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Zenith;
                float4 _Horizon;
                float4 _Sun;
                float4 _SunDirection;
                float _CirrusStrength;
            CBUFFER_END

            float _WeatherTime;
            float _WeatherCloudHDR;

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.direction = input.positionOS.xyz;
                return output;
            }

            float SkyHash(float2 p)
            {
                float3 c = frac(float3(p.xyx) * 0.1031);
                c += dot(c, c.yzx + 33.33);
                return frac((c.x + c.y) * c.z);
            }

            float SkyNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = lerp(SkyHash(i), SkyHash(i + float2(1, 0)), f.x);
                float b = lerp(SkyHash(i + float2(0, 1)), SkyHash(i + float2(1, 1)), f.x);
                return lerp(a, b, f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = normalize(input.direction);
                float3 sunDir = normalize(_SunDirection.xyz);
                float warm = 1.0 - smoothstep(0.06, 0.40, sunDir.y);
                float haze = exp(-max(0.0, view.y) * 5.2);
                float nearSun = saturate(dot(view, sunDir));
                bool hdrMode = (_WeatherCloudHDR > 0.5);

                float3 zenith = hdrMode ? _Zenith.rgb * 1.02 : _Zenith.rgb;
                float3 horizon = hdrMode ? _Horizon.rgb * 1.04 : _Horizon.rgb;
                float horizonBand = exp(-max(0.0, view.y) * 6.5);
                float3 warmHaze = lerp(horizon, _Sun.rgb * (hdrMode ? 1.18 : 1.0), warm * (0.28 + 0.34 * pow(nearSun, 2.0)));
                float3 edge = hdrMode ? lerp(horizon, warmHaze, horizonBand) : lerp(horizon, _Sun.rgb, warm * pow(1.0 - abs(view.y), 6.0) * 0.42);
                float3 color = lerp(zenith, edge, haze);

                // Subtle Mie solar aureole near horizon & sun side
                color += _Sun.rgb * pow(nearSun, 3.5) * (hdrMode ? 0.28 : 0.08) * (0.35 + 0.65 * haze);

                if (_CirrusStrength > 0.001 && view.y > 0.02)
                {
                    float2 skyUV = view.xz / (view.y + 0.16);
                    float drift = _WeatherTime * 0.014;
                    float2 warped = float2(skyUV.x * 0.58 - drift, skyUV.y * 1.65 + drift * 0.25);
                    float n0 = SkyNoise(warped * 1.4);
                    float n1 = SkyNoise(warped * 3.8 + float2(n0 * 2.1, -drift * 1.8));
                    float n2 = SkyNoise(warped * 8.6 + float2(n1 * 1.3, 3.7));
                    float wisps = smoothstep(0.58, 0.87, n0 * 0.42 + n1 * 0.36 + n2 * 0.22);
                    float elevMask = smoothstep(0.02, 0.18, view.y) * (1.0 - smoothstep(0.48, 0.90, view.y));
                    float3 cirrusColor = lerp(horizon * 0.95, _Sun.rgb * (hdrMode ? 1.55 : 1.12) + 0.14, 0.45 + 0.55 * pow(nearSun, 2.0));
                    color = lerp(color, cirrusColor, wisps * elevMask * _CirrusStrength * 0.62);
                }

                float glowGain = hdrMode ? 0.45 : 0.25;
                float discGain = hdrMode ? 1.80 : 0.30;
                color += _Sun.rgb * (pow(nearSun, 12.0) * glowGain + pow(nearSun, 360.0) * discGain);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
