Shader "Vastcore/RegionMap/Fractured Rock Impostor"
{
    Properties
    {
        [NoScaleOffset] _RockAlbedo("Albedo", 2DArray) = "" {}
        [NoScaleOffset] _RockNormals("Object normals", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "RegionAtmosphere.hlsl"
        #include "RegionShadows.hlsl"
        TEXTURE2D_ARRAY(_RockAlbedo); SAMPLER(sampler_RockAlbedo);
        TEXTURE2D_ARRAY(_RockNormals); SAMPLER(sampler_RockNormals);

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            nointerpolation float3 views : TEXCOORD1;
            float3 positionWS : TEXCOORD2;
            half fogCoord : TEXCOORD3;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        Varyings Vert(Attributes input)
        {
            UNITY_SETUP_INSTANCE_ID(input);
            Varyings output;
            UNITY_TRANSFER_INSTANCE_ID(input, output);
            float3 centerWS = TransformObjectToWorld(float3(0, 0, 0));
            float3 eye = GetCameraPositionWS() - centerWS;
            float3 right = cross(eye, float3(0, 1, 0));
            right = dot(right, right) > 1e-6 ? normalize(right) : UNITY_MATRIX_V[0].xyz;
            float3 up = cross(right, normalize(eye));
            float halfSize = length(GetObjectToWorldMatrix()._m00_m10_m20);
            output.positionWS = centerWS + halfSize * (right * input.positionOS.x + up * input.positionOS.y);
            output.positionCS = TransformWorldToHClip(output.positionWS);
            output.uv = input.uv;
            output.fogCoord = ComputeFogFactor(output.positionCS.z);

            float3 localEye = TransformWorldToObjectDir(eye, false);
            float azimuth = frac(atan2(localEye.x, localEye.z) / TWO_PI) * 12;
            float column = floor(azimuth);
            float elevation = atan2(localEye.y, length(localEye.xz));
            float row = elevation < 0.31415927 ? 0 : elevation < 0.69813170 ? 12 : 24;
            output.views = float3(row + column, row + fmod(column + 1, 12), azimuth - column);
            return output;
        }

        half2 ReadCoverage(Varyings input, out half4 a, out half4 b)
        {
            a = SAMPLE_TEXTURE2D_ARRAY(_RockAlbedo, sampler_RockAlbedo, input.uv, input.views.x);
            b = SAMPLE_TEXTURE2D_ARRAY(_RockAlbedo, sampler_RockAlbedo, input.uv, input.views.y);
            half2 weights = half2((1 - input.views.z) * a.a, input.views.z * b.a);
            clip(weights.x + weights.y - 0.48);
            return weights / (weights.x + weights.y);
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 a, b;
                half2 weights = ReadCoverage(input, a, b);
                half3 color = RegionToLinear(a.rgb * weights.x + b.rgb * weights.y);
                half3 na = SAMPLE_TEXTURE2D_ARRAY(_RockNormals, sampler_RockNormals, input.uv, input.views.x).rgb * 2 - 1;
                half3 nb = SAMPLE_TEXTURE2D_ARRAY(_RockNormals, sampler_RockNormals, input.uv, input.views.y).rgb * 2 - 1;
                half3 normalWS = normalize(TransformObjectToWorldNormal(na * weights.x + nb * weights.y));
                Light sun = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(input.positionWS, normalWS, 2.0) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS);
                half direct = saturate(dot(normalWS, sun.direction)) * sunlit * occlusion.directAmbientOcclusion;
                half3 indirect = RegionIndirectDiffuse(normalWS, sun.direction, sunlit, 1.0h)
                    * RegionMultiBounceAO(occlusion.indirectAmbientOcclusion, color);
                half3 lit = color * (sun.color * direct + indirect);
                return RegionOutput(RegionApplyAir(lit, input.positionWS), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragDepth
            #pragma multi_compile_instancing
            half FragDepth(Varyings input) : SV_Target
            {
                half4 a, b;
                ReadCoverage(input, a, b);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode"="DepthNormalsOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment FragNormals
            #pragma multi_compile_instancing
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            half4 FragNormals(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                half4 a, b;
                half2 weights = ReadCoverage(input, a, b);
                half3 na = SAMPLE_TEXTURE2D_ARRAY(_RockNormals, sampler_RockNormals, input.uv, input.views.x).rgb * 2 - 1;
                half3 nb = SAMPLE_TEXTURE2D_ARRAY(_RockNormals, sampler_RockNormals, input.uv, input.views.y).rgb * 2 - 1;
                float3 normalWS = TransformObjectToWorldNormal(na * weights.x + nb * weights.y);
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
