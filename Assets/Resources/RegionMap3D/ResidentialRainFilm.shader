Shader "Vastcore/Residential Rain Film"
{
    Properties
    {
        _Film("Water level, rain intensity, seconds", Vector) = (0,0,0,0)
        _GeometryWater("Water surface already clipped to shoreline", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-25" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Film;
                float _GeometryWater;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float2 uv : TEXCOORD1; };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 centred = input.uv * 2.0 - 1.0;
                float2 p = input.positionWS.xz;
                float variation = VastcoreNoise2D(p * float2(4.1, 2.6));
                float edge = dot(centred, centred) + variation * .44;
                float amount = _GeometryWater > 0.5 ? 1.0 : 1.0 - smoothstep(.44, .91, edge / (.35 + _Film.x * .65));
                if (_GeometryWater > 1.5) amount = smoothstep(0.0, .004, input.uv.x);
                float streamTexture = 0.0;
                if (_GeometryWater > 2.5)
                {
                    streamTexture = VastcoreNoise2D(float2((input.uv.x - _Film.z * .45) * 5.0, input.uv.y * 2.8));
                    float across = 1.0 - abs(input.uv.y * 2.0 - 1.0);
                    amount = smoothstep(.13, .84, across + (streamTexture - .5) * .23);
                }
                clip(amount - .01);
                float2 ripple = VastcoreRainRippleSlope(p, _Film.z, _Film.y);
                float3 normal = normalize(float3(ripple.x * .48, 1.0, ripple.y * .48));
                float3 view = GetWorldSpaceNormalizeViewDir(input.positionWS);
                float grazing = pow(1.0 - saturate(dot(view, normal)), 3.4);
                float3 sky = lerp(float3(.24, .30, .35), float3(.55, .62, .69), grazing);
                float glint = saturate(dot(ripple, ripple) * 3.4);
                sky += glint * float3(.19, .22, .25);
                float alpha = _GeometryWater > 0.5 ? amount * (.56 + grazing * .34) : amount * saturate(_Film.x * .85) * (.32 + grazing * .44);
                if (_GeometryWater > 2.5) alpha *= .53 + streamTexture * .34;
                return half4(sky, alpha);
            }
            ENDHLSL
        }
    }
}
