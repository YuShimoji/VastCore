Shader "Vastcore/RegionParkFoliage"
{
    Properties
    {
        [HideInInspector] _Ground ("Ground ribbon", Float) = 0
        [HideInInspector] _ParkFoliage ("Park foliage lighting", Float) = 1
        [HideInInspector] _ParkDapple ("Park canopy light gaps", Float) = 1
        [HideInInspector] _HasBark ("Has bark PBR", Float) = 0
        [NoScaleOffset] _ParkGrassAtlas ("Park meadow projections", 2D) = "white" {}
        [NoScaleOffset] _ParkLeafDetail ("Park leaf detail", 2D) = "gray" {}
        [NoScaleOffset] _BarkDiff ("Bark diffuse", 2D) = "white" {}
        [NoScaleOffset] _BarkNormal ("Bark normal", 2D) = "bump" {}
        [NoScaleOffset] _BarkRough ("Bark roughness", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry+5" }
        Cull Off
        UsePass "Vastcore/RegionWoodland/FORWARDLIT"

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            ZWrite On
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex ShadowVertex
            #pragma fragment ShadowFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Ground;
                half _ParkFoliage;
                half _ParkDapple;
            CBUFFER_END

            float3 _LightDirection;
            float3 _LightPosition;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 solarPlane : TEXCOORD0;
                half crownAlpha : TEXCOORD1;
            };

            Varyings ShadowVertex(Attributes input)
            {
                Varyings output;
                float3 worldPosition = TransformObjectToWorld(input.positionOS.xyz);
                float3 normal = TransformObjectToWorldNormal(input.normalOS);
                float3 direction = _LightDirection;
                output.crownAlpha = input.color.a;
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    direction = normalize(_LightPosition - worldPosition);
                    output.crownAlpha = 1.0h;
                #endif
                output.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(worldPosition, normal, direction)));
                // Project along the light ray so overlapping leaves share each opening in the canopy.
                output.solarPlane = worldPosition.xz - direction.xz * (worldPosition.y / max(0.12, direction.y));
                return output;
            }

            float ShadowHash(float2 p)
            {
                float3 value = frac(float3(p.xyx) * 0.1031);
                value += dot(value, value.yzx + 33.33);
                return frac((value.x + value.y) * value.z);
            }

            float ShadowNoise(float2 p)
            {
                float2 cell = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(ShadowHash(cell), ShadowHash(cell + float2(1, 0)), f.x),
                    lerp(ShadowHash(cell + float2(0, 1)), ShadowHash(cell + float2(1, 1)), f.x), f.y);
            }

            half4 ShadowFragment(Varyings input) : SV_Target
            {
                if (_ParkDapple > 0.5h && input.crownAlpha > 0.60h && input.crownAlpha < 0.90h)
                {
                    float2 worldPosition = input.solarPlane;
                    float density = 0.70 * ShadowNoise(worldPosition * 1.55) +
                        0.30 * ShadowNoise(worldPosition * 4.8 + float2(2.1, 5.7));
                    clip(density - 0.42);
                }
                return 0;
            }
            ENDHLSL
        }
    }
}
