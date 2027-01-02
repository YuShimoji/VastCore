// 自前のキャラクター用。2 段の陰影と輪郭線で設定画の絵柄に寄せる。光・霞・雲の影は地形や Props と同じ式を通す。
// _BaseMap: rgb 色、a 光る強さ。頂点色: r 艶、g 輪郭線の太さ（0.5 で標準）、b 顔の影の弱さ。
Shader "Vastcore/RegionCharacter"
{
    Properties
    {
        [MainTexture] _BaseMap ("Color (a: glow)", 2D) = "white" {}
        [MainColor] _BaseColor ("Tint", Color) = (1,1,1,1)
        _ShadeTint ("Shade tint", Color) = (0.74, 0.69, 0.82, 1)
        _OutlineColor ("Outline tint", Color) = (0.20, 0.16, 0.22, 1)
        _OutlineWidth ("Outline width (m)", Float) = 0.0022
        _Glow ("Glow", Float) = 1.6
        [HideInInspector] _Cutoff ("Cutoff", Float) = 0.5
        [HideInInspector] _Cull ("Cull", Float) = 0
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
    #include "Assets/Resources/RegionMap3D/RegionAtmosphere.hlsl"
    #include "Assets/Resources/RegionMap3D/RegionShadows.hlsl"

    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
    CBUFFER_START(UnityPerMaterial)
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half4 _ShadeTint;
        half4 _OutlineColor;
        float _OutlineWidth;
        half _Glow;
        half _Cutoff;
    CBUFFER_END

    struct Attributes
    {
        float4 positionOS : POSITION;
        float3 normalOS : NORMAL;
        float2 uv : TEXCOORD0;
        half4 color : COLOR;
    };

    struct Varyings
    {
        float4 positionCS : SV_POSITION;
        float3 positionWS : TEXCOORD0;
        half3 normalWS : TEXCOORD1;
        float2 uv : TEXCOORD2;
        half4 color : COLOR;
    };

    // 光と影の両方で同じ量を使う
    void CharacterLight(float3 positionWS, half3 normal, out Light light, out half sunlit)
    {
        light = GetMainLight(TransformWorldToShadowCoord(positionWS));
        half terrain = RegionShadowsEnabled() ? RegionSunVisibility(positionWS, normal, 0.5) : 1.0h;
        sunlit = min(light.shadowAttenuation, terrain) * RegionCloudShadow(positionWS);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input, bool front : SV_IsFrontFace) : SV_Target
            {
                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = RegionToLinear(base.rgb) * _BaseColor.rgb;
                half3 normal = normalize(input.normalWS) * (front ? 1.0h : -1.0h);
                half3 view = SafeNormalize(_WorldSpaceCameraPos - input.positionWS);
                Light light;
                half sunlit;
                CharacterLight(input.positionWS, normal, light, sunlit);

                // 顔（b）は光の当たる側へ寄せ、頬を斜めに切る影を出さない
                half facing = dot(normal, light.direction) + 0.34h * input.color.b;
                half lit = smoothstep(-0.02h, 0.10h, facing) * smoothstep(0.25h, 0.75h, sunlit);
                half deep = smoothstep(-0.62h, -0.50h, facing);
                half3 shade = albedo * _ShadeTint.rgb * lerp(0.82h, 1.0h, deep);
                // 平均の色に対して影の彩度を少し上げ、灰色に濁らせない
                shade = max(0.0h, lerp(dot(shade, half3(0.3h, 0.59h, 0.11h)).xxx, shade, 1.15h));
                half3 ambient = RegionIndirectDiffuse(half3(0.0h, 0.6h, 0.0h), light.direction, sunlit, 1.0h);
                // 昼の光をそのまま掛けると肌と白い布が白く飛ぶ。最も明るい所が絵の色に収まるよう、強い光だけ抑える（暗い時は変えない）
                half3 brightest = light.color * 0.62h + ambient;
                half exposure = min(1.0h, 0.92h / max(0.01h, dot(brightest, half3(0.3h, 0.59h, 0.11h))));
                half3 sunColor = light.color * exposure;
                ambient *= exposure;
                half3 color = lerp(shade, albedo, lit) * (sunColor * (0.30h * sunlit + 0.32h * lit) + ambient);

                // 艶：2 段に切った反射と、上からの空の映り込み
                half gloss = input.color.r;
                half3 halfway = SafeNormalize(float3(light.direction) + float3(view));
                half spec = pow(saturate(dot(normal, halfway)), lerp(16.0h, 90.0h, gloss));
                half band = smoothstep(0.42h, 0.52h, spec) * gloss * lit;
                half sky = smoothstep(0.30h, 0.42h, reflect(-view, normal).y) * gloss * gloss * 0.16h;
                color += sunColor * band * 0.55h + ambient * sky;

                half rim = smoothstep(0.66h, 0.80h, 1.0h - saturate(dot(normal, view))) * saturate(0.35h + facing) * lit;
                color += albedo * sunColor * rim * 0.22h;
                color = lerp(color, albedo * _Glow, base.a);
                if (!front) color *= 0.62h;
                return RegionOutput(RegionApplyAir(color, input.positionWS), 1.0h);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Outline"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Cull Front

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float depth = distance(_WorldSpaceCameraPos, output.positionWS);
                // 近くでは実寸、離れるほど画面での太さを保つ（遠景で線が消えたり、顔の接写で太りすぎたりしない）
                float width = _OutlineWidth * clamp(depth / 2.6, 0.25, 2.4) * input.color.g * 2.0;
                output.positionWS += output.normalWS * width;
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                clip(input.color.g - 0.01h);
                half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                Light light = GetMainLight();
                half3 ambient = RegionIndirectDiffuse(half3(0.0h, 0.6h, 0.0h), light.direction, 1.0h, 1.0h);
                half3 color = RegionToLinear(base.rgb) * RegionToLinear(_OutlineColor.rgb) * 2.0h * (light.color * 0.3h + ambient);
                return RegionOutput(RegionApplyAir(color, input.positionWS), 1.0h);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
