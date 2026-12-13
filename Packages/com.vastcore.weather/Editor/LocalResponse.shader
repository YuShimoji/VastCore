Shader "Hidden/Vastcore/Weather/Local Response Review"
{
    Properties
    {
        _ResponseMap ("Film, absorbed moisture, exposure, coverage", 2D) = "black" {}
        _ResponseReflection ("Existing reflected banks", 2D) = "black" {}
        _ResponseKind ("0 ground, 1 wind, 2 instant wind, 3 drops, 4-5 ground diagnostics", Float) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _ResponseCull ("Cull", Float) = 2
        [Enum(UnityEngine.Rendering.CompareFunction)] _ResponseZTest ("Depth test", Float) = 4
        [Enum(UnityEngine.Rendering.BlendMode)] _ResponseSrcBlend ("Source color blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _ResponseDstBlend ("Destination color blend", Float) = 10
        _ResponseRect ("Origin and inverse size", Vector) = (0,0,1,1)
        _ResponseGust ("World XZ direction and origin", Vector) = (1,0,0,0)
        _ResponseClock ("Time, speed, rainfall, amplitude", Vector) = (0,0,0,1)
        _ResponseHasReflection ("Valid reflection", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+14" "RenderType"="Transparent" }
        ZWrite Off
        ZTest [_ResponseZTest]
        Cull [_ResponseCull]
        Offset -1, -1
        Blend [_ResponseSrcBlend] [_ResponseDstBlend], Zero One
        Pass
        {
            Name "LocalResponse"
            Tags { "LightMode"="UniversalForwardOnly" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_ResponseMap); SAMPLER(sampler_ResponseMap);
            TEXTURE2D(_ResponseReflection); SAMPLER(sampler_ResponseReflection);
            CBUFFER_START(UnityPerMaterial)
                float4 _ResponseRect;
                float4 _ResponseGust;
                float4 _ResponseClock;
                float4x4 _ResponseReflectionVP;
                float4 _ResponseReflectionPlane;
                float _ResponseKind;
                float _ResponseHasReflection;
            CBUFFER_END

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                half3 normal : TEXCOORD1;
                half2 uv : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                output.position = TransformWorldToHClip(output.world);
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.uv = input.uv;
                return output;
            }

            float Hash(float2 grid)
            {
                float3 p = frac(grid.xyx * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float Grain(float2 p)
            {
                float2 id = floor(p);
                float2 t = smoothstep(0, 1, frac(p));
                return lerp(lerp(Hash(id), Hash(id + float2(1,0)), t.x),
                    lerp(Hash(id + float2(0,1)), Hash(id + 1), t.x), t.y);
            }

            float ResponseRamp(float previous, float initial, float slope, float t, float tau)
            {
                return initial + slope * (t - tau) + (previous - initial + slope * tau) * exp(-t / tau);
            }

            float SurfaceGust(float2 location, float seconds, float2 direction)
            {
                // This is the sampled wave response of the review input, not a universal rate of wave growth.
                float t = seconds - 1.0 - dot(location - _ResponseGust.zw, direction) / 4.8;
                if (_ResponseKind > 1.5) return saturate(t / .65) * saturate((4.2 - t) / .90);
                const float tau = 0.93;
                float response = ResponseRamp(0, 0, 1.0 / 0.65, clamp(t, 0, 0.65), tau);
                response = ResponseRamp(response, 1, 0, clamp(t - 0.65, 0, 2.65), tau);
                response = ResponseRamp(response, 1, -1.0 / 0.9, clamp(t - 3.30, 0, 0.90), tau);
                return saturate(response * exp(-max(0, t - 4.2) / tau));
            }

            float VisibleWave(float phase)
            {
                return sin(phase) * (1 - smoothstep(1.25, 3.05, fwidth(phase)));
            }

            half4 WindSurface(Varyings input, Light light)
            {
                float2 p = input.world.xz;
                float2 direction = _ResponseGust.xy;
                float2 crosswind = float2(-direction.y, direction.x);
                float2 local = float2(dot(p, direction), dot(p, crosswind));
                float strength = SurfaceGust(p, _ResponseClock.x, direction) * (_ResponseClock.y / 2.4);
                float patch = Grain(local * float2(.19, .53) + float2(-_ResponseClock.x * .08, 6.3));
                strength *= lerp(.32, 1.17, smoothstep(.29, .75, patch));
                float footprint = max(length(ddx(p)), length(ddy(p)));
                float nearDetail = 1.0 - smoothstep(0.07, 0.26, footprint);
                float2 drift = float2(Grain(local * float2(.21,.31)), Grain(local * float2(.17,.32) + 9.7)) - 0.5;
                float shear = Grain(local * float2(.58, .21) + 15.8) - .5;
                float phase = local.x - _ResponseClock.x * .46 + drift.x * .52 + shear * .67;
                float turn = Grain(local * float2(.48, .61) + 4.4) - .5;
                float small = VisibleWave(phase * 22.0 + local.y * 5.4 + turn * 4.0);
                float broad = VisibleWave(phase * 10.8 - local.y * 2.5 + drift.x * 4.7);
                float third = VisibleWave(phase * 43.0 + local.y * 11.4 + drift.y * 2.6);
                float2 slope = direction * (small * .56 + broad * .36 + third * .13 * nearDetail)
                    + crosswind * (.28 * small - .18 * broad);
                float3 n = normalize(float3(slope.x * strength * .24, 1.0, slope.y * strength * .24));
                float3 v = GetWorldSpaceNormalizeViewDir(input.world);
                float3 halfDir = SafeNormalize(light.direction + v);
                float highlight = pow(saturate(dot(n, halfDir)), 37.0) * light.shadowAttenuation;
                float ribbons = .5 + .5 * (small * .49 + broad * .41 + third * .10 * nearDetail);
                float grazing = .38 + .62 * pow(1.0 - saturate(dot(v,n)), 2.0);
                float region = 1.0 - smoothstep(28, 90, distance(input.world, GetCameraPositionWS()));
                float2 screen = GetNormalizedScreenSpaceUV(input.position);
                float eyeDepth = -TransformWorldToView(input.world).z;
                float bedDepth = LinearEyeDepth(SampleSceneDepth(screen), _ZBufferParams);
                float atBank = smoothstep(.015, .30, bedDepth - eyeDepth);
                float alpha = strength * region * nearDetail * _ResponseClock.w * (.043 + .22 * ribbons) * grazing * atBank;
                clip(alpha - 0.001);
                half3 reflected = lerp(half3(.13,.19,.21), half3(.40,.56,.62), ribbons);
                if (_ResponseHasReflection > 0.5)
                {
                    float height = dot(_ResponseReflectionPlane, float4(input.world, 1.0));
                    float3 onPlane = input.world - height * _ResponseReflectionPlane.xyz;
                    float4 q = mul(_ResponseReflectionVP, float4(onPlane, 1.0));
                    float2 uv = q.xy / max(q.w, .01) * .5 + .5;
                    #if UNITY_UV_STARTS_AT_TOP
                        uv.y = 1.0 - uv.y;
                    #endif
                    uv += mul((float3x3)UNITY_MATRIX_V, float3(slope.x, 0, slope.y)).xy * strength * .018;
                    float edge = min(min(uv.x, uv.y), min(1.0 - uv.x, 1.0 - uv.y));
                    float mirror = smoothstep(0.0, .045, edge) * (1.0 - smoothstep(.06, .40, abs(height)));
                    half3 bank = SAMPLE_TEXTURE2D(_ResponseReflection, sampler_ResponseReflection, saturate(uv)).rgb;
                    reflected = lerp(reflected, bank * lerp(.72, 1.23, ribbons), mirror);
                }
                return half4(reflected + light.color * highlight * .16, saturate(alpha));
            }

            half4 WetGround(Varyings input, Light light)
            {
                float2 uv = (input.world.xz - _ResponseRect.xy) * _ResponseRect.zw;
                float edge = min(min(uv.x,uv.y), min(1.0-uv.x,1.0-uv.y));
                clip(edge);
                float4 mask = SAMPLE_TEXTURE2D(_ResponseMap, sampler_ResponseMap, uv);
                float wet = max(mask.r, mask.g);
                clip(wet * mask.a - 0.002);
                float2 xz = input.world.xz;
                float mottling = lerp(.80, 1.16, Grain(xz * 4.2) * .66 + Grain(xz * 15.0) * .34);
                float absorbed = mask.g * mottling;
                float surface = mask.r * mottling;
                float darkening = min(.55, absorbed * .45 + surface * .39);
                float3 n = normalize(input.normal + float3(
                    .075 * (Grain(xz * 19.0) - .5), 0, .075 * (Grain(xz.yx * 17.0 + 3.5) - .5)));
                float3 v = GetWorldSpaceNormalizeViewDir(input.world);
                float grazing = pow(1.0 - saturate(dot(n, v)), 3.2);
                float spec = pow(saturate(dot(n, SafeNormalize(v + light.direction))), 51.0);
                float2 drop = xz * 8.5;
                float2 cell = floor(drop);
                float seed = Hash(cell);
                float second = Hash(cell + 23.7);
                float age = frac(_ResponseClock.x * lerp(.91, 1.67, second) + seed);
                float radius = .31 * age * lerp(.50, 1.0, second);
                float ring = abs(length(frac(drop) - (.23 + .54 * float2(seed, second))) - radius);
                float dropHighlight = (1 - smoothstep(.012, .044, ring)) * (1 - smoothstep(.06, .72, age)) * mask.b
                    * smoothstep(.28, .78, mask.r) * step(.37, seed) * saturate(_ResponseClock.z / 24.0);
                half3 sheen = surface * (half3(.22,.31,.38) * (.18 * grazing + dropHighlight * .09)
                    + light.color * spec * light.shadowAttenuation * .23);
                float coverage = smoothstep(0, .055, edge) * mask.a;
                // The ground material uses One / SrcAlpha to darken the full-resolution destination.
                return half4(sheen * coverage, 1.0 - darkening * coverage);
            }

            half4 Frag(Varyings input) : SV_Target
            {
                if (_ResponseKind > 3.5)
                {
                    float2 uv = (input.world.xz - _ResponseRect.xy) * _ResponseRect.zw;
                    float edge = min(min(uv.x,uv.y), min(1.0-uv.x,1.0-uv.y));
                    clip(edge);
                    if (_ResponseKind > 4.5) return half4(.85, .08, .70, .8);
                    float4 mask = SAMPLE_TEXTURE2D(_ResponseMap, sampler_ResponseMap, uv);
                    return half4(mask.r, mask.g, mask.b * .38, mask.a * .88);
                }
                if (_ResponseKind > 2.5)
                {
                    float distanceToEye = distance(input.world, GetCameraPositionWS());
                    float across = 1.0 - smoothstep(.05, .50, abs(input.uv.x - .50));
                    float along = smoothstep(0,.13,input.uv.y) * (1.0 - smoothstep(.17,1,input.uv.y));
                    float alpha = across * along * smoothstep(.25, 1.7, distanceToEye) *
                        (1.0 - smoothstep(17, 33, distanceToEye)) * saturate(_ResponseClock.z / 30.0) * .23;
                    return half4(.61, .74, .81, alpha);
                }
                Light light = GetMainLight(TransformWorldToShadowCoord(input.world));
                // Each surface discards pixels independently. A conditional expression may evaluate both.
                [branch] if (_ResponseKind > .5) return WindSurface(input, light);
                return WetGround(input, light);
            }
            ENDHLSL
        }
    }
}
