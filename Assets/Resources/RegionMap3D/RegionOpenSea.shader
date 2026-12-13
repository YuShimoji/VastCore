Shader "Vastcore/RegionOpenSea"
{
    // 地域探索の海。カメラに付いて動く同心の格子を海面の高さ 0 に置き、陸の地形が手前を隠す。
    // 近くだけ波で頂点を動かし（外側の粗い格子との継ぎ目を出さない）、遠くは法線だけの波にする。
    // 浅瀬の透けは深度差から、岸の泡は海底の勾配と近くの陸地から求める。
    Properties
    {
        [HideInInspector] _FixedTime ("Fixed review time", Float) = -1
        _SwellHeight ("Swell amplitude (m)", Range(0, 2)) = 0.55
        _SwellLength ("Swell wavelength (m)", Range(8, 120)) = 46
        _SwellHeading ("Swell heading (rad, from east)", Float) = 0.6
        _DisplaceRange ("Displaced radius around the camera (m)", Float) = 190
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent-10" }
        Pass
        {
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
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
                float _SwellHeight;
                float _SwellLength;
                float _SwellHeading;
                float _DisplaceRange;
            CBUFFER_END

            // Local origin in region metres, wrapped (east, north). Set globally by RegionWaterView.
            float4 _RegionWaterOrigin;

            #define SEA_WAVES 6
            static const float SeaSpread[SEA_WAVES] = { 0.0, 0.31, -0.42, 0.67, -0.83, 1.12 };
            static const float SeaScale[SEA_WAVES] = { 1.0, 0.71, 0.53, 0.37, 0.27, 0.19 };
            static const float SeaWeight[SEA_WAVES] = { 0.52, 0.30, 0.22, 0.13, 0.09, 0.06 };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 sea : TEXCOORD1;   // region-anchored position for the wave pattern (m)
                half swellHeight : TEXCOORD2;
            };

            float SeaTime() { return _FixedTime >= 0.0 ? _FixedTime : _Time.y; }

            // One wave of the directional set: heading spread around the swell and wavelength spread by a fixed ratio,
            // so neighbouring crests differ in length and direction instead of forming one sheet.
            void SeaWave(int i, out float2 dir, out float k, out float amp, out float omega)
            {
                float heading = _SwellHeading + SeaSpread[i];
                dir = float2(cos(heading), sin(heading));
                float wavelength = max(2.0, _SwellLength * SeaScale[i]);
                k = 6.2831853 / wavelength;
                omega = sqrt(9.81 * k);
                amp = _SwellHeight * SeaWeight[i];
            }

            float3 SeaDisplace(float2 p, float time, float fade, out float height)
            {
                float3 move = 0;
                [unroll]
                for (int i = 0; i < SEA_WAVES; i++)
                {
                    float2 dir; float k, amp, omega;
                    SeaWave(i, dir, k, amp, omega);
                    float phase = k * dot(dir, p) - omega * time + i * 1.913;
                    float steep = 0.55 / (k * SEA_WAVES * max(amp, 1e-4));
                    float q = min(steep, 1.0) * amp;
                    float s, c;
                    sincos(phase, s, c);
                    move.xz -= dir * q * s;
                    move.y += amp * c;
                }
                height = move.y;
                return move * fade;
            }

            Varyings Vert(float3 positionOS : POSITION)
            {
                Varyings output;
                float3 world = TransformObjectToWorld(positionOS);
                float2 sea = world.xz + _RegionWaterOrigin.xy;
                float distance = length(world.xz - _WorldSpaceCameraPos.xz);
                float fade = 1.0 - smoothstep(_DisplaceRange * 0.55, _DisplaceRange, distance);
                float height;
                float3 move = SeaDisplace(sea, SeaTime(), fade, height);
                // The pattern's axes are east and north, the same as Unity's X and Z.
                world += move;
                output.world = world;
                output.sea = sea;
                output.swellHeight = (half)(height * fade);
                output.clip = TransformWorldToHClip(world);
                return output;
            }

            half3 SeaNormal(float2 p, float time, float pixelMetres)
            {
                float2 slope = 0;
                [unroll]
                for (int i = 0; i < SEA_WAVES; i++)
                {
                    float2 dir; float k, amp, omega;
                    SeaWave(i, dir, k, amp, omega);
                    float phase = k * dot(dir, p) - omega * time + i * 1.913;
                    // A wave shorter than about four pixels only adds shimmer.
                    float keep = 1.0 - smoothstep(0.35, 1.0, pixelMetres * k * 0.6);
                    slope += dir * (-amp * k * sin(phase)) * keep;
                }
                // Wind ripples: short, faster waves in several directions.
                float2 r1 = float2(dot(p, float2(1.37, 0.52)), dot(p, float2(-0.61, 1.49)));
                float2 r2 = float2(dot(p, float2(3.71, -2.13)), dot(p, float2(2.89, 3.37)));
                float n1 = VastcoreNoise2D(p * 0.083 + time * 0.021);
                half fine = 1.0h - smoothstep(0.08h, 0.45h, (half)pixelMetres);
                half mid = 1.0h - smoothstep(0.30h, 1.60h, (half)pixelMetres);
                slope += float2(cos(r1.x - time * 1.9 + n1 * 4.0), cos(r1.y - time * 2.3)) * 0.055 * mid;
                slope += float2(cos(r2.x - time * 3.4), cos(r2.y - time * 3.9 + n1 * 6.0)) * 0.028 * fine;
                return normalize(half3(-slope.x, 1.0h, -slope.y));
            }

            float3 SeaBedPosition(float2 screen, float rawDepth, out float valid)
            {
                #if UNITY_REVERSED_Z
                    valid = step(1e-7, rawDepth);
                #else
                    valid = 1.0 - step(0.9999999, rawDepth);
                    rawDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
                #endif
                return ComputeWorldSpacePosition(screen, rawDepth, UNITY_MATRIX_I_VP);
            }

            // A foam fragment on a flat shelf needs nearby emerged terrain to count as shore.
            // Check the reconstructed point in metres to reject silhouettes across the water.
            float DryShoreSample(float2 positionXZ, float probeTolerance)
            {
                float4 clipPosition = TransformWorldToHClip(float3(positionXZ.x, 0.0, positionXZ.y));
                if (clipPosition.w < 0.15) return 0.0;
                float4 screen = ComputeScreenPos(clipPosition);
                float2 uv = screen.xy / screen.w;
                if (any(uv <= 0.001) || any(uv >= 0.999)) return 0.0;
                float valid;
                float3 raisedBed = SeaBedPosition(uv, SampleSceneDepth(uv), valid);
                float nearby = 1.0 - smoothstep(probeTolerance * 0.65, probeTolerance, distance(raisedBed.xz, positionXZ));
                return valid * nearby * smoothstep(0.018, 0.13, raisedBed.y);
            }

            float DryShoreSupport(float2 surfaceXZ, float radius, float pixelMetres)
            {
                // Four axis pairs keep the search approximately circular instead of following the terrain grid.
                float width = 1.65 + min(2.4, pixelMetres);
                float diagonal = radius * 0.70710678;
                float2 a = float2(radius, 0);
                float2 b = float2(0, radius);
                float2 c = float2(diagonal, diagonal);
                float2 d = float2(diagonal, -diagonal);
                float support = max(DryShoreSample(surfaceXZ + a, width), DryShoreSample(surfaceXZ - a, width));
                support = max(support, max(DryShoreSample(surfaceXZ + b, width), DryShoreSample(surfaceXZ - b, width)));
                support = max(support, max(DryShoreSample(surfaceXZ + c, width), DryShoreSample(surfaceXZ - c, width)));
                support = max(support, max(DryShoreSample(surfaceXZ + d, width), DryShoreSample(surfaceXZ - d, width)));
                return support;
            }

            half SeaShoreFoam(float3 bed, float valid, float3 surface, float2 p, float time, float pixelMetres)
            {
                // The local bed slope gives a distance estimate where the opaque bed slopes through sea level.
                float2 x = ddx(bed.xz);
                float2 y = ddy(bed.xz);
                float hx = ddx(bed.y);
                float hy = ddy(bed.y);
                float det = x.x * y.y - x.y * y.x;
                float2 rise = float2(hx * y.y - hy * x.y, x.x * hy - y.x * hx);
                float slope = length(rise) / max(abs(det), 1e-5);
                float rest = -bed.y;
                float across = max(0.0, rest) / max(0.001, slope);
                float slopeConfidence = step(1e-5, abs(det)) * smoothstep(0.003, 0.014, slope)
                    * (1.0 - smoothstep(0.75, 2.0, slope));
                [branch]
                if (valid < 0.5 || rest < -0.24 || rest > 0.55 || pixelMetres > 5.0) return 0.0h;

                float2 direction; float waveK, waveAmp, waveRate;
                SeaWave(0, direction, waveK, waveAmp, waveRate);
                float phase = waveK * dot(direction, p) - waveRate * time;
                float crest = cos(phase) * 0.5 + 0.5;
                float width = lerp(0.75, 2.85, crest * crest);
                float footprint = min(1.3, max(0.10, pixelMetres * 0.55));
                float waterSide = (1.0 - smoothstep(0.26, 0.55, rest)) * smoothstep(-0.24, 0.015, rest);
                float slopeEdge = slopeConfidence * waterSide * (1.0 - smoothstep(width * 0.33, width + footprint, across));

                // A zero-height shelf gives no trustworthy slope. Search only the immediate contact zone.
                // Keep its radius in metres and independent of phase to prevent detached blooms on the shelf.
                float flatEdge = 0.0;
                [branch]
                if (abs(rest) < 0.20 && slopeConfidence < 0.80)
                {
                    flatEdge = DryShoreSupport(surface.xz, 3.25, pixelMetres)
                        * (1.0 - smoothstep(0.04, 0.20, abs(rest)));
                }

                float broad = VastcoreNoise2D(p * 0.26 + float2(time * 0.09, 0.0));
                float lace = VastcoreNoise2D((p - direction * time * 0.38) * 1.42);
                lace = lerp(lace, 0.5, smoothstep(0.25, 1.25, pixelMetres));
                float brokenLace = 0.20 + 0.80 * smoothstep(0.36, 0.69, 0.57 * broad + 0.43 * lace);
                return (half)(max(slopeEdge * 0.82, flatEdge * 0.62) * brokenLace * lerp(0.32, 1.0, crest)
                    * (1.0 - smoothstep(2.8, 5.0, pixelMetres)));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float time = SeaTime();
                float2 screen = GetNormalizedScreenSpaceUV(input.clip);
                float eye = -TransformWorldToView(input.world).z;
                float rawDepth = SampleSceneDepth(screen);
                float back = LinearEyeDepth(rawDepth, _ZBufferParams);
                float gap = max(0.0, back - eye);
                half3 view = GetWorldSpaceNormalizeViewDir(input.world);
                // Vertical water depth over the bed, estimated from the view ray (deep where nothing is behind).
                float depth = gap * max(0.08, view.y);

                float pixelMetres = max(fwidth(input.sea.x), fwidth(input.sea.y));
                half3 n = SeaNormal(input.sea, time, pixelMetres);

                // Refraction of the sea bed in the shallows.
                float2 offset = mul((float3x3)UNITY_MATRIX_V, n - half3(0, 1, 0)).xy * min(0.05, gap * 0.012);
                float2 refracted = saturate(screen + offset);
                float refDepth = LinearEyeDepth(SampleSceneDepth(refracted), _ZBufferParams);
                half3 bed = SampleSceneColor(refDepth < eye + 0.02 ? screen : refracted);
                half3 absorption = half3(0.42h, 0.11h, 0.075h);
                half3 transmission = exp(-min(gap, 60.0) * absorption);
                half3 deep = lerp(half3(0.010h, 0.046h, 0.072h), half3(0.020h, 0.105h, 0.112h),
                    saturate(exp(-depth * 0.09)));

                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                #else
                    Light sun = GetMainLight();
                #endif
                half sunlit = sun.shadowAttenuation * RegionCloudShadow(input.world);
                half3 light = sun.color * (sunlit * max(0.15h, (half)sun.direction.y) * 0.55h)
                    + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h) * 0.8h;
                half3 water = bed * transmission + (1.0h - transmission) * deep * max(light, 0.3h);
                // Light scattered back from crests that face the viewer.
                half crest = saturate((half)input.swellHeight / max(0.05h, (half)_SwellHeight) * 0.5h + 0.5h);
                water += half3(0.006h, 0.030h, 0.028h) * crest * crest * light;

                half3 reflected = reflect(-view, n);
                half3 sky = RegionEvaluateSky(reflected, sun.direction, sun.color);
                half fresnel = 0.02h + 0.98h * pow(1.0h - saturate(dot(n, view)), 5.0h);
                half3 colour = lerp(water, sky, fresnel);
                half roughness = VastcoreSpecularAA(n, 0.09h + 0.12h * saturate(pixelMetres * 0.02h));
                colour += RegionDirectSpecular(n, view, sun.direction, sun.color, sunlit, roughness, half3(0.02h, 0.02h, 0.02h));

                float hasBed;
                float3 worldBed = SeaBedPosition(screen, rawDepth, hasBed);
                half foam = SeaShoreFoam(worldBed, hasBed, input.world, input.sea, time, pixelMetres);
                half3 foamColour = half3(0.80h, 0.85h, 0.86h) * (sun.color * sunlit * 0.5h + RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h));
                colour = lerp(colour, foamColour, foam * 0.9h);

                // Soften the waterline so the sea meets the sand without a hard cut.
                half alpha = saturate((half)gap * 3.0h);
                return RegionOutput(RegionApplyAir(colour, input.world), alpha);
            }
            ENDHLSL
        }
    }
}
