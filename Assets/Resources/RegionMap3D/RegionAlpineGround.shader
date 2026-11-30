Shader "Vastcore/RegionAlpineGround"
{
    Properties
    {
        [NoScaleOffset] _GrassColor ("Meadow albedo", 2D) = "white" {}
        [NoScaleOffset][Normal] _GrassNormal ("Meadow normal", 2D) = "bump" {}
        [NoScaleOffset] _GrassRoughness ("Meadow roughness", 2D) = "white" {}
        [NoScaleOffset] _GrassAO ("Meadow occlusion", 2D) = "white" {}
        [NoScaleOffset] _GrassHeight ("Meadow height", 2D) = "gray" {}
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            TEXTURE2D(_GrassColor); SAMPLER(sampler_GrassColor);
            TEXTURE2D(_GrassNormal); TEXTURE2D(_GrassRoughness); TEXTURE2D(_GrassAO); TEXTURE2D(_GrassHeight);
            TEXTURE2D(_GravelColor); TEXTURE2D(_GravelNormal); TEXTURE2D(_GravelRoughness); TEXTURE2D(_GravelAO); TEXTURE2D(_GravelHeight);
            TEXTURE2D(_RockColor); TEXTURE2D(_RockNormal); TEXTURE2D(_RockRoughness); TEXTURE2D(_RockAO); TEXTURE2D(_RockHeight);
            CBUFFER_START(UnityPerMaterial)
                half _RockObject, _ObjectWetness, _Clay;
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
                s.albedo = RegionDisplayToLinear(SAMPLE_TEXTURE2D(_GravelColor, sampler_GrassColor, uv).rgb);
                s.normal = ReadNormalGL(SAMPLE_TEXTURE2D(_GravelNormal, sampler_GrassColor, uv));
                s.roughness = SAMPLE_TEXTURE2D(_GravelRoughness, sampler_GrassColor, uv).r;
                s.ao = SAMPLE_TEXTURE2D(_GravelAO, sampler_GrassColor, uv).r;
                s.height = SAMPLE_TEXTURE2D(_GravelHeight, sampler_GrassColor, uv).r;
                return s;
            }

            GroundLayer Rock(float2 uv)
            {
                GroundLayer s;
                s.albedo = RegionDisplayToLinear(SAMPLE_TEXTURE2D(_RockColor, sampler_GrassColor, uv).rgb);
                s.normal = ReadNormalGL(SAMPLE_TEXTURE2D(_RockNormal, sampler_GrassColor, uv));
                s.roughness = SAMPLE_TEXTURE2D(_RockRoughness, sampler_GrassColor, uv).r;
                s.ao = SAMPLE_TEXTURE2D(_RockAO, sampler_GrassColor, uv).r;
                s.height = SAMPLE_TEXTURE2D(_RockHeight, sampler_GrassColor, uv).r;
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
                half sideWeight = 1.0h - smoothstep(0.29h, 0.82h, abs(n.y));
                float tile = lerp(0.69, 0.29, smoothstep(38.0, 160.0, distance(_WorldSpaceCameraPos, p)));
                GroundLayer rock = Rock(uv * tile);
                GroundLayer side = Rock(face * tile * float2(0.99, 1.20) + float2(0.31, 0.52));
                rock.albedo = lerp(rock.albedo, side.albedo, sideWeight);
                half luma = dot(rock.albedo, half3(0.23h, 0.53h, 0.24h));
                float2 veinUv = float2(p.x * 1.62 + p.z * 0.9, p.y * 4.6 + p.z * 0.51);
                float veinFootprint = max(length(ddx(veinUv)), length(ddy(veinUv)));
                half vein = lerp(VastcoreNoise2D(veinUv), 0.48h, smoothstep(0.28, 1.12, veinFootprint));
                rock.albedo = lerp(rock.albedo, luma * half3(0.87h, 0.95h, 1.12h), 0.76h) * lerp(0.64h, 1.27h, macro);
                rock.albedo *= smoothstep(0.15h, 0.73h, vein) * 0.39h + 0.68h;
                rock.roughness = lerp(rock.roughness, side.roughness, sideWeight);
                rock.ao = lerp(rock.ao, side.ao, sideWeight);
                half3 sideTangent = alongX ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 rockGradient = lerp(tangent * rock.normal.x + bitangent * rock.normal.y,
                    sideTangent * side.normal.x + half3(0, side.normal.y, 0), sideWeight);

                half3 albedo = rock.albedo;
                half3 gradient = rockGradient;
                half roughness = rock.roughness;
                half ao = rock.ao;
                half height = rock.height;
                half wet = _ObjectWetness;
                if (_RockObject < 0.5h)
                {
                    GroundLayer grass = Grass(uv * 0.86);
                    GroundLayer gravel = Gravel(uv * 1.02 + 0.57);
                    half3 cover = input.paint.rgb;
                    half scatter = VastcoreNoise2D(p.xz * 2.8 + 5.1) * VastcoreNoise2D(p.xz * 0.51 - 7.9);
                    half flecks = smoothstep(0.29h, 0.66h, scatter + input.paint.g * .29h) * cover.x * .54h;
                    cover.xy += half2(-flecks, flecks);
                    half3 w = VastcoreHeightBlend3(cover, half3(grass.height, gravel.height, rock.height), 0.35h);
                    half meadow = pow(max(0.012h, dot(grass.albedo, half3(0.19h, 0.65h, 0.16h))), 0.65h);
                    grass.albedo = lerp(grass.albedo * 1.4h, meadow * half3(0.70h, 0.72h, 0.37h), 0.62h);
                    grass.albedo *= lerp(half3(0.73h, 0.81h, 0.65h), half3(1.64h, 1.30h, 0.94h), macro);
                    gravel.albedo *= half3(1.28h, 1.19h, 1.04h) * lerp(0.77h, 1.25h, macro);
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
