// 葉束キット（scripts/blender/foliage_kit.py）の葉。木・低木・シダ・針葉樹の全種がこの1本を使う。
// 頂点色（線形）: R 樹冠の中の暗さ（0 奥、1 外側）、G 揺れの重み、B 葉束ごとの乱数、A 1 = 葉。
// 法線は樹冠の外形から転写してある。カードの向きで陰影を割らないため、裏面で反転しない（透過は逆光の項が持つ）。
// 個体ごとの色むらは置いた位置から作る（RenderMeshInstanced は行列しか渡さない）。
Shader "Vastcore/RegionFoliage"
{
    Properties
    {
        [MainTexture] _BaseMap ("Spray colour + alpha", 2D) = "white" {}
        [NoScaleOffset] _SurfaceMap ("Spray normal XY + occlusion", 2D) = "gray" {}
        _GroundColor ("Ground colour (display sRGB, not converted)", Vector) = (0.30, 0.34, 0.16, 1)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0.4
        _Wind ("Sway at the tips (m)", Float) = 0.05
        _Translucency ("Back light", Range(0, 1.5)) = 0.6
        _Wrap ("Wrap", Range(0, 1)) = 0.35
        _HueVariation ("Hue and value variation between plants", Range(0, 1)) = 0.5
    }

    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_SurfaceMap); SAMPLER(sampler_SurfaceMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _GroundColor;
            half _Cutoff;
            half _Wind;
            half _Translucency;
            half _Wrap;
            half _HueVariation;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float4 tangentOS : TANGENT;
            float2 uv : TEXCOORD0;
            half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        // 幹はまだ揺れないので、葉は枝先だけが小さく動く。
        float3 Sway(float3 positionWS, half4 color)
        {
            float3 root = TransformObjectToWorld(float3(0, 0, 0));
            float gust = 0.55 + 0.45 * sin(_Time.y * 0.7 + dot(root.xz, float2(0.043, 0.031)));
            float phase = color.b * 6.28 + dot(positionWS.xz, float2(0.9, 0.7));
            float2 offset = float2(sin(_Time.y * 1.7 + phase), cos(_Time.y * 1.3 + phase * 1.4));
            positionWS.xz += offset * (_Wind * gust * color.g);
            positionWS.y += 0.4 * _Wind * gust * color.g * sin(_Time.y * 2.6 + phase * 2.0);
            return positionWS;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 tangentWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
                half4 color : TEXCOORD4;
                half4 plant : TEXCOORD5; // xy 個体の乱数、z 足元からの高さ m
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                output.positionWS = Sway(TransformObjectToWorld(input.positionOS.xyz), input.color);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                VertexNormalInputs normal = GetVertexNormalInputs(input.normalOS, input.tangentOS);
                output.normalWS = normal.normalWS;
                output.tangentWS = half4(normal.tangentWS, input.tangentOS.w * GetOddNegativeScale());
                output.uv = input.uv;
                output.color = input.color;
                float2 cell = floor(root.xz * 4.0);
                output.plant = half4(frac(sin(dot(cell, float2(12.9898, 78.233))) * 43758.5453),
                    frac(sin(dot(cell, float2(39.346, 11.135))) * 24634.6345), output.positionWS.y - root.y, 0);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half4 leaf = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                clip(leaf.a - _Cutoff);
                half3 surface = SAMPLE_TEXTURE2D(_SurfaceMap, sampler_SurfaceMap, input.uv).rgb;
                float away = distance(_WorldSpaceCameraPos, input.positionWS);
                half close = 1.0h - saturate((half)(away / 60.0));

                // 葉1枚ごとの向きは近くでだけ効かせる。遠くでは樹冠の丸みだけを残し、ちらつきを止める。
                half3 hull = normalize(input.normalWS);
                half3 bitangent = input.tangentWS.w * cross(hull, input.tangentWS.xyz);
                half2 tilt = (surface.xy * 2.0h - 1.0h) * (0.25h + 0.60h * close);
                half3 normal = normalize(hull + input.tangentWS.xyz * tilt.x + bitangent * tilt.y);

                half3 albedo = RegionToLinear(leaf.rgb);
                half value = 1.0h + _HueVariation * (0.30h * (input.plant.x - 0.5h) + 0.24h * (input.color.b - 0.5h));
                half warm = _HueVariation * (0.44h * (input.plant.y - 0.5h) + 0.16h * (input.color.b - 0.5h));
                albedo *= value * half3(1.0h + warm, 1.0h, 1.0h - warm);

                // 足元は地面の色を受けて暗く落とし、地面から生えて見せる。
                half foot = 1.0h - smoothstep(0.0h, 0.35h, input.plant.z);
                albedo = lerp(albedo, RegionDisplayToLinear(_GroundColor.rgb), 0.45h * foot);
                half occlusion = lerp(0.30h, 1.0h, input.color.r) * lerp(1.0h, surface.b, 0.55h * close + 0.20h) * (1.0h - 0.45h * foot);

                Light light = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                AmbientOcclusionFactor screen = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(input.positionWS, hull, 0.5) : 1.0;
                half sunlit = min(light.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS)
                    * lerp(0.45h, 1.0h, occlusion);
                // 逆光で光るのは葉の重なりが薄い縁だけ。影の届かない遠くでは、樹冠の丸みで奥を止める。
                half rim = saturate(0.55h + 0.6h * dot(hull, (half3)light.direction));
                half through = _Translucency * occlusion * occlusion * rim * (0.35h + 0.65h * close);
                // 影の届く範囲を出ると、葉どうしの影が消えて木だけが明るく浮く。樹冠の丸みと中の暗さで代える。
                half unshadowed = smoothstep(32.0h, 58.0h, (half)min(away, 1000.0));
                half self = 0.20h + 0.52h * saturate(0.15h + dot(hull, (half3)light.direction)) * input.color.r;
                sunlit *= lerp(1.0h, self, unshadowed);
                half3 view = (half3)SafeNormalize(_WorldSpaceCameraPos - input.positionWS);
                half3 color = RegionFoliageLighting(albedo, normal, view, (half3)light.direction, light.color, sunlit,
                    1.0h, min(screen.indirectAmbientOcclusion, occlusion), _Wrap, through);
                return RegionOutput(RegionApplyAir(color, input.positionWS), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"
            float3 _LightDirection;
            float3 _LightPosition;

            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                float3 position = Sway(TransformObjectToWorld(input.positionOS.xyz), input.color);
                #if _CASTING_PUNCTUAL_LIGHT_SHADOW
                    float3 toLight = normalize(_LightPosition - position);
                #else
                    float3 toLight = _LightDirection;
                #endif
                // 葉の法線は樹冠の外向きなので、法線方向へは押さない。
                output.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(position, toLight, toLight)));
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a - _Cutoff);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformWorldToHClip(Sway(TransformObjectToWorld(input.positionOS.xyz), input.color));
                output.uv = input.uv;
                return output;
            }
            half Frag(Varyings input) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a - _Cutoff);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half3 normalWS : TEXCOORD1; };
            Varyings Vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                output.positionCS = TransformWorldToHClip(Sway(TransformObjectToWorld(input.positionOS.xyz), input.color));
                output.uv = input.uv;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                return output;
            }
            half4 Frag(Varyings input) : SV_Target
            {
                clip(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv).a - _Cutoff);
                return half4(NormalizeNormalPerPixel(input.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
