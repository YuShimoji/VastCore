using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using UnityEngine;
using Vastcore.RegionMap;

namespace Vastcore.Tests.EditMode
{
    // On dbbd804a copy only this .cs file into Assets/Tests/EditMode.
    // Run RegionOrchardGrassBaselineTests in EditMode, save the VPR-007 lines
    // from the test output and compare with the same run after the change.
    // Use the same Editor version, OS and CPU for both runs.
    public class RegionOrchardGrassBaselineTests
    {
        internal static string Digest(Mesh mesh)
        {
            using var data = new MemoryStream();
            using var writer = new BinaryWriter(data);
            void Positions(IList<Vector3> points)
            {
                writer.Write(points.Count);
                foreach (var p in points) { writer.Write(p.x); writer.Write(p.y); writer.Write(p.z); }
            }
            Positions(mesh.vertices);
            var colors = mesh.colors;
            writer.Write(colors.Length);
            foreach (var c in colors)
            {
                writer.Write(c.r); writer.Write(c.g); writer.Write(c.b); writer.Write(c.a);
            }
            var uv = mesh.uv;
            writer.Write(uv.Length);
            foreach (var p in uv) { writer.Write(p.x); writer.Write(p.y); }
            var far = new List<Vector3>();
            mesh.GetUVs(1,far);
            Positions(far);
            var indices = mesh.triangles;
            writer.Write(indices.Length);
            foreach (int i in indices) writer.Write(i);
            writer.Flush();
            data.Position = 0;
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        internal static Mesh Original(uint seed, int form) => form switch
        {
            0 => RegionOrchardGrass.BuildMeadow(seed,true,true),
            1 => RegionOrchardGrass.BuildUnderstory(seed,false,false),
            2 => RegionOrchardGrass.BuildUnderstory(seed,false,true),
            3 => RegionOrchardGrass.BuildUnderstory(seed,true,false),
            4 => RegionOrchardGrass.BuildMeadow(seed,false),
            5 => RegionOrchardGrass.BuildMeadow(seed,true),
            _ => RegionOrchardGrass.BuildUnderstory(seed,true,true)
        };

        [Test]
        public void PrintOriginalStreams()
        {
            foreach (uint seed in new uint[] { 8, 21, 34, 47 })
            for (int form = 0; form < 7; form++)
            {
                var mesh = Original(seed,form);
                try { TestContext.WriteLine($"VPR-007 seed={seed} form={form} {Digest(mesh)}"); }
                finally { UnityEngine.Object.DestroyImmediate(mesh); }
            }
        }
    }
}
