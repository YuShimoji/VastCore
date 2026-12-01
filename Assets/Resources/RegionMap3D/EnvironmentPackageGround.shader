Shader "Vastcore/EnvironmentPackageGround"
{
    // DS-016 Phase S1 対応版：独立環境パッケージ地面の 3層 Height Blend＋Specular AA＋DBuffer Decal＋雨天多孔質濡れ対応シェーダー。
    // _GROUND_LAYER_MAPS の時は、各層の写真素材の高さ（Displacement）・粗さ・AO を読む（RegionEnvironmentPackageMenu が色の画像の隣から自動で解決する）。
    // 無い層は従来どおり色の明るさから高さを推定し、粗さは _Layer の z、AO は 1。
    Properties
    {
        [NoScaleOffset] _Colour0 ("Soil colour", 2D) = "white" {}
        [NoScaleOffset][Normal] _Normal0 ("Soil normal", 2D) = "bump" {}
        [NoScaleOffset] _Colour1 ("Ground cover colour", 2D) = "white" {}
        [NoScaleOffset][Normal] _Normal1 ("Ground cover normal", 2D) = "bump" {}
        [NoScaleOffset] _Colour2 ("Aggregate colour", 2D) = "white" {}
        [NoScaleOffset][Normal] _Normal2 ("Aggregate normal", 2D) = "bump" {}
        _Tint0 ("Soil tint", Color) = (1, 1, 1, 1)
        _Tint1 ("Cover tint", Color) = (1, 1, 1, 1)
        _Tint2 ("Aggregate tint", Color) = (1, 1, 1, 1)
        _Layer0 ("Soil repeats/m, normal strength, smoothness", Vector) = (0.6, 0.65, 0.2, 0)
        _Layer1 ("Cover repeats/m, normal strength, smoothness", Vector) = (0.6, 0.65, 0.2, 0)
        _Layer2 ("Aggregate repeats/m, normal strength, smoothness", Vector) = (0.6, 0.65, 0.2, 0)
        [NoScaleOffset] _Height0 ("Soil height", 2D) = "grey" {}
        [NoScaleOffset] _Rough0 ("Soil roughness", 2D) = "white" {}
        [NoScaleOffset] _Occlusion0 ("Soil AO", 2D) = "white" {}
        [NoScaleOffset] _Height1 ("Cover height", 2D) = "grey" {}
        [NoScaleOffset] _Rough1 ("Cover roughness", 2D) = "white" {}
        [NoScaleOffset] _Occlusion1 ("Cover AO", 2D) = "white" {}
        [NoScaleOffset] _Height2 ("Aggregate height", 2D) = "grey" {}
        [NoScaleOffset] _Rough2 ("Aggregate roughness", 2D) = "white" {}
        [NoScaleOffset] _Occlusion2 ("Aggregate AO", 2D) = "white" {}
        _LayerMaps0 ("Soil has height, roughness, AO", Vector) = (0, 0, 0, 0)
        _LayerMaps1 ("Cover has height, roughness, AO", Vector) = (0, 0, 0, 0)
        _LayerMaps2 ("Aggregate has height, roughness, AO", Vector) = (0, 0, 0, 0)
        _LayerSrgb0 ("Soil maps stored as sRGB (height, roughness, AO)", Vector) = (0, 0, 0, 0)
        _LayerSrgb1 ("Cover maps stored as sRGB (height, roughness, AO)", Vector) = (0, 0, 0, 0)
        _LayerSrgb2 ("Aggregate maps stored as sRGB (height, roughness, AO)", Vector) = (0, 0, 0, 0)
        _BlendDepth ("Height blend sharpness", Range(0.04, 0.5)) = 0.14
        _LocalWetness ("Local surface wetness", Range(0, 1)) = 0.0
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
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma shader_feature_local_fragment _GROUND_LAYER_MAPS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            TEXTURE2D(_Colour0); SAMPLER(sampler_Colour0);
            TEXTURE2D(_Normal0);
            TEXTURE2D(_Colour1);
            TEXTURE2D(_Normal1);
            TEXTURE2D(_Colour2);
            TEXTURE2D(_Normal2);
            TEXTURE2D(_Height0); TEXTURE2D(_Rough0); TEXTURE2D(_Occlusion0);
            TEXTURE2D(_Height1); TEXTURE2D(_Rough1); TEXTURE2D(_Occlusion1);
            TEXTURE2D(_Height2); TEXTURE2D(_Rough2); TEXTURE2D(_Occlusion2);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint0, _Tint1, _Tint2;
                float4 _Layer0, _Layer1, _Layer2;
                half _BlendDepth;
                half _LocalWetness;
                half4 _LayerMaps0, _LayerMaps1, _LayerMaps2;
                half4 _LayerSrgb0, _LayerSrgb1, _LayerSrgb2;
            CBUFFER_END

            // One channel of a data map (height, roughness or AO). Maps imported as sRGB come back linearised, so re-encode them.
            half LayerData(TEXTURE2D_PARAM(map, mapSampler), float2 uv, half storedAsSrgb)
            {
                half value = SAMPLE_TEXTURE2D(map, mapSampler, uv).r;
                return storedAsSrgb > 0.5h ? LinearToSRGB(value) : value;
            }

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                half4 paint : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 paint : TEXCOORD2;
                float4 shadow : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.shadow = GetShadowCoord(pos);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.paint = input.paint;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 p = input.positionWS.xz;
                float2 drift = 0.16 * sin(float2(p.y, p.x) * float2(0.81, 0.62));
                float2 uv0 = (p + drift) * _Layer0.x;
                float2 uv1 = (p - drift) * _Layer1.x + float2(0.24, 0.61);
                float2 uv2 = (p + drift) * _Layer2.x + float2(0.68, 0.31);

                half3 soilRaw = SAMPLE_TEXTURE2D(_Colour0, sampler_Colour0, uv0).rgb;
                half3 coverRaw = SAMPLE_TEXTURE2D(_Colour1, sampler_Colour0, uv1).rgb;
                half3 aggRaw = SAMPLE_TEXTURE2D(_Colour2, sampler_Colour0, uv2).rgb;

                half3 soil = _Tint0.rgb * lerp(soilRaw, SRGBToLinear(soilRaw), _Layer0.w);
                half3 cover = _Tint1.rgb * lerp(coverRaw, SRGBToLinear(coverRaw), _Layer1.w);
                half3 aggregate = _Tint2.rgb * lerp(aggRaw, SRGBToLinear(aggRaw), _Layer2.w);

                // Multi-scale world-space patchiness breaks 1-2 m texture tiling on slopes into dry-olive and damp-moss colonies.
                half macroPatch = (half)VastcoreNoise2D(p * 0.055 + float2(11.3, -7.1));
                half mesoPatch = (half)VastcoreNoise2D(p * 0.23 + float2(-4.7, 19.2));
                half finePatch = (half)VastcoreNoise2D(p * 0.85 + float2(23.1, 5.4));
                half colony = saturate(macroPatch * 0.52h + mesoPatch * 0.34h + finePatch * 0.14h);
                cover *= lerp(half3(1.13h, 0.99h, 0.78h), half3(0.84h, 0.98h, 0.84h), colony)
                    * lerp(0.86h, 1.14h, mesoPatch);
                soil *= lerp(0.91h, 1.09h, macroPatch * 0.6h + mesoPatch * 0.4h);

                half3 n0 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal0, sampler_Colour0, uv0), _Layer0.y);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal1, sampler_Colour0, uv1), _Layer1.y);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal2, sampler_Colour0, uv2), _Layer2.y);

                // Each layer's relief: the photo's own displacement when it has one, otherwise a guess from its colour.
                // The bases and spans keep the old order (aggregate pokes through cover, cover through soil).
                half d0 = dot(soilRaw, half3(0.33h, 0.34h, 0.33h));
                half d1 = saturate(coverRaw.g * 0.7h + n1.z * 0.3h + (mesoPatch - 0.5h) * 0.16h);
                half d2 = saturate(dot(aggRaw, half3(0.33h, 0.34h, 0.33h)) * 0.65h + n2.z * 0.35h);
                half3 layerRoughness = 1.0h - half3(_Layer0.z, _Layer1.z, _Layer2.z);
                half3 layerOcclusion = half3(1.0h, 1.0h, 1.0h);
                #if defined(_GROUND_LAYER_MAPS)
                    d0 = lerp(d0, LayerData(TEXTURE2D_ARGS(_Height0, sampler_Colour0), uv0, _LayerSrgb0.x), _LayerMaps0.x);
                    d1 = lerp(d1, LayerData(TEXTURE2D_ARGS(_Height1, sampler_Colour0), uv1, _LayerSrgb1.x), _LayerMaps1.x);
                    d2 = lerp(d2, LayerData(TEXTURE2D_ARGS(_Height2, sampler_Colour0), uv2, _LayerSrgb2.x), _LayerMaps2.x);
                    layerRoughness = lerp(layerRoughness, half3(
                        LayerData(TEXTURE2D_ARGS(_Rough0, sampler_Colour0), uv0, _LayerSrgb0.y),
                        LayerData(TEXTURE2D_ARGS(_Rough1, sampler_Colour0), uv1, _LayerSrgb1.y),
                        LayerData(TEXTURE2D_ARGS(_Rough2, sampler_Colour0), uv2, _LayerSrgb2.y)),
                        half3(_LayerMaps0.y, _LayerMaps1.y, _LayerMaps2.y));
                    layerOcclusion = lerp(layerOcclusion, half3(
                        LayerData(TEXTURE2D_ARGS(_Occlusion0, sampler_Colour0), uv0, _LayerSrgb0.z),
                        LayerData(TEXTURE2D_ARGS(_Occlusion1, sampler_Colour0), uv1, _LayerSrgb1.z),
                        LayerData(TEXTURE2D_ARGS(_Occlusion2, sampler_Colour0), uv2, _LayerSrgb2.z)),
                        half3(_LayerMaps0.z, _LayerMaps1.z, _LayerMaps2.z));
                #endif
                half h0 = 0.35h + 0.25h * d0;
                half h1 = 0.42h + 0.38h * d1;
                half h2 = 0.45h + 0.50h * d2;
                half3 weights = VastcoreHeightBlend3(saturate(input.paint.rgb), half3(h0, h1, h2), _BlendDepth > 0.001h ? _BlendDepth : 0.14h);

                half3 albedo = weights.x * soil + weights.y * cover + weights.z * aggregate;
                half3 bump = normalize(weights.x * n0 + weights.y * n1 + weights.z * n2);

                half3 geomNormal = normalize(input.normalWS);
                half3 axis = abs(geomNormal.x) > 0.95h ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 tangent = normalize(axis - dot(axis, geomNormal) * geomNormal);
                half3 normalWS = normalize(mul(bump, half3x3(tangent, cross(tangent, geomNormal), geomNormal)));

                half exposure = lerp(0.55h, 1.0h, input.paint.a);
                albedo *= exposure;
                half occlusion = lerp(0.62h, 1.0h, input.paint.a) * dot(weights, layerOcclusion);
                half roughness = saturate(dot(weights, layerRoughness));

                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.normalWS = normalWS;
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    lighting.shadowCoord = input.shadow;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = albedo;
                surface.normalTS = bump;
                surface.occlusion = occlusion;
                surface.smoothness = 1.0h - roughness;
                surface.alpha = 1;

                #if defined(_DBUFFER)
                    ApplyDecalToSurfaceData(input.positionCS, surface, lighting);
                #endif

                half postRoughness = 1.0h - surface.smoothness;
                half microHeight = dot(weights, half3(h0, h1, h2));
                VastcoreApplyPorousWetness(surface.albedo, postRoughness, lighting.normalWS, geomNormal, input.positionWS, microHeight, _LocalWetness);
                postRoughness = VastcoreSpecularAA(lighting.normalWS, postRoughness);
                surface.smoothness = 1.0h - postRoughness;
                half sunlit = MainLightRealtimeShadow(lighting.shadowCoord);
                if (RegionShadowsEnabled())
                    sunlit = min(sunlit, RegionSunVisibility(input.positionWS, geomNormal, 0.0));
                half cloud = RegionCloudShadow(input.positionWS);
                sunlit *= cloud;
                half3 indirectDiffuse = RegionIndirectDiffuse(lighting.normalWS, _MainLightPosition.xyz, sunlit, 1.0h);
                lighting.bakedGI = indirectDiffuse * (RegionMultiBounceAO(surface.occlusion, surface.albedo) / max(surface.occlusion, 0.001h));

                half4 result = UniversalFragmentPBR(lighting, surface);
                // A cloud shadow takes away part of the direct sun that UniversalFragmentPBR has already added.
                [branch]
                if (cloud < 0.999h)
                {
                    BRDFData brdf;
                    InitializeBRDFData(surface, brdf);
                    Light sun = GetMainLight(lighting.shadowCoord, lighting.positionWS, lighting.shadowMask);
                    result.rgb -= LightingPhysicallyBased(brdf, sun, lighting.normalWS, lighting.viewDirectionWS) * (1.0h - cloud);
                }
                result.rgb = RegionApplyAir(result.rgb, input.positionWS);
                return RegionOutput(result.rgb, result.a);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
