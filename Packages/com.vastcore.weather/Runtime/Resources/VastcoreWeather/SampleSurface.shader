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
        float _WeatherCloudHDR;
        float4 _WeatherCloudShadow;
        float _WeatherCloudShadowStrength;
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

            float FbmRidge(float2 uv)
            {
                float a = abs(Grain(uv) * 2.0);
                float b = abs(Grain(uv * 2.13 + 4.7) * 2.0);
                float c = abs(Grain(uv * 4.71 + 9.2) * 2.0);
                return 1.0 - (a * 0.55 + b * 0.30 + c * 0.15);
            }

            float StormShadowAt(float2 worldXZ)
            {
                if (_WeatherCloudShadowStrength <= 0.001)
                    return 1.0;
                float2 rel = (worldXZ - _WeatherCloudShadow.xy) / max(_WeatherCloudShadow.zw, float2(100.0, 100.0));
                float dist = length(rel);
                float shadow = 1.0 - smoothstep(0.32, 1.15, dist);
                return lerp(1.0, 0.14, shadow * _WeatherCloudShadowStrength);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 worldPosition = input.positionWS;
                float3 normal = normalize(input.normalWS);
                float3 view = GetCameraPositionWS() - worldPosition;
                float distanceToEye = length(view);
                view /= max(distanceToEye, 0.001);
                bool hdrMode = (_WeatherCloudHDR > 0.5);
                float3 sunDir = normalize(_SunDirection.xyz);
                float stripe = sin(worldPosition.x * 0.112 + worldPosition.z * 0.173)
                    * sin(worldPosition.z * 0.095 - worldPosition.x * 0.074);
                float3 color;

                if (_SurfaceKind > 1.5)
                {
                    float sun = saturate(dot(normal, sunDir));
                    float3 light = lerp(float3(0.56, 0.68, 0.86), _Sun.rgb * 1.21 + 0.24, sun);
                    float nearbyGrain = Grain(worldPosition.xz * 38.0) * (1.0 - smoothstep(5.0, 19.0, distanceToEye));
                    float blotches = Grain(worldPosition.xz * 0.74) * (1.0 - smoothstep(37.0, 100.0, distanceToEye));
                    color = input.color * light * (0.99 + stripe * 0.055 + nearbyGrain * 0.19 + blotches * 0.12);
                    float grazing = pow(1.0 - saturate(view.y), 5.1) * (0.09 + stripe * 0.015) * _Wetness;
                    color = color * (1.0 - _Wetness * 0.43) + grazing * _Horizon.rgb;
                    float air = exp(-distanceToEye * _DistantHaze);
                    return half4(lerp(_Horizon.rgb, color, air), 1.0);
                }
                else if (_SurfaceKind > 0.5)
                {
                    float t = _WeatherTime * 0.55;
                    float2 pA = worldPosition.xz * 0.048 + float2(-t * 0.35, t * 0.22);
                    float2 pB = float2(worldPosition.x * 0.14 + worldPosition.z * 0.10, worldPosition.z * 0.16 - worldPosition.x * 0.08) + float2(t * 0.52, -t * 0.38);
                    float2 pC = worldPosition.xz * 0.42 + float2(-t * 0.74, -t * 0.52);
                    float2 pD = float2(worldPosition.x * 0.85 - worldPosition.z * 0.62, worldPosition.z * 0.82 + worldPosition.x * 0.54) + float2(t * 0.95, t * 0.60);
                    float g0 = Grain(pA);
                    float g1 = Grain(pB);
                    float g2 = Grain(pC);
                    float g3 = Grain(pD);
                    float wave = g0 * 0.45 + g1 * 0.28 + g2 * 0.17 + g3 * 0.10;
                    float eps = 0.22;
                    float gx = (Grain(pA + float2(eps, 0)) - g0) * 0.45 + (Grain(pB + float2(eps, 0)) - g1) * 0.28 + (Grain(pC + float2(eps, 0)) - g2) * 0.17;
                    float gz = (Grain(pA + float2(0, eps)) - g0) * 0.45 + (Grain(pB + float2(0, eps)) - g1) * 0.28 + (Grain(pC + float2(0, eps)) - g2) * 0.17;
                    float attenuation = hdrMode ? (1.0 - smoothstep(220.0, 9500.0, distanceToEye)) : (1.0 - smoothstep(140.0, 4800.0, distanceToEye));
                    float slopeScale = hdrMode ? 0.78 : 0.42;
                    float3 waveNormal = normalize(float3(-gx * slopeScale * attenuation, 1.0, -gz * slopeScale * attenuation));
                    float ndv = saturate(dot(waveNormal, view));
                    float fresnel = hdrMode ? (0.02 + 0.70 * pow(1.0 - ndv, 5.2)) : (0.02 + 0.98 * pow(1.0 - ndv, 4.8));
                    float sunGlint = pow(saturate(dot(reflect(-view, waveNormal), sunDir)), hdrMode ? 180.0 : 180.0);
                    float broadGlint = pow(saturate(dot(reflect(-view, waveNormal), sunDir)), 24.0);
                    float stormShadow = StormShadowAt(worldPosition.xz);

                    float3 deepWater = input.color * (hdrMode ? lerp(0.58, 1.08, 0.5 + wave * attenuation) : lerp(0.85, 1.45, 0.5 + wave * attenuation));
                    deepWater *= lerp(0.50, 1.0, stormShadow);
                    float3 skyBase = hdrMode ? float3(0.045, 0.085, 0.135) : float3(0.09, 0.24, 0.48);
                    float3 skyRefl = lerp(skyBase, _Horizon.rgb * (hdrMode ? 0.82 : 0.95), pow(1.0 - ndv, hdrMode ? 1.8 : 1.5));
                    skyRefl *= lerp(0.48, 1.0, stormShadow);
                    float glintGain = hdrMode ? 2.8 : 0.50;
                    float broadGain = hdrMode ? 0.28 : 0.0;
                    color = lerp(deepWater, skyRefl, fresnel * (hdrMode ? 0.74 : 0.88)) + _Sun.rgb * (sunGlint * glintGain + broadGlint * broadGain) * stormShadow;
                }
                else
                {
                    if (hdrMode)
                    {
                        float2 rockUV = worldPosition.xz * 0.0022;
                        float r0 = FbmRidge(rockUV);
                        float eps = 0.08;
                        float rx = FbmRidge(rockUV + float2(eps, 0)) - r0;
                        float rz = FbmRidge(rockUV + float2(0, eps)) - r0;
                        float3 microNormal = normalize(normal + float3(-rx * 1.45, 0.0, -rz * 1.45));
                        float sun = saturate(dot(microNormal, sunDir));
                        float shadowMask = StormShadowAt(worldPosition.xz);
                        float slope = 1.0 - saturate(microNormal.y);
                        float rockFactor = smoothstep(0.14, 0.46, slope + (r0 - 0.5) * 0.24);
                        float3 cliffColor = float3(0.075, 0.082, 0.088);
                        float3 albedo = lerp(input.color * lerp(0.85, 1.28, r0), cliffColor, rockFactor);
                        float cavity = lerp(0.65, 1.15, r0);
                        float3 ambient = lerp(float3(0.075, 0.095, 0.125), float3(0.13, 0.16, 0.20), saturate(microNormal.y * 0.5 + 0.5)) * cavity;
                        float3 direct = _Sun.rgb * (2.75 * sun * shadowMask);
                        color = albedo * (ambient + direct);
                    }
                    else
                    {
                        float sun = saturate(dot(normal, sunDir));
                        float3 light = lerp(float3(0.56, 0.68, 0.86), _Sun.rgb * 1.21 + 0.24, sun);
                        float nearbyGrain = Grain(worldPosition.xz * 38.0) * (1.0 - smoothstep(5.0, 19.0, distanceToEye));
                        float blotches = Grain(worldPosition.xz * 0.74) * (1.0 - smoothstep(37.0, 100.0, distanceToEye));
                        color = input.color * light * (0.99 + stripe * 0.055 + nearbyGrain * 0.19 + blotches * 0.12);
                    }
                }

                float altFactor = hdrMode ? exp(-max(0.0, worldPosition.y) / 1800.0) : 1.0;
                float air = exp(-distanceToEye * _DistantHaze * lerp(0.32, 1.0, altFactor));
                float3 hazeTarget = hdrMode ? _Horizon.rgb * 0.92 : _Horizon.rgb;
                return half4(lerp(hazeTarget, color, air), 1.0);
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
