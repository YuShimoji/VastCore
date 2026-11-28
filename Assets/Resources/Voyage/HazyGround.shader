// 雲の切れ間の下に見える地面（地域の地図の絵を、遠くの霞を通した色にする）。
Shader "Voyage/HazyGround"
{
    Properties
    {
        _BaseMap ("Map", 2D) = "gray" {}
        _Haze ("Haze", Color) = (0.62, 0.7, 0.8, 1)
        _HazeAmount ("Haze Amount", Range(0, 1)) = 0.5
        _Tint ("Tint", Color) = (0.9, 0.95, 1, 1)
        _Speed ("Speed (xz m/s)", Vector) = (2, 0, -14, 0)
        _Size ("Size (m)", Float) = 40000
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+10" "RenderType" = "Opaque" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _Haze;
                float _HazeAmount;
                float4 _Tint;
                float4 _Speed;
                float _Size;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // 雲より遅く流す（遠いほど動きが小さく見える）
                // 地図の絵の繰り返し設定は変えない（地図の画面と共有している）。ここで折り返す
                float2 uv = frac((i.positionWS.xz - _Speed.xz * _Time.y * 0.35) / _Size + 0.5);
                float3 map = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv).rgb * _Tint.rgb;
                float dist = distance(i.positionWS.xz, _WorldSpaceCameraPos.xz);
                float haze = saturate(_HazeAmount + dist / 18000.0);
                return half4(lerp(map, _Haze.rgb, haze), 1);
            }
            ENDHLSL
        }
    }
}
