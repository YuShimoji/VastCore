Shader "Vastcore/EnvironmentPackageGround"
{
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"

            TEXTURE2D(_Colour0); SAMPLER(sampler_Colour0);
            TEXTURE2D(_Normal0);
            TEXTURE2D(_Colour1);
            TEXTURE2D(_Normal1);
            TEXTURE2D(_Colour2);
            TEXTURE2D(_Normal2);

            CBUFFER_START(UnityPerMaterial)
                half4 _Tint0, _Tint1, _Tint2;
                float4 _Layer0, _Layer1, _Layer2;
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
                half3 weights = saturate(input.paint.rgb);
                weights = (weights + 0.0001) / (dot(weights, half3(1, 1, 1)) + 0.0003);
                float2 p = input.positionWS.xz;
                float2 drift = 0.16 * sin(float2(p.y, p.x) * float2(0.81, 0.62));
                float2 uv0 = (p + drift) * _Layer0.x;
                float2 uv1 = (p - drift) * _Layer1.x + float2(0.24, 0.61);
                float2 uv2 = (p + drift) * _Layer2.x + float2(0.68, 0.31);
                half3 soil = SAMPLE_TEXTURE2D(_Colour0, sampler_Colour0, uv0).rgb;
                half3 cover = SAMPLE_TEXTURE2D(_Colour1, sampler_Colour0, uv1).rgb;
                half3 aggregate = SAMPLE_TEXTURE2D(_Colour2, sampler_Colour0, uv2).rgb;
                half3 albedo = weights.x * _Tint0.rgb * lerp(soil, SRGBToLinear(soil), _Layer0.w)
                             + weights.y * _Tint1.rgb * lerp(cover, SRGBToLinear(cover), _Layer1.w)
                             + weights.z * _Tint2.rgb * lerp(aggregate, SRGBToLinear(aggregate), _Layer2.w);
                half3 bump = normalize(weights.x * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal0, sampler_Colour0, uv0), _Layer0.y)
                                     + weights.y * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal1, sampler_Colour0, uv1), _Layer1.y)
                                     + weights.z * UnpackNormalScale(SAMPLE_TEXTURE2D(_Normal2, sampler_Colour0, uv2), _Layer2.y));
                half3 normal = normalize(input.normalWS);
                half3 axis = abs(normal.x) > 0.95 ? half3(0, 0, 1) : half3(1, 0, 0);
                half3 tangent = normalize(axis - dot(axis, normal) * normal);

                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.normalWS = normalize(mul(bump, half3x3(tangent, cross(tangent, normal), normal)));
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    lighting.shadowCoord = input.shadow;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                lighting.bakedGI = SampleSH(lighting.normalWS);
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                half exposure = lerp(0.55h, 1.0h, input.paint.a);
                surface.albedo = albedo * exposure;
                surface.normalTS = bump;
                surface.occlusion = lerp(0.62h, 1.0h, input.paint.a);
                surface.smoothness = dot(weights, half3(_Layer0.z, _Layer1.z, _Layer2.z));
                surface.alpha = 1;
                half4 result = UniversalFragmentPBR(lighting, surface);
                result.rgb = RegionApplyAir(result.rgb, input.positionWS);
                return result;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
