Shader "Vastcore/RegionCloudSky"
{
    Properties
    {
        [NoScaleOffset] _LowClouds("Low Clouds", 2D) = "black" {}
        [NoScaleOffset] _HighClouds("High Clouds", 2D) = "black" {}
        [NoScaleOffset] _LowFlow("Low Cloud Flow", 2D) = "black" {}
        [NoScaleOffset] _HighFlow("High Cloud Flow", 2D) = "black" {}
        _MapTransform("Map Origin and Scale", Vector) = (0, 1, 0, 0)
        _SunDirection("Sun Direction", Vector) = (-0.55, 0.62, -0.55, 0)
        _ZenithColor("Zenith", Color) = (0.22, 0.43, 0.68, 1)
        _HorizonColor("Horizon", Color) = (0.72, 0.78, 0.82, 1)
        _CloudHeights("Low Base, Thickness, High Altitude, Fade Distance", Vector) = (1450, 1050, 6500, 32000)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_LowClouds);
            SAMPLER(sampler_LowClouds);
            TEXTURE2D(_HighClouds);
            SAMPLER(sampler_HighClouds);
            TEXTURE2D(_LowFlow);
            SAMPLER(sampler_LowFlow);
            TEXTURE2D(_HighFlow);
            SAMPLER(sampler_HighFlow);

            CBUFFER_START(UnityPerMaterial)
                float4 _MapTransform;
                float4 _SunDirection;
                half4 _ZenithColor;
                half4 _HorizonColor;
                float4 _CloudHeights;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 ray : TEXCOORD0;
            };

            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(positionOS);
                output.ray = TransformObjectToWorldDir(positionOS, false);
                return output;
            }

            float2 MapUV(float2 world)
            {
                return _MapTransform.xy + world * _MapTransform.zw;
            }

            // RegionCloudLayer splits the 32x32 flow grid across the diagonal from top left to bottom right.
            float3 Flow(TEXTURE2D_PARAM(textureMap, textureSampler), float2 uv)
            {
                float2 cell = clamp(saturate(uv) * 32.0, 0.0, 31.99999);
                float2 corner = (floor(cell) + 0.5) / 33.0;
                float2 within = frac(cell);
                const float stepSize = 1.0 / 33.0;
                bool lower = within.x + within.y <= 1.0;
                float2 diagonal = lower ? float2(0, 0) : float2(stepSize, stepSize);
                float3 d = SAMPLE_TEXTURE2D_LOD(textureMap, textureSampler, corner + diagonal, 0).rgb;
                float3 east = SAMPLE_TEXTURE2D_LOD(textureMap, textureSampler, corner + float2(stepSize, 0), 0).rgb;
                float3 north = SAMPLE_TEXTURE2D_LOD(textureMap, textureSampler, corner + float2(0, stepSize), 0).rgb;
                float2 blend = lower ? within : 1.0 - within.yx;
                return d * (1.0 - blend.x - blend.y) + east * blend.x + north * blend.y;
            }

            float RangeFade(float distanceToCloud)
            {
                return 1.0 - smoothstep(_CloudHeights.w, 1.65 * _CloudHeights.w, distanceToCloud);
            }

            float CloudGrain(float2 p)
            {
                float2 cell = floor(p);
                float2 t = frac(p);
                t = t * t * (3.0 - 2.0 * t);
                float4 seed = dot(cell, float2(123.34, 173.19)) + float4(0.0, 123.34, 173.19, 296.53);
                float4 grain = frac(sin(seed) * 43758.5453);
                return lerp(lerp(grain.x, grain.y, t.x), lerp(grain.z, grain.w, t.x), t.y);
            }

            half3 HighClouds(float3 eye, float3 ray, float inverseY, half3 sky)
            {
                float distanceToCloud = (_CloudHeights.z - eye.y) * inverseY;
                if (distanceToCloud <= 0 || distanceToCloud >= 1.65 * _CloudHeights.w) return sky;
                float2 mapUV = MapUV(eye.xz + distanceToCloud * ray.xz);
                float3 flow = Flow(TEXTURE2D_ARGS(_HighFlow, sampler_HighFlow), mapUV);
                float cloud = SAMPLE_TEXTURE2D_LOD(_HighClouds, sampler_HighClouds, mapUV - flow.xy, 0).a;
                half opacity = saturate(cloud * flow.z * RangeFade(distanceToCloud) * 0.78);
                return lerp(sky, half3(0.91, 0.93, 0.95), opacity);
            }

            half3 LowClouds(float3 eye, float3 ray, float inverseY, half3 sky)
            {
                float baseHit = (_CloudHeights.x - eye.y) * inverseY;
                float topHit = (_CloudHeights.x + _CloudHeights.y - eye.y) * inverseY;
                float entry = max(0.0, min(baseHit, topHit));
                float exit = min(max(baseHit, topHit), 1.65 * _CloudHeights.w);
                if (exit <= entry) return sky;
                float middle = (entry + exit) * 0.5;
                float2 centerUV = MapUV(eye.xz + middle * ray.xz);
                float3 flow = Flow(TEXTURE2D_ARGS(_LowFlow, sampler_LowFlow), centerUV);
                float transmittance = 1.0;
                float3 light = 0.0;
                float stepLength = (exit - entry) / 5.0;
                float2 toSun = _SunDirection.xz * _MapTransform.zw * 700.0;
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float distanceToSample = entry + (i + 0.5) * stepLength;
                    float3 position = eye + distanceToSample * ray;
                    float2 coverUV = MapUV(position.xz) - flow.xy;
                    float column = SAMPLE_TEXTURE2D_LOD(_LowClouds, sampler_LowClouds, coverUV, 0).a * flow.z;
                    float level = saturate((position.y - _CloudHeights.x) / _CloudHeights.y);
                    float profile = smoothstep(0.0, 0.12, level) * (1.0 - smoothstep(0.25, 1.0, level));
                    // Taper thin edges upward. The source map remains the horizontal support of the volume.
                    float2 weatherMeters = frac(coverUV) / abs(_MapTransform.zw);
                    float2 grainPosition = (weatherMeters + position.y * float2(0.77, 0.52)) / 245.0;
                    float grain = CloudGrain(grainPosition) * 0.72 + CloudGrain(grainPosition * 2.81 + 17.2) * 0.28;
                    float edgeErosion = (1.0 - grain) * 0.17 * (1.0 - smoothstep(0.32, 0.82, column));
                    float density = saturate((column - 0.26 * level - edgeErosion) * 1.35) * profile;
                    float opacity = 1.0 - exp(-density * min(stepLength, 1800.0) * 0.004);
                    float sunSide = SAMPLE_TEXTURE2D_LOD(_LowClouds, sampler_LowClouds, coverUV + toSun, 0).a;
                    float sunDepth = sunSide * (1.0 - level);
                    float sunlit = saturate(0.42 + (column - sunSide) * 1.9 + level * 0.7
                        - 0.36 * sunDepth + (grain - 0.5) * 0.18);
                    float3 tone = lerp(float3(0.62, 0.67, 0.74), float3(1.0, 0.98, 0.94), sunlit);
                    light += transmittance * opacity * tone;
                    transmittance *= 1.0 - opacity;
                }
                return lerp(sky, sky * transmittance + light, RangeFade(entry));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 ray = normalize(input.ray);
                float daylight = pow(saturate(ray.y), 0.42);
                half3 sky = lerp(_HorizonColor.rgb, _ZenithColor.rgb, daylight);
                float towardSun = saturate(dot(ray, normalize(_SunDirection.xyz)));
                sky += half3(0.16, 0.12, 0.075) * pow(towardSun, 16.0) * saturate(ray.y * 10.0);
                if (abs(ray.y) < 0.0001) return half4(sky, 1.0);
                float inverseY = rcp(ray.y);
                float3 eye = _WorldSpaceCameraPos;
                if (eye.y > _CloudHeights.z && ray.y < 0)
                {
                    sky = LowClouds(eye, ray, inverseY, sky);
                    sky = HighClouds(eye, ray, inverseY, sky);
                }
                else
                {
                    sky = HighClouds(eye, ray, inverseY, sky);
                    sky = LowClouds(eye, ray, inverseY, sky);
                }
                return half4(sky, 1.0);
            }
            ENDHLSL
        }
    }
}
