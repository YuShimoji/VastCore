Shader "Vastcore/RegionCoveWater"
{
    Properties
    {
        [HideInInspector] _FixedTime ("Fixed review time", Float) = -1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+. Without this keyword URP takes the sun's strength from per-object
            // light data that Forward+ does not fill, and the sun's share came out as zero in some runs.
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _FixedTime;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 local : TEXCOORD1;
                half3 normal : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                output.clip = TransformWorldToHClip(output.world);
                output.local = input.position.xz;
                output.normal = TransformObjectToWorldNormal(input.normal);
                return output;
            }

            float2 Swell(float2 p, float time, float2 dir, float k, float speed, float amp)
            {
                float phase = dot(p, dir) * k - time * speed;
                return dir * cos(phase) * amp * k;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float time = _FixedTime >= 0.0 ? _FixedTime : _Time.y;
                float2 screen = GetNormalizedScreenSpaceUV(input.clip);
                float3 camera = _WorldSpaceCameraPos;
                float3 toSurface = input.world - camera;
                float eye = -TransformWorldToView(input.world).z;
                float back = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
                float3 bed = camera + toSurface * (back / max(eye, 0.001));
                float column = max(0.0, input.world.y - bed.y);
                float path = max(0.0, back - eye) * length(toSurface) / max(eye, 0.001);
                float far = distance(camera, input.world);
                half3 view = normalize(-toSurface);

                // Swell from the open sea (local -z) plus short chop, faded with distance to avoid shimmer.
                float2 p = input.local;
                float2 warp = float2(VastcoreNoise2D(p * 0.021), VastcoreNoise2D(p.yx * 0.019 + 8.1)) - 0.5;
                float2 slope = 0.0;
                slope += Swell(p + warp * 30.0, time, normalize(float2(0.18, 1.0)), 0.082, 0.9, 0.34);
                slope += Swell(p + warp * 18.0, time, normalize(float2(-0.42, 1.0)), 0.16, 1.25, 0.12);
                slope += Swell(p, time, normalize(float2(0.85, 0.53)), 0.47, 2.1, 0.035);
                slope += Swell(p, time, normalize(float2(-0.7, 0.71)), 0.83, 2.8, 0.018);
                float2 chop = float2(VastcoreNoise2D(p * 1.7 + time * 0.31), VastcoreNoise2D(p * 1.9 - time * 0.27 + 4.0)) - 0.5;
                slope += chop * 0.09 * (1.0 - smoothstep(25.0, 140.0, far));
                slope *= lerp(1.0, 0.35, smoothstep(150.0, 2500.0, far));
                // Waves flatten in very shallow water over the sand.
                slope *= lerp(0.35, 1.0, smoothstep(0.05, 0.9, column));
                half3 n = normalize(input.normal + TransformObjectToWorldDir(float3(-slope.x, 0.0, -slope.y), false));

                float2 offset = mul((float3x3)UNITY_MATRIX_V, n - input.normal).xy * min(0.05, path * 0.012);
                float2 refracted = saturate(screen + offset);
                float refDepth = LinearEyeDepth(SampleSceneDepth(refracted), _ZBufferParams);
                half3 below = SampleSceneColor(refDepth < eye + 0.02 ? screen : refracted);

                // Red goes first, then green: sand under a metre reads turquoise, open water reads navy.
                half3 transmission = exp(-min(path, 80.0) * half3(0.38h, 0.064h, 0.05h));
                half depthTone = smoothstep(1.5h, 14.0h, column);
                half3 scatter = lerp(half3(0.016h, 0.15h, 0.155h), half3(0.004h, 0.03h, 0.068h), depthTone);
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                #else
                    Light sun = GetMainLight();
                #endif
                half daylight = saturate(sun.direction.y * 1.6h + 0.25h) * lerp(0.55h, 1.0h, sun.shadowAttenuation);
                half3 water = below * transmission + (1.0h - transmission) * scatter * (0.3h + 0.55h * daylight);

                half3 reflected = reflect(-view, n);
                reflected.y = abs(reflected.y);
                half3 sky = RegionEvaluateSky(reflected, sun.direction, sun.color);
                half fresnel = 0.02h + 0.98h * pow(1.0h - saturate(dot(n, view)), 5.0h);
                half3 colour = lerp(water, sky * 0.92h, fresnel);
                half roughness = VastcoreSpecularAA(n, 0.06h + 0.08h * smoothstep(80.0, 800.0, far));
                colour += RegionDirectSpecular(n, view, sun.direction, sun.color, sun.shadowAttenuation, roughness, half3(0.02h, 0.02h, 0.02h));

                // Swash: bands of lace foam that run up the beach and wrap the rock bases.
                float2 drift = p * float2(1.9, 2.3);
                half lace = VastcoreNoise2D(drift * 0.9 + float2(time * 0.13, time * 0.31));
                half laceFine = VastcoreNoise2D(drift * 2.7 - float2(time * 0.21, time * 0.07) + 3.3);
                // Lace: thin bright ridges where two noise sheets cross, not solid blobs.
                half lacy = saturate(1.0h - abs(lace - laceFine) * 5.5h) * smoothstep(0.35h, 0.6h, lace);
                half surge = 0.5h + 0.5h * sin(time * 0.62 + p.y * 0.07 + VastcoreNoise2D(p * 0.05) * 6.0);
                half reach = 0.08h + 0.22h * surge;
                half shore = (1.0h - smoothstep(reach * 0.55h, reach, column)) * smoothstep(0.004h, 0.03h, column);
                half edgeLine = (1.0h - smoothstep(0.0h, 0.02h, abs(column - reach * 0.8h))) * 0.9h;
                // Broken water only where the bed is within a few tens of centimetres: the beach edge and rock platforms.
                half breaking = (1.0h - smoothstep(0.15h, 0.7h, column)) * smoothstep(0.62h, 0.9h, laceFine + lace * 0.4h) * 0.5h;
                half foam = saturate(shore * (0.12h + lacy * 1.1h) + edgeLine * (0.4h + lacy) + breaking);
                foam *= 1.0h - smoothstep(180.0, 600.0, far) * 0.7h;
                colour = lerp(colour, half3(0.86h, 0.9h, 0.9h) * lerp(0.62h, 1.06h, sun.shadowAttenuation) * (0.55h + 0.5h * daylight), foam);
                return RegionOutput(RegionApplyAir(colour, input.world), 1.0h);
            }
            ENDHLSL
        }
    }
}
