Shader "VastCore/KitWallPBR"
{
    // VIM-003 kit_v2: Board-marked concrete PBR shader with:
    // - Full URP MaskMap (R=Metallic, G=AO, B=Height, A=Smoothness)
    // - Variance-preserving 3-tap Stochastic Anti-Tiling on Concrete034 (1.1 x 0.55 m) in world-space metric coords
    // - Second macro octave breakup (eliminates 1.1 m grid repetition at 2 m close-up)
    // - World-space macro weathering (base splash 0..2.4 m, parapet & sill rain streaks, portal soffit AO, monolithic fBM)
    // - Specular AA + Specular Occlusion + URP Forward+ (_CLUSTER_LIGHT_LOOP) lighting
    Properties
    {
        _BaseMap ("Wall Atlas BaseColor", 2D) = "white" {}
        [Normal] _BumpMap ("Wall Atlas Normal (GL)", 2D) = "bump" {}
        _MaskMap ("Wall Atlas MaskMap (R=M G=AO B=H A=S)", 2D) = "white" {}
        _DetailAlbedoMap ("Detail Concrete034 (1.1x0.55m)", 2D) = "grey" {}
        [Normal] _DetailNormalMap ("Detail Concrete034 Normal (GL)", 2D) = "bump" {}
        _DetailMaskMap ("Detail MaskMap (R=M G=AO B=H A=S)", 2D) = "white" {}
        _DetailTileM ("Detail Tile Size (m)", Vector) = (1.1, 0.55, 0.27, 0.85)
        _DetailAlbedoStrength ("Detail Albedo Strength", Range(0, 2)) = 0.72
        _DetailNormalStrength ("Detail Normal Strength", Range(0, 2)) = 0.85
        _WallNormalScale ("Wall Normal Scale", Range(0, 2)) = 1.0
        _BaseColorTint ("Tint", Color) = (1, 1, 1, 1)
        _WeatheringStrength ("Macro Weathering Strength", Range(0, 2)) = 1.0
        _VertexAOStrength ("Baked Vertex AO Strength", Range(0, 1.5)) = 1.0
        _UseStochastic ("Use Stochastic Anti-Tiling", Range(0, 1)) = 1.0
        _BuildingHeight ("Building Height (m)", Float) = 26.0
        _SillHeights ("Sill Y0, Y1, Roof Y", Vector) = (11.0, 18.3, 26.0, 0.0)
        _PortalBoundsX ("Portal Xmin, Xmax, Depth", Vector) = (-52.0, -20.0, -24.0, 9.0)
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
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _DetailTileM;
                half4 _BaseColorTint;
                half _DetailAlbedoStrength;
                half _DetailNormalStrength;
                half _WallNormalScale;
                half _WeatheringStrength;
                half _VertexAOStrength;
                half _UseStochastic;
                float _BuildingHeight;
                float4 _SillHeights;
                float4 _PortalBoundsX;
            CBUFFER_END

            TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
            TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
            TEXTURE2D(_MaskMap); SAMPLER(sampler_MaskMap);
            TEXTURE2D(_DetailAlbedoMap); SAMPLER(sampler_DetailAlbedoMap);
            TEXTURE2D(_DetailNormalMap); SAMPLER(sampler_DetailNormalMap);
            TEXTURE2D(_DetailMaskMap); SAMPLER(sampler_DetailMaskMap);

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
                float4 shadowCoord : TEXCOORD6;
            };

            float Hash21(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }

            float2 Hash22(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * float3(0.1031, 0.1030, 0.0973));
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.xx + p3.yz) * p3.zy);
            }

            float Noise2D(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(
                    lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                    lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x),
                    f.y);
            }

            float Fbm2(float2 p)
            {
                return Noise2D(p) * 0.65 + Noise2D(p * 2.13 + float2(13.7, 7.1)) * 0.35;
            }

            // Triangular simplex grid weights for seamless stochastic tiling (Heitz & Neyret 2018)
            void TriangleGrid(float2 uv, out float w1, out float w2, out float w3,
                              out int2 v1, out int2 v2, out int2 v3)
            {
                uv *= 3.464101615; // 2 * sqrt(3)
                float2 skewed = mul(float2x2(1.0, 0.0, -0.57735027, 1.15470054), uv);
                int2 baseId = int2(floor(skewed));
                float2 t = frac(skewed);
                float3 bar = float3(t.x, t.y, 1.0 - t.x - t.y);
                if (bar.z > 0.0)
                {
                    w1 = bar.z; w2 = bar.y; w3 = bar.x;
                    v1 = baseId; v2 = baseId + int2(0, 1); v3 = baseId + int2(1, 0);
                }
                else
                {
                    w1 = -bar.z; w2 = 1.0 - bar.y; w3 = 1.0 - bar.x;
                    v1 = baseId + int2(1, 1); v2 = baseId + int2(1, 0); v3 = baseId + int2(0, 1);
                }
            }

            float2 CellTransform(float2 uv, int2 cellId)
            {
                float2 r = Hash22(float2(cellId));
                // Random offset + subtle horizontal flip or 180-deg flip (keeps horizontal concrete trowel grain realistic!)
                float flipX = r.x > 0.5 ? -1.0 : 1.0;
                float flipY = r.y > 0.5 ? -1.0 : 1.0;
                float2 ofs = Hash22(float2(cellId) + float2(17.3, 41.9));
                return float2(uv.x * flipX, uv.y * flipY) + ofs;
            }

            void SampleConcreteDetailStochastic(
                float2 stM, out half detLum, out half3 detNormTS, out half detAO, out half detRough)
            {
                float2 tile = max(_DetailTileM.xy, float2(0.1, 0.1));
                float2 uv = stM / tile;
                float2 dx = ddx(uv);
                float2 dy = ddy(uv);

                // Base single-tile sample (for comparison / blend fallback)
                if (_UseStochastic < 0.01h)
                {
                    half3 c0 = SAMPLE_TEXTURE2D(_DetailAlbedoMap, sampler_DetailAlbedoMap, uv).rgb;
                    half4 m0 = SAMPLE_TEXTURE2D(_DetailMaskMap, sampler_DetailMaskMap, uv);
                    detLum = c0.g * 2.0h;
                    detNormTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_DetailNormalMap, sampler_DetailNormalMap, uv), _DetailNormalStrength);
                    detAO = m0.g;
                    detRough = 1.0h - m0.a;
                    return;
                }

                float w1, w2, w3;
                int2 v1, v2, v3;
                // Slightly scale simplex lattice so triangle blending covers ~1.3 m cells (breaking 1.1x0.55 m grid completely)
                TriangleGrid(uv * 0.55, w1, w2, w3, v1, v2, v3);
                float2 uv1 = CellTransform(uv, v1);
                float2 uv2 = CellTransform(uv, v2);
                float2 uv3 = CellTransform(uv, v3);

                // Blend weight sharpen to keep texture crisp while hiding seams
                float3 w = float3(w1, w2, w3);
                w = pow(max(w, 1e-4), 3.0);
                w /= (w.x + w.y + w.z);
                float invVarNorm = rsqrt(max(dot(w, w), 0.333));

                half c1 = SAMPLE_TEXTURE2D_GRAD(_DetailAlbedoMap, sampler_DetailAlbedoMap, uv1, dx, dy).g;
                half c2 = SAMPLE_TEXTURE2D_GRAD(_DetailAlbedoMap, sampler_DetailAlbedoMap, uv2, dx, dy).g;
                half c3 = SAMPLE_TEXTURE2D_GRAD(_DetailAlbedoMap, sampler_DetailAlbedoMap, uv3, dx, dy).g;
                half cMean = 0.5h;
                half cBlend = (half)(w.x * (c1 - cMean) + w.y * (c2 - cMean) + w.z * (c3 - cMean)) * (half)invVarNorm + cMean;

                // Secondary macro octave (~4x larger, rotated slightly) breaks any subtle remaining pattern
                float2 uvM = float2(uv.x * 0.24 - uv.y * 0.08, uv.x * 0.08 + uv.y * 0.24) + float2(0.37, 0.71);
                half cMac = SAMPLE_TEXTURE2D(_DetailAlbedoMap, sampler_DetailAlbedoMap, uvM).g;
                half combined = lerp(cBlend, cBlend * (cMac * 2.0h), 0.32h);
                detLum = clamp(combined * 2.0h, 0.45h, 1.55h);

                half3 n1 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_DetailNormalMap, sampler_DetailNormalMap, uv1, dx, dy), _DetailNormalStrength);
                half3 n2 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_DetailNormalMap, sampler_DetailNormalMap, uv2, dx, dy), _DetailNormalStrength);
                half3 n3 = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_DetailNormalMap, sampler_DetailNormalMap, uv3, dx, dy), _DetailNormalStrength);
                detNormTS = normalize(n1 * (half)w.x + n2 * (half)w.y + n3 * (half)w.z);

                half4 m1 = SAMPLE_TEXTURE2D_GRAD(_DetailMaskMap, sampler_DetailMaskMap, uv1, dx, dy);
                half4 m2 = SAMPLE_TEXTURE2D_GRAD(_DetailMaskMap, sampler_DetailMaskMap, uv2, dx, dy);
                half4 m3 = SAMPLE_TEXTURE2D_GRAD(_DetailMaskMap, sampler_DetailMaskMap, uv3, dx, dy);
                half4 mBlend = m1 * (half)w.x + m2 * (half)w.y + m3 * (half)w.z;
                detAO = lerp(1.0h, mBlend.g, 0.85h);
                detRough = 1.0h - mBlend.a;
            }

            half SpecularAA(float3 nWS, half roughness)
            {
                float3 dndx = ddx(nWS);
                float3 dndy = ddy(nWS);
                float var = dot(dndx, dndx) + dot(dndy, dndy);
                float r = max((float)roughness, 0.045);
                return (half)sqrt(saturate(r * r + min(var * 0.5, 0.16)));
            }

            half SpecularOcclusion(half ndotv, half ao, half roughness)
            {
                half expn = exp2(-16.0h * roughness - 1.0h);
                return saturate(pow(max(ndotv + ao, 1e-4h), expn) - 1.0h + ao);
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
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.color = v.color;
                o.shadowCoord = GetShadowCoord(vp);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 geomN = normalize(i.normalWS);
                float3 posWS = i.positionWS;
                float viewDist = distance(_WorldSpaceCameraPos, posWS);

                // Dominant wall-plane coordinates in metres (Unity Y-up)
                float2 stM = (abs(geomN.y) > 0.7h) ? posWS.xz
                           : (abs(geomN.x) > 0.7h) ? float2(posWS.z, posWS.y)
                                                   : float2(posWS.x, posWS.y);

                // 1. Base atlas samples (delighted board-marked concrete + GL normal + MaskMap)
                half3 baseCol = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).rgb * _BaseColorTint.rgb;
                half3 baseNormTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, i.uv), _WallNormalScale);
                half4 wallMask = SAMPLE_TEXTURE2D(_MaskMap, sampler_MaskMap, i.uv);
                half wallMet = wallMask.r;
                half wallAO = wallMask.g;
                half wallRough = 1.0h - wallMask.a;

                // 2. Stochastic multi-scale Concrete034 micro detail
                half detLum, detAO, detRough;
                half3 detNormTS;
                SampleConcreteDetailStochastic(stM, detLum, detNormTS, detAO, detRough);

                half nearFade = (half)(1.0 - smoothstep(35.0, 120.0, viewDist));
                half3 albedo = baseCol * lerp(1.0h, detLum, _DetailAlbedoStrength * lerp(0.45h, 1.0h, nearFade));
                // Subtle blend of detail & atlas normal (Whiteout blend)
                half3 nDet = lerp(half3(0, 0, 1), detNormTS, nearFade);
                half3 normalTS = normalize(half3(baseNormTS.xy + nDet.xy, baseNormTS.z * nDet.z));

                // Physical roughness & AO fusion + baked geometric vertex AO (i.color.g)
                half roughness = clamp(lerp(wallRough, (wallRough + detRough) * 0.5h, 0.65h), 0.58h, 0.96h);
                half vAO = saturate(lerp(1.0h, i.color.g, _VertexAOStrength));
                half ao = clamp(wallAO * lerp(1.0h, detAO, 0.6h) * vAO, 0.14h, 1.0h);
                albedo *= lerp(1.0h, vAO, 0.35h * saturate(_VertexAOStrength));

                // 3. World-space macro variation & weathering (subtle, monolithic architectural concrete)
                if (_WeatheringStrength > 0.001h)
                {
                    half ws = _WeatheringStrength;
                    // Per-panel subtle tone shift encoded in vertex color R (0.45..0.55)
                    half panelTone = 1.0h + (i.color.r - 0.5h) * 0.65h * ws;
                    albedo *= clamp(panelTone, 0.92h, 1.08h);

                    // Monolithic large-scale tone drift across 72x26 m facade
                    float macro = Fbm2(stM * 0.055 + float2(3.1, 1.7));
                    float macroCool = Fbm2(stM * 0.095 + float2(11.4, 5.9));
                    half3 macroTint = lerp(half3(0.95h, 0.94h, 0.92h), half3(1.05h, 1.04h, 1.02h), (half)macro);
                    macroTint *= lerp(half3(0.98h, 0.99h, 1.01h), half3(1.02h, 1.00h, 0.98h), (half)macroCool);
                    albedo = lerp(albedo, albedo * macroTint, 0.85h * ws);
                    roughness = clamp(roughness + (half)(macro - 0.5) * 0.14h * ws, 0.55h, 0.96h);

                    // Vertical walls only: base ground splash + parapet rain streaks + sill drip lines
                    half isVert = (half)(1.0 - smoothstep(0.55, 0.85, abs(geomN.y)));
                    float hM = posWS.y;

                    // Base splash / rising damp (0..2.6 m)
                    float splashN = Fbm2(float2(stM.x * 0.42, hM * 0.9));
                    half splash = isVert * (half)(1.0 - smoothstep(0.0, 2.4 + (splashN - 0.5) * 1.4, hM));
                    albedo *= lerp(1.0h, 0.80h, splash * 0.85h * ws);
                    roughness = lerp(roughness, 0.93h, splash * 0.65h * ws);
                    ao *= lerp(1.0h, 0.78h, splash * 0.75h * ws);

                    // Parapet top rain streaks descending from y=26 m
                    float streak = Noise2D(float2(stM.x * 0.85, hM * 0.11));
                    float streakFine = Noise2D(float2(stM.x * 2.7, hM * 0.16 + 4.3));
                    float streakComb = smoothstep(0.32, 0.88, streak * 0.65 + streakFine * 0.35);
                    float topDrop = smoothstep(_SillHeights.z - 6.5, _SillHeights.z, hM);
                    half topStain = isVert * (half)(topDrop * streakComb);
                    albedo *= lerp(1.0h, 0.86h, topStain * 0.9h * ws);
                    roughness = lerp(roughness, 0.90h, topStain * 0.4h * ws);

                    // Faint drips below window sill levels (11.0 m and 18.3 m)
                    float s0 = smoothstep(_SillHeights.x - 2.8, _SillHeights.x, hM) * step(hM, _SillHeights.x + 0.05);
                    float s1 = smoothstep(_SillHeights.y - 2.5, _SillHeights.y, hM) * step(hM, _SillHeights.y + 0.05);
                    half sillDrip = isVert * (half)((s0 + s1) * streakComb);
                    albedo *= lerp(1.0h, 0.90h, sillDrip * 0.85h * ws);

                    // Portal tunnel soffit / inner wall AO (Unity X in [-52, -20], Y in [0, 9.2], Z in [-24, 0])
                    float inX = smoothstep(_PortalBoundsX.x - 0.6, _PortalBoundsX.x + 1.2, posWS.x)
                              * (1.0 - smoothstep(_PortalBoundsX.y - 1.2, _PortalBoundsX.y + 0.6, posWS.x));
                    float inY = 1.0 - smoothstep(_PortalBoundsX.w - 0.2, _PortalBoundsX.w + 0.8, hM);
                    float inZ = smoothstep(_PortalBoundsX.z - 0.5, _PortalBoundsX.z + 2.5, posWS.z)
                              * (1.0 - smoothstep(-2.5, 0.5, posWS.z));
                    float portalDeep = inX * inY * inZ;
                    ao *= lerp(1.0h, 0.62h, (half)(portalDeep * ws));
                    albedo *= lerp(1.0h, 0.88h, (half)(portalDeep * 0.7 * ws));
                }

                // TBN -> World normal
                half3 tangentWS = normalize(i.tangentWS);
                half3 bitangentWS = normalize(i.bitangentWS);
                half3 normalWS = normalize(mul(normalTS, half3x3(tangentWS, bitangentWS, geomN)));
                roughness = SpecularAA(normalWS, roughness);

                // URP PBR Lighting (Forward+ safe)
                InputData inputData = (InputData)0;
                inputData.positionWS = posWS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = GetWorldSpaceNormalizeViewDir(posWS);
                inputData.shadowCoord = TransformWorldToShadowCoord(posWS);
                inputData.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(i.positionCS);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.shadowMask = half4(1, 1, 1, 1);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = wallMet;
                surfaceData.specular = half3(0, 0, 0);
                surfaceData.smoothness = 1.0h - roughness;
                surfaceData.normalTS = normalTS;
                surfaceData.emission = half3(0, 0, 0);
                surfaceData.occlusion = ao;
                surfaceData.alpha = 1.0h;

                half4 col = UniversalFragmentPBR(inputData, surfaceData);
                return col;
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
