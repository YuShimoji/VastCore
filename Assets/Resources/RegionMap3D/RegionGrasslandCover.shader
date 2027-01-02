Shader "Vastcore/RegionGrasslandCover"
{
    Properties
    {
        [HideInInspector] _GrasslandContinuous ("Continuous cover", Float) = 0
        [HideInInspector] _GrasslandColonies ("Colony canopy", Float) = 0
        [HideInInspector] _GrasslandOrigin ("Geographic origin", Vector) = (0, 0, 0, 0)
        [HideInInspector] _ReviewPhase ("Fixed review time", Float) = -1
        [HideInInspector] _LayeredMeadow ("Layered meadow", Float) = 0
        [HideInInspector] _GrasslandTrail ("Trail origin and presence", Vector) = (0, 0, 0, 0)
        [HideInInspector] _GrasslandAlphaToMask ("Alpha to coverage", Float) = 0
        [HideInInspector] _MeadowLeafTint ("Meadow leaf tint", Vector) = (1, 1, 1, 1)
        [HideInInspector] _SwardCurtains ("Parallel sward boards", Float) = 0
        [HideInInspector] _SwardNear ("Near boards dissolve between these camera distances (m)", Vector) = (0, 0, 0, 0)
        [HideInInspector] _GrasslandWind ("Wind: world XZ direction, bend per metre squared, gust speed", Vector) = (0.59, -0.81, 0.24, 1.0)
        [NoScaleOffset] _MeadowTussocks ("Meadow tussocks", 2D) = "white" {}
        [NoScaleOffset] _MeadowClumps ("Meadow clumps", 2D) = "white" {}
        [NoScaleOffset] _MeadowFarCanopy ("Meadow far canopy", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            AlphaToMask [_GrasslandAlphaToMask]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            // The PC renderer is Forward+. Without this keyword URP takes the sun strength from per-object
            // light data that Forward+ does not fill, so the sun can come out as zero in some runs (TD-023).
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_local _ GRASSLAND_TUSSOCKS
            #pragma multi_compile_local_fragment _ GRASSLAND_COVERAGE_MASK
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            #include "RegionGrasslandHabitat.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _GrasslandContinuous;
                float _GrasslandColonies;
                float4 _GrasslandOrigin;
                float _ReviewPhase;
                float _LayeredMeadow;
                float4 _GrasslandTrail;
                float4 _MeadowLeafTint;
                float _SwardCurtains;
                float4 _SwardNear;
                float4 _GrasslandWind;
            CBUFFER_END

            // Sideways bend of a grass vertex rise metres above its root, in object space. Gust bands roll along the wind and a
            // finer flutter differs per plant. The root stays put; the bend grows with the square of the rise like a bent stem.
            // Far grass stays still so the distant canopy does not shimmer.
            float3 GrasslandWindBend(float3 rootWS, float rise, float eyeDistance)
            {
                if (rise <= 0.0 || _GrasslandWind.z <= 0.0) return 0.0;
                float2 dir = _GrasslandWind.xy * rsqrt(max(1e-4, dot(_GrasslandWind.xy, _GrasslandWind.xy)));
                float t = (_ReviewPhase < 0 ? _Time.y : _ReviewPhase) * _GrasslandWind.w;
                float along = dot(rootWS.xz, dir);
                float across = dot(rootWS.xz, float2(-dir.y, dir.x));
                float gust = 0.5 + 0.5 * sin(along * 0.085 - t * 1.35 + sin(across * 0.031) * 2.2);
                gust *= gust;
                float flutter = sin(t * 2.9 + dot(rootWS.xz, float2(0.73, 1.21))) * 0.62
                    + sin(t * 4.7 + rootWS.x * 1.37 - rootWS.z * 0.91) * 0.38;
                float bend = _GrasslandWind.z * rise * rise * (0.30 + 0.70 * gust + 0.22 * flutter);
                bend *= 1.0 - smoothstep(110.0, 220.0, eyeDistance);
                return TransformWorldToObjectDir(float3(dir.x, 0.0, dir.y), false) * bend;
            }
            #if defined(GRASSLAND_TUSSOCKS)
            TEXTURE2D(_MeadowTussocks);
            SAMPLER(sampler_MeadowTussocks);
            TEXTURE2D(_MeadowClumps);
            SAMPLER(sampler_MeadowClumps);
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 rootAndLayer : TEXCOORD0;
                #if defined(GRASSLAND_TUSSOCKS)
                float3 normalOS : NORMAL;
                float3 tussock : TEXCOORD1; // atlas UV and geometry kind: blades, side, crown, or canopy
                #endif
                half4 plant : COLOR; // growth, variation, terrain sun, dry stem
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 leaf : TEXCOORD1;
                #if defined(GRASSLAND_TUSSOCKS)
                float4 atlasAndFade : TEXCOORD2;
                half4 crown : TEXCOORD3; // lighting normal and geometry kind
                #endif
            };

            #if defined(GRASSLAND_TUSSOCKS)
            float2 GrasslandMetres(float3 positionWS)
            {
                return positionWS.xz * float2(1.0, -1.0) + _GrasslandOrigin.xy;
            }

            float GrasslandCanopyReach(float eyeDistance)
            {
                return smoothstep(48.0, 92.0, eyeDistance) * (1.0 - smoothstep(320.0, 458.0, eyeDistance));
            }

            float MeadowRibbonWeight(float eyeDistance)
            {
                return smoothstep(19.0, 25.0, eyeDistance) * (1.0 - smoothstep(36.0, 44.0, eyeDistance));
            }

            static const float CanopyLiftScale = 0.42;
            static const half SideRidgeWeightScale = 0.40h;

            float GrasslandCanopyLiftFraction(float eyeDistance)
            {
                float overlap = smoothstep(45.0, 75.0, eyeDistance) * (1.0 - smoothstep(115.0, 175.0, eyeDistance));
                return 1.0 - 0.55 * overlap;
            }

            Varyings VertColony(Attributes input, float3 rootWS, float eyeDistance)
            {
                float2 metres = GrasslandMetres(rootWS);
                float3 groundNormal = TransformObjectToWorldNormal(input.normalOS);
                float3 stand = GrasslandColony(metres, rootWS.y, GrasslandTerrainSlope(groundNormal), input.plant.r);
                float reach = GrasslandCanopyReach(eyeDistance);
                float land = input.plant.g;
                if (_GrasslandTrail.z > 0.5)
                    land *= 1.0 - GrasslandTrailWear(metres - _GrasslandTrail.xy);
                float lift = CanopyLiftScale * GrasslandColonyHeight(stand.x) * reach * land;
                lift *= GrasslandCanopyLiftFraction(eyeDistance);
                Varyings o;
                o.positionWS = rootWS + float3(0, lift - 0.03, 0);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.atlasAndFade = float4(metres, reach * land, eyeDistance);
                o.crown = half4(GrasslandColonyNormal(groundNormal, stand, 0.72 * reach * land), input.tussock.z);
                o.leaf = half4(stand.x, 0.0h, 0.0h, input.plant.b);
                return o;
            }

            Varyings VertWideCurtain(Attributes input, float3 root, float3 offset, float3 rootWS, float eyeDistance, float layer)
            {
                float reach = lerp(0.90, 1.0, input.plant.g);
                float fade = 1.0;
                if (layer > 2.5)
                {
                    fade = smoothstep(82.0, 125.0, eyeDistance) * (1.0 - smoothstep(320.0 * reach, 456.0 * reach, eyeDistance));
                }
                else if (layer > 0.5)
                {
                    fade = 1.0 - smoothstep(25.0 * reach, 35.0 * reach, eyeDistance);
                    if (_LayeredMeadow>.5) fade *= smoothstep(9,24,eyeDistance);
                }
                else
                {
                    fade = smoothstep(20.0, 32.0, eyeDistance) * (1.0 - smoothstep(108.0 * reach, 146.0 * reach, eyeDistance));
                }
                // Near-parallel sward boards stay up to the eye (TD-032). Dissolving them into the 3D blades darkened the near meadow
                // by a third: a raised alpha cutoff keeps only the photo's dark root band, and shrunk boards leave the turf bare.
                float3 groundNormal = normalize(TransformObjectToWorldNormal(input.normalOS));
                float2 metres = GrasslandMetres(rootWS);
                float3 stand = GrasslandColony(metres, rootWS.y, GrasslandTerrainSlope(groundNormal), input.plant.a);
                if (layer > 2.5 && eyeDistance > 125.0)
                {
                    // A small lift keeps a soft fringe on the ridge; a larger one showed each card's top as a sawtooth.
                    float viewSlope = abs(dot(_WorldSpaceCameraPos - rootWS, groundNormal)) / max(1.0, eyeDistance);
                    float ridgeProfile = smoothstep(125.0, 195.0, eyeDistance) * (1.0 - smoothstep(0.055, 0.20, viewSlope));
                    offset.y += max(0.0, offset.y) * ridgeProfile * 0.15;
                }
                if (layer < 2.5 && _SwardCurtains < 0.5)
                {
                    // Seen from well above (the 38 m overview), the middle boards show their faces as a scale pattern. Thin them to
                    // their dense core there (a higher alpha cutoff). Only beyond 25 m: near the eye the same cut leaves the dense
                    // root band of each board as a log on the ground.
                    float viewDown = (_WorldSpaceCameraPos.y - rootWS.y) / max(1.0, eyeDistance);
                    fade *= lerp(1.0, 0.55, smoothstep(0.30, 0.60, viewDown) * smoothstep(25.0, 45.0, eyeDistance));
                }

                float scale = fade > 0.01 ? lerp(0.86, 1.0, fade) : 0.0;
                if (_LayeredMeadow>.5)
                {
                    // Keep a cover layer in the gap between the short grass and
                    // the canopy. Break up the skyline with the existing colony field.
                    float vigor=saturate(.64*stand.x+.36*input.plant.g);
                    if(layer<2.5)
                        scale=pow(saturate(fade),.61)*lerp(.62,.9,smoothstep(11,44,eyeDistance));
                    offset.y=offset.y*lerp(.56,1.06,vigor)-.09;
                }
                Varyings o;
                o.positionWS = TransformObjectToWorld(root + offset * scale);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.atlasAndFade = float4(input.tussock.xy, fade, eyeDistance);
                half3 lightNormal = normalize(lerp(groundNormal, half3(0.0h, 1.0h, 0.0h), 0.28h));
                o.crown = half4(lightNormal, input.tussock.z);
                o.leaf = half4(input.plant.r, input.plant.g, input.plant.b, stand.x);
                return o;
            }
            #endif

            // 掘って地面が無くなった所（RegionDigSite）。値は掘った縁までの距離（-1〜1 m を 0〜1 に）。掘れる場所が無ければ rect.w は 0
            TEXTURE2D(_RegionDigMask);
            SAMPLER(sampler_RegionDigMask);
            float4 _RegionDigMaskRect;

            bool GrasslandDugAway(float3 rootWS, float margin)
            {
                if (_RegionDigMaskRect.w < 0.5) return false;
                float2 uv = float2(rootWS.x - _RegionDigMaskRect.x, _RegionDigMaskRect.y - rootWS.z) * _RegionDigMaskRect.z;
                if (any(uv < 0.0) || any(uv > 1.0)) return false;
                return SAMPLE_TEXTURE2D_LOD(_RegionDigMask, sampler_RegionDigMask, uv, 0).r < 0.5 + 0.5 * margin;
            }

            Varyings Vert(Attributes input)
            {
                float3 root = input.rootAndLayer.xyz;
                float3 offset = input.positionOS.xyz - root;
                float3 rootWS = TransformObjectToWorld(root);
                // 幅のある草の束は、穴の上へ張り出さないように縁から離す。細い葉は縁まで残す
                float digMargin = 0.05;
                #if defined(GRASSLAND_TUSSOCKS)
                if (input.tussock.z > 0.2) digMargin = 0.9;
                #endif
                if (GrasslandDugAway(rootWS, digMargin))
                {
                    // 1 点につぶして描かない（根が同じ頂点は同じ答えになるので、葉が伸びて残らない）
                    Varyings gone = (Varyings)0;
                    gone.positionCS = float4(0.0, 0.0, -10.0, 1.0);
                    return gone;
                }
                #if defined(GRASSLAND_TUSSOCKS)
                bool looseBlade = input.tussock.z < 0.2;
                #else
                bool looseBlade = true;
                #endif
                // 細い葉は 1 つの根から数十 cm 離れて生えるので、葉そのものの位置でも調べる（穴の上に浮いて残らない）。
                // 高い所ほど余白を広げるので、根元が消えて先だけ残ることはない。NaN の頂点を持つ三角形は描かれない
                if (looseBlade && GrasslandDugAway(TransformObjectToWorld(input.positionOS.xyz), min(0.95, 0.12 + max(0.0, offset.y))))
                {
                    Varyings cut = (Varyings)0;
                    cut.positionCS = asfloat(0x7fc00000u).xxxx;
                    return cut;
                }
                float eyeDistance = distance(rootWS, _WorldSpaceCameraPos);
                offset += GrasslandWindBend(rootWS, offset.y, eyeDistance);
                float layer = input.rootAndLayer.w;
                float2 band = layer > 1.5 ? float2(8.0, 16.0) : layer > 0.5 ? float2(18.0, 33.0) : float2(38.0, 86.0);
                float reach = lerp(0.74, 1.0, input.plant.g);
                if (_GrasslandContinuous > 0.5)
                {
                    band = layer > 2.5 ? float2(155.0, 301.0) : layer > 1.5 ? float2(13.0, 22.0)
                        : layer > 0.5 ? float2(23.0, 42.0) : float2(67.0, 124.0);
                    reach = lerp(0.84, 1.0, input.plant.g);
                }
                half fade = 1.0h - smoothstep(band.x * reach, band.y * reach, eyeDistance);
                // Close to the camera the fine leaves carry the canopy, while the wider silhouettes take over farther up the slope.
                if (layer < 0.5) fade *= lerp(0.53h, 1.0h, smoothstep(8.0, 24.0, eyeDistance));
                if (layer > 2.5) fade *= smoothstep(40.0, 94.0, eyeDistance);
                Varyings o;
                #if defined(GRASSLAND_TUSSOCKS)
                if (input.tussock.z > 2.5) return VertColony(input, rootWS, eyeDistance);
                if (input.tussock.z > 1.55 && input.tussock.z < 1.85)
                    return VertWideCurtain(input, root, offset, rootWS, eyeDistance, layer);
                bool understory = input.tussock.z > 2.125;
                bool inclined = input.tussock.z > 2.375;
                band = layer > 2.5 ? float2(315.0, 463.0) : layer > 1.5 ? float2(13.0, 23.5)
                    : layer > 0.5 ? float2(16.0, 29.5) : float2(112.0, 176.0);
                bool distantTips = _GrasslandColonies > 0.5 && layer > 2.5;
                bool colonyTips = _GrasslandColonies > 0.5 && (layer < 0.5 || distantTips);
                if (colonyTips && layer < 0.5) band = float2(62.0, 142.0);
                reach = lerp(0.9, 1.0, input.plant.g);
                fade = 1.0h - smoothstep(band.x * reach, band.y * reach, eyeDistance);
                if (layer < 0.5) fade *= smoothstep(8.0, 24.0, eyeDistance);
                bool meadowRibbon = input.tussock.z == 0.25;
                bool body = input.tussock.z == 1.46875;
                if (body)
                    fade = smoothstep(5.5, 9.5, eyeDistance) * (1.0 - smoothstep(35.0, 44.0, eyeDistance));
                else if (meadowRibbon)
                    fade = MeadowRibbonWeight(eyeDistance);
                else if (input.tussock.z == 2.0625)
                    fade *= 1.0 - 0.58 * MeadowRibbonWeight(eyeDistance);
                else if (input.tussock.z == 1.4375)
                {
                    // Reuse the two side projections beyond the ribbon band.
                    float profileWeight = smoothstep(28.0, 44.0, eyeDistance) * (1.0 - smoothstep(90.0, 122.0, eyeDistance));
                    offset.y += max(0.0, offset.y) * 0.92 * profileWeight * lerp(0.60, 1.32, input.plant.g);
                    float stretch = smoothstep(35.0, 55.0, eyeDistance) * (1.0 - smoothstep(92.0, 124.0, eyeDistance));
                    float tip = smoothstep(0.17, 0.72, frac(input.tussock.y * 4.0));
                    offset.y += 0.39 * stretch * tip * lerp(0.66, 1.16, input.plant.g);
                    offset.xz *= 1.0 + 0.14 * stretch;
                }
                if (layer > 2.5) fade *= understory ? smoothstep(47.0, 110.0, eyeDistance)
                    : distantTips ? smoothstep(38.0, 108.0, eyeDistance) : smoothstep(54.0, 119.0, eyeDistance);
                half amount = colonyTips ? smoothstep(28.0, 61.0, eyeDistance) : 0.0h;
                half overlook = 0.0h;
                if (colonyTips && layer < 0.5 && !understory && input.tussock.z > 1.5)
                {
                    float viewDown = (_WorldSpaceCameraPos.y - rootWS.y) / max(1.0, eyeDistance);
                    overlook = smoothstep(0.15, 0.42, viewDown) * smoothstep(13.0, 32.0, eyeDistance);
                }
                half shadeGrowth = input.plant.r;
                float3 groupNormal = float3(0, 1, 0);
                float crownLift = 0.0;
                half ridgeProfile = 0.0h;
                [branch]
                if (amount > 0.0h || overlook > 0.0h)
                {
                    float3 groundNormal = distantTips ? TransformObjectToWorldNormal(input.normalOS) : float3(0, 1, 0);
                    float2 slope = GrasslandTerrainSlope(groundNormal);
                    float3 stand = GrasslandColony(GrasslandMetres(rootWS), rootWS.y, slope, input.plant.a);
                    half growth = stand.x;
                    shadeGrowth = growth;
                    if (overlook > 0.0h)
                    {
                        // The high crowns overlap along the same contours that set the height of the lower grass.
                        float2 tangent = float2(stand.z, stand.y);
                        tangent *= rsqrt(max(0.0004, dot(tangent, tangent)));
                        offset.xz += tangent * dot(offset.xz, tangent) * overlook * lerp(0.38, 0.82, growth);
                    }
                    // Tips remain more numerous and stand taller in the thick part of the same colony.
                    if (!understory)
                        fade *= lerp(1.0h, lerp(distantTips ? 0.72h : 0.52h, 1.0h, growth), amount);
                    float2 groundOffset = offset.xz * float2(1.0, -1.0);
                    float rootPlane = dot(slope, groundOffset);
                    float tipsHeight = distantTips ? lerp(0.54, 1.68, growth) : lerp(0.79, 1.18, growth);
                    float rise = offset.y - rootPlane;
                    offset.y = rootPlane + rise * lerp(1.0, tipsHeight, amount);
                    if (distantTips)
                    {
                        // Continue the canopy's local shade across the wide card while its height stays fixed at the root.
                        shadeGrowth = saturate(growth + clamp(dot(stand.yz, groundOffset), -0.16, 0.16));
                        groupNormal = GrasslandColonyNormal(groundNormal, stand, 0.65);
                        float support = CanopyLiftScale * GrasslandCanopyReach(eyeDistance)
                            * smoothstep(0.78, 0.97, groundNormal.y);
                        float canopyHeight = support * GrasslandColonyHeight(growth);
                        if (eyeDistance > 125.0)
                        {
                            float viewSlope = abs(dot(_WorldSpaceCameraPos - rootWS, groundNormal)) / eyeDistance;
                            ridgeProfile = smoothstep(125.0, 194.0, eyeDistance) * (1.0 - smoothstep(0.055, 0.185, viewSlope));
                        }
                        if (understory)
                        {
                            float liftFraction = inclined ? GrasslandCanopyLiftFraction(eyeDistance) : 1.0;
                            crownLift = canopyHeight * liftFraction;
                            float crownSlope = clamp(support * (2.14 * growth) * dot(stand.yz, groundOffset), -0.22, 0.22);
                            // Both inclined crowns start at the lower canopy; its growth field sets their exposed height.
                            float height = 0.55 * (offset.y - rootPlane);
                            if (inclined)
                            {
                                float exposedRise = canopyHeight * (1.0 - liftFraction) * smoothstep(0.06, 0.78, rise);
                                height = rise * lerp(0.82, 1.36, growth) + exposedRise;
                                height *= 1.0 - 0.30 * ridgeProfile * smoothstep(0.30, 0.92, rise);
                            }
                            offset.y = rootPlane + height + crownSlope;
                        }
                        else
                        {
                            // Keep the side projection rooted and expose the tips above the lower crown.
                            float stem = smoothstep(0.0, 0.44, offset.y - rootPlane);
                            offset.y += stem * (canopyHeight + lerp(0.28, 0.76, growth) * amount);
                            // The standing projections carry the seed heads when seen along the slope.
                            // Grow them in the same patches as the lower cover, with their bases fixed.
                            float tallPatch = smoothstep(0.31, 0.76, growth);
                            float extraRise = max(0.0, offset.y - rootPlane) * tallPatch * lerp(0.62, 1.02, input.plant.g);
                            offset.y += ridgeProfile * min(2.30, extraRise);
                        }
                    }
                }
                o.atlasAndFade = float4(input.tussock.xy, fade, eyeDistance);
                float2 radial = offset.xz / max(0.10, length(offset.xz) + max(0.0, offset.y) * 0.38);
                half3 cardNormal = half3(radial.x, 0.86h, radial.y);
                // Side records use 1.0; keep their grazing-view weight below the next projection kind.
                half projection = input.tussock.z;
                if (distantTips && !understory)
                    projection += SideRidgeWeightScale * ridgeProfile;
                o.crown = half4(lerp(cardNormal, groupNormal, amount * (distantTips ? 0.88h : 0.44h)), projection);
                if (input.tussock.z > 0.5)
                {
                    // Leave the card's height intact as its silhouette thins at the LOD boundary.
                    float scale = fade > 0.004 ? lerp(0.70, 1.0, fade) : 0.0;
                    o.positionWS = TransformObjectToWorld(root + offset * scale);
                    o.positionWS.y += crownLift;
                    o.positionCS = TransformWorldToHClip(o.positionWS);
                    half lightingAmount = max(amount, 0.52h * overlook);
                    o.leaf = half4(lerp(input.plant.r, shadeGrowth, lightingAmount), input.plant.g, lightingAmount, input.plant.b);
                    return o;
                }
                #endif
                o.positionWS = TransformObjectToWorld(root + offset * fade);
                o.positionCS = TransformWorldToHClip(o.positionWS);

                half3 leaf = lerp(half3(0.44h, 0.43h, 0.31h), half3(0.30h, 0.39h, 0.23h), input.plant.r);
                leaf *= lerp(0.74h, 1.20h, input.plant.g);
                leaf = lerp(leaf, half3(0.57h, 0.51h, 0.34h), input.plant.a);
                // The leaves shade their bases. The clustered shadow is visible even at a low camera angle.
                leaf *= lerp(0.59h, 1.03h, smoothstep(0.0h, layer > 1.5 ? 0.12h : 0.22h, offset.y));
                half3 distant = lerp(half3(0.41h, 0.42h, 0.31h), half3(0.32h, 0.38h, 0.25h), input.plant.r);
                leaf = lerp(leaf, distant, smoothstep(25.0, 79.0, eyeDistance));
                if (_GrasslandContinuous > 0.5)
                {
                    half3 crown = GrasslandCrownColor(input.plant.r);
                    #if defined(GRASSLAND_TUSSOCKS)
                    crown = lerp(half3(0.47h, 0.45h, 0.29h), half3(0.29h, 0.40h, 0.22h), input.plant.r);
                    #endif
                    half3 dryStem = half3(0.57h, 0.50h, 0.32h);
                    bool basal = layer > 1.5 && layer < 2.5;
                    half shade = smoothstep(0.0h, basal ? 0.14h : 0.33h, offset.y);
                    half3 tips = lerp(crown, dryStem, input.plant.a) * lerp(0.76h, 1.19h, input.plant.g);
                    leaf = tips * lerp(0.48h, 1.08h, shade);
                    if (basal) leaf *= half3(0.91h, 0.85h, 0.78h);
                    leaf = lerp(leaf, crown * (0.91h + 0.14h * input.plant.g), smoothstep(54.0, 205.0, eyeDistance));
                }
                #if defined(GRASSLAND_TUSSOCKS)
                if (meadowRibbon)
                    leaf *= lerp(0.88h, 1.30h, smoothstep(0.12, 0.64, offset.y * fade));
                #endif
                half3 leafLinear = RegionDisplayToLinear(leaf);
                // Near sward blades (packages) add 3D depth over the boards next to the eye only (gone by 1.33 x _SwardNear.y), in the
                // boards' lit olive instead of the accent blades' dark bases, which sank the near meadow by a third.
                bool swardBlade = _SwardCurtains > 0.5 && _SwardNear.y > 0.0 && layer > 2.125 && layer < 2.375;
                float swardBladeFade = swardBlade ? 1.0 - smoothstep(_SwardNear.y, _SwardNear.y * 1.33, eyeDistance) : 1.0;
                if (swardBlade && _GrasslandColonies < 0.5)
                {
                    o.positionWS = TransformObjectToWorld(root + offset * (fade * swardBladeFade));
                    o.positionCS = TransformWorldToHClip(o.positionWS);
                }
                if (_GrasslandColonies > 0.5)
                {
                    // Align close 3D accent blades with the calibrated dry-olive meadow curtain palette.
                    half hNorm = saturate(offset.y * 1.45h);
                    if (swardBlade) hNorm = lerp(0.35h, 1.0h, hNorm);
                    half3 bladeBase = RegionDisplayToLinear(half3(0.15h, 0.21h, 0.09h));
                    half3 bladeMid = RegionDisplayToLinear(half3(0.29h, 0.39h, 0.16h));
                    half3 bladeTip = RegionDisplayToLinear(half3(0.42h, 0.49h, 0.21h));
                    half3 headCol = RegionDisplayToLinear(half3(0.60h, 0.54h, 0.27h));
                    half3 cBlade = hNorm < 0.45h
                        ? lerp(bladeBase, bladeMid, hNorm / 0.45h)
                        : lerp(bladeMid, bladeTip, (hNorm - 0.45h) / 0.55h);
                    // Blades on poor ground (low growth) dry toward straw, as on the curtains.
                    cBlade *= lerp(half3(1.20h, 1.00h, 0.68h), half3(1.0h, 1.0h, 1.0h), smoothstep(0.18h, 0.58h, input.plant.r));
                    cBlade = lerp(cBlade, headCol, input.plant.a * smoothstep(0.25h, 0.75h, hNorm));
                    cBlade *= lerp(0.84h, 1.14h, input.plant.g);
                    leafLinear = cBlade * lerp(swardBlade ? 0.84h : 0.56h, 1.04h, smoothstep(0.05h, 0.70h, hNorm));
                    if (layer > 1.5 && layer < 2.5)
                    {
                        float accentFade = (1.0 - smoothstep(10.0, 16.5, eyeDistance)) * swardBladeFade;
                        float s = accentFade > 0.01 ? lerp(0.55, 1.0, accentFade) : 0.0;
                        o.positionWS = TransformObjectToWorld(root + offset * s);
                        o.positionCS = TransformWorldToHClip(o.positionWS);
                    }
                }
                o.leaf = half4(leafLinear, input.plant.b);
                return o;
            }

            half4 GrasslandOutput(half3 color, float3 positionWS, half alpha)
            {
                #if defined(GRASSLAND_COVERAGE_MASK)
                return half4(1.0h, 0.0h, 1.0h, alpha);
                #else
                return RegionOutput(RegionApplyAir(color, positionWS), alpha);
                #endif
            }

            #if defined(GRASSLAND_TUSSOCKS)
            half4 ShadeColony(Varyings i)
            {
                float2 metres = i.atlasAndFade.xy;
                half growth = i.leaf.r;
                half3 farCanopy = SampleMeadowFarCanopy(metres, growth);
                half3 macroWave = RegionDisplayToLinear(GrasslandColonyColor(growth)) * 0.62h * GrasslandColonyGrain(metres, growth);
                half3 albedo = lerp(farCanopy, macroWave, 0.24h);
                half coverage = i.atlasAndFade.z;
                if (_GrasslandTrail.z > 0.5)
                    coverage *= 1.0h - GrasslandTrailWear(metres - _GrasslandTrail.xy);
                // Fade with stable holes in the cover so the cutoff never draws a ring around the viewer.
                half edge = lerp(0.08h, 0.88h, GrasslandNoise(metres * 0.79 + float2(-7.0, 11.0)));
                clip(coverage - edge);
                half alpha = saturate(0.52h + (coverage - edge) * 6.0h);
                Light sun = GetMainLight();
                [branch]
                if (i.atlasAndFade.w < 72.0)
                    sun.shadowAttenuation = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS));
                half3 normal = normalize(i.crown.xyz);
                half terrainSun = (RegionShadowsEnabled() && i.atlasAndFade.w < 120.0)
                    ? RegionSunVisibility(i.positionWS, normal, 0.25) : i.leaf.a;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(i.positionWS);
                half direct = GrasslandColonyDiffuse(saturate(dot(normal, sun.direction)),
                    GrasslandColonyTransmission(growth, sun.direction.y));
                half3 viewDir = SafeNormalize(_WorldSpaceCameraPos - i.positionWS);
                half backScatter = pow(saturate(dot(viewDir, -normalize(sun.direction + normal * 0.35h))), 3.0h) * 0.16h * sunlit;
                half3 sssTint = half3(1.22h, 1.32h, 0.58h);
                half occ = GrasslandColonyOcclusion(growth);
                half3 ambient = RegionIndirectDiffuse(normal, sun.direction, sunlit, 1.0h) * RegionMultiBounceAO(occ, albedo);
                half3 color = albedo * (sun.color * sunlit * direct + ambient) + albedo * sssTint * sun.color * backScatter;
                return GrasslandOutput(color, i.positionWS, alpha);
            }

            half4 ShadeWideCurtain(Varyings i)
            {
                half4 photo = SAMPLE_TEXTURE2D(_MeadowClumps, sampler_MeadowClumps, i.atlasAndFade.xy);
                if (_GrasslandTrail.z > 0.5)
                {
                    float2 trailOff = GrasslandMetres(i.positionWS) - _GrasslandTrail.xy;
                    [branch]
                    if (abs(trailOff.x) < 25.0 && abs(trailOff.y) < 18.0)
                        photo.a *= 1.0h - GrasslandTrailWear(trailOff);
                }
                // Far boards (and package sward boards) fade their blades over the last part of the tile (wider toward the tips),
                // so the straight cut of the atlas tile never shows as a card edge or as a tooth on the ridge. Near accepted boards
                // keep their full ends: tapering them thins the even overlap that hides them.
                half endThin = max(_SwardCurtains, smoothstep(60.0h, 110.0h, i.atlasAndFade.w));
                half tileU = frac(i.atlasAndFade.x * 2.0);
                half tileRow = frac(i.atlasAndFade.y * 2.0);
                photo.a *= lerp(1.0h, smoothstep(0.015h, lerp(0.10h, 0.28h, tileRow), min(tileU, 1.0h - tileU)), endThin);
                half cutoff = lerp(0.96h, 0.34h, i.atlasAndFade.z);
                half edge = max(fwidth(photo.a), 0.12h);
                clip(photo.a - cutoff);
                half alpha = saturate(0.38h + (photo.a - cutoff) / edge);

                Light sun = GetMainLight();
                [branch]
                if (i.atlasAndFade.w < 58.0)
                    sun.shadowAttenuation = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));

                half tileV = frac(i.atlasAndFade.y * 2.0h);
                half growth = i.leaf.r;
                half variation = i.leaf.g;
                half standWave = i.leaf.a;
                half3 normal = normalize(i.crown.xyz);
                half wave = lerp(growth, standWave, smoothstep(14.0, 54.0, i.atlasAndFade.w));
                half3 texLinear = CalibrateMeadowOlive(RegionToLinear(photo.rgb) * 1.06h, tileV);
                float viewDown = (_WorldSpaceCameraPos.y - i.positionWS.y) / max(1.0, i.atlasAndFade.w);
                half overlookFactor = smoothstep(0.14, 0.36, viewDown) * smoothstep(10.0, 26.0, i.atlasAndFade.w);
                half distLift = smoothstep(22.0, 78.0, i.atlasAndFade.w);
                half rootLift = lerp(0.24h, 0.90h, max(overlookFactor, distLift));
                // Sward boards face the eye more often than turned ones, so their dark root band would line up into hedge courses.
                if (_SwardCurtains > 0.5) rootLift = max(rootLift, 0.62h);
                half3 canopyRef = CalibrateMeadowOlive(half3(0.044h, 0.070h, 0.009h), 0.50h);
                texLinear = lerp(texLinear, max(texLinear, canopyRef), (1.0h - smoothstep(0.0h, 0.62h, tileV)) * rootLift);

                // Summer mixed meadow (2026-12-09): about seven tenths green, the dry tint only on the poorest ground.
                half3 patchTint = lerp(half3(1.12h, 1.01h, 0.80h), half3(0.80h, 1.06h, 0.78h), smoothstep(0.10h, 0.62h, wave))
                    * lerp(0.92h, 1.08h, variation) * lerp(0.84h, 1.16h, standWave);
                half3 leafTint = _MeadowLeafTint.w > 0.5h ? _MeadowLeafTint.rgb : half3(1.0h, 1.0h, 1.0h);
                half3 albedo = texLinear * patchTint * leafTint;

                half terrainSun = (RegionShadowsEnabled() && i.atlasAndFade.w < 120.0)
                    ? RegionSunVisibility(i.positionWS, normal, 0.25) : i.leaf.b;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(i.positionWS);
                half facing = saturate(dot(normal, sun.direction) * 0.78h + 0.22h);
                half ao = lerp(lerp(0.84h, 0.98h, overlookFactor), 1.06h, smoothstep(0.06h, 0.56h, tileV));
                ao = lerp(ao, 0.98h, distLift) * lerp(0.82h, 1.0h, ssao.indirectAmbientOcclusion);
                half3 viewDir = SafeNormalize(_WorldSpaceCameraPos - i.positionWS);
                half sss = pow(saturate(dot(viewDir, -normalize(sun.direction + normal * 0.35h))), 2.8h)
                    * smoothstep(0.20h, 0.85h, tileV) * 0.32h;
                half3 sssTint = half3(1.22h, 1.32h, 0.58h);

                half3 ambient = RegionIndirectDiffuse(normal, sun.direction, sunlit, 1.0h) * RegionMultiBounceAO(saturate(ao), albedo);
                half3 directLight = sun.color * sunlit * (facing * lerp(lerp(0.88h, 0.98h, overlookFactor), 1.08h, tileV));
                half3 color = albedo * (directLight + ambient) + albedo * sssTint * sun.color * (sunlit * sss);
                return GrasslandOutput(color, i.positionWS, alpha);
            }

            half4 ShadeTussock(Varyings i)
            {
                bool understory = i.crown.w > 2.125h;
                bool inclined = i.crown.w > 2.375h;
                if (understory && _GrasslandTrail.z > 0.5)
                    clip(0.5h - GrasslandTrailWear(GrasslandMetres(i.positionWS) - _GrasslandTrail.xy));
                bool body = i.crown.w == 1.46875h;
                half profileShare = 0.0h;
                half4 photo;
                if (body)
                    photo = SAMPLE_TEXTURE2D(_MeadowClumps, sampler_MeadowClumps, i.atlasAndFade.xy);
                else if (i.crown.w == 1.4375h)
                {
                    profileShare = smoothstep(30.0, 51.0, i.atlasAndFade.w) * (1.0 - smoothstep(104.0, 127.0, i.atlasAndFade.w));
                    float2 uv4 = 4.0 * i.atlasAndFade.xy;
                    float2 uv = 0.5 * (float2(floor(uv4.x), step(0.62h, i.leaf.g)) + frac(uv4));
                    if (profileShare >= 1.0h)
                        photo = SAMPLE_TEXTURE2D(_MeadowClumps, sampler_MeadowClumps, uv);
                    else
                    {
                        photo = SAMPLE_TEXTURE2D(_MeadowTussocks, sampler_MeadowTussocks, i.atlasAndFade.xy);
                        if (profileShare > 0.0h)
                            photo = lerp(photo, SAMPLE_TEXTURE2D(_MeadowClumps, sampler_MeadowClumps, uv), profileShare);
                    }
                }
                else
                    photo = SAMPLE_TEXTURE2D(_MeadowTussocks, sampler_MeadowTussocks, i.atlasAndFade.xy);
                if (_GrasslandTrail.z > 0.5 && (body || profileShare > 0.0h))
                {
                    half wear = GrasslandTrailWear(GrasslandMetres(i.positionWS) - _GrasslandTrail.xy);
                    photo.a *= 1.0h - wear;
                }
                half cutoff = lerp(1.0h, understory ? 0.22h : 0.34h, i.atlasAndFade.z);
                half edge = max(fwidth(photo.a), 0.13h);
                clip(photo.a - cutoff);
                half alpha = saturate(0.35h + (photo.a - cutoff) / edge);
                Light sun = GetMainLight();
                [branch]
                if (i.atlasAndFade.w < 55.0)
                    sun.shadowAttenuation = MainLightRealtimeShadow(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                half3 albedo = RegionToLinear(photo.rgb);
                half luma = dot(albedo, half3(0.2126h, 0.7152h, 0.0722h));
                half3 tint = lerp(half3(1.12h, 0.97h, 0.63h), half3(0.84h, 1.07h, 0.64h), i.leaf.r);
                albedo = lerp(albedo, luma * tint, 0.40h) * lerp(1.03h, 1.32h, i.leaf.g);
                float2 frameUv = frac(i.atlasAndFade.xy * (body ? 2.0 : 4.0));
                half height = i.crown.w > 1.5 ? saturate(1.31 - 2.1 * length(frameUv - 0.5))
                    : saturate((frameUv.y - 0.11) * 2.1);
                half3 normal = normalize(i.crown.xyz);
                if (inclined)
                {
                    height = lerp(height, saturate((frameUv.y - 0.10) * 1.20), 0.55h);
                }
                half terrainSun = (RegionShadowsEnabled() && i.atlasAndFade.w < 120.0)
                    ? RegionSunVisibility(i.positionWS, normal, 0.25) : i.leaf.a;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(i.positionWS);
                half facing = saturate(dot(normal, sun.direction));
                half direct = (0.22h + 0.82h * facing) * lerp(0.68h, 1.12h, height);
                half3 ambientNormal = half3(0, 1, 0);
                half occlusion = lerp(0.58h, 1.03h, height);
                if (i.leaf.b > 0.0h)
                {
                    half growth = i.leaf.r;
                    // Keep a little contrast on projected leaves as their lighting approaches the lower canopy.
                    half blend = 0.82h * i.leaf.b * smoothstep(56.0, 136.0, i.atlasAndFade.w);
                    if (understory) blend = max(blend, 0.46h * i.leaf.b);
                    if (inclined)
                    {
                        // Use the lower canopy's light at transparent edges without changing coverage.
                        half edgeShade = 1.0h - smoothstep(0.02h, 0.30h, photo.a - cutoff);
                        blend = max(blend, (0.46h + 0.41h * edgeShade) * i.leaf.b);
                    }
                    half detail = lerp(lerp(0.72h, 1.15h, height), 0.90h * lerp(0.92h, 1.16h, height), blend);
                    half3 colony = RegionDisplayToLinear(GrasslandColonyColor(growth)) * detail;
                    albedo = lerp(albedo, colony, lerp(0.84h * i.leaf.b, 1.0h, blend));

                    half filtered = GrasslandColonyTransmission(growth, sun.direction.y);
                    half exposedTips = 0.67h * smoothstep(0.40h, 0.98h, height);
                    direct *= lerp(1.0h, lerp(filtered, 1.0h, exposedTips), i.leaf.b);
                    // Keep the silhouette and let subpixel tips settle into the same light as the lower canopy.
                    direct = lerp(direct, GrasslandColonyDiffuse(facing, filtered), blend);
                    ambientNormal = normalize(lerp(ambientNormal, normal, blend));
                    occlusion = lerp(occlusion, GrasslandColonyOcclusion(growth), blend);
                }
                if (i.crown.w > 1.0h && i.crown.w < 1.40625h)
                {
                    half seedHead = saturate((i.crown.w - 1.0h) / SideRidgeWeightScale) * smoothstep(0.48h, 0.72h, frameUv.y);
                    albedo *= lerp(1.0h, half3(1.33h, 1.19h, 0.95h), seedHead);
                    occlusion = lerp(occlusion, 1.0h, 0.42h * seedHead);
                }
                if (_GrasslandColonies > 0.5)
                {
                    // Photographic base cover and exposed leaf tips share the same meadow palette.
                    half toneHeight = body ? lerp(0.48h, 1.0h, height) : height * (understory ? 0.31h : 0.74h);
                    albedo *= MeadowLeafTone(i.atlasAndFade.w, toneHeight);
                }
                // The bake already contains the darker leaf mass inside the tuft. Limit the broad face's diffuse response.
                direct *= lerp(1.0h, lerp(0.60h, 0.75h, height), body ? 1.0h : 0.70h * profileShare);
                occlusion *= lerp(0.84h, 1.0h, ssao.indirectAmbientOcclusion);
                half3 viewDir = SafeNormalize(_WorldSpaceCameraPos - i.positionWS);
                half sss = pow(saturate(dot(viewDir, -normalize(sun.direction + ambientNormal * 0.35h))), 3.0h) * height * 0.28h;
                half3 sssTint = half3(1.22h, 1.32h, 0.58h);
                half3 ambient = RegionIndirectDiffuse(ambientNormal, sun.direction, sunlit, 1.0h)
                    * RegionMultiBounceAO(saturate(occlusion), albedo);
                half3 color = albedo * (sun.color * sunlit * direct + ambient) + albedo * sssTint * sun.color * (sunlit * sss);
                return GrasslandOutput(color, i.positionWS, alpha);
            }
            #endif

            half4 Frag(Varyings i) : SV_Target
            {
                #if defined(GRASSLAND_TUSSOCKS)
                [branch]
                if (i.crown.w > 2.5) return ShadeColony(i);
                [branch]
                if (i.crown.w > 1.55 && i.crown.w < 1.85) return ShadeWideCurtain(i);
                [branch]
                if (i.crown.w > 0.5) return ShadeTussock(i);
                #endif
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor ssao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(i.positionWS, half3(0, 1, 0), 0.25) : i.leaf.a;
                half sunlit = min(sun.shadowAttenuation, terrainSun) * RegionCloudShadow(i.positionWS);
                half direct = 0.29h + 0.60h * saturate(sun.direction.y);
                if (_GrasslandContinuous > 0.5)
                {
                    // Light both sides of the curved ribbons, with the diffuse response of leaves rather than a flat tint.
                    float3 face = cross(ddx(i.positionWS), ddy(i.positionWS));
                    half facing = saturate(abs(dot(face, sun.direction)) * rsqrt(max(1e-12, dot(face, face))));
                    direct *= lerp(0.54h, 1.10h, facing);
                }
                half3 viewDir = SafeNormalize(_WorldSpaceCameraPos - i.positionWS);
                half transmission = 0.30h * pow(saturate(dot(viewDir, -sun.direction)), 3.0h);
                half3 sssTint = half3(1.22h, 1.32h, 0.58h);
                half3 ambient = RegionIndirectDiffuse(half3(0, 1, 0), sun.direction, sunlit, 1.0h)
                    * RegionMultiBounceAO(lerp(0.82h, 1.0h, ssao.indirectAmbientOcclusion), i.leaf.rgb);
                half3 color = i.leaf.rgb * (sun.color * sunlit * direct + ambient)
                    + i.leaf.rgb * sssTint * sun.color * (sunlit * transmission);
                return GrasslandOutput(color, i.positionWS, 1.0h);
            }
            ENDHLSL
        }
    }
}
