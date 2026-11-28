Shader "RegionMap3D/RegionTownSolid"
{
    // 街の建物の箱と屋根。色は頂点の色（地図と同じ表示の色）で、光は植生と同じ太陽・空・霞の式
    Properties
    {
        [HideInInspector] _BaseColor ("Tint", Color) = (1,1,1,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half3 color : TEXCOORD2; };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color.rgb;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 normal = normalize(i.normalWS);
                half3 albedo = RegionDisplayToLinear(i.color * _BaseColor.rgb);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(i.positionWS, normal, 0.0) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun);
                half direct = sunlit * saturate(dot(normal, sun.direction));
                half3 tint = dot(_RegionShadowTint.rgb, 1.0) > 0.0 ? lerp(_RegionShadowTint.rgb, 1.0, sunlit) : 1.0;
                // 空の光は上向きの面ほど強く、壁には地面からの照り返しが届く
                half up = saturate(normal.y * 0.5h + 0.5h);
                half3 sky = SampleSH(normal) * (0.55h + 0.45h * up) * tint + (1.0h - up) * 0.8h * _RegionBounceColor.rgb;
                half3 color = albedo * (sun.color * direct + sky * occlusion.indirectAmbientOcclusion);
                return RegionOutput(RegionApplyAir(color, i.positionWS), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
