Shader "RegionMap3D/RegionTreeContactShadow"
{
    // 木の下の丸い影の板。地面の色に掛ける（乗算）だけで、深度は書かない。
    // URP の影の距離（PC_RPAsset 50 m）の内では本物の影が落ちるので、板は _FadeStart〜_FadeEnd で現れる。
    // 板の中心は太陽と反対へ、樹冠の高さぶんずらす（頂点の色 r = 樹冠の中心の高さ / 0.25 m、a = 濃さ）。
    Properties
    {
        _ShadowColor ("Shadow tint", Color) = (0.50, 0.53, 0.60, 1)
        _FadeStart ("Fade in from (m)", Float) = 42
        _FadeEnd ("Fully shown at (m)", Float) = 62
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry+20" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Name "ContactShadow"
            Tags { "LightMode"="UniversalForward" }
            Blend DstColor Zero
            ZWrite Off
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+; without this keyword the main light can lose its strength (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _ShadowColor;
                float _FadeStart, _FadeEnd;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 corner : TEXCOORD0;   // 板の上の -1..1
                half4 color : COLOR;         // r：樹冠の中心の高さ（0.25 m 単位）、a：濃さ
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 corner : TEXCOORD0;
                half strength : TEXCOORD1;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                float3 world = TransformObjectToWorld(input.positionOS.xyz);
                float3 toSun = GetMainLight().direction;
                float rise = max(toSun.y, 0.3);
                float lift = input.color.r * 255.0 * 0.25;
                world.xz -= toSun.xz / rise * lift;
                o.positionCS = TransformWorldToHClip(world);
                o.corner = input.corner;
                float distance = length(world - GetCameraPositionWS());
                half airFade = RegionTransmittance(world);
                o.strength = input.color.a * smoothstep(_FadeStart, _FadeEnd, distance) * smoothstep(0.05, 0.25, toSun.y) * airFade;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half falloff = saturate(1.0h - dot(i.corner, i.corner));
                falloff *= falloff;
                half3 skyShadowTint = dot(_RegionShadowTint.rgb, 1.0h) > 0.001h
                    ? saturate(_ShadowColor.rgb * _RegionShadowTint.rgb) : _ShadowColor.rgb;
                return half4(lerp(half3(1, 1, 1), skyShadowTint, falloff * i.strength), 1);
            }
            ENDHLSL
        }
    }
}
