Shader "RegionMap3D/RegionTownSolid"
{
    // DS-016 Phase S1 対応版：街の建物・店舗・倉庫・屋根のフルPBR＋Interior Mapping＋接地スカート＋DBuffer Decal＋雨天濡れ対応シェーダー。
    // 頂点フォーマット（POSITION, NORMAL, COLOR, TEXCOORD0=面上のm, TEXCOORD1=面種別・軒高・窓型・壁長）は従来と完全互換。
    Properties
    {
        [HideInInspector] _BaseColor ("Tint", Color) = (1,1,1,1)
        _BrickMap ("Brick (2.5 m)", 2D) = "grey" {}
        _ConcreteMap ("Concrete (1.1 m)", 2D) = "grey" {}
        _LimestoneMap ("Limestone (2.4 m)", 2D) = "grey" {}
        [Normal][NoScaleOffset] _BrickNormalMap ("Brick Normal (GL)", 2D) = "bump" {}
        [Normal][NoScaleOffset] _ConcreteNormalMap ("Concrete Normal (GL)", 2D) = "bump" {}
        [Normal][NoScaleOffset] _PlasterNormalMap ("Plaster / Limestone Normal (GL)", 2D) = "bump" {}
        [Normal][NoScaleOffset] _MetalNormalMap ("Corrugated Metal Normal (GL)", 2D) = "bump" {}
        [Normal][NoScaleOffset] _RoofTileNormalMap ("Roof Tile Normal (GL)", 2D) = "bump" {}
        _NormalScale ("Normal Strength", Range(0, 2)) = 1.0
        _SkirtHeight ("Ground Skirt Height (m)", Range(0, 1.5)) = 0.65
        _InteriorDepth ("Interior Mapping Strength", Range(0, 1)) = 1.0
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
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            #include "VastcoreSurfaceTech.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BrickMap_ST, _ConcreteMap_ST, _LimestoneMap_ST;
                half _NormalScale;
                half _SkirtHeight;
                half _InteriorDepth;
            CBUFFER_END

            TEXTURE2D(_BrickMap); SAMPLER(sampler_BrickMap);
            TEXTURE2D(_ConcreteMap); SAMPLER(sampler_ConcreteMap);
            TEXTURE2D(_LimestoneMap); SAMPLER(sampler_LimestoneMap);
            TEXTURE2D(_BrickNormalMap); SAMPLER(sampler_BrickNormalMap);
            TEXTURE2D(_ConcreteNormalMap); SAMPLER(sampler_ConcreteNormalMap);
            TEXTURE2D(_PlasterNormalMap); SAMPLER(sampler_PlasterNormalMap);
            TEXTURE2D(_MetalNormalMap); SAMPLER(sampler_MetalNormalMap);
            TEXTURE2D(_RoofTileNormalMap); SAMPLER(sampler_RoofTileNormalMap);

            #define KIND_HOUSE_PLASTER 1
            #define KIND_HOUSE_BRICK 2
            #define KIND_BLOCK_CONCRETE 3
            #define KIND_BLOCK_BRICK 4
            #define KIND_BLOCK_LIMESTONE 5
            #define KIND_SHED_METAL 6
            #define KIND_PITCHED_ROOF 7
            #define KIND_FLAT_ROOF 8
            #define KIND_RIBBED_ROOF 9
            #define WIN_PUNCHED 1
            #define WIN_RIBBON 2
            #define WIN_HOUSE 3

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                float2 uv : TEXCOORD0;
                float4 surface : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 color : TEXCOORD2;
                float2 uv : TEXCOORD3;
                nointerpolation float4 surface : TEXCOORD4;
            };

            Varyings Vert(Attributes input)
            {
                Varyings o;
                VertexPositionInputs p = GetVertexPositionInputs(input.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.positionWS = p.positionWS;
                o.normalWS = TransformObjectToWorldNormal(input.normalOS);
                o.color = input.color.rgb;
                o.uv = input.uv;
                o.surface = input.surface;
                return o;
            }

            #define DETAIL(tex, uv) (SAMPLE_TEXTURE2D(tex, sampler##tex, uv).rgb / max(SAMPLE_TEXTURE2D_LOD(tex, sampler##tex, uv, 12).rgb, 0.02))

            float Box(float x, float halfWidth, float fw)
            {
                return saturate((halfWidth - abs(x)) / max(fw, 1e-4) + 0.5);
            }

            float Windows(float2 st, float len, float top, int pattern, out float frame, out float2 winCellUV, out float2 roomKey)
            {
                frame = 0;
                winCellUV = 0;
                roomKey = 0;
                if (pattern == 0) return 0;
                float bay = 4.0, storey = 3.0, winW = 1.7, winH = 1.55, sill = 0.85, ground = 1.0;
                if (pattern == WIN_RIBBON) { winW = 3.7; winH = 1.9; sill = 0.6; }
                if (pattern == WIN_HOUSE) { bay = 3.2; storey = 2.8; winW = 1.2; winH = 1.3; sill = 0.9; ground = 0.0; }
                float cols = max(1.0, floor((len - 1.0) / bay));
                float u = st.x / bay + cols * 0.5;
                float col = floor(u);
                float row = floor(st.y / storey);
                float fv = st.y / storey - row;
                float rows = floor((top - 0.4) / storey);
                float inside = (col >= 0 && col < cols && row >= ground && row < rows && st.y > 0) ? 1 : 0;
                float2 fw = fwidth(float2(u, st.y / storey));
                float hu = winW / bay * 0.5, hv = winH / storey * 0.5;
                float cu = frac(u) - 0.5, cv = fv - (sill / storey + hv);
                winCellUV = float2(cu / max(hu * 2.0, 1e-3), cv / max(hv * 2.0, 1e-3));
                roomKey = float2(col, row);
                float sharp = Box(cu, hu, fw.x) * Box(cv, hv, fw.y);
                float wide = Box(cu, hu + 0.06, fw.x) * Box(cv, hv + 0.05, fw.y);
                frame = (wide - sharp) * inside;
                float far = saturate(max(fw.x, fw.y) * 2.5 - 0.5);
                float average = 4.0 * hu * hv * saturate((rows - ground) / max(rows, 1.0));
                return lerp(sharp * inside, average * step(1.0, rows - ground + 0.01), far);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 geomNormal = normalize(i.normalWS);
                int kind = (int)round(i.surface.x);
                float top = i.surface.y;
                int pattern = (int)round(i.surface.z);
                float len = i.surface.w;
                float2 st = i.uv;
                float viewDist = distance(_WorldSpaceCameraPos, i.positionWS);
                half nearNormalFade = (half)(1.0 - smoothstep(45.0, 110.0, viewDist)) * _NormalScale;

                half3 vc = RegionDisplayToLinear(i.color * _BaseColor.rgb);
                half3 albedo = vc;
                half roughness = 0.80h;
                half metallic = 0.0h;
                half surfaceAO = 1.0h;
                half3 normalTS = half3(0, 0, 1);

                if (kind == KIND_HOUSE_BRICK || kind == KIND_BLOCK_BRICK)
                {
                    float2 uvBrick = st / float2(2.5, 1.25);
                    albedo = SAMPLE_TEXTURE2D(_BrickMap, sampler_BrickMap, uvBrick).rgb * vc / 0.45;
                    if (nearNormalFade > 0.01h)
                        normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BrickNormalMap, sampler_BrickNormalMap, uvBrick), nearNormalFade * 0.95h);
                    roughness = 0.82h;
                }
                else if (kind == KIND_BLOCK_CONCRETE || kind == KIND_FLAT_ROOF)
                {
                    float scale = kind == KIND_FLAT_ROOF ? 3.0 : 1.0;
                    float2 uvConc = st / (float2(1.1, 0.55) * scale);
                    half3 det = DETAIL(_ConcreteMap, uvConc);
                    albedo = vc * lerp(1.0, det, 0.8);
                    if (nearNormalFade > 0.01h)
                        normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_ConcreteNormalMap, sampler_ConcreteNormalMap, uvConc), nearNormalFade * 0.85h);
                    roughness = lerp(0.86h, 0.68h, saturate(det.g * 0.5h));
                }
                else if (kind == KIND_BLOCK_LIMESTONE || kind == KIND_HOUSE_PLASTER)
                {
                    float strength = kind == KIND_HOUSE_PLASTER ? 0.45 : 0.9;
                    float2 uvStone = st / 2.4;
                    albedo = vc * lerp(1.0, DETAIL(_LimestoneMap, uvStone), strength);
                    if (nearNormalFade > 0.01h)
                        normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_PlasterNormalMap, sampler_PlasterNormalMap, uvStone), nearNormalFade * (kind == KIND_HOUSE_PLASTER ? 0.55h : 0.85h));
                    roughness = kind == KIND_HOUSE_PLASTER ? 0.76h : 0.70h;
                }
                else if (kind == KIND_SHED_METAL || kind == KIND_RIBBED_ROOF)
                {
                    float x = st.x / 0.6;
                    float fw = fwidth(x);
                    float fade = saturate(1.5 - fw * 2.0);
                    float rib = 0.5 + 0.5 * cos(x * 6.2832);
                    albedo = vc * lerp(1.0, 0.86 + 0.2 * rib, fade);
                    if (nearNormalFade > 0.01h)
                        normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_MetalNormalMap, sampler_MetalNormalMap, st / 1.2), nearNormalFade * 0.65h);
                    normalTS.x += (half)(-sin(x * 6.2832) * 0.35 * fade) * nearNormalFade;
                    normalTS = normalize(normalTS);
                    roughness = 0.44h;
                    metallic = 0.48h;
                }
                else if (kind == KIND_PITCHED_ROOF)
                {
                    float y = st.y / 0.33;
                    float fw = fwidth(y);
                    float fade = saturate(1.5 - fw * 2.0);
                    float row = floor(y);
                    float edge = 1.0 - 0.28 * saturate(1.0 - frac(y) / max(fw, 0.12));
                    float tab = frac(sin(dot(float2(floor(st.x / 0.9 + row * 0.5), row), float2(12.9898, 78.233))) * 43758.5453);
                    float detail = edge * (0.93 + 0.14 * tab);
                    albedo = vc * lerp(1.0, detail, fade);
                    if (nearNormalFade > 0.01h)
                        normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_RoofTileNormalMap, sampler_RoofTileNormalMap, st / 1.6), nearNormalFade * 0.9h);
                    roughness = 0.62h;
                }

                half3 tangentWS, bitangentWS;
                VastcoreBuildPlaneTBN(st, i.positionWS, geomNormal, tangentWS, bitangentWS);
                half3 normalWS = normalize(mul(normalTS, half3x3(tangentWS, bitangentWS, geomNormal)));

                half glass = 0;
                float2 winCellUV = 0;
                float2 roomKey = 0;
                if (kind >= KIND_HOUSE_PLASTER && kind <= KIND_BLOCK_LIMESTONE)
                {
                    float frame;
                    glass = Windows(st, len, top, pattern, frame, winCellUV, roomKey);
                    albedo *= 1.0 + 0.25 * frame;
                    roughness = lerp(roughness, 0.48h, saturate((half)frame));
                    if (kind >= KIND_BLOCK_CONCRETE)
                    {
                        float fv = frac(st.y / 3.0);
                        float fw = fwidth(st.y / 3.0);
                        float band = Box(fv - 0.03, 0.03, fw) * saturate(1.5 - fw * 4.0);
                        albedo *= 1.0 - 0.12 * band;
                        surfaceAO *= (half)(1.0 - 0.18 * band);
                    }
                    if (_SkirtHeight > 0.01h)
                    {
                        float skirtNoise = VastcoreNoise2D(float2(st.x * 1.7, i.positionWS.x * 0.3 + i.positionWS.z * 0.3));
                        half skirtMask = (1.0h - (half)smoothstep(0.0, (float)_SkirtHeight, st.y + (skirtNoise - 0.5) * 0.28)) * (1.0h - glass);
                        albedo = lerp(albedo, albedo * half3(0.64h, 0.61h, 0.56h), skirtMask * 0.85h);
                        roughness = lerp(roughness, 0.92h, skirtMask * 0.7h);
                        surfaceAO *= (1.0h - 0.32h * skirtMask);
                    }
                }

                half smoothness = 1.0h - roughness;
                #if defined(_DBUFFER)
                {
                    half3 decalSpec = 0;
                    ApplyDecal(i.positionCS, albedo, decalSpec, normalWS, metallic, surfaceAO, smoothness);
                    roughness = 1.0h - smoothness;
                }
                #endif

                half roofCavity = kind == KIND_FLAT_ROOF ? (half)VastcoreNoise2D(i.positionWS.xz * 0.35) * 0.4h : 0.7h;
                VastcoreApplyPorousWetness(albedo, roughness, normalWS, geomNormal, i.positionWS, roofCavity, 0.0h);
                roughness = VastcoreSpecularAA(normalWS, roughness);

                float3 viewDirWS = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(i.positionWS, geomNormal, 0.0) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * ssao.directAmbientOcclusion * RegionCloudShadow(i.positionWS);
                half direct = sunlit * saturate(dot(normalWS, sun.direction));

                half totalAO = ssao.indirectAmbientOcclusion * surfaceAO;
                half3 sky = RegionIndirectDiffuse(normalWS, sun.direction, sunlit, 1.0h);
                half3 indirectDiffuse = sky * RegionMultiBounceAO(totalAO, albedo);
                half3 diffuseColor = albedo * (1.0h - metallic);
                half3 color = diffuseColor * (sun.color * direct + indirectDiffuse);

                float3 halfDir = SafeNormalize(float3(sun.direction) + viewDirWS);
                float r = max((float)roughness * (float)roughness, 0.0078125);
                float r2 = r * r;
                float nh = saturate(dot((float3)normalWS, halfDir));
                float lh = saturate(dot((float3)sun.direction, halfDir));
                float denom = nh * nh * (r2 - 1.0) + 1.00001;
                float specTerm = r2 / ((denom * denom) * max(0.1, lh * lh) * (r * 4.0 + 2.0));
                half3 f0 = lerp(half3(0.04h, 0.04h, 0.04h), albedo, metallic);
                color += sun.color * direct * f0 * (half)specTerm;

                half specOcc = VastcoreSpecularOcclusion(saturate(dot(normalWS, (half3)viewDirWS)), totalAO, roughness);
                half3 envRefl = max(
                    RegionEvaluateSky(reflect(-(half3)viewDirWS, normalWS), sun.direction, sun.color) * 0.45h * specOcc * (1.0h - roughness * 0.72h),
                    GlossyEnvironmentReflection(reflect(-(half3)viewDirWS, normalWS),
                        i.positionWS, roughness, specOcc, GetNormalizedScreenSpaceUV(i.positionCS)));
                color += envRefl * f0 * 0.65h;

                if (glass > 0.001h)
                {
                    half fresnel = 0.05h + 0.58h * pow(1.0h - saturate(dot((half3)viewDirWS, geomNormal)), 3.5h);
                    half3 reflDir = reflect(-(half3)viewDirWS, geomNormal);
                    half3 reflected = RegionEvaluateSky(reflDir, sun.direction, sun.color) * 0.90h;
                    half sunLum = dot(sun.color, half3(0.2126h, 0.7152h, 0.0722h));
                    float2 buildingSeed = floor(i.positionWS.xz * 0.0833) + roomKey * float2(13.1, 29.7);
                    half3 interior = VastcoreInteriorWindow(
                        clamp(winCellUV, -0.5, 0.5), buildingSeed,
                        viewDirWS, geomNormal, tangentWS, bitangentWS,
                        sky, sunLum);
                    half3 simpleInside = half3(0.045h, 0.052h, 0.062h) * (sky + sun.color * direct * 0.4h);
                    half interiorFade = (half)(1.0 - smoothstep(55.0, 140.0, viewDist)) * _InteriorDepth;
                    half3 roomCol = lerp(simpleInside, interior, interiorFade);
                    color = lerp(color, roomCol * (1.0h - fresnel * 0.45h) + reflected * fresnel, glass);
                }

                return RegionOutput(RegionApplyAir(color, i.positionWS), 1.0h);
            }
            ENDHLSL
        }
        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
