Shader "Vastcore/RegionAlpineGround"
{
    Properties
    {
        [NoScaleOffset] _GrassColor ("Meadow albedo", 2D) = "white" {}
        [NoScaleOffset][Normal] _GrassNormal ("Meadow normal", 2D) = "bump" {}
        [NoScaleOffset] _GrassRoughness ("Meadow roughness", 2D) = "white" {}
        [NoScaleOffset] _GrassAO ("Meadow occlusion", 2D) = "white" {}
        [NoScaleOffset] _GrassHeight ("Meadow height", 2D) = "gray" {}
        [NoScaleOffset] _MeadowFarCanopy ("Meadow cover", 2D) = "white" {}
        [NoScaleOffset] _GravelColor ("Gravel albedo", 2D) = "white" {}
        [NoScaleOffset] _GravelNormal ("Gravel normal GL", 2D) = "gray" {}
        [NoScaleOffset] _GravelRoughness ("Gravel roughness", 2D) = "white" {}
        [NoScaleOffset] _GravelAO ("Gravel occlusion", 2D) = "white" {}
        [NoScaleOffset] _GravelHeight ("Gravel height", 2D) = "gray" {}
        [NoScaleOffset] _RockColor ("Rock albedo", 2D) = "white" {}
        [NoScaleOffset] _RockNormal ("Rock normal GL", 2D) = "gray" {}
        [NoScaleOffset] _RockRoughness ("Rock roughness", 2D) = "white" {}
        [NoScaleOffset] _RockAO ("Rock occlusion", 2D) = "white" {}
        [NoScaleOffset] _RockHeight ("Rock height", 2D) = "gray" {}
        [HideInInspector] _RockObject ("Rock prop", Float) = 0
        [HideInInspector] _ObjectWetness ("Rock prop wetness", Range(0, 1)) = 0
        [HideInInspector] _Clay ("Clay review", Float) = 0
        [HideInInspector] _VignetteTerrain ("Dry meadow and rounded river gravel", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionGrasslandHabitat.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            TEXTURE2D(_GrassColor); SAMPLER(sampler_GrassColor);
            TEXTURE2D(_GrassNormal); TEXTURE2D(_GrassRoughness); TEXTURE2D(_GrassAO); TEXTURE2D(_GrassHeight);
            TEXTURE2D(_GravelColor); TEXTURE2D(_GravelNormal); TEXTURE2D(_GravelRoughness); TEXTURE2D(_GravelAO); TEXTURE2D(_GravelHeight);
            TEXTURE2D(_RockColor); TEXTURE2D(_RockNormal); TEXTURE2D(_RockRoughness); TEXTURE2D(_RockAO); TEXTURE2D(_RockHeight);
            CBUFFER_START(UnityPerMaterial)
                half _RockObject, _ObjectWetness, _Clay, _VignetteTerrain;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 paint : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 paint : TEXCOORD2;
                half wet : TEXCOORD3;
            };

            struct GroundLayer
            {
                half3 albedo;
                half3 normal;
                half roughness;
                half ao;
                half height;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                output.clip = TransformWorldToHClip(output.world);
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.paint = input.paint;
                output.wet = input.uv.x;
                return output;
            }

            half3 ReadNormalGL(half4 raw)
            {
                half2 xy = raw.rg * 2.0h - 1.0h;
                return half3(xy, sqrt(saturate(1.0h - dot(xy, xy))));
            }

            GroundLayer Grass(float2 uv)
            {
                GroundLayer s;
                s.albedo = SAMPLE_TEXTURE2D(_GrassColor, sampler_GrassColor, uv).rgb;
                s.normal = UnpackNormalScale(SAMPLE_TEXTURE2D(_GrassNormal, sampler_GrassColor, uv), 0.77h);
                s.roughness = SAMPLE_TEXTURE2D(_GrassRoughness, sampler_GrassColor, uv).r;
                s.ao = SAMPLE_TEXTURE2D(_GrassAO, sampler_GrassColor, uv).r;
                s.height = SAMPLE_TEXTURE2D(_GrassHeight, sampler_GrassColor, uv).r;
                return s;
            }

            GroundLayer Gravel(float2 uv)
            {
                GroundLayer s;
                half3 gravelColor = SAMPLE_TEXTURE2D(_GravelColor, sampler_MeadowFarCanopy, uv).rgb;
                half4 gravelNormal = SAMPLE_TEXTURE2D(_GravelNormal, sampler_MeadowFarCanopy, uv);
                s.albedo = lerp(RegionDisplayToLinear(gravelColor), gravelColor, _VignetteTerrain);
                s.normal = lerp(ReadNormalGL(gravelNormal), UnpackNormalScale(gravelNormal, 0.76h), _VignetteTerrain);
                s.roughness = SAMPLE_TEXTURE2D(_GravelRoughness, sampler_MeadowFarCanopy, uv).r;
                s.ao = SAMPLE_TEXTURE2D(_GravelAO, sampler_MeadowFarCanopy, uv).r;
                s.height = SAMPLE_TEXTURE2D(_GravelHeight, sampler_MeadowFarCanopy, uv).r;
                return s;
            }

            GroundLayer Rock(float2 uv)
            {
                GroundLayer s;
                s.albedo = RegionDisplayToLinear(SAMPLE_TEXTURE2D(_RockColor, sampler_MeadowFarCanopy, uv).rgb);
                s.normal = ReadNormalGL(SAMPLE_TEXTURE2D(_RockNormal, sampler_MeadowFarCanopy, uv));
                s.roughness = SAMPLE_TEXTURE2D(_RockRoughness, sampler_MeadowFarCanopy, uv).r;
                s.ao = SAMPLE_TEXTURE2D(_RockAO, sampler_MeadowFarCanopy, uv).r;
                s.height = SAMPLE_TEXTURE2D(_RockHeight, sampler_MeadowFarCanopy, uv).r;
                return s;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normal);
                float3 p = input.world;
                half macro = VastcoreNoise2D(p.xz * 0.044);
                float2 uv = p.xz + 0.16 * sin(p.zx * float2(0.79, 0.83));
                half3 tangent = normalize(half3(1, 0, 0) - n.x * n + half3(0, 0, 0.001));
                half3 bitangent = cross(tangent, n);

                // Blend a top projection and the dominant vertical face without stretching the cliff texture.
                bool alongX = abs(n.x) > abs(n.z);
                float2 face = alongX ? p.zy : p.xy;
                face.y += face.x * 0.26;
                half sideWeight = 1.0h - smoothstep(0.29h, 0.82h, abs(n.y));
                float tile = lerp(0.59, 0.31, smoothstep(48.0, 155.0, distance(_WorldSpaceCameraPos, p)));
                GroundLayer rock = Rock(uv * tile);
                GroundLayer side = Rock(face * tile * float2(0.99, 1.20) + float2(0.31, 0.52));
                rock.albedo = lerp(rock.albedo, side.albedo, sideWeight);
                half luma = dot(rock.albedo, half3(0.23h, 0.53h, 0.24h));
                // The dark stone scan sits around 0.04 linear reflectance. Keep its crevices at
                // that scale while setting the exposed faces to the lighter alpine bedrock.
                half3 stoneAlbedo = lerp(rock.albedo, luma * half3(0.98h, 1.00h, 1.02h), 0.78h);
                rock.albedo = stoneAlbedo * lerp(1.65h, 4.65h, smoothstep(0.013h, 0.049h, luma))
                    * lerp(0.86h, 1.31h, macro);
                rock.roughness = lerp(rock.roughness, side.roughness, sideWeight);
                rock.ao = lerp(rock.ao, side.ao, sideWeight);
                half3 sideTangent = alongX ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 rockGradient = lerp(tangent * rock.normal.x + bitangent * rock.normal.y,
                    sideTangent * side.normal.x + half3(0, side.normal.y, 0), sideWeight);
                rockGradient -= n * dot(rockGradient, n);

                half3 albedo = rock.albedo;
                half3 gradient = rockGradient;
                half roughness = rock.roughness;
                half ao = rock.ao;
                half height = rock.height;
                half wet = _ObjectWetness;
                if (_RockObject < 0.5h)
                {
                    GroundLayer grass = Grass(uv * 0.86);
                    GroundLayer gravel = Gravel(p.xz * lerp(1.62, 1.18, _VignetteTerrain) + 0.57);
                    half3 cover = input.paint.rgb;
                    half scatter = VastcoreNoise2D(p.xz * 2.8 + 5.1) * VastcoreNoise2D(p.xz * 0.51 - 7.9);
                    half flecks = smoothstep(0.29h, 0.66h, scatter + input.paint.g * .29h) * cover.x * .54h;
                    cover.xy += half2(-flecks, flecks);
                    half3 w = VastcoreHeightBlend3(cover, half3(grass.height, gravel.height, rock.height), 0.35h);
                    half meadow = pow(max(0.012h, dot(grass.albedo, half3(0.19h, 0.65h, 0.16h))), 0.65h);
                    grass.albedo = lerp(grass.albedo * 1.4h, meadow * half3(0.70h, 0.72h, 0.37h), 0.62h);
                    half3 canopy = SampleMeadowFarCanopy(p.xz, macro);
                    half canopyWeight = lerp(0.35h, 0.57h, smoothstep(12.0, 57.0, distance(_WorldSpaceCameraPos, p)));
                    grass.albedo = lerp(grass.albedo, canopy, canopyWeight) * lerp(0.76h, 1.26h, macro);
                    half dryMeadow = dot(grass.albedo, half3(0.21h, 0.72h, 0.07h));
                    grass.albedo = lerp(grass.albedo, dryMeadow * half3(1.98h, 1.61h, 0.92h), _VignetteTerrain * 0.90h);
                    gravel.albedo *= half3(1.42h, 1.27h, 0.99h) * lerp(0.77h, 1.25h, macro);
                    albedo = grass.albedo * w.x + gravel.albedo * w.y + rock.albedo * w.z;
                    half2 slope = grass.normal.xy * w.x + gravel.normal.xy * w.y * 0.84h;
                    gradient = tangent * slope.x + bitangent * slope.y + rockGradient * w.z;
                    roughness = dot(w, half3(grass.roughness, gravel.roughness, rock.roughness));
                    ao = dot(w, half3(grass.ao, gravel.ao, rock.ao));
                    height = dot(w, half3(grass.height, gravel.height, rock.height));
                    wet = input.wet * 0.89h;
                    half snow = smoothstep(0.07h, 0.59h, input.paint.a + (macro - 0.5h) * 0.16h);
                    albedo = lerp(albedo, half3(0.72h, 0.79h, 0.87h), snow);
                    gradient *= 1.0h - 0.83h * snow;
                    ao = lerp(ao, 0.96h, snow);
                }
                half3 perturbed = normalize(n + gradient * (1.0h - saturate(distance(_WorldSpaceCameraPos, p) / 210.0) * 0.82h));
                VastcoreApplyPorousWetness(albedo, roughness, perturbed, n, p, height, wet);
                albedo = lerp(albedo, half3(0.34h, 0.33h, 0.31h), _Clay);
                perturbed = normalize(lerp(perturbed, n, _Clay));
                roughness = VastcoreSpecularAA(perturbed, roughness);

                InputData light = (InputData)0;
                light.positionWS = p;
                light.normalWS = perturbed;
                light.viewDirectionWS = GetWorldSpaceNormalizeViewDir(p);
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    light.shadowCoord = TransformWorldToShadowCoord(p);
                #endif
                light.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.clip);
                light.shadowMask = 1.0h;
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.smoothness = 1.0h - roughness;
                surface.occlusion = lerp(0.47h, 1.0h, ao);
                surface.alpha = 1.0h;
                half sun = MainLightRealtimeShadow(light.shadowCoord);
                light.bakedGI = RegionIndirectDiffuse(perturbed, _MainLightPosition.xyz, sun, 1.0h)
                    * RegionMultiBounceAO(surface.occlusion, albedo) / max(0.001h, surface.occlusion);
                half3 result = UniversalFragmentPBR(light, surface).rgb;
                return RegionOutput(RegionApplyAir(result, p), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
