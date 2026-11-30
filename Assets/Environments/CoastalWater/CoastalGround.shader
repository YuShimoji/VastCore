Shader "Vastcore/Water/Sample Ground"
{
    Properties
    {
        _Surface("Photo Surface", 2D) = "white" {}
        _Turf("Turf", 2D) = "white" {}
        _Rock("Rock Albedo", 2D) = "white" {}
        _RockNormal("Rock Normal (OpenGL)", 2D) = "bump" {}
        _RockRoughness("Rock Roughness", 2D) = "white" {}
        _Gravel("Gravel Albedo", 2D) = "white" {}
        _GravelNormal("Gravel Normal (OpenGL)", 2D) = "bump" {}
        _Kind("Kind", Float) = 0
        _Scale("Metres per Tile", Float) = 2
        [HideInInspector] _Landscape("Seed Offset, Dry Band, Rock, Gravel", Vector) = (0, 12, 0, 0)
        [HideInInspector] _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Tags { "LightMode" = "UniversalForwardOnly" }
            Cull [_Cull]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+; without this keyword the main light can lose its strength (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.vastcore.water/Runtime/Shaders/WaterLighting.hlsl"
            #include "Packages/com.vastcore.water/Runtime/Shaders/ShoreFlow.hlsl"

            TEXTURE2D(_Surface); SAMPLER(sampler_Surface);
            TEXTURE2D(_Turf); SAMPLER(sampler_Turf);
            TEXTURE2D(_Rock); SAMPLER(sampler_Rock);
            TEXTURE2D(_RockNormal);
            TEXTURE2D(_RockRoughness);
            TEXTURE2D(_Gravel); SAMPLER(sampler_Gravel);
            TEXTURE2D(_GravelNormal);
            CBUFFER_START(UnityPerMaterial)
                float4 _CrossSection;
                float4 _Landscape;
                float _Kind;
                float _Scale;
                float4 _Wave;
                float4 _Motion;
                float4 _Bank;
                float4 _Shore;
                float _WaterTime;
                float _WetHold;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 coast : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 local : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float2 coast : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.local = input.positionOS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.coast = input.coast;
                return output;
            }

            float3 SampleTriplanar(TEXTURE2D_PARAM(map, mapSampler), float3 positionWS, float3 normalWS, float metres)
            {
                float3 weights = pow(abs(normalWS), 4.0);
                weights /= max(0.001, dot(weights, float3(1, 1, 1)));
                float3 uv = positionWS / metres;
                return SAMPLE_TEXTURE2D(map, mapSampler, uv.zy).rgb * weights.x
                    + SAMPLE_TEXTURE2D(map, mapSampler, uv.xz).rgb * weights.y
                    + SAMPLE_TEXTURE2D(map, mapSampler, uv.xy).rgb * weights.z;
            }

            float3 SampleRock(float3 positionWS, float3 normalWS, float metres)
            {
                // The RegionMap3D sources are imported as linear data. The photo itself is sRGB.
                float3 slope = float3(positionWS.x, positionWS.y + positionWS.z * 0.09, positionWS.z);
                float3 rock = SRGBToLinear(SampleTriplanar(TEXTURE2D_ARGS(_Rock, sampler_Rock), slope, normalWS, metres));
                float brightness = dot(rock, float3(0.23, 0.63, 0.14));
                return lerp(rock, brightness.xxx, 0.67) * 1.48 + float3(0.022, 0.024, 0.025);
            }

            float3 PerturbNormal(float3 n, float2 detail, float strength)
            {
                float3 axis = abs(n.z) > 0.98 ? float3(1, 0, 0) : float3(0, 0, 1);
                float3 tangent = normalize(cross(n, axis));
                float3 bitangent = cross(tangent, n);
                return normalize(n + (tangent * detail.x + bitangent * detail.y) * strength);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float2 p = input.local.xz;
                float d = input.coast.x;
                float z = input.coast.y;
                float terrainScale = _Scale * lerp(1.0, 4.0, smoothstep(13.0, 90.0, d));
                float broad = WaterNoise(p * 0.12) * 0.65 + WaterNoise(p * 0.42) * 0.35;
                float2 tex = p / terrainScale;
                if (_Kind > 1.5)
                    tex = float2(input.local.z, input.local.y + 0.76 * input.local.x) / _Scale;
                float3 photo = SAMPLE_TEXTURE2D(_Surface, sampler_Surface, tex).rgb;
                float wet = 0.0;
                float trace = _Kind < 1.5 ? ReceivingWetness(d, p, _Wave, _Motion.xy, _Bank, _Shore, _WaterTime, _WetHold) : 0.0;
                trace *= 0.48 + 0.52 * smoothstep(0.20, 0.68, WaterNoise(p * float2(1.25, 1.64)) * 0.65 + broad * 0.35);
                float roughness = 0.6;
                float3 baseColor;
                if (_Kind < 0.5)
                {
                    float3 turf = SampleTriplanar(TEXTURE2D_ARGS(_Turf, sampler_Turf), input.positionWS, n, 3.6);
                    wet = max(trace * 0.86, 1.0 - smoothstep(0.42, 3.8, d + broad * 1.15));
                    float3 sand = photo * lerp(float3(0.41, 0.38, 0.36), float3(0.96, 0.86, 0.72), 1.0 - wet);
                    float inland = d - _Landscape.y;
                    float cover = WaterNoise(float2(d * 0.094 + _Landscape.x, z * 0.052));
                    float brokenEdge = WaterNoise(float2(d * 0.63, z * 0.23 + _Landscape.x));
                    float dryBand = smoothstep(-0.8, 2.6, inland + brokenEdge * 0.8);
                    float bermLine = 1.0 - smoothstep(0.18, 0.95, abs(inland + 1.05 + (cover - 0.5) * 2.1));
                    bermLine *= smoothstep(0.48, 0.74, brokenEdge) * (1.0 - _CrossSection.w);
                    sand *= 1.0 - bermLine * 0.22;
                    float vegetation = smoothstep(0.10, 0.69, cover + broad * 0.23);
                    float land = lerp(smoothstep(1.7, 8.4, inland + cover * 4.0),
                        smoothstep(0.25, 1.42, inland + brokenEdge * 0.58), _CrossSection.w);
                    float strata = WaterNoise(float2(z * 0.093, (input.positionWS.y + z * 0.09) * 1.7));
                    float exposed = smoothstep(0.09, 0.38, 1.0 - n.y + (cover - 0.48) * 0.47 + (strata - 0.5) * 0.13);
                    exposed *= smoothstep(1.1, 3.7, inland);
                    float3 mineral = lerp(float3(0.061, 0.055, 0.049) * (0.63 + photo),
                        SampleRock(input.positionWS, n, 2.0) * (0.74 + 0.50 * strata), _Landscape.z);
                    float2 gravelUV = p / 6.0;
                    float3 gravel = SRGBToLinear(SAMPLE_TEXTURE2D(_Gravel, sampler_Gravel, gravelUV).rgb);
                    gravel = lerp(photo * float3(0.78, 0.71, 0.63), gravel * float3(0.70, 0.68, 0.62), _Landscape.w);
                    float turfGrey = dot(turf, float3(0.27, 0.63, 0.10));
                    turf = lerp(turf, turfGrey.xxx, 0.66);
                    turf *= lerp(float3(0.48, 0.41, 0.29), float3(0.51, 0.56, 0.36), vegetation);
                    turf *= 0.60 + cover * 0.48 + broad * 0.16;
                    float3 ground = lerp(lerp(gravel, turf, land), mineral, exposed);
                    baseColor = lerp(sand * (0.69 + 0.29 * broad), ground, max(dryBand, _CrossSection.w));
                    float near = 1.0 - smoothstep(20.0, 83.0, distance(GetCameraPositionWS(), input.positionWS));
                    float2 gravelNormal = SAMPLE_TEXTURE2D(_GravelNormal, sampler_Gravel, gravelUV).rg * 2.0 - 1.0;
                    float2 rockNormal = SAMPLE_TEXTURE2D(_RockNormal, sampler_Rock, input.positionWS.zy * 0.50).rg * 2.0 - 1.0;
                    n = PerturbNormal(n, gravelNormal, _Landscape.w * (1.0 - land) * near * dryBand * 0.24);
                    n = PerturbNormal(n, rockNormal, _Landscape.z * exposed * near * 0.26);
                }
                else if (_Kind < 1.5)
                {
                    float road = d - _CrossSection.y;
                    float width = _CrossSection.z;
                    float edge = min(abs(road - 0.38), abs(road - width + 0.38));
                    float center = abs(road - width * 0.5);
                    float dash = step(1.8, frac(z / 11.0) * 11.0) * step(frac(z / 11.0) * 11.0, 6.2);
                    float stripe = 1.0 - smoothstep(0.050, 0.11, edge);
                    float lane = (1.0 - smoothstep(0.057, 0.093, center)) * dash;
                    float nearTrack = (road - width * 0.25) * 1.7;
                    float farTrack = (road - width * 0.75) * 1.7;
                    float tire = exp(-nearTrack * nearTrack) + exp(-farTrack * farTrack);
                    float wetPatch = WaterNoise(float2(p.x * 2.4, p.y * 0.39)) * 0.68 + broad * 0.32;
                    wet = saturate(0.19 + wetPatch * 0.52 + tire * 0.12 - smoothstep(0.5, width, road) * 0.13);
                    baseColor = photo * (0.60 + broad * 0.24) * (1.0 - tire * 0.16) * (1.0 - wet * 0.21 - trace * 0.33);
                    float footprint = max(length(ddx(p)), length(ddy(p)));
                    float grit = (WaterNoise(p * 42.0) - 0.5) * (1.0 - smoothstep(0.021, 0.077, footprint));
                    baseColor *= 1.0 + grit * 0.43;
                    baseColor = lerp(baseColor, float3(0.57, 0.51, 0.43), stripe * (0.83 + broad * 0.12));
                    baseColor = lerp(baseColor, float3(0.59, 0.39, 0.095), lane * (0.78 + broad * 0.15));
                }
                else if (_Kind < 2.5)
                {
                    float joint = 1.0 - smoothstep(0.005, 0.028, abs(frac(z / 3.2) - 0.5));
                    wet = (1.0 - smoothstep(0.3, 2.6, input.local.y - _CrossSection.x)) * 0.52 + broad * 0.30;
                    baseColor = photo * lerp(float3(0.46, 0.49, 0.54), float3(1.07, 1.03, 0.93), broad);
                    baseColor *= 1.0 - joint * 0.35;
                    baseColor *= 1.0 - wet * 0.36;
                }
                else if (_Kind < 3.5)
                {
                    float2 rockUV = input.positionWS.zy / _Scale;
                    float3 mineral = SampleRock(input.positionWS, n, _Scale);
                    baseColor = lerp(photo * 0.63, mineral, _Landscape.z) * (0.67 + broad * 0.42);
                    roughness = lerp(0.6, SAMPLE_TEXTURE2D(_RockRoughness, sampler_Rock, rockUV).r, _Landscape.z);
                    float2 rockNormal = SAMPLE_TEXTURE2D(_RockNormal, sampler_Rock, rockUV).rg * 2.0 - 1.0;
                    n = PerturbNormal(n, rockNormal, _Landscape.z * 0.29);
                    wet = (1.0 - smoothstep(0.3, 2.7, input.positionWS.y - _CrossSection.x)) * 0.66;
                    baseColor *= 1.0 - wet * 0.42;
                }
                else if (_Kind < 4.5)
                {
                    float3 blade = SAMPLE_TEXTURE2D(_Surface, sampler_Surface, input.coast).rgb;
                    float patch = WaterNoise(input.positionWS.xz * 0.45 + _Landscape.x);
                    baseColor = lerp(float3(0.068, 0.062, 0.026), float3(0.143, 0.127, 0.058), patch);
                    baseColor *= 0.66 + dot(blade, float3(0.22, 0.61, 0.17)) * 0.80;
                    n = normalize(lerp(n, float3(0, 1, 0), 0.40));
                }
                else
                {
                    float3 gravel = SRGBToLinear(SAMPLE_TEXTURE2D(_Gravel, sampler_Gravel, input.positionWS.xz / _Scale).rgb);
                    baseColor = lerp(photo * 0.59, gravel * 0.63, _Landscape.w) * (0.72 + broad * 0.29);
                }

                bool terrain = _Kind < 0.5 || _Kind > 2.5;
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                float diffuse = saturate(dot(n, sun.direction));
                float localShadow = lerp(0.68, 1.0, sun.shadowAttenuation);
                float3 lighting = terrain ? (0.39 + 0.38 * saturate(n.y) + sun.color * diffuse * 0.42) * localShadow
                    : (0.56 + 0.26 * n.y + sun.color * diffuse * 0.21);
                float3 color = baseColor * lighting;
                float glancing = pow(1.0 - saturate(dot(n, view)), 4.0);
                float3 reflection = reflect(-view, n);
                bool paving = _Kind > 0.5 && _Kind < 1.5;
                float reflectivity = wet * glancing * (paving ? 0.25 : 0.13);
                if (_Kind > 2.5 && _Kind < 3.5) reflectivity *= 1.22 - roughness * 0.43;
                reflectivity += trace * pow(1.0 - saturate(dot(n, view)), 2.2) * (paving ? 0.71 : 0.24);
                color = lerp(color, WaterSky(reflection) * (0.59 + trace * 0.16), saturate(reflectivity));
                float3 fogged = WaterDistanceFog(color, input.positionWS);
                float distanceToGround = distance(GetCameraPositionWS(), input.positionWS);
                float coastalHaze = smoothstep(75.0, 330.0, distanceToGround) * 0.18;
                return half4(terrain ? lerp(fogged, float3(0.33, 0.40, 0.45), coastalHaze) : fogged, 1.0);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode" = "ShadowCaster" }
            Cull [_Cull]
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            float3 _LightDirection;

            float4 ShadowVert(float3 positionOS : POSITION, float3 normalOS : NORMAL) : SV_POSITION
            {
                float3 positionWS = TransformObjectToWorld(positionOS);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);
                float4 clipPosition = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection));
                #if UNITY_REVERSED_Z
                clipPosition.z = min(clipPosition.z, clipPosition.w * UNITY_NEAR_CLIP_VALUE);
                #else
                clipPosition.z = max(clipPosition.z, clipPosition.w * UNITY_NEAR_CLIP_VALUE);
                #endif
                return clipPosition;
            }

            half4 ShadowFrag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
