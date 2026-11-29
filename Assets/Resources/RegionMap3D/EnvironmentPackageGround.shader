Shader "Vastcore/EnvironmentPackageGround"
{
    // DS-016 Phase S1 対応版：独立環境パッケージ地面の 3層 Height Blend＋Specular AA＋DBuffer Decal＋雨天多孔質濡れ対応シェーダー。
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

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint0, _Tint1, _Tint2;
                float4 _Layer0, _Layer1, _Layer2;
                half _BlendDepth;
                half _LocalWetness;
            CBUFFER_END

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

                half3 n0 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal0, sampler_Colour0, uv0), _Layer0.y);
                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal1, sampler_Colour0, uv1), _Layer1.y);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal2, sampler_Colour0, uv2), _Layer2.y);

                half h0 = 0.35h + 0.25h * dot(soilRaw, half3(0.33h, 0.34h, 0.33h));
                half h1 = 0.42h + 0.38h * saturate(coverRaw.g * 0.7h + n1.z * 0.3h);
                half h2 = 0.45h + 0.50h * saturate(dot(aggRaw, half3(0.33h, 0.34h, 0.33h)) * 0.65h + n2.z * 0.35h);
                half3 weights = VastcoreHeightBlend3(saturate(input.paint.rgb), half3(h0, h1, h2), _BlendDepth > 0.001h ? _BlendDepth : 0.14h);

                half3 albedo = weights.x * soil + weights.y * cover + weights.z * aggregate;
                half3 bump = normalize(weights.x * n0 + weights.y * n1 + weights.z * n2);

                half3 geomNormal = normalize(input.normalWS);
                half3 axis = abs(geomNormal.x) > 0.95h ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 tangent = normalize(axis - dot(axis, geomNormal) * geomNormal);
                half3 normalWS = normalize(mul(bump, half3x3(tangent, cross(tangent, geomNormal), geomNormal)));

                half exposure = lerp(0.55h, 1.0h, input.paint.a);
                albedo *= exposure;
                half occlusion = lerp(0.62h, 1.0h, input.paint.a);
                half smoothness = dot(weights, half3(_Layer0.z, _Layer1.z, _Layer2.z));
                half roughness = 1.0h - saturate(smoothness);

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
                half3 indirectDiffuse = RegionIndirectDiffuse(lighting.normalWS, _MainLightPosition.xyz, sunlit, 1.0h);
                lighting.bakedGI = indirectDiffuse * (RegionMultiBounceAO(surface.occlusion, surface.albedo) / max(surface.occlusion, 0.001h));

                half4 result = UniversalFragmentPBR(lighting, surface);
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
