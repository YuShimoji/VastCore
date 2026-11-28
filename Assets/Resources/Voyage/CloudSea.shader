// 飛空艇の下に広がる雲海。世界の xz 座標で雑音を作り、時間で流す（船は止めたまま、雲が後ろへ流れる）。
// 太陽の向きへずらした雑音との差で陰影を付け、遠くは地平の色へ溶かす。
Shader "Voyage/CloudSea"
{
    Properties
    {
        _Coverage ("Coverage", Range(0, 1)) = 0.62
        _Scale ("Scale", Float) = 0.0009
        _Speed ("Speed (xz m/s)", Vector) = (2, 0, -14, 0)
        _SunDir ("Sun Direction", Vector) = (0.3, 0.5, 0.8, 0)
        _Lit ("Lit", Color) = (1, 0.97, 0.92, 1)
        _Shade ("Shade", Color) = (0.55, 0.62, 0.74, 1)
        _Horizon ("Horizon", Color) = (0.78, 0.84, 0.92, 1)
        _FadeStart ("Fade Start", Float) = 2500
        _FadeEnd ("Fade End", Float) = 11000
        _Opacity ("Opacity", Range(0, 1)) = 0.96
        _Seed ("Seed", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-60" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Coverage;
                float _Scale;
                float4 _Speed;
                float4 _SunDir;
                float4 _Lit;
                float4 _Shade;
                float4 _Horizon;
                float _FadeStart;
                float _FadeEnd;
                float _Opacity;
                float _Seed;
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

            float Hash(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), u.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), u.x), u.y);
            }

            float Fbm(float2 p)
            {
                float s = 0.0;
                float a = 0.5;
                [unroll] for (int k = 0; k < 6; k++)
                {
                    s += Noise(p) * a;
                    p = p * 2.03 + float2(17.1, 9.2);
                    a *= 0.5;
                }
                return s;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = (i.positionWS.xz - _Speed.xz * _Time.y) * _Scale + _Seed;
                float d = Fbm(p);
                float detail = Fbm(p * 2.7 + 3.1 + _Time.y * 0.004);
                float shape = d * 0.75 + detail * 0.25;
                float density = saturate((shape - (1.0 - _Coverage)) * 3.4);
                // 太陽の向きへずらした所が濃いほど、この点は影になる
                float2 sunOffset = normalize(_SunDir.xz + 1e-4) * 0.035;
                float toward = Fbm(p + sunOffset) * 0.75 + detail * 0.25;
                float light = saturate(0.6 + (shape - toward) * 5.0);
                float rim = saturate(1.0 - density * 1.6);
                float3 color = lerp(_Shade.rgb, _Lit.rgb, saturate(light * 0.75 + rim * 0.35));
                float dist = distance(i.positionWS.xz, _WorldSpaceCameraPos.xz);
                float fade = saturate((dist - _FadeStart) / max(1.0, _FadeEnd - _FadeStart));
                color = lerp(color, _Horizon.rgb, fade);
                float alpha = lerp(density, 1.0, fade * fade) * _Opacity;
                // 板の端は消す（地平の手前で切れて見えないように）
                alpha *= 1.0 - saturate((dist - _FadeEnd) / 1500.0);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
