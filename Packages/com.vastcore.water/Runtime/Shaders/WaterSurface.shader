Shader "Vastcore/Water/Surface"
{
    Properties
    {
        _DeepWater("Deep Water", Color) = (0.10, 0.24, 0.28, 1)
        _ShallowWater("Shallow Water", Color) = (0.24, 0.44, 0.41, 1)
        _BedTint("Shallow Bed", Color) = (0.33, 0.27, 0.21, 1)
        [HideInInspector] _Absorption("Absorption", Vector) = (1.05, 0.34, 0.22, 0.18)
        [HideInInspector] _WaterRoughness("Water Roughness", Float) = 0.12
        [NoScaleOffset] _RippleNormal("Ripple Normal", 2D) = "bump" {}
        [NoScaleOffset] _FoamMask("Foam Mask", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Pass
        {
            Name "WaterSurface"
            Tags { "LightMode" = "UniversalForwardOnly" }
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+; without this keyword the main light can lose its strength (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_local_fragment _ COASTAL_SCENE_REFRACTION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "WaterLighting.hlsl"
            #include "WaterWaves.hlsl"

            struct Attributes
            {
                float3 positionOS : POSITION;
                float2 shoreUV : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 coast : TEXCOORD2; // local XZ and distance across the shoreline
                float elevation : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                float distance = input.shoreUV.x;
                float3 normal;
                float3 wave = SeaDisplacement(input.positionOS.xz, distance, normal);
                output.positionWS = TransformObjectToWorld(input.positionOS + wave);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(normal);
                output.coast = float3(input.positionOS.xz, distance);
                output.elevation = wave.y;
                return output;
            }

            float2 RotateRipple(float2 v, float2 axes)
            {
                return float2(axes.x * v.x - axes.y * v.y, axes.y * v.x + axes.x * v.y);
            }

            float2 FilteredRipple(float2 uv, float2 axes, float fadeStart, float fadeEnd)
            {
                float extent = max(length(ddx(uv)), length(ddy(uv)));
                float2 normal = UnpackNormal(SAMPLE_TEXTURE2D(_RippleNormal, sampler_RippleNormal, uv)).xy;
                // At grazing angles a pixel covers a long stretch of water, even near the camera.
                float visible = 1.0 - smoothstep(fadeStart, fadeEnd, extent);
                return RotateRipple(normal, float2(axes.x, -axes.y)) * visible;
            }

            #if defined(COASTAL_SCENE_REFRACTION)
            bool SubmergedHit(float2 uv, float3 surface, out float3 hit)
            {
                float depth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                bool hasGeometry = depth > 0.0001;
                #else
                bool hasGeometry = depth < 0.9999;
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                hit = surface;
                if (!hasGeometry) return false;
                hit = ComputeWorldSpacePosition(uv, depth, UNITY_MATRIX_I_VP);
                float3 cameraRay = surface - GetCameraPositionWS();
                // Reject foreground silhouettes or geometry protruding through the surface at the offset UV.
                return hit.y < surface.y - 0.012 && dot(hit - surface, cameraRay) > 0.02;
            }
            #endif

            half4 Frag(Varyings input) : SV_Target
            {
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float2 p = input.coast.xy;
                float time = _WaterTime;
                float d = input.coast.z;
                float2 dx = ddx(p);
                float2 dy = ddy(p);
                float footprint = max(length(dx), length(dy));
                float2 side = float2(-_Motion.y, _Motion.x);
                float2 aligned = float2(dot(p, _Motion.xy), dot(p, side));
                float2 drift = float2(WaterNoise(aligned * float2(0.119, 0.087) + float2(3.1, -4.9)),
                    WaterNoise(aligned * float2(0.083, 0.136) + float2(-9.2, 4.4))) - 0.5;
                const float2 crestAxes = float2(0.966, 0.259);
                const float2 crossAxes = float2(0.788, -0.616);
                float2 crestUV = RotateRipple(aligned + drift * float2(1.67, 2.13)
                    - float2(0.68, 0.08) * time, crestAxes) / 2.8;
                float2 crossUV = RotateRipple(aligned + drift.yx * float2(-2.64, 3.14)
                    - float2(0.27, -0.19) * time, crossAxes) / 5.65;
                float2 crestRipples = FilteredRipple(crestUV, crestAxes, 0.019, 0.088);
                float2 crossRipples = FilteredRipple(crossUV, crossAxes, 0.024, 0.128);
                float2 ripples = crestRipples * (0.47 + drift.x * 0.29) + crossRipples * (0.40 - drift.x * 0.24);
                float2 facets = _Motion.xy * ripples.x + side * ripples.y;
                float3 rippleVector = TransformObjectToWorldDir(float3(facets.x, 0, facets.y), false);
                float3 baseNormal = normalize(input.normalWS);
                float3 rippleTangent = rippleVector - baseNormal * dot(rippleVector, baseNormal);
                float grazing = lerp(0.47, 1.0, smoothstep(0.08, 0.69, dot(baseNormal, view)));
                float3 n = normalize(baseNormal + rippleTangent * (grazing * _Motion.z));

                float2 shoreDrift = p - _Motion.xy * time * 0.43;
                float scatter = WaterNoise(shoreDrift * float2(0.3, 0.37));
                float waterDepth = max(0.01, ShoreDepth(d) + (1.0 - _Bank.x) * input.elevation);
                float3 refracted = refract(-view, n, 0.750);
                float opticalPath = waterDepth / max(0.48, -refracted.y);
                float3 bottom = _BedTint.rgb;
                #if defined(COASTAL_SCENE_REFRACTION)
                [branch]
                if (waterDepth < 4.8)
                {
                    float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                    float3 hit;
                    if (SubmergedHit(uv, input.positionWS, hit))
                    {
                        float2 normalVS = TransformWorldToViewDir(n - float3(0, 1, 0), false).xy;
                        float2 shiftedUV = clamp(uv + normalVS * min(0.017, waterDepth * 0.014), 0.001, 0.999);
                        float3 shiftedHit;
                        if (!SubmergedHit(shiftedUV, input.positionWS, shiftedHit)) shiftedUV = uv;
                        opticalPath = max(0.01, input.positionWS.y - hit.y) / max(0.48, -refracted.y);
                        bottom = SampleSceneColor(shiftedUV);
                    }
                }
                #endif

                float3 transmittance = exp(-opticalPath * (_Absorption.rgb + _Absorption.a * 0.55));
                float3 scatterColor = lerp(_ShallowWater.rgb, _DeepWater.rgb, 1.0 - exp(-waterDepth * 0.24));
                float3 body = lerp(scatterColor * (0.81 + 0.19 * saturate(n.y) + 0.14 * scatter), bottom, transmittance);
                float thinCrest = saturate(input.elevation / max(0.05, _Wave.x)) * exp(-waterDepth * 0.19);
                body += thinCrest * float3(0.014, 0.055, 0.046);

                // When one pixel spans metres of the ocean, integrate some of the distant crest slopes into its reflection.
                float distantReflection = smoothstep(0.38, 2.8, footprint) * 0.62;
                float3 reflectionNormal = normalize(lerp(n, float3(0, 1, 0), distantReflection));
                float3 reflected = reflect(-view, reflectionNormal);
                float3 sky = WaterSky(normalize(lerp(reflected, float3(0, 1, 0), _WaterRoughness * 0.38)));
                float fresnel = 0.0204 + 0.9796 * pow(1.0 - saturate(dot(view, reflectionNormal)), 5.0);
                float3 color = lerp(body, sky * 0.86, fresnel);
                Light sun = GetMainLight();
                float rough = max(_WaterRoughness, footprint * 0.12);
                float spec = pow(saturate(dot(reflectionNormal, SafeNormalize(view + sun.direction))), clamp(1.0 / (rough * rough), 12.0, 280.0));
                color += sun.color * spec * (0.024 + fresnel * 0.057);

                float steep = saturate(input.elevation / max(0.08, _Wave.x) + 0.33 * (1.0 - n.y));
                float spume = ShoreFoam(shoreDrift);
                float broken = smoothstep(0.67, 0.98, steep + scatter * 0.29)
                    * smoothstep(0.47, 0.73, scatter) * (0.21 + 0.56 * spume);
                float surf = (1.0 - _Bank.x) * smoothstep(-18.0, -_Shore.w, d) * (1.0 - smoothstep(-0.95, 0.0, d));
                float2 breaker = float2(p.x - d - _Shore.w, p.y);
                float age = frac(-MainWavePhase(breaker) * 0.15915494);
                float spilled = smoothstep(0.028, 0.11, age) * (1.0 - smoothstep(0.48, 0.75, age));
                broken *= 1.0 - surf * (1.0 - spilled) * 0.68;
                float crest = cos(MainWavePhase(p) - 0.25);
                float foamShape = smoothstep(0.70 - scatter * 0.24, 0.96, crest)
                    * smoothstep(0.14, 0.64, spume + 0.23 * scatter);
                float foam = saturate(broken + surf * foamShape * spilled * 0.78) * _Motion.w
                    * smoothstep(0.075, 0.55, _Wave.x) * (1.0 - smoothstep(0.4, 1.35, footprint));
                color = lerp(color, float3(0.69, 0.75, 0.74), foam);
                return half4(WaterDistanceFog(color, input.positionWS), 1.0);
            }
            ENDHLSL
        }
    }
}
