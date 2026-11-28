Shader "Vastcore/RegionWoodland"
{
    Properties
    {
        _Ground ("Ground ribbon", Float) = 0
        [HideInInspector] _ParkFoliage ("Park foliage lighting", Float) = 0
        [HideInInspector] _ParkDapple ("Park canopy light gaps", Float) = 0
        [NoScaleOffset] _ParkGrassAtlas ("Park meadow projections", 2D) = "white" {}
        [NoScaleOffset] _ParkLeafDetail ("Park leaf detail", 2D) = "gray" {}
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
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"

            TEXTURE2D(_ParkGrassAtlas);
            SAMPLER(sampler_ParkGrassAtlas);
            TEXTURE2D(_ParkLeafDetail);
            SAMPLER(sampler_ParkLeafDetail);

            CBUFFER_START(UnityPerMaterial)
                half _Ground;
                half _ParkFoliage;
                half _ParkDapple;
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
                half up = n.y * 0.5h + 0.5h;
                half direct = 0.77h * saturate(dot(n, sun.direction) * 0.83h + 0.17h) * sun.shadowAttenuation;
                half3 illumination = lerp(half3(0.26h, 0.28h, 0.25h), half3(0.50h, 0.53h, 0.45h), up) + direct * sun.color;
                half3 albedo = RegionDisplayToLinear(tint);
                // Park foliage uses vertex alpha to distinguish textured grass projections
                // from solid leaves and stems. Both receive the scene's directional shadows.
                if (_ParkFoliage > 0.5h && input.color.a < 0.90h)
                {
                    half exposure = dot(n, sun.direction);
                    half diffuse = saturate(exposure * 0.67h + 0.32h);
                    half throughLeaf = saturate(0.28h - exposure * 0.51h);
                    half3 bounce = lerp(half3(0.29h, 0.33h, 0.27h), half3(0.50h, 0.53h, 0.43h), up);
                    illumination = bounce + sun.color * sun.shadowAttenuation *
                        (0.64h * diffuse + half3(0.19h, 0.22h, 0.08h) * throughLeaf);
                    if (input.color.a < 0.60h)
                    {
                        half4 tuft = SAMPLE_TEXTURE2D(_ParkGrassAtlas, sampler_ParkGrassAtlas, input.uv);
                        clip(tuft.a - 0.32h);
                        albedo = RegionToLinear(tuft.rgb) * (0.55h + 0.95h * tint);
                    }
                    else
                    {
                        float2 veinUv = 1.25 * input.positionWS.xz + input.positionWS.y * float2(0.31, -0.23);
                        half vein = RegionToLinear(SAMPLE_TEXTURE2D(_ParkLeafDetail, sampler_ParkLeafDetail, veinUv).rgb).g;
                        albedo *= 0.88h + 0.88h * vein;
                    }
                }
                half3 surface = albedo * illumination;
                return RegionOutput(RegionApplyAir(surface, input.positionWS), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
    }
}
