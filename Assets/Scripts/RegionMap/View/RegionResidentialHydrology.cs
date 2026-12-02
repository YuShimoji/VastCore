using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    [DefaultExecutionOrder(100)]
    public sealed class RegionResidentialHydrology : MonoBehaviour
    {
        // Bungalow plan: 10.88 m by 9.64 m including eaves. One of the two gutter runs feeds this diverter.
        private const double RoofArea = 10.88 * 9.64 * .5, CollectionEfficiency = .90;
        // Pilot estimates: the closed tank has no metered volume or internal section.
        private const double TankCapacity = 1130, TankDepth = .88, TankTapRate = .22;
        private const float BucketFloor = .035f, BucketRim = .356f, BucketBaseRadius = .160f, BucketRimRadius = .209f;
        private const double BucketDrainRate = .018, BasinDryLoss = .005, BasinDrainRate = .065;
        private const float Tick = .1f;
        private static readonly Vector3 TapVelocity = Vector3.forward * .22f;
        private static readonly int FilmId = Shader.PropertyToID("_Film");
        private static readonly int GeometryWaterId = Shader.PropertyToID("_GeometryWater");

        [SerializeField] private RegionResidentialRain rain;
        [SerializeField] private Camera eye;
        [SerializeField] private MeshCollider[] ground;
        [SerializeField] private Transform bucket;
        [SerializeField] private Vector3 overflow, tap;
        [SerializeField] private Vector3[] stationEyes, stationLooks;

        private readonly Reservoir tank = new(TankCapacity), cup = new(BucketLitresAt(BucketRim - BucketFloor));
        private Reservoir pond;
        private ResidentialDepression depression;
        private Material water;
        private Mesh groundMesh, bucketMesh, bucketWaterMesh, runoffFilmMesh, runoffPoolMesh;
        private Renderer groundSurface, bucketSurface, runoffFilm, runoffPool;
        private LineRenderer tankOverflow, tankDrain, bucketOverflow;
        private MaterialPropertyBlock film;
        private int station;
        private float elapsed, remaining, lastPondY = float.NegativeInfinity;
        private float lastRunoffY = float.NegativeInfinity;
        private double rainExposure, stepSeconds, drainSeconds, simulatedSeconds;
        private Vector3 walkPosition;
        private Quaternion walkRotation;
        private float walkFov;
        private float walkProgress;

        public bool Draining { get; set; }
        public int TestSpeed { get; set; } = 1;
        public double ElapsedSeconds => simulatedSeconds;
        public Reservoir Tank => tank;
        public Reservoir Bucket => cup;
        public Reservoir Pond => pond;
        public ResidentialTapRunoff TapRunoff { get; private set; }
        public double TankWaterDepth => tank.Litres / tank.Capacity * TankDepth;
        public float BucketWaterDepth { get; private set; }
        public float PondElevation { get; private set; }
        public double PondArea { get; private set; }
        public Vector3 PondBottom => depression.Bottom;
        public float PondSpill => depression.SpillElevation;

        public void Configure(RegionResidentialRain weather, Camera camera, MeshCollider[] terrain, Transform vessel,
            Vector3 spillPort, Vector3 drainPort, Vector3[] eyes, Vector3[] targets)
        {
            rain = weather;
            eye = camera;
            ground = terrain;
            bucket = vessel;
            overflow = spillPort;
            tap = drainPort;
            stationEyes = eyes;
            stationLooks = targets;
        }

        private void Start()
        {
            var shader = Shader.Find("Vastcore/Residential Rain Film");
            water = new Material(shader) { name = "Residential standing and flowing water" };
            water.SetFloat(GeometryWaterId, 1f);
            film = new MaterialPropertyBlock();
            OpenBucket();
            bucketSurface = MakeBucketSurface();
            tankOverflow = MakeStream("Tank overflow", .036f);
            tankDrain = MakeStream("Tank tap discharge", .021f);
            bucketOverflow = MakeStream("Bucket rim overflow", .010f);
            // Seed search is restricted to the right-hand gutter around the longitudinal low point.
            try
            {
                depression = new ResidentialDepression(ground, new Rect(-6f, 27f, 10f, 42f),
                    new Rect(-1.8f, 44f, 2.6f, 12f), .075f);
                pond = new Reservoir(depression.CapacityLitres);
                PondElevation = depression.Bottom.y;
                groundMesh = new Mesh { name = "Water clipped to the measured road depression", indexFormat = IndexFormat.UInt32 };
                groundMesh.MarkDynamic();
                groundSurface = MakeSurface("Ground water", groundMesh);
            }
            catch (InvalidOperationException error)
            {
                Debug.LogException(error, this);
            }
            try
            {
                runoffFilmMesh = new Mesh { name = "Water film along the residential tap runoff route" };
                runoffFilmMesh.MarkDynamic();
                runoffPoolMesh = new Mesh { name = "Water clipped to the residential plot depression", indexFormat = IndexFormat.UInt32 };
                runoffPoolMesh.MarkDynamic();
                Vector3 landing = ResidentialDepression.SampleGround(ground, tap);
                for (int i = 0; i < 3; i++)
                    landing = ResidentialDepression.SampleGround(ground, tap + TapVelocity * FallTime(tap, landing.y));
                TapRunoff = new ResidentialTapRunoff(ground, landing, runoffFilmMesh);
                runoffFilm = MakeSurface("Tap runoff film", runoffFilmMesh);
                runoffPool = MakeSurface("Tap receiving depression", runoffPoolMesh);
            }
            catch (InvalidOperationException error)
            {
                Debug.LogException(error, this);
            }
            ShowStation(1);
        }

        private void LateUpdate()
        {
            if (!water) return;
            Keyboard keys = Keyboard.current;
            if (keys != null)
            {
                if (keys.hKey.wasPressedThisFrame) TestSpeed = TestSpeed == 1 ? 60 : TestSpeed == 60 ? 1200 : 1;
                if (keys.jKey.wasPressedThisFrame) Draining = !Draining;
                if (keys.cKey.wasPressedThisFrame) ShowStation((station + 1) % (stationEyes.Length + 1));
            }

            float seconds = Time.deltaTime;
            double scaledSeconds = seconds * (double)TestSpeed;
            elapsed += seconds;
            rainExposure += (rain.Rate >= .05f ? rain.Rate : 0f) * scaledSeconds;
            stepSeconds += scaledSeconds;
            if (Draining) drainSeconds += scaledSeconds;
            remaining += seconds;
            if (remaining < Tick) return;

            double duration = stepSeconds;
            double rainfallMillimetres = rainExposure / 3600d;
            simulatedSeconds += duration;
            tank.Advance(rainfallMillimetres * RoofArea * CollectionEfficiency, TankTapRate * drainSeconds, duration);
            TapRunoff?.Advance(tank.LastOutflow, duration);
            double opening = Math.PI * BucketRimRadius * BucketRimRadius;
            cup.Advance(rainfallMillimetres * opening, BucketDrainRate * drainSeconds, duration);
            pond?.Advance(rainfallMillimetres * depression.FullArea,
                BasinDryLoss * (duration - drainSeconds) + BasinDrainRate * drainSeconds, duration);
            remaining = 0f;
            rainExposure = 0d;
            stepSeconds = 0d;
            drainSeconds = 0d;
            UpdateSurfaces();
        }

        public void ShowStation(int index)
        {
            var walk = eye.GetComponent<RegionParkWalk>();
            if (index == 0)
            {
                if (station != 0)
                {
                    walk.enabled = true;
                    walk.ShowProgress(walkProgress);
                    eye.transform.SetPositionAndRotation(walkPosition, walkRotation);
                    eye.fieldOfView = walkFov;
                }
            }
            else
            {
                if (station == 0)
                {
                    walkPosition = eye.transform.position;
                    walkRotation = eye.transform.rotation;
                    walkFov = eye.fieldOfView;
                    walkProgress = walk.Progress;
                }
                walk.enabled = false;
                Vector3 position = stationEyes[index - 1];
                Vector3 target = stationLooks[index - 1];
                if (index == 3 && depression != null)
                {
                    position += depression.Bottom;
                    target += depression.Bottom;
                }
                eye.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
                eye.fieldOfView = index == 2 ? 42f : 50f;
            }
            station = index;
        }

        public void SetWaterVisible(bool visible)
        {
            foreach (Renderer renderer in new Renderer[] { groundSurface, bucketSurface, tankOverflow, tankDrain, bucketOverflow,
                runoffFilm, runoffPool })
                if (renderer) renderer.forceRenderingOff = !visible;
        }

        private void UpdateSurfaces()
        {
            float intensity = Mathf.Pow(Mathf.Clamp01(rain.Rate / 50f), .43f);
            film.SetVector(FilmId, new Vector4(1f, intensity, elapsed, 0f));
            BucketWaterDepth = BucketDepthAt(cup.Litres);
            float y = BucketFloor + BucketWaterDepth;
            float radius = Mathf.Lerp(BucketBaseRadius, BucketRimRadius, BucketWaterDepth / (BucketRim - BucketFloor)) - .006f;
            bucketSurface.transform.localPosition = Vector3.up * y;
            bucketSurface.transform.localScale = new Vector3(radius, 1f, radius);
            bucketSurface.enabled = cup.Litres > .001;
            bucketSurface.SetPropertyBlock(film);

            if (pond != null)
            {
                PondElevation = depression.WaterElevation(pond.Litres);
                groundSurface.enabled = pond.Litres > .001;
                if (groundSurface.enabled && Mathf.Abs(lastPondY - PondElevation) >= .00002f)
                {
                    PondArea = depression.Draw(groundMesh, PondElevation);
                    lastPondY = PondElevation;
                }
                if (!groundSurface.enabled)
                {
                    PondArea = 0;
                    lastPondY = float.NegativeInfinity;
                }
                film.SetFloat(GeometryWaterId, 2f);
                groundSurface.SetPropertyBlock(film);
                film.SetFloat(GeometryWaterId, 1f);
            }
            if (TapRunoff != null)
            {
                float runoffY = TapRunoff.WaterY;
                runoffFilm.enabled = TapRunoff.DrawFilm();
                runoffPool.enabled = TapRunoff.Receiver.Litres > .001d;
                if (runoffPool.enabled && Mathf.Abs(lastRunoffY - runoffY) >= .00002f)
                {
                    TapRunoff.DrawReceiver(runoffPoolMesh, runoffY);
                    lastRunoffY = runoffY;
                }
                if (!runoffPool.enabled)
                {
                    TapRunoff.ClearReceiverArea();
                    lastRunoffY = float.NegativeInfinity;
                }
                film.SetFloat(GeometryWaterId, 3f);
                runoffFilm.SetPropertyBlock(film);
                film.SetFloat(GeometryWaterId, 2f);
                runoffPool.SetPropertyBlock(film);
                film.SetFloat(GeometryWaterId, 1f);
            }
            DrawStream(tankOverflow, overflow, Vector3.zero, tank.OverflowRate);
            DrawStream(tankDrain, tap, TapVelocity, tank.OutflowRate, TapRunoff?.Landing.y);
            Vector3 bucketStart = bucket.TransformPoint(new Vector3(0f, BucketRim, BucketRimRadius + .006f));
            DrawStream(bucketOverflow, bucketStart, Vector3.forward * .23f, cup.OverflowRate);
        }

        private static float FallTime(Vector3 start, float groundY) =>
            Mathf.Sqrt(2f * Mathf.Max(0f, start.y - groundY) / 9.81f);

        private void DrawStream(LineRenderer stream, Vector3 start, Vector3 velocity, double litresPerSecond, float? landingY = null)
        {
            stream.enabled = litresPerSecond > .00005d;
            if (!stream.enabled) return;
            stream.SetPropertyBlock(film);
            float groundY = start.y - 1.5f;
            if (landingY.HasValue) groundY = landingY.Value;
            else
            {
                var ray = new Ray(start + velocity * .20f + Vector3.up * .10f, Vector3.down);
                foreach (MeshCollider surface in ground)
                    if (surface.Raycast(ray, out RaycastHit hit, 2f)) groundY = Mathf.Max(groundY, hit.point.y);
            }
            float fallTime = FallTime(start, groundY);
            for (int i = 0; i < stream.positionCount; i++)
            {
                float time = fallTime * i / (stream.positionCount - 1);
                stream.SetPosition(i, start + velocity * time + Vector3.down * (4.905f * time * time));
            }
        }

        private LineRenderer MakeStream(string label, float width)
        {
            var obj = new GameObject(label);
            obj.transform.SetParent(transform, false);
            var stream = obj.AddComponent<LineRenderer>();
            stream.sharedMaterial = water;
            stream.positionCount = 12;
            stream.startWidth = width;
            stream.endWidth = width * .43f;
            stream.shadowCastingMode = ShadowCastingMode.Off;
            stream.enabled = false;
            return stream;
        }

        private Renderer MakeSurface(string label, Mesh mesh)
        {
            var obj = new GameObject(label);
            obj.transform.SetParent(transform, false);
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = water;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.enabled = false;
            return renderer;
        }

        private Renderer MakeBucketSurface()
        {
            // The existing bucket has a 14-sided tapered interior. Keep the water inside the lip.
            const int sides = 14;
            var points = new Vector3[sides + 1];
            var faces = new int[sides * 3];
            for (int i = 0; i < sides; i++)
            {
                float angle = 2f * Mathf.PI * i / sides;
                points[i + 1] = new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle));
                faces[i * 3 + 1] = i + 1;
                faces[i * 3 + 2] = (i + 1) % sides + 1;
            }
            bucketWaterMesh = new Mesh { name = "Bucket water cross section", vertices = points, triangles = faces };
            Renderer surface = MakeSurface("Bucket water", bucketWaterMesh);
            surface.transform.SetParent(bucket, false);
            return surface;
        }

        private void OpenBucket()
        {
            // In this scene only: reuse the prop's shell, remove the mop and solid top caps,
            // then expose the inner faces and the floor of the opening.
            var filter = bucket.GetComponent<MeshFilter>();
            bucketMesh = Instantiate(filter.sharedMesh);
            bucketMesh.name = "Mop bucket, open for hydrology";
            Vector3[] points = bucketMesh.vertices;
            for (int slot = 0; slot < 2; slot++)
            {
                int[] original = bucketMesh.GetTriangles(slot);
                var shell = new List<int>(original.Length * 2);
                for (int i = 0; i < original.Length; i += 3)
                {
                    int a = original[i], b = original[i + 1], c = original[i + 2];
                    bool Plane(float y) => Mathf.Abs(points[a].y - y) < .0001f &&
                        Mathf.Abs(points[b].y - y) < .0001f && Mathf.Abs(points[c].y - y) < .0001f;
                    if (slot == 0 ? Plane(.340f) : Plane(.324f) || Plane(.358f)) continue;
                    shell.AddRange(new[] { a, b, c });
                    if (slot == 0 || points[a].y >= .324f)
                        shell.AddRange(new[] { a, c, b });
                }
                bucketMesh.SetTriangles(shell, slot, false);
            }
            bucketMesh.SetTriangles(Array.Empty<int>(), 2);
            filter.sharedMesh = bucketMesh;
        }

        private static double BucketLitresAt(double depth)
        {
            double radius = BucketBaseRadius + (BucketRimRadius - BucketBaseRadius) * depth / (BucketRim - BucketFloor);
            double section = 7d * Math.Sin(2d * Math.PI / 14d);
            return 1000d * section * depth * (BucketBaseRadius * BucketBaseRadius + BucketBaseRadius * radius + radius * radius) / 3d;
        }

        private static float BucketDepthAt(double litres)
        {
            float lower = 0, upper = BucketRim - BucketFloor;
            for (int i = 0; i < 18; i++)
            {
                float middle = (lower + upper) * .5f;
                if (BucketLitresAt(middle) < litres) lower = middle;
                else upper = middle;
            }
            return (lower + upper) * .5f;
        }

        private void OnGUI()
        {
            if (!water) return;
            string pondStatus = pond == null ? "Road depression unavailable" :
                $"Puddle {pond.Litres:F1} L   {PondArea:F2} m²   {(PondElevation - depression.Bottom.y) * 1000f:F1} mm deep";
            string runoffStatus = TapRunoff == null ? "Tap runoff unavailable" :
                $"Tap runoff {TapRunoff.StoredFilm:F1} L · Plot pool {TapRunoff.Receiver.Litres:F1} L · Off plot {TapRunoff.Exported:F1} L";
            GUI.Box(new Rect(12, 40, 466, 82),
                $"C View · H Water time {TestSpeed}× · J Drain {(Draining ? "open" : "closed")}\n" +
                $"Tank {tank.Litres:F1} / {tank.Capacity:F0} L · Bucket {cup.Litres:F1} / {cup.Capacity:F1} L\n" +
                pondStatus + "\n" + runoffStatus);
        }

        private void OnDestroy()
        {
            if (bucketMesh) Destroy(bucketMesh);
            if (bucketWaterMesh) Destroy(bucketWaterMesh);
            if (groundMesh) Destroy(groundMesh);
            if (runoffFilmMesh) Destroy(runoffFilmMesh);
            if (runoffPoolMesh) Destroy(runoffPoolMesh);
            if (water) Destroy(water);
        }

        public sealed class Reservoir
        {
            public double Capacity { get; }
            public double Litres { get; private set; }
            public double Input { get; private set; }
            public double Outflow { get; private set; }
            public double Overflow { get; private set; }
            public double InflowRate { get; private set; }
            public double OutflowRate { get; private set; }
            public double OverflowRate { get; private set; }
            internal double LastOutflow { get; private set; }
            public double BalanceError => Input - Litres - Outflow - Overflow;

            public Reservoir(double capacity) => Capacity = capacity;

            public void Advance(double input, double requestedOutflow, double seconds)
            {
                double available = Litres + input;
                double outflow = Math.Min(available, requestedOutflow);
                double overflow = Math.Max(0, available - outflow - Capacity);
                Litres = available - outflow - overflow;
                Input += input;
                Outflow += outflow;
                LastOutflow = outflow;
                Overflow += overflow;
                InflowRate = input / seconds;
                OutflowRate = outflow / seconds;
                OverflowRate = overflow / seconds;
            }
        }
    }
}
