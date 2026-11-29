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
        private readonly Texture2D _containerAlbedo;
        private readonly Texture2D _containerNormal;
        private readonly Texture2D _canvasAlbedo;
        private readonly Texture2D _canvasNormal;
        private readonly Texture2D _ironAlbedo;
        private readonly Texture2D _ironNormal;

        public ShipMaterials(Material litTemplate, Texture2D plankAlbedo, Texture2D plankNormal)
            : this(litTemplate, plankAlbedo, plankNormal, null, null, null, null, null, null)
        {
        }

        public ShipMaterials(
            Material litTemplate,
            Texture2D plankAlbedo,
            Texture2D plankNormal,
            Texture2D containerAlbedo,
            Texture2D containerNormal,
            Texture2D canvasAlbedo,
            Texture2D canvasNormal,
            Texture2D ironAlbedo,
            Texture2D ironNormal)
        {
            _template = litTemplate;
            _plankAlbedo = plankAlbedo;
            _plankNormal = plankNormal;
            _containerAlbedo = containerAlbedo;
            _containerNormal = containerNormal;
            _canvasAlbedo = canvasAlbedo;
            _canvasNormal = canvasNormal;
            _ironAlbedo = ironAlbedo;
            _ironNormal = ironNormal;
#if UNITY_EDITOR
            if (_plankAlbedo == null) _plankAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_diff_2k.jpg");
            if (_plankNormal == null) _plankNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/weathered_pine_timber/raw_plank_wall_nor_gl_2k.jpg");
            if (_containerAlbedo == null) _containerAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/shipping_container/shipping_container_diff_2k.jpg");
            if (_containerNormal == null) _containerNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/shipping_container/shipping_container_nor_gl_2k.jpg");
            if (_canvasAlbedo == null) _canvasAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/field_canvas_burlap/field_canvas_burlap_diff_1k.jpg");
            if (_canvasNormal == null) _canvasNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/field_canvas_burlap/field_canvas_burlap_nor_gl_1k.jpg");
            if (_ironAlbedo == null) _ironAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron_diff_1k.jpg");
            if (_ironNormal == null) _ironNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Textures/CNT/forged_weathered_iron/forged_weathered_iron_nor_gl_1k.jpg");
#endif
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

        private void SetNormal(Material m, Texture2D normal, float bumpScale = 1.0f)
        {
            if (normal == null) return;
            m.SetTexture("_BumpMap", normal);
            m.SetTextureScale("_BumpMap", m.GetTextureScale("_BaseMap"));
            m.SetFloat("_BumpScale", bumpScale);
            m.EnableKeyword("_NORMALMAP");
        }

        private Material Create(string key)
        {
            switch (key)
            {
                // コンテナの外板（実物 PBR または波板模様）。色は同じ模様に掛ける
                case "container_rust": return Corrugated(new Color32(158, 74, 46, 255));
                case "container_blue": return Corrugated(new Color32(62, 96, 128, 255));
                case "container_green": return Corrugated(new Color32(74, 104, 78, 255));
                case "container_white": return Corrugated(new Color32(196, 196, 186, 255));
                case "container_ochre": return Corrugated(new Color32(186, 138, 58, 255));
                case "frame":
                {
                    Material m = NewLit(new Color32(62, 65, 68, 255), 0.38f, 0.78f);
                    SetMap(m, _ironAlbedo != null ? _ironAlbedo : ShipTextures.Grime, _ironAlbedo != null ? 1.4f : 1.6f);
                    SetNormal(m, _ironNormal != null ? _ironNormal : ShipTextures.DiamondNormal, _ironNormal != null ? 0.85f : 0.35f);
                    return m;
                }
                case "grating":
                {
                    Material m = NewLit(new Color32(118, 118, 112, 255), 0.45f, 0.8f);
                    SetMap(m, ShipTextures.Grating, 0.6f);
                    SetNormal(m, ShipTextures.DiamondNormal, 0.45f);
                    return m;
                }
                case "steel_floor":
                {
                    Material m = NewLit(new Color32(124, 126, 122, 255), 0.42f, 0.72f);
                    SetMap(m, ShipTextures.Diamond, 0.5f);
                    SetNormal(m, ShipTextures.DiamondNormal, 1.05f);
                    return m;
                }
                case "plank":
                case "plank_floor":
                {
                    Material m = NewLit(key == "plank" ? new Color32(214, 196, 170, 255) : new Color32(168, 140, 110, 255), 0.24f, 0f);
                    if (_plankAlbedo != null)
                    {
                        SetMap(m, _plankAlbedo, key == "plank" ? 2.2f : 1.6f);
                        SetNormal(m, _plankNormal, 1.0f);
                    }
                    else
                    {
                        SetMap(m, ShipTextures.Grime, 1.6f);
                        SetNormal(m, ShipTextures.PlywoodNormal, 0.5f);
                    }
                    return m;
                }
                case "plywood":
                {
                    Material m = NewLit(new Color32(214, 194, 160, 255), 0.24f, 0f);
                    SetMap(m, ShipTextures.Plywood, 1.22f);
                    SetNormal(m, ShipTextures.PlywoodNormal, 0.48f);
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
                    Material m = NewLit(new Color32(222, 226, 222, 255), 0.62f, 0f);
                    SetMap(m, ShipTextures.Tile, 0.6f);
                    SetNormal(m, ShipTextures.TileNormal, 0.85f);
                    return m;
                }
                case "rug_red": return Fabric(new Color32(150, 58, 44, 255), new Color32(214, 160, 82, 255));
                case "rug_blue": return Fabric(new Color32(40, 64, 96, 255), new Color32(196, 178, 140, 255));
                case "canvas":
                {
                    Material m = NewLit(new Color32(182, 170, 142, 255), 0.12f, 0f);
                    SetMap(m, _canvasAlbedo != null ? _canvasAlbedo : ShipTextures.Canvas, 1.5f);
                    SetNormal(m, _canvasNormal != null ? _canvasNormal : ShipTextures.CanvasNormal, 0.7f);
                    m.SetFloat("_Cull", 0f);
                    return m;
                }
                case "envelope":
                {
                    Material m = NewLit(new Color32(204, 194, 168, 255), 0.28f, 0.04f);
                    SetMap(m, _canvasAlbedo != null ? _canvasAlbedo : ShipTextures.Canvas, 3f);
                    SetNormal(m, _canvasNormal != null ? _canvasNormal : ShipTextures.CanvasNormal, 0.55f);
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
            Material m = NewLit(tint, 0.34f, 0.38f);
            if (_containerAlbedo != null)
            {
                SetMap(m, _containerAlbedo, 1.5f);
                SetNormal(m, _containerNormal != null ? _containerNormal : ShipTextures.CorrugatedNormal, 1.25f);
            }
            else
            {
                SetMap(m, ShipTextures.Corrugated, 1.2f);
                SetNormal(m, ShipTextures.CorrugatedNormal, 1.4f);
            }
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
        private static Texture2D _corrugated, _corrugatedNormal, _grating, _diamond, _diamondNormal, _plywood, _plywoodNormal, _tile, _tileNormal, _canvas, _canvasNormal, _grime;
        private static readonly Dictionary<int, Texture2D> _stripes = new Dictionary<int, Texture2D>();

        private static Texture2D BuildNormalFromHeight(Texture2D src, float strength)
        {
            int w = src.width, h = src.height;
            Color32[] sp = src.GetPixels32();
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                int ym = (y - 1 + h) % h;
                int yp = (y + 1) % h;
                for (int x = 0; x < w; x++)
                {
                    int xm = (x - 1 + w) % w;
                    int xp = (x + 1) % w;
                    float hl = sp[y * w + xm].r / 255f;
                    float hr = sp[y * w + xp].r / 255f;
                    float hd = sp[ym * w + x].r / 255f;
                    float hu = sp[yp * w + x].r / 255f;
                    Vector3 n = new Vector3((hl - hr) * strength, (hd - hu) * strength, 1f).normalized;
                    px[y * w + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            var dst = New(w, h, true);
            dst.SetPixels(px);
            dst.Apply(true);
            return dst;
        }

        public static Texture2D DiamondNormal
        {
            get { return _diamondNormal != null ? _diamondNormal : (_diamondNormal = BuildNormalFromHeight(Diamond, 2.4f)); }
        }

        public static Texture2D PlywoodNormal
        {
            get { return _plywoodNormal != null ? _plywoodNormal : (_plywoodNormal = BuildNormalFromHeight(Plywood, 1.4f)); }
        }

        public static Texture2D TileNormal
        {
            get { return _tileNormal != null ? _tileNormal : (_tileNormal = BuildNormalFromHeight(Tile, 2.8f)); }
        }

        public static Texture2D CanvasNormal
        {
            get { return _canvasNormal != null ? _canvasNormal : (_canvasNormal = BuildNormalFromHeight(Canvas, 1.8f)); }
        }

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
            Matrix4x4 invT = m.inverse.transpose;
            Vector3 wn = invT.MultiplyVector(n).normalized;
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

        private Batch GetBatch(string material)
        {
            Batch b;
            if (!_batches.TryGetValue(material, out b))
            {
                b = new Batch();
                _batches[material] = b;
            }
            return b;
        }

        /// <summary>流線形気嚢の高さ・幅係数（t = -1 艦尾 .. +1 艦首）。</summary>
        public static float EnvelopeProfile(float t)
        {
            float s = Mathf.Clamp01((t + 1f) * 0.5f);
            if (s <= 0f || s >= 1f) return 0f;
            return Mathf.Clamp01(Mathf.Pow(s, 0.78f) * Mathf.Pow(1f - s, 0.45f) * 2.248f);
        }

        private static void AddOrientedQuad(Batch b, int i0, int i1, int i2, int i3, Vector3 outwardHint)
        {
            Vector3 p0 = b.Positions[i0], p1 = b.Positions[i1], p2 = b.Positions[i2];
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outwardHint) >= 0f)
            {
                b.Indices.Add(i0); b.Indices.Add(i1); b.Indices.Add(i2);
                b.Indices.Add(i0); b.Indices.Add(i2); b.Indices.Add(i3);
            }
            else
            {
                b.Indices.Add(i0); b.Indices.Add(i2); b.Indices.Add(i1);
                b.Indices.Add(i0); b.Indices.Add(i3); b.Indices.Add(i2);
            }
        }

        private static void AddOrientedTri(Batch b, int i0, int i1, int i2, Vector3 outwardHint)
        {
            Vector3 p0 = b.Positions[i0], p1 = b.Positions[i1], p2 = b.Positions[i2];
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p0), outwardHint) >= 0f)
            {
                b.Indices.Add(i0); b.Indices.Add(i1); b.Indices.Add(i2);
            }
            else
            {
                b.Indices.Add(i0); b.Indices.Add(i2); b.Indices.Add(i1);
            }
        }

        /// <summary>流線形の飛行船気嚢（後端を絞り、先端を丸めた断面ロフト）。</summary>
        public void AddZeppelinEnvelope(string material, Vector3 center, float rx, float ry, float halfLen, int segsU = 32, int segsV = 24)
        {
            Batch b = GetBatch(material);
            int baseIdx = b.Positions.Count;
            int stride = segsU + 1;
            float avgCirc = Mathf.PI * (rx + ry);

            for (int iv = 0; iv <= segsV; iv++)
            {
                float vFrac = iv / (float)segsV;
                float t = Mathf.Lerp(-1f, 1f, vFrac);
                float rf = EnvelopeProfile(t);
                float rfPrev = EnvelopeProfile(Mathf.Max(-1f, t - 0.02f));
                float rfNext = EnvelopeProfile(Mathf.Min(1f, t + 0.02f));
                float dRdz = (rfNext - rfPrev) / Mathf.Max(0.001f, 0.04f * halfLen);
                float z = center.z + t * halfLen;

                for (int iu = 0; iu <= segsU; iu++)
                {
                    float uFrac = iu / (float)segsU;
                    float theta = uFrac * Mathf.PI * 2f;
                    float ct = Mathf.Cos(theta), st = Mathf.Sin(theta);
                    Vector3 pos = new Vector3(center.x + ct * rx * rf, center.y + st * ry * rf, z);
                    Vector3 n;
                    if (iv == 0) n = Vector3.back;
                    else if (iv == segsV) n = Vector3.forward;
                    else n = new Vector3(ct / Mathf.Max(0.05f, rx), st / Mathf.Max(0.05f, ry), -dRdz * 0.5f * (rx + ry)).normalized;

                    Vector3 tang = new Vector3(-st * rx, ct * ry, 0f).normalized;
                    if (tang.sqrMagnitude < 0.01f) tang = Vector3.right;
                    b.Positions.Add(pos);
                    b.Normals.Add(n);
                    b.Tangents.Add(new Vector4(tang.x, tang.y, tang.z, 1f));
                    b.Uvs.Add(new Vector2(uFrac * avgCirc, vFrac * halfLen * 2f));
                }
            }

            for (int iv = 0; iv < segsV; iv++)
            {
                for (int iu = 0; iu < segsU; iu++)
                {
                    int i0 = baseIdx + iv * stride + iu;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride + 1;
                    int i3 = i0 + stride;
                    Vector3 midN = (b.Normals[i0] + b.Normals[i1] + b.Normals[i2] + b.Normals[i3]);
                    if (midN.sqrMagnitude < 0.0001f) midN = ((b.Positions[i0] + b.Positions[i2]) * 0.5f - center);
                    if (iv == 0)
                        AddOrientedTri(b, i0, i2, i3, midN);
                    else if (iv == segsV - 1)
                        AddOrientedTri(b, i0, i1, i3, midN);
                    else
                        AddOrientedQuad(b, i0, i1, i2, i3, midN);
                }
            }
        }

        /// <summary>翼型断面の安定翼（NACA 対称翼型、前縁・後縁テーパー付き）。</summary>
        public void AddAirfoilFin(string material, Vector3 rootCenter, float span, float rootChord, float tipChord, float thickness, float sweepZ, Vector3 spanAxis, Vector3 chordAxis)
        {
            Batch b = GetBatch(material);
            spanAxis = spanAxis.normalized;
            chordAxis = chordAxis.normalized;
            Vector3 thickAxis = Vector3.Cross(spanAxis, chordAxis).normalized;

            const int profPts = 12; // 0(LE) -> 5(TE top) -> 6(TE bot) -> 11(near LE bot)
            int spanSteps = 3;
            int baseIdx = b.Positions.Count;
            int ringLen = profPts;
            float[] uStations = { 0f, 0.08f, 0.25f, 0.5f, 0.78f, 1.0f };

            for (int ispan = 0; ispan <= spanSteps; ispan++)
            {
                float s = ispan / (float)spanSteps;
                float chord = Mathf.Lerp(rootChord, tipChord, s);
                float halfT = thickness * 0.5f * Mathf.Lerp(1f, 0.55f, s);
                Vector3 stationOrigin = rootCenter + spanAxis * (s * span) + chordAxis * (s * sweepZ);

                for (int side = 0; side < 2; side++)
                {
                    float sign = side == 0 ? 1f : -1f;
                    for (int ip = 0; ip < 6; ip++)
                    {
                        float u = side == 0 ? uStations[ip] : uStations[5 - ip];
                        float w = 5f * (0.2969f * Mathf.Sqrt(u) - 0.1260f * u - 0.3516f * u * u + 0.2843f * u * u * u - 0.1015f * u * u * u * u);
                        float cOff = (0.5f - u) * chord;
                        Vector3 p = stationOrigin + chordAxis * cOff + thickAxis * (sign * w * halfT);
                        Vector3 n = (thickAxis * sign + chordAxis * (u < 0.15f ? 0.5f : -0.15f)).normalized;
                        b.Positions.Add(p);
                        b.Normals.Add(n);
                        b.Tangents.Add(new Vector4(chordAxis.x, chordAxis.y, chordAxis.z, 1f));
                        b.Uvs.Add(new Vector2(u * chord, s * span));
                    }
                }
            }

            for (int ispan = 0; ispan < spanSteps; ispan++)
            {
                int r0 = baseIdx + ispan * ringLen;
                int r1 = baseIdx + (ispan + 1) * ringLen;
                for (int ip = 0; ip < ringLen; ip++)
                {
                    int ipNext = (ip + 1) % ringLen;
                    int a = r0 + ip, bb = r0 + ipNext, c = r1 + ipNext, d = r1 + ip;
                    Vector3 avgPos = (b.Positions[a] + b.Positions[bb] + b.Positions[c] + b.Positions[d]) * 0.25f;
                    Vector3 spanCenter = rootCenter + spanAxis * (((ispan + 0.5f) / spanSteps) * span) + chordAxis * (((ispan + 0.5f) / spanSteps) * sweepZ);
                    AddOrientedQuad(b, a, bb, c, d, avgPos - spanCenter);
                }
            }

            // 翼端・翼根の蓋
            Vector3 tipNorm = spanAxis;
            int tipRing = baseIdx + spanSteps * ringLen;
            int tipCenterIdx = b.Positions.Count;
            Vector3 tipCenter = rootCenter + spanAxis * span + chordAxis * sweepZ;
            b.Positions.Add(tipCenter); b.Normals.Add(tipNorm); b.Tangents.Add(new Vector4(chordAxis.x, chordAxis.y, chordAxis.z, 1f)); b.Uvs.Add(Vector2.zero);
            for (int ip = 0; ip < ringLen; ip++)
                AddOrientedTri(b, tipCenterIdx, tipRing + ip, tipRing + (ip + 1) % ringLen, tipNorm);
        }

        /// <summary>テーパー付き円柱（エンジンナセル・排気管・係留コーン用）。</summary>
        public void AddTaperedCylinder(string material, Vector3 start, Vector3 end, float r0, float r1, int sides = 16, bool capStart = true, bool capEnd = true)
        {
            Vector3 axis = end - start;
            float len = axis.magnitude;
            if (len < 0.001f) return;
            Vector3 fwd = axis / len;
            Vector3 up = Mathf.Abs(Vector3.Dot(fwd, Vector3.up)) > 0.9f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(up, fwd).normalized;
            up = Vector3.Cross(fwd, right).normalized;

            Batch b = GetBatch(material);
            int baseIdx = b.Positions.Count;
            float slope = (r0 - r1) / len;
            float avgR = Mathf.Max(0.05f, (r0 + r1) * 0.5f);

            for (int ring = 0; ring <= 1; ring++)
            {
                Vector3 c = ring == 0 ? start : end;
                float r = ring == 0 ? r0 : r1;
                float vCoord = ring == 0 ? 0f : len;
                for (int i = 0; i <= sides; i++)
                {
                    float frac = i / (float)sides;
                    float ang = frac * Mathf.PI * 2f;
                    Vector3 radial = right * Mathf.Cos(ang) + up * Mathf.Sin(ang);
                    Vector3 pos = c + radial * r;
                    Vector3 norm = (radial + fwd * slope).normalized;
                    Vector3 tang = (-right * Mathf.Sin(ang) + up * Mathf.Cos(ang)).normalized;
                    b.Positions.Add(pos);
                    b.Normals.Add(norm);
                    b.Tangents.Add(new Vector4(tang.x, tang.y, tang.z, 1f));
                    b.Uvs.Add(new Vector2(frac * 2f * Mathf.PI * avgR, vCoord));
                }
            }

            int stride = sides + 1;
            for (int i = 0; i < sides; i++)
            {
                int i0 = baseIdx + i, i1 = i0 + 1, i2 = i0 + stride + 1, i3 = i0 + stride;
                Vector3 mid = (b.Positions[i0] + b.Positions[i2]) * 0.5f;
                Vector3 cMid = (start + end) * 0.5f;
                AddOrientedQuad(b, i0, i1, i2, i3, mid - cMid);
            }

            if (capStart && r0 > 0.002f)
            {
                int capIdx = b.Positions.Count;
                b.Positions.Add(start); b.Normals.Add(-fwd); b.Tangents.Add(new Vector4(right.x, right.y, right.z, 1f)); b.Uvs.Add(Vector2.zero);
                for (int i = 0; i < sides; i++)
                    AddOrientedTri(b, capIdx, baseIdx + i + 1, baseIdx + i, -fwd);
            }
            if (capEnd && r1 > 0.002f)
            {
                int capIdx = b.Positions.Count;
                b.Positions.Add(end); b.Normals.Add(fwd); b.Tangents.Add(new Vector4(right.x, right.y, right.z, 1f)); b.Uvs.Add(Vector2.zero);
                for (int i = 0; i < sides; i++)
                    AddOrientedTri(b, capIdx, baseIdx + stride + i, baseIdx + stride + i + 1, fwd);
            }
        }

        /// <summary>カテナリー曲線でたわむ吊り索。</summary>
        public void AddCatenaryCable(string material, Vector3 a, Vector3 b, float radius, float sag, int segs = 6)
        {
            Vector3 prev = a;
            for (int i = 1; i <= segs; i++)
            {
                float u = i / (float)segs;
                Vector3 next = Vector3.Lerp(a, b, u) - Vector3.up * (4f * sag * u * (1f - u));
                AddTaperedCylinder(material, prev, next, radius, radius, 6, i == 1, i == segs);
                prev = next;
            }
        }
    }
}
