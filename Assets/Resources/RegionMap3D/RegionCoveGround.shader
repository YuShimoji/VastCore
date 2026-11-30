Shader "Vastcore/RegionCoveGround"
{
    Properties
    {
        [NoScaleOffset] _GrassColor ("Grass albedo", 2D) = "white" {}
        [NoScaleOffset][Normal] _GrassNormal ("Grass normal", 2D) = "bump" {}
        [NoScaleOffset] _GrassRoughness ("Grass roughness", 2D) = "white" {}
        [NoScaleOffset] _GrassAO ("Grass occlusion", 2D) = "white" {}
        [NoScaleOffset] _GrassHeight ("Grass height", 2D) = "gray" {}
        [NoScaleOffset] _MeadowFarCanopy ("Meadow canopy seen from above", 2D) = "white" {}
        [NoScaleOffset] _SandColor ("Sand albedo", 2D) = "white" {}
        [NoScaleOffset] _SandNormal ("Sand normal GL", 2D) = "gray" {}
        [NoScaleOffset] _SandRoughness ("Sand roughness", 2D) = "white" {}
        [NoScaleOffset] _SandAO ("Sand occlusion", 2D) = "white" {}
        [NoScaleOffset] _SandHeight ("Sand height", 2D) = "gray" {}
        [NoScaleOffset] _RockColor ("Limestone albedo", 2D) = "white" {}
        [NoScaleOffset] _RockNormal ("Limestone normal GL", 2D) = "gray" {}
        [NoScaleOffset] _RockRoughness ("Limestone roughness", 2D) = "white" {}
        [NoScaleOffset] _RockAO ("Limestone occlusion", 2D) = "white" {}
        [NoScaleOffset] _RockHeight ("Limestone height", 2D) = "gray" {}
        [NoScaleOffset] _ShingleColor ("Shingle albedo", 2D) = "white" {}
        [NoScaleOffset] _ShingleNormal ("Shingle normal GL", 2D) = "gray" {}
        [NoScaleOffset] _ShingleRoughness ("Shingle roughness", 2D) = "white" {}
        [NoScaleOffset] _ShingleAO ("Shingle occlusion", 2D) = "white" {}
        [NoScaleOffset] _ShingleHeight ("Shingle height", 2D) = "gray" {}
        [HideInInspector] _RockObject ("Rock prop", Float) = 0
        [HideInInspector] _ObjectWetness ("Rock prop wetness", Range(0, 1)) = 0
        [HideInInspector] _ObjectAlgae ("Rock prop weed", Range(0, 1)) = 0
        [HideInInspector] _ObjectDark ("Dark cobble", Float) = 0
        [HideInInspector] _Clay ("Clay review", Float) = 0
        [HideInInspector] _FixedTime ("Fixed review time", Float) = -1
        [HideInInspector] _SeaLevel ("Sea level (world y)", Float) = 0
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
            // The PC renderer is Forward+. Without this keyword URP takes the sun's strength from per-object
            // light data that Forward+ does not fill, and the sun's share came out as zero in some runs.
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
            TEXTURE2D(_SandColor); TEXTURE2D(_SandNormal); TEXTURE2D(_SandRoughness); TEXTURE2D(_SandAO); TEXTURE2D(_SandHeight);
            TEXTURE2D(_RockColor); TEXTURE2D(_RockNormal); TEXTURE2D(_RockRoughness); TEXTURE2D(_RockAO); TEXTURE2D(_RockHeight);
            TEXTURE2D(_ShingleColor); TEXTURE2D(_ShingleNormal); TEXTURE2D(_ShingleRoughness); TEXTURE2D(_ShingleAO); TEXTURE2D(_ShingleHeight);
            CBUFFER_START(UnityPerMaterial)
                half _RockObject, _ObjectWetness, _ObjectAlgae, _ObjectDark, _Clay;
                float _FixedTime, _SeaLevel;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                half4 paint : COLOR;
                float2 wetAlgae : TEXCOORD0;
                float2 shade : TEXCOORD1;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half4 paint : TEXCOORD2;
                half3 wetAlgaeShade : TEXCOORD3;
                float localY : TEXCOORD4;
                half joint : TEXCOORD5;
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
                output.wetAlgaeShade = half3(input.wetAlgae, input.shade.x);
                output.joint = input.shade.y;
                output.localY = output.world.y - _SeaLevel;
                return output;
            }

            half3 ReadNormalGL(half4 raw)
            {
                half2 xy = raw.rg * 2.0h - 1.0h;
                return half3(xy, sqrt(saturate(1.0h - dot(xy, xy))));
            }

            #define COVE_LAYER(NAME, TEX, SRGB) \
            GroundLayer NAME(float2 uv) \
            { \
                GroundLayer s; \
                half3 c = SAMPLE_TEXTURE2D(TEX##Color, sampler_GrassColor, uv).rgb; \
                s.albedo = SRGB ? RegionDisplayToLinear(c) : c; \
                s.normal = ReadNormalGL(SAMPLE_TEXTURE2D(TEX##Normal, sampler_GrassColor, uv)); \
                s.roughness = SAMPLE_TEXTURE2D(TEX##Roughness, sampler_GrassColor, uv).r; \
                s.ao = SAMPLE_TEXTURE2D(TEX##AO, sampler_GrassColor, uv).r; \
                s.height = SAMPLE_TEXTURE2D(TEX##Height, sampler_GrassColor, uv).r; \
                return s; \
            }
            COVE_LAYER(Sand, _Sand, true)
            COVE_LAYER(Rock, _Rock, true)
            COVE_LAYER(Shingle, _Shingle, true)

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

            half4 HeightBlend4(half4 weights, half4 heights, half depth)
            {
                half4 h = heights + weights * 1.6h;
                half top = max(max(h.x, h.y), max(h.z, h.w)) - depth;
                half4 w = max(h - top, 0.0h) * step(0.001h, weights);
                return w / max(0.0001h, w.x + w.y + w.z + w.w);
            }

            // Two drifting sheets of noise folded into thin bright lines, like light focused by surface waves.
            half Caustics(float2 p, float time)
            {
                float2 q = p * 0.62;
                half a = VastcoreNoise2D(q + float2(time * 0.21, time * 0.13));
                half b = VastcoreNoise2D(q * 1.37 + float2(-time * 0.17, time * 0.19) + 7.3);
                half c = VastcoreNoise2D(q * 2.31 + float2(time * 0.09, -time * 0.23) + 2.1);
                half web = 1.0h - abs(a - b) * 3.2h;
                half fine = 1.0h - abs(b - c) * 4.0h;
                return saturate(pow(saturate(web), 7.0h) * 0.85h + pow(saturate(fine), 9.0h) * 0.45h);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normal);
                float3 p = input.world;
                float time = _FixedTime >= 0.0 ? _FixedTime : _Time.y;
                half macro = VastcoreNoise2D(p.xz * 0.041 + p.y * 0.013);
                float2 uv = p.xz + 0.16 * sin(p.zx * float2(0.79, 0.83));
                half3 tangent = normalize(half3(1, 0, 0) - n.x * n + half3(0, 0, 0.001));
                half3 bitangent = cross(tangent, n);

                // Top projection blended into the dominant vertical face so the cliff texture does not stretch.
                bool alongX = abs(n.x) > abs(n.z);
                float2 face = alongX ? p.zy : p.xy;
                half sideWeight = 1.0h - smoothstep(0.29h, 0.82h, abs(n.y));
                float tile = lerp(0.42, 0.2, smoothstep(40.0, 180.0, distance(_WorldSpaceCameraPos, p)));
                GroundLayer rock = Rock(uv * tile);
                GroundLayer side = Rock(face * tile * float2(0.92, 1.18) + float2(0.31, 0.52));
                rock.albedo = lerp(rock.albedo, side.albedo, sideWeight);
                half luma = dot(rock.albedo, half3(0.23h, 0.53h, 0.24h));
                // Pale bedded limestone: cream body, ochre and grey lichen, darker joints and wet seams.
                half lichen = VastcoreNoise2D(p.xz * 0.11 + p.y * float2(0.07, -0.05));
                half lichenFine = VastcoreNoise2D(float2(p.x + p.z, p.y) * 0.53 + 3.1);
                half3 cream = pow(saturate(luma * 1.25h), 0.72h) * half3(0.6h, 0.6h, 0.56h);
                half3 ochre = half3(0.62h, 0.44h, 0.17h) * (0.75h + 0.5h * luma);
                half3 grey = half3(0.34h, 0.35h, 0.33h) * (0.7h + 0.6h * luma);
                rock.albedo = cream * lerp(0.82h, 1.14h, macro);
                rock.albedo = lerp(rock.albedo, ochre, smoothstep(0.66h, 0.88h, lichen * 0.7h + lichenFine * 0.45h) * 0.45h);
                rock.albedo = lerp(rock.albedo, grey, smoothstep(0.5h, 0.8h, 1.0h - lichen * 0.6h - lichenFine * 0.5h) * 0.55h);
                float2 seamUv = float2(p.x * 0.31 + p.z * 0.29, p.y * 0.44);
                half seam = smoothstep(0.82h, 0.97h, frac(seamUv.y + VastcoreNoise2D(seamUv * 0.6) * 0.35h));
                rock.albedo *= 1.0h - seam * 0.16h * sideWeight;
                // Vertical joints: dark, damp-stained clefts that break the bedding into blocks.
                rock.albedo *= 1.0h - input.joint * 0.55h * (1.0h - _RockObject);
                // Flint and basalt cobbles: dark grey rather than black, each tone shifted by the stone's own position.
                if (_ObjectDark > 0.5h) rock.albedo = (luma * half3(0.3h, 0.3h, 0.3h) + 0.045h) * lerp(half3(0.82h, 0.8h, 0.78h), half3(1.18h, 1.12h, 1.02h), macro);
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
                half algae = 0.0h;
                half shade = 0.0h;
                if (_RockObject < 0.5h)
                {
                    GroundLayer grass = Grass(uv * 0.86);
                    GroundLayer sand = Sand(uv * 0.55 + 0.21);
                    GroundLayer shingle = Shingle(uv * 0.9 + 0.57);
                    half4 cover = input.paint;
                    half4 w = HeightBlend4(cover, half4(grass.height, sand.height, rock.height, shingle.height), 0.3h);
                    half meadow = pow(max(0.012h, dot(grass.albedo, half3(0.19h, 0.65h, 0.16h))), 0.65h);
                    grass.albedo = lerp(grass.albedo * 1.35h, meadow * half3(0.62h, 0.74h, 0.33h), 0.6h);
                    grass.albedo *= lerp(half3(0.25h, 0.3h, 0.12h), half3(0.5h, 0.48h, 0.22h), macro);
                    // The grassland's wind-combed canopy, so the sward reads as massed leaves rather than one flat green.
                    // Dry, sun-bleached patches and greener hollows break it at the scale of the reference headlands.
                    half patchy = VastcoreNoise2D(p.xz * 0.083 + 11.0) * 0.6h + VastcoreNoise2D(p.xz * 0.29 - 4.0) * 0.4h;
                    half3 canopy = SampleMeadowFarCanopy(p.xz, patchy);
                    half canopyWeight = lerp(0.58h, 0.74h, smoothstep(10.0, 60.0, distance(_WorldSpaceCameraPos, p)));
                    grass.albedo = lerp(grass.albedo, canopy, canopyWeight);
                    grass.albedo *= lerp(half3(1.12h, 1.02h, 0.78h), half3(0.84h, 0.97h, 0.86h), smoothstep(0.3h, 0.7h, patchy));
                    sand.albedo *= half3(1.08h, 0.97h, 0.76h) * lerp(0.86h, 1.12h, macro);
                    half shingleMean = dot(shingle.albedo, half3(0.33h, 0.34h, 0.33h));
                    shingle.albedo = lerp(shingleMean.xxx, shingle.albedo, 0.45h);
                    shingle.albedo = max(0.0h, shingleMean + (shingle.albedo - shingleMean) * 1.9h) * 1.15h * half3(1.1h, 1.03h, 0.9h) * lerp(0.88h, 1.18h, macro);
                    half grain = VastcoreNoise2D(p.xz * 0.37 + 2.7);
                    sand.albedo *= lerp(0.88h, 1.1h, grain);
                    shingle.albedo *= lerp(0.82h, 1.12h, grain);
                    albedo = grass.albedo * w.x + sand.albedo * w.y + rock.albedo * w.z + shingle.albedo * w.w;
                    half2 slope = grass.normal.xy * w.x + sand.normal.xy * w.y * 0.7h + shingle.normal.xy * w.w * 0.9h;
                    gradient = tangent * slope.x + bitangent * slope.y + rockGradient * w.z;
                    roughness = dot(w, half4(grass.roughness, sand.roughness, rock.roughness, shingle.roughness));
                    // A sward scatters light through its blades: kept fully rough, or at grazing view the Fresnel
                    // term mirrors the sky and the turf near the rim turns white.
                    roughness = lerp(roughness, max(roughness, 0.93h), w.x);
                    ao = dot(w, half4(grass.ao, sand.ao, rock.ao, shingle.ao));
                    height = dot(w, half4(grass.height, sand.height, rock.height, shingle.height));
                    wet = input.wetAlgaeShade.x;
                    algae = input.wetAlgaeShade.y;
                    shade = input.wetAlgaeShade.z;
                }
                else algae = _ObjectAlgae * (1.0h - smoothstep(-0.4h, 0.6h, input.localY));

                // Green weed on rock in the tidal band and below, patchy rather than a flat wash.
                half weed = algae * smoothstep(0.32h, 0.62h, VastcoreNoise2D(p.xz * 0.47 + p.y) + height * 0.4h);
                albedo = lerp(albedo, half3(0.105h, 0.15h, 0.045h) * lerp(0.7h, 1.25h, macro), weed * 0.9h);
                wet = max(wet, weed);
                half3 perturbed = normalize(n + gradient * (1.0h - saturate(distance(_WorldSpaceCameraPos, p) / 220.0) * 0.8h));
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
                surface.albedo = albedo * (1.0h - shade * 0.35h);
                surface.smoothness = 1.0h - roughness;
                surface.occlusion = lerp(0.47h, 1.0h, ao) * (1.0h - shade * 0.88h) * (1.0h - input.joint * 0.5h * (1.0h - _RockObject));
                surface.alpha = 1.0h;
                half sun = MainLightRealtimeShadow(light.shadowCoord);
                half sky = 1.0h - shade * 0.9h;
                light.bakedGI = RegionIndirectDiffuse(perturbed, _MainLightPosition.xyz, sun, sky)
                    * RegionMultiBounceAO(surface.occlusion, albedo) / max(0.001h, surface.occlusion);
                half3 result = UniversalFragmentPBR(light, surface).rgb;

                // Caustics on the bed beneath the surface, fading with depth and in shadow.
                if (input.localY < 0.05 && _Clay < 0.5h)
                {
                    half fade = smoothstep(0.0h, 0.35h, -input.localY + 0.05h) * exp(-max(0.0, -input.localY) * 0.22);
                    half lit = Caustics(p.xz, time) * fade * sun * saturate(dot(perturbed, _MainLightPosition.xyz) + 0.2h);
                    result += albedo * _MainLightColor.rgb * lit * 1.35h;
                }
                return RegionOutput(RegionApplyAir(result, p), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
