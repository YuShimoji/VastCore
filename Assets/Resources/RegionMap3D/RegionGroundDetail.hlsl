#ifndef VASTCORE_REGION_GROUND_DETAIL
#define VASTCORE_REGION_GROUND_DETAIL

TEXTURE2D(_SandAlbedo);
SAMPLER(sampler_SandAlbedo);
TEXTURE2D(_SandNormal);
SAMPLER(sampler_SandNormal);
TEXTURE2D(_SandRoughness);
SAMPLER(sampler_SandRoughness);
TEXTURE2D(_GravelAlbedo);
SAMPLER(sampler_GravelAlbedo);
TEXTURE2D(_GravelNormal);
SAMPLER(sampler_GravelNormal);
TEXTURE2D(_GravelRoughness);
SAMPLER(sampler_GravelRoughness);

half ApplyGroundDetail(float3 localPosition, float3 worldPosition, float4 surface, inout half3 normal,
    inout half3 albedo, out half roughness)
{
    roughness = 1.0;
    // The photo surfaces belong on the sand and talus, leaving steep bedrock and detached rocks intact.
    half weight = saturate(surface.w) * smoothstep(0.58, 0.87, normal.y)
        * (1.0 - smoothstep(12.0, 95.0, distance(worldPosition, GetCameraPositionWS()))) * (1.0 - _LooseRock);
    if (weight <= 0.001)
        return 0.0;

    float2 planarUV = localPosition.xz * float2(1.0, -1.0);
    float2 sandUV = planarUV / 3.5;
    float2 gravelUV = planarUV / 1.5;
    float textureVariation = SandNoise(localPosition.xz * 0.31);
    half gravel = smoothstep(0.18, 0.78, surface.x + (textureVariation - 0.5) * 0.42);
    half3 sandColor = SAMPLE_TEXTURE2D(_SandAlbedo, sampler_SandAlbedo, sandUV).rgb;
    half3 gravelColor = SAMPLE_TEXTURE2D(_GravelAlbedo, sampler_GravelAlbedo, gravelUV).rgb;
    half3 scan = lerp(sandColor, gravelColor, gravel);
    albedo = lerp(albedo, scan * lerp(0.8, 1.0, textureVariation), weight * 0.65);

    half3 sandNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_SandNormal, sampler_SandNormal, sandUV), 0.42);
    half3 gravelNormal = UnpackNormalScale(SAMPLE_TEXTURE2D(_GravelNormal, sampler_GravelNormal, gravelUV), 0.62);
    half3 detailNormal = normalize(lerp(sandNormal, gravelNormal, gravel));
    half3 tangent = normalize(half3(1.0, 0.0, 0.0) - normal * normal.x);
    half3 bitangent = cross(normal, tangent);
    half3 mappedNormal = normalize(tangent * detailNormal.x + bitangent * detailNormal.y + normal * detailNormal.z);
    normal = normalize(lerp(normal, mappedNormal, weight));

    half sandRoughness = SAMPLE_TEXTURE2D(_SandRoughness, sampler_SandRoughness, sandUV).r;
    half gravelRoughness = SAMPLE_TEXTURE2D(_GravelRoughness, sampler_GravelRoughness, gravelUV).r;
    #ifndef UNITY_COLORSPACE_GAMMA
    // The shared source textures are imported as sRGB. Undo the sampler's color conversion for these data channels.
    sandRoughness = LinearToSRGB(sandRoughness);
    gravelRoughness = LinearToSRGB(gravelRoughness);
    #endif
    roughness = lerp(0.68, 0.99, lerp(sandRoughness, gravelRoughness, gravel));
    return weight;
}

#endif
