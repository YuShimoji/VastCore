using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.Voyage
{
    /// <summary>足音を決める床の種類。</summary>
    public enum ShipSurfaceKind
    {
        Metal,
        Grating,
        Wood,
        Rug,
        Tile,
    }

    /// <summary>床の当たり判定に付け、足音の種類を示す。</summary>
    public sealed class ShipSurface : MonoBehaviour
    {
        public ShipSurfaceKind Kind;
    }

    /// <summary>
    /// 船の材質。URP Lit の型（シーンに置いた材質）を複製し、色とコードで作った模様を当てる。
    /// 模様は 1 枚がおよそ 1〜2 m に当たるよう、メッシュの UV を「メートル」で付ける（ShipMeshBuilder）。
    /// </summary>
    public sealed class ShipMaterials
    {
        private readonly Material _template;
        private readonly Dictionary<string, Material> _cache = new Dictionary<string, Material>();
        private readonly Texture2D _plankAlbedo;
        private readonly Texture2D _plankNormal;

        public ShipMaterials(Material litTemplate, Texture2D plankAlbedo, Texture2D plankNormal)
        {
            _template = litTemplate;
            _plankAlbedo = plankAlbedo;
            _plankNormal = plankNormal;
        }

        public Material Get(string key)
        {
            Material m;
            if (_cache.TryGetValue(key, out m)) return m;
            m = Create(key);
            m.name = "Ship " + key;
            _cache[key] = m;
            return m;
        }

        private Material NewLit(Color color, float smooth, float metal)
        {
            Material m;
            if (_template != null) m = new Material(_template);
            else
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                m = new Material(lit != null ? lit : Shader.Find("Standard"));
            }
            m.SetColor("_BaseColor", color);
            m.color = color;
            m.SetFloat("_Smoothness", smooth);
            m.SetFloat("_Metallic", metal);
            m.SetTexture("_BaseMap", null);
            m.mainTexture = null;
            m.SetTexture("_BumpMap", null);
            m.DisableKeyword("_NORMALMAP");
            m.DisableKeyword("_EMISSION");
            return m;
        }

        private void SetMap(Material m, Texture2D albedo, float metersPerTile)
        {
            m.SetTexture("_BaseMap", albedo);
            m.mainTexture = albedo;
            Vector2 scale = Vector2.one / Mathf.Max(0.05f, metersPerTile);
            m.SetTextureScale("_BaseMap", scale);
            m.mainTextureScale = scale;
        }

        private Material Create(string key)
        {
            switch (key)
            {
                // コンテナの外板（波板の模様＋錆の筋）。色は同じ模様に掛ける
                case "container_rust": return Corrugated(new Color32(158, 74, 46, 255));
                case "container_blue": return Corrugated(new Color32(62, 96, 128, 255));
                case "container_green": return Corrugated(new Color32(74, 104, 78, 255));
                case "container_white": return Corrugated(new Color32(196, 196, 186, 255));
                case "container_ochre": return Corrugated(new Color32(186, 138, 58, 255));
                case "frame":
                {
                    Material m = NewLit(new Color32(52, 54, 56, 255), 0.35f, 0.75f);
                    SetMap(m, ShipTextures.Grime, 1.6f);
                    return m;
                }
                case "grating":
                {
                    Material m = NewLit(new Color32(112, 112, 106, 255), 0.45f, 0.8f);
                    SetMap(m, ShipTextures.Grating, 0.6f);
                    return m;
                }
                case "steel_floor":
                {
                    Material m = NewLit(new Color32(120, 122, 118, 255), 0.4f, 0.7f);
                    SetMap(m, ShipTextures.Diamond, 0.5f);
                    return m;
                }
                case "plank":
                case "plank_floor":
                {
                    Material m = NewLit(key == "plank" ? new Color32(214, 196, 170, 255) : new Color32(168, 140, 110, 255), 0.22f, 0f);
                    if (_plankAlbedo != null)
                    {
                        SetMap(m, _plankAlbedo, key == "plank" ? 2.2f : 1.6f);
                        if (_plankNormal != null)
                        {
                            m.SetTexture("_BumpMap", _plankNormal);
                            m.SetTextureScale("_BumpMap", m.GetTextureScale("_BaseMap"));
                            m.EnableKeyword("_NORMALMAP");
                        }
                    }
                    else SetMap(m, ShipTextures.Grime, 1.6f);
                    return m;
                }
                case "plywood":
                {
                    Material m = NewLit(new Color32(214, 194, 160, 255), 0.24f, 0f);
                    SetMap(m, ShipTextures.Plywood, 1.22f);
                    return m;
                }
                case "paint_cream":
                {
                    Material m = NewLit(new Color32(214, 206, 186, 255), 0.3f, 0.1f);
                    SetMap(m, ShipTextures.Grime, 2f);
                    return m;
                }
                case "paint_grey":
                {
                    Material m = NewLit(new Color32(128, 134, 138, 255), 0.32f, 0.25f);
                    SetMap(m, ShipTextures.Grime, 2f);
                    return m;
                }
                case "paint_teal":
                {
                    Material m = NewLit(new Color32(60, 112, 112, 255), 0.35f, 0.2f);
                    SetMap(m, ShipTextures.Grime, 2f);
                    return m;
                }
                case "tile":
                {
                    Material m = NewLit(new Color32(222, 226, 222, 255), 0.6f, 0f);
                    SetMap(m, ShipTextures.Tile, 0.6f);
                    return m;
                }
                case "rug_red": return Fabric(new Color32(150, 58, 44, 255), new Color32(214, 160, 82, 255));
                case "rug_blue": return Fabric(new Color32(40, 64, 96, 255), new Color32(196, 178, 140, 255));
                case "canvas":
                {
                    Material m = NewLit(new Color32(176, 164, 136, 255), 0.1f, 0f);
                    SetMap(m, ShipTextures.Canvas, 1.5f);
                    m.SetFloat("_Cull", 0f);
                    return m;
                }
                case "envelope":
                {
                    Material m = NewLit(new Color32(196, 186, 160, 255), 0.25f, 0f);
                    SetMap(m, ShipTextures.Canvas, 3f);
                    return m;
                }
                case "rubber": return NewLit(new Color32(30, 30, 32, 255), 0.25f, 0f);
                case "brass": return NewLit(new Color32(180, 140, 70, 255), 0.7f, 0.95f);
                case "chrome": return NewLit(new Color32(200, 204, 208, 255), 0.85f, 1f);
                case "robot_white": return NewLit(new Color32(226, 224, 216, 255), 0.55f, 0.1f);
                case "robot_orange": return NewLit(new Color32(222, 120, 40, 255), 0.5f, 0.15f);
                case "robot_dark": return NewLit(new Color32(48, 52, 58, 255), 0.5f, 0.4f);
                case "mattress": return NewLit(new Color32(210, 204, 190, 255), 0.1f, 0f);
                case "blanket_a": return Fabric(new Color32(120, 82, 62, 255), new Color32(190, 150, 96, 255));
                case "blanket_b": return Fabric(new Color32(70, 92, 84, 255), new Color32(170, 176, 150, 255));
                case "cushion": return NewLit(new Color32(160, 96, 60, 255), 0.1f, 0f);
                case "glass":
                {
                    Material m = NewLit(new Color(0.75f, 0.85f, 0.9f, 0.18f), 0.95f, 0f);
                    MakeTransparent(m);
                    return m;
                }
                case "frosted":
                {
                    Material m = NewLit(new Color(0.9f, 0.92f, 0.94f, 0.7f), 0.5f, 0f);
                    MakeTransparent(m);
                    return m;
                }
                case "water":
                {
                    Material m = NewLit(new Color(0.6f, 0.75f, 0.85f, 0.35f), 0.95f, 0f);
                    MakeTransparent(m);
                    return m;
                }
                case "lamp_warm": return Emissive(new Color32(255, 214, 150, 255), 2.2f);
                case "lamp_cool": return Emissive(new Color32(200, 230, 255, 255), 1.6f);
                case "screen_amber": return Emissive(new Color32(232, 170, 70, 255), 1.4f);
                case "screen_teal": return Emissive(new Color32(90, 210, 200, 255), 1.2f);
                case "screen_red": return Emissive(new Color32(240, 80, 60, 255), 1.5f);
                case "stove_glow": return Emissive(new Color32(255, 110, 40, 255), 2.5f);
                case "plant": return NewLit(new Color32(70, 116, 58, 255), 0.25f, 0f);
                case "soil": return NewLit(new Color32(70, 50, 36, 255), 0.05f, 0f);
                case "food_a": return NewLit(new Color32(214, 160, 70, 255), 0.4f, 0f);
                case "food_b": return NewLit(new Color32(170, 60, 40, 255), 0.45f, 0f);
                case "food_c": return NewLit(new Color32(120, 160, 70, 255), 0.35f, 0f);
                case "paper": return NewLit(new Color32(230, 224, 206, 255), 0.05f, 0f);
                default: return NewLit(new Color32(150, 150, 150, 255), 0.3f, 0.2f);
            }
        }

        private Material Corrugated(Color tint)
        {
            Material m = NewLit(tint, 0.3f, 0.35f);
            SetMap(m, ShipTextures.Corrugated, 1.2f);
            m.SetTexture("_BumpMap", ShipTextures.CorrugatedNormal);
            m.SetTextureScale("_BumpMap", m.GetTextureScale("_BaseMap"));
            m.SetFloat("_BumpScale", 1.4f);
            m.EnableKeyword("_NORMALMAP");
            return m;
        }

        private Material Fabric(Color a, Color b)
        {
            Material m = NewLit(Color.white, 0.05f, 0f);
            SetMap(m, ShipTextures.Stripes(a, b), 1.4f);
            return m;
        }

        private Material Emissive(Color color, float strength)
        {
            Material m = NewLit(color, 0.5f, 0f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", color * strength);
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            return m;
        }

        private static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_ZWrite", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
        }
    }

    /// <summary>コードで作る模様（波板・格子・合板・タイル・布）。一度だけ作って使い回す。</summary>
    public static class ShipTextures
    {
        private static Texture2D _corrugated, _corrugatedNormal, _grating, _diamond, _plywood, _tile, _canvas, _grime;
        private static readonly Dictionary<int, Texture2D> _stripes = new Dictionary<int, Texture2D>();

        private static Texture2D New(int w, int h, bool linear = false)
        {
            var t = new Texture2D(w, h, TextureFormat.RGBA32, true, linear);
            t.wrapMode = TextureWrapMode.Repeat;
            t.filterMode = FilterMode.Trilinear;
            t.anisoLevel = 4;
            return t;
        }

        private static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 1442695041;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        private static float Noise(float x, float y, int seed)
        {
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            float a = Hash(xi, yi, seed), b = Hash(xi + 1, yi, seed), c = Hash(xi, yi + 1, seed), d = Hash(xi + 1, yi + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        /// <summary>タイルとして繰り返せる雑音（周期 period）。</summary>
        private static float TileNoise(float u, float v, int period, int seed)
        {
            float x = u * period, y = v * period;
            int xi = Mathf.FloorToInt(x), yi = Mathf.FloorToInt(y);
            float fx = x - xi, fy = y - yi;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int x0 = ((xi % period) + period) % period, x1 = (x0 + 1) % period;
            int y0 = ((yi % period) + period) % period, y1 = (y0 + 1) % period;
            float a = Hash(x0, y0, seed), b = Hash(x1, y0, seed), c = Hash(x0, y1, seed), d = Hash(x1, y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        private static float Fbm(float u, float v, int basePeriod, int seed)
        {
            float sum = 0f, amp = 0.5f;
            int p = basePeriod;
            for (int o = 0; o < 4; o++)
            {
                sum += TileNoise(u, v, p, seed + o * 17) * amp;
                amp *= 0.5f;
                p *= 2;
            }
            return sum / 0.9375f;
        }

        /// <summary>波板: 横方向に 6 山（1 枚 = 1.2 m）。縦の錆の筋と汚れ。</summary>
        public static Texture2D Corrugated
        {
            get
            {
                if (_corrugated != null) return _corrugated;
                const int w = 256, h = 256;
                _corrugated = New(w, h);
                var px = new Color32[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float u = x / (float)w, v = y / (float)h;
                        float wave = Mathf.Cos(u * Mathf.PI * 2f * 6f);
                        float shade = 0.84f + wave * 0.09f;
                        float streak = Fbm(u * 1f, v * 0.25f, 8, 3);
                        float rust = Mathf.Clamp01((Fbm(u, v, 4, 11) - 0.55f) * 3f) * (0.6f + streak * 0.6f);
                        float dirt = 0.9f + (Fbm(u, v, 16, 5) - 0.5f) * 0.18f;
                        // 下ほど汚れる
                        dirt *= Mathf.Lerp(0.82f, 1f, Mathf.Clamp01(v * 1.6f));
                        float r = shade * dirt, g = shade * dirt, b = shade * dirt;
                        r = Mathf.Lerp(r, 0.55f, rust * 0.5f);
                        g = Mathf.Lerp(g, 0.32f, rust * 0.5f);
                        b = Mathf.Lerp(b, 0.2f, rust * 0.5f);
                        px[y * w + x] = new Color(r, g, b, 1f);
                    }
                _corrugated.SetPixels32(px);
                _corrugated.Apply(true);
                return _corrugated;
            }
        }

        public static Texture2D CorrugatedNormal
        {
            get
            {
                if (_corrugatedNormal != null) return _corrugatedNormal;
                const int w = 256, h = 4;
                _corrugatedNormal = New(w, h, true);
                var px = new Color[w * h];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        float u = x / (float)w;
                        // 高さ cos の傾き。法線の x 成分へ
                        float slope = -Mathf.Sin(u * Mathf.PI * 2f * 6f) * 0.6f;
                        Vector3 n = new Vector3(slope, 0f, 1f).normalized;
                        px[y * w + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                    }
                _corrugatedNormal.SetPixels(px);
                _corrugatedNormal.Apply(true);
                return _corrugatedNormal;
            }
        }

        public static Texture2D Grating
        {
            get
            {
                if (_grating != null) return _grating;
                const int s = 128;
                _grating = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float u = x / (float)s, v = y / (float)s;
                        float bx = Mathf.Abs(((u * 8f) % 1f) - 0.5f), by = Mathf.Abs(((v * 2f) % 1f) - 0.5f);
                        bool bar = bx > 0.38f || by > 0.44f;
                        float n = 0.85f + (TileNoise(u, v, 16, 2) - 0.5f) * 0.2f;
                        float c = bar ? 0.95f * n : 0.18f;
                        px[y * s + x] = new Color(c, c, c * 0.97f, 1f);
                    }
                _grating.SetPixels(px);
                _grating.Apply(true);
                return _grating;
            }
        }

        public static Texture2D Diamond
        {
            get
            {
                if (_diamond != null) return _diamond;
                const int s = 128;
                _diamond = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float u = x / (float)s * 6f, v = y / (float)s * 6f;
                        float cu = u - Mathf.Floor(u) - 0.5f, cv = v - Mathf.Floor(v) - 0.5f;
                        bool odd = ((Mathf.FloorToInt(u) + Mathf.FloorToInt(v)) & 1) == 0;
                        float a = odd ? cu + cv : cu - cv;
                        float bump = Mathf.Abs(a) < 0.12f && Mathf.Abs(odd ? cu - cv : cu + cv) < 0.42f ? 1.08f : 0.92f;
                        float n = 0.9f + (Fbm(x / (float)s, y / (float)s, 4, 9) - 0.5f) * 0.25f;
                        float c = bump * n;
                        px[y * s + x] = new Color(c, c, c, 1f);
                    }
                _diamond.SetPixels(px);
                _diamond.Apply(true);
                return _diamond;
            }
        }

        public static Texture2D Plywood
        {
            get
            {
                if (_plywood != null) return _plywood;
                const int s = 256;
                _plywood = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float u = x / (float)s, v = y / (float)s;
                        // 樺の合板: 細く長い木目を弱く、板ごとの色むらをゆるく（強いうねりは砂紋に見える）
                        float warp = Fbm(u, v, 2, 21) * 1.4f;
                        float grain = Mathf.Sin((u * 110f + warp) * Mathf.PI) * 0.5f + 0.5f;
                        float c = 0.9f + grain * grain * 0.035f + (TileNoise(u, v, 64, 4) - 0.5f) * 0.04f + (Fbm(u, v, 2, 7) - 0.5f) * 0.05f;
                        // 板の継ぎ目（1.22 m の板）
                        if (x < 2 || y < 2) c *= 0.55f;
                        px[y * s + x] = new Color(c, c * 0.97f, c * 0.92f, 1f);
                    }
                _plywood.SetPixels(px);
                _plywood.Apply(true);
                return _plywood;
            }
        }

        public static Texture2D Tile
        {
            get
            {
                if (_tile != null) return _tile;
                const int s = 128;
                _tile = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float u = x / (float)s * 4f, v = y / (float)s * 4f;
                        float fu = u - Mathf.Floor(u), fv = v - Mathf.Floor(v);
                        bool grout = fu < 0.04f || fv < 0.04f;
                        float n = 0.96f + (Hash(Mathf.FloorToInt(u), Mathf.FloorToInt(v), 7) - 0.5f) * 0.06f;
                        float c = grout ? 0.62f : n;
                        px[y * s + x] = new Color(c, c, c, 1f);
                    }
                _tile.SetPixels(px);
                _tile.Apply(true);
                return _tile;
            }
        }

        public static Texture2D Canvas
        {
            get
            {
                if (_canvas != null) return _canvas;
                const int s = 128;
                _canvas = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float weave = ((x + y) & 1) == 0 ? 1.02f : 0.97f;
                        float n = 0.9f + (Fbm(x / (float)s, y / (float)s, 4, 31) - 0.5f) * 0.25f;
                        float seam = (y % 64) < 2 ? 0.8f : 1f;
                        float c = weave * n * seam;
                        px[y * s + x] = new Color(c, c, c, 1f);
                    }
                _canvas.SetPixels(px);
                _canvas.Apply(true);
                return _canvas;
            }
        }

        public static Texture2D Grime
        {
            get
            {
                if (_grime != null) return _grime;
                const int s = 128;
                _grime = New(s, s);
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float c = 0.88f + (Fbm(x / (float)s, y / (float)s, 4, 41) - 0.5f) * 0.3f;
                        px[y * s + x] = new Color(c, c, c, 1f);
                    }
                _grime.SetPixels(px);
                _grime.Apply(true);
                return _grime;
            }
        }

        private static Texture2D _softDot;

        /// <summary>粒子（湯気・水しぶき）の柔らかい丸。</summary>
        public static Texture2D SoftDot
        {
            get
            {
                if (_softDot != null) return _softDot;
                const int s = 64;
                _softDot = New(s, s);
                _softDot.wrapMode = TextureWrapMode.Clamp;
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                        float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                        px[y * s + x] = new Color(1f, 1f, 1f, a * a);
                    }
                _softDot.SetPixels(px);
                _softDot.Apply(true);
                return _softDot;
            }
        }

        /// <summary>織物の縞（敷物・毛布）。</summary>
        public static Texture2D Stripes(Color a, Color b)
        {
            int key = ((Color32)a).GetHashCode() * 31 + ((Color32)b).GetHashCode();
            Texture2D t;
            if (_stripes.TryGetValue(key, out t)) return t;
            const int s = 128;
            t = New(s, s);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float v = y / (float)s;
                    float band = Mathf.Sin(v * Mathf.PI * 2f * 5f);
                    float thin = Mathf.Abs(Mathf.Sin(v * Mathf.PI * 2f * 20f)) > 0.92f ? 1f : 0f;
                    Color c = band > 0.55f ? b : a;
                    if (thin > 0f) c = Color.Lerp(c, Color.white * 0.9f, 0.35f);
                    float weave = ((x + y) & 1) == 0 ? 1.03f : 0.96f;
                    px[y * s + x] = c * weave;
                }
            t.SetPixels(px);
            t.Apply(true);
            _stripes[key] = t;
            return t;
        }
    }

    /// <summary>
    /// 箱の部材を材質ごとに 1 つのメッシュへまとめる（描画の呼び出しを減らす）。
    /// UV はメートル単位（面ごとに平行投影）なので、材質の模様の大きさが箱の大きさで伸びない。
    /// 当たり判定は別に BoxCollider で置く。
    /// </summary>
    public sealed class ShipMeshBuilder
    {
        private sealed class Batch
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector4> Tangents = new List<Vector4>();
            public readonly List<Vector2> Uvs = new List<Vector2>();
            public readonly List<int> Indices = new List<int>();
        }

        private readonly Dictionary<string, Batch> _batches = new Dictionary<string, Batch>();
        private readonly Transform _root;
        private readonly ShipMaterials _materials;

        public ShipMeshBuilder(Transform root, ShipMaterials materials)
        {
            _root = root;
            _materials = materials;
        }

        public ShipMaterials Materials { get { return _materials; } }
        public Transform Root { get { return _root; } }

        /// <summary>中心と大きさ（root の座標）で軸に沿った箱を足す。collider が true なら当たり判定も置く。</summary>
        public GameObject Box(string material, Vector3 center, Vector3 size, bool collider = true, ShipSurfaceKind? surface = null)
        {
            return Box(material, center, size, 0f, collider, surface);
        }

        /// <summary>Y 軸まわりに yaw 度回した箱。</summary>
        public GameObject Box(string material, Vector3 center, Vector3 size, float yaw, bool collider = true, ShipSurfaceKind? surface = null)
        {
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            AddBoxMesh(material, Matrix4x4.TRS(center, rotation, Vector3.one), size, center);
            if (!collider) return null;
            var go = new GameObject("Collider " + material);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = center;
            go.transform.localRotation = rotation;
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            if (surface.HasValue) go.AddComponent<ShipSurface>().Kind = surface.Value;
            return go;
        }

        /// <summary>任意の回転の箱（当たり判定なし）。</summary>
        public void BoxRotated(string material, Vector3 center, Vector3 size, Quaternion rotation)
        {
            AddBoxMesh(material, Matrix4x4.TRS(center, rotation, Vector3.one), size, center);
        }

        /// <summary>奥行き（z）を x・y に比例してずらした箱（尾翼のように斜めに流れる形）。zPer は x・y が 1 進むごとの z のずれ。</summary>
        public void ShearedBox(string material, Vector3 center, Vector3 size, Quaternion rotation, Vector2 zPer)
        {
            Matrix4x4 shear = Matrix4x4.identity;
            shear.m20 = zPer.x;
            shear.m21 = zPer.y;
            AddBoxMesh(material, Matrix4x4.TRS(center, rotation, Vector3.one) * shear, size, center);
        }

        private void AddBoxMesh(string material, Matrix4x4 m, Vector3 size, Vector3 uvOffset)
        {
            Batch b;
            if (!_batches.TryGetValue(material, out b))
            {
                b = new Batch();
                _batches[material] = b;
            }
            Vector3 h = size * 0.5f;
            // 6 面: 法線, 面の u 軸, v 軸
            AddFace(b, m, h, Vector3.right, Vector3.back, Vector3.up, size, uvOffset);
            AddFace(b, m, h, Vector3.left, Vector3.forward, Vector3.up, size, uvOffset);
            // u × v = 法線 になる組（Unity の表面は時計回り）
            AddFace(b, m, h, Vector3.up, Vector3.right, Vector3.back, size, uvOffset);
            AddFace(b, m, h, Vector3.down, Vector3.right, Vector3.forward, size, uvOffset);
            AddFace(b, m, h, Vector3.forward, Vector3.right, Vector3.up, size, uvOffset);
            AddFace(b, m, h, Vector3.back, Vector3.left, Vector3.up, size, uvOffset);
        }

        private static void AddFace(Batch b, Matrix4x4 m, Vector3 h, Vector3 n, Vector3 u, Vector3 v, Vector3 size, Vector3 uvOffset)
        {
            int start = b.Positions.Count;
            Vector3 c = Vector3.Scale(n, h);
            Vector3 hu = Vector3.Scale(u, h), hv = Vector3.Scale(v, h);
            Vector3 wn = m.MultiplyVector(n).normalized;
            Vector3 wu = m.MultiplyVector(u).normalized;
            float du = Mathf.Abs(Vector3.Dot(Vector3.Scale(u, size), Vector3.one));
            float dv = Mathf.Abs(Vector3.Dot(Vector3.Scale(v, size), Vector3.one));
            // 世界の位置で模様をずらす（同じ大きさの箱が同じ模様に見えないように）
            float ou = Vector3.Dot(uvOffset, u), ov = Vector3.Dot(uvOffset, v);
            Vector3[] corners = { c - hu - hv, c + hu - hv, c + hu + hv, c - hu + hv };
            Vector2[] uv =
            {
                new Vector2(ou - du * 0.5f, ov - dv * 0.5f), new Vector2(ou + du * 0.5f, ov - dv * 0.5f),
                new Vector2(ou + du * 0.5f, ov + dv * 0.5f), new Vector2(ou - du * 0.5f, ov + dv * 0.5f),
            };
            for (int i = 0; i < 4; i++)
            {
                b.Positions.Add(m.MultiplyPoint3x4(corners[i]));
                b.Normals.Add(wn);
                b.Tangents.Add(new Vector4(wu.x, wu.y, wu.z, 1f));
                b.Uvs.Add(uv[i]);
            }
            b.Indices.Add(start);
            b.Indices.Add(start + 1);
            b.Indices.Add(start + 2);
            b.Indices.Add(start);
            b.Indices.Add(start + 2);
            b.Indices.Add(start + 3);
        }

        /// <summary>たまった箱を材質ごとのメッシュにして置く。</summary>
        public void Flush(string name)
        {
            foreach (KeyValuePair<string, Batch> pair in _batches)
            {
                Batch b = pair.Value;
                if (b.Positions.Count == 0) continue;
                var mesh = new Mesh { name = name + " " + pair.Key };
                if (b.Positions.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(b.Positions);
                mesh.SetNormals(b.Normals);
                mesh.SetTangents(b.Tangents);
                mesh.SetUVs(0, b.Uvs);
                mesh.SetTriangles(b.Indices, 0);
                mesh.RecalculateBounds();
                var go = new GameObject(name + " " + pair.Key, typeof(MeshFilter), typeof(MeshRenderer));
                go.transform.SetParent(_root, false);
                go.GetComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.GetComponent<MeshRenderer>();
                renderer.sharedMaterial = _materials.Get(pair.Key);
                bool transparent = pair.Key == "glass" || pair.Key == "frosted" || pair.Key == "water";
                renderer.shadowCastingMode = transparent ? ShadowCastingMode.Off : ShadowCastingMode.On;
            }
            _batches.Clear();
        }
    }
}
