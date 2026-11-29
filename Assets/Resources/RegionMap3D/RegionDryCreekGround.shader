Shader "Vastcore/RegionDryCreekGround"
{
    Properties
    {
        [NoScaleOffset] _LitterColor ("Forest Floor colour", 2D) = "white" {}
        [NoScaleOffset] _LitterNormal ("Forest Floor normal", 2D) = "bump" {}
        [NoScaleOffset] _LitterRough ("Forest Floor roughness", 2D) = "white" {}
        [NoScaleOffset] _SandColor ("Sand colour detail", 2D) = "gray" {}
        [NoScaleOffset] _SandNormal ("Sand normal", 2D) = "bump" {}
        [NoScaleOffset] _SandRough ("Sand HRA", 2D) = "white" {}
        [NoScaleOffset] _WashColor ("Wash colour detail", 2D) = "gray" {}
        [NoScaleOffset] _WashNormal ("Wash normal", 2D) = "bump" {}
        [NoScaleOffset] _WashRough ("Wash HRA", 2D) = "white" {}
        [NoScaleOffset] _TalusColor ("Talus colour detail", 2D) = "gray" {}
        [NoScaleOffset] _TalusNormal ("Talus normal", 2D) = "bump" {}
        [NoScaleOffset] _TalusRough ("Talus HRA", 2D) = "white" {}
        _Clay ("Single-colour terrain", Float) = 0
        _Relief ("Photo normal and roughness", Float) = 1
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
            #pragma multi_compile_fog
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"

            TEXTURE2D(_LitterColor);  SAMPLER(sampler_LitterColor);
            TEXTURE2D(_LitterNormal);
            TEXTURE2D(_LitterRough);
            TEXTURE2D(_SandColor);
            TEXTURE2D(_SandNormal);
            TEXTURE2D(_SandRough);
            TEXTURE2D(_WashColor);
            TEXTURE2D(_WashNormal);
            TEXTURE2D(_WashRough);
            TEXTURE2D(_TalusColor);
            TEXTURE2D(_TalusNormal);
            TEXTURE2D(_TalusRough);

            CBUFFER_START(UnityPerMaterial)
            float _Clay;
            float _Relief;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half3 normalOS : NORMAL;
                half4 cover : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half fog : TEXCOORD2;
                half4 cover : TEXCOORD3;
                float4 shadow : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.fog = ComputeFogFactor(position.positionCS.z);
                output.cover = input.cover;
                output.shadow = GetShadowCoord(position);
                return output;
            }

            half3 PackedNormal(half2 packed, half strength)
            {
                half2 slope = (packed * 2 - 1) * strength;
                return half3(slope, sqrt(saturate(1 - dot(slope, slope))));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 shapeNormal = normalize(input.normalWS);
                half3 tangentNormal = half3(0, 0, 1);
                half3 colour = half3(0.32, 0.28, 0.22);
                half roughness = 0.88;
                half occlusion = 1;
                if (_Clay < 0.5)
                {
                    float2 p = input.positionWS.xz;
                    float2 stagger = 0.30 * sin(p.yx * float2(0.43, 0.39) + float2(0.0, 2.1));
                    float2 uvLitter = (p + stagger) / 2.1;
                    float2 uvSand = p / 2.0 + float2(0.31, 0.13);
                    float2 uvWash = p / 2.0 + float2(0.22, 0.51);
                    float2 uvTalus = p / 6.0 + float2(0.61, 0.22);
                    half4 cover = saturate(input.cover);
                    half litter = saturate(1 - dot(cover, half4(1, 1, 1, 1)));
                    // Surface maps store detail as a ratio in sRGB, centred at 0.5.
                    // Recover a colour with the role's source mean before URP lighting.
                    half3 sand = SRGBToLinear(SAMPLE_TEXTURE2D(_SandColor, sampler_LitterColor, uvSand).rgb * half3(1.221, 1.088, 0.860));
                    half3 track = sand * half3(0.73, 0.69, 0.65);
                    half3 gravel = SRGBToLinear(SAMPLE_TEXTURE2D(_WashColor, sampler_LitterColor, uvWash).rgb * half3(1.045, 0.954, 0.840));
                    half3 talus = SRGBToLinear(SAMPLE_TEXTURE2D(_TalusColor, sampler_LitterColor, uvTalus).rgb * half3(1.138, 1.028, 0.897));
                    half3 forest = SAMPLE_TEXTURE2D(_LitterColor, sampler_LitterColor, uvLitter).rgb;
                    half mottling = 0.87 + 0.13 * sin(p.x * 0.68 + sin(p.y * 0.49)) * sin(p.y * 0.61);
                    forest *= mottling * half3(0.87, 0.87, 0.82);
                    colour = litter * forest + cover.x * track + cover.y * sand + cover.z * gravel + cover.w * talus;
                    if (_Relief > 0.5)
                    {
                        half3 normalLitter = UnpackNormalScale(SAMPLE_TEXTURE2D(_LitterNormal, sampler_LitterColor, uvLitter), 0.78);
                        half3 normalSand = PackedNormal(SAMPLE_TEXTURE2D(_SandNormal, sampler_LitterColor, uvSand).rg, 0.46);
                        half3 normalWash = PackedNormal(SAMPLE_TEXTURE2D(_WashNormal, sampler_LitterColor, uvWash).rg, 0.89);
                        half3 normalTalus = PackedNormal(SAMPLE_TEXTURE2D(_TalusNormal, sampler_LitterColor, uvTalus).rg, 0.76);
                        tangentNormal = normalize(litter * normalLitter + (cover.x + cover.y) * normalSand +
                                                  cover.z * normalWash + cover.w * normalTalus);
                        half2 roughAndAo = (cover.x + cover.y) * SAMPLE_TEXTURE2D(_SandRough, sampler_LitterColor, uvSand).gb +
                                    cover.z * SAMPLE_TEXTURE2D(_WashRough, sampler_LitterColor, uvWash).gb +
                                    cover.w * SAMPLE_TEXTURE2D(_TalusRough, sampler_LitterColor, uvTalus).gb;
                        roughness = roughAndAo.x + litter * SAMPLE_TEXTURE2D(_LitterRough, sampler_LitterColor, uvLitter).r;
                        occlusion = lerp(0.55, 1, roughAndAo.y + litter);
                    }
                }

                half3 tangent = normalize(half3(1, 0, 0) - shapeNormal.x * shapeNormal);
                half3 bitangent = cross(tangent, shapeNormal);
                InputData lighting = (InputData)0;
                lighting.positionWS = input.positionWS;
                lighting.normalWS = normalize(mul(tangentNormal, half3x3(tangent, bitangent, shapeNormal)));
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.positionWS);
                #if defined(REQUIRES_VERTEX_SHADOW_COORD_INTERPOLATOR)
                    lighting.shadowCoord = input.shadow;
                #elif defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    lighting.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                #endif
                lighting.fogCoord = input.fog;
                half sunlit = MainLightRealtimeShadow(lighting.shadowCoord);
                if (RegionShadowsEnabled())
                    sunlit = min(sunlit, RegionSunVisibility(input.positionWS, shapeNormal, 0.0));
                lighting.bakedGI = RegionIndirectDiffuse(lighting.normalWS, _MainLightPosition.xyz, sunlit, 1.0h)
                    * (RegionMultiBounceAO(occlusion, colour) / max(occlusion, 0.001h));
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surface = (SurfaceData)0;
                surface.albedo = colour;
                surface.normalTS = tangentNormal;
                surface.smoothness = saturate(1 - max(0.6, roughness));
                surface.occlusion = occlusion;
                surface.alpha = 1;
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
