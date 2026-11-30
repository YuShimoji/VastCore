Shader "Vastcore/Weather/Volume"
{
    Properties
    {
        _Shape ("Shape", Float) = 0
        _Extinction ("Extinction per metre", Float) = 0.002
        _VolumeSteps ("Steps", Float) = 32
        _SunlitColor ("Sunlit", Color) = (1,1,1,1)
        _ShadeColor ("Shade", Color) = (0.45,0.55,0.65,1)
        _AerialHaze ("Aerial Haze", Color) = (0.65,0.72,0.77,1)
        [HideInInspector] _ValleyFilaments ("Valley fog filaments", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-50" "RenderType"="Transparent" "DisableBatching"="True" }
        ZWrite Off
        ZTest LEqual
        Cull Front
        Blend One OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE3D(_CloudShapeTex);
            SAMPLER(sampler_CloudShapeTex);
            TEXTURE3D(_CloudDetailTex);
            SAMPLER(sampler_CloudDetailTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _SunlitColor;
                float4 _ShadeColor;
                float4 _AerialHaze;
                float4 _VolumeDetail;
                float4 _VolumeScale;
                float3 _WeatherSun;
                float _Shape;
                float _Extinction;
                float _VolumeSteps;
                float _HazeExtinction;
                float _Flash;
                float _WeatherSeed;
                float _ValleyFilaments;
                float _UseCloudNoiseTex;
                float _WeatherTime;
                float _CloudHDR;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            struct Fragment
            {
                half4 color : SV_Target;
                float depth : SV_Depth;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                return output;
            }

            float WeatherNoise(float3 position)
            {
                float3 cell = floor(position);
                float3 blend = frac(position);
                blend = blend * blend * (3.0 - 2.0 * blend);
                float3 increments = float3(0.1031, 0.11369, 0.13787);
                float4 corners = (dot(cell, increments) + float4(0.0, increments.x, increments.y, increments.x + increments.y)) * 5.3983;
                float4 upper = frac(corners + increments.z * 5.3983);
                corners = frac(corners);
                corners = frac(corners * (corners + 33.33) * (corners + 0.17));
                upper = frac(upper * (upper + 33.33) * (upper + 0.17));
                float4 values = lerp(corners, upper, blend.z);
                float2 rows = lerp(values.xz, values.yw, blend.x);
                return lerp(rows.x, rows.y, blend.y);
            }

            float Ellipsoid(float3 p, float3 center, float3 radius)
            {
                return length((p - center) / radius) - 1.0;
            }

            float SmoothMin(float a, float b, float k)
            {
                float h = saturate(0.5 + 0.5 * (b - a) / max(k, 1e-4));
                return lerp(b, a, h) - k * h * (1.0 - h);
            }

            float CloudRemap(float v, float lo1, float hi1, float lo2, float hi2)
            {
                float t = saturate((v - lo1) / max(hi1 - lo1, 1e-5));
                return lerp(lo2, hi2, t);
            }

            float HenyeyGreenstein(float cosTheta, float g)
            {
                float g2 = g * g;
                float denom = max(1.0 + g2 - 2.0 * g * cosTheta, 0.001);
                return (1.0 - g2) / (4.0 * 3.14159265 * pow(denom, 1.5));
            }

            float DualLobePhase(float cosTheta)
            {
                float f = HenyeyGreenstein(cosTheta, 0.74);
                float b = HenyeyGreenstein(cosTheta, -0.26);
                return lerp(b, f, 0.76) * 3.4;
            }

            float TowerEnvelope(float3 p)
            {
                float baseCollar = Ellipsoid(p, float3(-0.04, -0.60, 0.0), float3(0.86, 0.25, 0.80));
                float lowerBody = Ellipsoid(p, float3(-0.10, -0.34, 0.04), float3(0.76, 0.36, 0.74));
                float midCore = Ellipsoid(p, float3(-0.01, 0.04, -0.02), float3(0.64, 0.44, 0.65));
                float leftTurret = Ellipsoid(p, float3(-0.46, -0.18, 0.14), float3(0.42, 0.34, 0.44));
                float rightTurret = Ellipsoid(p, float3(0.42, -0.22, -0.14), float3(0.44, 0.32, 0.44));
                float frontLeftShoulder = Ellipsoid(p, float3(-0.30, 0.26, -0.22), float3(0.40, 0.34, 0.38));
                float backRightShoulder = Ellipsoid(p, float3(0.22, 0.30, 0.22), float3(0.42, 0.33, 0.40));
                float midLeftBulge = Ellipsoid(p, float3(-0.42, 0.06, -0.06), float3(0.36, 0.30, 0.38));
                float upperCrown = Ellipsoid(p, float3(0.10, 0.48, -0.04), float3(0.56, 0.30, 0.56));
                float overshoot = Ellipsoid(p, float3(0.06, 0.72, -0.03), float3(0.34, 0.22, 0.34));

                float s = SmoothMin(baseCollar, lowerBody, 0.16);
                s = SmoothMin(s, midCore, 0.18);
                s = SmoothMin(s, leftTurret, 0.15);
                s = SmoothMin(s, rightTurret, 0.15);
                s = SmoothMin(s, frontLeftShoulder, 0.15);
                s = SmoothMin(s, backRightShoulder, 0.15);
                s = SmoothMin(s, midLeftBulge, 0.13);
                s = SmoothMin(s, upperCrown, 0.16);
                s = SmoothMin(s, overshoot, 0.12);

                float flatBase = (-p.y - 0.80) * 4.2;
                return max(s - 0.05, flatBase);
            }

            float AnvilEnvelope(float3 p)
            {
                float upwindCore = Ellipsoid(p, float3(-0.34, -0.08, 0.0), float3(0.54, 0.64, 0.72));
                float midCanopy = Ellipsoid(p, float3(0.12, 0.14, -0.02), float3(0.72, 0.42, 0.72));
                float downwindShelf = Ellipsoid(p, float3(0.52, 0.22, 0.04), float3(0.46, 0.24, 0.54));
                float s = SmoothMin(upwindCore, midCanopy, 0.24);
                s = SmoothMin(s, downwindShelf, 0.22);
                float ceiling = (p.y - 0.66) * 2.4;
                return max(s - 0.03, ceiling);
            }

            float CumulusFieldEnvelope(float3 p)
            {
                float c0 = Ellipsoid(p, float3(-0.52, -0.22, 0.10), float3(0.36, 0.44, 0.48));
                float c1 = Ellipsoid(p, float3(-0.08, 0.02, -0.06), float3(0.42, 0.64, 0.52));
                float c2 = Ellipsoid(p, float3(0.44, -0.18, 0.12), float3(0.34, 0.46, 0.48));
                float c3 = Ellipsoid(p, float3(-0.22, 0.24, 0.06), float3(0.26, 0.42, 0.34));
                float c4 = Ellipsoid(p, float3(0.22, 0.14, -0.08), float3(0.24, 0.36, 0.32));
                float s = SmoothMin(c0, c1, 0.11);
                s = SmoothMin(s, c2, 0.11);
                s = SmoothMin(s, c3, 0.10);
                s = SmoothMin(s, c4, 0.10);
                return max(s - 0.03, (-p.y - 0.66) * 4.5);
            }

            float CumulonimbusSuperEnvelope(float3 p, out float pileusMask)
            {
                // 1. Grounded flat condensation base & flanking inflow step
                float baseCenter = Ellipsoid(p, float3(-0.12, -0.62, 0.0), float3(0.46, 0.24, 0.56));
                float baseLeft = Ellipsoid(p, float3(-0.46, -0.66, -0.14), float3(0.30, 0.18, 0.34));
                float baseRight = Ellipsoid(p, float3(0.16, -0.64, 0.10), float3(0.28, 0.18, 0.34));

                // 2. Cascading foreground sunlit congestus turrets climbing diagonally into the main tower
                float fgStep1 = Ellipsoid(p, float3(-0.46, -0.44, -0.18), float3(0.26, 0.25, 0.30));
                float fgStep2 = Ellipsoid(p, float3(-0.34, -0.22, -0.22), float3(0.25, 0.27, 0.28));
                float fgStep3 = Ellipsoid(p, float3(-0.22, 0.04, -0.20), float3(0.24, 0.28, 0.28));

                // 3. Colossal central convective column & deep leeward wall
                float mainShaft = Ellipsoid(p, float3(-0.08, -0.06, 0.02), float3(0.32, 0.56, 0.46));
                float leeWall = Ellipsoid(p, float3(0.14, -0.18, 0.14), float3(0.27, 0.42, 0.38));
                float upperCrown = Ellipsoid(p, float3(-0.06, 0.34, -0.02), float3(0.30, 0.26, 0.38));

                // 4. Sweeping asymmetrical anvil canopy flaring out of the upper crown toward +X
                float upwindShoulder = Ellipsoid(p, float3(-0.30, 0.34, -0.06), float3(0.26, 0.18, 0.34));
                float midCanopy = Ellipsoid(p, float3(0.16, 0.42, 0.02), float3(0.48, 0.19, 0.46));
                float downwindTail = Ellipsoid(p, float3(0.58, 0.45, 0.05), float3(0.36, 0.14, 0.36));

                // 5. Boiling overshooting dome & tight subtle pileus veil hugging the summit
                float overshoot = Ellipsoid(p, float3(-0.10, 0.62, -0.04), float3(0.22, 0.17, 0.26));
                float pileus = Ellipsoid(p, float3(-0.10, 0.72, -0.04), float3(0.24, 0.024, 0.26));

                float s = SmoothMin(baseCenter, baseLeft, 0.14);
                s = SmoothMin(s, baseRight, 0.14);
                s = SmoothMin(s, fgStep1, 0.13);
                s = SmoothMin(s, fgStep2, 0.14);
                s = SmoothMin(s, fgStep3, 0.14);
                s = SmoothMin(s, mainShaft, 0.16);
                s = SmoothMin(s, leeWall, 0.15);
                s = SmoothMin(s, upperCrown, 0.16);
                s = SmoothMin(s, upwindShoulder, 0.14);
                s = SmoothMin(s, midCanopy, 0.17);
                s = SmoothMin(s, downwindTail, 0.16);
                s = SmoothMin(s, overshoot, 0.11);

                pileusMask = 1.0 - smoothstep(-0.015, 0.10, pileus);
                s = SmoothMin(s, pileus, 0.025);

                float flatBase = (-p.y - 0.80) * 4.8;
                return max(s - 0.03, flatBase);
            }

            float CloudMacroAndCoord(float3 p, int shape, out float3 shapeCoord, out float3 detailCoord, out float edgeBias, out float anvilTail)
            {
                float3 seedShift = _WeatherSeed * float3(0.071, 0.113, 0.043);
                float3 noiseSpace = p * _VolumeDetail.xyz * 0.5 + seedShift;
                float flow = _VolumeDetail.w;
                float envelope = 1.0;
                edgeBias = 1.0;
                anvilTail = 0.0;

                if (shape == 9)
                {
                    float pileusMask;
                    envelope = CumulonimbusSuperEnvelope(p, pileusMask);
                    float height01 = saturate(p.y * 0.5 + 0.5);
                    float2 radial = normalize(p.xz + float2(1e-4, 1e-4));
                    float topSpread = smoothstep(0.45, 0.90, height01);
                    float anvilZone = smoothstep(0.56, 0.74, height01) * smoothstep(-0.18, 0.35, p.x);
                    anvilTail = anvilZone * saturate((p.x + 0.15) * 1.1);

                    float3 coreShape = noiseSpace * 0.19;
                    coreShape.y -= flow * 0.14;
                    coreShape.xz -= radial * flow * 0.075 * topSpread;

                    float3 anvilShape = float3(noiseSpace.x * 0.085, noiseSpace.y * 0.32, noiseSpace.z * 0.17);
                    anvilShape.x -= flow * (0.20 + 0.14 * height01);

                    shapeCoord = lerp(coreShape, anvilShape, anvilZone);

                    float3 coreDetail = coreShape * 3.15 + float3(0.0, -flow * 0.28, 0.0);
                    float3 anvilDetail = float3(anvilShape.x * 0.65, anvilShape.y * 4.6, anvilShape.z * 2.8) - float3(flow * 0.36, 0.0, 0.0);
                    detailCoord = lerp(coreDetail, anvilDetail, anvilZone);

                    edgeBias = lerp(0.92, 1.38, smoothstep(0.08, 0.56, height01));
                    edgeBias = lerp(edgeBias, 0.68, anvilZone * 0.75);
                    edgeBias = lerp(edgeBias, 0.22, pileusMask);
                }
                else if (shape == 0)
                {
                    envelope = TowerEnvelope(p);
                    float height01 = saturate(p.y * 0.5 + 0.5);
                    float2 radial = normalize(p.xz + float2(1e-4, 1e-4));
                    float topSpread = smoothstep(0.28, 0.95, height01);
                    shapeCoord = noiseSpace * 0.20;
                    shapeCoord.y -= flow * 0.14;
                    shapeCoord.xz -= radial * flow * 0.07 * topSpread;
                    detailCoord = shapeCoord * 3.1 + float3(0.0, -flow * 0.28, 0.0);
                    edgeBias = lerp(0.75, 1.35, smoothstep(0.06, 0.58, height01));
                }
                else if (shape == 1)
                {
                    envelope = AnvilEnvelope(p);
                    float height01 = saturate(p.y * 0.5 + 0.5);
                    shapeCoord = float3(noiseSpace.x * 0.095, noiseSpace.y * 0.34, noiseSpace.z * 0.18);
                    shapeCoord.x -= flow * (0.18 + 0.14 * height01);
                    detailCoord = float3(shapeCoord.x * 1.45, shapeCoord.y * 4.2, shapeCoord.z * 3.4) - float3(flow * 0.36, 0.0, 0.0);
                    edgeBias = 1.25;
                    anvilTail = saturate(p.x * 0.5 + 0.5);
                }
                else if (shape == 8)
                {
                    envelope = CumulusFieldEnvelope(p);
                    shapeCoord = noiseSpace * 0.24;
                    shapeCoord.x -= flow * 0.10;
                    shapeCoord.y -= flow * 0.08;
                    detailCoord = shapeCoord * 3.0 + float3(-flow * 0.16, -flow * 0.18, 0.0);
                    edgeBias = 1.25;
                }
                else if (shape == 2)
                {
                    float along = p.x;
                    float3 q = p;
                    q.y += 0.07 * sin(26.0 * along) + 0.045 * sin(9.0 * along);
                    float theta = atan2(q.z, q.y);
                    float crossSection = 0.80 + 0.08 * cos(theta * 2.0 + along * 38.0 - flow);
                    envelope = length(q.zy / float2(crossSection, 0.82)) - 1.0;
                    envelope = max(envelope, (abs(along) - 0.97) * 9.0);
                    shapeCoord = float3(noiseSpace.x * 0.08, noiseSpace.y * 0.22, noiseSpace.z * 0.22);
                    shapeCoord.y += 0.16 * sin(theta * 2.0 + along * 48.0 - flow);
                    shapeCoord.z += 0.13 * cos(theta + along * 28.0 - flow);
                    detailCoord = shapeCoord * 2.8;
                    edgeBias = 1.25;
                }
                else if (shape == 3)
                {
                    float3 original = p;
                    float y = saturate(p.y * 0.5 + 0.5);
                    float3 q = p;
                    q.x -= (y - 0.43) * 0.86;
                    q.z -= y * 0.13;
                    float angle = atan2(q.z, q.x);
                    float radius = length(q.xz * float2(1.0, 1.15));
                    float lobes = 0.62 + 0.14 * cos(y * 5.2) + 0.10 * sin(y * 34.0 - angle * 2.0 - flow);
                    envelope = max(radius / lobes - 1.0, max((-q.y - 0.78) * 3.5, (q.y - 0.81) * 3.1));
                    envelope = SmoothMin(envelope, Ellipsoid(original, float3(-0.43, -0.76, 0.05), float3(0.40, 0.19, 0.44)), 0.12);
                    float sine, cosine;
                    sincos(flow + y * 1.17, sine, cosine);
                    float2 rotXZ = mul(float2x2(cosine, -sine, sine, cosine), noiseSpace.xz - seedShift.xz);
                    shapeCoord = float3(rotXZ.x, noiseSpace.y, rotXZ.y) * 0.20;
                    shapeCoord.y += 0.08 * sin(angle * 2.0 - y * 30.0 - flow);
                    detailCoord = shapeCoord * 2.9;
                    edgeBias = 1.30;
                }
                else if (shape == 6)
                {
                    float3 q = p;
                    q.y -= 0.18 * q.x + 0.08 * sin(q.x * 3.3);
                    envelope = Ellipsoid(q, float3(0, 0, 0), float3(0.95, 0.68, 0.82));
                    shapeCoord = float3(noiseSpace.x * 0.11, noiseSpace.y * 0.32, noiseSpace.z * 0.16);
                    shapeCoord.x -= flow * 0.22;
                    detailCoord = shapeCoord * 2.5 - float3(flow * 0.38, 0.0, 0.0);
                    edgeBias = 1.10;
                }
                else
                {
                    shapeCoord = noiseSpace * 0.18;
                    detailCoord = shapeCoord * 2.8;
                }

                return envelope;
            }

            float LegacyDensity(float3 p, int shape)
            {
                float3 noiseSpace = p * _VolumeDetail.xyz * 0.5 + _WeatherSeed * float3(0.071, 0.113, 0.043);
                float flow = _VolumeDetail.w;

                if (shape == 7)
                {
                    float bend = 0.16 * sin(p.z * 4.2 + 0.7) + 0.085 * sin(p.z * 9.0 - 1.2);
                    float edge = 1.0 - smoothstep(0.39, 0.94, abs(p.x - bend));
                    edge *= 1.0 - smoothstep(0.82, 1.0, max(abs(p.x), abs(p.z)));
                    float2 air = noiseSpace.xz + float2(flow * 0.41, -flow * 0.21);
                    float patch = WeatherNoise(float3(air.x * 0.34, 9.2, air.y * 0.43));
                    float wisp = WeatherNoise(float3(air.x * 0.79, 2.3 + p.y * 0.65, air.y * 0.87));
                    float height = p.y - (-0.24 + 0.32 * p.z + (patch - 0.5) * 0.12);
                    float lowLayer = exp(-max(0.0, height) * 4.8) * (0.30 + 0.36 * patch + 0.19 * wisp);
                    float crest = 0.39 + 0.25 * (patch - 0.5) + 0.19 * (wisp - 0.5);
                    float upperWisps = smoothstep(0.12, 0.28, height) *
                        (1.0 - smoothstep(crest, crest + 0.23, height));
                    upperWisps *= smoothstep(0.19, 0.80, patch * 0.62 + wisp * 0.38) * 0.37;
                    float floor = smoothstep(-1.0, -0.83, p.y);
                    float filament = 0;
                    float shelf = abs(p.x - bend);
                    float filamentHeight = crest + 0.25 + (wisp - 0.5) * 0.24;
                    if (_ValleyFilaments > 0.0 && shelf > 0.26 && abs(height - filamentHeight) < 0.22)
                    {
                        float streak = WeatherNoise(float3(air.x * 1.19 + air.y * 0.21 + wisp * 0.54, 6.5, air.y * 0.43));
                        float shoulder = smoothstep(0.26, 0.54, shelf) * (1.0 - smoothstep(0.67, 0.94, shelf));
                        float cap = 1.0 - smoothstep(0.015, 0.115, abs(height - filamentHeight - (streak - 0.5) * 0.14));
                        filament = shoulder * cap * smoothstep(0.43, 0.72, streak) * (0.66 * _ValleyFilaments);
                    }
                    return edge * floor * (lowLayer + upperWisps + filament);
                }

                if (shape == 4)
                {
                    float shore = 1.0 - smoothstep(0.34, 0.99, length(p.xz * float2(1.0, 1.10)));
                    float drift = WeatherNoise(float3(noiseSpace.x + flow * 0.35, 3.7, noiseSpace.z)) - 0.5;
                    float basin = WeatherNoise(float3(noiseSpace.x * 0.36, 1.8, noiseSpace.z * 0.43));
                    float lid = 1.0 - smoothstep(-0.26, 0.71, p.y - drift * 0.82);
                    return shore * lid * smoothstep(-1.0, -0.85, p.y) * (0.40 + basin * 0.71 + drift * 0.42);
                }

                if (shape == 5)
                {
                    float pockets = WeatherNoise(float3(noiseSpace.x * 0.42, 9.1 - flow * 0.3, noiseSpace.z * 0.55));
                    float taper = 1.0 + (p.y + 1.0) * 0.16;
                    float radial = length(p.xz * taper + float2((p.y + 1.0) * 0.12, p.y * 0.03)) + (pockets - 0.5) * 0.18;
                    float horizontal = 1.0 - smoothstep(0.18, 0.92, radial);
                    float threads = WeatherNoise(float3(noiseSpace.x * 3.2 + p.y * 0.45,
                        noiseSpace.y * 0.04 + flow * 2.2, noiseSpace.z * 2.6));
                    float fineThreads = WeatherNoise(float3(noiseSpace.x * 6.4 + p.y * 0.65,
                        noiseSpace.y * 0.06 + flow * 3.4, noiseSpace.z * 5.2));
                    float virga = smoothstep(-1.0, -0.78, p.y);
                    float topBlend = 1.0 - smoothstep(0.55, 1.0, p.y - (pockets - 0.5) * 0.28);
                    return horizontal * virga * topBlend *
                        (0.22 + 0.44 * threads + 0.26 * fineThreads + 0.34 * pockets);
                }

                return 0.0;
            }

            float CloudDensityCoarse(float3 p, int shape)
            {
                float3 shapeCoord, detailCoord;
                float edgeBias, anvilTail;
                float envelope = CloudMacroAndCoord(p, shape, shapeCoord, detailCoord, edgeBias, anvilTail);
                if (envelope > 0.36)
                    return 0.0;

                float macro = 0.5;
                if (_UseCloudNoiseTex > 0.5)
                {
                    float4 s = SAMPLE_TEXTURE3D_LOD(_CloudShapeTex, sampler_CloudShapeTex, shapeCoord, 0);
                    macro = s.r * 0.48 + s.g * 0.26 + s.b * 0.17 + s.a * 0.09;
                }
                else
                {
                    macro = WeatherNoise(shapeCoord * 6.0);
                }

                float height01 = saturate(p.y * 0.5 + 0.5);
                float baseFill = (shape == 0 || shape == 8 || shape == 9) ? lerp(0.22, 0.0, smoothstep(0.04, 0.25, height01)) : 0.0;
                float macroWidth = (shape == 2) ? 0.58 : (shape == 1 ? 0.68 : 0.72);
                float d = saturate((baseFill + (macro - 0.52) * macroWidth - envelope) * 6.8);
                float boxFade = saturate((1.0 - max(abs(p.x), max(abs(p.y), abs(p.z)))) * 12.0);
                return d * boxFade;
            }

            float CloudDensityDetailed(float3 p, int shape, out float envelopeOut)
            {
                float3 shapeCoord, detailCoord;
                float edgeBias, anvilTail;
                float envelope = CloudMacroAndCoord(p, shape, shapeCoord, detailCoord, edgeBias, anvilTail);
                envelopeOut = envelope;
                if (envelope > 0.36)
                    return 0.0;

                float macro = 0.5;
                float fineErode = 0.5;
                if (_UseCloudNoiseTex > 0.5)
                {
                    float4 dSamp = SAMPLE_TEXTURE3D_LOD(_CloudDetailTex, sampler_CloudDetailTex, detailCoord, 0);
                    float3 curlWarp = float3(dSamp.b - 0.5, dSamp.a - 0.5, (dSamp.b - dSamp.a) * 0.7) * 0.095;
                    float4 sSamp = SAMPLE_TEXTURE3D_LOD(_CloudShapeTex, sampler_CloudShapeTex, shapeCoord + curlWarp, 0);
                    macro = sSamp.r * 0.46 + sSamp.g * 0.26 + sSamp.b * 0.18 + sSamp.a * 0.10;
                    fineErode = dSamp.r * 0.55 + dSamp.g * 0.45;
                }
                else
                {
                    macro = WeatherNoise(shapeCoord * 6.0);
                    fineErode = WeatherNoise(detailCoord * 6.0 + 7.2);
                }

                float height01 = saturate(p.y * 0.5 + 0.5);
                float baseFill = (shape == 0 || shape == 8 || shape == 9) ? lerp(0.22, 0.0, smoothstep(0.04, 0.25, height01)) : 0.0;
                float macroWidth = (shape == 2) ? 0.58 : (shape == 1 ? 0.68 : 0.74);
                float macroDensity = saturate((baseFill + (macro - 0.52) * macroWidth - envelope) * 7.2);
                if (macroDensity <= 0.002)
                    return 0.0;

                float edgeFactor = (1.0 - saturate(macroDensity * 0.84)) * edgeBias;
                float anvilWisp = lerp(1.0, 0.58, anvilTail);
                float detailCut = (1.0 - fineErode) * 0.66 * edgeFactor * anvilWisp;
                float density = saturate(CloudRemap(macroDensity, detailCut, 1.0, 0.0, 1.0));
                density = lerp(density, density * lerp(0.68, 1.18, fineErode), anvilTail * 0.75);

                float innerMod = lerp(0.84, 1.24, macro * 0.62 + fineErode * 0.38);
                float boxFade = saturate((1.0 - max(abs(p.x), max(abs(p.y), abs(p.z)))) * 12.0);
                return density * boxFade * innerMod;
            }

            float2 IntersectBounds(float3 eye, float3 direction)
            {
                float3 safeDirection = lerp(-1.0, 1.0, step(0.0, direction)) * max(abs(direction), 0.00000001);
                float3 a = (-0.5 - eye) / safeDirection;
                float3 b = (0.5 - eye) / safeDirection;
                float3 nearPlane = min(a, b);
                float3 farPlane = max(a, b);
                return float2(max(0.0, max(nearPlane.x, max(nearPlane.y, nearPlane.z))),
                    min(farPlane.x, min(farPlane.y, farPlane.z)));
            }

            Fragment Frag(Varyings input)
            {
                float2 uv = input.positionCS.xy / _ScaledScreenParams.xy;
                float3 eye = GetCameraPositionWS();
                float3 direction = normalize(input.positionWS - eye);
                bool orthographic = unity_OrthoParams.w > 0.5;
                float3 forwardWS = GetViewForwardDir();
                if (orthographic)
                {
                    #if UNITY_REVERSED_Z
                        float nearDepth = 1.0;
                    #else
                        float nearDepth = UNITY_NEAR_CLIP_VALUE;
                    #endif
                    eye = ComputeWorldSpacePosition(uv, nearDepth, UNITY_MATRIX_I_VP);
                    direction = forwardWS;
                }

                float3 eyeOS = TransformWorldToObject(eye);
                float3 rayOS = mul((float3x3)GetWorldToObjectMatrix(), direction);
                float2 limits = IntersectBounds(eyeOS, rayOS);
                float eyeDirection = max(dot(direction, forwardWS), 0.0001);
                if (!orthographic)
                    limits.x = max(limits.x, _ProjectionParams.y / eyeDirection);
                clip(limits.y - limits.x - 0.00001);

                float rawDepth = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool sceneHit = rawDepth > 0.0000001;
                #else
                    bool sceneHit = rawDepth < 0.9999999;
                #endif
                if (sceneHit)
                {
                    float surfaceDistance = LinearEyeDepth(rawDepth, _ZBufferParams) / eyeDirection;
                    if (orthographic)
                    {
                        #if !UNITY_REVERSED_Z
                            rawDepth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, rawDepth);
                        #endif
                        float3 surface = ComputeWorldSpacePosition(uv, rawDepth, UNITY_MATRIX_I_VP);
                        surfaceDistance = dot(surface - eye, direction);
                    }
                    limits.y = min(limits.y, surfaceDistance);
                }
                clip(limits.y - limits.x - 0.00001);

                float4 entry = TransformWorldToHClip(eye + direction * limits.x);
                float entryDepth = entry.z / entry.w;
                #if !UNITY_REVERSED_Z
                    entryDepth = (entryDepth - UNITY_NEAR_CLIP_VALUE) / (1.0 - UNITY_NEAR_CLIP_VALUE);
                #endif

                int shape = (int)_Shape;
                int steps = (int)_VolumeSteps;
                if (shape == 5)
                    steps = min(steps, (limits.y - limits.x) < 320.0 ? 8 : 16);

                float totalDist = limits.y - limits.x;
                float stride = totalDist / steps;
                float2 px = floor(input.positionCS.xy);
                float3 h3 = frac(float3(px.xyx) * float3(0.1031, 0.1030, 0.0973));
                h3 += dot(h3, h3.yzx + 33.33);
                float dither = frac((h3.x + h3.y) * h3.z);
                float along = limits.x + stride * dither;

                float3 sunWS = normalize(_WeatherSun);
                float3 sunOSPerMeter = mul((float3x3)GetWorldToObjectMatrix(), sunWS);
                float3 upOSPerMeter = mul((float3x3)GetWorldToObjectMatrix(), float3(0, 1, 0));
                float cosTheta = dot(direction, sunWS);
                float forward = pow(saturate(cosTheta), 6.0);
                float hgPhase = DualLobePhase(cosTheta);

                bool isLegacyFogOrRain = (shape == 4 || shape == 5 || shape == 7);
                bool hdrMode = (_CloudHDR > 0.5);
                float minScale = max(_VolumeScale.w, 100.0);
                float lightRangeMeters = clamp(minScale * 0.48, 400.0, 6200.0);

                static const float LightFracs[8] = { 0.015, 0.042, 0.090, 0.160, 0.270, 0.420, 0.620, 0.880 };
                static const float LightWeights[8] = { 0.022, 0.036, 0.060, 0.090, 0.130, 0.175, 0.225, 0.280 };

                float transmittance = 1.0;
                float3 radiance = 0.0;

                [loop]
                for (int index = 0; index < steps; ++index)
                {
                    if (along >= limits.y || transmittance < 0.015)
                        break;

                    float3 p = 2.0 * (eyeOS + rayOS * along);
                    float3 sampleWS = eye + direction * along;

                    if (isLegacyFogOrRain)
                    {
                        float density = LegacyDensity(p, shape);
                        if (density <= 0.002)
                        {
                            along += stride;
                            continue;
                        }
                        float3 color = _ShadeColor.rgb;
                        if (shape == 7)
                        {
                            float height = saturate(p.y * 0.5 + 0.5);
                            float light = saturate(0.18 + height * 0.65 + forward * 0.23);
                            color = lerp(_ShadeColor.rgb, _SunlitColor.rgb, light);
                        }
                        else if (shape == 4)
                        {
                            float3 sunOSUnit = normalize(sunOSPerMeter);
                            float exposed = density - LegacyDensity(p + sunOSUnit * 0.15, shape);
                            float height = saturate(p.y * 0.5 + 0.5);
                            float light = saturate(0.28 + height * 0.43 + exposed * 1.25 - density * 0.12);
                            color = lerp(_ShadeColor.rgb, _SunlitColor.rgb, light);
                            color += _SunlitColor.rgb * (forward * 0.14 + _Flash * 0.25);
                        }
                        else if (shape == 5 && hdrMode)
                        {
                            float height = saturate(p.y * 0.5 + 0.5);
                            color = _ShadeColor.rgb * lerp(0.58, 0.88, height) + _SunlitColor.rgb * (forward * 0.14);
                        }
                        float air = exp(-along * _HazeExtinction);
                        color = lerp(_AerialHaze.rgb, color, air);
                        float opacity = 1.0 - exp(-density * _Extinction * stride);
                        radiance += transmittance * opacity * color;
                        transmittance *= 1.0 - opacity;
                        along += stride;
                        continue;
                    }

                    // Volumetric Cloud Raymarch with empty-space skipping
                    float envelope;
                    float density = CloudDensityDetailed(p, shape, envelope);
                    if (density <= 0.002)
                    {
                        along += (envelope > 0.52) ? stride * 1.25 : stride;
                        continue;
                    }

                    // 8-step world-space exponential light march along sun vector
                    float sunOpticalDepth = 0.0;
                    float nearSunDensity = density;
                    [unroll]
                    for (int l = 0; l < 8; ++l)
                    {
                        float distM = lightRangeMeters * LightFracs[l];
                        float3 lp = p + sunOSPerMeter * (2.0 * distM);
                        if (max(abs(lp.x), max(abs(lp.y), abs(lp.z))) < 1.02)
                        {
                            float dummyEnv;
                            float ld = (l < 1) ? CloudDensityDetailed(lp, shape, dummyEnv) : CloudDensityCoarse(lp, shape);
                            if (l == 0)
                                nearSunDensity = ld;
                            sunOpticalDepth += ld * _Extinction * (lightRangeMeters * LightWeights[l]) * 2.15;
                        }
                    }

                    // 2-tap upward canopy occlusion for heavy overhanging anvil & dark storm base
                    float up0 = CloudDensityCoarse(p + upOSPerMeter * (2.0 * 480.0), shape);
                    float up1 = CloudDensityCoarse(p + upOSPerMeter * (2.0 * 2200.0), shape);
                    float height01 = saturate(p.y * 0.5 + 0.5);

                    // Local directional slope relief (carves crisp highlights on sun-facing cauliflower bumps)
                    float microSlope = saturate((density - nearSunDensity) * 1.85 + 0.62);

                    // Balanced 3-octave multi-scattering + crisp Beer-Powder contrast
                    float sunScatter = 0.0;
                    float amp = 1.0;
                    float atten = 1.0;
                    float phaseScale = 1.0;
                    [unroll]
                    for (int oct = 0; oct < 3; ++oct)
                    {
                        float pTerm = lerp(1.0, hgPhase, phaseScale);
                        sunScatter += amp * exp(-sunOpticalDepth * atten) * pTerm;
                        amp *= 0.48;
                        atten *= 0.38;
                        phaseScale *= 0.36;
                    }

                    float powder = 1.0 - 0.68 * exp(-sunOpticalDepth * 2.2 - density * 3.0);
                    float baseDirectMask = (shape == 0 || shape == 8 || shape == 9)
                        ? lerp(0.10, 1.0, smoothstep(0.05, 0.30, height01))
                        : (shape == 1 ? lerp(0.22, 1.0, smoothstep(0.16, 0.50, height01)) : 1.0);
                    float directLight = sunScatter * powder * microSlope * baseDirectMask;

                    // Cool slate-indigo shadowed crevices vs bright sunlit ivory crests
                    float baseWeight = smoothstep(-0.02, 0.36, height01);
                    float skyOcclusion = exp(-(up0 * 1.15 + up1 * 1.65));
                    float3 baseShadowColor = _ShadeColor.rgb * lerp(0.24, 0.85, baseWeight);
                    float3 skyFillColor = lerp(_ShadeColor.rgb * 1.05, _AerialHaze.rgb * 0.92 + _ShadeColor.rgb * 0.32, 0.52);
                    float3 ambient = lerp(baseShadowColor, skyFillColor, baseWeight * (0.24 + 0.76 * skyOcclusion));

                    float directGain = hdrMode ? 2.65 : 1.38;
                    float3 directColor = _SunlitColor.rgb * (directGain * directLight);
                    float3 sampleColor = ambient + directColor;

                    if (_Flash > 0.001)
                    {
                        float coreDist = length(p - float3(-0.08, -0.20, 0.0));
                        float internalGlow = exp(-coreDist * 2.4) * (0.55 + 0.45 * density);
                        sampleColor += float3(0.70, 0.85, 1.0) * (_Flash * 2.4 * internalGlow);
                    }

                    if (!hdrMode)
                    {
                        float peak = max(sampleColor.r, max(sampleColor.g, sampleColor.b));
                        sampleColor /= (1.0 + 0.16 * peak);
                    }

                    // Height-dependent aerial perspective: preserves high-altitude tower contrast while blending horizon
                    float altFactor = hdrMode ? exp(-max(0.0, sampleWS.y) / 2600.0) : 1.0;
                    float air = exp(-along * _HazeExtinction * lerp(0.14, 1.0, altFactor));
                    sampleColor = lerp(_AerialHaze.rgb, sampleColor, air);

                    float sigmaT = max(density * _Extinction, 1e-6);
                    float stepTransmittance = exp(-sigmaT * stride);
                    float integ = 1.0 - stepTransmittance;
                    radiance += transmittance * integ * sampleColor;
                    transmittance *= stepTransmittance;

                    along += stride;
                }

                Fragment output;
                output.color = half4(radiance, 1.0 - transmittance);
                output.depth = saturate(entryDepth);
                return output;
            }
            ENDHLSL
        }
    }
}
