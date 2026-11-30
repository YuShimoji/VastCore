Shader "Vastcore/AlpineRiverWaterlineRock"
{
    Properties
    {
        [MainTexture] _BaseMap ("Rock color", 2D) = "white" {}
        [Normal] _NormalMap ("Normal (GL)", 2D) = "bump" {}
        _SurfaceMap ("Ambient occlusion R, roughness G", 2D) = "white" {}
        _NormalStrength ("Normal strength", Range(0, 2)) = 0.72
        _StoneValue ("Rock albedo multiplier", Range(0, 1)) = 1
        _ShoreWet ("Water plane slope, origin, wet band width, strength", Vector) = (0.0035, 0, 0.18, 0.82)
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
            #include "Assets/Resources/RegionMap3D/RegionAtmosphere.hlsl"
            #include "Assets/Resources/RegionMap3D/VastcoreSurfaceTech.hlsl"

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_NormalMap); SAMPLER(sampler_NormalMap);
            TEXTURE2D(_SurfaceMap); SAMPLER(sampler_SurfaceMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _ShoreWet;
                half _NormalStrength, _StoneValue;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normals = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.normalWS = normals.normalWS;
                output.tangentWS = half4(normals.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float3 world = input.positionWS;
                half3 geo = normalize(input.normalWS);
                half3 tangent = normalize(input.tangentWS.xyz);
                half3 tangentNormal = UnpackNormalScale(
                    SAMPLE_TEXTURE2D(_NormalMap, sampler_NormalMap, input.uv), _NormalStrength);
                half3 normal = normalize(mul(tangentNormal, half3x3(tangent, cross(geo, tangent) * input.tangentWS.w, geo)));
                half3 color = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).rgb;
                half luminance = dot(color, half3(0.2126h, 0.7152h, 0.0722h));
                color = lerp(color, luminance * half3(0.97h, 1.01h, 1.06h), 0.74h) * (0.65h * _StoneValue);
                half2 maps = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, input.uv).rg;
                half roughness = max(0.26h, maps.g);
                float aboveWater = world.y - (_ShoreWet.y + _ShoreWet.x * world.z);
                float band = _ShoreWet.z + 0.055 * (VastcoreNoise2D(world.xz * 9.0) - 0.5);
                half wetness = (1.0h - smoothstep(-0.018, band, aboveWater)) * _ShoreWet.w;
                VastcoreApplyPorousWetness(color, roughness, normal, geo, world, 0.5h, wetness);

                InputData light = (InputData)0;
                light.positionWS = world;
                light.normalWS = normal;
                light.viewDirectionWS = GetWorldSpaceNormalizeViewDir(world);
                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    light.shadowCoord = TransformWorldToShadowCoord(world);
                #endif
                light.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                light.shadowMask = 1.0h;
                half sun = MainLightRealtimeShadow(light.shadowCoord);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = color;
                surface.smoothness = 1.0h - VastcoreSpecularAA(normal, roughness);
                surface.occlusion = lerp(0.46h, 1.0h, maps.r);
                surface.alpha = 1.0h;
                light.bakedGI = RegionIndirectDiffuse(normal, _MainLightPosition.xyz, sun, 1.0h)
                    * RegionMultiBounceAO(surface.occlusion, color) / max(0.001h, surface.occlusion);
                return RegionOutput(RegionApplyAir(UniversalFragmentPBR(light, surface).rgb, world), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
