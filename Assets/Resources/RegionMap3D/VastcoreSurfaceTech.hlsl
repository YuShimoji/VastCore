// DS-016 共通 3D 空間表現シェーダー基盤（PBR 補助・Specular AA・Specular Occlusion・Height Blend・
// 適応型 POM・多孔質濡れ＆雨天水膜・窓 Interior Mapping）。SRP Batcher を壊さないよう CBUFFER は持たず、
// 全環境横断の天候濡れ状態のみグローバルベクトル _VastcoreWeatherWetness / _VastcoreWeatherParams から読む。
#ifndef VASTCORE_SURFACE_TECH_INCLUDED
#define VASTCORE_SURFACE_TECH_INCLUDED

// x: 全般濡れ度 (0..1), y: 水たまり量 (0..1), z: 壁面の雨垂れ強度 (0..1), w: 天候時刻 (秒)
float4 _VastcoreWeatherWetness;
// x: 降雨強度 (0..1, 波紋用), yzw: 予約
float4 _VastcoreWeatherParams;

float VastcoreHash21(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float VastcoreNoise2D(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = VastcoreHash21(i);
    float b = VastcoreHash21(i + float2(1.0, 0.0));
    float c = VastcoreHash21(i + float2(0.0, 1.0));
    float d = VastcoreHash21(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// T3-SPECAA: 法線の画面微分分散から Roughness を引き上げ、濡れ面・舗装・瓦の中遠景ギラつきを抑える
half VastcoreSpecularAA(float3 normalWS, half roughness)
{
    float3 dndx = ddx(normalWS);
    float3 dndy = ddy(normalWS);
    float variance = dot(dndx, dndx) + dot(dndy, dndy);
    float kernelRoughness2 = min(2.0 * variance * 0.25, 0.18);
    float r = max((float)roughness, 0.045);
    return (half)sqrt(saturate(r * r + kernelRoughness2));
}

// T11-BOUNCE: 閉空間・凹部・足元で環境反射（空キューブマップ/SH）が不自然に光る現象を抑える
half VastcoreSpecularOcclusion(half ndotv, half ao, half roughness)
{
    half exponent = exp2(-16.0h * roughness - 1.0h);
    return saturate(pow(max(ndotv + ao, 1e-4h), exponent) - 1.0h + ao);
}

// 頂点 TANGENT を持たない面（都市建物・手続き地面）で UV 勾配からワールド接空間 TBN を構築する
void VastcoreBuildPlaneTBN(float2 uv, float3 positionWS, half3 normalWS, out half3 tangentWS, out half3 bitangentWS)
{
    float3 dp1 = ddx(positionWS);
    float3 dp2 = ddy(positionWS);
    float2 duv1 = ddx(uv);
    float2 duv2 = ddy(uv);

    float3 dp2perp = cross(dp2, (float3)normalWS);
    float3 dp1perp = cross((float3)normalWS, dp1);
    float3 t = dp2perp * duv1.x + dp1perp * duv2.x;
    float3 b = dp2perp * duv1.y + dp1perp * duv2.y;
    float invMax = rsqrt(max(max(dot(t, t), dot(b, b)), 1e-10));
    if (dot(t, t) < 1e-10)
    {
        half3 axis = abs(normalWS.y) < 0.95h ? half3(0, 1, 0) : half3(1, 0, 0);
        tangentWS = normalize(cross(axis, normalWS));
        bitangentWS = cross(normalWS, tangentWS);
    }
    else
    {
        tangentWS = (half3)normalize(t * invMax);
        bitangentWS = (half3)normalize(b * invMax);
    }
}

// T7-HEIGHTBLEND: 3層の重みと各層高さ（0..1）から、窪み・粒の輪郭に沿うシャープな混合重みを返す
half3 VastcoreHeightBlend3(half3 weights, half3 heights, half depth)
{
    half3 w = max(weights, 0.0h);
    half wSum = max(dot(w, half3(1.0h, 1.0h, 1.0h)), 1e-4h);
    w /= wSum;
    half3 activeH = heights * smoothstep(0.02h, 0.35h, w);
    half3 s = w + activeH * 0.65h;
    half peak = max(s.x, max(s.y, s.z)) - max(depth, 0.04h);
    half3 b = max(s - peak, 0.0h);
    half bSum = dot(b, half3(1.0h, 1.0h, 1.0h));
    return bSum > 1e-4h ? (b / bSum) : w;
}

// T4-POM: 近景限定（maxDist 以内）の適応型視差遮蔽マッピング＋簡易太陽セルフシャドウ
float2 VastcoreParallaxOcclusion(
    Texture2D heightTex, SamplerState samp, float2 uv,
    float3 viewDirTS, float3 lightDirTS,
    float heightScale, float viewDist, float maxDist,
    out half selfShadow)
{
    selfShadow = 1.0h;
    float fade = 1.0 - smoothstep(maxDist * 0.55, maxDist, viewDist);
    [branch]
    if (fade <= 0.001 || heightScale <= 0.0001)
        return uv;

    float3 v = normalize(viewDirTS);
    float vz = max(abs(v.z), 0.18);
    int steps = (int)lerp(12.0, 4.0, saturate(vz)) ;
    float stepSize = 1.0 / (float)steps;
    float2 deltaUV = (-v.xy / vz) * (heightScale * fade) * stepSize;
    float2 dx = ddx(uv);
    float2 dy = ddy(uv);

    float2 currUV = uv;
    float currLayer = 0.0;
    float currMap = 1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, currUV, dx, dy).r;

    [loop]
    for (int i = 0; i < 12; i++)
    {
        if (i >= steps || currLayer >= currMap) break;
        currUV += deltaUV;
        currLayer += stepSize;
        currMap = 1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, currUV, dx, dy).r;
    }

    float2 prevUV = currUV - deltaUV;
    float afterDepth = currMap - currLayer;
    float beforeDepth = (1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, prevUV, dx, dy).r) - currLayer + stepSize;
    float weight = saturate(afterDepth / max(afterDepth - beforeDepth, 1e-4));
    float2 finalUV = lerp(currUV, prevUV, weight);

    // 2サンプルの軽量ソフト自己遮蔽
    if (lightDirTS.z > 0.05)
    {
        float2 lStep = (lightDirTS.xy / max(lightDirTS.z, 0.2)) * (heightScale * fade * 0.45);
        float baseDepth = 1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, finalUV, dx, dy).r;
        float h1 = 1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, finalUV + lStep * 0.5, dx, dy).r;
        float h2 = 1.0 - SAMPLE_TEXTURE2D_GRAD(heightTex, samp, finalUV + lStep, dx, dy).r;
        float occ = max(0.0, max((baseDepth - h1) * 1.6, (baseDepth - h2) * 1.1));
        selfShadow = (half)lerp(1.0, saturate(1.0 - occ * 2.2), fade);
    }
    return finalUV;
}

// 雨粒による水たまりの軽量波紋法線（XZ 平面）
float2 VastcoreRainRippleSlope(float2 worldXZ, float timeSec, float rainIntensity)
{
    if (rainIntensity <= 0.01) return 0.0;
    float2 grid = worldXZ * 5.2;
    float2 cell = floor(grid);
    float rnd = VastcoreHash21(cell);
    float t = frac(timeSec * lerp(1.1, 1.8, rnd) + rnd * 13.7);
    float2 center = cell + lerp(0.2, 0.8, float2(rnd, VastcoreHash21(cell + 19.3)));
    float2 d = grid - center;
    float dist = length(d);
    float ring = dist - t * 0.75;
    float env = (1.0 - smoothstep(0.02, 0.13, abs(ring))) * (1.0 - t) * step(rnd, rainIntensity);
    return (d / max(dist, 0.01)) * sin(ring * 36.0) * env * 0.35;
}

// T9-WEATHERING: 多孔質材質の濡れ暗化＋水たまり水膜鏡面＋雨垂れ筋
void VastcoreApplyPorousWetness(
    inout half3 albedo, inout half roughness, inout half3 normalWS,
    half3 geomNormalWS, float3 positionWS, half cavityHeight, half extraWetness)
{
    half wet = saturate((half)_VastcoreWeatherWetness.x + extraWetness);
    [branch]
    if (wet <= 0.001h) return;

    // 粗い多孔質材（煉瓦・石・土・コンクリ）ほど内面散乱で濃く暗化し、滑らかな金属/ガラスは暗化しない
    half porosity = saturate((roughness - 0.25h) * 1.35h);
    float streakNoise = VastcoreNoise2D(float2(positionWS.x * 2.1 + positionWS.z * 2.1, positionWS.y * 0.45));
    half wallStreak = (1.0h - abs(geomNormalWS.y)) * (half)smoothstep(0.35, 0.8, streakNoise) * (half)_VastcoreWeatherWetness.z;
    half effectiveWet = saturate(wet * (0.75h + 0.25h * geomNormalWS.y) + wallStreak * 0.45h);

    albedo *= lerp(1.0h, lerp(0.92h, 0.44h, porosity), effectiveWet);
    roughness = lerp(roughness, max(0.11h, roughness * 0.32h), effectiveWet);

    // 緩斜面の窪み（cavityHeight が低い場所）に水膜が溜まる
    half puddleBudget = (half)_VastcoreWeatherWetness.y * smoothstep(0.86h, 0.98h, geomNormalWS.y);
    if (puddleBudget > 0.01h)
    {
        float puddlePatch = VastcoreNoise2D(positionWS.xz * 0.14);
        half puddle = saturate((puddleBudget * (0.65h + 0.55h * (half)puddlePatch) - cavityHeight * 0.55h) * 3.2h);
        albedo *= lerp(1.0h, 0.78h, puddle);
        roughness = lerp(roughness, 0.05h, puddle);
        float2 ripple = VastcoreRainRippleSlope(positionWS.xz, _VastcoreWeatherWetness.w, _VastcoreWeatherParams.x);
        half3 waterN = normalize(half3(ripple.x, 1.0, ripple.y));
        normalWS = normalize(lerp(normalWS, waterN, puddle * 0.92h));
    }
}

// T14-INTERIOR: 1ポリゴン窓の奥に 3D 直方体ルーム（天井・床・左右壁・奥壁・ブラインド・暖色灯）をレイキャスト描画
half3 VastcoreInteriorWindow(
    float2 cellUV, float2 roomId,
    float3 viewDirWS, half3 normalWS, half3 tangentWS, half3 bitangentWS,
    half3 skyColor, half sunLuminance)
{
    // cellUV: x,y とも [-0.5, 0.5]（x 右、y 上）
    float rndA = VastcoreHash21(roomId);
    float rndB = VastcoreHash21(roomId + float2(37.2, 11.7));

    // ブラインド（上部に少し降りている部屋を作る）
    float blindDrop = rndB > 0.58 ? lerp(0.22, 0.55, frac(rndB * 7.3)) : 0.0;
    if ((0.5 - cellUV.y) < blindDrop)
    {
        float slat = 0.72 + 0.28 * cos(cellUV.y * 56.0);
        half3 blindBase = lerp(half3(0.52h, 0.49h, 0.43h), half3(0.64h, 0.61h, 0.55h), (half)rndA) * (half)slat;
        half3 blindLit = max(skyColor, half3(0.28h, 0.30h, 0.34h)) * 0.85h + sunLuminance * 0.28h;
        return blindBase * blindLit;
    }

    // カメラ→窓への入射レイを室内ローカル空間（x:右, y:上, z:室内奥行き>0）へ変換
    float3 incomingWS = -viewDirWS;
    float3 rayRoom = float3(
        dot(incomingWS, (float3)tangentWS),
        dot(incomingWS, (float3)bitangentWS),
        max(dot(incomingWS, -(float3)normalWS), 0.12));

    float depth = lerp(0.55, 1.05, rndA);
    float3 p0 = float3(cellUV.x, cellUV.y, 0.0);

    float tx = (rayRoom.x >= 0.0 ? (0.5 - p0.x) : (-0.5 - p0.x)) / (abs(rayRoom.x) > 1e-4 ? rayRoom.x : (rayRoom.x >= 0.0 ? 1e-4 : -1e-4));
    float ty = (rayRoom.y >= 0.0 ? (0.5 - p0.y) : (-0.5 - p0.y)) / (abs(rayRoom.y) > 1e-4 ? rayRoom.y : (rayRoom.y >= 0.0 ? 1e-4 : -1e-4));
    float tz = depth / rayRoom.z;

    float tHit = min(min(max(tx, 0.0), max(ty, 0.0)), max(tz, 0.0));
    float3 hit = p0 + rayRoom * tHit;

    bool isCeiling = (abs(tHit - ty) < 1e-3) && (rayRoom.y > 0.0);
    bool isFloor   = (abs(tHit - ty) < 1e-3) && (rayRoom.y <= 0.0);
    bool isSide    = (abs(tHit - tx) < 1e-3);

    // 室内の基本配色と入隅 AO（奥壁・側壁・床・天井で明度差を付けて立体コーナーを読ませる）
    half3 wallTint = lerp(half3(0.52h, 0.49h, 0.44h), half3(0.42h, 0.46h, 0.50h), (half)rndB);
    half3 surf = wallTint * 0.62h; // 奥壁
    if (isSide)    surf = wallTint * 0.92h;
    if (isFloor)   surf = half3(0.18h, 0.15h, 0.12h);
    if (isCeiling) surf = half3(0.68h, 0.66h, 0.62h);

    float edgeDist = min(0.5 - abs(hit.x), min(0.5 - abs(hit.y), abs(depth - hit.z)));
    half cornerAO = (half)lerp(0.52, 1.0, smoothstep(0.0, 0.16, edgeDist));

    // 奥壁の棚・デスク・パーティションの簡易シルエット
    if (!isCeiling && !isFloor && !isSide)
    {
        float desk = step(hit.y, -0.14);
        float Mullion = 1.0 - smoothstep(0.0, 0.04, abs(hit.x - (rndA - 0.5) * 0.35));
        surf *= lerp(1.0h, 0.48h, (half)max(desk * 0.75, Mullion * 0.6));
    }

    // 窓面に近いほど外光が入り、一部区画や雨天/夕景では天井の暖色室内灯がしっかり灯る
    half depthAtten = (half)exp(-hit.z * 1.15);
    half3 baseSky = max(skyColor, half3(0.22h, 0.25h, 0.30h));
    half3 daylight = (baseSky * 0.85h + sunLuminance * 0.35h) * depthAtten;

    half litChance = step(0.42h, (half)frac(rndA * 3.7 + rndB * 5.1));
    half overcastBoost = saturate(1.25h - sunLuminance * 0.55h + (half)_VastcoreWeatherWetness.x * 0.65h);
    half fixture = isCeiling ? (half)smoothstep(0.26, 0.05, length(hit.xz - float2(0.0, depth * 0.45))) : 0.0h;
    half roomLamp = litChance * lerp(0.55h, 1.45h, overcastBoost) * (0.45h + 0.55h * saturate((half)hit.y + 0.5h));
    half3 warmLight = half3(1.35h, 0.98h, 0.58h) * roomLamp + half3(2.2h, 1.85h, 1.35h) * (litChance * fixture);

    return surf * cornerAO * (daylight + warmLight + half3(0.05h, 0.055h, 0.065h));
}

#endif
