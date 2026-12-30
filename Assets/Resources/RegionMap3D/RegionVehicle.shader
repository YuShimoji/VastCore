// 乗り物の共通シェーダー。全車が同じ材質の表と、同じ1枚の繰り返しテクスチャ（vehicle_detail.png、6層）を使う。
// 固有のテクスチャは持たない。頂点の色: R 遮蔽、G 縁の擦れ、B 部品ごとの一定の値（色の小さな差）。
// UV0: 実寸 m（繰り返しの模様）か、標識の層の升目。UV1: x 材質番号、y 標識の下地の材質番号。
// 材質の並びは scripts/blender/vehicle_kit.py の MATS と同じ。光・影・霞は RegionProp と同じ関数で計算する。
Shader "Vastcore/RegionVehicle"
{
    Properties
    {
        _DetailMap ("Shared detail (6 layers)", 2DArray) = "" {}
        _Paint ("Paint", Color) = (0.80, 0.30, 0.09, 1)
        _Frame ("Frame and dark panels", Color) = (0.055, 0.06, 0.068, 1)
        _Accent ("Accent", Color) = (0.86, 0.60, 0.10, 1)
        _DustColor ("Dust (display sRGB, not converted)", Vector) = (0.58, 0.53, 0.46, 1)
        _Dust ("Dust amount", Range(0, 1)) = 0.45
        _Wear ("Edge wear", Range(0, 1)) = 0.55
        _BrakeGlow ("Tail lamp glow", Range(0, 4)) = 0.15
        _LampGlow ("Head lamp glow", Range(0, 4)) = 0.6
        // xyz: 車の足元の位置（世界）、w: 1 で有効。0 は置いただけの車で、モデルの原点が接地面。地面からの高さで埃を付ける
        [HideInInspector] _VehicleBase ("Ground point under the vehicle", Vector) = (0, 0, 0, 0)
        [HideInInspector] _VehicleUp ("Vehicle up", Vector) = (0, 1, 0, 0)
        [HideInInspector] _BaseMap ("Unused (borrowed passes)", 2D) = "white" {}
        [HideInInspector] _BaseColor ("Unused (borrowed passes)", Color) = (1, 1, 1, 1)
        [HideInInspector] _Cutoff ("Unused (borrowed passes)", Float) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"

            TEXTURE2D_ARRAY(_DetailMap); SAMPLER(sampler_DetailMap);

            CBUFFER_START(UnityPerMaterial)
                half4 _Paint;
                half4 _Frame;
                half4 _Accent;
                float4 _DustColor;
                float4 _VehicleBase;
                float4 _VehicleUp;
                float4 _BaseMap_ST;
                half4 _BaseColor;
                half _Dust;
                half _Wear;
                half _BrakeGlow;
                half _LampGlow;
                half _Cutoff;
            CBUFFER_END

            #define ID_PAINT 0
            #define ID_FRAME 1
            #define ID_LENS_RED 10
            #define ID_LAMP 12
            #define ID_ACCENT 13
            #define ID_DECAL 15

            // 表示色（sRGB）と粗さ。塗装・骨格・差し色の3行は材質の色で置き換える
            static const half4 kLook[16] =
            {
                half4(1, 1, 1, 0.36), half4(1, 1, 1, 0.52), half4(0.62, 0.62, 0.61, 0.34), half4(0.20, 0.20, 0.21, 0.50),
                half4(0.115, 0.112, 0.108, 0.88), half4(0.12, 0.125, 0.13, 0.55), half4(0.17, 0.175, 0.185, 0.90), half4(0.47, 0.42, 0.31, 0.92),
                half4(0.60, 0.60, 0.59, 0.42), half4(0.10, 0.13, 0.16, 0.06), half4(0.52, 0.03, 0.03, 0.12), half4(0.80, 0.36, 0.04, 0.12),
                half4(0.80, 0.80, 0.74, 0.10), half4(1, 1, 1, 0.40), half4(0.62, 0.16, 0.06, 0.80), half4(0.5, 0.5, 0.5, 0.5)
            };
            // 金属の度合い、模様の層、1 m あたりの繰り返し、模様の強さ
            static const half4 kDetail[16] =
            {
                half4(0, 1, 1.6, 0.5), half4(0, 1, 2.2, 0.8), half4(1, 1, 2.0, 1.0), half4(0.8, 4, 3.0, 1.0),
                half4(0, 0, 5.0, 1.0), half4(0, 0, 7.0, 0.8), half4(0, 2, 6.0, 1.0), half4(0, 2, 4.0, 1.0),
                half4(1, 3, 2.6, 1.0), half4(0, 0, 1.0, 0), half4(0, 0, 1.0, 0), half4(0, 0, 1.0, 0),
                half4(0, 0, 1.0, 0), half4(0, 1, 1.6, 0.5), half4(0, 2, 8.0, 0.8), half4(0, 1, 1.0, 0)
            };
            // 縁の擦れ（下地の金属が出る量）と、塗装の透明な上塗り
            static const half2 kEdge[16] =
            {
                half2(0.75, 0.8), half2(0.60, 0.15), half2(0.35, 0), half2(0.60, 0), half2(0.10, 0), half2(0.22, 0), half2(0.10, 0), half2(0.12, 0),
                half2(0.40, 0), half2(0, 0), half2(0, 0), half2(0, 0), half2(0, 0), half2(0.70, 0.6), half2(0, 0), half2(0, 0)
            };

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float2 ids : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half3 value : TEXCOORD4;
                float3 positionOS : TEXCOORD5;
                nointerpolation float2 ids : TEXCOORD6;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = normal.normalWS;
                output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = input.uv;
                output.value = input.color.rgb;
                output.positionOS = input.positionOS.xyz;
                output.ids = input.ids;
                return output;
            }

            float Hash(float3 p) { return frac(sin(dot(p, float3(127.1, 311.7, 74.7))) * 43758.5453); }

            float Noise(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float4 a = float4(Hash(i), Hash(i + float3(1, 0, 0)), Hash(i + float3(0, 1, 0)), Hash(i + float3(1, 1, 0)));
                float4 b = float4(Hash(i + float3(0, 0, 1)), Hash(i + float3(1, 0, 1)), Hash(i + float3(0, 1, 1)), Hash(i + float3(1, 1, 1)));
                float4 c = lerp(a, b, f.z);
                float2 d = lerp(c.xz, c.yw, f.x);
                return lerp(d.x, d.y, f.y);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                int shown = (int)(input.ids.x + 0.5);
                int id = shown == ID_DECAL ? (int)(input.ids.y + 0.5) : shown;
                half4 look = kLook[id];
                half4 pattern = kDetail[id];
                half2 edge = kEdge[id];
                half3 display = id == ID_PAINT ? _Paint.rgb : id == ID_FRAME ? _Frame.rgb : id == ID_ACCENT ? _Accent.rgb : SRGBToLinear(look.rgb);
                half roughness = look.a;
                half metallic = pattern.x;
                half3 albedo = display;
                half3 geometricNormal = normalize(input.normalWS);
                half3 shade = geometricNormal;

                float2 tiled = input.uv * pattern.z + input.value.b * 7.31;
                half4 detail = SAMPLE_TEXTURE2D_ARRAY(_DetailMap, sampler_DetailMap, tiled, pattern.y);
                half4 decal = SAMPLE_TEXTURE2D_ARRAY(_DetailMap, sampler_DetailMap, input.uv, 5);
                if (shown == ID_DECAL)
                {
                    albedo = lerp(albedo, SRGBToLinear(decal.rgb), decal.a);
                    metallic *= 1.0h - decal.a;
                    roughness = lerp(roughness, 0.55h, decal.a);
                }
                else if (pattern.w > 0)
                {
                    half2 slope = (detail.rg * 2.0h - 1.0h) * pattern.w;
                    half3 bitangent = input.tangentWS.w * cross(geometricNormal, input.tangentWS.xyz);
                    shade = normalize(geometricNormal + slope.x * input.tangentWS.xyz + slope.y * bitangent);
                    roughness = saturate(roughness + (detail.b - 0.5h) * pattern.w);
                    albedo *= 1.0h + (detail.a - 0.5h) * 1.6h * pattern.w;
                }
                // 部品ごとの明るさの差。塗装は隣の板と色がずれて見えないよう小さくする
                albedo *= 1.0h + (input.value.b - 0.5h) * (id == ID_PAINT || id == ID_ACCENT ? 0.03h : 0.20h);

                // 縁の擦れ: 面取りした面だけに値があり、雑音で途切れさせる
                float grime = Noise(input.positionOS * 9.0);
                float fine = Noise(input.positionOS * 41.0);
                half worn = input.value.g * edge.x * _Wear * smoothstep(0.35, 0.75, 0.55 * grime + 0.45 * fine + 0.12);
                albedo = lerp(albedo, half3(0.34h, 0.33h, 0.31h), worn);
                metallic = lerp(metallic, 0.7h, worn);
                roughness = lerp(roughness, 0.42h, worn);

                // 埃: 地面に近い所・くぼみ・上を向いた面に、足元の地面の色で付く
                float height = _VehicleBase.w > 0.5 ? dot(input.positionWS - _VehicleBase.xyz, _VehicleUp.xyz) : input.positionOS.y;
                half low = 1.0h - smoothstep(0.10, 1.05, height + (grime - 0.5) * 0.5);
                half top = smoothstep(0.55h, 0.95h, geometricNormal.y) * 0.45h;
                half cavity = (1.0h - input.value.r) * 0.45h;
                half dust = saturate((low * 0.95h + top + cavity) * smoothstep(0.15, 0.85, 0.65 * grime + 0.35 * fine + 0.25)) * _Dust;
                bool lens = id >= 9 && id <= ID_LAMP;
                if (lens) dust *= 0.35h;
                half3 dustColor = RegionDisplayToLinear(_DustColor.rgb) * (0.85 + 0.25 * fine);
                albedo = lerp(albedo, dustColor, dust);
                metallic *= 1.0h - dust;
                roughness = lerp(roughness, 0.95h, dust);
                shade = normalize(lerp(shade, geometricNormal, dust * 0.5h));
                half coat = edge.y * (1.0h - worn) * (1.0h - dust) * (shown == ID_DECAL ? 0.4h : 1.0h);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light light = GetMainLight(shadowCoord);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(screenUV);
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(input.positionWS, geometricNormal, 0.5) : 1.0;
                half sunlit = min(light.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS);
                half direct = saturate(dot(shade, light.direction)) * sunlit * occlusion.directAmbientOcclusion;
                half indirectAO = min(occlusion.indirectAmbientOcclusion, input.value.r);
                half3 view = SafeNormalize(_WorldSpaceCameraPos - input.positionWS);
                half3 color = albedo * (1.0h - metallic) * (light.color * direct
                    + RegionIndirectDiffuse(shade, light.direction, sunlit, 1.0h) * RegionMultiBounceAO(indirectAO, albedo));
                half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                half3 specular = RegionDirectSpecular(shade, view, light.direction, light.color, direct, roughness, f0)
                    + RegionIndirectSpecular(shade, view, light.direction, light.color, roughness, f0, indirectAO, input.positionWS, screenUV, true);
                // 塗装の上塗り: 滑らかな面の反射をもう1枚重ねる
                if (coat > 0.01h)
                {
                    half3 clear = half3(0.04h, 0.04h, 0.04h);
                    half facing = saturate(dot(geometricNormal, light.direction)) * sunlit * occlusion.directAmbientOcclusion;
                    specular += coat * (RegionDirectSpecular(geometricNormal, view, light.direction, light.color, facing, 0.14h, clear)
                        + RegionIndirectSpecular(geometricNormal, view, light.direction, light.color, 0.10h, clear, indirectAO, input.positionWS, screenUV, true));
                }
                half glow = id == ID_LENS_RED ? _BrakeGlow : id == ID_LAMP ? _LampGlow : 0.0h;
                color = RegionApplyAir(color + specular + SRGBToLinear(look.rgb) * glow, input.positionWS);
                return RegionOutput(color, 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
