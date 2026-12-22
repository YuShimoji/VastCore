using System;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    public static partial class RegionEnvironmentPackageMenu
    {
        static RegionPlantRoot[] ReviewRoots(string output, out double east, out double south)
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
            east=x;
            south=y;
            return roots;
        }

        static void CapturePopulation(Camera camera, Material mat, string output)
        {
            var roots=ReviewRoots(output,out double x,out double y);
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
            for (int i=0;i<plants.Length;i++)
                plants[i].sharedMesh = RegionOrchardGrass.BuildStudy(roots[i].Instance.VariantHash);
            var trace = new System.Collections.Generic.List<string> { "frame,metres,yaw,morph,all,thinned" };
            for (int frame=0;frame<=48;frame++)
            {
                float t = frame/48f;
                float distance = Mathf.Lerp(12,6,Mathf.SmoothStep(0,1,t));
                float yaw = 12+90*t;
                float blend = Mathf.SmoothStep(0,1,Mathf.InverseLerp(7,11,distance));
                camera.transform.rotation = Quaternion.Euler(65,yaw,0);
                camera.transform.position = -camera.transform.forward*distance;
                int kept = 0;
                for (int pass=0;pass<3;pass++)
                {
                    // Adjacent panels isolate shape (0-1), then root thinning (1-2).
                    mat.SetFloat("_Morph",pass==0?0:blend);
                    for (int i=0;i<plants.Length;i++)
                    {
                        bool keep = pass!=2 || (roots[i].Instance.VariantHash & 3u)!=0;
                        plants[i].gameObject.SetActive(keep);
                        if (pass==2 && keep) kept++;
                    }
                    RegionTerrainViewMenu.Capture(camera,output,$"lod-{pass}-{frame:D3}.png",768,432);
                }
                trace.Add(FormattableString.Invariant($"{frame},{distance:R},{yaw:R},{blend:R},{roots.Length},{kept}"));
            }
            File.WriteAllLines(Path.Combine(output,"lod.csv"),trace);
        }

        static void CaptureCoverPath(Camera camera, string output, Vector3 from, Quaternion initial)
        {
            Vector3 end = camera.transform.position;
            Quaternion ground = camera.transform.rotation;
            for (int i=0;i<=60;i++)
            {
                float t = Mathf.SmoothStep(0,1,i/40f);
                float turn = Mathf.SmoothStep(0,1,(i-40)/20f);
                camera.transform.SetPositionAndRotation(Vector3.Lerp(from,end,t),
                    Quaternion.Euler(0,110*turn,0)*Quaternion.Slerp(initial,ground,t));
                camera.fieldOfView = Mathf.Lerp(55,62,t);
                RegionTerrainViewMenu.Capture(camera,output,$"descent-{i:D3}.png",960,540);
            }
        }

        // Bake an inspection patch from the shared blade distribution. Each
        // blade is seated on the scene collider rather than a flat ground plane.
        static Mesh ReviewTurf(Vector3 center,bool layered)
        {
            var patch=RegionMeadowPatch.Build(32000,4,8);
            var vertices=new Vector3[patch.Roots.Length/3];
            var colors=new Color[vertices.Length];
            var uv=new Vector2[vertices.Length];
            for(int i=0;i<vertices.Length;i+=RegionMeadowPatch.VerticesPerBlade)
            {
                float x=patch.Roots[3*i], z=patch.Roots[3*i+2];
                if(layered)
                {
                    // Keep D's blade count. Redistribute some roots into small
                    // clumps. Feather only the outer skirt of this finite sample.
                    int j=i/RegionMeadowPatch.VerticesPerBlade;
                    float d=RegionOrchardGrass.PatchDensity(x,-z,.52f,.12f,8);
                    if(RegionNoise.Hash01(j,0,12)>d+.13f)
                    {
                        float a=6.28f*RegionNoise.Hash01(j,1,19);
                        x+=.31f*Mathf.Cos(a);
                        z+=.31f*Mathf.Sin(a);
                        float xx=Mathf.Round(x*3)/3, zz=Mathf.Round(z*3)/3;
                        x=Mathf.Lerp(x,xx,.48f);
                        z=Mathf.Lerp(z,zz,.48f);
                    }
                    float spread=Mathf.Max(Mathf.Abs(x),Mathf.Abs(z));
                    float fringe=Mathf.InverseLerp(1.38f,2.15f,spread);
                    float f=1+fringe*RegionNoise.Hash01(j,2,419)*.39f;
                    x*=f; z*=f;
                }
                if(!Physics.Raycast(center+new Vector3(x,3,z),Vector3.down,out var hit,6))
                    throw new InvalidOperationException("Missing turf ground");
                float patchiness=RegionMeadowField.ClumpHeight(x,z);
                float tint=patch.Traits[4*i+3], angle=patch.Traits[4*i+2];
                bool dry=tint<.20f;
                Color pigment=dry ? new Color(.27f,.185f,.084f) :
                    Color.Lerp(new Color(.074f,.097f,.024f),new Color(.235f,.257f,.082f),tint);
                float height=patch.Traits[4*i]*Mathf.Lerp(.092f,.235f,patchiness);
                float width=.0032f*patch.Traits[4*i+1];
                if(layered)
                {
                    float d=RegionOrchardGrass.PatchDensity(x,-z,.52f,1-hit.normal.y,8);
                    height*=.42f+1.1f*d;
                    width*=.75f+.56f*d;
                    angle+=2.2f*d;
                    pigment*=.85f+.36f*d;
                }
                var face=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var across=Vector3.Cross(Vector3.up,face);
                var up=Quaternion.FromToRotation(Vector3.up,hit.normal);
                for(int k=0;k<RegionMeadowPatch.VerticesPerBlade;k++)
                {
                    int j=i+k;
                    float s=patch.Shape[2*j], t=patch.Shape[2*j+1];
                    var lean=face*(dry?.79f:.35f)+new Vector3(.21f,0,-.3f);
                    float rise=dry ? t*(1-.87f*t) : t*(1-.16f*t);
                    var blade=Vector3.up*(height*rise-.005f)+lean*(height*t*t)
                        +across*(width*s*(1-.43f*t));
                    vertices[j]=hit.point-center+up*blade;
                    colors[j]=pigment*(.56f+.49f*t);
                    uv[j]=new Vector2(s*.5f+.5f,t);
                }
            }
            var mesh=new Mesh { name="Grounded short blades",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32 };
            mesh.vertices=vertices;
            mesh.colors=colors;
            mesh.uv=uv;
            mesh.SetUVs(1,vertices);
            mesh.triangles=patch.Indices;
            mesh.RecalculateNormals();
            return mesh;
        }

        // One set of ray hits and camera poses for every arm. The colony is a
        // projection of a patch, not a botanical individual: also save the
        // unmodified package view before isolating the controls.
        static void CompareMeadow(Camera camera, Light sun, float azimuth, string output, RaycastHit center)
        {
            RegionColonyControl.HideCompanions();
            var roots=ReviewRoots(output,out double east,out double south);
            var transforms=new (Vector3 foot,Quaternion rotation,float scale,uint seed)[roots.Length];
            for(int i=0;i<roots.Length;i++)
            {
                var item=roots[i].Instance;
                var origin=new Vector3((float)(item.East-east),20,(float)(south-item.South));
                if(!Physics.Raycast(origin,Vector3.down,out var hit,40)) throw new InvalidOperationException("Missing root "+i);
                transforms[i]=(hit.point,Quaternion.FromToRotation(Vector3.up,hit.normal)*Quaternion.Euler(0,item.YawDeg,0),
                    .54f+.54f*roots[i].Clump,item.VariantHash);
            }
            var rows=new System.Collections.Generic.List<string>{"arm,count,vertices,triangles"};
            var root=center.point;
            void Pose(float yaw,float pitch,float distance,float fov,Vector3 focus)
            {
                camera.fieldOfView=fov;
                camera.transform.rotation=Quaternion.Euler(pitch,yaw,0);
                camera.transform.position=root+focus-camera.transform.forward*distance;
            }
            bool harvest=RegionMapMenu.Argument("-harvestCompare","false")=="true";
            foreach(string arm in harvest ? new[]{"E","W"} : new[]{"A","B","C","D"})
            {
                bool cards=arm=="A";
                var mat=cards ? RegionColonyControl.CreateMaterial() : new Material(Shader.Find("Vastcore/RegionPlant"));
                if(!mat || ShaderUtil.ShaderHasError(mat.shader)) throw new InvalidOperationException(arm+" shader");
                if(!cards) mat.SetFloat("_OrganStudy",1);
                void Phase(float t) => mat.SetFloat(cards?"_ReviewPhase":"_Phase",t);
                void Shot(string label,int w=1280,int h=720) =>
                    RegionTerrainViewMenu.Capture(camera,output,arm+"-"+label+".png",w,h);
                var group=new GameObject("Comparison "+arm);
                var meshes=new System.Collections.Generic.List<Mesh>();
                void Place(Vector3 pos,Quaternion rotation,float scale,uint seed)
                {
                    var obj=new GameObject("Sample "+seed);
                    obj.transform.SetParent(group.transform,false);
                    obj.transform.SetPositionAndRotation(pos,rotation);
                    obj.transform.localScale=Vector3.one*scale;
                    var mesh=cards ? RegionColonyControl.Build(seed) : arm=="W" ?
                        RegionOrchardGrass.BuildWheat(seed,0) : RegionOrchardGrass.BuildMeadow(seed,arm!="B",arm=="E");
                    meshes.Add(mesh);
                    obj.AddComponent<MeshFilter>().sharedMesh=mesh;
                    obj.AddComponent<MeshRenderer>().sharedMaterial=mat;
                }
                void FinishGroup()
                {
                    long vertices=0, triangles=0;
                    foreach(var mesh in meshes)
                    {
                        vertices+=mesh.vertexCount;
                        triangles+=mesh.GetIndexCount(0)/3;
                    }
                    rows.Add($"{arm},{meshes.Count},{vertices},{triangles}");
                    UnityEngine.Object.DestroyImmediate(group);
                    foreach(var mesh in meshes) UnityEngine.Object.DestroyImmediate(mesh);
                    meshes.Clear();
                }
                Phase(2);
                Place(root,Quaternion.FromToRotation(Vector3.up,center.normal),1,8);
                if(arm=="W") Pose(azimuth,7,1.96f,34,Vector3.up*.46f);
                else Pose(azimuth,10,1.56f,34,Vector3.up*.32f);
                Shot("single");
                SetPreviewSun(sun,38,azimuth+180);
                Shot("back");
                SetPreviewSun(sun,38,azimuth);
                Pose(azimuth,12,.36f,34,Vector3.up*.082f);
                Shot("base");
                Pose(azimuth,3,.63f,34,Vector3.up*(arm=="W"?.76f:.55f));
                Shot("head");
                Pose(0,90,1.76f,34,Vector3.zero);
                Shot("top");
                FinishGroup();
                group=new GameObject("Population "+arm);
                if(arm=="W")
                {
                    for(int j=-8;j<=8;j++)
                    for(int i=-11;i<=11;i++)
                    {
                        uint seed=RegionNoise.Hash(i,j,8);
                        var p=root+new Vector3(j*.235f+.037f*RegionNoise.Hash01(i,j,4),3,
                            i*.167f+.09f*RegionNoise.Hash01(i,j,2));
                        if(!Physics.Raycast(p,Vector3.down,out var hit,6)) throw new InvalidOperationException("Wheat ground");
                        Place(hit.point,Quaternion.Euler(0,RegionNoise.Hash01(i,j,5)*90,0),
                            .89f+.21f*RegionNoise.Hash01(i,j,3),seed);
                    }
                }
                else foreach(var t in transforms)
                {
                    var d=t.foot-root;
                    float scale=arm=="E"? .71f+.6f*RegionOrchardGrass.PatchDensity(d.x,-d.z,.52f,.12f,8):1;
                    Place(t.foot,t.rotation,t.scale*scale,t.seed);
                }
                if(arm=="D" || arm=="E")
                {
                    var turf=new GameObject("Short turf");
                    turf.transform.SetParent(group.transform,false);
                    turf.transform.position=root;
                    var mesh=ReviewTurf(root,arm=="E");
                    meshes.Add(mesh);
                    turf.AddComponent<MeshFilter>().sharedMesh=mesh;
                    turf.AddComponent<MeshRenderer>().sharedMaterial=mat;
                }
                Pose(azimuth,15,5,48,Vector3.up*.23f);
                Shot("group");
                SetPreviewSun(sun,38,azimuth+180);
                Shot("group-back");
                SetPreviewSun(sun,38,azimuth);
                Pose(0,76,5,48,Vector3.zero);
                Shot("overhead");
                Pose(azimuth,6,1.28f,52,Vector3.up*.13f);
                Shot("eye");
                Pose(azimuth,13,3,52,Vector3.up*.18f);
                Shot("near");
                for(int i=0;i<3;i++)
                {
                    Pose(azimuth,15,2.4f,55,Vector3.up*.22f);
                    Phase(2+i*.6f);
                    Shot("wind-"+i);
                }
                for(int i=0;i<36;i++)
                {
                    float t=i/35f;
                    Phase(2+t*3);
                    Pose(azimuth-22+44*t,17+8*t,5-2.6f*t,55,Vector3.up*.22f);
                    Shot($"walk-{i:D2}",800,450);
                }
                FinishGroup();
                UnityEngine.Object.DestroyImmediate(mat);
                File.WriteAllLines(Path.Combine(output,"geometry.csv"),rows);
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
                bool sequence = RegionMapMenu.Argument("-plantPath","false") == "true";
                SetView(camera,layout.views[1]);
                Vector3 from = camera.transform.position;
                Quaternion initial = camera.transform.rotation;
                foreach (var view in layout.views)
                {
                    SetView(camera,view);
                    Shot(view.id+"-38");
                }
                if (sequence)
                {
                    SetView(camera,layout.views[0]);
                    CaptureCoverPath(camera,output,from,initial);
                }
                Physics.SyncTransforms();
                if (!Physics.Raycast(Vector3.up*20,Vector3.down,out RaycastHit hit,40))
                    throw new InvalidOperationException("Missing crown ground");
                var root = hit.point;
                var support = Quaternion.FromToRotation(Vector3.up,hit.normal);
                // Suppress surrounding vegetation for single specimen inspection only.
                GameObject.Find("Grassland Cover")?.SetActive(false);
                if(RegionMapMenu.Argument("-plantCompare","false")=="true")
                {
                    CompareMeadow(camera,sun,azimuth,output,hit);
                    EditorApplication.Exit(0);
                    return;
                }
                var plant = new GameObject("Orchard grass");
                plant.transform.SetPositionAndRotation(root,support);
                var filter = plant.AddComponent<MeshFilter>();
                var mat = new Material(Shader.Find("Vastcore/RegionPlant"));
                plant.AddComponent<MeshRenderer>().sharedMaterial = mat;
                bool study = RegionMapMenu.Argument("-plantStudy","false")=="true";
                Mesh Specimen(uint seed) => study ? RegionOrchardGrass.BuildStudy(seed) : RegionOrchardGrass.Build(seed);
                mat.SetFloat("_OrganStudy",study?1:0);
                filter.sharedMesh = Specimen(8);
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
                SetPreviewSun(sun,38,azimuth+180);
                Shot("base-back");
                if (study)
                {
                    // Same organ mesh and camera. Restore the original pigment and root response alone.
                    mat.SetFloat("_OrganStudy",0);
                    Shot("base-back-legacy-material");
                    SetPreviewSun(sun,38,azimuth);
                    Shot("base-legacy-material");
                    mat.SetFloat("_OrganStudy",1);
                }
                SetPreviewSun(sun,38,azimuth);
                Pose(azimuth,3,.63f,Vector3.up*.55f);
                Shot("head-fixed");
                Pose(azimuth+70,4,.5f,Vector3.up*.25f);
                Shot("joint");
                Vector3 tip = Vector3.zero;
                foreach (var point in filter.sharedMesh.vertices)
                    if (point.y>tip.y) tip = point;
                Pose(azimuth,3,.45f,support*tip-Vector3.up*.064f);
                Shot("seed");
                Pose(azimuth,10,1.56f,Vector3.up*.32f);
                foreach (uint seed in new uint[] { 19, 27 })
                {
                    filter.sharedMesh = Specimen(seed);
                    Shot("variant-"+seed);
                }
                filter.sharedMesh = Specimen(8);
                Pose(azimuth,10,1.27f,Vector3.up*.32f);
                Shot("matched");
                // Match the foreground crop (left bank). Only the grass silhouette is in scope.
                Pose(azimuth,16,3.75f,Vector3.up*.58f+Quaternion.Euler(0,azimuth,0)*Vector3.right*.82f);
                Shot("left-bank");
                Pose(azimuth,10,1.56f,Vector3.up*.32f);
                for (int frame=0; sequence && frame<72; frame++)
                {
                    mat.SetFloat("_Phase",2+frame/18f);
                    RegionTerrainViewMenu.Capture(camera,output,$"plant-{frame:D3}.png",960,540);
                }
                mat.SetFloat("_Phase",2);
                plant.SetActive(false);
                if (sequence) CapturePopulation(camera,mat,output);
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
