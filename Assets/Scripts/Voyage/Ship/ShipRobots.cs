using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.Voyage
{
    public enum RobotKind
    {
        /// <summary>案内ドローン（宙に浮く）。</summary>
        Guide,
        /// <summary>整備ロボ（足が車輪の人型）。</summary>
        Mechanic,
        /// <summary>在庫ロボ（小さな台車）。</summary>
        Inventory,
        /// <summary>調理ロボ（天井の軌道から吊る腕）。</summary>
        Cook,
    }

    /// <summary>
    /// 船内を巡るロボット。道筋（船の座標の点の列）を順にたどり、点ごとに少し止まる。
    /// 人が近づくと止まって向き、話している間はその場で待つ。動きに合わせて車輪・羽根・腕を動かし、音を鳴らす。
    /// </summary>
    public sealed class ShipRobot : MonoBehaviour
    {
        public RobotKind Kind;
        public string DialogueId;
        public string Title;
        public Vector3[] Path;
        public float Speed = 0.7f;

        private int _target;
        private float _wait;
        private Transform _player;
        private float _yaw;
        private float _moving;
        private float _clock;
        private float _servoTimer;
        private VoyageLoop _loop;

        // 動かす部品
        private Transform _body;
        private Transform _head;
        private Transform[] _wheels;
        private Transform[] _rotors;
        private Transform _armL;
        private Transform _armR;
        private Transform _carriage;
        private Transform _drop;
        private Transform _scanner;
        private Light _eyeLight;

        /// <summary>話している間 true（外から設定する）。</summary>
        public bool Talking;

        private static readonly List<ShipRobot> s_all = new List<ShipRobot>();

        private void OnEnable()
        {
            if (!s_all.Contains(this)) s_all.Add(this);
        }

        private void OnDisable()
        {
            s_all.Remove(this);
        }

        public static ShipRobot Create(Airship ship, ShipMaterials materials, RobotKind kind, string pathKey, string title, string dialogueId, Transform player)
        {
            var go = new GameObject("Robot " + title);
            go.transform.SetParent(ship.transform, false);
            var robot = go.AddComponent<ShipRobot>();
            robot.Kind = kind;
            robot.Title = title;
            robot.DialogueId = dialogueId;
            robot._player = player;
            Vector3[] path;
            ship.Paths.TryGetValue(pathKey, out path);
            robot.Path = path ?? new[] { Vector3.zero };
            go.transform.localPosition = robot.Path[0];
            robot.Build(materials);
            return robot;
        }

        private GameObject Part(Transform parent, PrimitiveType type, string name, ShipMaterials m, string mat, Vector3 pos, Vector3 scale, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            Destroy(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = m.Get(mat);
            return go;
        }

        private Transform Pivot(Transform parent, string name, Vector3 pos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            return go.transform;
        }

        private void Build(ShipMaterials m)
        {
            _body = Pivot(transform, "Body", Vector3.zero);
            CapsuleCollider capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.isTrigger = true;
            switch (Kind)
            {
                case RobotKind.Guide:
                {
                    Speed = 0.9f;
                    Transform core = _body;
                    Part(core, PrimitiveType.Sphere, "Shell", m, "robot_white", Vector3.zero, new Vector3(0.34f, 0.3f, 0.34f));
                    Part(core, PrimitiveType.Cylinder, "Ring", m, "robot_dark", Vector3.zero, new Vector3(0.44f, 0.02f, 0.44f));
                    _head = Pivot(core, "Face", new Vector3(0f, 0.02f, 0f));
                    Part(_head, PrimitiveType.Cube, "Visor", m, "robot_dark", new Vector3(0f, 0f, 0.15f), new Vector3(0.2f, 0.09f, 0.04f));
                    Part(_head, PrimitiveType.Cube, "Eye", m, "screen_teal", new Vector3(0f, 0f, 0.172f), new Vector3(0.12f, 0.03f, 0.01f));
                    _rotors = new Transform[4];
                    for (int i = 0; i < 4; i++)
                    {
                        Quaternion q = Quaternion.Euler(0f, 45f + i * 90f, 0f);
                        Part(core, PrimitiveType.Cube, "Arm", m, "robot_dark", q * new Vector3(0f, 0.08f, 0.24f), new Vector3(0.025f, 0.02f, 0.2f), q);
                        _rotors[i] = Pivot(core, "Rotor", q * new Vector3(0f, 0.1f, 0.34f));
                        Part(_rotors[i], PrimitiveType.Cube, "Blade", m, "frame", Vector3.zero, new Vector3(0.22f, 0.004f, 0.025f));
                    }
                    Part(core, PrimitiveType.Sphere, "Lamp", m, "lamp_cool", new Vector3(0f, -0.15f, 0f), new Vector3(0.07f, 0.05f, 0.07f));
                    _eyeLight = new GameObject("Glow").AddComponent<Light>();
                    _eyeLight.transform.SetParent(core, false);
                    _eyeLight.transform.localPosition = new Vector3(0f, -0.25f, 0.1f);
                    _eyeLight.type = LightType.Point;
                    _eyeLight.range = 1.6f;
                    _eyeLight.intensity = 0.5f;
                    _eyeLight.color = new Color(0.6f, 0.95f, 0.95f);
                    capsule.radius = 0.3f;
                    capsule.height = 0.6f;
                    capsule.center = Vector3.zero;
                    _loop = VoyageLoop.Attach(gameObject, "sfx_drone_small_loop", AudioBus.Effects, 0.35f, 9f);
                    break;
                }
                case RobotKind.Mechanic:
                {
                    Speed = 0.75f;
                    _wheels = new Transform[2];
                    for (int i = 0; i < 2; i++)
                    {
                        float x = i == 0 ? -0.2f : 0.2f;
                        _wheels[i] = Pivot(_body, "Wheel", new Vector3(x, 0.22f, 0f));
                        Part(_wheels[i], PrimitiveType.Cylinder, "Tyre", m, "rubber", Vector3.zero, new Vector3(0.44f, 0.05f, 0.44f), Quaternion.Euler(0f, 0f, 90f));
                        Part(_wheels[i], PrimitiveType.Cube, "Spoke", m, "robot_orange", new Vector3(x > 0 ? 0.03f : -0.03f, 0f, 0f), new Vector3(0.01f, 0.36f, 0.05f));
                    }
                    Part(_body, PrimitiveType.Cube, "Axle", m, "robot_dark", new Vector3(0f, 0.22f, 0f), new Vector3(0.36f, 0.08f, 0.12f));
                    Part(_body, PrimitiveType.Cube, "Hip", m, "robot_dark", new Vector3(0f, 0.42f, 0f), new Vector3(0.16f, 0.34f, 0.12f));
                    Part(_body, PrimitiveType.Cube, "Torso", m, "robot_orange", new Vector3(0f, 0.86f, 0f), new Vector3(0.44f, 0.52f, 0.3f));
                    Part(_body, PrimitiveType.Cube, "Chest Plate", m, "robot_white", new Vector3(0f, 0.9f, 0.155f), new Vector3(0.3f, 0.24f, 0.02f));
                    Part(_body, PrimitiveType.Cube, "Pack", m, "robot_dark", new Vector3(0f, 0.86f, -0.2f), new Vector3(0.32f, 0.36f, 0.12f));
                    Part(_body, PrimitiveType.Cube, "Light", m, "screen_amber", new Vector3(0.12f, 1.0f, 0.168f), new Vector3(0.04f, 0.04f, 0.01f));
                    _head = Pivot(_body, "Head", new Vector3(0f, 1.22f, 0f));
                    Part(_head, PrimitiveType.Cube, "Neck", m, "robot_dark", new Vector3(0f, -0.06f, 0f), new Vector3(0.08f, 0.1f, 0.08f));
                    Part(_head, PrimitiveType.Cube, "Skull", m, "robot_white", new Vector3(0f, 0.08f, 0f), new Vector3(0.26f, 0.2f, 0.24f));
                    Part(_head, PrimitiveType.Cube, "Visor", m, "robot_dark", new Vector3(0f, 0.09f, 0.115f), new Vector3(0.22f, 0.08f, 0.02f));
                    Part(_head, PrimitiveType.Cube, "Eyes", m, "screen_amber", new Vector3(0f, 0.09f, 0.127f), new Vector3(0.14f, 0.025f, 0.005f));
                    Part(_head, PrimitiveType.Cylinder, "Antenna", m, "chrome", new Vector3(0.09f, 0.25f, -0.05f), new Vector3(0.012f, 0.08f, 0.012f));
                    _armL = Pivot(_body, "Arm L", new Vector3(-0.27f, 1.06f, 0f));
                    _armR = Pivot(_body, "Arm R", new Vector3(0.27f, 1.06f, 0f));
                    foreach (Transform arm in new[] { _armL, _armR })
                    {
                        Part(arm, PrimitiveType.Cube, "Upper", m, "robot_dark", new Vector3(0f, -0.17f, 0f), new Vector3(0.08f, 0.34f, 0.08f));
                        Part(arm, PrimitiveType.Cube, "Fore", m, "robot_orange", new Vector3(0f, -0.4f, 0.06f), new Vector3(0.09f, 0.18f, 0.12f), Quaternion.Euler(-30f, 0f, 0f));
                        Part(arm, PrimitiveType.Cube, "Hand", m, "robot_dark", new Vector3(0f, -0.5f, 0.13f), new Vector3(0.07f, 0.06f, 0.08f));
                    }
                    // 工具（右手のレンチ）
                    Part(_armR, PrimitiveType.Cube, "Wrench", m, "chrome", new Vector3(0f, -0.52f, 0.25f), new Vector3(0.025f, 0.025f, 0.22f));
                    capsule.radius = 0.3f;
                    capsule.height = 1.45f;
                    capsule.center = new Vector3(0f, 0.72f, 0f);
                    _loop = VoyageLoop.Attach(gameObject, "sfx_wheels_metal_loop", AudioBus.Effects, 0.4f, 10f);
                    break;
                }
                case RobotKind.Inventory:
                {
                    Speed = 0.55f;
                    Part(_body, PrimitiveType.Cube, "Deck", m, "robot_white", new Vector3(0f, 0.2f, 0f), new Vector3(0.42f, 0.16f, 0.62f));
                    Part(_body, PrimitiveType.Cube, "Bumper", m, "robot_orange", new Vector3(0f, 0.16f, 0.32f), new Vector3(0.44f, 0.08f, 0.04f));
                    _wheels = new Transform[4];
                    for (int i = 0; i < 4; i++)
                    {
                        float x = (i % 2 == 0 ? -1f : 1f) * 0.21f, z = (i < 2 ? -1f : 1f) * 0.2f;
                        _wheels[i] = Pivot(_body, "Wheel", new Vector3(x, 0.08f, z));
                        Part(_wheels[i], PrimitiveType.Cylinder, "Tyre", m, "rubber", Vector3.zero, new Vector3(0.16f, 0.03f, 0.16f), Quaternion.Euler(0f, 0f, 90f));
                    }
                    // 背中の荷（小箱）
                    Part(_body, PrimitiveType.Cube, "Crate A", m, "plank", new Vector3(-0.08f, 0.36f, -0.12f), new Vector3(0.18f, 0.16f, 0.2f));
                    Part(_body, PrimitiveType.Cube, "Crate B", m, "paper", new Vector3(0.1f, 0.34f, -0.15f), new Vector3(0.14f, 0.12f, 0.16f));
                    Part(_body, PrimitiveType.Cylinder, "Mast", m, "chrome", new Vector3(0f, 0.55f, 0.18f), new Vector3(0.03f, 0.25f, 0.03f));
                    _head = Pivot(_body, "Scanner", new Vector3(0f, 0.82f, 0.18f));
                    _scanner = _head;
                    Part(_head, PrimitiveType.Cube, "Head", m, "robot_white", Vector3.zero, new Vector3(0.2f, 0.1f, 0.12f));
                    Part(_head, PrimitiveType.Cube, "Lens", m, "screen_red", new Vector3(0f, 0f, 0.062f), new Vector3(0.12f, 0.02f, 0.005f));
                    capsule.radius = 0.32f;
                    capsule.height = 0.95f;
                    capsule.center = new Vector3(0f, 0.45f, 0f);
                    _loop = VoyageLoop.Attach(gameObject, "sfx_wheels_metal_loop", AudioBus.Effects, 0.25f, 8f);
                    break;
                }
                case RobotKind.Cook:
                {
                    Speed = 0.5f;
                    // 軌道を走る台車（天井）と、伸び縮みする柱で吊った胴
                    _carriage = Pivot(transform, "Carriage", new Vector3(0f, 2.52f, 0f));
                    Part(_carriage, PrimitiveType.Cube, "Trolley", m, "robot_dark", Vector3.zero, new Vector3(0.26f, 0.12f, 0.34f));
                    Part(_carriage, PrimitiveType.Cube, "Lamp", m, "lamp_warm", new Vector3(0f, -0.07f, 0.12f), new Vector3(0.12f, 0.02f, 0.06f));
                    _drop = Pivot(_carriage, "Drop", Vector3.zero);
                    Part(_drop, PrimitiveType.Cylinder, "Column", m, "chrome", new Vector3(0f, -0.5f, 0f), new Vector3(0.06f, 0.5f, 0.06f));
                    _body.SetParent(_drop, false);
                    _body.localPosition = new Vector3(0f, -1.1f, 0f);
                    Part(_body, PrimitiveType.Cube, "Torso", m, "robot_white", Vector3.zero, new Vector3(0.34f, 0.26f, 0.24f));
                    Part(_body, PrimitiveType.Cube, "Apron", m, "blanket_a", new Vector3(0f, -0.05f, -0.13f), new Vector3(0.28f, 0.22f, 0.01f));
                    _head = Pivot(_body, "Head", new Vector3(0f, 0.22f, 0f));
                    Part(_head, PrimitiveType.Cube, "Screen Frame", m, "robot_white", Vector3.zero, new Vector3(0.24f, 0.17f, 0.12f));
                    Part(_head, PrimitiveType.Cube, "Face", m, "screen_amber", new Vector3(0f, 0f, 0.062f), new Vector3(0.18f, 0.11f, 0.005f));
                    Part(_head, PrimitiveType.Cube, "Hat", m, "paper", new Vector3(0f, 0.14f, 0f), new Vector3(0.2f, 0.12f, 0.14f));
                    _armL = Pivot(_body, "Arm L", new Vector3(-0.2f, 0.06f, 0f));
                    _armR = Pivot(_body, "Arm R", new Vector3(0.2f, 0.06f, 0f));
                    foreach (Transform arm in new[] { _armL, _armR })
                    {
                        Part(arm, PrimitiveType.Cube, "Upper", m, "robot_dark", new Vector3(0f, -0.12f, -0.05f), new Vector3(0.06f, 0.24f, 0.06f), Quaternion.Euler(30f, 0f, 0f));
                        Part(arm, PrimitiveType.Cube, "Fore", m, "robot_white", new Vector3(0f, -0.24f, -0.2f), new Vector3(0.06f, 0.06f, 0.22f));
                    }
                    // 左手にフライパン、右手に菜箸
                    Part(_armL, PrimitiveType.Cylinder, "Pan", m, "frame", new Vector3(0f, -0.26f, -0.38f), new Vector3(0.2f, 0.01f, 0.2f));
                    Part(_armR, PrimitiveType.Cube, "Chopsticks", m, "plank", new Vector3(0f, -0.28f, -0.36f), new Vector3(0.01f, 0.01f, 0.22f), Quaternion.Euler(20f, 0f, 0f));
                    capsule.radius = 0.28f;
                    capsule.height = 0.8f;
                    capsule.center = new Vector3(0f, 1.45f, 0f);
                    // 調理台の真上に吊られ、顔は通路（−X）へ向け、腕は背中側のコンロへ伸ばす
                    _yaw = -90f;
                    _loop = VoyageLoop.Attach(gameObject, "sfx_kitchen_sizzle_loop", AudioBus.Effects, 0.55f, 9f);
                    break;
                }
            }
            var it = gameObject.AddComponent<ShipInteractable>();
            it.Verb = "話す";
            it.Icon = "talk";
            it.Title = Title;
            it.Reach = Kind == RobotKind.Cook ? 2.8f : 2.6f;
            _servoTimer = Random.Range(2f, 6f);
            _clock = Random.Range(0f, 10f);
        }

        public ShipInteractable Interactable { get { return GetComponent<ShipInteractable>(); } }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            _clock += dt;
            Vector3 here = transform.localPosition;
            bool playerNear = false;
            Vector3 toPlayer = Vector3.zero;
            if (_player != null && _player.gameObject.activeInHierarchy)
            {
                Vector3 p = transform.parent.InverseTransformPoint(_player.position);
                toPlayer = p - here;
                toPlayer.y = 0f;
                playerNear = toPlayer.magnitude < (Kind == RobotKind.Cook ? 1.8f : 2.1f);
            }

            float speed = 0f;
            if (!Talking && !playerNear && Path != null && Path.Length > 1)
            {
                if (_wait > 0f) _wait -= dt;
                else
                {
                    Vector3 goal = Path[_target];
                    if (Kind == RobotKind.Cook) goal.y = here.y;
                    Vector3 d = goal - here;
                    if (Kind != RobotKind.Guide) d.y = 0f;
                    float dist = d.magnitude;
                    if (dist < 0.05f)
                    {
                        _target = (_target + 1) % Path.Length;
                        _wait = Kind == RobotKind.Cook ? Random.Range(2.5f, 6f) : Random.Range(1.2f, 4f);
                        if (Kind == RobotKind.Inventory) _wait += 1.5f;
                    }
                    else
                    {
                        float step = Mathf.Min(dist, Speed * dt * Mathf.Clamp01(dist * 2f + 0.3f));
                        Vector3 dir = d / dist;
                        // 曲がる時は先に向きを変えてから進む
                        if (Kind != RobotKind.Cook)
                        {
                            float want = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
                            if (Kind == RobotKind.Guide && Mathf.Abs(dir.y) > 0.9f) want = _yaw;
                            float diff = Mathf.DeltaAngle(_yaw, want);
                            _yaw = Mathf.MoveTowardsAngle(_yaw, want, 160f * dt);
                            if (Mathf.Abs(diff) > 50f) step *= 0.15f;
                        }
                        Vector3 stepVec = dir * step;
                        if (Kind != RobotKind.Cook)
                        {
                            Vector3 repel = Vector3.zero;
                            for (int i = 0; i < s_all.Count; i++)
                            {
                                ShipRobot other = s_all[i];
                                if (other == null || other == this || other.Kind == RobotKind.Cook) continue;
                                Vector3 away = here - other.transform.localPosition;
                                away.y = 0f;
                                float d2 = away.sqrMagnitude;
                                if (d2 > 0.0001f && d2 < 0.81f)
                                    repel += away.normalized * (0.9f - Mathf.Sqrt(d2));
                            }
                            if (_player != null && _player.gameObject.activeInHierarchy && Kind != RobotKind.Guide)
                            {
                                Vector3 awayP = -toPlayer;
                                awayP.y = 0f;
                                float dp2 = awayP.sqrMagnitude;
                                if (dp2 > 0.0001f && dp2 < 0.4225f)
                                    repel += awayP.normalized * (0.65f - Mathf.Sqrt(dp2));
                            }
                            stepVec += Vector3.ClampMagnitude(repel * 1.4f * dt, step * 0.8f);
                        }
                        transform.localPosition = here + stepVec;
                        speed = stepVec.magnitude / dt;
                    }
                }
            }
            else if ((Talking || playerNear) && Kind != RobotKind.Cook)
            {
                if (toPlayer.sqrMagnitude > 0.01f)
                    _yaw = Mathf.MoveTowardsAngle(_yaw, Mathf.Atan2(toPlayer.x, toPlayer.z) * Mathf.Rad2Deg, 200f * dt);
            }
            _moving = Mathf.Lerp(_moving, speed, 1f - Mathf.Exp(-dt * 6f));
            transform.localRotation = Quaternion.Euler(0f, _yaw, 0f);
            Animate(dt, playerNear || Talking, toPlayer);
            if (_loop != null)
            {
                if (Kind == RobotKind.Guide) _loop.Level = 1f;
                else if (Kind == RobotKind.Cook) _loop.Level = Talking ? 0.4f : 1f;
                else _loop.Level = Mathf.Clamp01(_moving / Mathf.Max(0.1f, Speed));
            }
            if (!Talking) Servos(dt);
        }

        private void Animate(float dt, bool attentive, Vector3 toPlayer)
        {
            switch (Kind)
            {
                case RobotKind.Guide:
                {
                    float bob = Mathf.Sin(_clock * 2.1f) * 0.05f;
                    _body.localPosition = new Vector3(0f, bob, 0f);
                    _body.localRotation = Quaternion.Euler(_moving * 14f, 0f, Mathf.Sin(_clock * 1.3f) * 3f);
                    foreach (Transform r in _rotors) r.Rotate(0f, 2200f * dt, 0f, Space.Self);
                    if (_eyeLight != null) _eyeLight.intensity = 0.4f + Mathf.Sin(_clock * 3f) * 0.08f;
                    break;
                }
                case RobotKind.Mechanic:
                {
                    float spin = _moving / 0.22f * Mathf.Rad2Deg * dt;
                    foreach (Transform w in _wheels) w.Rotate(spin, 0f, 0f, Space.Self);
                    // 一輪で釣り合う体の揺れ
                    float lean = _moving * 8f + Mathf.Sin(_clock * 1.7f) * 1.2f;
                    _body.localRotation = Quaternion.Euler(lean, 0f, 0f);
                    float swing = Mathf.Sin(_clock * 3.2f) * 10f * Mathf.Clamp01(_moving * 2f);
                    _armL.localRotation = Quaternion.Euler(swing, 0f, 4f);
                    _armR.localRotation = Quaternion.Euler(-swing + (attentive ? -25f : 0f), 0f, -4f);
                    if (_head != null) _head.localRotation = Quaternion.Euler(attentive ? -8f : Mathf.Sin(_clock * 0.5f) * 5f, Mathf.Sin(_clock * 0.37f) * (attentive ? 2f : 18f), 0f);
                    break;
                }
                case RobotKind.Inventory:
                {
                    float spin = _moving / 0.08f * Mathf.Rad2Deg * dt;
                    foreach (Transform w in _wheels) w.Rotate(spin, 0f, 0f, Space.Self);
                    // 止まっている間は棚を走査する
                    float scan = _moving < 0.05f && !attentive ? Mathf.Sin(_clock * 1.6f) * 50f : 0f;
                    _scanner.localRotation = Quaternion.Euler(Mathf.Sin(_clock * 2.3f) * (attentive ? 2f : 8f), scan, 0f);
                    break;
                }
                case RobotKind.Cook:
                {
                    // 振る・混ぜる・置く、の繰り返し
                    float t = _clock;
                    float toss = Mathf.Max(0f, Mathf.Sin(t * 2.6f)) * 22f;
                    _armL.localRotation = Quaternion.Euler(-toss, 0f, 0f);
                    _armR.localRotation = Quaternion.Euler(Mathf.Sin(t * 5.1f) * 12f, Mathf.Sin(t * 3.3f) * 15f, 0f);
                    float dip = 0.06f * Mathf.Sin(t * 0.8f);
                    _drop.localPosition = new Vector3(0f, dip, 0f);
                    // 人が来たら顔だけ向ける
                    float face = 0f;
                    if (attentive && toPlayer.sqrMagnitude > 0.01f)
                        face = Mathf.DeltaAngle(_yaw, Mathf.Atan2(toPlayer.x, toPlayer.z) * Mathf.Rad2Deg);
                    _head.localRotation = Quaternion.Slerp(_head.localRotation, Quaternion.Euler(attentive ? -10f : 6f, Mathf.Clamp(face, -70f, 70f), 0f), 1f - Mathf.Exp(-dt * 5f));
                    break;
                }
            }
        }

        private void Servos(float dt)
        {
            _servoTimer -= dt;
            if (_servoTimer > 0f) return;
            _servoTimer = Kind == RobotKind.Cook ? Random.Range(2.5f, 5f) : Random.Range(4f, 11f);
            VoyageAudio audio = VoyageAudio.Instance;
            if (audio == null) return;
            Vector3 at = _head != null ? _head.position : transform.position;
            if (Kind == RobotKind.Cook)
            {
                string cue = audio.FirstAvailable(Random.value < 0.5f ? "sfx_kitchen_chop" : "sfx_plates", "sfx_kitchen_chop", "sfx_plates");
                audio.PlayAt(cue, AudioBus.Effects, at, 0.55f, 0.06f, 12f);
            }
            else
            {
                audio.PlayAt(audio.FirstAvailable("sfx_servo"), AudioBus.Effects, at, Kind == RobotKind.Guide ? 0.25f : 0.4f, 0.12f, 9f);
            }
        }
    }
}
