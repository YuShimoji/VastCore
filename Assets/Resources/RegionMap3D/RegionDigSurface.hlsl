#ifndef VASTCORE_REGION_DIG_SURFACE_INCLUDED
#define VASTCORE_REGION_DIG_SURFACE_INCLUDED

// 掘った面の描き方（RegionDigSite）。上から、草の根の混じる黒い土・下の明るい土・礫の混じる層・岩。
// 層は元の地面からの深さで決めるので、穴の断面に地面と平行に出る。壁も天井も向くので、写真は 3 方向から貼る。
// 頂点の TEXCOORD1：x = 掘った縁までの距離（草の側が負、m）、y = 元の地面からの深さ（m）、z = 土の厚さ（m）。
// RegionBiomeSurface.hlsl の写真と関数を使う。

struct DigSurface
{
    half share;      // 掘った面として描く割合
    half3 albedo;
    half3 normalWS;
    half occlusion;
    half roughness;
    half specular;
};

struct DigProjection
{
    float2 uvX, uvY, uvZ;
    float2 dxX, dyX, dxY, dyY, dxZ, dyZ;
    half3 weight;
};

DigProjection DigProject(float3 p, half3 normal, float scale)
{
    DigProjection o;
    // 面ごとに写真の位置をずらし、同じ模様が角で向かい合わないようにする
    o.uvX = p.zy * scale + float2(0.31, 0.17);
    o.uvY = p.xz * scale + float2(0.73, 0.59);
    o.uvZ = p.xy * scale + float2(0.11, 0.83);
    o.dxX = ddx(o.uvX); o.dyX = ddy(o.uvX);
    o.dxY = ddx(o.uvY); o.dyY = ddy(o.uvY);
    o.dxZ = ddx(o.uvZ); o.dyZ = ddy(o.uvZ);
    half3 w = abs(normal);
    w = w * w * w * w;
    o.weight = w / max(w.x + w.y + w.z, 1e-4h);
    return o;
}

half3 DigColor(TEXTURE2D(map), DigProjection q)
{
    half3 c = 0.0h;
    [branch] if (q.weight.x > 0.02h) c += q.weight.x * RegionToLinear(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvX, q.dxX, q.dyX).rgb);
    [branch] if (q.weight.y > 0.02h) c += q.weight.y * RegionToLinear(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvY, q.dxY, q.dyY).rgb);
    [branch] if (q.weight.z > 0.02h) c += q.weight.z * RegionToLinear(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvZ, q.dxZ, q.dyZ).rgb);
    return c;
}

// 向きの傾き（ワールドの軸）。面の法線へ足して使う
half3 DigTilt(TEXTURE2D(map), DigProjection q, half strength)
{
    half3 tilt = 0.0h;
    [branch] if (q.weight.x > 0.02h)
    {
        half2 t = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvX, q.dxX, q.dyX), strength).xy;
        tilt += q.weight.x * half3(0.0h, t.y, t.x);
    }
    [branch] if (q.weight.y > 0.02h)
    {
        half2 t = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvY, q.dxY, q.dyY), strength).xy;
        tilt += q.weight.y * half3(t.x, 0.0h, t.y);
    }
    [branch] if (q.weight.z > 0.02h)
    {
        half2 t = UnpackNormalScale(SAMPLE_TEXTURE2D_GRAD(map, sampler_BiomeGroundMap, q.uvZ, q.dxZ, q.dyZ), strength).xy;
        tilt += q.weight.z * half3(t.x, t.y, 0.0h);
    }
    return tilt;
}

half DigLuma(half3 c) { return max(dot(c, half3(0.2126h, 0.7152h, 0.0722h)), 0.03h); }

// 3 次元の模様の代わりに、傾けた 2 枚の面の模様を重ねる
half DigNoise(float3 p, float scale)
{
    return 0.5h * (BiomeNoise((p.xz + p.y * float2(0.61, -0.47)) * scale) + BiomeNoise((p.zy + p.x * float2(-0.39, 0.53)) * scale + 7.3));
}

DigSurface EvaluateDigSurface(float3 p, half3 normal, float4 surface, half openness, float viewDistance)
{
    DigSurface o;
    half coarse = DigNoise(p, 0.55);
    half middle = DigNoise(p, 2.1);
    half fine = DigNoise(p, 9.0);

    // 縁：草の株ごとに少し出入りする。縁の線は頂点の距離が持つので、升目の形は出ない
    float edge = surface.x + (middle - 0.5h) * 0.10h + (fine - 0.5h) * 0.05h;
    o.share = smoothstep(-0.02, 0.035, edge);
    o.albedo = 0.0h;
    o.normalWS = normal;
    o.occlusion = 1.0h;
    o.roughness = 0.92h;
    o.specular = 0.0h;
    [branch]
    if (o.share < 0.002h) return o;

    float depth = max(0.0, surface.y);
    float soil = max(0.0, surface.z);
    half thick = saturate(soil * 1.2); // 土の薄い所では、境の揺れも小さくする
    float loamScale = _RegionBiomeTile.y > 0.001 ? _RegionBiomeTile.y : 0.45;
    float rockScale = _RegionBiomeTile.z > 0.001 ? _RegionBiomeTile.z : 0.36;
    DigProjection loamAt = DigProject(p, normal, loamScale * 1.15);
    DigProjection rockAt = DigProject(p, normal, rockScale);
    half3 loam = DigColor(_BiomeSubsoilMap, loamAt);
    half3 rock = DigColor(_BiomeCliffMap, rockAt);
    half loamRelief = BiomeLayerRelief(loam);
    half rockRelief = BiomeLayerRelief(rock);

    // 土：根の混じる黒い土から、下の明るい土へ。写真は粒と明暗を持ち、色は層で決める
    half lower = smoothstep(0.24, 0.50, depth + (coarse - 0.5h) * 0.26h + (loamRelief - 0.5h) * 0.10h);
    half3 soilTint = lerp(half3(0.052h, 0.040h, 0.030h), half3(0.170h, 0.128h, 0.088h), lower);
    soilTint *= 0.84h + 0.32h * middle;
    // 写真からは明暗だけを取る（写真の色も掛けると、赤みが二重になる）
    half3 soilColor = soilTint * (0.42h + 1.28h * loamRelief);

    // 岩：土の厚さより下。境は波打ち、写真の高い所から先に岩が出る。境の上には礫が混じる
    half3 rockTint = _RegionBiomeCliffColor.a > 0.01h ? _RegionBiomeCliffColor.rgb : _RockColor.rgb;
    rockTint *= 0.74h + 0.36h * coarse;
    half rockLuma = DigLuma(rock); // 岩の写真の苔の緑は、地中の岩には出さない
    half3 rockColor = lerp(rockTint * (0.45h + 1.1h * rockRelief), lerp(rock, rockLuma.xxx, 0.8h), 0.45h);
    float bed = depth - soil + ((coarse - 0.5h) * 0.75h + (middle - 0.5h) * 0.22h) * thick;
    half stony = thick * smoothstep(-0.75, -0.05, bed) * smoothstep(0.55h, 0.68h, 0.62h * middle + 0.38h * rockRelief + 0.10h * fine);
    half bedrock = smoothstep(-0.07, 0.07, bed + (rockRelief - 0.5h) * 0.16h);
    half rockShare = saturate(max(bedrock, stony * 0.9h));

    half3 color = lerp(soilColor, rockColor, rockShare);
    // 湿り：外の光の届かない所と、岩のすぐ上の土は暗い
    half damp = saturate((1.0h - openness) * 0.25h + 0.35h * smoothstep(-0.35, -0.02, bed) * (1.0h - bedrock));
    o.albedo = color * (1.0h - 0.38h * damp * (1.0h - 0.5h * rockShare));

    half detail = saturate(1.0h - (viewDistance - 25.0) / 70.0);
    half3 tilt = lerp(DigTilt(_BiomeSubsoilNormal, loamAt, 1.15h), DigTilt(_BiomeCliffNormal, rockAt, 1.35h), rockShare);
    o.normalWS = normalize(normal + tilt * detail);
    // 草の縁のすぐ下は、根と葉の陰で暗い
    half lip = 1.0h - smoothstep(0.0, 0.16, surface.x);
    half seam = saturate(4.0h * rockShare * (1.0h - rockShare));
    o.occlusion = (1.0h - 0.38h * lip) * (1.0h - 0.18h * seam) * lerp(0.80h, 1.0h, lerp(loamRelief, rockRelief, rockShare));
    o.roughness = lerp(0.93h, 0.80h, rockShare) - 0.18h * damp;
    o.specular = 0.35h + 0.35h * damp;
    return o;
}

// 穴の中の空の光。共通の照り返しは、日なたの地面の橙色を前提にするので、地中では使わない。
// 奥は目が慣れた明るさとして灰色の光を残し、目の方を向く面をわずかに明るくして、壁と天井の凹凸を読めるようにする
half3 DigIndirect(half3 normalWS, half openness, half3 viewDirection)
{
    half3 sky = SampleSH(normalize(normalWS + half3(0.0h, 0.8h, 0.0h))) * openness;
    half3 walls = half3(0.150h, 0.144h, 0.134h) * lerp(2.6h, 1.5h, openness)
        * (0.90h + 0.10h * normalWS.y) * (0.62h + 0.38h * saturate(dot(normalWS, viewDirection)));
    return sky + walls;
}

#endif
