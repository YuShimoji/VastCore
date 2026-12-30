using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>scripts/blender/build_vehicles.py の出力（FBX・共有テクスチャ・vehicles.json）から、乗り物の prefab を作る。</summary>
    internal static class RegionVehicleAssets
    {
        private const string Art = "Assets/Art/Vehicles/";
        private const string Prefabs = "Assets/Resources/RegionMap3D/Vehicles/";
        private const string Detail = Art + "vehicle_detail.png";
        private const int Layers = 6, Lods = 3;
        private static readonly float[] LodHeights = { 0.22f, 0.07f, 0.008f };
        private static readonly float[] ParkedLodHeights = { 0.60f, 0.28f, 0.105f }; // 駐車中のハッチバックと同じ

        [Serializable] private sealed class Table { public Row[] vehicles; }

        [Serializable] private sealed class Box { public Vector3 center, size; }

        [Serializable]
        private sealed class Row
        {
            public string id;
            public Color paint, frame, accent;
            public float ground, dust;
            public Vector3[] wheels, rotors;
            public Vector2 armPivot, shockTop;
            public Vector3 spare, driver, highest;
            public bool standing;
            public Box[] colliders;
            public int[] triangles;
        }

        [MenuItem("Vastcore/Region Map/Rebuild Vehicles")]
        internal static void Rebuild()
        {
            Directory.CreateDirectory(Prefabs);
            AssetDatabase.Refresh();
            Material material = CreateMaterial();
            foreach (Row row in JsonUtility.FromJson<Table>(File.ReadAllText(Art + "vehicles.json")).vehicles) Build(row, material);
            AssetDatabase.SaveAssets();
        }

        public static void RebuildFromCommandLine()
        {
            try
            {
                Rebuild();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        /// <summary>軸変換を焼き込まずに取り込むと、車体だけが前後逆になる。組み直さずに使う前に確かめる。</summary>
        internal static void CheckImports()
        {
            foreach (string file in Directory.GetFiles(Art, "*.fbx"))
                if (!(AssetImporter.GetAtPath(file.Replace('\\', '/')) is ModelImporter { bakeAxisConversion: true }))
                    throw new InvalidDataException(file + ": 取り込み設定が違う。Vastcore/Region Map/Rebuild Vehicles を実行する");
        }

        private static Material CreateMaterial()
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(Detail);
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            if (settings.textureShape != TextureImporterShape.Texture2DArray || settings.flipbookRows != Layers || settings.sRGBTexture)
            {
                settings.textureShape = TextureImporterShape.Texture2DArray;
                settings.flipbookColumns = 1;
                settings.flipbookRows = Layers;
                settings.sRGBTexture = false;
                settings.alphaIsTransparency = false;
                settings.wrapMode = TextureWrapMode.Repeat;
                settings.filterMode = FilterMode.Trilinear;
                settings.aniso = 8;
                settings.mipmapEnabled = true;
                importer.SetTextureSettings(settings);
                importer.maxTextureSize = 2048; // 1層ごとに効く（元の画像の縦 6144 は縮まない）
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                importer.SaveAndReimport();
            }
            var detail = AssetDatabase.LoadAssetAtPath<Texture2DArray>(Detail);
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/RegionMap3D/RegionVehicle.shader");
            if (!detail || detail.depth != Layers || !shader) throw new InvalidDataException("Missing vehicle shader or detail layers");
            const string path = Prefabs + "vehicle.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) AssetDatabase.CreateAsset(material = new Material(shader), path);
            material.shader = shader;
            var fresh = new Material(shader);
            material.CopyPropertiesFromMaterial(fresh); // シェーダーの既定値を変えた時、前の値が残らないように
            Object.DestroyImmediate(fresh);
            material.SetTexture("_DetailMap", detail);
            EditorUtility.SetDirty(material);
            Debug.Log($"[Vehicles] shared texture {detail.width}x{detail.height}x{detail.depth} {detail.format}");
            return material;
        }

        private static void Build(Row row, Material material)
        {
            var meshes = new Dictionary<string, Mesh>[Lods];
            for (int lod = 0; lod < Lods; lod++)
            {
                string path = $"{Art}{row.id}_lod{lod}.fbx";
                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (!importer) throw new InvalidDataException(path);
                if (!importer.bakeAxisConversion || importer.materialImportMode != ModelImporterMaterialImportMode.None || importer.importAnimation)
                {
                    importer.bakeAxisConversion = true;
                    importer.materialImportMode = ModelImporterMaterialImportMode.None;
                    importer.importAnimation = false;
                    importer.importNormals = ModelImporterNormals.Import;
                    importer.importTangents = ModelImporterTangents.CalculateMikk;
                    importer.SaveAndReimport();
                }
                meshes[lod] = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Mesh>().ToDictionary(mesh => mesh.name);
            }
            Check(row, meshes[0]);

            var root = new GameObject(row.id);
            try
            {
                RegionVehicleRig rig = null;
                if (row.standing) material = StandingMaterial(row, material);
                else
                {
                    rig = root.AddComponent<RegionVehicleRig>();
                    rig.Paint = row.paint;
                    rig.Frame = row.frame;
                    rig.Accent = row.accent;
                    rig.Ground = row.ground;
                    rig.Dust = row.dust;
                    rig.ArmPivot = row.armPivot;
                    rig.ShockTop = row.shockTop;
                }
                var renderers = new List<Renderer>[Lods];
                for (int i = 0; i < Lods; i++) renderers[i] = new List<Renderer>();

                Transform Add(string mesh, string name, Vector3 position, bool mirror = false)
                {
                    var node = new GameObject(name).transform;
                    node.SetParent(root.transform, false);
                    node.localPosition = position;
                    if (mirror) node.localScale = new Vector3(-1f, 1f, 1f);
                    for (int lod = 0; lod < Lods; lod++)
                    {
                        if (!meshes[lod].TryGetValue(mesh, out Mesh shape)) continue;
                        var child = new GameObject("LOD" + lod);
                        child.transform.SetParent(node, false);
                        child.AddComponent<MeshFilter>().sharedMesh = shape;
                        var renderer = child.AddComponent<MeshRenderer>();
                        renderer.sharedMaterial = material;
                        renderer.shadowCastingMode = lod < 2 ? ShadowCastingMode.On : ShadowCastingMode.Off;
                        renderers[lod].Add(renderer);
                    }
                    return node;
                }

                Add("Body", "Body", Vector3.zero);
                foreach (Box box in row.colliders ?? Array.Empty<Box>())
                {
                    var body = root.AddComponent<BoxCollider>();
                    body.center = box.center;
                    body.size = box.size;
                }
                if (!row.standing && row.wheels != null && row.wheels.Length > 0)
                {
                    var wheels = new List<Transform>();
                    var hubs = new List<Transform>();
                    var arms = new List<Transform>();
                    var shocks = new List<Transform>();
                    foreach (Vector3 at in row.wheels)
                    {
                        foreach (int side in new[] { -1, 1 })
                        {
                            // 物理の節へ移すので、車輪と泥よけの位置は節の原点。置いただけの車のために休んだ位置を入れておく
                            var rest = new Vector3(side * at.x, at.y, at.z);
                            hubs.Add(Add("Hub", "Hub " + hubs.Count, rest, side < 0));
                            wheels.Add(Add("Wheel", "Wheel " + wheels.Count, rest, side < 0));
                            arms.Add(Add("Arm", "Arm " + arms.Count, rest));
                            shocks.Add(Add("Shock", "Shock " + shocks.Count, rest));
                        }
                    }
                    rig.Wheels = wheels.ToArray();
                    rig.Hubs = hubs.ToArray();
                    rig.Arms = arms.ToArray();
                    rig.Shocks = shocks.ToArray();
                    if (row.spare != Vector3.zero) Add("Wheel", "Spare", row.spare).localRotation = Quaternion.Euler(0f, 90f, 0f);
                    rig.DriverSeat = new GameObject("Driver Seat").transform;
                    rig.DriverSeat.SetParent(root.transform, false);
                    rig.DriverSeat.localPosition = row.driver;
                }
                if (row.rotors != null)
                {
                    var rotors = new List<Transform>();
                    foreach (Vector3 at in row.rotors)
                        foreach (int side in new[] { 1, -1 }) rotors.Add(Add("Rotor", "Rotor " + rotors.Count, new Vector3(side * at.x, at.y, at.z)));
                    rig.Rotors = rotors.ToArray();
                }

                var group = root.AddComponent<LODGroup>();
                group.SetLODs(Enumerable.Range(0, Lods).Select(i => new LOD((row.standing ? ParkedLodHeights : LodHeights)[i], renderers[i].ToArray())).ToArray());
                group.RecalculateBounds();
                if (!PrefabUtility.SaveAsPrefabAsset(root, Prefabs + row.id + ".prefab")) throw new IOException("Unable to save " + row.id);
                Debug.Log($"[Vehicles] {row.id}: triangles {string.Join("/", row.triangles)}, renderers per LOD {renderers[0].Count}, body {meshes[0]["Body"].bounds.size:F2} m");
            }
            finally { Object.DestroyImmediate(root); }
        }

        /// <summary>動かない車の材質。1台ごとの色は RegionParkedCars が複製して替える。</summary>
        private static Material StandingMaterial(Row row, Material shared)
        {
            string path = Prefabs + row.id + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material) AssetDatabase.CreateAsset(material = new Material(shared), path);
            material.shader = shared.shader;
            material.CopyPropertiesFromMaterial(shared);
            material.SetColor("_Paint", row.paint);
            material.SetColor("_Frame", row.frame);
            material.SetColor("_Accent", row.accent);
            material.SetFloat("_Wear", 0.25f);
            material.SetFloat("_Dust", row.dust);
            material.SetFloat("_LampGlow", 0f);
            material.SetFloat("_BrakeGlow", 0f);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>軸の取り違えと左右の反転、材質番号と頂点の値の欠けを、組む前に止める。</summary>
        private static void Check(Row row, Dictionary<string, Mesh> meshes)
        {
            Mesh body = meshes["Body"];
            if (body.colors32.Length != body.vertexCount || body.uv2.Length != body.vertexCount) throw new InvalidDataException(row.id + ": vertex colour or material number is missing");
            if (body.uv2.Any(id => id.x < -0.01f || id.x > 15.01f)) throw new InvalidDataException(row.id + ": material number out of range");
            // Blender 側で最も高い点。車はアンテナの先が左右どちらかに寄っているので、反転も分かる
            Vector3 top = body.vertices.OrderByDescending(v => v.y).First();
            if (Mathf.Abs(top.y - row.highest.y) > 0.01f || !body.vertices.Any(v => (v - row.highest).sqrMagnitude < 1e-4f))
                throw new InvalidDataException($"{row.id}: the highest point should be {row.highest:F2}, but is {top:F2}");
            if (row.standing || row.wheels == null || row.wheels.Length == 0) return;
            if (meshes["Wheel"].bounds.max.x <= -meshes["Wheel"].bounds.min.x - 0.02f) throw new InvalidDataException(row.id + ": the wheel face points inwards");
        }
    }
}
