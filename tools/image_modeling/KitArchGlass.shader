Shader "VastCore/KitArchGlass"
{
    // VIM-003 kit_v2: Solar-control architectural glass shader with:
    // - Schlick Fresnel (dark slate-blue interior depth straight on, crisp mirror reflection at grazing angles)
    // - Box-projected ReflectionProbe sampling (uses URP Forward+ GlossyEnvironmentReflection with probe.boxProjection = true!)
    // - Subtle tempered/float-glass surface waviness normal distortion (breaks razor-straight synthetic horizon lines)
    // - Raycast Architectural Interior Mapping (deep 6 m gallery hall: concrete slab, acoustic ceiling, structural columns,
    //   restrained linear LED bars, corner AO, subtle dusk glow) rendered identically across LOD0, LOD1, and LOD2!
    Properties
    {
        _GlassTint ("Glass Absorption Tint", Color) = (0.045, 0.068, 0.088, 1.0)
        _ReflectTint ("Reflection Tint", Color) = (0.80, 0.90, 1.00, 1.0)
        _F0 ("Fresnel F0 (Normal Incidence)", Range(0.02, 0.45)) = 0.16
        _FresnelMax ("Fresnel Max (Grazing)", Range(0.5, 1.0)) = 0.90
        _FresnelPower ("Fresnel Power", Range(2.0, 6.0)) = 3.5
        _Roughness ("Glass Micro Roughness", Range(0.0, 0.18)) = 0.055
        _WaveStrength ("Tempered Glass Wave Strength", Range(0.0, 0.03)) = 0.015
        _InteriorDepth ("Interior Room Depth (ratio)", Range(0.8, 3.0)) = 1.75
        _InteriorBrightness ("Interior Brightness", Range(0.0, 2.0)) = 0.62
        _LampStrength ("Interior Ceiling Lamp Glow", Range(0.0, 4.0)) = 0.42
        _IsDusk ("Dusk Interior Factor", Range(0.0, 1.0)) = 0.0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _GlassTint;
                half4 _ReflectTint;
                half _F0;
                half _FresnelMax;
                half _FresnelPower;
                half _Roughness;
                half _WaveStrength;
                half _InteriorDepth;
                half _InteriorBrightness;
                half _LampStrength;
                half _IsDusk;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 tangentOS : TANGENT;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 tangentWS : TEXCOORD2;
                half3 bitangentWS : TEXCOORD3;
                float2 uv : TEXCOORD4;
                half4 color : TEXCOORD5;
            };

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs vp = GetVertexPositionInputs(v.positionOS.xyz);
                VertexNormalInputs vn = GetVertexNormalInputs(v.normalOS, v.tangentOS);
                o.positionCS = vp.positionCS;
                o.positionWS = vp.positionWS;
                o.normalWS = vn.normalWS;
                o.tangentWS = vn.tangentWS;
                o.bitangentWS = vn.bitangentWS;
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            // Deterministic orthonormal window basis with sloped/skylight fallback (zero ddx/ddy quad skew)
            void WindowFrame(float2 uv, float3 posWS, half3 nWS, out float3 tWS, out float3 bWS)
            {
                float3 n = normalize((float3)nWS);
                bool steep = abs(n.y) > 0.92;
                float3 refUp = steep ? float3(0.0, 0.0, 1.0) : float3(0.0, 1.0, 0.0);
                tWS = normalize(cross(n, refUp));
                bWS = normalize(cross(tWS, n));
                // Ensure bWS points +Y on vertical/sloped facades
                if (!steep && bWS.y < 0.0) bWS = -bWS;
            }

            // Raycast monumental gallery room behind the solar-control window pane (UV in [0,1]x[0,1])
            half3 ArchitecturalInterior(
                float2 uv, float2 roomSeed, float3 viewDirWS, float3 nWS, float3 tWS, float3 bWS,
                half3 skyAmb, half3 sunCol)
            {
                float rA = Hash21(roomSeed * 17.3 + 1.1);
                float rB = Hash21(roomSeed * 31.7 + 7.9);

                float2 cell = uv - 0.5; // [-0.5, 0.5]
                float3 incoming = -normalize(viewDirWS);
                float3 ray = float3(
                    dot(incoming, tWS),
                    dot(incoming, bWS),
                    max(dot(incoming, -nWS), 0.14));

                // Deep gallery hall proportions
                float hw = 0.78;
                float hh = 0.62;
                float depth = _InteriorDepth * lerp(0.88, 1.18, rA);
                float3 p0 = float3(cell.x, cell.y, 0.0);

                float tx = (ray.x >= 0.0 ? (hw - p0.x) : (-hw - p0.x)) / (abs(ray.x) > 1e-4 ? ray.x : 1e-4);
                float ty = (ray.y >= 0.0 ? (hh - p0.y) : (-hh - p0.y)) / (abs(ray.y) > 1e-4 ? ray.y : 1e-4);
                float tz = depth / ray.z;
                float tHit = min(min(max(tx, 0.0), max(ty, 0.0)), max(tz, 0.0));
                float3 hit = p0 + ray * tHit;

                bool isCeil = (abs(tHit - ty) < 1e-3) && (ray.y > 0.0);
                bool isFloor = (abs(tHit - ty) < 1e-3) && (ray.y <= 0.0);
                bool isSide = (abs(tHit - tx) < 1e-3);

                // Minimalist museum concrete/stone palette (calm dark-slate tone matching hero.jpg)
                half3 backCol = half3(0.11h, 0.12h, 0.135h) * lerp(0.86h, 1.14h, (half)rB);
                half3 surf = backCol;
                if (isSide) surf = half3(0.15h, 0.155h, 0.165h);
                if (isFloor) surf = half3(0.065h, 0.070h, 0.078h);
                if (isCeil) surf = half3(0.20h, 0.205h, 0.21h);

                // Subtle acoustic ceiling coffers (calm broad variation, no harsh thin strips)
                if (isCeil)
                {
                    float baffle = 0.88 + 0.12 * cos(hit.z * 16.0);
                    surf *= (half)baffle;
                }
                if (!isCeil && !isFloor && !isSide)
                {
                    float colPos = (rA - 0.5) * 0.55;
                    float colBand = 1.0 - smoothstep(0.0, 0.06, abs(hit.x - colPos));
                    float plinth = 1.0 - smoothstep(-hh + 0.14, -hh + 0.18, hit.y);
                    surf *= lerp(1.0h, 0.60h, (half)max(colBand * 0.7, plinth * 0.5));
                }

                float edge = min(min(hw - abs(hit.x), hh - abs(hit.y)), depth - hit.z);
                half cornerAO = (half)lerp(0.45, 1.0, smoothstep(0.0, 0.24, edge));

                half dAtten = (half)exp(-hit.z * 0.90);
                half3 daylight = skyAmb * (0.65h * dAtten + 0.10h) + sunCol * (0.12h * dAtten);

                // Broad soft recessed ceiling coffer light panels (rests quietly in overcast daylight, warm glow at dusk)
                float cofferX = 1.0 - smoothstep(0.10, 0.34, abs(hit.x));
                float cofferZ = smoothstep(0.25, 0.55, hit.z) * (1.0 - smoothstep(depth - 0.50, depth - 0.20, hit.z));
                half lampMask = isCeil ? (half)(cofferX * cofferZ) : 0.0h;
                half litBay = step(0.15h, (half)frac(rA * 5.3 + rB * 3.1));
                half lampPower = _LampStrength * lerp(0.40h, 1.55h, _IsDusk) * litBay;
                half3 warmFill = half3(1.0h, 0.80h, 0.52h) * (lampPower * 0.22h * (0.35h + 0.65h * (half)smoothstep(-hh, hh, hit.y)));
                half3 lampEmit = half3(1.0h, 0.84h, 0.60h) * (lampMask * lampPower * 0.55h);

                // Subtle optional upper roller-blind band on ~28% of bays
                half blindMix = 0.0h;
                half3 blindCol = half3(0, 0, 0);
                if (rB > 0.72 && uv.y > lerp(0.76, 0.88, rA))
                {
                    blindMix = 0.82h;
                    half slat = (half)(0.92 + 0.08 * sin(uv.y * 120.0));
                    blindCol = half3(0.18h, 0.185h, 0.19h) * slat * (skyAmb * 0.65h + half3(0.06h, 0.06h, 0.06h));
                }

                half3 roomCol = surf * cornerAO * (daylight + warmFill) + lampEmit;
                roomCol *= _InteriorBrightness;
                return lerp(roomCol, blindCol, blindMix);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 geomN = normalize((float3)i.normalWS);
                float3 viewDirWS = GetWorldSpaceNormalizeViewDir(i.positionWS);
                float3 tWS, bWS;
                WindowFrame(i.uv, i.positionWS, (half3)geomN, tWS, bWS);

                // Per-pane subtle tempered-glass pillow/wave normal distortion
                float2 roomSeed = i.color.rg * 9.0 + float2(i.color.b * 3.0, 0.0);
                float phi = Hash21(roomSeed + 4.7) * 6.28318;
                float2 c = (i.uv - 0.5) * 3.14159;
                float waveX = sin(c.x + phi * 0.5) * cos(c.y * 0.8) * _WaveStrength;
                float waveY = cos(c.x * 0.7) * sin(c.y + phi * 0.3) * _WaveStrength;
                half3 nGlass = (half3)normalize(geomN + tWS * waveX + bWS * waveY);

                // Schlick Fresnel calibrated for solar-control architectural glass
                half ndotv = saturate(dot(nGlass, (half3)viewDirWS));
                half fresnel = lerp(_F0, _FresnelMax, pow(1.0h - ndotv, _FresnelPower));

                // Box-projected cubemap reflection via URP Forward+ probe sampling
                half3 reflDir = reflect(-(half3)viewDirWS, nGlass);
                half3 envRefl = GlossyEnvironmentReflection(
                    reflDir, i.positionWS, _Roughness, 1.0h, GetNormalizedScreenSpaceUV(i.positionCS));
                // Gently soften the razor horizon seam between ground plane and sky dome by blending in
                // higher sky-cloud bounce near level reflections (emulates real solar-control double-glazing diffusion)
                half3 skyReflUp = GlossyEnvironmentReflection(
                    normalize(half3(reflDir.x, max(abs(reflDir.y), 0.14h) + 0.08h, reflDir.z)),
                    i.positionWS, max(_Roughness, 0.09h), 1.0h, GetNormalizedScreenSpaceUV(i.positionCS));
                half horizonSoft = smoothstep(-0.22h, 0.08h, reflDir.y);
                envRefl = lerp(lerp(envRefl, skyReflUp * 0.72h, 0.58h), envRefl, horizonSoft) * _ReflectTint.rgb;

                // Subtle direct sun specular glint on glass
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 hDir = normalize(sun.direction + (half3)viewDirWS);
                half nh = saturate(dot(nGlass, hDir));
                half sunSpec = pow(nh, 220.0h) * sun.shadowAttenuation * 0.75h;

                // Unified Interior Mapping across ALL LODs (LOD0, LOD1, LOD2)
                half3 skyAmb = SampleSH((half3)geomN);
                half3 interior = ArchitecturalInterior(i.uv, roomSeed, viewDirWS, geomN, tWS, bWS, skyAmb, sun.color);
                half3 transmitted = interior * (half3(0.76h, 0.88h, 0.96h) * 0.88h) + _GlassTint.rgb * (skyAmb * 0.55h + 0.02h);

                float edgePx = min(min(i.uv.x, 1.0 - i.uv.x), min(i.uv.y, 1.0 - i.uv.y));
                half edgeAO = (half)lerp(0.55, 1.0, smoothstep(0.0, 0.055, edgePx));
                transmitted *= edgeAO;

                half3 color = lerp(transmitted, envRefl, fresnel) + sun.color * sunSpec * fresnel;
                return half4(color, 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
