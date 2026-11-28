using UnityEngine;

namespace Vastcore.RegionMap
{
    [PreferBinarySerialization]
    public sealed class RegionFracturedRockAsset : ScriptableObject
    {
        internal const string Resource = "RegionMap3D/FracturedRock";

        [SerializeField] private Mesh _lod1;
        [SerializeField] private Material _rock;
        [SerializeField] private Mesh _quad;
        [SerializeField] private Material _impostor;

        internal Mesh Lod1 => _lod1;
        internal Material Rock => _rock;
        internal Mesh Quad => _quad;
        internal Material Impostor => _impostor;
    }
}
