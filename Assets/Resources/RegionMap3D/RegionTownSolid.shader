Shader "RegionMap3D/RegionTownSolid"
{
    // 街の建物の箱と屋根、街の木。色は頂点の色（地図と同じ表示の色）。
    // 壁と屋根は ModernCity の CC0 の画像（煉瓦・コンクリート・石灰岩）を m 単位で貼り、
    // 窓（4 m の柱間・3 m の階）と屋根の葺き目を面の上の m から描く。光は植生と同じ太陽・空・霞の式
    Properties
    {
        [HideInInspector] _BaseColor ("Tint", Color) = (1,1,1,1)
        _BrickMap ("Brick (2.5 m)", 2D) = "grey" {}
        _ConcreteMap ("Concrete (1.1 m)", 2D) = "grey" {}
        _LimestoneMap ("Limestone (2.4 m)", 2D) = "grey" {}
        _LeafMap ("Leaves (WoodlandFoliage atlas)", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "RegionAtmosphere.hlsl"
            #include "RegionShadows.hlsl"
            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                float4 _BrickMap_ST, _ConcreteMap_ST, _LimestoneMap_ST, _LeafMap_ST;
            CBUFFER_END
            TEXTURE2D(_BrickMap); SAMPLER(sampler_BrickMap);
            TEXTURE2D(_ConcreteMap); SAMPLER(sampler_ConcreteMap);
            TEXTURE2D(_LimestoneMap); SAMPLER(sampler_LimestoneMap);
            TEXTURE2D(_LeafMap); SAMPLER(sampler_LeafMap);

            // 林の葉のカード（WoodlandFoliage.png、CC0 tree_small_02）の広葉の塊のうち、葉の詰んだ範囲（覆い 53%）
            half4 Leaf(float2 p)
            {
                float2 q = frac(p);
                float2 scale = float2(0.2, 0.175);
                return SAMPLE_TEXTURE2D_GRAD(_LeafMap, sampler_LeafMap, float2(0.66, 0.70) + q * scale, ddx(p) * scale, ddy(p) * scale);
            }

            // 面の種類（RegionTownSurface）と窓の並べ方（RegionTownWindows）
            #define KIND_FOLIAGE 0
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
                float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR;
                float2 uv : TEXCOORD0;       // 面の上の m（壁：横は壁の中心から・縦は床から。屋根：軒から）
                float4 surface : TEXCOORD1;  // 面の種類、床から軒までの高さ、窓の並べ方、壁の長さ
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half3 normalWS : TEXCOORD1; half3 color : TEXCOORD2;
                float2 uv : TEXCOORD3; nointerpolation float4 surface : TEXCOORD4;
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

            // 画像の色を、その画像の平均（いちばん小さい MIP）で割った明暗の揺らぎ
            #define DETAIL(tex, uv) (SAMPLE_TEXTURE2D(tex, sampler##tex, uv).rgb / max(SAMPLE_TEXTURE2D_LOD(tex, sampler##tex, uv, 12).rgb, 0.02))

            // 幅 w（0..1 の中の中央）の箱の、画素の幅 fw で滑らかにした覆い
            float Box(float x, float halfWidth, float fw)
            {
                return saturate((halfWidth - abs(x)) / max(fw, 1e-4) + 0.5);
            }

            // 窓の覆い（0..1）。遠くで柱間が数画素より細くなったら、窓の面積の割合へ溶かしてちらつかせない
            float Windows(float2 st, float len, float top, int pattern, out float frame)
            {
                frame = 0;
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
                float sharp = Box(cu, hu, fw.x) * Box(cv, hv, fw.y);
                float wide = Box(cu, hu + 0.06, fw.x) * Box(cv, hv + 0.05, fw.y);
                frame = (wide - sharp) * inside;
                float far = saturate(max(fw.x, fw.y) * 2.5 - 0.5);
                float average = 4.0 * hu * hv * saturate((rows - ground) / max(rows, 1.0));
                return lerp(sharp * inside, average * step(1.0, rows - ground + 0.01), far);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 normal = normalize(i.normalWS);
                int kind = (int)round(i.surface.x);
                float top = i.surface.y;
                int pattern = (int)round(i.surface.z);
                float len = i.surface.w;
                float2 st = i.uv;
                half3 vc = RegionDisplayToLinear(i.color * _BaseColor.rgb);
                half3 albedo = vc;
                half glass = 0;

                if (kind == KIND_FOLIAGE && i.color.g > i.color.r * 1.15)
                {
                    // 樹冠：葉の画像を 3 方向から 2 m で貼る。葉の間は樹冠の内の影で暗く、葉は画像の明暗（平均 0.22）
                    float3 w = i.positionWS / 2.0;
                    half3 nb = abs(normal);
                    nb /= nb.x + nb.y + nb.z;
                    half4 leaf = Leaf(w.zy) * nb.x + Leaf(w.xz) * nb.y + Leaf(w.xy) * nb.z;
                    half lum = dot(leaf.rgb, half3(0.3h, 0.59h, 0.11h)) / 0.22h;
                    albedo = vc * lerp(0.5h, 0.75h + 0.45h * lum, leaf.a);
                }
                else if (kind == KIND_HOUSE_BRICK || kind == KIND_BLOCK_BRICK)
                {
                    // 煉瓦は画像の色そのもの。頂点の色（灰色 0.7 前後）は明暗の揺らぎ
                    albedo = SAMPLE_TEXTURE2D(_BrickMap, sampler_BrickMap, st / float2(2.5, 1.25)).rgb * vc / 0.45;
                }
                else if (kind == KIND_BLOCK_CONCRETE || kind == KIND_FLAT_ROOF)
                {
                    float scale = kind == KIND_FLAT_ROOF ? 3.0 : 1.0;
                    albedo = vc * lerp(1.0, DETAIL(_ConcreteMap, st / (float2(1.1, 0.55) * scale)), 0.8);
                }
                else if (kind == KIND_BLOCK_LIMESTONE || kind == KIND_HOUSE_PLASTER)
                {
                    float strength = kind == KIND_HOUSE_PLASTER ? 0.45 : 0.9;
                    albedo = vc * lerp(1.0, DETAIL(_LimestoneMap, st / 2.4), strength);
                }
                else if (kind == KIND_SHED_METAL || kind == KIND_RIBBED_ROOF)
                {
                    // 波板：0.6 m ごとの縦の筋（遠くでは平均へ）
                    float x = st.x / 0.6;
                    float fw = fwidth(x);
                    float rib = 0.5 + 0.5 * cos(x * 6.2832);
                    albedo = vc * lerp(1.0, 0.86 + 0.2 * rib, saturate(1.5 - fw * 2.0));
                }
                else if (kind == KIND_PITCHED_ROOF)
                {
                    // 葺き目：0.33 m ごとの段の影と、段ごとにずれた板の明暗
                    float y = st.y / 0.33;
                    float fw = fwidth(y);
                    float row = floor(y);
                    float edge = 1.0 - 0.28 * saturate(1.0 - frac(y) / max(fw, 0.12));
                    float tab = frac(sin(dot(float2(floor(st.x / 0.9 + row * 0.5), row), float2(12.9898, 78.233))) * 43758.5453);
                    float detail = edge * (0.93 + 0.14 * tab);
                    albedo = vc * lerp(1.0, detail, saturate(1.5 - fw * 2.0));
                }

                if (kind >= KIND_HOUSE_PLASTER && kind <= KIND_BLOCK_LIMESTONE)
                {
                    float frame;
                    glass = Windows(st, len, top, pattern, frame);
                    // 窓枠は明るく、各階の床の帯（中層・事務所）は少し暗く、足もとの帯は暗く
                    albedo *= 1.0 + 0.25 * frame;
                    if (kind >= KIND_BLOCK_CONCRETE)
                    {
                        float fv = frac(st.y / 3.0);
                        float fw = fwidth(st.y / 3.0);
                        albedo *= 1.0 - 0.1 * Box(fv - 0.03, 0.03, fw) * saturate(1.5 - fw * 4.0);
                    }
                    albedo *= lerp(0.72, 1.0, saturate(st.y / 0.6 + 0.5));
                }

                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                AmbientOcclusionFactor occlusion = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                half terrainSun = RegionShadowsEnabled() ? RegionSunVisibility(i.positionWS, normal, 0.0) : 1.0h;
                half sunlit = min(sun.shadowAttenuation, terrainSun);
                half direct = sunlit * saturate(dot(normal, sun.direction));
                half3 tint = dot(_RegionShadowTint.rgb, 1.0) > 0.0 ? lerp(_RegionShadowTint.rgb, 1.0, sunlit) : 1.0;
                // 空の光は上向きの面ほど強く、壁には地面からの照り返しが届く
                half up = saturate(normal.y * 0.5h + 0.5h);
                half3 sky = SampleSH(normal) * (0.55h + 0.45h * up) * tint + (1.0h - up) * 0.8h * _RegionBounceColor.rgb;
                half3 color = albedo * (sun.color * direct + sky * occlusion.indirectAmbientOcclusion);

                if (glass > 0)
                {
                    // ガラス：暗い室内に、空の映り込み（斜めほど強い）
                    float3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                    half fresnel = 0.08h + 0.6h * pow(1.0h - saturate(dot(view, normal)), 4.0h);
                    half3 reflected = SampleSH(reflect(-view, normal)) * 0.9h;
                    half3 inside = half3(0.035h, 0.042h, 0.05h) * (sky + sun.color * direct * 0.4h);
                    color = lerp(color, inside + reflected * fresnel, glass);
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
