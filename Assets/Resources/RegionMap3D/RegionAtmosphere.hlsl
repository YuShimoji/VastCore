// 地域の 3D 表示の「光と空気」。地形・植生・空・建築・プロップ・水面が共通に使う環境光・間接光・霞の基盤。
// 光の計算は線形の値で行う。プロジェクトが Linear 色空間なら画像と色は Unity が線形にして渡すのでそのまま使い、
// ガンマ色空間なら自分で線形にして、最後に sRGB へ戻して書く（URP の後処理は sRGB→線形に戻してから色調を掛ける）。
// 値は RegionAtmosphere.cs が Shader.SetGlobal* で渡す。渡されていない時（0）は安全にフォールバックする。
#ifndef REGION_ATMOSPHERE_INCLUDED
#define REGION_ATMOSPHERE_INCLUDED

float4 _RegionFogColor;        // rgb: 太陽と反対の側の霞の色（線形）
float4 _RegionFogSunColor;     // rgb: 太陽の側の霞の色（線形）。w: 太陽の側へ寄る鋭さ
float4 _RegionFogParams;       // x: 濃さ（1/m）、y: 濃さが 1/e になる高さ（m）、z: 霞の基準の高さ（m）、w: 霞の上限（0〜1）
float4 _RegionBounceColor;     // rgb: 日の当たる地面と岩からの照り返し（線形）。w: 未使用
float4 _RegionShadowTint;      // rgb: 影の中だけ空の光に掛ける色（1 で変えない）
float4 _RegionSkyZenith;       // rgb: 天頂の空の色（線形）。w: 有効フラグ (> 0)
float4 _RegionEnvParams;       // x: 谷散乱補助, y: Mie前方散乱強度, z: 影内バウンス補助, w: 有効フラグ (> 0)

// 画像・マテリアルの色（Unity が色空間に合わせて渡す値）を線形にする
half3 RegionToLinear(half3 c)
{
#if defined(UNITY_COLORSPACE_GAMMA)
    return SRGBToLinear(c);
#else
    return c;
#endif
}

// シェーダーに直接書いた見た目の色（sRGB の値）を線形にする。色空間によらず変換する
half3 RegionDisplayToLinear(half3 c) { return SRGBToLinear(c); }

// 霞の色。太陽の方を見るほど明るく暖かい（前方散乱）
half3 RegionFogColor(float3 viewDir, float3 sunDir)
{
    half toward = saturate(dot(viewDir, sunDir));
    half t = pow(toward, max(_RegionFogSunColor.w, 1.0));
    return lerp(_RegionFogColor.rgb, _RegionFogSunColor.rgb, t);
}

// 空気が地面の色を残す割合（1 で霞なし）。指数高さ減衰の厳密線積分による透過率
half RegionTransmittance(float3 positionWS)
{
    if (_RegionFogParams.w <= 1e-5 || _RegionFogParams.x <= 0.0)
        return 1.0h;
    float3 ray = positionWS - _WorldSpaceCameraPos;
    float dist = length(ray);
    float falloff = max(_RegionFogParams.y, 1.0);
    float h0 = max(_WorldSpaceCameraPos.y - _RegionFogParams.z, 0.0);
    float h1 = max(positionWS.y - _RegionFogParams.z, 0.0);
    float hMin = min(h0, h1);
    float delta = (max(h0, h1) - hMin) / falloff;
    float heightFactor = delta > 1e-4 ? (1.0 - exp(-delta)) / delta : (1.0 - 0.5 * delta);
    float avgDensity = _RegionFogParams.x * exp(-hMin / falloff) * heightFactor;
    half t = exp(-avgDensity * dist);
    return max(t, 1.0h - (half)_RegionFogParams.w);
}

// 空気遠近（二重散乱：基本の霞＋太陽方向の Mie 前方散乱グロー）
half3 RegionApplyAir(half3 colorLinear, float3 positionWS)
{
    if (_RegionFogParams.w <= 1e-5 || _RegionFogParams.x <= 0.0)
        return colorLinear;
    float3 view = normalize(positionWS - _WorldSpaceCameraPos);
    half t = RegionTransmittance(positionWS);
    half3 fogCol = RegionFogColor(view, _MainLightPosition.xyz);
    if (_RegionEnvParams.y > 0.001)
    {
        half mie = pow(saturate(dot(view, _MainLightPosition.xyz)), 8.0h) * (half)_RegionEnvParams.y * (1.0h - t);
        fogCol += (half3)_RegionFogSunColor.rgb * mie * 0.45h;
    }
    return lerp(fogCol, colorLinear, t);
}

// 雲の影（直射だけを弱める、緩やかな濃淡）。値は RegionAtmosphere.cs の CloudShadow* が渡す。強さ 0（既定）なら 1 を返す。
// 模様は雲の底の高さまで太陽の方へ持ち上げた点の値の雑音なので、建物の上と地面で影がずれる（実物の雲の影と同じ向き）。
float4 _RegionCloudShadowParams; // x: 強さ（0〜1、0 で無効）、y: 1 / 模様の大きさ（1/m）、zw: 流れのずれ（m）
float4 _RegionCloudShadowShape;  // x: 雲の底の高さ（ワールド m）、y: 雲量（0〜1）、z: 縁のぼかし、w: 未使用

float RegionCloudShadowNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = frac(sin(dot(i, float2(127.1, 311.7))) * 43758.5453);
    float b = frac(sin(dot(i + float2(1, 0), float2(127.1, 311.7))) * 43758.5453);
    float c = frac(sin(dot(i + float2(0, 1), float2(127.1, 311.7))) * 43758.5453);
    float d = frac(sin(dot(i + float2(1, 1), float2(127.1, 311.7))) * 43758.5453);
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

half RegionCloudShadow(float3 positionWS)
{
    if (_RegionCloudShadowParams.x <= 1e-4 || _RegionCloudShadowParams.y <= 0.0)
        return 1.0h;
    float3 toSun = _MainLightPosition.xyz;
    float lift = max(_RegionCloudShadowShape.x - positionWS.y, 0.0);
    float2 p = positionWS.xz + toSun.xz / max(toSun.y, 0.12) * lift;
    p = (p + _RegionCloudShadowParams.zw) * _RegionCloudShadowParams.y;
    float n = 0.58 * RegionCloudShadowNoise(p) + 0.29 * RegionCloudShadowNoise(p * 2.03 + float2(5.3, -1.7))
        + 0.13 * RegionCloudShadowNoise(p * 4.37 + float2(-2.9, 8.1));
    float edge = 1.0 - saturate(_RegionCloudShadowShape.y);
    float soft = max(_RegionCloudShadowShape.z, 0.02);
    float cloud = smoothstep(edge - soft, edge + soft, n);
    return (half)(1.0 - saturate(_RegionCloudShadowParams.x) * cloud);
}

// 書き出し。ガンマ色空間では HDR の線形の値を sRGB に符号化する（1 を超える値もそのまま残す）
half4 RegionOutput(half3 colorLinear, half alpha)
{
#if defined(UNITY_COLORSPACE_GAMMA)
    return half4(LinearToSRGB(max(colorLinear, 0.0)), alpha);
#else
    return half4(max(colorLinear, 0.0), alpha);
#endif
}

// Jimenez 近似による色付きマルチバウンス AO（暗い影が黒潰れせず素材の彩度を保つ）
half3 RegionMultiBounceAO(half visibility, half3 albedo)
{
    half3 a = 2.0404h * albedo - 0.3324h;
    half3 b = -4.7951h * albedo + 0.6417h;
    half3 c = 2.7552h * albedo + 0.6903h;
    return max(visibility.xxx, ((visibility * a + b) * visibility + c) * visibility);
}

// Specular Anti-Aliasing（法線微分の分散から粗さ下限を補正し、遠景・急斜面のチラつきを抑制）
half RegionSpecularAA(half3 normalWS, half roughness)
{
    float3 dndu = ddx(normalWS);
    float3 dndv = ddy(normalWS);
    float variance = saturate(dot(dndu, dndu) + dot(dndv, dndv));
    float kernelRoughness2 = min(variance * 0.25, 0.18);
    return (half)sqrt(saturate((float)roughness * (float)roughness + kernelRoughness2));
}

// Lagarde Specular Occlusion（閉空間や窪みでの不自然な空反射漏れを抑える）
half RegionSpecularOcclusion(half NoV, half ao, half roughness)
{
    return saturate(pow(NoV + ao, exp2(-16.0h * roughness - 1.0h)) - 1.0h + ao);
}

#if defined(UNIVERSAL_LIGHTING_INCLUDED)
// Sky Dome 解析 IBL（SkyBox 未設定時・WeatherMaker 時でも整合した空・地平線・地面照り返しを返す）
half3 RegionEvaluateSky(float3 dir, float3 sunDir, half3 sunColor)
{
    bool hasFog = dot(_RegionFogColor.rgb, 1.0h) > 0.0005h;
    half3 horizon = hasFog ? RegionFogColor(dir, sunDir) : SampleSH(dir);
    half3 zenith = _RegionSkyZenith.w > 0.01
        ? (half3)_RegionSkyZenith.rgb
        : max(SampleSH(half3(0.0h, 1.0h, 0.0h)) * 0.85h, horizon * 0.55h);
    half up = saturate((half)dir.y);
    half3 sky = lerp(zenith, horizon, pow(1.0h - up, 3.8h));
    if (dir.y < 0.0)
    {
        half3 groundRefl = max((half3)_RegionBounceColor.rgb * 0.55h, SampleSH(half3(0.0h, -1.0h, 0.0h)));
        sky = lerp(horizon, groundRefl, saturate((half)(-dir.y) * 2.5h));
    }
    half sunHalo = pow(saturate(dot(dir, sunDir)), 24.0h);
    sky += sunColor * sunHalo * 0.14h;
    return sky;
}

// 統一自然間接光（空半球 SH ＋ 日陰の空色ティント ＋ 太陽高度連動の地面・対向崖バウンス）
half3 RegionIndirectDiffuse(half3 normalWS, half3 sunDir, half sunlit, half skyOpen)
{
    half3 tint = dot(_RegionShadowTint.rgb, 1.0h) > 0.001h ? lerp((half3)_RegionShadowTint.rgb, 1.0h, sunlit) : 1.0h;
    half skyFactor = lerp(0.90h, 1.10h, saturate(normalWS.y * 0.5h + 0.5h));
    half3 skyAmbient = SampleSH(normalWS) * skyOpen * tint * skyFactor;

    half sunElev = saturate((half)sunDir.y * 2.2h + 0.22h);
    half groundFacing = saturate(0.60h - 0.48h * normalWS.y);
    half backFacing = saturate(dot(normalWS, (half3)(-sunDir)) * 0.65h + 0.35h);
    half shadowBounce = lerp(0.36h, 1.0h, 1.0h - sunlit);
    half3 bounce = (half3)_RegionBounceColor.rgb * sunElev
        * (groundFacing * (0.48h + 0.52h * (1.0h - sunlit)) + backFacing * shadowBounce * 0.44h)
        * (0.48h + 0.52h * skyOpen);
    return skyAmbient + bounce;
}

// URP 互換 GGX 直接光スペキュラ（SpecularAA 込み）
half3 RegionDirectSpecular(half3 normalWS, half3 viewDir, half3 lightDir, half3 lightColor, half directWeight, half roughness, half3 f0)
{
    half aaRoughness = RegionSpecularAA(normalWS, roughness);
    float3 halfDirection = SafeNormalize(float3(lightDir) + float3(viewDir));
    float r = max((float)aaRoughness * (float)aaRoughness, 0.0078125);
    float r2 = r * r;
    float nh = saturate(dot(float3(normalWS), halfDirection));
    float lh = saturate(dot(float3(lightDir), halfDirection));
    float d = nh * nh * (r2 - 1.0) + 1.00001;
    float specularTerm = r2 / ((d * d) * max(0.1, lh * lh) * (r * 4.0 + 2.0));
    return lightColor * directWeight * f0 * (half)specularTerm;
}

// 解析空ドーム + URP Reflection Probe 融合による間接鏡面反射（Specular Occlusion 込み）
half3 RegionIndirectSpecular(half3 normalWS, half3 viewDir, half3 sunDir, half3 sunColor,
    half roughness, half3 f0, half indirectAO, float3 positionWS, float2 screenUV, bool useUrpProbe,
    half localProbeWeight = 0.0h)
{
    half aaRoughness = RegionSpecularAA(normalWS, roughness);
    half NoV = saturate(dot(normalWS, viewDir));
    half3 fresnel = f0 + (max((1.0h - aaRoughness).xxx, f0) - f0) * pow(1.0h - NoV, 5.0h);
    float3 reflDir = reflect(-float3(viewDir), float3(normalWS));
    half3 env = RegionEvaluateSky(reflDir, sunDir, sunColor);
    if (useUrpProbe)
    {
        half3 probe = GlossyEnvironmentReflection(reflDir, positionWS, aaRoughness, indirectAO, screenUV);
        env = lerp(max(env * 0.65h, probe), probe, localProbeWeight);
    }
    half specOcc = RegionSpecularOcclusion(NoV, indirectAO, aaRoughness);
    return env * fresnel * specOcc * (1.0h - aaRoughness * 0.72h);
}

// 植生・草地共通の自然ライティング（Wrap 拡散 ＋ 逆光葉透過 SSS ＋ 色付きマルチバウンス AO）
half3 RegionFoliageLighting(half3 albedo, half3 normalWS, half3 viewDir, half3 sunDir, half3 sunColor,
    half sunlit, half skyOpen, half indirectAO, half wrap, half sssStrength)
{
    half ndl = saturate((dot(normalWS, (half3)sunDir) + wrap) / (1.0h + wrap));
    half3 backDir = normalize((half3)sunDir + normalWS * 0.35h);
    half backScatter = pow(saturate(dot(viewDir, -backDir)), 3.0h) * sssStrength * sunlit;
    half3 sssTint = half3(1.22h, 1.32h, 0.58h);
    half3 indirect = RegionIndirectDiffuse(normalWS, sunDir, sunlit, skyOpen) * RegionMultiBounceAO(indirectAO, albedo);
    return albedo * (sunColor * sunlit * ndl + indirect) + albedo * sssTint * sunColor * backScatter;
}
#endif

#endif
