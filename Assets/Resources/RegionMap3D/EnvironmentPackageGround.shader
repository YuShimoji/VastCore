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

            // A layer's texture coordinate with its screen derivatives. The derivatives are taken outside any branch, so the steep-slope
            // side projections can be sampled inside one and still pick the right mip level.
            struct LayerUV { float2 uv; float2 dx; float2 dy; };

            LayerUV MakeLayerUV(float2 uv)
            {
                LayerUV result;
                result.uv = uv;
                result.dx = ddx(uv);
                result.dy = ddy(uv);
                return result;
            }

            // One channel of a data map (height, roughness or AO). Maps imported as sRGB come back linearised, so re-encode them.
            half LayerData(TEXTURE2D_PARAM(map, mapSampler), LayerUV t, half storedAsSrgb)
            {
                half value = SAMPLE_TEXTURE2D_GRAD(map, mapSampler, t.uv, t.dx, t.dy).r;
                return storedAsSrgb > 0.5h ? LinearToSRGB(value) : value;
            }

            // Everything the three ground layers contribute at one projection of the world position.
            struct GroundSample
            {
                half3 soilRaw, coverRaw, aggRaw;
                half3 n0, n1, n2;
                half d0, d1Base, d1Map, d2;
                half3 layerRoughness;
                half3 layerOcclusion;
            };

            GroundSample SampleGround(LayerUV t0, LayerUV t1, LayerUV t2)
            {
                GroundSample g;
                g.soilRaw = SAMPLE_TEXTURE2D_GRAD(_Colour0, sampler_Colour0, t0.uv, t0.dx, t0.dy).rgb;
                g.coverRaw = SAMPLE_TEXTURE2D_GRAD(_Colour1, sampler_Colour0, t1.uv, t1.dx, t1.dy).rgb;
                g.aggRaw = SAMPLE_TEXTURE2D_GRAD(_Colour2, sampler_Colour0, t2.uv, t2.dx, t2.dy).rgb;
                g.n0 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_Normal0, sampler_Colour0, t0.uv, t0.dx, t0.dy), _Layer0.y);
                g.n1 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_Normal1, sampler_Colour0, t1.uv, t1.dx, t1.dy), _Layer1.y);
                g.n2 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_Normal2, sampler_Colour0, t2.uv, t2.dx, t2.dy), _Layer2.y);
                // Each layer's relief: the photo's own displacement when it has one, otherwise a guess from its colour.
                g.d0 = dot(g.soilRaw, half3(0.33h, 0.34h, 0.33h));
                g.d1Base = g.coverRaw.g * 0.7h + g.n1.z * 0.3h;
                g.d1Map = 0.0h;
                g.d2 = saturate(dot(g.aggRaw, half3(0.33h, 0.34h, 0.33h)) * 0.65h + g.n2.z * 0.35h);
                g.layerRoughness = 1.0h - half3(_Layer0.z, _Layer1.z, _Layer2.z);
                g.layerOcclusion = half3(1.0h, 1.0h, 1.0h);
                #if defined(_GROUND_LAYER_MAPS)
                    g.d0 = lerp(g.d0, LayerData(TEXTURE2D_ARGS(_Height0, sampler_Colour0), t0, _LayerSrgb0.x), _LayerMaps0.x);
                    g.d1Map = LayerData(TEXTURE2D_ARGS(_Height1, sampler_Colour0), t1, _LayerSrgb1.x);
                    g.d2 = lerp(g.d2, LayerData(TEXTURE2D_ARGS(_Height2, sampler_Colour0), t2, _LayerSrgb2.x), _LayerMaps2.x);
                    g.layerRoughness = lerp(g.layerRoughness, half3(
                        LayerData(TEXTURE2D_ARGS(_Rough0, sampler_Colour0), t0, _LayerSrgb0.y),
                        LayerData(TEXTURE2D_ARGS(_Rough1, sampler_Colour0), t1, _LayerSrgb1.y),
                        LayerData(TEXTURE2D_ARGS(_Rough2, sampler_Colour0), t2, _LayerSrgb2.y)),
                        half3(_LayerMaps0.y, _LayerMaps1.y, _LayerMaps2.y));
                    g.layerOcclusion = lerp(g.layerOcclusion, half3(
                        LayerData(TEXTURE2D_ARGS(_Occlusion0, sampler_Colour0), t0, _LayerSrgb0.z),
                        LayerData(TEXTURE2D_ARGS(_Occlusion1, sampler_Colour0), t1, _LayerSrgb1.z),
                        LayerData(TEXTURE2D_ARGS(_Occlusion2, sampler_Colour0), t2, _LayerSrgb2.z)),
                        half3(_LayerMaps0.z, _LayerMaps1.z, _LayerMaps2.z));
                #endif
                return g;
            }

            GroundSample LerpGround(GroundSample a, GroundSample b, half t)
            {
                GroundSample g;
                g.soilRaw = lerp(a.soilRaw, b.soilRaw, t);
                g.coverRaw = lerp(a.coverRaw, b.coverRaw, t);
                g.aggRaw = lerp(a.aggRaw, b.aggRaw, t);
                g.n0 = lerp(a.n0, b.n0, t);
                g.n1 = lerp(a.n1, b.n1, t);
                g.n2 = lerp(a.n2, b.n2, t);
                g.d0 = lerp(a.d0, b.d0, t);
                g.d1Base = lerp(a.d1Base, b.d1Base, t);
                g.d1Map = lerp(a.d1Map, b.d1Map, t);
                g.d2 = lerp(a.d2, b.d2, t);
                g.layerRoughness = lerp(a.layerRoughness, b.layerRoughness, t);
                g.layerOcclusion = lerp(a.layerOcclusion, b.layerOcclusion, t);
                return g;
            }

            // The three layers' texture coordinates for one projection plane q (metres), with the same slow drift that hides tiling.
            void LayerCoords(float2 q, out LayerUV t0, out LayerUV t1, out LayerUV t2)
            {
                float2 drift = 0.16 * sin(float2(q.y, q.x) * float2(0.81, 0.62));
                t0 = MakeLayerUV((q + drift) * _Layer0.x);
                t1 = MakeLayerUV((q - drift) * _Layer1.x + float2(0.24, 0.61));
                t2 = MakeLayerUV((q + drift) * _Layer2.x + float2(0.68, 0.31));
            }

            // Multi-scale world-space patchiness (macro, meso, fine) for one projection plane.
            half3 GroundPatches(float2 q)
            {
                return half3((half)VastcoreNoise2D(q * 0.055 + float2(11.3, -7.1)),
                    (half)VastcoreNoise2D(q * 0.23 + float2(-4.7, 19.2)),
                    (half)VastcoreNoise2D(q * 0.85 + float2(23.1, 5.4)));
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
                half3 geomNormal = normalize(input.normalWS);

                // Looking straight down the world XZ plane stretches the photos into brown vertical streaks wherever the terrain
                // turns to a wall. Steep faces therefore blend in the two vertical projections (x faces: Z-Y, z faces: X-Y);
                // flat ground and gentle slopes stay on the single top projection and cost what they always did.
                half sideAmount = 1.0h - smoothstep(0.45h, 0.78h, abs(geomNormal.y));
                half2 faceWeight = pow(abs(half2(geomNormal.x, geomNormal.z)), 4.0h);
                faceWeight /= max(1e-3h, faceWeight.x + faceWeight.y);

                LayerUV t0, t1, t2, x0, x1, x2, z0, z1, z2;
                LayerCoords(p, t0, t1, t2);
                LayerCoords(input.positionWS.zy, x0, x1, x2);
                LayerCoords(input.positionWS.xy, z0, z1, z2);

                GroundSample top = SampleGround(t0, t1, t2);
                GroundSample ground = top;
                GroundSample sideX = top;
                GroundSample sideZ = top;
                half3 patches = GroundPatches(p);
                [branch]
                if (sideAmount > 0.005h)
                {
                    sideX = SampleGround(x0, x1, x2);
                    sideZ = SampleGround(z0, z1, z2);
                    ground = LerpGround(top, LerpGround(sideX, sideZ, faceWeight.y), sideAmount);
                    half3 sidePatches = faceWeight.x * GroundPatches(input.positionWS.zy) + faceWeight.y * GroundPatches(input.positionWS.xy);
                    patches = lerp(patches, sidePatches, sideAmount);
                }

                half3 soil = _Tint0.rgb * lerp(ground.soilRaw, SRGBToLinear(ground.soilRaw), _Layer0.w);
                half3 cover = _Tint1.rgb * lerp(ground.coverRaw, SRGBToLinear(ground.coverRaw), _Layer1.w);
                half3 aggregate = _Tint2.rgb * lerp(ground.aggRaw, SRGBToLinear(ground.aggRaw), _Layer2.w);

                // Multi-scale world-space patchiness breaks 1-2 m texture tiling on slopes into dry-olive and damp-moss colonies.
                half macroPatch = patches.x;
                half mesoPatch = patches.y;
                half finePatch = patches.z;
                half colony = saturate(macroPatch * 0.52h + mesoPatch * 0.34h + finePatch * 0.14h);
                cover *= lerp(half3(1.13h, 0.99h, 0.78h), half3(0.84h, 0.98h, 0.84h), colony)
                    * lerp(0.86h, 1.14h, mesoPatch);
                soil *= lerp(0.91h, 1.09h, macroPatch * 0.6h + mesoPatch * 0.4h);

                // The bases and spans keep the old order (aggregate pokes through cover, cover through soil).
                half d0 = ground.d0;
                half d1 = saturate(ground.d1Base + (mesoPatch - 0.5h) * 0.16h);
                half d2 = ground.d2;
                #if defined(_GROUND_LAYER_MAPS)
                    d1 = lerp(d1, ground.d1Map, _LayerMaps1.x);
                #endif
                half3 layerRoughness = ground.layerRoughness;
                half3 layerOcclusion = ground.layerOcclusion;
                half h0 = 0.35h + 0.25h * d0;
                half h1 = 0.42h + 0.38h * d1;
                half h2 = 0.45h + 0.50h * d2;
                half3 weights = VastcoreHeightBlend3(saturate(input.paint.rgb), half3(h0, h1, h2), _BlendDepth > 0.001h ? _BlendDepth : 0.14h);

                half3 albedo = weights.x * soil + weights.y * cover + weights.z * aggregate;
                half3 bump = normalize(weights.x * top.n0 + weights.y * top.n1 + weights.z * top.n2);

                half3 axis = abs(geomNormal.x) > 0.95h ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 tangent = normalize(axis - dot(axis, geomNormal) * geomNormal);
                half3 normalWS = normalize(mul(bump, half3x3(tangent, cross(tangent, geomNormal), geomNormal)));
                [branch]
                if (sideAmount > 0.005h)
                {
                    // The wall photos' own relief, tilted along the projection axes (the same composition the rock projection uses).
                    half3 bumpX = normalize(weights.x * sideX.n0 + weights.y * sideX.n1 + weights.z * sideX.n2);
                    half3 bumpZ = normalize(weights.x * sideZ.n0 + weights.y * sideZ.n1 + weights.z * sideZ.n2);
                    half3 relief = faceWeight.x * half3(0, bumpX.y, bumpX.x) + faceWeight.y * half3(bumpZ.x, bumpZ.y, 0);
                    half3 wallNormal = normalize(geomNormal + relief - geomNormal * dot(geomNormal, relief));
                    normalWS = normalize(lerp(normalWS, wallNormal, sideAmount));
                }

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
