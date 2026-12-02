using System;
using System.Collections.Generic;
using UnityEngine;

namespace Vastcore.RegionMap
{
    public sealed class ResidentialTapRunoff
    {
        private const float SampleSpacing = .125f, HalfWidth = .095f;
        private const double FlowSpeed = .45, FilmLossPerMetre = .001, ReceiverLoss = .035;
        // Turn downhill along the inside of the fence, then use the existing gap at Z = 11 m.
        private static readonly Vector2[] SurveyedTurns =
        {
            new(-18.625f, 13.875f), new(-9.125f, 13.875f), new(-8.875f, 13.625f),
            new(-8.75f, 11f), new(-7.625f, 11f), new(-7.625f, 6.5f)
        };

        private readonly Vector3[] path;
        private readonly float[] distances;
        private readonly double[] film = new double[8];
        private readonly List<int> indices = new();
        private readonly Mesh ribbon;
        private readonly ResidentialDepression depression;

        public double Input { get; private set; }
        public double Infiltrated { get; private set; }
        public double StoredFilm { get; private set; }
        public double Exported => Receiver.Overflow;
        public double BalanceError => Input - StoredFilm - Receiver.Litres - Infiltrated - Exported;
        public RegionResidentialHydrology.Reservoir Receiver { get; }
        public Vector3 Bottom => depression.Bottom;
        public float Spill => depression.SpillElevation;
        public Vector3 Landing => path[0];
        public float Length => distances[distances.Length - 1];
        public float MaxRise { get; }
        public float WaterY => depression.WaterElevation(Receiver.Litres);
        public double Area { get; private set; }

        internal ResidentialTapRunoff(MeshCollider[] ground, Vector3 landing, Mesh ribbon)
        {
            this.ribbon = ribbon;
            depression = new ResidentialDepression(ground, new Rect(-10f, 3f, 5f, 10f),
                new Rect(-7.85f, 6.37f, .45f, .30f), .025f, requireContinuousGround: false);
            Receiver = new RegionResidentialHydrology.Reservoir(depression.CapacityLitres);

            var samples = new List<Vector3> { landing };
            foreach (Vector2 turn in SurveyedTurns)
                AddReach(new Vector3(turn.x, 0f, turn.y));
            AddReach(Bottom);
            path = samples.ToArray();
            distances = new float[path.Length];
            for (int i = 1; i < path.Length; i++)
            {
                distances[i] = distances[i - 1] + Vector3.Distance(path[i - 1], path[i]);
                MaxRise = Mathf.Max(MaxRise, path[i].y - path[i - 1].y);
            }
            if (MaxRise > .0015f)
                throw new InvalidOperationException($"The tap runoff route climbs {MaxRise:F4} m between terrain samples.");

            var vertices = new Vector3[path.Length * 2];
            var uv = new Vector2[vertices.Length];
            for (int i = 0; i < path.Length; i++)
            {
                Vector3 tangent = path[Math.Min(i + 1, path.Length - 1)] - path[Math.Max(0, i - 1)];
                Vector3 side = Vector3.Cross(Vector3.up, tangent).normalized * HalfWidth;
                vertices[2 * i] = ResidentialDepression.SampleGround(ground, path[i] - side) + Vector3.up * .003f;
                vertices[2 * i + 1] = ResidentialDepression.SampleGround(ground, path[i] + side) + Vector3.up * .003f;
                uv[2 * i] = new Vector2(distances[i], 0f);
                uv[2 * i + 1] = new Vector2(distances[i], 1f);
            }
            ribbon.vertices = vertices;
            ribbon.uv = uv;

            void AddReach(Vector3 end)
            {
                Vector3 start = samples[samples.Count - 1];
                start.y = end.y = 0f;
                int count = Mathf.CeilToInt(Vector3.Distance(start, end) / SampleSpacing);
                for (int step = 1; step <= count; step++)
                    samples.Add(ResidentialDepression.SampleGround(ground, Vector3.Lerp(start, end, step / (float)count)));
            }
        }

        public Vector3[] CopyRoute() => (Vector3[])path.Clone();

        internal void Advance(double litres, double seconds)
        {
            Input += litres;
            // Run substeps at high water-time speeds so the same terrain distance still has a travel time.
            int substeps = Math.Max(1, (int)Math.Ceiling(seconds * 2d));
            double dt = seconds / substeps;
            double reachLength = Length / film.Length;
            double flushedFraction = 1d - Math.Exp(-FlowSpeed * dt / reachLength);
            for (int step = 0; step < substeps; step++)
            {
                double incoming = litres / substeps;
                for (int reach = 0; reach < film.Length; reach++)
                {
                    double available = film[reach] + incoming;
                    double loss = Math.Min(available, FilmLossPerMetre * reachLength * dt);
                    Infiltrated += loss;
                    available -= loss;
                    incoming = available * flushedFraction;
                    film[reach] = available - incoming;
                }
                Receiver.Advance(incoming, ReceiverLoss * dt, dt);
                Infiltrated += Receiver.OutflowRate * dt;
            }
            StoredFilm = 0d;
            foreach (double volume in film) StoredFilm += volume;
        }

        internal bool DrawFilm()
        {
            indices.Clear();
            for (int i = 1; i < path.Length; i++)
            {
                int reach = Math.Min(film.Length - 1, (int)(distances[i] / Length * film.Length));
                if (film[reach] < .025d) continue;
                int a = (i - 1) * 2, b = i * 2;
                indices.Add(a);
                indices.Add(b);
                indices.Add(a + 1);
                indices.Add(a + 1);
                indices.Add(b);
                indices.Add(b + 1);
            }
            ribbon.SetTriangles(indices, 0);
            return indices.Count > 0;
        }

        internal void DrawReceiver(Mesh mesh, float level) => Area = depression.Draw(mesh, level);
        internal void ClearReceiverArea() => Area = 0d;
    }
}
