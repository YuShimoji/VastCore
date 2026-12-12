Shader "Vastcore/RegionOpenSea"
{
    // 地域探索の海。カメラに付いて動く同心の格子を海面の高さ 0 に置き、陸の地形が手前を隠す。
    // 近くだけ波で頂点を動かし（外側の粗い格子との継ぎ目を出さない）、遠くは法線だけの波にする。
    // 水深は深度テクスチャの差から読むので、任意の海岸線で浅瀬の色・海底の透け・岸の泡が出る。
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

            half4 Frag(Varyings input) : SV_Target
            {
                float time = SeaTime();
                float2 screen = GetNormalizedScreenSpaceUV(input.clip);
                float eye = -TransformWorldToView(input.world).z;
                float back = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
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

                // Shore foam: thin broken lines where the water over the bed gets shallow, pushed in by the swell.
                float2 p = input.sea;
                float lace = VastcoreNoise2D(p * 0.61 + time * 0.07) * 0.6 + VastcoreNoise2D(p * 2.3 - time * 0.11) * 0.4;
                // Depth below the resting sea level: the swell only moves the vertices near the camera, so foam read from
                // the moving surface would gather in a disc around the camera over a shallow shelf.
                float rest = max(0.0, depth - input.swellHeight);
                float surge = sin(rest * 2.6 - time * 1.4 + VastcoreNoise2D(p * 0.05) * 6.0) * 0.5 + 0.5;
                // Gently sloping beaches stay shallow for tens of metres: keep the foam to the last half metre of depth
                // and to thin surge lines, so it does not spread into cloud-like patches over the shelf.
                half shallow = 1.0h - smoothstep(0.0h, 0.5h, (half)rest);
                half edge = 1.0h - smoothstep(0.0h, 0.12h, (half)rest);
                half surgeLine = smoothstep(0.62h, 0.9h, (half)(lace * 0.45 + surge * 0.65));
                half foam = saturate(shallow * surgeLine + edge * (half)lace * 0.8h);
                // No whitecaps in W1: crests are only displaced near the camera, so they would also form a disc there.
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
