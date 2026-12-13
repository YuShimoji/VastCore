using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        static void CapturePopulation(Camera camera, Material mat, string output)
        {
            var region = RegionGenerator.Generate(new RegionSpec { Seed = 8 });
            var coords = new RegionWorldCoordinates(region.SizeKm);
            coords.MapToWorldMeters(37.55f,57.86f,out double x,out double y);
            var sampler = new RegionDetailGroundSampler(region);
            var profile = new RegionBiomeEcologyProfile { Id = "orchard-grass-study" };
            profile.Layers.Add(new RegionEcologyLayer
            {
                Id = "orchard", Role = "tussock", Near = true, Mid = true, EcotoneM = 0,
                Density = .86f, SpacingM = .53f, CapPerTile = 4096, PatchScaleM = 2, PatchContrast = .88f,
                Moisture = new RegionEcologyResponse(0,.18f,.85f,1),
                Slope = new RegionEcologyResponse(-1,0,.48f,1)
            });
            RegionPlantRoot[] Build(double left, double right) =>
                RegionPlantPopulation.Build(sampler,profile,x+left,y-1.6,x+right,y+1.6,8);
            var roots = Build(-2,2);
            var split = new System.Collections.Generic.List<RegionPlantRoot>(Build(-2,.13));
            split.AddRange(Build(.13,2));
            var set = new System.Collections.Generic.HashSet<RegionPlantRoot>(roots);
            if (roots.Length < 2 || roots.Length != set.Count || roots.Length != split.Count ||
                !set.SetEquals(Build(-2,2)) || !set.SetEquals(split))
                throw new InvalidOperationException("Regeneration or seam mismatch: "+roots.Length);
            var rows = new System.Collections.Generic.List<string> { "east,south,height,yaw,variant,moisture,slope,clump" };
            foreach (var root in roots)
            {
                var r = root.Instance;
                rows.Add(FormattableString.Invariant($"{r.East:R},{r.South:R},{r.Height:R},{r.YawDeg:R},{r.VariantHash},{root.Moisture:R},{root.Slope:R},{root.Clump:R}"));
            }
            File.WriteAllLines(Path.Combine(output,"roots.csv"),rows);
            if (File.ReadAllLines(Path.Combine(output,"roots.csv")).Length != roots.Length+1)
                throw new IOException("Incomplete population evidence");
            var plants = new MeshFilter[roots.Length];
            for (int i=0;i<roots.Length;i++)
            {
                var item = roots[i].Instance;
                var pos = new Vector3((float)(item.East-x),20,(float)(y-item.South));
                if (!Physics.Raycast(pos,Vector3.down,out var hit,40)) throw new InvalidOperationException("Ground");
                var plant = new GameObject("Root "+i);
                plant.transform.SetPositionAndRotation(hit.point,
                    Quaternion.FromToRotation(Vector3.up,hit.normal)*Quaternion.Euler(0,item.YawDeg,0));
                plant.transform.localScale = Vector3.one*(.54f+.54f*roots[i].Clump);
                plants[i] = plant.AddComponent<MeshFilter>();
                plant.AddComponent<MeshRenderer>().sharedMaterial = mat;
            }
            for (int pass=0;pass<2;pass++)
            {
                for (int i=0;i<plants.Length;i++)
                    plants[i].sharedMesh = RegionOrchardGrass.Build(roots[i].Instance.VariantHash,pass==0);
                foreach (float distance in new float[] { 6, 12 })
                {
                    camera.transform.rotation = Quaternion.Euler(65,12,0);
                    camera.transform.position = -camera.transform.forward*distance;
                    RegionTerrainViewMenu.Capture(camera,output,$"roots-{pass}-{distance}.png");
                }
            }
        }



        // Command-line inspection only. No changes to the saved package or its ecology.
        public static void CapturePlant()
        {
            try
            {
                string output = RegionMapMenu.Argument("-regionOut", "");
                Directory.CreateDirectory(output);
                ShaderUtil.allowAsyncCompilation = false;
                RegionTerrainViewMenu.UseBuildQuality();
                const string id = "GrasslandLanding";
                if (!Open(id)) throw new InvalidOperationException(id);
                var layout = ReadLayout(id);
                var camera = Camera.main;
                var sun = RenderSettings.sun;
                float azimuth = SunAzimuth(layout);
                SetPreviewSun(sun,38,azimuth);
                void Shot(string name) => RegionTerrainViewMenu.Capture(camera,output,name+".png");
                RegionTerrainViewMenu.Capture(camera,output,null);
                foreach (var view in layout.views)
                {
                    SetView(camera,view);
                    Shot(view.id+"-38");
                }
                Physics.SyncTransforms();
                if (!Physics.Raycast(Vector3.up*20,Vector3.down,out RaycastHit hit,40))
                    throw new InvalidOperationException("Missing crown ground");
                var root = hit.point;
                var support = Quaternion.FromToRotation(Vector3.up,hit.normal);
                // Suppress surrounding vegetation for single specimen inspection only.
                GameObject.Find("Grassland Cover")?.SetActive(false);
                var plant = new GameObject("Orchard grass");
                plant.transform.SetPositionAndRotation(root,support);
                var filter = plant.AddComponent<MeshFilter>();
                var mat = new Material(Shader.Find("Vastcore/RegionPlant"));
                plant.AddComponent<MeshRenderer>().sharedMaterial = mat;
                filter.sharedMesh = RegionOrchardGrass.Build(8);
                void Pose(float yaw, float pitch, float distance, Vector3 focus)
                {
                    camera.fieldOfView = 34;
                    camera.transform.rotation = Quaternion.Euler(pitch,yaw,0);
                    camera.transform.position = root+focus-camera.transform.forward*distance;
                }
                Pose(azimuth,10,1.56f,Vector3.up*.32f);
                for (int i=0;i<3;i++)
                {
                    mat.SetFloat("_Phase",2+i*1.5f);
                    Shot("wind-"+i);
                }
                mat.SetFloat("_Phase",2);
                SetPreviewSun(sun,38,azimuth+180);
                Shot("back");
                SetPreviewSun(sun,38,azimuth);
                Pose(azimuth+90,6,1.56f,Vector3.up*.32f);
                Shot("side");
                Pose(0,90,1.76f,Vector3.zero);
                Shot("top");
                Pose(azimuth,12,.36f,Vector3.up*.082f);
                Shot("base");
                Vector3 tip = Vector3.zero;
                foreach (var point in filter.sharedMesh.vertices)
                    if (point.y>tip.y) tip = point;
                Pose(azimuth,3,.45f,support*tip-Vector3.up*.064f);
                Shot("seed");
                Pose(azimuth,10,1.56f,Vector3.up*.32f);
                foreach (uint seed in new uint[] { 19, 27 })
                {
                    filter.sharedMesh = RegionOrchardGrass.Build(seed);
                    Shot("variant-"+seed);
                }
                filter.sharedMesh = RegionOrchardGrass.Build(8);
                Pose(azimuth,10,1.27f,Vector3.up*.32f);
                Shot("matched");
                // Match the foreground crop (left bank). Only the grass silhouette is in scope.
                Pose(azimuth,16,3.75f,Vector3.up*.58f+Quaternion.Euler(0,azimuth,0)*Vector3.right*.82f);
                Shot("left-bank");
                Pose(azimuth,10,1.56f,Vector3.up*.32f);
                for (int frame=0; frame<72; frame++)
                {
                    mat.SetFloat("_Phase",2+frame/18f);
                    RegionTerrainViewMenu.Capture(camera,output,$"plant-{frame:D3}.png",960,540);
                }
                mat.SetFloat("_Phase",2);
                plant.SetActive(false);
                CapturePopulation(camera,mat,output);
                if (ShaderUtil.ShaderHasError(mat.shader)) throw new InvalidOperationException("Plant shader");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }
    }
}
