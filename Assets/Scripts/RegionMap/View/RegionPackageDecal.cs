using System;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Vastcore.RegionMap
{
    /// <summary>
    /// One <c>decals[]</c> entry of an environment package's layout.json: a URP DBuffer decal (crack, stain, drain, rain streaks)
    /// projected onto the package's ground or walls. The renderer's Decal feature (DBuffer) draws it on every shader that reads
    /// the DBuffer (EnvironmentPackageGround, RegionProp, RegionTownSolid, RegionTerrain).
    /// </summary>
    [Serializable]
    public sealed class RegionPackageDecalSettings
    {
        public string name = "";
        /// <summary>Colour map; its alpha is the decal's opacity (e.g. ambientCG Color with Opacity packed in alpha).</summary>
        public string baseMap = "";
        public string normalMap = "";
        public float normalBlend = 0.5f;
        /// <summary>Centre of the projector in package space (m). For ground decals put it on the surface.</summary>
        public float[] position = Array.Empty<float>();
        /// <summary>Width, length and projection depth (m).</summary>
        public float[] size = { 1f, 1f, 0.5f };
        /// <summary>Pitch 90 projects straight down (ground); pitch 0 projects horizontally along the yaw (walls).</summary>
        public float yaw = 0f, pitch = 90f, roll = 0f;
        public float opacity = 1f;
        public float drawDistance = 120f;
        public string source = "";

        public Vector3 Position => new Vector3(position[0], position[1], position[2]);
        public Vector3 Size => new Vector3(size[0], size[1], size[2]);
        public Quaternion Rotation => Quaternion.Euler(pitch, yaw, roll);

        /// <summary>Throws when the entry cannot be placed.</summary>
        public void Validate(string where)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("decals need a name in " + where);
            if (string.IsNullOrWhiteSpace(baseMap)) throw new ArgumentException("decal " + name + " needs a baseMap in " + where);
            if (string.IsNullOrWhiteSpace(source)) throw new ArgumentException("decal " + name + " needs a source in " + where);
            if (position == null || position.Length != 3) throw new ArgumentException("decal " + name + ": position is [x, y, z] in " + where);
            if (size == null || size.Length != 3 || size[0] <= 0f || size[1] <= 0f || size[2] <= 0f || size[0] > 40f || size[1] > 40f)
                throw new ArgumentException("decal " + name + ": size is [width, length, depth], positive and at most 40 m wide in " + where);
            if (opacity < 0f || opacity > 1f) throw new ArgumentException("decal " + name + ": opacity is within 0-1 in " + where);
            if (normalBlend < 0f || normalBlend > 1f) throw new ArgumentException("decal " + name + ": normalBlend is within 0-1 in " + where);
        }
    }

    /// <summary>Places a DBuffer decal projector on a node (kept in the package prefab).</summary>
    public static class RegionPackageDecal
    {
        /// <summary>The URP decal Shader Graph that projects a colour map (alpha = opacity) and a normal map.</summary>
        public const string ShaderName = "Shader Graphs/Decal";

        public static Component Place(GameObject node, Material material, RegionPackageDecalSettings settings)
        {
            var projector = node.AddComponent<DecalProjector>();
            projector.material = material;
            projector.size = settings.Size;
            // The box is centred on the node, so a ground decal placed on the surface reaches above and below it.
            projector.pivot = Vector3.zero;
            projector.fadeFactor = settings.opacity;
            projector.drawDistance = settings.drawDistance > 0f ? settings.drawDistance : 120f;
            return projector;
        }

        /// <summary>Configures a decal material (a new one or a saved one being rebuilt).</summary>
        public static void Configure(Material material, Texture2D baseMap, Texture2D normalMap, float normalBlend)
        {
            material.SetTexture("Base_Map", baseMap);
            if (normalMap) material.SetTexture("Normal_Map", normalMap);
            material.SetFloat("Normal_Blend", normalMap ? normalBlend : 0f);
            material.enableInstancing = true;
        }
    }
}
