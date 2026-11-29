using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.Voyage
{
    /// <summary>回り続ける部品（プロペラ・換気扇・レーダー）。</summary>
    public sealed class ShipSpinner : MonoBehaviour
    {
        public Vector3 Axis = Vector3.forward;
        public float DegreesPerSecond = 720f;

        private void Update()
        {
            transform.Rotate(Axis, DegreesPerSecond * Time.deltaTime, Space.Self);
        }
    }

    /// <summary>出来上がった船（部屋の範囲・調べられる物・ロボットの道筋）。</summary>
    public sealed class Airship : MonoBehaviour
    {
        public Vector3 SpawnPoint;
        public float SpawnYaw;
        public Vector3 BridgeSpawn;
        public float BridgeYaw;
        public Vector3 TitleFocus;
        public ShipInteractable Terminal;
        public ShipInteractable Bed;
        public ShipInteractable Radio;
        public ShipInteractable Shower;
        public ShipInteractable Buggy;
        public ShipInteractable Telescope;
        public ShipInteractable Kettle;
        public Renderer TerminalScreen;
        public ParticleSystem ShowerWater;
        public ParticleSystem StoveSteam;
        public Transform TerminalView;
        public readonly Dictionary<string, Vector3[]> Paths = new Dictionary<string, Vector3[]>();
        public readonly List<KeyValuePair<Bounds, ShipRoom>> Rooms = new List<KeyValuePair<Bounds, ShipRoom>>();
        public readonly List<Transform> Propellers = new List<Transform>();
        public readonly List<Light> CabinLights = new List<Light>();

        /// <summary>船の座標の位置がどの部屋か。</summary>
        public ShipRoom RoomAt(Vector3 world)
        {
            Vector3 p = transform.InverseTransformPoint(world);
            for (int i = 0; i < Rooms.Count; i++)
                if (Rooms[i].Key.Contains(p)) return Rooms[i].Value;
            return ShipRoom.Corridor;
        }
    }

    /// <summary>
    /// コンテナを組み合わせた飛空艇を、コードで組み立てる。
    /// 船の座標: +Z が艦首、+X が右舷、床の上面が y = 0。コンテナの外寸は幅 2.44 m・高さ 2.9 m
    /// （内寸およそ 2.35 m × 2.69 m、40ft は長さ 12 m、20ft は 6 m）。
    /// 配置: 左舷に居住（艦首側の端にシャワー）、中央に厨房と食堂、右舷に倉庫、艦首に艦橋（20ft）、
    /// 艦尾に格納庫（鉄骨と帆布の屋根）、コンテナの屋根の上が展望デッキ。
    /// </summary>
    public sealed class AirshipBuilder
    {
        private const float W = 2.44f;
        private const float H = 2.9f;
        private const float Ceil = 2.66f;
        private const float DeckY = 2.94f;
        private const float DoorTop = 2.05f;
        private const float Skin = 0.04f;
        private const float Lining = 0.03f;

        // 各コンテナの範囲（x0, x1, z0, z1）
        private static readonly Rect4 Quarters = new Rect4(-3.66f, -1.22f, -6f, 6f);
        private static readonly Rect4 Galley = new Rect4(-1.22f, 1.22f, -6f, 6f);
        private static readonly Rect4 Storage = new Rect4(1.22f, 3.66f, -6f, 6f);
        private static readonly Rect4 Bridge = new Rect4(-1.22f, 1.22f, 6f, 12f);
        private static readonly Rect4 Hangar = new Rect4(-3.66f, 3.66f, -14f, -6f);
        private const float ShowerZ = 4.4f;

        private struct Rect4
        {
            public readonly float X0, X1, Z0, Z1;
            public Rect4(float x0, float x1, float z0, float z1) { X0 = x0; X1 = x1; Z0 = z0; Z1 = z1; }
            public float Cx { get { return (X0 + X1) * 0.5f; } }
            public float Cz { get { return (Z0 + Z1) * 0.5f; } }
        }

        /// <summary>壁の開口（壁の始点からの距離 from〜to、高さ bottom〜top）。glass は窓ガラスを入れる。</summary>
        private struct Opening
        {
            public float From, To, Bottom, Top;
            public string Glass;
            public Opening(float from, float to, float bottom, float top, string glass = null)
            {
                From = from; To = to; Bottom = bottom; Top = top; Glass = glass;
            }
        }

        private readonly ShipMeshBuilder _mb;
        private readonly ShipProps _props;
        private readonly Transform _root;
        private readonly Airship _ship;
        private readonly ShipMaterials _materials;

        public static Airship Build(Transform parent, Material litTemplate, Texture2D plankAlbedo, Texture2D plankNormal, IEnumerable<VoyageProp> props)
        {
            return Build(parent, new ShipMaterials(litTemplate, plankAlbedo, plankNormal), props);
        }

        public static Airship Build(Transform parent, ShipMaterials materials, IEnumerable<VoyageProp> props)
        {
            var go = new GameObject("Airship");
            go.transform.SetParent(parent, false);
            var builder = new AirshipBuilder(go.transform, materials, props, go.AddComponent<Airship>());
            builder.BuildAll();
            return builder._ship;
        }

        private AirshipBuilder(Transform root, ShipMaterials materials, IEnumerable<VoyageProp> props, Airship ship)
        {
            _root = root;
            _materials = materials;
            _mb = new ShipMeshBuilder(root, materials);
            _props = new ShipProps(props, _mb);
            _ship = ship;
        }

        private void BuildAll()
        {
            BuildPlatform();
            _mb.Flush("Platform");
            BuildQuarters();
            BuildCabinTrim(Quarters, "frame");
            _mb.Flush("Quarters");
            BuildGalley();
            BuildCabinTrim(Galley, "frame");
            _mb.Flush("Galley");
            BuildStorage();
            BuildCabinTrim(Storage, "frame");
            _mb.Flush("Storage");
            BuildBridge();
            BuildCabinTrim(Bridge, "frame");
            _mb.Flush("Bridge");
            BuildContainerDetails();
            _mb.Flush("ContainerDetails");
            BuildHangar();
            _mb.Flush("Hangar");
            BuildDeck();
            _mb.Flush("Deck");
            BuildEnvelopeAndEngines();
            _mb.Flush("Exterior");
            BuildLights();
            BuildReflectionProbes();
            DefineRooms();
            DefinePaths();

            _ship.SpawnPoint = new Vector3(-2.0f, 0f, 1.2f);
            _ship.SpawnYaw = 200f;
            _ship.BridgeSpawn = new Vector3(0f, 0f, 9.6f);
            _ship.BridgeYaw = 0f;
            _ship.TitleFocus = new Vector3(0f, 4f, -1f);
        }

        // ---- 部材の手助け ----

        private GameObject Solid(Vector3 center, Vector3 size, float yaw = 0f, ShipSurfaceKind? surface = null)
        {
            var go = new GameObject("Solid");
            go.transform.SetParent(_root, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.AddComponent<BoxCollider>().size = size;
            if (surface.HasValue) go.AddComponent<ShipSurface>().Kind = surface.Value;
            return go;
        }

        /// <summary>
        /// a から b への直線の壁（床 y=0 から top まで）。inward は部屋の内側を向く水平の単位ベクトル。
        /// 外側に outer の材質の外板、内側に inner の内張りを貼り、開口は抜く。当たり判定は壁の厚み全体。
        /// </summary>
        private void Wall(Vector3 a, Vector3 b, float top, Vector3 inward, string outer, string inner, params Opening[] openings)
        {
            Vector3 dir = b - a;
            dir.y = 0f;
            float length = dir.magnitude;
            dir /= length;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            var cuts = new List<Opening>(openings);
            cuts.Sort((p, q) => p.From.CompareTo(q.From));

            // 開口の無い区間・開口の上（まぐさ）と下（腰壁）を出す
            var pieces = new List<Vector4>(); // (from, to, bottom, top)
            float cursor = 0f;
            foreach (Opening o in cuts)
            {
                if (o.From > cursor) pieces.Add(new Vector4(cursor, o.From, 0f, top));
                if (o.Bottom > 0.001f) pieces.Add(new Vector4(o.From, o.To, 0f, o.Bottom));
                if (o.Top < top - 0.001f) pieces.Add(new Vector4(o.From, o.To, o.Top, top));
                cursor = Mathf.Max(cursor, o.To);
            }
            if (cursor < length) pieces.Add(new Vector4(cursor, length, 0f, top));

            Vector3 outerOffset = -inward * (Skin * 0.5f + 0.005f);
            Vector3 innerOffset = inward * (Lining * 0.5f + 0.005f);
            foreach (Vector4 p in pieces)
            {
                float mid = (p.x + p.y) * 0.5f;
                float len = p.y - p.x;
                float h = p.w - p.z;
                if (len < 0.005f || h < 0.005f) continue;
                Vector3 c = a + dir * mid + Vector3.up * (p.z + h * 0.5f);
                if (outer != null) _mb.Box(outer, c + outerOffset, new Vector3(Skin, h, len), yaw, false);
                if (inner != null) _mb.Box(inner, c + innerOffset, new Vector3(Lining, h, len), yaw, false);
                Solid(c, new Vector3(Skin + Lining + 0.02f, h, len), yaw, ShipSurfaceKind.Metal);
            }

            // 窓ガラス・枠・扉枠
            foreach (Opening o in cuts)
            {
                float mid = (o.From + o.To) * 0.5f;
                float len = o.To - o.From;
                float h = o.Top - o.Bottom;
                Vector3 c = a + dir * mid + Vector3.up * (o.Bottom + h * 0.5f);
                if (o.Glass == null)
                {
                    if (o.Bottom < 0.05f && len >= 0.6f)
                    {
                        _mb.Box("frame", c + Vector3.up * (h * 0.5f + 0.025f), new Vector3(0.11f, 0.05f, len + 0.08f), yaw, false);
                        _mb.Box("frame", c + dir * (len * 0.5f), new Vector3(0.11f, h, 0.045f), yaw, false);
                        _mb.Box("frame", c - dir * (len * 0.5f), new Vector3(0.11f, h, 0.045f), yaw, false);
                        _mb.Box("brass", a + dir * mid + Vector3.up * 0.006f, new Vector3(0.12f, 0.012f, len), yaw, false);
                    }
                    continue;
                }
                _mb.Box(o.Glass, c, new Vector3(0.012f, h, len), yaw, false);
                Solid(c, new Vector3(0.04f, h, len), yaw);
                const float f = 0.05f;
                _mb.Box("frame", c + Vector3.up * (h * 0.5f), new Vector3(0.09f, f, len + f * 2f), yaw, false);
                _mb.Box("frame", c - Vector3.up * (h * 0.5f), new Vector3(0.15f, f, len + f * 2f), yaw, false);
                _mb.Box("frame", c + dir * (len * 0.5f), new Vector3(0.09f, h, f), yaw, false);
                _mb.Box("frame", c - dir * (len * 0.5f), new Vector3(0.09f, h, f), yaw, false);
                if (len > 1.4f) _mb.Box("frame", c, new Vector3(0.07f, h, 0.035f), yaw, false);
            }
        }

        private void BuildCabinTrim(Rect4 r, string ribMat)
        {
            float w = r.X1 - r.X0 - 0.14f;
            float zSpan = r.Z1 - r.Z0 - 0.2f;
            int ribs = Mathf.Max(2, Mathf.RoundToInt(zSpan / 2.2f));
            for (int i = 0; i <= ribs; i++)
            {
                float z = Mathf.Lerp(r.Z0 + 0.4f, r.Z1 - 0.4f, i / (float)ribs);
                _mb.Box(ribMat, new Vector3(r.Cx, Ceil - 0.025f, z), new Vector3(w, 0.05f, 0.07f), false);
            }
            _mb.Box(ribMat, new Vector3(r.X0 + 0.045f, 0.04f, r.Cz), new Vector3(0.02f, 0.08f, r.Z1 - r.Z0 - 0.12f), false);
            _mb.Box(ribMat, new Vector3(r.X1 - 0.045f, 0.04f, r.Cz), new Vector3(0.02f, 0.08f, r.Z1 - r.Z0 - 0.12f), false);
        }

        private void Rug(string material, Vector3 center, Vector3 size)
        {
            _mb.Box(material, center, size, false);
            Solid(new Vector3(center.x, 0.007f, center.z), new Vector3(size.x, 0.014f, size.z), 0f, ShipSurfaceKind.Rug);
        }

        private void Floor(Rect4 r, string material, ShipSurfaceKind kind, float y = 0f)
        {
            Vector3 c = new Vector3(r.Cx, y - 0.06f, r.Cz);
            Vector3 s = new Vector3(r.X1 - r.X0, 0.12f, r.Z1 - r.Z0);
            _mb.Box(material, c, s, false);
            Solid(c, s, 0f, kind);
        }

        /// <summary>天井（内張り）と屋根（外板、上を歩ける）。hole は天窓の範囲。</summary>
        private void CeilingAndRoof(Rect4 r, string lining, string roofSkin, Rect4? hole = null)
        {
            var parts = new List<Rect4>();
            if (hole.HasValue)
            {
                Rect4 h = hole.Value;
                parts.Add(new Rect4(r.X0, r.X1, r.Z0, h.Z0));
                parts.Add(new Rect4(r.X0, r.X1, h.Z1, r.Z1));
                parts.Add(new Rect4(r.X0, h.X0, h.Z0, h.Z1));
                parts.Add(new Rect4(h.X1, r.X1, h.Z0, h.Z1));
            }
            else parts.Add(r);
            foreach (Rect4 p in parts)
            {
                if (p.X1 - p.X0 < 0.01f || p.Z1 - p.Z0 < 0.01f) continue;
                _mb.Box(lining, new Vector3(p.Cx, Ceil + 0.015f, p.Cz), new Vector3(p.X1 - p.X0, 0.03f, p.Z1 - p.Z0), false);
                Vector3 rc = new Vector3(p.Cx, H - 0.03f, p.Cz);
                Vector3 rs = new Vector3(p.X1 - p.X0, 0.06f, p.Z1 - p.Z0);
                _mb.Box(roofSkin, rc, rs, false);
                Solid(rc, rs, 0f, ShipSurfaceKind.Metal);
            }
            if (hole.HasValue)
            {
                Rect4 h = hole.Value;
                Vector3 gc = new Vector3(h.Cx, H - 0.02f, h.Cz);
                Vector3 gs = new Vector3(h.X1 - h.X0, 0.03f, h.Z1 - h.Z0);
                _mb.Box("glass", gc, gs, false);
                Solid(gc, gs, 0f, ShipSurfaceKind.Metal);
                // 天窓の枠（屋根の上に少し出る）
                _mb.Box("frame", new Vector3(h.Cx, H + 0.03f, h.Z0), new Vector3(h.X1 - h.X0 + 0.1f, 0.08f, 0.08f), false);
                _mb.Box("frame", new Vector3(h.Cx, H + 0.03f, h.Z1), new Vector3(h.X1 - h.X0 + 0.1f, 0.08f, 0.08f), false);
                _mb.Box("frame", new Vector3(h.X0, H + 0.03f, h.Cz), new Vector3(0.08f, 0.08f, h.Z1 - h.Z0), false);
                _mb.Box("frame", new Vector3(h.X1, H + 0.03f, h.Cz), new Vector3(0.08f, 0.08f, h.Z1 - h.Z0), false);
                _mb.Box("frame", new Vector3(h.Cx, H + 0.03f, h.Cz), new Vector3(0.05f, 0.06f, h.Z1 - h.Z0), false);
            }
        }

        private ShipInteractable MakeInteractable(GameObject host, string verb, string title, float reach = 2.4f, string icon = "inspect")
        {
            if (host.GetComponent<Collider>() == null) host.AddComponent<BoxCollider>();
            var it = host.AddComponent<ShipInteractable>();
            it.Verb = verb;
            it.Title = title;
            it.Icon = icon;
            it.Reach = reach;
            return it;
        }

        private GameObject Group(string name, Vector3 position, float yaw = 0f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return go;
        }

        /// <summary>別の物として動かす・調べる部品（まとめたメッシュに入れない）。</summary>
        private GameObject Piece(Transform parent, string name, string material, Vector3 localCenter, Vector3 size, Quaternion? rotation = null, bool collider = false)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localRotation = rotation ?? Quaternion.identity;
            go.transform.localScale = size;
            if (!collider) Object.Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = _materials.Get(material);
            return go;
        }

        private GameObject Primitive(Transform parent, PrimitiveType type, string name, string material, Vector3 localCenter, Vector3 scale, Quaternion? rotation = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            go.transform.localRotation = rotation ?? Quaternion.identity;
            go.transform.localScale = scale;
            Object.Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = _materials.Get(material);
            return go;
        }

        // ---- 土台 ----

        private void BuildPlatform()
        {
            // 鉄骨の床枠。すべてのコンテナと格納庫がこの上に載る
            _mb.Box("frame", new Vector3(0f, -0.32f, -1f), new Vector3(7.6f, 0.4f, 26.6f), false);
            for (float z = -13.6f; z <= 11.8f; z += 1.7f)
                _mb.Box("frame", new Vector3(0f, -0.62f, z), new Vector3(7.9f, 0.22f, 0.22f), false);
            _mb.Box("frame", new Vector3(-3.7f, -0.62f, -1f), new Vector3(0.24f, 0.24f, 26.8f), false);
            _mb.Box("frame", new Vector3(3.7f, -0.62f, -1f), new Vector3(0.24f, 0.24f, 26.8f), false);
            // 床下の水槽と燃料槽
            for (int i = 0; i < 3; i++)
            {
                Transform tank = Primitive(_root, PrimitiveType.Cylinder, "Tank " + i, i == 1 ? "paint_teal" : "paint_grey",
                    new Vector3(-1.8f + i * 1.8f, -1.15f, -2f), new Vector3(1.2f, 3.2f, 1.2f), Quaternion.Euler(90f, 0f, 0f)).transform;
                tank.SetParent(_root, true);
            }
            // 吊り下げた荷（網に包んだ木箱）
            _props.Place("cargo-intact", new Vector3(0f, -2.4f, 7.5f), 15f, new Vector3(1.6f, 1.1f, 1.6f), false);
        }

        // ---- 居住区（左舷 40ft、艦首側の端にシャワー） ----

        private void BuildQuarters()
        {
            Rect4 r = Quarters;
            Floor(new Rect4(r.X0, r.X1, r.Z0, ShowerZ), "plank_floor", ShipSurfaceKind.Wood);
            Floor(new Rect4(r.X0, r.X1, ShowerZ, r.Z1), "tile", ShipSurfaceKind.Tile);
            CeilingAndRoof(r, "plywood", "container_blue");

            // 外壁（左舷）: 寝床の窓・机の窓・シャワーの高窓
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X0, 0f, r.Z1), H, Vector3.right, "container_blue", "plywood",
                new Opening(1.3f, 2.3f, 1.0f, 1.75f, "glass"),
                new Opening(5.5f, 6.6f, 0.95f, 1.85f, "glass"),
                new Opening(8.5f, 9.6f, 1.0f, 1.75f, "glass"),
                new Opening(10.8f, 11.4f, 1.75f, 2.2f, "frosted"));
            // 艦首側の端
            Wall(new Vector3(r.X0, 0f, r.Z1), new Vector3(r.X1, 0f, r.Z1), H, Vector3.back, "container_blue", "tile");
            // 艦尾側の端（格納庫への扉）
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z0), H, Vector3.forward, "container_blue", "plywood",
                new Opening(1.36f, 2.26f, 0f, DoorTop));
            // シャワーの仕切り
            Wall(new Vector3(r.X0, 0f, ShowerZ), new Vector3(r.X1, 0f, ShowerZ), Ceil, Vector3.back, "plywood", "tile",
                new Opening(1.62f, 2.28f, 0f, DoorTop));
            // カーテン（シャワーの入口）
            _mb.Box("blanket_b", new Vector3(r.X0 + 1.95f, 1.2f, ShowerZ + 0.12f), new Vector3(0.66f, 1.7f, 0.02f), false);
            _mb.Box("chrome", new Vector3(r.X0 + 1.95f, 2.08f, ShowerZ + 0.12f), new Vector3(0.75f, 0.025f, 0.025f), false);

            // 自分の寝床（窓の下）
            BuildBed(new Vector3(r.X0 + 0.5f, 0f, 3.2f), "blanket_a", false);
            GameObject bedTrigger = Solid(new Vector3(r.X0 + 0.5f, 0.45f, 3.2f), new Vector3(0.95f, 0.9f, 2.0f));
            _ship.Bed = MakeInteractable(bedTrigger, "休む（セーブ）", "寝床", 2.4f, "bed");
            // 二段の寝台（荷物置き場になっている）
            BuildBed(new Vector3(r.X0 + 0.5f, 0f, -4.7f), "blanket_b", true);
            _props.Place("Shipping carton", new Vector3(r.X0 + 0.45f, 1.62f, -5.2f), 10f, new Vector3(0.5f, 0.35f, 0.4f), false);
            _props.Place("Document binders", new Vector3(r.X0 + 0.4f, 1.62f, -4.2f), 90f, new Vector3(0.3f, 0.3f, 0.4f), false);

            // 机と椅子（窓の前）
            float deskZ = r.Z0 + 6.05f;
            _mb.Box("plank", new Vector3(r.X0 + 0.36f, 0.74f, deskZ), new Vector3(0.62f, 0.04f, 1.3f));
            _mb.Box("frame", new Vector3(r.X0 + 0.36f, 0.37f, deskZ - 0.6f), new Vector3(0.56f, 0.72f, 0.04f), false);
            _mb.Box("frame", new Vector3(r.X0 + 0.36f, 0.37f, deskZ + 0.6f), new Vector3(0.56f, 0.72f, 0.04f), false);
            Solid(new Vector3(r.X0 + 0.36f, 0.38f, deskZ), new Vector3(0.62f, 0.76f, 1.3f));
            _props.Place("Desk lamp", new Vector3(r.X0 + 0.22f, 0.76f, deskZ + 0.45f), 120f, new Vector3(0f, 0.42f, 0f), false);
            _props.Place("Desk plant", new Vector3(r.X0 + 0.2f, 0.76f, deskZ - 0.48f), 0f, new Vector3(0f, 0.3f, 0f), false);
            _props.Place("Keyboard", new Vector3(r.X0 + 0.42f, 0.76f, deskZ), 90f, new Vector3(0f, 0f, 0.45f), false);
            _props.Place("Office chair", new Vector3(r.X0 + 0.95f, 0f, deskZ), 270f, new Vector3(0f, 0.95f, 0f));
            // 紙の束と湯呑み
            _mb.Box("paper", new Vector3(r.X0 + 0.44f, 0.765f, deskZ - 0.25f), new Vector3(0.22f, 0.01f, 0.3f), 8f, false);
            Transform mug = Primitive(_root, PrimitiveType.Cylinder, "Mug", "paint_cream", new Vector3(r.X0 + 0.56f, 0.8f, deskZ + 0.22f), new Vector3(0.08f, 0.05f, 0.08f)).transform;
            mug.name = "Mug";

            // ラジオ（棚の上）。曲を替える
            GameObject radio = Group("Radio", new Vector3(r.X1 - 0.24f, 1.18f, -0.4f), 270f);
            Piece(radio.transform, "Body", "paint_teal", Vector3.zero, new Vector3(0.36f, 0.22f, 0.14f));
            Piece(radio.transform, "Grille", "frame", new Vector3(-0.07f, 0f, -0.072f), new Vector3(0.16f, 0.16f, 0.01f));
            Piece(radio.transform, "Dial", "screen_amber", new Vector3(0.1f, 0.03f, -0.072f), new Vector3(0.1f, 0.05f, 0.01f));
            Piece(radio.transform, "Knob", "brass", new Vector3(0.1f, -0.06f, -0.075f), new Vector3(0.04f, 0.04f, 0.02f));
            Piece(radio.transform, "Antenna", "chrome", new Vector3(0.14f, 0.26f, 0f), new Vector3(0.008f, 0.32f, 0.008f), Quaternion.Euler(0f, 0f, -14f));
            radio.AddComponent<BoxCollider>().size = new Vector3(0.4f, 0.3f, 0.2f);
            _ship.Radio = MakeInteractable(radio, "曲を替える", "ラジオ", 2.4f, "radio");
            // 棚（ラジオの台）
            _mb.Box("plank", new Vector3(r.X1 - 0.2f, 1.05f, -0.4f), new Vector3(0.3f, 0.03f, 1.4f), false);
            _props.Place("Document binders", new Vector3(r.X1 - 0.2f, 1.07f, 0.05f), 270f, new Vector3(0f, 0.28f, 0f), false);

            // ロッカーと時計・敷物
            _props.Place("Utility cabinet", new Vector3(r.X1 - 0.32f, 0f, 2.9f), 270f, new Vector3(0.55f, 1.95f, 0.5f));
            _props.Place("Wall clock", new Vector3(r.X1 - 0.05f, 1.75f, 1.0f), 270f, new Vector3(0f, 0.32f, 0f), false);
            Rug("rug_red", new Vector3(r.Cx + 0.25f, 0.006f, 0.4f), new Vector3(1.3f, 0.012f, 2.2f));
            _props.Place("Floor lamp", new Vector3(r.X1 - 0.3f, 0f, -1.5f), 0f, new Vector3(0f, 1.6f, 0f));
            _props.Place("Round planter", new Vector3(r.X0 + 0.32f, 0f, -0.75f), 0f, new Vector3(0f, 0.7f, 0.45f));
            // 洗濯紐と干した布
            _mb.Box("chrome", new Vector3(r.Cx, 2.3f, -2.6f), new Vector3(2.2f, 0.01f, 0.01f), false);
            _mb.Box("blanket_b", new Vector3(r.Cx - 0.5f, 2.0f, -2.6f), new Vector3(0.45f, 0.6f, 0.01f), false);
            _mb.Box("paper", new Vector3(r.Cx + 0.3f, 2.05f, -2.6f), new Vector3(0.35f, 0.5f, 0.01f), false);

            // シャワー
            Vector3 head = new Vector3(r.X0 + 0.65f, 2.15f, 5.3f);
            _mb.Box("chrome", new Vector3(r.X0 + 0.08f, 1.6f, 5.3f), new Vector3(0.03f, 1.2f, 0.03f), false);
            _mb.Box("chrome", new Vector3(r.X0 + 0.35f, 2.2f, 5.3f), new Vector3(0.6f, 0.03f, 0.03f), false);
            _mb.Box("chrome", head, new Vector3(0.18f, 0.04f, 0.18f), false);
            _mb.Box("tile", new Vector3(r.X0 + 0.65f, 0.02f, 5.3f), new Vector3(0.9f, 0.04f, 0.9f), false);
            _mb.Box("chrome", new Vector3(r.X1 - 0.3f, 0.85f, 5.6f), new Vector3(0.45f, 0.12f, 0.35f), false);
            _mb.Box("frame", new Vector3(r.X1 - 0.3f, 1.55f, 5.92f), new Vector3(0.4f, 0.55f, 0.02f), false);
            GameObject showerTrigger = Solid(new Vector3(r.X0 + 0.6f, 1.0f, 5.3f), new Vector3(0.9f, 2f, 1.0f));
            _ship.Shower = MakeInteractable(showerTrigger, "湯を出す・止める", "シャワー", 2.4f, "shower");
            _ship.ShowerWater = CreateWater(head);
        }

        private void BuildBed(Vector3 footCenter, string blanket, bool bunk)
        {
            float x = footCenter.x, z = footCenter.z;
            float[] levels = bunk ? new[] { 0.36f, 1.5f } : new[] { 0.42f };
            foreach (float y in levels)
            {
                _mb.Box("frame", new Vector3(x, y - 0.04f, z), new Vector3(0.95f, 0.06f, 2.0f), false);
                _mb.Box("mattress", new Vector3(x, y + 0.06f, z), new Vector3(0.88f, 0.14f, 1.92f), false);
                _mb.Box(blanket, new Vector3(x + 0.02f, y + 0.14f, z - 0.25f), new Vector3(0.9f, 0.06f, 1.3f), false);
                _mb.Box("paper", new Vector3(x, y + 0.17f, z + 0.72f), new Vector3(0.55f, 0.1f, 0.32f), false);
            }
            float top = bunk ? 1.95f : 0.8f;
            foreach (float dz in new[] { -0.98f, 0.98f })
                foreach (float dx in new[] { -0.45f, 0.45f })
                    _mb.Box("frame", new Vector3(x + dx, top * 0.5f, z + dz), new Vector3(0.05f, top, 0.05f), false);
            if (bunk)
            {
                Solid(new Vector3(x, 1.0f, z), new Vector3(0.95f, 2.0f, 2.0f));
                for (int i = 0; i < 4; i++)
                    _mb.Box("chrome", new Vector3(x + 0.47f, 0.4f + i * 0.35f, z + 0.6f), new Vector3(0.03f, 0.025f, 0.35f), false);
                _mb.Box("chrome", new Vector3(x + 0.47f, 0.9f, z + 0.43f), new Vector3(0.03f, 1.8f, 0.025f), false);
                _mb.Box("chrome", new Vector3(x + 0.47f, 0.9f, z + 0.77f), new Vector3(0.03f, 1.8f, 0.025f), false);
            }
        }

        // ---- 厨房と食堂（中央 40ft） ----

        private void BuildGalley()
        {
            Rect4 r = Galley;
            Floor(new Rect4(r.X0, r.X1, 1.6f, r.Z1), "tile", ShipSurfaceKind.Tile);
            Floor(new Rect4(r.X0, r.X1, r.Z0, 1.6f), "plank_floor", ShipSurfaceKind.Wood);
            CeilingAndRoof(r, "paint_cream", "container_rust", new Rect4(-0.62f, 0.62f, -3.4f, -1.2f));

            // 居住区との壁（左舷側の継ぎ目）。扉は艦尾寄り
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X0, 0f, r.Z1), H, Vector3.right, "plywood", "paint_cream",
                new Opening(2.8f, 3.8f, 0f, DoorTop));
            // 倉庫との壁（右舷側の継ぎ目）
            Wall(new Vector3(r.X1, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z1), H, Vector3.left, "paint_grey", "paint_cream",
                new Opening(7.0f, 8.0f, 0f, DoorTop),
                new Opening(9.0f, 10.0f, 1.05f, 1.6f));
            // 艦橋への扉
            Wall(new Vector3(r.X0, 0f, r.Z1), new Vector3(r.X1, 0f, r.Z1), H, Vector3.back, "paint_grey", "paint_cream",
                new Opening(0.67f, 1.77f, 0f, DoorTop));
            // 格納庫への開口（コンテナの扉を開け放してある）
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z0), H, Vector3.forward, "container_rust", "paint_cream",
                new Opening(0.42f, 2.02f, 0f, 2.25f));
            OpenDoorLeaves(r, "container_rust", 0.85f);

            // 右舷側の調理台（コンロと流し）
            float cx = r.X1 - 0.33f;
            _mb.Box("paint_teal", new Vector3(cx, 0.43f, 3.95f), new Vector3(0.6f, 0.86f, 3.6f));
            _mb.Box("chrome", new Vector3(cx, 0.885f, 3.95f), new Vector3(0.64f, 0.03f, 3.64f), false);
            _mb.Box("frame", new Vector3(cx, 0.91f, 3.5f), new Vector3(0.52f, 0.02f, 0.62f), false);
            for (int i = 0; i < 4; i++)
            {
                Vector3 burner = new Vector3(cx + (i % 2 == 0 ? -0.12f : 0.12f), 0.925f, 3.36f + (i / 2) * 0.28f);
                _mb.Box("stove_glow", burner, new Vector3(0.14f, 0.01f, 0.14f), false);
            }
            _mb.Box("chrome", new Vector3(cx, 0.86f, 4.9f), new Vector3(0.44f, 0.08f, 0.5f), false); // 流し
            _mb.Box("frame", new Vector3(cx, 0.83f, 4.9f), new Vector3(0.38f, 0.04f, 0.44f), false);
            _mb.Box("chrome", new Vector3(r.X1 - 0.1f, 1.08f, 4.9f), new Vector3(0.03f, 0.35f, 0.03f), false);
            _mb.Box("chrome", new Vector3(r.X1 - 0.2f, 1.24f, 4.9f), new Vector3(0.22f, 0.025f, 0.025f), false);
            // 鍋とフライパン（コンロの上）
            Transform pot = Primitive(_root, PrimitiveType.Cylinder, "Pot", "chrome", new Vector3(cx - 0.12f, 1.0f, 3.36f), new Vector3(0.24f, 0.08f, 0.24f)).transform;
            pot.name = "Pot";
            Primitive(_root, PrimitiveType.Cylinder, "Pan", "frame", new Vector3(cx + 0.12f, 0.945f, 3.64f), new Vector3(0.26f, 0.015f, 0.26f));
            _ship.StoveSteam = CreateSteam(new Vector3(cx - 0.12f, 1.1f, 3.36f));
            // やかん（湯を沸かす）
            GameObject kettle = Group("Kettle", new Vector3(cx + 0.12f, 0.93f, 3.08f));
            Primitive(kettle.transform, PrimitiveType.Sphere, "Body", "brass", new Vector3(0f, 0.08f, 0f), new Vector3(0.18f, 0.15f, 0.18f));
            Piece(kettle.transform, "Spout", "brass", new Vector3(0f, 0.1f, -0.11f), new Vector3(0.03f, 0.03f, 0.1f), Quaternion.Euler(-30f, 0f, 0f));
            Piece(kettle.transform, "Handle", "frame", new Vector3(0f, 0.19f, 0f), new Vector3(0.02f, 0.04f, 0.14f));
            kettle.AddComponent<BoxCollider>().size = new Vector3(0.24f, 0.26f, 0.3f);
            _ship.Kettle = MakeInteractable(kettle, "湯を沸かす", "やかん", 2.4f, "kettle");
            // 壁の棚と吊るした道具
            _mb.Box("plank", new Vector3(r.X1 - 0.17f, 1.65f, 3.95f), new Vector3(0.3f, 0.03f, 3.4f), false);
            _mb.Box("chrome", new Vector3(r.X1 - 0.06f, 1.45f, 3.95f), new Vector3(0.02f, 0.02f, 3.0f), false);
            for (int i = 0; i < 6; i++)
                _mb.Box(i % 2 == 0 ? "chrome" : "frame", new Vector3(r.X1 - 0.08f, 1.3f, 2.7f + i * 0.45f), new Vector3(0.02f, 0.28f, 0.06f), false);
            for (int i = 0; i < 5; i++)
                _mb.Box(i % 3 == 0 ? "food_a" : i % 3 == 1 ? "food_c" : "paper", new Vector3(r.X1 - 0.18f, 1.75f, 2.6f + i * 0.6f), new Vector3(0.14f, 0.18f, 0.14f), false);
            // 調理ロボの吊り下げ軌道（天井）
            _mb.Box("frame", new Vector3(cx, Ceil - 0.06f, 3.95f), new Vector3(0.12f, 0.08f, 3.8f), false);

            // 左舷側の調理台（まな板・コーヒー）
            float px = r.X0 + 0.33f;
            _mb.Box("plank", new Vector3(px, 0.43f, 3.5f), new Vector3(0.6f, 0.86f, 2.8f));
            _mb.Box("plank_floor", new Vector3(px, 0.885f, 3.5f), new Vector3(0.64f, 0.03f, 2.84f), false);
            _mb.Box("plank", new Vector3(px + 0.02f, 0.912f, 2.75f), new Vector3(0.34f, 0.025f, 0.46f), false); // まな板
            _mb.Box("food_c", new Vector3(px + 0.06f, 0.95f, 2.65f), new Vector3(0.09f, 0.05f, 0.09f), false);
            _mb.Box("food_b", new Vector3(px - 0.05f, 0.945f, 2.85f), new Vector3(0.07f, 0.045f, 0.07f), false);
            _props.Place("Espresso machine", new Vector3(px - 0.02f, 0.9f, 3.65f), 90f, new Vector3(0.42f, 0.45f, 0f), false);
            _props.Place("Cup stack", new Vector3(px - 0.05f, 0.9f, 4.15f), 0f, new Vector3(0f, 0.22f, 0f), false);
            _props.Place("Bottle tray", new Vector3(px - 0.05f, 0.9f, 4.6f), 90f, new Vector3(0f, 0f, 0.4f), false);
            _mb.Box("plank", new Vector3(r.X0 + 0.17f, 1.6f, 3.5f), new Vector3(0.3f, 0.03f, 2.6f), false);
            for (int i = 0; i < 6; i++)
                _mb.Box(i % 2 == 0 ? "paint_cream" : "food_a", new Vector3(r.X0 + 0.16f, 1.7f, 2.4f + i * 0.4f), new Vector3(0.12f, 0.16f, 0.12f), false);
            _props.Place("Fire extinguisher", new Vector3(r.X0 + 0.15f, 0f, 5.75f), 90f, new Vector3(0f, 0.55f, 0f));

            // 食堂: 右舷側の壁に付けた長い卓と丸椅子
            float tx = r.X1 - 0.42f;
            _mb.Box("plank", new Vector3(tx, 0.75f, -2.7f), new Vector3(0.78f, 0.05f, 4.0f));
            _mb.Box("frame", new Vector3(tx - 0.3f, 0.37f, -4.5f), new Vector3(0.05f, 0.72f, 0.05f), false);
            _mb.Box("frame", new Vector3(tx - 0.3f, 0.37f, -0.9f), new Vector3(0.05f, 0.72f, 0.05f), false);
            Solid(new Vector3(tx, 0.4f, -2.7f), new Vector3(0.78f, 0.8f, 4.0f));
            for (int i = 0; i < 4; i++)
                _props.Place("Bistro stool", new Vector3(r.X1 - 1.05f, 0f, -4.2f + i * 1.0f), 0f, new Vector3(0f, 0.68f, 0f), false);
            _props.Place("Cup stack", new Vector3(tx, 0.775f, -1.4f), 0f, new Vector3(0f, 0.16f, 0f), false);
            _mb.Box("food_a", new Vector3(tx + 0.05f, 0.8f, -3.0f), new Vector3(0.24f, 0.05f, 0.24f), false);
            Rug("rug_blue", new Vector3(r.Cx, 0.006f, -2.7f), new Vector3(1.6f, 0.012f, 3.6f));
            _props.Place("Water cooler", new Vector3(r.X0 + 0.25f, 0f, -0.9f), 90f, new Vector3(0f, 1.25f, 0.38f));
            _props.Place("Desk plant", new Vector3(tx, 0.775f, -4.3f), 0f, new Vector3(0f, 0.3f, 0f), false);
            _props.Place("Whiteboard", new Vector3(r.X0 + 0.04f, 0.9f, 0.6f), 90f, new Vector3(0f, 0.9f, 1.3f), false);
        }

        /// <summary>コンテナの艦尾側の扉を外へ開け放した 2 枚の板（飾り）。</summary>
        private void OpenDoorLeaves(Rect4 r, string material, float leafWidth)
        {
            float z = r.Z0 - 0.02f;
            float w = r.X1 - r.X0;
            float leaf = Mathf.Min(leafWidth, w * 0.5f);
            // 蝶番の位置で 100 度ほど開いた板
            Vector3 hingeL = new Vector3(r.X0 + 0.02f, 0f, z);
            Vector3 hingeR = new Vector3(r.X1 - 0.02f, 0f, z);
            Quaternion rl = Quaternion.Euler(0f, -100f, 0f);
            Quaternion rr = Quaternion.Euler(0f, 100f, 0f);
            _mb.BoxRotated(material, hingeL + rl * new Vector3(leaf * 0.5f, 1.38f, -0.03f), new Vector3(leaf, 2.6f, 0.05f), rl);
            _mb.BoxRotated(material, hingeR + rr * new Vector3(-leaf * 0.5f, 1.38f, -0.03f), new Vector3(leaf, 2.6f, 0.05f), rr);
            // 閉め金の棒
            _mb.BoxRotated("frame", hingeL + rl * new Vector3(leaf * 0.6f, 1.38f, -0.08f), new Vector3(0.03f, 2.5f, 0.03f), rl);
            _mb.BoxRotated("frame", hingeR + rr * new Vector3(-leaf * 0.6f, 1.38f, -0.08f), new Vector3(0.03f, 2.5f, 0.03f), rr);
        }

        // ---- 倉庫・資材室（右舷 40ft） ----

        private void BuildStorage()
        {
            Rect4 r = Storage;
            Floor(r, "steel_floor", ShipSurfaceKind.Metal);
            CeilingAndRoof(r, "paint_grey", "container_green");
            Wall(new Vector3(r.X1, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z1), H, Vector3.left, "container_green", "paint_grey",
                new Opening(5.0f, 6.0f, 1.6f, 2.15f, "glass"));
            Wall(new Vector3(r.X0, 0f, r.Z1), new Vector3(r.X1, 0f, r.Z1), H, Vector3.back, "container_green", "paint_grey",
                new Opening(0.8f, 1.6f, 1.5f, 2.1f, "glass"));
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z0), H, Vector3.forward, "container_green", "paint_grey",
                new Opening(0.18f, 1.18f, 0f, DoorTop + 0.15f));

            // 外壁沿いの棚
            float sx = r.X1 - 0.33f;
            _props.Place("Product shelving", new Vector3(sx, 0f, -4.3f), 270f, new Vector3(0.55f, 2.1f, 2.0f));
            _props.Place("Spare storage rack", new Vector3(sx, 0f, -1.7f), 270f, new Vector3(0.55f, 2.1f, 2.0f));
            _props.Place("Product shelving", new Vector3(sx, 0f, 1.6f), 270f, new Vector3(0.55f, 2.1f, 2.0f));
            _props.Place("Spare storage rack", new Vector3(sx, 0f, 4.3f), 270f, new Vector3(0.55f, 2.1f, 2.0f));
            // 継ぎ目側に積んだ箱と樽
            float wx = r.X0 + 0.45f;
            _props.Place("plank_closed_1m", new Vector3(wx, 0f, -4.9f), 0f, new Vector3(0.72f, 0f, 0.72f));
            _props.Place("lid_open_1m", new Vector3(wx, 0.72f, -4.9f), 12f, new Vector3(0.6f, 0f, 0.6f), false);
            _props.Place("upright_closed", new Vector3(wx - 0.05f, 0f, -3.9f), 0f, new Vector3(0f, 0.9f, 0.55f));
            _props.Place("upright_open_filled", new Vector3(wx - 0.05f, 0f, -3.3f), 40f, new Vector3(0f, 0.9f, 0.55f));
            _props.Place("Steel bin pair", new Vector3(wx, 0f, 3.6f), 90f, new Vector3(0f, 0f, 0.7f));
            _props.Place("framed_xbrace_1m", new Vector3(wx, 0f, 4.9f), 0f, new Vector3(0.75f, 0f, 0.75f));
            _props.Place("Shipping carton", new Vector3(wx, 0.75f, 4.9f), 20f, new Vector3(0.55f, 0f, 0.45f), false);
            _props.Place("Breaker panel", new Vector3(r.X0 + 0.04f, 1.1f, -0.3f), 90f, new Vector3(0f, 0.75f, 0f), false);
            _props.Place("Hand truck", new Vector3(wx - 0.1f, 0f, -2.0f), 75f, new Vector3(0f, 1.15f, 0f));
            _props.Place("Mop bucket", new Vector3(wx - 0.05f, 0f, 0.5f), 0f, new Vector3(0f, 0.5f, 0f));
            _props.Place("Service pipe bundle", new Vector3(r.X0 + 0.25f, Ceil - 0.28f, 0f), 0f, new Vector3(0f, 0.25f, 11.0f), false);
            // 作業灯と在庫の札
            for (int i = 0; i < 4; i++)
                _mb.Box("paper", new Vector3(sx - 0.29f, 1.35f, -4.3f + i * 2.8f), new Vector3(0.01f, 0.12f, 0.2f), false);
        }

        // ---- 艦橋（艦首 20ft） ----

        private void BuildBridge()
        {
            Rect4 r = Bridge;
            Floor(r, "steel_floor", ShipSurfaceKind.Metal);
            CeilingAndRoof(r, "paint_grey", "container_white");
            Wall(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X0, 0f, r.Z1), H, Vector3.right, "container_white", "paint_grey",
                new Opening(0.9f, 5.6f, 0.95f, 2.2f, "glass"));
            Wall(new Vector3(r.X1, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z1), H, Vector3.left, "container_white", "paint_grey",
                new Opening(0.9f, 5.6f, 0.95f, 2.2f, "glass"));
            Wall(new Vector3(r.X0, 0f, r.Z1), new Vector3(r.X1, 0f, r.Z1), H, Vector3.back, "container_white", "paint_grey",
                new Opening(0.2f, 2.24f, 0.85f, 2.35f, "glass"));

            // 航路端末（地図を見る端末）。前の窓の前に斜めの画面
            GameObject console = Group("Route Terminal", new Vector3(0f, 0f, r.Z1 - 0.62f));
            Piece(console.transform, "Desk", "paint_grey", new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 0.6f));
            Piece(console.transform, "Top", "frame", new Vector3(0f, 0.915f, -0.05f), new Vector3(1.56f, 0.03f, 0.7f));
            Piece(console.transform, "Bezel", "frame", new Vector3(0f, 1.32f, 0.08f), new Vector3(1.2f, 0.74f, 0.05f), Quaternion.Euler(-18f, 0f, 0f));
            GameObject screen = Piece(console.transform, "Screen", "screen_amber", new Vector3(0f, 1.32f, 0.05f), new Vector3(1.1f, 0.64f, 0.01f), Quaternion.Euler(-18f, 0f, 0f));
            _ship.TerminalScreen = screen.GetComponent<Renderer>();
            // 画面の材質はこの物だけのもの（地図の絵を貼る）
            _ship.TerminalScreen.material = new Material(_materials.Get("screen_amber"));
            Piece(console.transform, "Keys", "robot_dark", new Vector3(0f, 0.94f, -0.22f), new Vector3(0.7f, 0.025f, 0.2f));
            Piece(console.transform, "Lever", "brass", new Vector3(0.6f, 1.02f, -0.18f), new Vector3(0.03f, 0.18f, 0.03f), Quaternion.Euler(-20f, 0f, 0f));
            Piece(console.transform, "Lamp", "screen_teal", new Vector3(-0.6f, 0.94f, -0.2f), new Vector3(0.05f, 0.02f, 0.05f));
            Piece(console.transform, "Lamp2", "screen_red", new Vector3(-0.5f, 0.94f, -0.2f), new Vector3(0.05f, 0.02f, 0.05f));
            console.AddComponent<BoxCollider>().center = new Vector3(0f, 0.85f, 0f);
            console.GetComponent<BoxCollider>().size = new Vector3(1.5f, 1.7f, 0.7f);
            _ship.Terminal = MakeInteractable(console, "端末を使う", "航路端末", 2.6f, "terminal");
            var view = new GameObject("Terminal View");
            view.transform.SetParent(console.transform, false);
            view.transform.localPosition = new Vector3(0f, 1.5f, -0.75f);
            view.transform.localRotation = Quaternion.Euler(16f, 0f, 0f);
            _ship.TerminalView = view.transform;
            _props.Place("Office chair", new Vector3(0f, 0f, r.Z1 - 1.55f), 180f, new Vector3(0f, 1.0f, 0f));

            // 両側の計器台
            for (int s = -1; s <= 1; s += 2)
            {
                float x = s * (W * 0.5f - 0.3f);
                _mb.Box("paint_grey", new Vector3(x, 0.42f, 8.8f), new Vector3(0.5f, 0.84f, 2.6f));
                _mb.Box("frame", new Vector3(x, 0.855f, 8.8f), new Vector3(0.54f, 0.03f, 2.64f), false);
                _props.Place("Monitor", new Vector3(x, 0.87f, 8.2f), s < 0 ? 90f : 270f, new Vector3(0f, 0.42f, 0f), false);
                _props.Place("Keyboard", new Vector3(x + s * -0.05f, 0.87f, 8.9f), s < 0 ? 90f : 270f, new Vector3(0f, 0f, 0.4f), false);
                for (int i = 0; i < 5; i++)
                    _mb.Box(i % 2 == 0 ? "screen_teal" : "screen_amber", new Vector3(x + s * -0.1f, 0.875f, 9.4f + i * 0.12f), new Vector3(0.05f, 0.01f, 0.05f), false);
            }
            _props.Place("Computer tower", new Vector3(-0.8f, 0f, 7.0f), 90f, new Vector3(0f, 0.45f, 0f));
            _props.Place("Wall clock", new Vector3(0.75f, 2.2f, r.Z0 + 0.06f), 0f, new Vector3(0f, 0.28f, 0f), false);
            // 海図の板と真鍮の羅針盤
            _mb.Box("paper", new Vector3(-0.75f, 1.55f, r.Z0 + 0.05f), new Vector3(0.6f, 0.45f, 0.01f), false);
            _mb.Box("brass", new Vector3(0.55f, 0.95f, r.Z1 - 0.62f), new Vector3(0.12f, 0.05f, 0.12f), false);
            Rug("rug_blue", new Vector3(0f, 0.006f, 9.3f), new Vector3(1.1f, 0.012f, 2.2f));
        }

        /// <summary>コンテナらしさ（四隅の柱・上下の桁・扉の閉め金・識別の札）。</summary>
        private void BuildContainerDetails()
        {
            Rect4[] boxes = { Quarters, Galley, Storage, Bridge };
            string[] paint = { "container_blue", "container_rust", "container_green", "container_white" };
            for (int i = 0; i < boxes.Length; i++)
            {
                Rect4 r = boxes[i];
                foreach (float x in new[] { r.X0, r.X1 })
                    foreach (float z in new[] { r.Z0, r.Z1 })
                        _mb.Box("frame", new Vector3(x, H * 0.5f, z), new Vector3(0.16f, H + 0.02f, 0.16f), false);
                // 外側に面した長手の桁
                if (i == 0) Rails(new Vector3(r.X0 - 0.04f, 0f, r.Cz), new Vector3(0.1f, 0f, r.Z1 - r.Z0));
                if (i == 2) Rails(new Vector3(r.X1 + 0.04f, 0f, r.Cz), new Vector3(0.1f, 0f, r.Z1 - r.Z0));
                if (i == 3)
                {
                    Rails(new Vector3(r.X0 - 0.04f, 0f, r.Cz), new Vector3(0.1f, 0f, r.Z1 - r.Z0));
                    Rails(new Vector3(r.X1 + 0.04f, 0f, r.Cz), new Vector3(0.1f, 0f, r.Z1 - r.Z0));
                }
                // 角金具（隅金具の穴の印）
                foreach (float x in new[] { r.X0, r.X1 })
                    foreach (float z in new[] { r.Z0, r.Z1 })
                        _mb.Box("rubber", new Vector3(x, H - 0.08f, z), new Vector3(0.18f, 0.12f, 0.18f), false);
            }
            // 識別の札（外板に貼った板）
            _mb.Box("paper", new Vector3(Quarters.X0 - 0.03f, 2.35f, -4.5f), new Vector3(0.01f, 0.3f, 0.9f), false);
            _mb.Box("paper", new Vector3(Storage.X1 + 0.03f, 2.35f, 3.5f), new Vector3(0.01f, 0.3f, 0.9f), false);
        }

        private void Rails(Vector3 center, Vector3 size)
        {
            _mb.Box("frame", new Vector3(center.x, 0.08f, center.z), new Vector3(size.x, 0.16f, size.z), false);
            _mb.Box("frame", new Vector3(center.x, H - 0.08f, center.z), new Vector3(size.x, 0.16f, size.z), false);
        }

        // ---- 格納庫（艦尾、鉄骨と帆布の屋根） ----

        private void BuildHangar()
        {
            Rect4 r = Hangar;
            Floor(r, "grating", ShipSurfaceKind.Grating);
            // 手すり（両舷と艦尾）
            Railing(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X0, 0f, r.Z1), 0f);
            Railing(new Vector3(r.X1, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z1), 0f);
            Railing(new Vector3(r.X0, 0f, r.Z0), new Vector3(r.X1, 0f, r.Z0), 0f);
            // 屋根の骨と帆布
            // 屋根は階段を上り切った人の頭より高く（展望デッキの床 2.94 m + 目の高さ）
            const float roof = 5.0f;
            for (int i = 0; i <= 3; i++)
            {
                float z = Mathf.Lerp(r.Z0, r.Z1, i / 3f);
                _mb.Box("frame", new Vector3(r.X0 + 0.08f, roof * 0.5f, z), new Vector3(0.14f, roof, 0.14f), false);
                _mb.Box("frame", new Vector3(r.X1 - 0.08f, roof * 0.5f, z), new Vector3(0.14f, roof, 0.14f), false);
                _mb.Box("frame", new Vector3(0f, roof, z), new Vector3(7.4f, 0.14f, 0.14f), false);
                Solid(new Vector3(r.X0 + 0.08f, roof * 0.5f, z), new Vector3(0.14f, roof, 0.14f));
                Solid(new Vector3(r.X1 - 0.08f, roof * 0.5f, z), new Vector3(0.14f, roof, 0.14f));
            }
            float slope = 12f;
            _mb.BoxRotated("canvas", new Vector3(-1.85f, roof + 0.45f, (r.Z0 + r.Z1) * 0.5f), new Vector3(3.9f, 0.03f, 8.4f), Quaternion.Euler(0f, 0f, slope));
            _mb.BoxRotated("canvas", new Vector3(1.85f, roof + 0.45f, (r.Z0 + r.Z1) * 0.5f), new Vector3(3.9f, 0.03f, 8.4f), Quaternion.Euler(0f, 0f, -slope));
            _mb.Box("frame", new Vector3(0f, roof + 0.85f, (r.Z0 + r.Z1) * 0.5f), new Vector3(0.12f, 0.12f, 8.4f), false);

            // 展望デッキへの階段（右舷側、艦尾から艦首へ上る）
            const int steps = 15;
            const float run = 0.45f;
            float x0 = 2.62f, x1 = 3.56f;
            float zStart = r.Z1 - steps * run;
            float rise = DeckY / steps;
            for (int i = 0; i < steps; i++)
            {
                float z = zStart + (i + 0.5f) * run;
                _mb.Box("grating", new Vector3((x0 + x1) * 0.5f, (i + 1) * rise - 0.025f, z), new Vector3(x1 - x0, 0.05f, run - 0.02f), false);
            }
            float stairLen = Mathf.Sqrt(steps * run * steps * run + DeckY * DeckY);
            float angle = Mathf.Atan2(DeckY, steps * run) * Mathf.Rad2Deg;
            Vector3 mid = new Vector3((x0 + x1) * 0.5f, DeckY * 0.5f - 0.06f, zStart + steps * run * 0.5f);
            _mb.BoxRotated("frame", mid + new Vector3(-(x1 - x0) * 0.5f, 0f, 0f), new Vector3(0.05f, 0.25f, stairLen), Quaternion.Euler(-angle, 0f, 0f));
            _mb.BoxRotated("frame", mid + new Vector3((x1 - x0) * 0.5f, 0f, 0f), new Vector3(0.05f, 0.25f, stairLen), Quaternion.Euler(-angle, 0f, 0f));
            var ramp = new GameObject("Stair Ramp");
            ramp.transform.SetParent(_root, false);
            ramp.transform.localPosition = mid;
            ramp.transform.localRotation = Quaternion.Euler(-angle, 0f, 0f);
            ramp.AddComponent<BoxCollider>().size = new Vector3(x1 - x0, 0.1f, stairLen);
            ramp.AddComponent<ShipSurface>().Kind = ShipSurfaceKind.Grating;
            // 階段の内側の手すり
            Vector3 railMid = mid + new Vector3(-(x1 - x0) * 0.5f, 0.95f, 0f);
            _mb.BoxRotated("frame", railMid, new Vector3(0.04f, 0.04f, stairLen), Quaternion.Euler(-angle, 0f, 0f));
            Solid(new Vector3(x0 - 0.02f, DeckY * 0.5f + 0.5f, mid.z), new Vector3(0.04f, DeckY + 1f, steps * run - 0.4f));

            // バギー（整備中）
            BuildBuggy(new Vector3(-1.3f, 0f, -10.6f), 8f);
            // 作業台と道具・ドローンの台
            _props.Place("Workshop bench", new Vector3(r.X0 + 0.45f, 0f, -7.6f), 90f, new Vector3(0.7f, 0f, 1.8f));
            _props.Place("Desk lamp", new Vector3(r.X0 + 0.35f, 0.92f, -8.2f), 60f, new Vector3(0f, 0.4f, 0f), false);
            BuildParkedDrone(new Vector3(r.X0 + 0.45f, 0.93f, -7.2f));
            // タイヤの山・樽・木箱・パレット
            for (int i = 0; i < 3; i++)
                Primitive(_root, PrimitiveType.Cylinder, "Tyre " + i, "rubber", new Vector3(r.X0 + 0.55f, 0.12f + i * 0.24f, -12.8f), new Vector3(0.9f, 0.12f, 0.9f));
            Solid(new Vector3(r.X0 + 0.55f, 0.36f, -12.8f), new Vector3(0.9f, 0.72f, 0.9f));
            _props.Place("Pallet", new Vector3(1.0f, 0f, -13.1f), 0f, new Vector3(1.2f, 0f, 1.0f));
            _props.Place("plank_closed_1m", new Vector3(0.75f, 0.15f, -13.2f), 6f, new Vector3(0.65f, 0f, 0.65f));
            _props.Place("upright_closed", new Vector3(1.45f, 0.15f, -13.05f), 0f, new Vector3(0f, 0.85f, 0.5f));
            _props.Place("upright_closed", new Vector3(2.1f, 0f, -12.9f), 0f, new Vector3(0f, 0.85f, 0.5f));
            _props.Place("long_crate_15x05m", new Vector3(-1.2f, 0f, -13.4f), 90f, new Vector3(0f, 0f, 1.5f));
            _props.Place("Fire extinguisher", new Vector3(r.X0 + 0.25f, 0f, -6.4f), 90f, new Vector3(0f, 0.55f, 0f));
            _props.Place("Roof air conditioner", new Vector3(2.0f, 0f, -6.7f), 180f, new Vector3(0.7f, 0f, 0f));
            // 吊り下げた作業灯
            _mb.Box("lamp_warm", new Vector3(-1.2f, roof - 0.35f, -9f), new Vector3(0.5f, 0.06f, 0.18f), false);
            _mb.Box("lamp_warm", new Vector3(1.2f, roof - 0.35f, -11.5f), new Vector3(0.5f, 0.06f, 0.18f), false);
            _mb.Box("chrome", new Vector3(-1.2f, roof - 0.17f, -9f), new Vector3(0.01f, 0.34f, 0.01f), false);
            _mb.Box("chrome", new Vector3(1.2f, roof - 0.17f, -11.5f), new Vector3(0.01f, 0.34f, 0.01f), false);
            // 降下口（床の黄黒の縞）
            _props.Place("Loading stripes", new Vector3(0.4f, 0.005f, -10.2f), 0f, new Vector3(2.0f, 0f, 2.0f), false);
        }

        private void Railing(Vector3 a, Vector3 b, float baseY, float gapFrom = -1f, float gapTo = -1f)
        {
            Vector3 dir = b - a;
            dir.y = 0f;
            float len = dir.magnitude;
            dir /= len;
            float yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
            var spans = new List<Vector2>();
            if (gapFrom >= 0f)
            {
                if (gapFrom > 0.01f) spans.Add(new Vector2(0f, gapFrom));
                if (gapTo < len - 0.01f) spans.Add(new Vector2(gapTo, len));
            }
            else spans.Add(new Vector2(0f, len));
            foreach (Vector2 s in spans)
            {
                float l = s.y - s.x;
                Vector3 c = a + dir * ((s.x + s.y) * 0.5f);
                _mb.Box("frame", c + Vector3.up * (baseY + 1.08f), new Vector3(0.05f, 0.05f, l), yaw, false);
                _mb.Box("frame", c + Vector3.up * (baseY + 0.55f), new Vector3(0.03f, 0.03f, l), yaw, false);
                _mb.Box("frame", c + Vector3.up * (baseY + 0.06f), new Vector3(0.02f, 0.12f, l), yaw, false);
                int posts = Mathf.Max(1, Mathf.RoundToInt(l / 1.2f));
                for (int i = 0; i <= posts; i++)
                    _mb.Box("frame", a + dir * (s.x + l * i / posts) + Vector3.up * (baseY + 0.54f), new Vector3(0.05f, 1.08f, 0.05f), yaw, false);
                Solid(c + Vector3.up * (baseY + 0.6f), new Vector3(0.08f, 1.2f, l), yaw);
            }
        }

        private void BuildBuggy(Vector3 at, float yaw)
        {
            GameObject buggy = Group("Buggy", at, yaw);
            Transform t = buggy.transform;
            Piece(t, "Chassis", "paint_teal", new Vector3(0f, 0.55f, 0f), new Vector3(1.5f, 0.2f, 2.6f));
            Piece(t, "Seat", "cushion", new Vector3(0f, 0.75f, -0.15f), new Vector3(0.9f, 0.18f, 0.6f));
            Piece(t, "Back", "cushion", new Vector3(0f, 1.0f, -0.45f), new Vector3(0.9f, 0.45f, 0.12f), Quaternion.Euler(-12f, 0f, 0f));
            Piece(t, "Hood", "paint_teal", new Vector3(0f, 0.72f, 0.95f), new Vector3(1.3f, 0.2f, 0.7f), Quaternion.Euler(8f, 0f, 0f));
            foreach (float x in new[] { -0.7f, 0.7f })
            {
                Piece(t, "Roll Bar", "frame", new Vector3(x, 1.25f, -0.55f), new Vector3(0.06f, 1.2f, 0.06f));
                Piece(t, "Roll Bar Front", "frame", new Vector3(x, 1.2f, 0.3f), new Vector3(0.05f, 1.1f, 0.05f), Quaternion.Euler(-22f, 0f, 0f));
            }
            Piece(t, "Roll Top", "frame", new Vector3(0f, 1.84f, -0.4f), new Vector3(1.46f, 0.06f, 0.06f));
            Piece(t, "Wheel Spine", "frame", new Vector3(0f, 0.95f, 0.35f), new Vector3(0.05f, 0.05f, 0.4f), Quaternion.Euler(-40f, 0f, 0f));
            Primitive(t, PrimitiveType.Cylinder, "Steering", "rubber", new Vector3(0f, 1.1f, 0.2f), new Vector3(0.36f, 0.02f, 0.36f), Quaternion.Euler(-50f, 0f, 0f));
            foreach (float x in new[] { -0.78f, 0.78f })
                foreach (float z in new[] { -0.9f, 0.95f })
                {
                    Primitive(t, PrimitiveType.Cylinder, "Wheel", "rubber", new Vector3(x, 0.36f, z), new Vector3(0.72f, 0.14f, 0.72f), Quaternion.Euler(0f, 0f, 90f));
                    Primitive(t, PrimitiveType.Cylinder, "Hub", "chrome", new Vector3(x * 1.09f, 0.36f, z), new Vector3(0.24f, 0.02f, 0.24f), Quaternion.Euler(0f, 0f, 90f));
                }
            Piece(t, "Spare", "rubber", new Vector3(0f, 0.95f, -1.2f), new Vector3(0.6f, 0.6f, 0.16f));
            Piece(t, "Jerrycan", "screen_red", new Vector3(0.5f, 0.8f, -1.15f), new Vector3(0.2f, 0.3f, 0.12f));
            // 前照灯・バンパー・サスアーム・排気管
            Piece(t, "Bullbar", "frame", new Vector3(0f, 0.56f, 1.38f), new Vector3(1.36f, 0.16f, 0.06f));
            Piece(t, "Headlight L", "lamp_warm", new Vector3(-0.46f, 0.72f, 1.31f), new Vector3(0.16f, 0.1f, 0.05f));
            Piece(t, "Headlight R", "lamp_warm", new Vector3(0.46f, 0.72f, 1.31f), new Vector3(0.16f, 0.1f, 0.05f));
            foreach (float x in new[] { -0.52f, 0.52f })
                foreach (float z in new[] { -0.9f, 0.95f })
                    Piece(t, "Wishbone", "frame", new Vector3(x, 0.44f, z), new Vector3(0.52f, 0.05f, 0.06f), Quaternion.Euler(0f, 0f, x > 0f ? -12f : 12f));
            Primitive(t, PrimitiveType.Cylinder, "Exhaust", "chrome", new Vector3(-0.48f, 0.52f, -1.32f), new Vector3(0.08f, 0.24f, 0.08f), Quaternion.Euler(78f, 0f, 0f));
            var box = buggy.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.8f, 0f);
            box.size = new Vector3(1.7f, 1.6f, 2.9f);
            _ship.Buggy = MakeInteractable(buggy, "様子を見る", "バギー", 2.6f, "buggy");
        }

        private void BuildParkedDrone(Vector3 at)
        {
            GameObject drone = Group("Parked Drone", at, 30f);
            Transform t = drone.transform;
            Piece(t, "Body", "robot_white", new Vector3(0f, 0.1f, 0f), new Vector3(0.3f, 0.09f, 0.3f));
            Piece(t, "Canopy", "paint_teal", new Vector3(0f, 0.155f, 0f), new Vector3(0.22f, 0.03f, 0.24f));
            Piece(t, "Camera", "robot_dark", new Vector3(0f, 0.045f, 0.16f), new Vector3(0.08f, 0.08f, 0.06f));
            Primitive(t, PrimitiveType.Sphere, "Lens", "glass", new Vector3(0f, 0.045f, 0.195f), new Vector3(0.045f, 0.045f, 0.02f));
            Piece(t, "StatusLED", "screen_teal", new Vector3(0f, 0.165f, -0.09f), new Vector3(0.06f, 0.015f, 0.02f));
            foreach (float x in new[] { -0.14f, 0.14f })
            {
                Piece(t, "Skid", "frame", new Vector3(x, 0.01f, 0f), new Vector3(0.02f, 0.02f, 0.34f));
                Piece(t, "StrutF", "frame", new Vector3(x, 0.055f, 0.09f), new Vector3(0.02f, 0.08f, 0.02f));
                Piece(t, "StrutB", "frame", new Vector3(x, 0.055f, -0.09f), new Vector3(0.02f, 0.08f, 0.02f));
            }
            for (int i = 0; i < 4; i++)
            {
                Quaternion q = Quaternion.Euler(0f, 45f + i * 90f, 0f);
                Piece(t, "Arm", "robot_dark", q * new Vector3(0f, 0.11f, 0.24f), new Vector3(0.03f, 0.02f, 0.3f), q);
                Primitive(t, PrimitiveType.Cylinder, "Motor", "brass", q * new Vector3(0f, 0.125f, 0.38f), new Vector3(0.05f, 0.02f, 0.05f));
                Piece(t, "Rotor", "frame", q * new Vector3(0f, 0.14f, 0.38f), new Vector3(0.24f, 0.005f, 0.025f), q * Quaternion.Euler(0f, i * 35f, 0f));
            }
        }

        // ---- 展望デッキ（屋根の上） ----

        private void BuildDeck()
        {
            float y = H;
            // 木の床板（屋根に敷いた簀の子）
            var deckAreas = new[]
            {
                new Rect4(-3.6f, 3.6f, -5.95f, -3.45f),
                new Rect4(-3.6f, 3.6f, -1.15f, 5.95f),
                new Rect4(-3.6f, -0.66f, -3.45f, -1.15f),
                new Rect4(0.66f, 3.6f, -3.45f, -1.15f),
                new Rect4(-1.16f, 1.16f, 6.05f, 11.9f),
            };
            foreach (Rect4 a in deckAreas)
            {
                Vector3 c = new Vector3(a.Cx, y + 0.02f, a.Cz);
                Vector3 s = new Vector3(a.X1 - a.X0, 0.04f, a.Z1 - a.Z0);
                _mb.Box("plank_floor", c, s, false);
                Solid(c, s, 0f, ShipSurfaceKind.Wood);
            }
            // 手すり。階段の上り口（右舷の艦尾側）は開ける
            Railing(new Vector3(-3.66f, 0f, -6f), new Vector3(3.66f, 0f, -6f), DeckY, 6.28f, 7.32f);
            Railing(new Vector3(-3.66f, 0f, -6f), new Vector3(-3.66f, 0f, 6f), DeckY);
            Railing(new Vector3(3.66f, 0f, -6f), new Vector3(3.66f, 0f, 6f), DeckY);
            Railing(new Vector3(-3.66f, 0f, 6f), new Vector3(-1.22f, 0f, 6f), DeckY);
            Railing(new Vector3(1.22f, 0f, 6f), new Vector3(3.66f, 0f, 6f), DeckY);
            Railing(new Vector3(-1.22f, 0f, 6f), new Vector3(-1.22f, 0f, 12f), DeckY);
            Railing(new Vector3(1.22f, 0f, 6f), new Vector3(1.22f, 0f, 12f), DeckY);
            Railing(new Vector3(-1.22f, 0f, 12f), new Vector3(1.22f, 0f, 12f), DeckY);

            // くつろぐ場所（左舷を向いた寝椅子と卓・鉢植え）
            _props.Place("Lounge chair", new Vector3(-2.4f, DeckY, 1.4f), 270f, new Vector3(0f, 0.85f, 0f));
            _props.Place("Lounge chair", new Vector3(-2.4f, DeckY, 3.0f), 260f, new Vector3(0f, 0.85f, 0f));
            _props.Place("Low coffee table", new Vector3(-1.3f, DeckY, 2.2f), 0f, new Vector3(0f, 0.42f, 0f));
            _props.Place("Cup stack", new Vector3(-1.3f, DeckY + 0.42f, 2.1f), 0f, new Vector3(0f, 0.12f, 0f), false);
            _props.Place("Round planter", new Vector3(-3.2f, DeckY, 5.4f), 0f, new Vector3(0f, 0.8f, 0f));
            _props.Place("Round planter", new Vector3(3.2f, DeckY, 5.4f), 0f, new Vector3(0f, 0.8f, 0f));
            _props.Place("Limestone planter", new Vector3(2.6f, DeckY, 0.8f), 90f, new Vector3(0f, 0.6f, 1.8f));
            _props.Place("Street bench", new Vector3(-0.5f, DeckY, -5.4f), 180f, new Vector3(1.8f, 0f, 0f));
            _props.Place("Roof antenna", new Vector3(0.7f, DeckY, 11.3f), 0f, new Vector3(0f, 2.2f, 0f), false);
            // 小さな菜園（木箱の畑）
            for (int i = 0; i < 3; i++)
            {
                float z = -2.6f + i * 1.25f;
                _mb.Box("plank", new Vector3(3.05f, DeckY + 0.2f, z + 2.6f), new Vector3(0.9f, 0.4f, 1.1f));
                _mb.Box("soil", new Vector3(3.05f, DeckY + 0.41f, z + 2.6f), new Vector3(0.82f, 0.02f, 1.02f), false);
                for (int k = 0; k < 4; k++)
                    _mb.Box("plant", new Vector3(2.85f + (k % 2) * 0.4f, DeckY + 0.52f, z + 2.35f + (k / 2) * 0.5f), new Vector3(0.22f, 0.2f, 0.22f), 20f * k, false);
            }

            // 望遠鏡（艦橋の屋根の先）
            GameObject scope = Group("Telescope", new Vector3(0f, DeckY, 11.1f), 0f);
            Piece(scope.transform, "Leg", "brass", new Vector3(0f, 0.55f, 0f), new Vector3(0.05f, 1.1f, 0.05f));
            Piece(scope.transform, "Tube", "brass", new Vector3(0f, 1.25f, 0.1f), new Vector3(0.12f, 0.12f, 0.9f), Quaternion.Euler(-12f, 0f, 0f));
            Piece(scope.transform, "Lens", "glass", new Vector3(0f, 1.34f, 0.55f), new Vector3(0.13f, 0.13f, 0.02f), Quaternion.Euler(-12f, 0f, 0f));
            scope.AddComponent<BoxCollider>().center = new Vector3(0f, 0.8f, 0f);
            scope.GetComponent<BoxCollider>().size = new Vector3(0.4f, 1.6f, 1.0f);
            _ship.Telescope = MakeInteractable(scope, "のぞく", "望遠鏡", 2.4f, "telescope");

            // 吊り下げた電球の列
            for (int i = 0; i < 12; i++)
            {
                float z = -5.5f + i * 1.0f;
                float sag = Mathf.Sin(i / 11f * Mathf.PI) * 0.25f;
                _mb.Box("lamp_warm", new Vector3(-3.55f, DeckY + 2.0f - sag, z), new Vector3(0.07f, 0.09f, 0.07f), false);
                _mb.Box("lamp_warm", new Vector3(3.55f, DeckY + 2.0f - sag, z), new Vector3(0.07f, 0.09f, 0.07f), false);
            }
            for (int s = -1; s <= 1; s += 2)
                foreach (float z in new[] { -5.9f, 5.9f })
                    _mb.Box("frame", new Vector3(s * 3.6f, DeckY + 1.05f, z), new Vector3(0.05f, 2.1f, 0.05f), false);
            _mb.Box("chrome", new Vector3(-3.55f, DeckY + 2.05f, 0f), new Vector3(0.006f, 0.006f, 11.8f), false);
            _mb.Box("chrome", new Vector3(3.55f, DeckY + 2.05f, 0f), new Vector3(0.006f, 0.006f, 11.8f), false);
        }

        // ---- 気嚢とエンジン ----

        private void BuildEnvelopeAndEngines()
        {
            Vector3 envCenter = new Vector3(0f, 13.2f, -1.5f);
            const float rx = 7.6f, ry = 5.6f, halfLen = 21f;
            _mb.AddZeppelinEnvelope("envelope", envCenter, rx, ry, halfLen, 32, 24);

            // 気嚢の構造リング・腹面竜骨・艦首係留コーン
            for (int i = -2; i <= 2; i++)
            {
                float z = -1.5f + i * 6.5f;
                float t = (z - envCenter.z) / halfLen;
                float k = ShipMeshBuilder.EnvelopeProfile(t);
                _mb.AddTaperedCylinder("canvas", new Vector3(0f, envCenter.y, z - 0.12f), new Vector3(0f, envCenter.y, z + 0.12f), rx * k + 0.06f, rx * k + 0.06f, 28, false, false);
            }
            _mb.Box("frame", new Vector3(0f, envCenter.y - ry * 0.88f, -1.0f), new Vector3(0.45f, 0.32f, 28f), false);
            _mb.AddTaperedCylinder("brass", envCenter + new Vector3(0f, 0f, halfLen - 0.8f), envCenter + new Vector3(0f, 0f, halfLen + 0.45f), 0.75f, 0.08f, 16, false, true);

            // 対称翼型の安定翼（上下・左右）
            _mb.AddAirfoilFin("envelope", new Vector3(0f, envCenter.y + 1.85f, -17.6f), 4.6f, 5.2f, 3.0f, 0.26f, -1.6f, Vector3.up, Vector3.forward);
            _mb.AddAirfoilFin("envelope", new Vector3(0f, envCenter.y - 1.85f, -17.6f), 2.8f, 4.4f, 2.6f, 0.22f, -1.2f, Vector3.down, Vector3.forward);
            _mb.AddAirfoilFin("envelope", new Vector3(-2.6f, envCenter.y, -17.8f), 4.8f, 4.8f, 2.7f, 0.24f, -1.5f, Vector3.left, Vector3.forward);
            _mb.AddAirfoilFin("envelope", new Vector3(2.6f, envCenter.y, -17.8f), 4.8f, 4.8f, 2.7f, 0.24f, -1.5f, Vector3.right, Vector3.forward);
            _mb.Box("frame", new Vector3(0f, envCenter.y + 4.0f, -20.8f), new Vector3(0.18f, 4.2f, 0.22f), -0f, false);

            // カテナリー曲線の吊り索（気嚢プロファイルへ接地＋ターンバックル）
            var anchors = new[]
            {
                new Vector3(-3.6f, H, -5.8f), new Vector3(3.6f, H, -5.8f), new Vector3(-3.6f, H, 5.8f), new Vector3(3.6f, H, 5.8f),
                new Vector3(-3.6f, 5.0f, -13.9f), new Vector3(3.6f, 5.0f, -13.9f), new Vector3(-1.2f, H, 11.9f), new Vector3(1.2f, H, 11.9f),
                new Vector3(-3.6f, H, 0f), new Vector3(3.6f, H, 0f),
            };
            foreach (Vector3 a in anchors)
            {
                float tx = a.x * 0.58f;
                float tz = Mathf.Clamp(a.z * 0.85f - 1.0f, envCenter.z - halfLen * 0.82f, envCenter.z + halfLen * 0.82f);
                float pf = ShipMeshBuilder.EnvelopeProfile((tz - envCenter.z) / halfLen);
                float rxLocal = Mathf.Max(0.4f, rx * pf);
                float under = Mathf.Sqrt(Mathf.Max(0.04f, 1f - (tx / rxLocal) * (tx / rxLocal)));
                Vector3 top = new Vector3(tx, envCenter.y - ry * pf * under + 0.25f, tz);
                _mb.AddCatenaryCable("frame", a, top, 0.02f, 0.2f, 6);
                Vector3 dir = (top - a).normalized;
                _mb.AddTaperedCylinder("brass", a, a + dir * 0.35f, 0.045f, 0.045f, 8, true, true);
            }

            // エンジンナセル（両舷、流線型カウル＋排気管＋木製ペラ）
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 nacelle = new Vector3(s * 6.4f, 3.6f, -11.33f);
                _mb.Box("frame", new Vector3(s * 5.0f, 3.6f, -11.33f), new Vector3(2.8f, 0.18f, 0.3f), false);
                _mb.BoxRotated("frame", new Vector3(s * 5.0f, 2.8f, -11.33f), new Vector3(0.12f, 0.12f, 3.2f), Quaternion.Euler(0f, 90f, s * 30f));
                _mb.AddTaperedCylinder("paint_grey", nacelle + new Vector3(0f, 0f, -1.25f), nacelle + new Vector3(0f, 0f, 0.9f), 0.42f, 0.54f, 18, true, false);
                _mb.AddTaperedCylinder("frame", nacelle + new Vector3(0f, 0f, 0.9f), nacelle + new Vector3(0f, 0f, 1.45f), 0.54f, 0.32f, 18, false, true);
                _mb.AddTaperedCylinder("brass", nacelle + new Vector3(0f, 0f, 0.84f), nacelle + new Vector3(0f, 0f, 0.94f), 0.56f, 0.56f, 18, true, true);
                _mb.AddTaperedCylinder("frame", nacelle + new Vector3(0f, 0.42f, -0.55f), nacelle + new Vector3(0f, 0.92f, -0.82f), 0.11f, 0.09f, 12, true, true);
                GameObject hub = Group("Propeller", nacelle + new Vector3(0f, 0f, -1.35f));
                Primitive(hub.transform, PrimitiveType.Sphere, "Spinner", "brass", Vector3.zero, new Vector3(0.38f, 0.38f, 0.52f));
                for (int b = 0; b < 3; b++)
                {
                    Quaternion q = Quaternion.Euler(0f, 0f, b * 120f);
                    Piece(hub.transform, "Root", "frame", q * new Vector3(0f, 0.35f, 0f), new Vector3(0.11f, 0.4f, 0.05f), q);
                    Piece(hub.transform, "Blade", "plank", q * new Vector3(0f, 1.05f, 0f), new Vector3(0.2f, 1.4f, 0.03f), q * Quaternion.Euler(0f, 20f, 0f));
                    Piece(hub.transform, "Tip", "brass", q * new Vector3(0f, 1.72f, 0f), new Vector3(0.15f, 0.14f, 0.025f), q * Quaternion.Euler(0f, 24f, 0f));
                }
                var spin = hub.AddComponent<ShipSpinner>();
                spin.Axis = Vector3.forward;
                spin.DegreesPerSecond = 540f * s;
                _ship.Propellers.Add(hub.transform);
                VoyageLoop.Attach(hub, "amb_ship_engine", AudioBus.Ambience, 0.38f, 24f);
            }
            // 艦首灯と航海灯（物理点光源付き）
            _mb.Box("lamp_warm", new Vector3(0f, 2.45f, 12.08f), new Vector3(0.2f, 0.12f, 0.06f), false);
            _mb.Box("screen_red", new Vector3(-3.7f, 2.6f, 5.9f), new Vector3(0.06f, 0.1f, 0.1f), false);
            _mb.Box("screen_teal", new Vector3(3.7f, 2.6f, 5.9f), new Vector3(0.06f, 0.1f, 0.1f), false);
            AddLight("Nav Bow", new Vector3(0f, 2.45f, 12.2f), new Color(1f, 0.84f, 0.6f), 0.7f, 4.5f);
            AddLight("Nav Port", new Vector3(-3.8f, 2.6f, 5.9f), new Color(1f, 0.28f, 0.22f), 0.55f, 3.2f);
            AddLight("Nav Starboard", new Vector3(3.8f, 2.6f, 5.9f), new Color(0.28f, 0.95f, 0.85f), 0.55f, 3.2f);
        }

        // ---- 明かり ----

        private void BuildLights()
        {
            var warm = new Color(1f, 0.82f, 0.62f);
            var cool = new Color(0.82f, 0.9f, 1f);
            AddLight("Quarters A", new Vector3(-2.44f, 2.4f, 1.8f), warm, 1.7f, 5.8f, true);
            AddLight("Quarters B", new Vector3(-2.44f, 2.4f, -3.2f), warm, 1.4f, 5.5f);
            AddLight("Desk Lamp", new Vector3(-3.4f, 1.15f, 0.5f), new Color(1f, 0.75f, 0.5f), 0.9f, 2.4f);
            AddLight("Shower", new Vector3(-2.44f, 2.45f, 5.2f), cool, 1.0f, 3.2f);
            AddLight("Galley Kitchen", new Vector3(0f, 2.45f, 3.8f), new Color(1f, 0.9f, 0.76f), 1.9f, 5.8f, true);
            AddLight("Galley Mess", new Vector3(0.1f, 2.3f, -2.6f), warm, 1.6f, 5.8f, true);
            AddLight("Stove", new Vector3(0.9f, 1.1f, 3.5f), new Color(1f, 0.5f, 0.2f), 0.6f, 1.8f);
            AddLight("Storage", new Vector3(2.44f, 2.45f, 0f), cool, 1.4f, 7.2f, true);
            AddLight("Bridge", new Vector3(0f, 2.4f, 8.6f), new Color(1f, 0.78f, 0.55f), 1.2f, 5.4f, true);
            AddLight("Terminal Glow", new Vector3(0f, 1.4f, 11.0f), new Color(1f, 0.7f, 0.35f), 0.8f, 2.6f);
            AddLight("Hangar A", new Vector3(-1.2f, 3.7f, -9f), warm, 2.6f, 8f);
            AddLight("Hangar B", new Vector3(1.2f, 3.7f, -11.5f), warm, 2.2f, 8f);
            AddLight("Deck Port", new Vector3(-3.2f, DeckY + 1.9f, 0f), warm, 1.2f, 6f);
            AddLight("Deck Starboard", new Vector3(3.2f, DeckY + 1.9f, 0f), warm, 1.0f, 6f);
            // 天井の照明器具（光る板）
            foreach (Vector3 p in new[] { new Vector3(-2.44f, Ceil - 0.03f, 1.8f), new Vector3(-2.44f, Ceil - 0.03f, -3.2f), new Vector3(0f, Ceil - 0.03f, 3.8f), new Vector3(2.44f, Ceil - 0.03f, -2.5f), new Vector3(2.44f, Ceil - 0.03f, 2.5f), new Vector3(0f, Ceil - 0.03f, 8.6f) })
                _mb.Box("lamp_warm", p, new Vector3(0.5f, 0.03f, 0.18f), false);
            _props.Place("Pendant light", new Vector3(0.75f, 1.55f, -3.6f), 0f, new Vector3(0f, 1.1f, 0f), false);
            _props.Place("Pendant light", new Vector3(0.75f, 1.55f, -1.8f), 0f, new Vector3(0f, 1.1f, 0f), false);
        }

        private void AddLight(string name, Vector3 position, Color color, float intensity, float range, bool castShadows = false)
        {
            var go = new GameObject("Light " + name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = position;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = castShadows ? LightShadows.Soft : LightShadows.None;
            if (castShadows)
            {
                light.shadowStrength = 0.72f;
                light.shadowBias = 0.04f;
                light.shadowNormalBias = 0.25f;
            }
            light.renderMode = LightRenderMode.ForcePixel;
            _ship.CabinLights.Add(light);
        }

        private void BuildReflectionProbes()
        {
            AddProbe("Probe Quarters", new Vector3(Quarters.Cx, 1.45f, Quarters.Cz), new Vector3(2.8f, 3.2f, 12.6f));
            AddProbe("Probe Galley", new Vector3(Galley.Cx, 1.45f, Galley.Cz), new Vector3(2.8f, 3.2f, 12.6f));
            AddProbe("Probe Storage", new Vector3(Storage.Cx, 1.45f, Storage.Cz), new Vector3(2.8f, 3.2f, 12.6f));
            AddProbe("Probe Bridge", new Vector3(Bridge.Cx, 1.45f, Bridge.Cz), new Vector3(2.8f, 3.2f, 6.4f));
        }

        private void AddProbe(string name, Vector3 center, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = center;
            var probe = go.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Realtime;
            probe.refreshMode = ReflectionProbeRefreshMode.OnAwake;
            probe.boxProjection = true;
            probe.size = size;
            probe.blendDistance = 0.6f;
            probe.resolution = 128;
            probe.RenderProbe();
        }

        // ---- 粒子（湯気・シャワー） ----

        private ParticleSystem CreateSteam(Vector3 at)
        {
            var go = new GameObject("Steam");
            go.transform.SetParent(_root, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.startLifetime = 2.2f;
            main.startSpeed = 0.35f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.22f);
            main.startColor = new Color(1f, 1f, 1f, 0.16f);
            main.maxParticles = 80;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            var emission = ps.emission;
            emission.rateOverTime = 14f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.08f;
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2.4f));
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.5f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            ParticleMaterial(go, new Color(1f, 1f, 1f, 0.5f));
            ps.Play();
            return ps;
        }

        private ParticleSystem CreateWater(Vector3 at)
        {
            var go = new GameObject("Shower Water");
            go.transform.SetParent(_root, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.startLifetime = 0.55f;
            main.startSpeed = 3.6f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.015f, 0.03f);
            main.startColor = new Color(0.85f, 0.92f, 1f, 0.55f);
            main.maxParticles = 600;
            main.gravityModifier = 0.4f;
            var emission = ps.emission;
            emission.rateOverTime = 420f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 9f;
            shape.radius = 0.06f;
            ParticleMaterial(go, new Color(0.8f, 0.9f, 1f, 0.6f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.lengthScale = 6f;
            return ps;
        }

        private void ParticleMaterial(GameObject go, Color color)
        {
            var r = go.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            var m = new Material(shader);
            m.SetColor("_BaseColor", color);
            m.color = color;
            m.SetFloat("_Surface", 1f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetTexture("_BaseMap", ShipTextures.SoftDot);
            m.mainTexture = ShipTextures.SoftDot;
            r.sharedMaterial = m;
        }

        // ---- 部屋とロボットの道筋 ----

        private void DefineRooms()
        {
            Add(Bridge, 0f, H, ShipRoom.Bridge);
            Add(new Rect4(Quarters.X0, Quarters.X1, ShowerZ, Quarters.Z1), 0f, H, ShipRoom.Shower);
            Add(new Rect4(Quarters.X0, Quarters.X1, Quarters.Z0, ShowerZ), 0f, H, ShipRoom.Quarters);
            Add(Galley, 0f, H, ShipRoom.Galley);
            Add(Storage, 0f, H, ShipRoom.Storage);
            Add(Hangar, -1f, 5f, ShipRoom.Hangar);
            Add(new Rect4(-4f, 4f, -6.5f, 12.5f), H - 0.2f, 8f, ShipRoom.Deck);
        }

        private void Add(Rect4 r, float y0, float y1, ShipRoom room)
        {
            var b = new Bounds();
            b.SetMinMax(new Vector3(r.X0, y0, r.Z0), new Vector3(r.X1, y1, r.Z1));
            _ship.Rooms.Add(new KeyValuePair<Bounds, ShipRoom>(b, room));
        }

        private void DefinePaths()
        {
            // 案内ドローン（宙に浮く）: 艦橋 → 扉中心(0,6.0) → 厨房 → 扉中心(-1.22,-2.7) → 居住区を往復
            _ship.Paths["guide"] = new[]
            {
                new Vector3(0f, 1.72f, 9.5f), new Vector3(0f, 1.55f, 6.0f), new Vector3(-0.3f, 1.75f, 3.2f), new Vector3(-0.45f, 1.75f, -0.4f),
                new Vector3(-0.5f, 1.55f, -2.7f), new Vector3(-1.22f, 1.55f, -2.7f), new Vector3(-2.1f, 1.75f, -2.5f), new Vector3(-2.1f, 1.82f, 1.2f),
            };
            // 整備ロボ（車輪）: 格納庫 → 倉庫後部を巡る（在庫ロボと重ならない領域）
            _ship.Paths["mechanic"] = new[]
            {
                new Vector3(-0.2f, 0f, -8.0f), new Vector3(0.9f, 0f, -9.8f), new Vector3(0.2f, 0f, -12.4f), new Vector3(-2.2f, 0f, -12.6f),
                new Vector3(-2.6f, 0f, -9.0f), new Vector3(-1.6f, 0f, -7.2f), new Vector3(1.9f, 0f, -7.0f), new Vector3(1.9f, 0f, -5.2f),
                new Vector3(2.0f, 0f, -2.0f), new Vector3(1.9f, 0f, -5.2f), new Vector3(1.9f, 0f, -6.8f),
            };
            // 在庫ロボ（小さな台車）: 倉庫の中〜前部を往復
            _ship.Paths["inventory"] = new[]
            {
                new Vector3(2.2f, 0f, -0.8f), new Vector3(2.3f, 0f, 1.4f), new Vector3(2.2f, 0f, 4.2f), new Vector3(2.25f, 0f, 1.6f),
            };
            // 調理ロボ（天井の軌道）: 右舷の調理台の上
            _ship.Paths["cook"] = new[]
            {
                new Vector3(Galley.X1 - 0.33f, 0f, 3.4f), new Vector3(Galley.X1 - 0.33f, 0f, 4.9f), new Vector3(Galley.X1 - 0.33f, 0f, 2.6f),
                new Vector3(Galley.X1 - 0.33f, 0f, 3.6f),
            };
        }
    }
}
