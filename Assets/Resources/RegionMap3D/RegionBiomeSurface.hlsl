// バイオーム別 3D 地表・法線・粗さ・崖色の共通評価（RegionSurfaceMaterials.BindBiomeSurfaces がバインドする）。
// 砂岩（RegionSandstone.hlsl）以外のバイオーム（Grassland / Forest / Savanna / Taiga / Tundra / Coast 等）および
// Mesa=0 の地形に対して、遠景 _BaseMap の気候色調を保ちつつ近〜中景の PBR 細部・法線・粗さ・崖材質を適用する。
#ifndef REGION_BIOME_SURFACE_INCLUDED
#define REGION_BIOME_SURFACE_INCLUDED

TEXTURE2D(_BiomeGroundMap);
TEXTURE2D(_BiomeGroundNormal);
TEXTURE2D(_BiomeGroundRoughness);
TEXTURE2D(_BiomeSubsoilMap);
TEXTURE2D(_BiomeSubsoilNormal);
TEXTURE2D(_BiomeSubsoilRoughness);
TEXTURE2D(_BiomeCliffMap);
TEXTURE2D(_BiomeCliffNormal);
TEXTURE2D(_BiomeCliffRoughness);
SAMPLER(sampler_BiomeGroundMap);
#include "RegionGrasslandHabitat.hlsl"


struct BiomeSurfaceExtra
{
    half3 normalWS;
    half roughness;
    half specular;
    half occlusion;
};

float BiomeHash21(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float BiomeNoise(float2 uv)
{
    float2 i = floor(uv);
    float2 f = frac(uv);
    f = f * f * (3.0 - 2.0 * f);
    return lerp(
        lerp(BiomeHash21(i), BiomeHash21(i + float2(1, 0)), f.x),
        lerp(BiomeHash21(i + float2(0, 1)), BiomeHash21(i + 1.0), f.x),
        f.y);
}

// 写真の明るさから、その層の粒の高さ（0..1）を推す。明るい粒ほど上に出ている、という近似（EnvironmentPackageGround と同じ考え方）
half BiomeLayerRelief(half3 linearColor)
{
    return saturate(sqrt(dot(linearColor, half3(0.2126h, 0.7152h, 0.0722h))) * 1.25h - 0.10h);
}

// 遷移帯（0 と 1 の間）だけで割合を揺らし、メッシュの格子に沿った直線の境を崩す。0 と 1 の所は変えない
half BiomeWarpShare(half share, half warp, half amount)
{
    return saturate(share + warp * amount * 4.0h * share * (1.0h - share));
}

half3 BiomeBlendWorldNormal(half3 geomNormal, half3 tangentNormal, half strength)
{
    half3 up = abs(geomNormal.y) < 0.99h ? half3(0, 1, 0) : half3(1, 0, 0);
    half3 tangent = normalize(cross(up, geomNormal));
    half3 bitangent = cross(geomNormal, tangent);
    half3 t = half3(tangentNormal.xy * strength, tangentNormal.z);
    return normalize(tangent * t.x + bitangent * t.y + geomNormal * t.z);
}

#if defined(REGION_WOODLAND_TRAIL)
TEXTURE2D(_WoodlandTrailRows);
SAMPLER(sampler_WoodlandTrailRows);

half WoodlandTrailWear(float3 positionWS)
{
    float2 p = TransformWorldToObject(positionWS).xz - _WoodlandTrail.xy;
    float along = 0.5 - p.y * _WoodlandTrail.z;
    [branch]
    if (_WoodlandTrail.w < 2.0 || along < 0.0 || along > 1.0 || abs(p.x) > 16.0) return 0.0h;
    float u = (0.5 + along * (_WoodlandTrail.w - 1.0)) / _WoodlandTrail.w;
    // Rows carry the centre and width, plus independent support for the tread and its shoulder.
    float4 section = SAMPLE_TEXTURE2D_LOD(_WoodlandTrailRows, sampler_WoodlandTrailRows, float2(u, 0.5), 0);
    float distance = abs(p.x - section.x);
    float noise = (BiomeNoise(p * 2.8) - 0.5) * 0.27 + (BiomeNoise(p * 0.91 + 2.9) - 0.5) * 0.22;
    distance += noise * lerp(0.45, 1.0, section.w);
    float edge = section.y + lerp(section.y * 0.11, 0.43, section.w);
    return section.z * (1.0h - smoothstep(section.y * 0.43, edge, distance));
}
#endif

half3 EvaluateBiomeSurface(
    float3 positionWS,
    half3 normalWS,
    half rockMask,
    half3 baseAlbedoLinear,
    float4 biomeChannels,
    half meadowShare,
    half tintAlpha,
    half openness,
    float viewDistance,
    out BiomeSurfaceExtra extra)
{
    extra.normalWS = normalWS;
    extra.roughness = _RegionBiomeTile.w > 0.05 ? _RegionBiomeTile.w : 0.88h;
    extra.specular = 0.0h;
    extra.occlusion = 1.0h;

    half detailFade = saturate(1.0h - (viewDistance - 45.0) / 235.0);
    half nearFade = saturate(1.0h - (viewDistance - 25.0) / 95.0);

    bool meadow = _GrasslandSurface.z > 0.5;
    bool continuous = meadow && _GrasslandSurface.w > 0.5;
    bool tussocks = meadow && _GrasslandSurface.w > 1.5;
    float2 geographic = positionWS.xz;
    float2 photo = positionWS.xz;
    if (meadow)
    {
        // World metres reach 200 km, where a float only resolves 1.6 cm. That is enough for the grass fields, but not
        // for photos: they keep the small local metres and add the phase of the origin (RegionBiomeSurface.PhotoPhase).
        photo = TransformWorldToObject(positionWS).xz * float2(1.0, -1.0);
        geographic = photo + _GrasslandSurface.xy;
    }
    float macro = BiomeNoise(geographic * 0.045);
    float mid = BiomeNoise(geographic * 0.19 + float2(5.2, 1.7));
    float micro = BiomeNoise(geographic * 1.45 - float2(2.3, 8.1));

    // x: 草地度合い, y: 湿り気, z: ローム/土露出, w: 重み
    half grassBias = saturate(biomeChannels.x * (0.75h + 0.35h * macro) * (1.0h - 0.65h * rockMask));
    half subsoilShare = saturate(biomeChannels.z * 0.65h + (1.0h - grassBias) * 0.45h + (1.0h - normalWS.y) * 0.55h);
    // 草原の地面は湿り気と広さの違う分布から、草のまとまりと土の露出を作る。
    // 草のまとまりは地形に従う：緩い所に草、急な所は土が出る。ノイズは境を崩すだけにする
    // （ノイズだけで決めると、斜面と関係ない緑の斑点が山肌一面に散っていた。2026-12-20 本人の所見「山岳地帯の風景がしょぼい」）
    half flatness = (half)(normalWS.y - 0.88) * 2.4h;
    half patch = smoothstep(0.30h, 0.72h, 0.5h + flatness + (macro - 0.5h) * 0.30h + (mid - 0.5h) * 0.22h + (biomeChannels.y - 0.5h) * 0.24h);
    subsoilShare = max(subsoilShare, (1.0h - patch) * _RegionBiomeGroundBlend.y);
    half turfShare = 1.0h - subsoilShare;
    #if defined(REGION_WOODLAND_TRAIL)
    half woodlandWear = WoodlandTrailWear(positionWS) * (1.0h - rockMask);
    turfShare *= 1.0h - 0.91h * woodlandWear;
    baseAlbedoLinear *= 1.0h + 0.14h * woodlandWear;
    nearFade *= 1.0h - 0.54h * woodlandWear;
    #endif
    half3 canopy = baseAlbedoLinear;
    half trailWear = 0.0h;
    half growth = 0.0h;
    half colonyWeight = 0.0h;
    half3 groundNormal = normalWS;
    // The meadow follows the share of grassland at each vertex (RegionBiomeSurface.BlendedSurface). Every chunk
    // binds it the same way, so chunk edges do not show, and forest, taiga and savanna keep their own ground.
    half meadowMask = meadow ? saturate(meadowShare) : 0.0h;
    if (meadow)
    {
        float3 field = tussocks ? GrasslandTussockCanopy(geographic, biomeChannels.y)
            : continuous ? GrasslandCanopy(geographic, biomeChannels.y)
            : float3(GrasslandGrowth(geographic, biomeChannels.y), 0.0, 0.0);
        growth = field.x;
        trailWear = _GrasslandTrail.z > 0.5 ? GrasslandTrailWear(geographic - _GrasslandTrail.xy) : 0.0h;
        turfShare = lerp(turfShare, lerp(0.49h, 0.96h, growth) * (1.0h - trailWear) * (1.0h - rockMask), meadowMask);
        half coverage = (1.0h - rockMask) * (1.0h - trailWear) * meadowMask;
        if (continuous)
        {
            // Keep the relief of grass clumps where the blades become too small to read.
            float2 tuftEast = float2(0.44, 0.33);
            float2 tuftSouth = float2(-0.48, 0.64);
            float2 tuftUv = float2(dot(geographic, tuftEast), dot(geographic, tuftSouth)) + float2(16.7, 5.3);
            if (tussocks)
            {
                tuftEast = float2(1.0 / 2.65, 0.0);
                tuftSouth = float2(0.0, 1.0 / 2.10);
                tuftUv = geographic * float2(tuftEast.x, tuftSouth.y) + float2(31.0, -16.0);
            }
            float footprint = max(length(ddx(tuftUv)), length(ddy(tuftUv)));
            float tuftWeight = smoothstep(28.0, 74.0, viewDistance) * (1.0 - smoothstep(0.24, 0.82, footprint));
            float2 canopySlope = field.yz * (tussocks ? 4.20 : 1.65) * smoothstep(18.0, 120.0, viewDistance);
            half tuftShade = 0.0h;
            [branch]
            if (tuftWeight > 0.001)
            {
                float3 tuft = GrasslandNoiseAndSlope(tuftUv);
                float lift = tussocks ? lerp(0.20, 0.59, growth) : lerp(0.11, 0.37, growth);
                canopySlope += (tuft.y * tuftEast + tuft.z * tuftSouth) * tuftWeight * lift;
                tuftShade = tuftWeight * (1.0 - tuft.x) * (1.0 - tuft.x) * (tussocks ? 0.50h : 0.44h);
            }
            groundNormal = normalize(normalWS + coverage * half3(-canopySlope.x, 0.0h, canopySlope.y));
            half3 displayCanopy = tussocks
                ? lerp(half3(0.46h, 0.43h, 0.30h), half3(0.30h, 0.37h, 0.22h), growth)
                : GrasslandCrownColor(growth);
            canopy = RegionDisplayToLinear(displayCanopy) * (0.81h + 0.29h * mid);
            half canopyFade = lerp(0.70h, 0.98h, smoothstep(22.0, 135.0, viewDistance));
            baseAlbedoLinear = lerp(baseAlbedoLinear, canopy, coverage * canopyFade);
            extra.normalWS = groundNormal;
            extra.occlusion = 1.0h - coverage * (lerp(0.09h, 0.36h, growth) + tuftShade);
        }
        else
        {
            canopy = RegionDisplayToLinear(lerp(half3(0.43h, 0.43h, 0.32h), half3(0.32h, 0.39h, 0.25h), growth));
            canopy *= 0.89h + 0.23h * mid;
            baseAlbedoLinear = lerp(baseAlbedoLinear, canopy, coverage * lerp(0.61h, 0.95h, smoothstep(38.0, 185.0, viewDistance)));
        }
        colonyWeight = _GrasslandSurface.w > 2.5
            ? GrasslandColonyAmount(viewDistance) * coverage * smoothstep(0.78h, 0.97h, normalWS.y) : 0.0h;
        [branch]
        if (colonyWeight > 0.001h)
        {
            // Continue the same wind-swept meadow canopy across the mid and far hillsides.
            float3 stand = GrasslandColony(geographic, positionWS.y, GrasslandTerrainSlope(normalWS), biomeChannels.y);
            half transmission = GrasslandColonyTransmission(stand.x, GetMainLight().direction.y);
            half3 farCanopy = SampleMeadowFarCanopy(geographic, stand.x);
            half3 macroWave = CalibrateMeadowOlive(RegionDisplayToLinear(GrasslandColonyColor(stand.x)), 0.45h) * 0.72h * GrasslandColonyGrain(geographic, stand.x);
            half3 colonyColor = lerp(farCanopy, macroWave, 0.26h) * lerp(1.0h, transmission, 0.14h);
            canopy = lerp(canopy, colonyColor, colonyWeight);
            baseAlbedoLinear = lerp(baseAlbedoLinear, colonyColor, colonyWeight);
            groundNormal = normalize(lerp(groundNormal, GrasslandColonyNormal(normalWS, stand, 0.85), colonyWeight));
            extra.normalWS = groundNormal;
            extra.occlusion = lerp(extra.occlusion, GrasslandColonyOcclusion(stand.x), colonyWeight);
            growth = lerp(growth, stand.x, colonyWeight);
        }
    }

    half3 resultAlbedo = baseAlbedoLinear;
    half3 cliffTint = _RegionBiomeCliffColor.a > 0.01h
        ? _RegionBiomeCliffColor.rgb * (0.76h + 0.32h * tintAlpha) * (0.88h + 0.24h * mid)
        : baseAlbedoLinear;

    // 微分を分岐の外で計算
    float groundScale = _RegionBiomeTile.x > 0.001 ? _RegionBiomeTile.x : 0.40;
    float subsoilScale = _RegionBiomeTile.y > 0.001 ? _RegionBiomeTile.y : 0.45;
    float cliffScale = _RegionBiomeTile.z > 0.001 ? _RegionBiomeTile.z : 0.36;

    float2 gUv0 = photo * groundScale + _GroundPhotoPhase.xy;
    float2 gUv1 = photo * (groundScale * 0.29) + _GroundPhotoPhase.zw + float2(3.7, 1.9);
    float2 sUv0 = photo * subsoilScale + _SubsoilPhotoPhase.xy;
    float2 sUv1 = photo * (subsoilScale * 0.31) + _SubsoilPhotoPhase.zw + float2(6.1, 4.3);

    // 崖面用の簡易 biplanar UV（横軸 + 高さ）
    half3 absN = abs(normalWS);
    float2 cUvX = positionWS.zy * cliffScale;
    float2 cUvZ = positionWS.xy * cliffScale;
    float2 cUvY = positionWS.xz * cliffScale;
    half cliffProjWeight = absN.x / max(absN.x + absN.z, 0.001h);
    half shelfProjection = _CoastalShelfDetail * smoothstep(0.36h, 0.91h, absN.y);

    float2 gDx = ddx(gUv0), gDy = ddy(gUv0);
    float2 sDx = ddx(sUv0), sDy = ddy(sUv0);
    float2 cXDx = ddx(cUvX), cXDy = ddy(cUvX);
    float2 cZDx = ddx(cUvZ), cZDy = ddy(cUvZ);
    float2 cYDx = ddx(cUvY), cYDy = ddy(cUvY);

    [branch]
    if (_RegionBiomeParams.x > 0.5 && detailFade > 0.001h)
    {
        half3 turf0 = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeGroundMap, sampler_BiomeGroundMap, gUv0, gDx, gDy).rgb);
        half3 turf1 = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeGroundMap, sampler_BiomeGroundMap, gUv1, gDx * 0.29, gDy * 0.29).rgb);
        half3 turfTex = lerp(turf0, turf1, 0.36h);

        half3 loam0 = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeSubsoilMap, sampler_BiomeGroundMap, sUv0, sDx, sDy).rgb);
        half3 loam1 = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeSubsoilMap, sampler_BiomeGroundMap, sUv1, sDx * 0.31, sDy * 0.31).rgb);
        half3 loamTex = lerp(loam0, loam1, 0.34h);

        // 岩肌の写真（横の2面と、平らな岩棚は真上）。岩の粒の高さにも使うので先に読む
        half3 cliffX = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffMap, sampler_BiomeGroundMap, cUvX, cXDx, cXDy).rgb);
        half3 cliffZ = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffMap, sampler_BiomeGroundMap, cUvZ, cZDx, cZDy).rgb);
        half3 cliffTex = lerp(cliffZ, cliffX, cliffProjWeight);
        if (shelfProjection * rockMask > 0.04h)
            cliffTex = lerp(cliffTex, RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffMap, sampler_BiomeGroundMap, cUvY, cYDx, cYDy).rgb), shelfProjection);
        half cliffLuma = max(dot(cliffTex, half3(0.2126h, 0.7152h, 0.0722h)), 0.05h);
        half3 rockSurface = lerp(cliffTint * (cliffTex / cliffLuma), cliffTex * (0.78h + 0.22h * tintAlpha), 0.45h);

        // 崖錐：岩と地面の遷移帯（崖の根元・岩場の縁）に、上から見た岩の写真を細かく敷いて岩屑にし、土の層に混ぜる。
        // 空の開けが小さい所（崖下・凹み）ほど多く溜まる
        half footZone = smoothstep(0.05h, 0.30h, rockMask) * (1.0h - smoothstep(0.62h, 0.94h, rockMask));
        footZone = saturate(footZone * lerp(0.85h, 1.45h, 1.0h - openness) + (1.0h - normalWS.y) * 0.25h * step(0.04h, rockMask));
        half rubbleShare = footZone * (0.55h + 0.45h * mid);
        half3 rubbleTex = loamTex;
        half3 rubbleN = half3(0.0h, 0.0h, 1.0h);
        float2 rUv = positionWS.xz * (cliffScale * 2.7) + float2(1.3, 7.9);
        [branch]
        if (rubbleShare > 0.01h)
        {
            half3 rubbleRaw = RegionToLinear(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffMap, sampler_BiomeGroundMap, rUv, cYDx * 2.7, cYDy * 2.7).rgb);
            half rubbleLuma = max(dot(rubbleRaw, half3(0.2126h, 0.7152h, 0.0722h)), 0.05h);
            rubbleTex = lerp(cliffTint * (rubbleRaw / rubbleLuma), rubbleRaw, 0.45h) * 0.84h;
            rubbleN = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffNormal, sampler_BiomeGroundMap, rUv, cYDx * 2.7, cYDy * 2.7), _RegionBiomeParams.z * 1.3);
        }
        half3 soilTex = lerp(loamTex, rubbleTex, rubbleShare);

        // 境界の揺らぎ：幅 1〜5 m の模様で遷移帯の割合をずらす（草と土、地面と岩で模様を変える）
        half turfWarp = BiomeNoise(geographic * 0.83 + float2(9.1, 2.6)) * 0.62h + micro * 0.38h - 0.5h;
        half rockWarp = mid * 0.55h + BiomeNoise(positionWS.xz * 0.61 + positionWS.y * 0.37 + float2(3.3, 0.7)) * 0.45h - 0.5h;
        half turfW = BiomeWarpShare(turfShare, turfWarp, 0.42h);
        half rockW = BiomeWarpShare(rockMask, rockWarp, 0.36h);

        // 高さによる混合：遷移帯の中では、粒の高い層が先に表へ出る（_RegionBiomeGroundBlend.z が深さ。0 で既定、負で従来の線形）
        half hSoil = lerp(0.35h + 0.25h * BiomeLayerRelief(loamTex), 0.45h + 0.50h * BiomeLayerRelief(rubbleTex), rubbleShare);
        half hTurf = 0.42h + 0.38h * BiomeLayerRelief(turfTex);
        half hRock = 0.45h + 0.50h * BiomeLayerRelief(cliffTex);
        half3 weights;
        if (_RegionBiomeGroundBlend.z < -0.5)
        {
            weights = half3((1.0h - turfShare) * (1.0h - rockMask), turfShare * (1.0h - rockMask), rockMask);
            soilTex = loamTex;
            rubbleShare = 0.0h;
        }
        else
        {
            half blendDepth = _RegionBiomeGroundBlend.z > 0.001 ? (half)_RegionBiomeGroundBlend.z : 0.12h;
            half3 linearWeights = half3((1.0h - turfW) * (1.0h - rockW), turfW * (1.0h - rockW), rockW);
            weights = VastcoreHeightBlend3(linearWeights, half3(hSoil, hTurf, hRock), blendDepth);
        }
        half groundShare = max(weights.x + weights.y, 1e-3h);
        half turfBlend = weights.y / groundShare;

        half3 groundTex = lerp(soilTex, turfTex, turfBlend);
        // 広域マップ（_BaseMap）の気候色調を保ちながら、近景のテクスチャ細部を乗せる
        half texLuma = max(dot(groundTex, half3(0.2126h, 0.7152h, 0.0722h)), 0.04h);
        half3 tintedGround = lerp(baseAlbedoLinear * (groundTex / texLuma) * 0.86h, groundTex * 0.92h, _RegionBiomeGroundBlend.x);
        tintedGround *= 0.90h + 0.18h * macro;
        // 凹地の湿り：空の開けが小さく湿り気のある所の土は暗く、少し滑らかになる（草と岩屑は変えない）
        half damp = saturate((1.0h - openness) * 1.6h - 0.15h) * (0.35h + 0.65h * (half)biomeChannels.y) * (1.0h - turfBlend) * (1.0h - rubbleShare);
        tintedGround *= 1.0h - 0.26h * damp;
        if (meadow)
        {
            // Cooler, darker litter under the leaves. Worn soil catches light through the open tread.
            tintedGround *= lerp(1.0h, lerp(half3(0.65h, 0.60h, 0.72h), 0.89h, trailWear), meadowMask);
            tintedGround = lerp(tintedGround, canopy, 0.39h * turfBlend * meadowMask);
            if (continuous)
            {
                half understory = lerp(0.56h, 0.38h, growth);
                half3 meadowGround = lerp(tintedGround * lerp(1.0h, understory, 1.0h - trailWear), canopy,
                    (1.0h - trailWear) * smoothstep(24.0, 145.0, viewDistance));
                tintedGround = lerp(tintedGround, meadowGround, meadowMask);
                tintedGround = lerp(tintedGround, canopy, 0.65h * colonyWeight);
            }
        }

        half3 detailed = lerp(tintedGround, rockSurface, weights.z);
        resultAlbedo = lerp(baseAlbedoLinear, detailed, detailFade * saturate(_RegionBiomeParams.y));

        half3 turfN = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeGroundNormal, sampler_BiomeGroundMap, gUv0, gDx, gDy), _RegionBiomeParams.z);
        half3 loamN = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeSubsoilNormal, sampler_BiomeGroundMap, sUv0, sDx, sDy), _RegionBiomeParams.z);
        half3 cliffNX = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffNormal, sampler_BiomeGroundMap, cUvX, cXDx, cXDy), _RegionBiomeParams.z);
        half3 cliffNZ = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffNormal, sampler_BiomeGroundMap, cUvZ, cZDx, cZDy), _RegionBiomeParams.z);
        half3 soilN = normalize(lerp(loamN, rubbleN, rubbleShare));
        half3 groundN = normalize(lerp(soilN, turfN, turfBlend));
        half3 cliffN = normalize(lerp(cliffNZ, cliffNX, cliffProjWeight));
        if (shelfProjection * rockMask > 0.04h)
            cliffN = normalize(lerp(cliffN, UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(_BiomeCliffNormal, sampler_BiomeGroundMap, cUvY, cYDx, cYDy), _RegionBiomeParams.z), shelfProjection));
        half3 combinedN = normalize(lerp(groundN, cliffN, weights.z));

        extra.normalWS = normalize(lerp(groundNormal, BiomeBlendWorldNormal(groundNormal, combinedN, nearFade), detailFade));

        half turfR = SAMPLE_TEXTURE2D_GRAD(_BiomeGroundRoughness, sampler_BiomeGroundMap, gUv0, gDx, gDy).r;
        half loamR = SAMPLE_TEXTURE2D_GRAD(_BiomeSubsoilRoughness, sampler_BiomeGroundMap, sUv0, sDx, sDy).r;
        half cliffRX = SAMPLE_TEXTURE2D_GRAD(_BiomeCliffRoughness, sampler_BiomeGroundMap, cUvX, cXDx, cXDy).r;
        half cliffRZ = SAMPLE_TEXTURE2D_GRAD(_BiomeCliffRoughness, sampler_BiomeGroundMap, cUvZ, cZDx, cZDy).r;
        half soilR = lerp(lerp(loamR, 0.92h, rubbleShare), 0.62h, damp * 0.5h);
        half rSample = lerp(lerp(soilR, turfR, turfBlend), lerp(cliffRZ, cliffRX, cliffProjWeight), weights.z);
        extra.roughness = lerp(extra.roughness, clamp(rSample, 0.35h, 1.0h), nearFade);
        extra.specular = detailFade * _RegionBiomeParams.w;
        // 層の継ぎ目の陰：草の縁が土へ、岩の縁が地面へ落とす細い陰と、岩屑の隙間の暗さ
        half seam = saturate(4.0h * weights.y * weights.x) * 0.16h + saturate(4.0h * weights.z * groundShare) * 0.20h;
        extra.occlusion *= 1.0h - nearFade * (seam + rubbleShare * (1.0h - BiomeLayerRelief(rubbleTex)) * 0.22h);
    }
    else
    {
        half3 procGround = baseAlbedoLinear * (0.88h + 0.14h * macro + 0.10h * micro);
        resultAlbedo = lerp(procGround, cliffTint, rockMask);
    }

    if (_GrasslandSurface.w > 2.5)
    {
        half meadowGroundWeight = meadowMask * (1.0h - trailWear) * (1.0h - rockMask) * smoothstep(14.0, 58.0, viewDistance);
        half3 farTex = SampleMeadowFarCanopy(geographic, growth);
        resultAlbedo = lerp(resultAlbedo, farTex, 0.72h * meadowGroundWeight);
    }
    return resultAlbedo;
}

#endif
