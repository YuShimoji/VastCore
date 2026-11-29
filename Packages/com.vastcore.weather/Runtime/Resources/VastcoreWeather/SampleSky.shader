Shader "Vastcore/Weather/Sample Sky"
{
    Properties
    {
        _Zenith ("Zenith", Color) = (0.27,0.47,0.67,1)
        _Horizon ("Horizon", Color) = (0.70,0.76,0.81,1)
        _Sun ("Sunlight", Color) = (1,0.80,0.62,1)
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
                float warm = 1.0 - smoothstep(0.08, 0.37, _SunDirection.y);
                float haze = exp(-max(0.0, view.y) * 5.4);
                float nearSun = saturate(dot(view, normalize(_SunDirection.xyz)));
                float3 edge = lerp(_Horizon.rgb, _Sun.rgb, warm * pow(1.0 - abs(view.y), 7.0) * 0.32);
                float3 color = lerp(_Zenith.rgb, edge, haze);

                if (_CirrusStrength > 0.001 && view.y > 0.025)
                {
                    float2 skyUV = view.xz / (view.y + 0.18);
                    float drift = _WeatherTime * 0.012;
                    float2 warped = float2(skyUV.x * 0.55 - drift, skyUV.y * 1.45 + drift * 0.25);
                    float n0 = SkyNoise(warped * 1.2);
                    float n1 = SkyNoise(warped * 3.1 + float2(n0 * 1.8, -drift * 1.6));
                    float n2 = SkyNoise(warped * 7.2 + float2(n1 * 1.1, 3.7));
                    float wisps = smoothstep(0.56, 0.88, n0 * 0.45 + n1 * 0.35 + n2 * 0.20);
                    float elevMask = smoothstep(0.025, 0.20, view.y) * (1.0 - smoothstep(0.52, 0.92, view.y));
                    float3 cirrusColor = lerp(_Horizon.rgb * 0.95, _Sun.rgb * 1.05 + 0.15, 0.45 + 0.55 * pow(nearSun, 2.0));
                    color = lerp(color, cirrusColor, wisps * elevMask * _CirrusStrength * 0.55);
                }

                color += _Sun.rgb * (pow(nearSun, 12.0) * 0.25 + pow(nearSun, 320.0) * 0.30);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
