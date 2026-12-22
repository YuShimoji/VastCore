Shader "Vastcore/RegionPlant"
{
    Properties
    {
        _Phase ("Wind seconds",Float) = 2
        _OrganStudy ("Organ material",Float) = 0
        _Morph ("Leaf simplification",Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Cull Off
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        CBUFFER_START(UnityPerMaterial)
        float _Phase, _OrganStudy, _Morph;
        CBUFFER_END
        struct Input { float3 p:POSITION; float3 n:NORMAL; float4 c:COLOR; float2 uv:TEXCOORD0; float3 coarse:TEXCOORD1; UNITY_VERTEX_INPUT_INSTANCE_ID };
        struct Vary { float4 pos:SV_POSITION; float3 world:TEXCOORD0; float3 n:TEXCOORD1; float3 c:TEXCOORD2; float2 uv:TEXCOORD3; };
        Vary Vert(Input i)
        {
            UNITY_SETUP_INSTANCE_ID(i);
            Vary o;
            float3 w = TransformObjectToWorld(lerp(i.p,i.coarse,_Morph));
            float h = max(0,i.p.y);
            float phase = _Phase*2.8 + dot(w.xz,float2(.7,.9));
            w.xz += float2(.59,-.81)*h*h*(.06+.072*sin(phase)+.022*sin(phase*2.4+h*6));
            o.pos = TransformWorldToHClip(w);
            o.world = w;
            o.n = TransformObjectToWorldNormal(i.n);
            o.c = i.c.rgb * lerp(lerp(.26,.68,_OrganStudy),1,smoothstep(0,.205,h));
            o.uv = i.uv;
            return o;
        }
        ENDHLSL
        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            half4 Frag(Vary i, FRONT_FACE_TYPE face:FRONT_FACE_SEMANTIC):SV_Target
            {
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.world));
                float3 n = SafeNormalize(i.n) * IS_FRONT_VFACE(face,1,-1);
                float3 v = GetWorldSpaceNormalizeViewDir(i.world);
                float s = i.uv.x;
                float leaf = step(0,s);
                float vein = exp(-abs(s-.5)*56);
                float stria = sin(93*s+sin(i.uv.y*12)+.31*sin(41*s)) * saturate(1-fwidth(s)*24);
                float3 pigment = i.c * (1+leaf*(.47*vein+.125*stria+.09*sin(38*s+3*i.uv.y)+.16*pow(abs(s*2-1),8)));
                if (_OrganStudy > .5)
                {
                    // Fine longitudinal fibres lose contrast below the pixel footprint.
                    float fine = saturate(1-fwidth(s)*42);
                    float fibres = sin(171*s+sin(59*s)+.9*sin(i.uv.y*14+s*6));
                    float wax = IS_FRONT_VFACE(face,1.0,.73);
                    pigment = i.c*(1+leaf*(.09*vein+.032*fine*fibres+.044*wax));
                }
                float nl = dot(n,sun.direction);
                float transmission = saturate(-nl)*(.48+.37*leaf)*(1-.41*vein);
                float age = smoothstep(.24,.93,i.uv.y+.07*sin(31*i.uv.y+14*s));
                pigment *= lerp(float3(.91,.96,.92),float3(1.19,1.04,.83),leaf*age);
                pigment *= IS_FRONT_VFACE(face,float3(1,1,1),float3(.92,1.04,1.19));
                float3 lighting = max(SampleSH(n)*.79,float3(.19,.21,.23)) + sun.color*sun.shadowAttenuation*
                    (.08+.8*saturate(nl)+transmission*float3(1.1,1,.55));
                lighting += _OrganStudy*float3(.105,.109,.081)*(1-saturate(nl));
                // Membranous ligules (negative UV tag) thin towards their torn margin.
                if (s < -1.5 && _OrganStudy > .5)
                {
                    float transmitted = saturate(dot(-v,sun.direction));
                    float membrane = s < -2.5 ? .24 : 1;
                    lighting += membrane*float3(.36,.39,.31)*i.uv.y*(.44+transmitted*sun.shadowAttenuation);
                }
                float gloss = pow(saturate(dot(n,SafeNormalize(v+sun.direction))),32);
                return half4(pigment*lighting + sun.color*sun.shadowAttenuation*gloss*.034,1);
            }
            ENDHLSL
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma multi_compile_instancing
            #pragma fragment Shadow
            half4 Shadow(Vary i):SV_Target { return 0; }
            ENDHLSL
        }
    }
}
