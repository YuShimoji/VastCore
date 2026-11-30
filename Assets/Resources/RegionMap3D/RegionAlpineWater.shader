Shader "Vastcore/RegionAlpineWater"
{
    Properties
    {
        [HideInInspector] _FixedTime ("Fixed review time", Float) = -1
        [HideInInspector] _BankReflectionTex ("Reflected banks", 2D) = "black" {}
        [HideInInspector] _BankReflectionStrength ("Reflection strength", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Transparent" "Queue"="Transparent" }
        Pass
        {
            ZWrite Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            TEXTURE2D(_BankReflectionTex);
            SAMPLER(sampler_BankReflectionTex);

            CBUFFER_START(UnityPerMaterial)
                float _FixedTime;
                float _BankReflectionStrength;
                float4x4 _BankReflectionVP;
                float4 _BankReflectionPlane;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 river : TEXCOORD0;
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 local : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half2 river : TEXCOORD3;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                output.clip = TransformWorldToHClip(output.world);
                output.local = input.position.xz;
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.river = input.river;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float time = _FixedTime >= 0.0 ? _FixedTime : _Time.y;
                float2 screen = GetNormalizedScreenSpaceUV(input.clip);
                float eye = -TransformWorldToView(input.world).z;
                float back = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
                float gap = max(0.0, back - eye);
                half3 view = GetWorldSpaceNormalizeViewDir(input.world);
                half rapid = saturate(input.river.y);
                float2 p = input.local;
                float2 curl = float2(VastcoreNoise2D(p * 0.36), VastcoreNoise2D(p.yx * 0.29 + 14.9)) - 0.5;
                float2 flow = p + float2(0.0, time * lerp(0.65, 1.75, rapid)) + curl * 1.16;
                float a = dot(flow, float2(1.35, 4.30));
                float b = dot(flow, float2(-2.35, 6.23)) + cos(p.x * 0.75 + time * 0.48);
                float c = dot(flow, float2(3.14, 13.7));
                float2 waves = float2(sin(a) * 0.015 + sin(b) * 0.023, cos(a) * 0.025 + cos(b) * 0.037);
                waves += half2(0.014, 0.021) * sin(c) * (1.0 - smoothstep(0.6, 2.7, fwidth(c)));
                waves *= lerp(0.74, 2.25, rapid);
                half3 n = normalize(input.normal + TransformObjectToWorldDir(float3(waves.x, 0.0, waves.y), false));

                float2 offset = mul((float3x3)UNITY_MATRIX_V, n - input.normal).xy * min(0.065, gap * 0.022);
                float2 refracted = saturate(screen + offset);
                float refDepth = LinearEyeDepth(SampleSceneDepth(refracted), _ZBufferParams);
                half3 bed = SampleSceneColor(refDepth < eye + 0.02 ? screen : refracted);
                half3 transmission = exp(-min(gap, 8.0) * half3(0.31h, 0.15h, 0.26h));
                half3 water = bed * transmission + (1.0h - transmission) * half3(0.031h, 0.114h, 0.099h);
                half shallow = 1.0h - smoothstep(0.0h, 0.63h, gap);
                water += shallow * (0.5h + 0.5h * sin(a + cos(b))) * half3(0.011h, 0.015h, 0.011h);

                #if defined(MAIN_LIGHT_CALCULATE_SHADOWS)
                    Light sun = GetMainLight(TransformWorldToShadowCoord(input.world));
                #else
                    Light sun = GetMainLight();
                #endif
                half3 reflected = reflect(-view, n);
                half3 sky = RegionEvaluateSky(reflected, sun.direction, sun.color);
                half bankOcclusion = lerp(0.29h, 0.84h, smoothstep(0.02h, 0.39h, reflected.y));
                half fresnel = 0.021h + 0.64h * pow(1.0h - saturate(dot(n, view)), 4.7h);
                half3 reflection = sky * bankOcclusion;
                if (_BankReflectionStrength > 0.0)
                {
                    float height = dot(_BankReflectionPlane, float4(input.world, 1.0));
                    float3 planePoint = input.world - height * _BankReflectionPlane.xyz;
                    float4 clip = mul(_BankReflectionVP, float4(planePoint, 1.0));
                    float2 uv = clip.xy / max(clip.w, 0.01) * 0.5 + 0.5;
                    #if UNITY_UV_STARTS_AT_TOP
                        uv.y = 1.0 - uv.y;
                    #endif
                    uv += mul((float3x3)UNITY_MATRIX_V, n - input.normal).xy * lerp(0.076, 0.23, rapid);
                    float edge = min(min(uv.x, uv.y), min(1.0 - uv.x, 1.0 - uv.y));
                    half mirrorWeight = _BankReflectionStrength * smoothstep(0.0, 0.045, edge)
                        * lerp(0.61h, 1.0h, smoothstep(0.13, 0.71, gap))
                        * (1.0h - smoothstep(0.06, 0.40, abs(height))) * (1.0h - 0.72h * rapid);
                    half3 bank = SAMPLE_TEXTURE2D(_BankReflectionTex, sampler_BankReflectionTex, saturate(uv)).rgb;
                    reflection = lerp(reflection, bank, mirrorWeight);
                    fresnel = lerp(fresnel, 0.022h + 0.80h * pow(1.0h - saturate(dot(n, view)), 3.7h), mirrorWeight);
                }
                half3 colour = lerp(water, reflection, fresnel);
                half roughness = VastcoreSpecularAA(n, lerp(0.15h, 0.37h, rapid));
                colour += RegionDirectSpecular(n, view, sun.direction, sun.color, sun.shadowAttenuation, roughness, half3(0.021h, 0.021h, 0.021h));

                // Broken streaks across the accelerated riffles, with foam caught around protruding cobbles.
                float fleck = VastcoreNoise2D(flow * float2(3.98, 4.69));
                float surge = VastcoreNoise2D(flow * float2(0.95, 2.42) + fleck * 0.91);
                float lines = sin(flow.y * 8.8 + curl.x * 6.3 + sin(flow.x * 3.1) + 4.0 * surge);
                half broken = smoothstep(0.53, 0.83, surge * 0.43 + fleck * 0.36 + 0.21 * saturate(lines));
                half contact = (1.0h - smoothstep(0.06h, 0.28h, gap)) * smoothstep(0.015h, 0.075h, gap)
                    * (1.0h - smoothstep(0.81h, 0.99h, abs(input.river.x)));
                half foam = saturate(rapid * broken + contact * smoothstep(0.31h, 0.77h, fleck) * (0.27h + rapid * 0.72h));
                colour = lerp(colour, half3(0.77h, 0.86h, 0.87h) * lerp(0.60h, 1.05h, sun.shadowAttenuation), foam);
                return RegionOutput(RegionApplyAir(colour, input.world), 1.0h);
            }
            ENDHLSL
        }
    }
}
