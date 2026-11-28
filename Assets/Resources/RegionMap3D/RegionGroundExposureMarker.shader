// 地表の露出の計測用（RegionGroundExposure）。地面の面を、カメラからの距離を色に込めた無照明の印で描く。
// 傾いた面（崖・岩肌）は B を下げて計測から外す。霧・影・後処理は使わない。
Shader "Hidden/Vastcore/GroundExposureMarker"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float d = distance(i.positionWS, _WorldSpaceCameraPos);
                // R: whole 4 m steps up to 1020 m, G: position within the step. Both stay exact in 8 bits.
                float steps = min(floor(d / 4.0), 255.0);
                float within = floor(frac(d / 4.0) * 255.0);
                float flat = normalize(i.normalWS).y >= 0.72 ? 1.0 : 0.5;
                return half4(steps / 255.0, within / 255.0, flat, 1.0);
            }
            ENDHLSL
        }
    }
}
