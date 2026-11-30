Shader "Vastcore/RegionWoodland"
{
    Properties
    {
        _Ground ("Ground ribbon", Float) = 0
        [HideInInspector] _ParkFoliage ("Park foliage lighting", Float) = 0
        [HideInInspector] _ParkDapple ("Park canopy light gaps", Float) = 0
        [HideInInspector] _HasBark ("Has bark PBR", Float) = 0
        [HideInInspector] _HasFoliageAtlas ("Has woodland foliage atlas", Float) = 0
        [NoScaleOffset] _ParkGrassAtlas ("Park meadow projections", 2D) = "white" {}
        [NoScaleOffset] _ParkLeafDetail ("Park leaf detail", 2D) = "gray" {}
        [NoScaleOffset] _WoodlandFoliageAtlas ("Woodland foliage atlas", 2D) = "white" {}
        [NoScaleOffset] _BarkDiff ("Bark diffuse", 2D) = "white" {}
        [NoScaleOffset] _BarkNormal ("Bark normal", 2D) = "bump" {}
        [NoScaleOffset] _BarkRough ("Bark roughness", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+5" }
        Cull Off
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"

            TEXTURE2D(_ParkGrassAtlas);
            SAMPLER(sampler_ParkGrassAtlas);
            TEXTURE2D(_ParkLeafDetail);
            SAMPLER(sampler_ParkLeafDetail);
            TEXTURE2D(_WoodlandFoliageAtlas);
            SAMPLER(sampler_WoodlandFoliageAtlas);
            TEXTURE2D(_BarkDiff);
            SAMPLER(sampler_BarkDiff);
            TEXTURE2D(_BarkNormal);
            SAMPLER(sampler_BarkNormal);
            TEXTURE2D(_BarkRough);
            SAMPLER(sampler_BarkRough);

            CBUFFER_START(UnityPerMaterial)
                half _Ground;
                half _ParkFoliage;
                half _ParkDapple;
                half _HasBark;
                half _HasFoliageAtlas;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : COLOR;
                float2 uv : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color;
                output.uv = input.uv;
                return output;
            }

            float Grain(float2 position)
            {
                float3 p = frac(float3(position.xyx) * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float Noise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Grain(cell), Grain(cell + float2(1,0)), f.x),
                    lerp(Grain(cell + float2(0,1)), Grain(cell + float2(1,1)), f.x), f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 n = normalize(input.normalWS);
                half3 tint = input.color.rgb;
                if (_Ground > 0.5h)
                {
                    float2 p = input.positionWS.xz;
                    float footprint = max(length(ddx(p)), length(ddy(p)));
                    float grain = Noise(p * 20.0) * (1.0h - smoothstep(0.03, 0.13, footprint));
                    float mottling = Noise(p * 4.7 + float2(0.2, 1.1));
                    clip(input.color.a - lerp(0.21, 0.74, Noise(p * 5.5)));
                    tint *= 0.82h + grain * 0.16h + mottling * 0.25h;
                }
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(input.positionWS, n, 0.5) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS);
                float3 viewDir = SafeNormalize(_WorldSpaceCameraPos - input.positionWS);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);

                half3 albedo = RegionDisplayToLinear(tint);
                half roughness = 0.85h;
                bool isBark = (_Ground < 0.5h && _HasBark > 0.5h && input.color.a >= 0.90h);
                if (isBark)
                {
                    float3 wp = input.positionWS;
                    half3 blend = pow(abs(n), 4.0h);
                    blend /= max(blend.x + blend.y + blend.z, 1e-4h);
                    float2 uvX = wp.zy * float2(0.85, 0.83);
                    float2 uvY = wp.xz * 0.85;
                    float2 uvZ = wp.xy * float2(0.85, 0.83);
                    half3 diffX = SAMPLE_TEXTURE2D(_BarkDiff, sampler_BarkDiff, uvX).rgb;
                    half3 diffY = SAMPLE_TEXTURE2D(_BarkDiff, sampler_BarkDiff, uvY).rgb;
                    half3 diffZ = SAMPLE_TEXTURE2D(_BarkDiff, sampler_BarkDiff, uvZ).rgb;
                    half3 barkDiff = RegionToLinear(diffX * blend.x + diffY * blend.y + diffZ * blend.z);
                    half3 nX = UnpackNormal(SAMPLE_TEXTURE2D(_BarkNormal, sampler_BarkNormal, uvX));
                    half3 nY = UnpackNormal(SAMPLE_TEXTURE2D(_BarkNormal, sampler_BarkNormal, uvY));
                    half3 nZ = UnpackNormal(SAMPLE_TEXTURE2D(_BarkNormal, sampler_BarkNormal, uvZ));
                    half3 barkN = normalize(
                        half3(0, nX.y, nX.x) * blend.x +
                        half3(nY.x, 0, nY.y) * blend.y +
                        half3(nZ.x, nZ.y, 0) * blend.z + n * 1.15h);
                    n = normalize(lerp(n, barkN, 0.72h));
                    half rX = SAMPLE_TEXTURE2D(_BarkRough, sampler_BarkRough, uvX).r;
                    half rY = SAMPLE_TEXTURE2D(_BarkRough, sampler_BarkRough, uvY).r;
                    half rZ = SAMPLE_TEXTURE2D(_BarkRough, sampler_BarkRough, uvZ).r;
                    roughness = saturate(rX * blend.x + rY * blend.y + rZ * blend.z);
                    // Preserve trunk species tint while injecting real photographic bark grain.
                    albedo = barkDiff * (0.48h + 1.05h * albedo);
                }

                // Woodland and park foliage use vertex alpha to distinguish textured grass projections (<0.60),
                // solid leaves/needles (0.60..0.90), and bark/trunks (>=0.90).
                if (_ParkFoliage > 0.5h && input.color.a < 0.90h)
                {
                    half sssStrength = 0.28h;
                    if (input.color.a < 0.50h)
                    {
                        half4 tuft = SAMPLE_TEXTURE2D(_ParkGrassAtlas, sampler_ParkGrassAtlas, input.uv);
                        clip(tuft.a - 0.32h);
                        albedo = RegionToLinear(tuft.rgb) * (0.55h + 0.95h * tint);
                        sssStrength = 0.22h;
                    }
                    else if (input.color.a < 0.68h && _HasFoliageAtlas > 0.5h)
                    {
                        half4 card = SAMPLE_TEXTURE2D(_WoodlandFoliageAtlas, sampler_WoodlandFoliageAtlas, input.uv);
                        clip(card.a - 0.36h);
                        albedo = RegionToLinear(card.rgb) * (0.36h + 0.92h * albedo);
                        sssStrength = 0.34h;
                    }
                    else
                    {
                        float2 veinUv = 1.25 * input.positionWS.xz + input.positionWS.y * float2(0.31, -0.23);
                        half vein = RegionToLinear(SAMPLE_TEXTURE2D(_ParkLeafDetail, sampler_ParkLeafDetail, veinUv).rgb).g;
                        albedo *= 0.80h + 0.96h * vein;
                        sssStrength = 0.30h;
                    }
                    half indirectAO = lerp(0.84h, 1.0h, occlusion.indirectAmbientOcclusion);
                    half3 surface = RegionFoliageLighting(albedo, n, (half3)viewDir, sun.direction, sun.color,
                        sunlit * lerp(0.86h, 1.0h, occlusion.directAmbientOcclusion), 1.12h, indirectAO, 0.42h, sssStrength);
                    return RegionOutput(RegionApplyAir(surface, input.positionWS), 1.0h);
                }

                if (_Ground < 0.5h && input.color.a < 0.90h)
                {
                    half indirectAO = lerp(0.84h, 1.0h, occlusion.indirectAmbientOcclusion);
                    half3 surface = RegionFoliageLighting(albedo, n, (half3)viewDir, sun.direction, sun.color,
                        sunlit * lerp(0.86h, 1.0h, occlusion.directAmbientOcclusion), 1.12h, indirectAO, 0.36h, 0.26h);
                    return RegionOutput(RegionApplyAir(surface, input.positionWS), 1.0h);
                }

                half direct = saturate(dot(n, sun.direction)) * sunlit * occlusion.directAmbientOcclusion;
                half indirectAO = occlusion.indirectAmbientOcclusion;
                half3 indirectDiffuse = RegionIndirectDiffuse(n, sun.direction, sunlit, 1.0h)
                    * RegionMultiBounceAO(indirectAO, albedo);
                half3 surface = albedo * (sun.color * direct + indirectDiffuse);
                half3 f0 = half3(0.03h, 0.03h, 0.03h);
                surface += RegionDirectSpecular(n, (half3)viewDir, sun.direction, sun.color, direct, roughness, f0);
                surface += RegionIndirectSpecular(n, (half3)viewDir, sun.direction, sun.color,
                    roughness, f0, indirectAO, input.positionWS, screenUV, false);
                return RegionOutput(RegionApplyAir(surface, input.positionWS), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull Off
            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_ParkGrassAtlas); SAMPLER(sampler_ParkGrassAtlas);
            TEXTURE2D(_WoodlandFoliageAtlas); SAMPLER(sampler_WoodlandFoliageAtlas);
            CBUFFER_START(UnityPerMaterial)
                half _Ground;
                half _ParkFoliage;
                half _ParkDapple;
                half _HasBark;
                half _HasFoliageAtlas;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half alpha : TEXCOORD1; float2 uv : TEXCOORD2; };

            Varyings DepthVert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.alpha = input.color.a;
                o.uv = input.uv;
                return o;
            }

            float DepthGrain(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }
            float DepthNoise(float2 p)
            {
                float2 c = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(DepthGrain(c), DepthGrain(c + float2(1,0)), f.x),
                    lerp(DepthGrain(c + float2(0,1)), DepthGrain(c + float2(1,1)), f.x), f.y);
            }

            half DepthFrag(Varyings i) : SV_Target
            {
                if (_Ground > 0.5h)
                    clip(i.alpha - lerp(0.21, 0.74, DepthNoise(i.positionWS.xz * 5.5)));
                else if (_ParkFoliage > 0.5h && i.alpha < 0.90h)
                {
                    if (i.alpha < 0.50h)
                        clip(SAMPLE_TEXTURE2D(_ParkGrassAtlas, sampler_ParkGrassAtlas, i.uv).a - 0.32h);
                    else if (i.alpha < 0.68h && _HasFoliageAtlas > 0.5h)
                        clip(SAMPLE_TEXTURE2D(_WoodlandFoliageAtlas, sampler_WoodlandFoliageAtlas, i.uv).a - 0.36h);
                }
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On
            Cull Off
            HLSLPROGRAM
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Packing.hlsl"

            TEXTURE2D(_ParkGrassAtlas); SAMPLER(sampler_ParkGrassAtlas);
            TEXTURE2D(_WoodlandFoliageAtlas); SAMPLER(sampler_WoodlandFoliageAtlas);
            CBUFFER_START(UnityPerMaterial)
                half _Ground;
                half _ParkFoliage;
                half _ParkDapple;
                half _HasBark;
                half _HasFoliageAtlas;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half alpha : TEXCOORD2; float2 uv : TEXCOORD3; };

            Varyings NormalsVert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.alpha = input.color.a;
                o.uv = input.uv;
                return o;
            }

            float NormalsGrain(float2 p)
            {
                float3 q = frac(float3(p.xyx) * 0.1031);
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }
            float NormalsNoise(float2 p)
            {
                float2 c = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(NormalsGrain(c), NormalsGrain(c + float2(1,0)), f.x),
                    lerp(NormalsGrain(c + float2(0,1)), NormalsGrain(c + float2(1,1)), f.x), f.y);
            }

            half4 NormalsFrag(Varyings i) : SV_Target
            {
                if (_Ground > 0.5h)
                    clip(i.alpha - lerp(0.21, 0.74, NormalsNoise(i.positionWS.xz * 5.5)));
                else if (_ParkFoliage > 0.5h && i.alpha < 0.90h)
                {
                    if (i.alpha < 0.50h)
                        clip(SAMPLE_TEXTURE2D(_ParkGrassAtlas, sampler_ParkGrassAtlas, i.uv).a - 0.32h);
                    else if (i.alpha < 0.68h && _HasFoliageAtlas > 0.5h)
                        clip(SAMPLE_TEXTURE2D(_WoodlandFoliageAtlas, sampler_WoodlandFoliageAtlas, i.uv).a - 0.36h);
                }
                float3 normalWS = normalize(i.normalWS);
                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 oct = PackNormalOctQuadEncode(normalWS);
                    return half4(PackFloat2To888(saturate(oct * 0.5 + 0.5)), 0);
                #else
                    return half4(normalWS, 0);
                #endif
            }
            ENDHLSL
        }
    }
}
