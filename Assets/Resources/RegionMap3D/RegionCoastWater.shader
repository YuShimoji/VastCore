Shader "Vastcore/RegionCoastWater"
{
    Properties
    {
        [NoScaleOffset] _Shore ("Shore depth and exposure", 2D) = "black" {}
        _Extent ("Terrain span in metres", Float) = 3200
        _WaveStrength ("Shore wave strength", Range(0,1)) = 1
        [HideInInspector] _FixedTime ("Fixed comparison time", Float) = -1
        [HideInInspector] _CoveMode ("Cove sea or retained pool", Float) = 0
        [HideInInspector] _ShoreSpan ("Beach extents in metres", Vector) = (384, 384, 0, 0)
        [NoScaleOffset] _CoveBanks ("Pocket beach bank colors and heights", 2D) = "black" {}
        [HideInInspector] _CoveReflectionStrength ("Pocket beach reflection", Float) = 0
        [HideInInspector] _DuneSwashStrength ("Film and foam on the dune beach", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry+10" }
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            #include "RegionDuneSwash.hlsl"

            TEXTURE2D(_Shore);
            SAMPLER(sampler_Shore);
            TEXTURE2D(_CoveBanks);
            SAMPLER(sampler_CoveBanks);
            CBUFFER_START(UnityPerMaterial)
                float _Extent;
                float _WaveStrength;
                float _FixedTime;
                float _CoveMode;
                float4 _ShoreSpan;
                float _CoveReflectionStrength;
                float _DuneSwashStrength;
            CBUFFER_END

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 grid : TEXCOORD1;
            };

            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(positionOS);
                output.clip = TransformWorldToHClip(output.positionWS);
                float2 span = _CoveMode > 2.5 ? _ShoreSpan.xy : _Extent.xx;
                output.grid = _CoveMode > 0.5 ? positionOS.xz / span + 0.5 : positionOS.xz * float2(1,-1) / _Extent;
                return output;
            }

            float CoastHash(float2 p)
            {
                p = frac(p * float2(0.1031, 0.1099));
                p += dot(p, p.yx + 33.33);
                return frac((p.x + p.y) * p.x);
            }

            float CoastNoise(float2 p)
            {
                float2 cell = floor(p);
                float2 t = frac(p);
                t = t * t * (3.0 - 2.0 * t);
                float a = lerp(CoastHash(cell), CoastHash(cell + float2(1,0)), t.x);
                float b = lerp(CoastHash(cell + float2(0,1)), CoastHash(cell + 1.0), t.x);
                return lerp(a, b, t.y);
            }

            half3 PocketReflection(float3 p, float3 direction, half depth, half outside, bool pool, float3 sunDir, half3 sunColor)
            {
                half3 sky = RegionEvaluateSky(direction, sunDir, sunColor);
                if (pool || outside > 0.001h || depth > 8.8h || direction.y > 0.52) return sky;

                // Trace the reflected direction through the local height field. The nearest bank wins.
                float distance = 148.0;
                [unroll]
                for (int i = 0; i < 5; i++)
                {
                    float3 ray = p + direction * distance;
                    float2 uv = ray.xz / _Extent + 0.5;
                    float2 edge = min(uv, 1.0 - uv);
                    half4 bank = SAMPLE_TEXTURE2D_GRAD(_CoveBanks, sampler_CoveBanks, saturate(uv), float2(0, 0), float2(0, 0));
                    float height = 42.0 * bank.a - 6.0;
                    half hit = smoothstep(-0.65, 1.9, height - ray.y) * smoothstep(0.0, 0.026, min(edge.x, edge.y));
                    half strength = hit * (1.0h - smoothstep(99.0, 156.0, distance)) * 0.64h;
                    half3 rock = lerp(half3(0.073h, 0.057h, 0.048h), bank.rgb * 0.52h, 0.69h);
                    sky = lerp(sky, rock, strength);
                    distance *= 0.61;
                }
                return sky;
            }

            half3 CoveWater(float3 positionWS, half4 bottom, half outside, float time, Light sun, half sunlit)
            {
                bool beach = _CoveMode > 2.5;
                bool pool = _CoveMode > 1.5 && !beach;
                if (pool || outside < 0.003) clip(bottom.a - 0.27h);
                float2 p = positionWS.xz;
                half depth = lerp(bottom.r * 12.75h, 14.0h, outside);
                half exposure = bottom.g * (1.0h - outside);
                half sand = bottom.b * (1.0h - outside);
                float grain = CoastNoise(p * 0.17 + 6.3);
                float swell = p.y * 1.06 + p.x * 0.23 + 5.8 * CoastNoise(p * 0.059) + 1.9 * grain + time * 1.28;
                float cross = dot(p, float2(0.64, -1.46)) + grain * 5.7 - time * 1.79;
                float ripples = dot(p, float2(-3.3, 3.1)) + 4.5 * CoastNoise(p * 0.27) + time * 1.94;
                half detail = 1.0h - smoothstep(0.31h, 1.9h, fwidth(ripples));
                half wave = 1.0h - smoothstep(0.23h, 2.4h, fwidth(swell));
                half agitation = pool ? 0.10h : lerp(0.33h, 0.88h, exposure);
                half3 n = normalize(half3(agitation * (0.033h * cos(cross) * wave + 0.035h * sin(ripples) * detail),
                    1.0h, agitation * (0.063h * cos(swell) * wave + 0.043h * cos(ripples * 0.83) * detail)));
                half3 v = GetWorldSpaceNormalizeViewDir(positionWS);
                half fresnel = (pool ? 0.066h : 0.026h) + 0.69h * pow(1.0h - saturate(dot(n, v)), 4.7h);
                half flecks = 0.81h + 0.22h * CoastNoise(p * 1.7) + 0.15h * sin(cross + sin(swell)) * detail;
                half grit = saturate(CoastNoise(p * 0.85) * 0.65h + CoastNoise(p * 3.35) * 0.35h);
                half mottle = smoothstep(0.21h, 0.76h, grit);
                half3 stone = lerp(half3(0.033h, 0.052h, 0.043h), half3(0.24h, 0.163h, 0.087h), mottle);
                half3 sandBed = lerp(half3(0.29h, 0.22h, 0.13h), half3(0.46h, 0.36h, 0.23h), grit);
                half3 bed = lerp(stone, sandBed, sand) * flecks;
                half3 water = lerp(half3(0.018h, 0.067h, 0.104h), half3(0.055h, 0.221h, 0.225h), exp(-depth * 0.39h));
                half attenuation = pool ? 0.50h : (beach ? 0.70h : 0.76h);
                water = lerp(water, bed, exp(-depth * attenuation) * (pool ? 0.96h : 0.89h));
                half3 envIrradiance = sun.color * (sunlit * max(0.15h, (half)sun.direction.y) * 0.45h)
                    + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h) * 0.75h;
                water *= max(envIrradiance, half3(0.35h, 0.35h, 0.35h));

                float3 direction = reflect(-v, n);
                half3 reflected = RegionEvaluateSky(direction, sun.direction, sun.color);
                if (!beach && _CoveReflectionStrength > 0.0)
                {
                    half3 pocket = PocketReflection(positionWS, direction, depth, outside, pool, sun.direction, sun.color);
                    reflected = lerp(reflected, pocket, _CoveReflectionStrength * (pool ? 0.81h : 0.67h));
                    if (pool) fresnel = lerp(fresnel, max(fresnel, 0.17h), _CoveReflectionStrength);
                }
                water = lerp(water, reflected, fresnel);
                half3 h = normalize(v + sun.direction);
                water += pow(saturate(dot(n, h)), 120.0h) * sun.color * sunlit * (beach ? 0.22h : 0.36h);
                if (!pool)
                {
                    half lace = smoothstep(0.27h, 0.72h, CoastNoise(p * 1.9 + time * 0.35) * 0.60h + grain * 0.40h);
                    half waterEdge = depth + (grain - 0.5h) * 0.085h;
                    half swash = (1.0h - smoothstep(0.055h, 0.15h + exposure * 0.15h, waterEdge)) * lace;
                    half crests = smoothstep(0.68h, 0.97h, 0.5h + 0.36h * sin(swell) + 0.19h * CoastNoise(p * 0.63));
                    if (beach)
                    {
                        if (_DuneSwashStrength > 0.5) swash = DuneSwash(p, -depth, time).y;
                        float breaker = depth * 1.34 - time * 0.31 + 0.30 * CoastNoise(p * 0.063) + 0.15 * grain;
                        float seam = abs(frac(breaker) - 0.5);
                        half edges = smoothstep(0.33h, 0.72h, CoastNoise(p * 2.68) * 0.65h + CoastNoise(p * 0.6) * 0.35h);
                        crests = (1.0h - smoothstep(0.022, 0.098, seam)) * edges;
                    }
                    half breaking = smoothstep(0.1h, 0.55h, depth) * (1.0h - smoothstep(0.66h, 2.0h, depth));
                    half foam = swash * lerp(0.48h, 0.88h, exposure) + crests * breaking * exposure * lace * wave;
                    half3 foamTint = half3(0.74h, 0.81h, 0.82h) * (sun.color * sunlit * 0.35h + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h));
                    water = lerp(water, max(foamTint, half3(0.22h, 0.25h, 0.27h)), saturate(foam));
                }
                return water;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.positionWS.xz;
                half4 bottom = SAMPLE_TEXTURE2D(_Shore, sampler_Shore, input.grid);
                float2 span = _CoveMode > 2.5 ? _ShoreSpan.xy : _Extent.xx;
                float2 distanceOutside = max(max(-input.grid, input.grid - 1.0), 0.0) * span;
                half offshore = saturate(length(distanceOutside) / 90.0);
                float time = _FixedTime >= 0.0 ? _FixedTime : _Time.y;
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(input.positionWS, half3(0, 1, 0), 0.5) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS);
                if (_CoveMode > 0.5)
                    return RegionOutput(RegionApplyAir(CoveWater(input.positionWS, bottom, offshore, time, sun, sunlit), input.positionWS), 1.0);
                half2 bathymetry = bottom.rg;
                half depth = lerp(bathymetry.r * 31.875, 32.0, offshore);
                half exposure = bathymetry.g * (1.0 - offshore);
                float spread = CoastNoise(p * 0.037);
                float swell = dot(p, float2(0.42, 0.31)) + 7.0 * spread - time * 1.1;
                float capillary = dot(p, float2(-1.9, 1.6)) - time * 2.3;
                float ripple = dot(p, float2(0.19, -1.1)) + 3.1 * spread + time * 0.66;
                half fine = 1.0 - smoothstep(0.22, 1.3, max(fwidth(capillary), fwidth(ripple)));
                half broad = 1.0 - smoothstep(0.18, 1.12, fwidth(swell));
                half3 n = normalize(half3(
                    (cos(swell) * 0.025 * broad + sin(capillary) * 0.010 * fine) * _WaveStrength,
                    1.0, (sin(swell) * 0.024 * broad + cos(ripple) * 0.014 * fine) * _WaveStrength));
                half3 v = GetWorldSpaceNormalizeViewDir(input.positionWS);
                half fresnel = 0.022 + 0.72 * pow(saturate(1.0 - dot(n, v)), 4.0);
                half shallow = exp(-depth * 0.19);
                half3 water = lerp(half3(0.015, 0.074, 0.110), half3(0.102, 0.264, 0.238), shallow);
                half3 envIrradiance = sun.color * (sunlit * max(0.15h, (half)sun.direction.y) * 0.45h)
                    + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h) * 0.75h;
                water *= max(envIrradiance, half3(0.35h, 0.35h, 0.35h));
                half3 skyRefl = RegionEvaluateSky(reflect(-v, n), sun.direction, sun.color);
                water = lerp(water, skyRefl, fresnel);
                half3 h = normalize(v + sun.direction);
                water += pow(saturate(dot(n, h)), 110.0) * sun.color * sunlit * 0.40h;

                half wave = 0.38 + 0.32 * sin(swell) + 0.16 * sin(ripple) * fine + 0.24 * CoastNoise(p * 0.33);
                half whitewater = smoothstep(0.62, 0.97, wave) * smoothstep(0.24, 0.72, spread + exposure * 0.26);
                half breaking = smoothstep(0.15, 0.8, depth) * (1.0 - smoothstep(0.9, 3.25, depth));
                half foam = whitewater * breaking * exposure * _WaveStrength * lerp(0.5, 1.0, broad);
                half3 foamTint = half3(0.73, 0.82, 0.8) * (sun.color * sunlit * 0.35h + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h));
                water = lerp(water, max(foamTint, half3(0.22h, 0.25h, 0.27h)), saturate(foam * 1.28));
                return RegionOutput(RegionApplyAir(water, input.positionWS), 1.0);
            }
            ENDHLSL
        }
    }
}
