Shader "Vastcore/Weather/Sample Surface"
{
    Properties
    {
        _Horizon ("Horizon", Color) = (0.67,0.72,0.77,1)
        _Sun ("Sunlight", Color) = (1,0.89,0.73,1)
        _SunDirection ("Sun direction", Vector) = (-0.7,0.35,0.6,0)
        _DistantHaze ("Haze per metre", Float) = 0.000018
        _SurfaceKind ("Surface kind", Float) = 0
        _Wetness ("Wetness", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            float4 _Horizon;
            float4 _Sun;
            float4 _SunDirection;
            float _DistantHaze;
            float _SurfaceKind;
            float _Wetness;
        CBUFFER_END
        float _WeatherTime;
        ENDHLSL

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half3 color : COLOR;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color.rgb;
                return output;
            }

            float Hash(float2 uv)
            {
                float3 cell = frac(float3(uv.xyx) * 0.1031);
                cell += dot(cell, cell.yzx + 33.33);
                return frac((cell.x + cell.y) * cell.z);
            }

            float Grain(float2 uv)
            {
                float2 baseCell = floor(uv);
                float2 blend = smoothstep(0.0, 1.0, frac(uv));
                float a = lerp(Hash(baseCell), Hash(baseCell + float2(1, 0)), blend.x);
                float b = lerp(Hash(baseCell + float2(0, 1)), Hash(baseCell + 1.0), blend.x);
                return lerp(a, b, blend.y) - 0.5;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 worldPosition = input.positionWS;
                float3 normal = normalize(input.normalWS);
                float3 view = GetCameraPositionWS() - worldPosition;
                float distanceToEye = length(view);
                view /= max(distanceToEye, 0.001);
                float sun = saturate(dot(normal, _SunDirection.xyz));
                float3 light = lerp(float3(0.56, 0.68, 0.86), _Sun.rgb * 1.21 + 0.24, sun);
                float stripe = sin(worldPosition.x * 0.112 + worldPosition.z * 0.173)
                    * sin(worldPosition.z * 0.095 - worldPosition.x * 0.074);
                float nearbyGrain = Grain(worldPosition.xz * 38.0) * (1.0 - smoothstep(5.0, 19.0, distanceToEye));
                float blotches = Grain(worldPosition.xz * 0.74) * (1.0 - smoothstep(37.0, 100.0, distanceToEye));
                float3 color = input.color * light * (0.99 + stripe * 0.055 + nearbyGrain * 0.19 + blotches * 0.12);
                if (_SurfaceKind > 1.5)
                {
                    float grazing = pow(1.0 - saturate(view.y), 5.1) * (0.09 + stripe * 0.015) * _Wetness;
                    color = color * (1.0 - _Wetness * 0.43) + grazing * _Horizon.rgb;
                }
                else if (_SurfaceKind > 0.5)
                {
                    float t = _WeatherTime * 0.45;
                    float2 pA = worldPosition.xz * 0.045 + float2(-t * 0.32, t * 0.21);
                    float2 pB = float2(worldPosition.x * 0.13 + worldPosition.z * 0.09, worldPosition.z * 0.15 - worldPosition.x * 0.07) + float2(t * 0.48, -t * 0.35);
                    float2 pC = worldPosition.xz * 0.36 + float2(-t * 0.62, -t * 0.44);
                    float g0 = Grain(pA);
                    float g1 = Grain(pB);
                    float g2 = Grain(pC);
                    float wave = g0 * 0.55 + g1 * 0.30 + g2 * 0.15;
                    float eps = 0.25;
                    float gx = (Grain(pA + float2(eps, 0)) - g0) * 0.55 + (Grain(pB + float2(eps, 0)) - g1) * 0.30;
                    float gz = (Grain(pA + float2(0, eps)) - g0) * 0.55 + (Grain(pB + float2(0, eps)) - g1) * 0.30;
                    float attenuation = 1.0 - smoothstep(120.0, 3200.0, distanceToEye);
                    float3 waveNormal = normalize(float3(-gx * 0.42 * attenuation, 1.0, -gz * 0.42 * attenuation));
                    float ndv = saturate(dot(waveNormal, view));
                    float fresnel = pow(1.0 - ndv, 4.8);
                    float sunGlint = pow(saturate(dot(reflect(-view, waveNormal), _SunDirection.xyz)), 180.0);
                    float3 deepWater = input.color * lerp(0.76, 1.06, 0.5 + wave * attenuation);
                    float stormShadow = 1.0 - 0.26 * smoothstep(16000.0, 34000.0, worldPosition.z);
                    deepWater *= stormShadow;
                    float3 skyRefl = lerp(_Horizon.rgb * 0.74, float3(0.26, 0.42, 0.62), saturate(ndv * 0.55));
                    color = lerp(deepWater, skyRefl, fresnel * 0.72) + _Sun.rgb * sunGlint * 0.50;
                }
                float air = exp(-distanceToEye * _DistantHaze);
                return half4(lerp(_Horizon.rgb, color, air), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Tags { "LightMode"="DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex DepthVertex
            #pragma fragment DepthFragment

            float4 DepthVertex(float4 positionOS : POSITION) : SV_POSITION
            {
                return TransformObjectToHClip(positionOS.xyz);
            }

            half DepthFragment(float4 positionCS : SV_POSITION) : SV_Target
            {
                return positionCS.z;
            }
            ENDHLSL
        }
    }
}
