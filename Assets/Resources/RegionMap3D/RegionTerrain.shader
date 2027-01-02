// 地域の 3D 表示（3D 化の試作）用。真上から見た地面の画像を貼り、急な面は岩の色にする。
// 砂岩の台地では RegionSandstone.hlsl が、乾いた陸と転石に地層・岩屑・砂地・地被を描く。
// 頂点カラー: R = 空の開け具合（真上が空なら 1、岩の下・割れ目の中で小さい）。G = 日が当たる度合い（先に計算した影。影の中で 0）。
//             B = 1 から「岩肌の色にする度合い」を引いた値（崖の面と岩は 0）。A = 岩肌の色のむら（1 で元の色、0 で 0.66 倍）。
// 頂点カラーの無いメッシュは全部 1 として描かれる（空は開け、影は無く、岩肌は傾きだけで決まる）。
// 影を落とす・深度を書くパスは URP 標準の Lit のものを借りる。
// 光は線形の値で計算し、空気の霞（RegionAtmosphere.hlsl）を重ねてから sRGB で書く。
Shader "Vastcore/RegionTerrain"
{
    Properties
    {
        _BaseMap ("Ground Map (top-down)", 2D) = "white" {}
        [HideInInspector] _FieldWeights ("Crops and access", 2D) = "black" {}
        [HideInInspector] _FieldWindow ("World metres and samples", Vector) = (0,0,0,0)
        _RockColor ("Rock Color", Color) = (0.59, 0.553, 0.502, 1)
        _RockStart ("Rock Starts (normal Y)", Range(0, 1)) = 0.766
        _RockFull ("Rock Only (normal Y)", Range(0, 1)) = 0.53
        _BandAmount ("Strata Band Amount", Range(0, 0.3)) = 0.1
        [HideInInspector] _LooseRock ("Detached rock", Float) = 0
        [HideInInspector] _SunFromVertex ("Keep the baked sun (overhangs)", Float) = 0
        [HideInInspector] _SurfaceStateExposure ("Use vertex exposure for rock", Float) = 0
        [HideInInspector][NoScaleOffset] _SedimentMap ("Sediment maps (deposit, wash, scree, coarse)", 2D) = "black" {}
        [HideInInspector] _SedimentRect ("Sediment map placement", Vector) = (0, 0, 0, 0)
        [HideInInspector] _GrasslandSurface ("Grassland coordinates", Vector) = (0, 0, 0, 0)
        [HideInInspector] _GroundPhotoPhase ("Turf photo phase at the origin", Vector) = (0, 0, 0, 0)
        [HideInInspector] _SubsoilPhotoPhase ("Soil photo phase at the origin", Vector) = (0, 0, 0, 0)
        [HideInInspector] _GrasslandTrail ("Sample trail anchor", Vector) = (0, 0, 0, 0)
        [HideInInspector][NoScaleOffset] _MeadowFarCanopy ("Meadow far canopy", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _WoodlandTrailRows ("Woodland trail footprint", 2D) = "black" {}
        [HideInInspector] _WoodlandTrail ("Woodland trail coordinates", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RegionBiomeParams ("Biome surface settings", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RegionBiomeTile ("Biome surface scales", Vector) = (0.4, 0.45, 0.36, 0.88)
        [HideInInspector] _RegionBiomeCliffColor ("Biome cliff tint", Vector) = (0, 0, 0, 0)
        [HideInInspector] _RegionBiomeGroundBlend ("Biome ground blend", Vector) = (0, 0, 0, 0)
        [HideInInspector] _CoastalRockDetail ("Coastal exposed rock and wet ground", Float) = 0
        [HideInInspector] _CoastalGroundTone ("Coastal sediment tone", Vector) = (0.43, 0.47, 0.50, 0)
        [HideInInspector] _CoastalShelfDetail ("Coastal flat rock projection", Float) = 0
        [HideInInspector] _DuneSand ("Wind-shaped beach sand", Float) = 0
        [HideInInspector] _DuneWaterline ("Dune tide and wave time", Vector) = (0, -1, 0, 0)
        [HideInInspector][NoScaleOffset] _BiomeGroundMap ("Biome turf", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _BiomeGroundNormal ("Biome turf normals", 2D) = "bump" {}
        [HideInInspector][NoScaleOffset] _BiomeGroundRoughness ("Biome turf roughness", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _BiomeSubsoilMap ("Biome soil", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _BiomeSubsoilNormal ("Biome soil normals", 2D) = "bump" {}
        [HideInInspector][NoScaleOffset] _BiomeSubsoilRoughness ("Biome soil roughness", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _BiomeCliffMap ("Biome cliff", 2D) = "white" {}
        [HideInInspector][NoScaleOffset] _BiomeCliffNormal ("Biome cliff normals", 2D) = "bump" {}
        [HideInInspector][NoScaleOffset] _BiomeCliffRoughness ("Biome cliff roughness", 2D) = "white" {}
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_local_fragment _ REGION_SANDSTONE
            #pragma multi_compile_local_fragment _ REGION_BIOME_SURFACE
            #pragma multi_compile_local_fragment _ REGION_WOODLAND_TRAIL
            // Dug ground (RegionDigSite). shader_feature: builds without a dig material carry no extra variants.
            #pragma shader_feature_local REGION_DIG_SURFACE
            #pragma require integers : REGION_BIOME_SURFACE
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionDuneSwash.hlsl"
            #include "RegionShadows.hlsl"

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);
            TEXTURE2D(_FieldWeights);
            float _FieldReferenceCanopy; // Only set for the isolated smoke comparison.
            float _FieldCoverageStudy;

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                float4 _FieldWindow;
                half4 _RockColor;
                half _RockStart;
                half _RockFull;
                half _BandAmount;
                half _LooseRock;
                half _SunFromVertex;
                half _SurfaceStateExposure;
                float4 _SedimentRect;   // 土砂の地図の置き場所（RegionSedimentLayers）。z が 0 なら地図なし
                float4 _GrasslandSurface;
                float4 _GroundPhotoPhase;
                float4 _SubsoilPhotoPhase;
                float4 _GrasslandTrail;
                float4 _WoodlandTrail;
                float4 _RegionBiomeParams;
                float4 _RegionBiomeTile;
                float4 _RegionBiomeCliffColor;
                float4 _RegionBiomeGroundBlend;
                half _CoastalRockDetail;
                half4 _CoastalGroundTone;
                half _CoastalShelfDetail;
                half _DuneSand;
                float4 _DuneWaterline;
            CBUFFER_END

            #if defined(REGION_SANDSTONE)
            #define REGION_SEDIMENT_MATERIAL
            #include "RegionSandstone.hlsl"
            #endif
            #if defined(REGION_BIOME_SURFACE)
            #include "VastcoreSurfaceTech.hlsl"
            #include "RegionBiomeSurface.hlsl"
            #if defined(REGION_DIG_SURFACE)
            #include "RegionDigSurface.hlsl"
            #endif
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                float4 surface : TEXCOORD1;
                float4 biomeSurface : TEXCOORD2;
                float2 meadowShare : TEXCOORD3;
                #if defined(REGION_DIG_SURFACE)
                float4 groundAndSky : TEXCOORD4; // normal of the undisturbed ground, sky openness of the dug face
                #endif
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 color : COLOR;
                float4 surface : TEXCOORD4;
                float4 biomeSurface : TEXCOORD5;
                half meadowShare : TEXCOORD6;
                #if defined(REGION_DIG_SURFACE)
                half4 groundAndSky : TEXCOORD7;
                #endif
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs position = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = position.positionCS;
                output.positionWS = position.positionWS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = input.uv;
                output.color = input.color;
                output.surface = input.surface;
                output.biomeSurface = input.biomeSurface;
                output.meadowShare = input.meadowShare.x;
                #if defined(REGION_DIG_SURFACE)
                output.groundAndSky = half4(TransformObjectToWorldNormal(input.groundAndSky.xyz), input.groundAndSky.w);
                #endif
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half3 normal = normalize(input.normalWS);
                #if defined(REGION_DIG_SURFACE)
                // 草の側は掘る前の地面の法線で描き、掘った面との切り替えは画素ごとに dug.share で行う。
                // 頂点で切り替えると、升目の三角形の形が縁のとげになって見える
                half3 faceNormal = normal;
                normal = normalize(input.groundAndSky.xyz);
                #endif
                half4 groundMap = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv);
                half3 albedo = groundMap.rgb;

                // 急な面と、頂点が岩と指定した所を、岩の色にする。岩には、高さに沿った地層の縞を薄く入れる
                half slopeRock = saturate((_RockStart - normal.y) / max(0.001, _RockStart - _RockFull));
                half vertexRock = 1.0 - input.color.b;
                half rock = _SurfaceStateExposure > 0.5h ? vertexRock : max(slopeRock, vertexRock);
                // 地層の縞は急な岩の面だけに入れ、高さを横に揺らす（緩い斜面に等間隔の横縞が出て、等高線のように見えていた）
                half bandAmount = _BandAmount * (_SurfaceStateExposure > 0.5h ? vertexRock : slopeRock);
                float strataY = input.positionWS.y + 3.0 * sin(input.positionWS.x * 0.021 + 1.7 * sin(input.positionWS.z * 0.017));
                half band = (1.0 - bandAmount) + bandAmount * sin(strataY * 0.55 + 1.3 * sin(strataY * 0.13));
                band *= 0.66 + 0.34 * input.color.a;
                albedo = RegionToLinear(lerp(albedo, _RockColor.rgb * band, rock));

                // 光を受ける向き。凹凸が無い時は形の法線のまま（影の計算と岩肌の判定は常に形の法線）
                half3 shade = normal;
                half surfaceOcclusion = 1.0;
                half sandFilm = 0.0h;
                half specularWeight = 0.0;
                half roughness = 1.0;
                #if defined(REGION_SANDSTONE)
                float viewDistance = distance(input.positionWS, _WorldSpaceCameraPos);
                float3 positionOS = TransformWorldToObject(input.positionWS);
                float3 normalOS = normalize(TransformWorldToObjectNormal(normal));
                // 砂岩の色はシェーダーに書いた見た目の値なので、色空間によらず線形にする
                SandstoneExtra extra;
                half3 sandstone = RegionDisplayToLinear(SandstoneSurface(positionOS, normalOS, input.surface, input.color.a, _LooseRock, viewDistance, extra));
                half sandstoneWeight = max(input.surface.w, _LooseRock);
                albedo = lerp(albedo, sandstone, sandstoneWeight);
                // 写真素材の法線、地層の起伏と岩肌の細かな凹凸（RegionSurfaceRelief が焼いた傾き）で、光を受ける向きを傾ける
                if (RegionReliefEnabled() || RegionSurfaceEnabled())
                {
                    float3 bumped = TransformObjectToWorldNormal(SandstoneReliefNormal(positionOS, normalOS, extra, _LooseRock, viewDistance));
                    shade = normalize(lerp(normal, bumped, sandstoneWeight));
                }
                surfaceOcclusion = lerp(1.0, extra.occlusion, sandstoneWeight);
                // 写真素材のある所だけ、粗さから弱い鏡面を足す（素材が無い所と遠くは今の描き方のまま）
                specularWeight = extra.specular * sandstoneWeight * _RegionSurfaceParams.y;
                roughness = extra.specular > 0.0 ? extra.roughness / extra.specular : 1.0;
                #endif
                #if defined(REGION_BIOME_SURFACE)
                // 地図のアルファは自然の地面の割合。街の舗装・屋根の所は、草の質感へ置き換えず地図の色を出す
                float biomeWeight = input.biomeSurface.w * smoothstep(0.3, 0.85, groundMap.a);
                #if defined(REGION_SANDSTONE)
                biomeWeight *= (1.0 - sandstoneWeight);
                #endif
                if (biomeWeight > 0.001)
                {
                    float biomeDist = distance(input.positionWS, _WorldSpaceCameraPos);
                    BiomeSurfaceExtra bExtra;
                    half coastalRock = _CoastalRockDetail > 0.5h ? max(rock, input.biomeSurface.x) : rock;
                    half3 biomeAlbedo = EvaluateBiomeSurface(
                        input.positionWS, normal, coastalRock, albedo, input.biomeSurface, input.meadowShare, input.color.a, input.color.r, biomeDist, bExtra);
                    if (_CoastalRockDetail > 0.5h)
                    {
                        half wet = saturate(input.biomeSurface.y);
                        float3 p = input.positionWS;
                        half weathering = BiomeNoise(float2(p.x + 0.39 * p.z, p.y - 0.23 * p.z) * 0.16);
                        half3 rockTone = lerp(half3(0.55h, 0.62h, 0.71h), half3(0.89h, 0.83h, 0.76h), weathering);
                        rockTone *= lerp(1.0h, 0.44h, _CoastalShelfDetail);
                        biomeAlbedo *= lerp(_CoastalGroundTone.rgb, rockTone, coastalRock);
                        biomeAlbedo *= lerp(1.0h, half3(0.46h, 0.53h, 0.61h), wet);
                        half shelfWeight = _CoastalShelfDetail * coastalRock * smoothstep(0.37h, 0.85h, normal.y)
                            * (1.0h - smoothstep(35.0, 92.0, biomeDist));
                        if (shelfWeight > 0.01h)
                        {
                            // Along-bed joints run through the shelf; shorter fractures interrupt neighboring slabs.
                            float2 bed = float2(p.x + 0.47 * p.z + 0.31 * p.y, p.z - 0.35 * p.x);
                            half chip = BiomeNoise(bed * 0.49 + 6.2);
                            float bedJoint = bed.x * 0.35 + 0.75 * weathering + 0.21 * chip;
                            float bedId = floor(bedJoint + 0.5);
                            half offset = BiomeNoise(float2(0.71 * bedId, 7.2));
                            float fracture = bed.y * (0.32 + 0.25 * offset) + 2.8 * offset + 0.66 * chip;
                            float2 seam = abs(frac(float2(bedJoint, fracture)) - 0.5);
                            half jointExposure = smoothstep(0.10h, 0.62h, BiomeNoise(bed * float2(0.43, 0.22)));
                            half longJoint = (1.0h - smoothstep(0.007, 0.039 + 0.027 * chip, seam.x)) * jointExposure;
                            half shortJoint = (1.0h - smoothstep(0.008, 0.051, seam.y)) * smoothstep(0.41h, 0.76h, chip);
                            half joints = max(longJoint, shortJoint);
                            half patina = BiomeNoise(bed * 0.31 + 4.7);
                            half3 slabTone = lerp(half3(0.49h, 0.58h, 0.65h), half3(0.98h, 0.87h, 0.69h), patina);
                            biomeAlbedo *= lerp(1.0h, slabTone * lerp(1.0h, 0.56h, joints), shelfWeight);
                            bExtra.occlusion *= 1.0h - 0.23h * shelfWeight * joints;
                        }
                        bExtra.roughness = lerp(bExtra.roughness, 0.55h, wet);
                        bExtra.specular = lerp(bExtra.specular, 0.22h, wet);
                        sandFilm = biomeWeight * (1.0h - coastalRock) * wet * max(_CoastalShelfDetail, _DuneSand);
                        if (_DuneSand > 0.5h)
                        {
                            float grainWave = (p.z + 0.35 * p.x) * 16.0 + 10.0 * BiomeNoise(p.xz * 0.32);
                            half ripples = cos(grainWave);
                            half dryDetail = (1.0h - wet) * (1.0h - smoothstep(9.0, 42.0, biomeDist));
                            biomeAlbedo *= 1.0h + 0.055h * ripples * dryDetail;
                            bExtra.normalWS = normalize(bExtra.normalWS + dryDetail * ripples * half3(0.023h, 0.0h, 0.043h));
                            bExtra.roughness = lerp(bExtra.roughness, 0.36h, wet * wet);
                        }
                    }
                    albedo = lerp(albedo, biomeAlbedo, biomeWeight);
                    shade = normalize(lerp(shade, bExtra.normalWS, biomeWeight));
                    surfaceOcclusion *= lerp(1.0h, bExtra.occlusion, biomeWeight);
                    specularWeight = lerp(specularWeight, bExtra.specular, biomeWeight);
                    roughness = lerp(roughness, bExtra.roughness, biomeWeight);
                }
                #endif

                if (_FieldWindow.w>1)
                {
                    float2 st=float2(input.uv.x,1-input.uv.y);
                    float2 fieldUV=(st*(_FieldWindow.w-1)+.5)/_FieldWindow.w;
                    float4 f=SAMPLE_TEXTURE2D(_FieldWeights,sampler_BaseMap,fieldUV);
                    float dist=distance(input.positionWS,_WorldSpaceCameraPos);
                    float2 m=_FieldWindow.xy+st*_FieldWindow.z;
                    float fine=1-smoothstep(9,31,dist);
                    float grain=.5+.28*sin(dot(m,float2(2.71,3.09))+sin(m.x*1.7))*sin(m.y*4.17)*fine;
                    float soilPatch=.5+.24*sin(m.x*.42+sin(m.y*.29))*cos(m.y*.65);
                    #if defined(REGION_BIOME_SURFACE)
                    soilPatch=BiomeNoise(m*.255);
                    grain+=fine*.53*(BiomeNoise(m*6.3)-.5);
                    #endif
                    float wear=.68*soilPatch+.32*grain;
                    float cultivated=saturate(f.r+f.g+f.b);
                    // A thin mineral and litter layer on exposed meadow slopes.
                    float rise=length(normal.xz)/max(.1,normal.y);
                    float exposure=smoothstep(.34,.49,rise+.13*(wear-.5))*(1-smoothstep(.57,.78,rise));
                    float scatter=exposure*smoothstep(.3,.9,groundMap.a)*(1-smoothstep(14,42,dist));
                    albedo=lerp(albedo,float3(.152,.118,.067)*(.43+1.12*wear),.68*scatter);
                    float3 soil=lerp(float3(.094,.047,.021),float3(.215,.127,.059),wear);
                    // The ground starts to carry the heads before the stems thin out.
                    float fill=lerp(smoothstep(8,29,dist),smoothstep(6,32,dist),_FieldReferenceCanopy);
                    float3 wheat=lerp(soil,lerp(float3(.57,.357,.095),float3(.53,.324,.082),_FieldReferenceCanopy),fill);
                    float3 tint=albedo*(1-cultivated)+f.r*wheat+
                        f.g*float3(.145,.186,.042)+f.b*soil;
                    tint*=lerp(1,.83+.34*wear,cultivated);
                    // Two worn wheel lines follow the actual access mask. Vary the
                    // shoulder and centre strip without moving the parcel boundary.
                    float track=f.a+(wear-.5)*.32;
                    float road=smoothstep(.055,.61,track);
                    float rut=1-smoothstep(.045,.25+fwidth(track),abs(track-.64));
                    float bank=4*cultivated*(1-cultivated)*(1-road);
                    float3 verge=lerp(float3(.105,.095,.029),float3(.19,.22,.053),soilPatch);
                    tint=lerp(tint,verge,bank*(.19+.42*wear));
                    float3 dirt=float3(.29,.185,.09)*(.5+.79*wear)*(1-.37*rut);
                    dirt=lerp(dirt,verge,smoothstep(.78,1,track)*(.18+.52*soilPatch));
                    tint=lerp(tint,dirt,road);
                    roughness=lerp(roughness,.89-.23*rut,road);
                    surfaceOcclusion*=1-.16*road*rut;
                    albedo=lerp(tint,albedo,smoothstep(345,505,dist));
                    if(_FieldCoverageStudy>.5 && f.r>.5 && f.a<.28 && dist<42)
                        albedo=float3(0,0,1);
                }
                half open = 0.35 + 0.65 * input.color.r;
                float3 sunFrom = input.positionWS;
                #if defined(REGION_DIG_SURFACE) && defined(REGION_BIOME_SURFACE)
                half digSky = input.color.r * saturate(input.groundAndSky.w);
                DigSurface dug = EvaluateDigSurface(TransformWorldToObject(input.positionWS), faceNormal, input.surface,
                    digSky, distance(input.positionWS, _WorldSpaceCameraPos));
                albedo = lerp(albedo, dug.albedo, dug.share);
                shade = normalize(lerp(shade, dug.normalWS, dug.share));
                surfaceOcclusion = lerp(surfaceOcclusion, dug.occlusion, dug.share);
                specularWeight = lerp(specularWeight, dug.specular, dug.share);
                roughness = lerp(roughness, dug.roughness, dug.share);
                normal = normalize(lerp(normal, faceNormal, dug.share));
                // 遠くの山の影は、真上の元の地面で調べる（格子は掘る前の高さを持つ）
                sunFrom.y += max(0.0, input.surface.y);
                #endif
                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light light = GetMainLight(shadowCoord);
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(input.positionCS));
                // 影は、Unity の影（近くだけ届く）と、遠くまで届く地形の影の、暗い方。
                // 地形の影は GPU が高さの格子をたどって出す。格子が無い時と、張り出しのある所（_SunFromVertex）は頂点に持たせた値
                half terrainSun = input.color.g;
                if (RegionShadowsEnabled() && _SunFromVertex < 0.5)
                    terrainSun = RegionSunVisibility(sunFrom, normal, _LooseRock > 0.5 ? 4.0 : 0.0);
                half sunlit = min(light.shadowAttenuation, terrainSun) * RegionCloudShadow(input.positionWS);
                half direct = saturate(dot(shade, light.direction)) * sunlit * occlusion.directAmbientOcclusion;
                // 岩の下では、空からの光も減らす。影の中の空の光は、空の青を強めに受け、方向別バウンスと色付きAOを加える
                half indirectAO = occlusion.indirectAmbientOcclusion * surfaceOcclusion;
                half3 indirectDiffuse = RegionIndirectDiffuse(shade, light.direction, sunlit, open)
                    * RegionMultiBounceAO(indirectAO, albedo);
                #if defined(REGION_DIG_SURFACE) && defined(REGION_BIOME_SURFACE)
                indirectDiffuse = lerp(indirectDiffuse, DigIndirect(shade, digSky, SafeNormalize(_WorldSpaceCameraPos - input.positionWS)) * RegionMultiBounceAO(indirectAO, albedo), dug.share);
                #endif
                half3 color = albedo * (light.color * direct + indirectDiffuse);

                float3 viewDirection = SafeNormalize(_WorldSpaceCameraPos - input.positionWS);
                float2 screenUV = GetNormalizedScreenSpaceUV(input.positionCS);
                #if defined(REGION_SANDSTONE) || defined(REGION_BIOME_SURFACE)
                [branch]
                if (specularWeight > 0.001)
                {
                    half3 f0 = half3(0.04h, 0.04h, 0.04h) * specularWeight;
                    color += RegionDirectSpecular(shade, viewDirection, light.direction, light.color, direct, roughness, f0);
                    color += RegionIndirectSpecular(shade, viewDirection, light.direction, light.color,
                        roughness, f0, indirectAO, input.positionWS, screenUV, false);
                }
                else
                {
                    color += RegionIndirectSpecular(shade, viewDirection, light.direction, light.color,
                        0.90h, half3(0.015h, 0.015h, 0.015h), indirectAO, input.positionWS, screenUV, false);
                }
                #else
                color += RegionIndirectSpecular(shade, viewDirection, light.direction, light.color,
                    0.90h, half3(0.015h, 0.015h, 0.015h), indirectAO, input.positionWS, screenUV, false);
                #endif
                if (sandFilm > 0.001h)
                {
                    float fresnel = pow(1.0 - saturate(dot(viewDirection, shade)), 3.5);
                    half3 reflectedSky = RegionEvaluateSky(reflect(-viewDirection, shade), light.direction, light.color);
                    color = lerp(color, reflectedSky * 0.85h, 0.51h * sandFilm * fresnel);
                }
                if (_DuneSand > 0.5h && _DuneWaterline.z > 0.5)
                {
                    float relativeHeight = input.positionWS.y - _DuneWaterline.x;
                    if (relativeHeight >= -0.045 && relativeHeight <= 0.66)
                    {
                        float time = _DuneWaterline.y >= 0.0 ? _DuneWaterline.y : _Time.y;
                        half2 swash = DuneSwash(input.positionWS.xz, relativeHeight, time);
                        half angle = 1.0h - saturate(dot(viewDirection, shade));
                        half3 sky = RegionEvaluateSky(reflect(-viewDirection, shade), light.direction, light.color);
                        half3 film = color * 0.56h + sky * (0.20h + angle * 0.30h);
                        color = lerp(color, film, swash.x * 0.56h);
                        color = lerp(color, half3(0.62h, 0.69h, 0.72h), swash.y * 0.78h);
                    }
                }
                color = RegionApplyAir(color, input.positionWS);
                return RegionOutput(color, 1);
            }
            ENDHLSL
        }

        UsePass "Universal Render Pipeline/Lit/ShadowCaster"
        UsePass "Universal Render Pipeline/Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Lit/DepthNormals"
    }
}
