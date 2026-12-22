using System;
using UnityEngine;
using Point = System.Numerics.Vector3;

namespace Vastcore.RegionMap.Editor
{
    public static class RegionPropMeshBake
    {
        /// <summary>Pass a writable bake copy, never the imported source mesh.</summary>
        public static void Apply(Mesh mesh, RegionPropDeform field)
        {
            if (field.IsIdentity) return;
            if (mesh.normals.Length != mesh.vertexCount) mesh.RecalculateNormals();
            var positions = Array.ConvertAll(mesh.vertices, v => new Point(v.x, v.y, v.z));
            var normals = Array.ConvertAll(mesh.normals, v => new Point(v.x, v.y, v.z));
            field.Apply(positions, normals);
            mesh.vertices = Array.ConvertAll(positions, p => new Vector3(p.X, p.Y, p.Z));
            mesh.normals = Array.ConvertAll(normals, n => new Vector3(n.X, n.Y, n.Z));
            mesh.RecalculateBounds();
        }
    }
}
