Shader "Vastcore/RegionAlpineWater"
{
    Properties
    {
        [HideInInspector] _FixedTime ("Fixed review time", Float) = -1
        [HideInInspector] _BankReflectionTex ("Reflected banks", 2D) = "black" {}
        [HideInInspector] _BankReflectionStrength ("Reflection strength", Float) = 0
        [HideInInspector] _VignetteWater ("Shallow riverbed and textured riffles", Float) = 0
        [HideInInspector] _StillWater ("Still water film", Float) = 0
        [NoScaleOffset] _RiffleFoam ("Broken foam mask", 2D) = "black" {}
        [HideInInspector] [NoScaleOffset] _RiverBanks ("Surveyed bank positions", 2D) = "black" {}
        [HideInInspector] _RiverBankGrid ("Bank survey grid", Vector) = (0,0,0,0)
        [HideInInspector] _RiverRise ("River stage offsets", Vector) = (0,0,0,0)
        [HideInInspector] _RiverFlowPhase ("Added flow phase", Vector) = (0,0,0,0)
        [HideInInspector] _RiverTurbidity ("Relative river turbidity", Vector) = (0,0,0,0)
        [HideInInspector] _RiverRapids ("Added local whitewater", Vector) = (0,0,0,0)
        [HideInInspector] _RegionWater ("Region lakes and rivers: flow from the mesh", Float) = 0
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
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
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
            TEXTURE2D(_RiffleFoam);
            SAMPLER(sampler_RiffleFoam);
            TEXTURE2D(_RiverBanks);
            SAMPLER(sampler_RiverBanks);

            CBUFFER_START(UnityPerMaterial)
                float _FixedTime;
                float _BankReflectionStrength;
                float _VignetteWater;
                float _StillWater;
                float4x4 _BankReflectionVP;
                float4 _BankReflectionPlane;
                float4 _RiverBankGrid;
                float4 _RiverRise;
                float4 _RiverFlowPhase;
                float4 _RiverTurbidity;
                float4 _RiverRapids;
                float _RegionWater;
            CBUFFER_END

            // Local origin in region metres, wrapped (east, north). Set globally by RegionWaterView, so the pattern
            // continues across streamed chunks.
            float4 _RegionWaterOrigin;

            struct Attributes
            {
                float4 position : POSITION;
                float3 normal : NORMAL;
                float2 river : TEXCOORD0;
                float4 region : TEXCOORD1;   // region water: flow east, flow south (m/s), rapid, kind (1 lake, 2 river)
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float3 world : TEXCOORD0;
                float2 local : TEXCOORD1;
                half3 normal : TEXCOORD2;
                half2 river : TEXCOORD3;
                half4 region : TEXCOORD4;
            };

            float RiverReachAt(float3 values, float z)
            {
                float u = clamp((z - 6.0) / 24.0, 0.0, 2.0);
                float between = u < 1.0 ? lerp(values.z, values.y, smoothstep(0.0, 1.0, u))
                    : lerp(values.y, values.x, smoothstep(1.0, 2.0, u));
                return between * smoothstep(-30.0, -6.0, z) * (1.0 - smoothstep(66.0, 90.0, z));
            }

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.world = TransformObjectToWorld(input.position.xyz);
                if (_RiverBankGrid.z > 0.0)
                {
                    float rise = RiverReachAt(_RiverRise.xyz, output.world.z);
                    if (rise > 0.0001)
                    {
                        float row = (output.world.z - _RiverBankGrid.x) / _RiverBankGrid.y;
                        float2 uv = float2((row + 0.5) / _RiverBankGrid.z, (rise * _RiverBankGrid.w + 0.5) / 23.0);
                        float4 edges = SAMPLE_TEXTURE2D_LOD(_RiverBanks, sampler_RiverBanks, uv, 0);
                        float edge = input.river.x < 0.0 ? edges.x - 0.11 : edges.y + 0.11;
                        float baseEdge = input.river.x < 0.0 ? edges.z : edges.w;
                        // The authored strip overlaps each dry bank; limit the rendered edge to the connected contour.
                        float side = abs(input.river.x);
                        float expansion = edge - baseEdge;
                        output.world.x += side * expansion * smoothstep(0.0, 0.07, rise);
                        output.world.y += rise;
                    }
                }
                output.clip = TransformWorldToHClip(output.world);
                float3 originWS = TransformObjectToWorld(float3(0.0, 0.0, 0.0));
                output.local = output.world.xz - originWS.xz;
                output.normal = TransformObjectToWorldNormal(input.normal);
                output.river = input.river;
                output.region = (half4)input.region;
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
                half sediment = (half)RiverReachAt(_RiverTurbidity.xyz, input.world.z);
                half floodRapids = (half)RiverReachAt(_RiverRapids.xyz, input.world.z);
                float2 p = input.local;
                float speed = lerp(0.65, 1.75, rapid);
                if (_RegionWater > 0.5)
                {
                    // Rotate into the flow: across, then against it, so the pattern drifts downstream like the
                    // authored river (which flows to -Z). Lakes have no flow and drift slowly.
                    float2 anchored = input.world.xz + _RegionWaterOrigin.xy;
                    float2 v = float2(input.region.x, -input.region.y);
                    float run = length(v);
                    float2 d = run > 1e-3 ? v / run : float2(0.0, -1.0);
                    p = float2(dot(anchored, float2(-d.y, d.x)), -dot(anchored, d));
                    speed = max(run, 0.08);
                }
                float2 curl = float2(VastcoreNoise2D(p * 0.36), VastcoreNoise2D(p.yx * 0.29 + 14.9)) - 0.5;
                float phase = RiverReachAt(_RiverFlowPhase.xyz, input.world.z);
                float2 flow = p + float2(0.0, time * speed + phase) + curl * 1.16;
                float a = dot(flow, float2(1.35, 4.30));
                float b = dot(flow, float2(-2.35, 6.23)) + cos(p.x * 0.75 + time * 0.48);
                float c = dot(flow, float2(3.14, 13.7));
                float2 waves = float2(sin(a) * 0.015 + sin(b) * 0.023, cos(a) * 0.025 + cos(b) * 0.037);
                waves += half2(0.014, 0.021) * sin(c) * (1.0 - smoothstep(0.6, 2.7, fwidth(c)));
                waves *= lerp(0.74, 2.25, rapid);
                waves += _VignetteWater * float2(sin(17.1 * flow.y + 4.0 * flow.x), sin(15.6 * flow.y - 2.1 * flow.x)) * 0.017;
                waves *= lerp(1.0, 0.025, _StillWater);
                half3 n = normalize(input.normal + half3(waves.x, 0.0h, waves.y));

                float2 offset = mul((float3x3)UNITY_MATRIX_V, n - input.normal).xy * min(0.065, gap * 0.022);
                float2 refracted = saturate(screen + offset);
                float refDepth = LinearEyeDepth(SampleSceneDepth(refracted), _ZBufferParams);
                half3 bed = SampleSceneColor(refDepth < eye + 0.02 ? screen : refracted);
                half3 absorption = lerp(half3(0.31h, 0.15h, 0.26h), half3(0.22h, 0.096h, 0.126h), _VignetteWater);
                absorption += sediment * half3(0.44h, 0.62h, 0.84h);
                half3 transmission = exp(-min(gap, 8.0) * absorption);
                half3 deepColour = lerp(half3(0.031h, 0.114h, 0.099h), half3(0.034h, 0.090h, 0.086h), _VignetteWater);
                deepColour = lerp(deepColour, half3(0.104h, 0.101h, 0.073h), sediment * 0.76h);
                half3 water = bed * transmission + (1.0h - transmission) * deepColour;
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
                half3 reflection = sky * lerp(bankOcclusion, 1.0h, _StillWater);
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
                    if (_StillWater > 0.5)
                        mirrorWeight = _BankReflectionStrength * smoothstep(0.0, 0.025, edge);
                    reflection = lerp(reflection, bank, mirrorWeight);
                    fresnel = lerp(fresnel, 0.022h + 0.80h * pow(1.0h - saturate(dot(n, view)), 3.7h), mirrorWeight);
                }
                fresnel *= lerp(1.0h, lerp(0.48h, 0.89h, smoothstep(0.08h, 1.45h, gap)), _VignetteWater);
                if (_StillWater > 0.5)
                {
                    half grazing = 1.0h - saturate(dot(n, view));
                    half film = smoothstep(0.0h, 0.12h, gap);
                    half spec = 0.02h + 0.96h * pow(grazing, 4.0h);
                    half3 calm = lerp(bed * 0.72h, reflection, spec * film);
                    return RegionOutput(RegionApplyAir(calm, input.world), 1.0h);
                }
                half reflectedLuma = dot(reflection, half3(0.22h, 0.68h, 0.10h));
                // At the shoreline, protect the rock and bed reads from saturated reflected grass.
                half greenExcess = reflection.g - max(reflection.r, reflection.b);
                half greenBank = smoothstep(0.034h, 0.26h, greenExcess) * smoothstep(0.59h, 0.97h, abs(input.river.x));
                reflection = lerp(reflection, reflectedLuma * half3(0.93h, 1.02h, 1.05h),
                    _VignetteWater * lerp(0.27h, 0.97h, greenBank));
                fresnel *= 1.0h - _VignetteWater * greenBank * 0.44h;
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
                // Region rivers: whitewater only on the steeper reaches, and a thinner line on lake shores.
                half whitewater = _RegionWater > 0.5 ? smoothstep(0.55h, 0.95h, rapid) : rapid;
                half shoreLine = _RegionWater > 0.5 && input.region.w < 1.5h ? 0.35h : 1.0h;
                half foam = saturate(whitewater * broken + contact * shoreLine * smoothstep(0.31h, 0.77h, fleck) * (0.27h + rapid * 0.72h));
                if (_VignetteWater > 0.5)
                {
                    float2 streakUV = flow * float2(0.62, 0.28) + curl.yx * 0.41;
                    half bubbles = SAMPLE_TEXTURE2D(_RiffleFoam, sampler_RiffleFoam, streakUV).r;
                    half threads = smoothstep(0.27h, 0.71h, bubbles * 0.36h + surge * 0.34h + saturate(lines) * 0.43h);
                    half crest = smoothstep(0.29h, 0.86h, rapid) * lerp(0.55h, 1.0h, 1.0h - smoothstep(0.20h, 0.90h, gap));
                    foam = saturate(threads * crest * 1.64h + contact * rapid * bubbles * 1.14h);
                }
                foam = saturate(foam + floodRapids * (0.46h * rapid * broken + 0.24h * contact));
                half3 foamColour = lerp(half3(0.77h, 0.86h, 0.87h), half3(1.22h, 1.24h, 1.22h), _VignetteWater);
                colour = lerp(colour, foamColour * lerp(0.60h, 1.05h, sun.shadowAttenuation), foam);
                return RegionOutput(RegionApplyAir(colour, input.world), 1.0h);
            }
            ENDHLSL
        }
    }
}
