using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>Near grass and optional crops. All roots are in world metres.
    /// Recentring only changes the render transforms, never the sowing pattern.</summary>
    internal sealed partial class RegionHarvestView : MonoBehaviour
    {
        // Capture only the CPU preparation step on the worker, never a Unity component.
        internal Action<RegionData,RegionChunkData> PrepareFields { get; private set; }
        internal bool CropsEnabled => PrepareFields!=null;
        internal bool AwaitingCollection { get; private set; }
        internal float LastBuildMs { get; private set; }
        internal double? FirstGrassSeconds { get; private set; }
        double? groundStart;
        [Flags]
        internal enum Treatment { Original=0, Detail=1, Density=2, Height=4, Canopy=8, All=15 }
        internal static Treatment Review { get; private set; } = Treatment.All;
        static bool holdWind;
        static readonly bool coverageStudy=IsCoverageStudy();
        static bool IsCoverageStudy()
        {
            // Mesh baking can precede the smoke component's Start on a cold dive.
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-harvestRoute");
            return Array.IndexOf(args,"-explorationSmoke")>=0 && i>=0 && i+1<args.Length &&
                args[i+1]=="masks";
        }
        internal static void SetReview(Treatment mask,bool freeze=false)
        {
            Review=mask;
            holdWind=freeze;
            Shader.SetGlobalFloat("_FieldReferenceCanopy",(mask&Treatment.Canopy)==0?1:0);
        }
        const int Variants=4;
        const int Crown=0, Panicle=1, Turf=2, Thin=3, Wheat=4, Rows=5, Heads=6;
        Mesh[] meshes;
        Bounds[] meshBounds;
        List<Matrix4x4>[] batches;
        Material material;
        RegionChunkStreamer stream;
        Camera eye;
        Func<bool> onGround;
        Vector3 cameraPosition;
        double east,south;

        internal static RegionHarvestView Attach(RegionChunkStreamer stream,Camera camera,Func<bool> active,bool crops)
        {
            var view=stream.gameObject.AddComponent<RegionHarvestView>();
            view.stream=stream;
            view.eye=camera;
            view.onGround=active;
            if(crops) view.PrepareFields=RegionChunkBuilder.PrepareFields;
            return view;
        }

        void Start()
        {
            if(coverageStudy) Shader.SetGlobalFloat("_FieldCoverageStudy",1);
            // The referenced material keeps the instanced variants in the built Player.
            material=new Material(Resources.Load<Material>("RegionMap3D/RegionHarvest")) { enableInstancing=true };
            material.SetFloat("_OrganStudy",1);
            meshes=new Mesh[(CropsEnabled ? Heads+1 : Wheat)*Variants];
            meshBounds=new Bounds[meshes.Length];
            batches=new List<Matrix4x4>[meshes.Length];
            for(int i=0;i<meshes.Length;i++)
            {
                uint seed=MeadowSeed(i%Variants);
                int id=i/Variants;
                meshes[i]=id==Crown?RegionOrchardGrass.BuildMeadow(seed,true,true):
                    id<Wheat?RegionOrchardGrass.BuildUnderstory(seed,id==Thin,id==Panicle):
                    RegionOrchardGrass.BuildWheat(seed,id-Wheat,coverageStudy);
                meshBounds[i]=meshes[i].bounds;
                int capacity=id==Crown ? 15*15*2 : id==Panicle ? 39*39*2 :
                    id==Turf ? 17*17*18 : id==Thin ? NearLimit : 512;
                batches[i]=new List<Matrix4x4>(capacity);
            }
            if(BandsEnabled) meadow=new MeadowCache(this);
        }

        void OnDestroy()
        {
            meadow?.Release();
            RegionOrchardGrass.MeadowCounts=default;
            if(meshes!=null) foreach(var m in meshes) if(m) Destroy(m);
            if(material) Destroy(material);
        }

        internal void ResetLanding()
        {
            RegionOrchardGrass.MeadowCounts=default;
            meadow?.Reset();
            chosenFor=null;
            groundStart=null;
            FirstGrassSeconds=null;
            AwaitingCollection=false;
            LastBuildMs=0;
            SubmittedInstances=0;
            SubmittedTriangles=0;
        }

        void LateUpdate() => SubmitVegetation(eye && eye.enabled ? eye : null);

#if DEVELOPMENT_BUILD || UNITY_EDITOR
        // The review submits a render request itself, even with automatic camera rendering off.
        internal bool SubmitForReview(Camera camera) =>
            isActiveAndEnabled && camera && meshes!=null && SubmitVegetation(camera);
#endif

        // True only for grass submitted to this camera in this call. A wheat-only batch does not count.
        bool SubmitVegetation(Camera camera)
        {
            RegionOrchardGrass.MeadowCounts=default;
            if(!stream || stream.Coordinates==null || !onGround())
            {
                ResetLanding();
                return false;
            }
            double start=Time.realtimeSinceStartupAsDouble;
            groundStart??=start;
            LastBuildMs=0;
            SubmittedInstances=0;
            SubmittedTriangles=0;
            AwaitingCollection=false;
            if(!camera || !SystemInfo.supportsInstancing) return false;
            AwaitingCollection=!FirstGrassSeconds.HasValue && stream.PendingBuildCount>0;
            cameraPosition=camera.transform.position;
            east=stream.Coordinates.OriginEastM;
            south=stream.Coordinates.OriginSouthM;
            if(Math.Abs(cameraPosition.y-stream.SampleGroundHeight(east+cameraPosition.x,south-cameraPosition.z))>53) return false;
            bool reuse=CanReuse(camera);
            if(meadow!=null && !(reuse && meadow.Complete))
            {
                // While tiles are still being planted, show them in steps, not every frame.
                meadow.Prepare(this);
                if(meadow.Complete || Time.frameCount-chosenFrame>=RefillFrames) reuse=false;
            }
            if(!reuse)
            {
                chosenFrame=Time.frameCount;
                foreach(var b in batches) b.Clear();
                GeometryUtility.CalculateFrustumPlanes(camera,planes);
                // Room for the camera to move before the next selection.
                for(int i=0;i<planes.Length;i++) planes[i].distance+=ReuseMargin;
                Collect(camera.transform.forward);
                meadow?.Select(this);
            }
            material.SetFloat("_Phase",holdWind?2:Time.time);
            int total=0;
            int nearCount=0;
            long triangles=0;
            for(int i=0;i<meshes.Length;i++)
            {
                var list=batches[i];
                if(list.Count==0) continue;
                total+=list.Count;
                triangles+=meshes[i].GetIndexCount(0)/3*list.Count;
                var rp=new RenderParams(material) {camera=camera,receiveShadows=true,
                    shadowCastingMode=i/Variants==Crown || i/Variants==Wheat ? ShadowCastingMode.On:ShadowCastingMode.Off,
                    lightProbeUsage=LightProbeUsage.Off};
                for(int k=0;k<list.Count;k+=BatchSize)
                    Graphics.RenderMeshInstanced(rp,meshes[i],0,list,Math.Min(BatchSize,list.Count-k),k);
                if(i<Wheat*Variants) nearCount+=list.Count;
            }
            meadow?.Submit(this,camera,ref total,ref triangles);
            RegionOrchardGrass.MeadowCounts=(nearCount,meadow==null?0:meadow.Middle.Count+meadow.Turf.Count,meadow?.Far.Count??0);
            var counts=RegionOrchardGrass.MeadowCounts;
            bool submittedGrass=counts.near+counts.middle+counts.far>0;
            if(submittedGrass && !FirstGrassSeconds.HasValue)
            {
                double elapsed=Time.realtimeSinceStartupAsDouble-groundStart.Value;
                if(elapsed>0) FirstGrassSeconds=elapsed;
                AwaitingCollection=false;
            }
            SubmittedTriangles=triangles;
            SubmittedInstances=total;
            LastBuildMs=(float)((Time.realtimeSinceStartupAsDouble-start)*1000);
            return submittedGrass;
        }

        public long SubmittedTriangles { get; private set; }
        public int SubmittedInstances { get; private set; }

        // Probe across tile boundaries too. Keep dry rock in the middle of
        // outcrops bare and never relax the field eligibility test.
        bool GrassAt(double x,double z)
        {
            var chunk=stream.NearChunkAt(x,z);
            if(chunk==null) return false;
            int u=(int)((x+1-chunk.MinEastM)/2), v=(int)((z+1-chunk.MinSouthM)/2);
            int i=u+v*chunk.Resolution;
            return RegionFieldGrid.Valid(chunk.TerrainData,i) && FieldAt(chunk.TerrainData,i).Crop==0;
        }

        RegionFieldGrid.Cell FieldAt(RegionData data,int index) =>
            CropsEnabled && data.Fields!=null ? data.Fields.Cells[index] : default;

        // Beyond the grassland vertices the leaves thin out with the same share as the meadow ground.
        static bool BlendsMeadow(RegionData data,int i) =>
            data.Biome[i]!=RegionBiome.Grassland && data.Biome[i]!=RegionBiome.Rock && data.Height[i]>1 &&
            data.LakeDepth[i]<=0 && (data.WaterCoverage?[i]??0)<.01f && (data.StructureCoverage?[i]??0)<.01f &&
            RegionBiomeSurface.MeadowShareAt(data,i)>0;

        internal bool TryGetPlantingCell(RegionData data,int index,out RegionFieldGrid.Cell cell,out bool fringe)
        {
            cell=FieldAt(data,index);
            fringe=!RegionFieldGrid.Valid(data,index) && !BlendsMeadow(data,index);
            if(fringe && (data.Biome[index]!=RegionBiome.Rock || data.Height[index]<=1 ||
                data.LakeDepth[index]>0 || (data.WaterCoverage?[index]??0)>=.01f ||
                (data.StructureCoverage?[index]??0)>=.01f)) return false;
            return !(cell.Track>.28f && cell.Crop!=1) && cell.Crop!=3;
        }

        void Collect(Vector3 view)
        {
            int near=0,middleBand=0,outer=0,tip=0;
            bool detail=(Review&Treatment.Detail)!=0;
            bool densityBlend=(Review&Treatment.Density)!=0;
            bool keepHeight=(Review&Treatment.Height)!=0;
            uint salt=(uint)stream.Region.Spec.Seed;
            int x0=(int)Math.Floor(east+cameraPosition.x),z0=(int)Math.Floor(south-cameraPosition.z);
            int radius=CropsEnabled?43:19;
            for(int z=z0-radius;z<=z0+radius;z++)
            for(int x=x0-radius;x<=x0+radius;x++)
            {
                float dx=(float)(x+.5-east)-cameraPosition.x, dz=(float)(south-z-.5)-cameraPosition.z;
                float r=Mathf.Sqrt(dx*dx+dz*dz);
                if(r>(CropsEnabled?42.72f:19f) || view.x*dx+view.z*dz<.36f*r-2f-12f*Mathf.Abs(view.y)) continue;
                var chunk=stream.NearChunkAt(x+.5,z+.5);
                if(chunk==null) continue;
                var data=chunk.TerrainData;
                int gx=(int)((x+1-chunk.MinEastM)/2), gz=(int)((z+1-chunk.MinSouthM)/2);
                int index=gx+gz*chunk.Resolution;
                if(!TryGetPlantingCell(data,index,out var cell,out bool fringe) || (fringe && r>14)) continue;
                bool grain=cell.Crop==1;
                if(!grain && r>19) continue;
                float h=data.Height[index];
                float dh=h-cameraPosition.y;
                if(view.x*dx+view.z*dz+view.y*dh<.42f*Mathf.Sqrt(r*r+dh*dh)-2) continue;
                float slope=chunk.SlopeAt(x+.5,z+.5);
                if(slope>.86f) continue;
                float wet=Mathf.Clamp01(data.Moisture[index]);
                float density=RegionOrchardGrass.PatchDensity(x+.5f,z+.5f,wet,slope,salt);
                float editVegMul=1f;
                var editOverlay=RegionChunkBuilder.ActiveEditSession;
                if(editOverlay!=null)
                {
                    editVegMul=editOverlay.SampleVegetationDensityMultiplier(x+.5,z+.5);
                    if(editVegMul<=.02f) continue;
                    density*=editVegMul;
                }
                if(fringe)
                {
                    if(slope>.6f || !(GrassAt(x-1.5,z+.5) || GrassAt(x+2.5,z+.5) ||
                        GrassAt(x+.5,z-1.5) || GrassAt(x+.5,z+2.5))) continue;
                    density*=Mathf.InverseLerp(.6f,.39f,slope);
                }
                float meadowShare=(grain ? 1 : RegionBiomeSurface.MeadowShareAt(data,index))*editVegMul;
                int count=grain ? 36 : RegionMeadow.RootsPerCell;
                for(int j=0;j<count;j++)
                {
                    var root=new MeadowRoot(x,z,j,salt);
                    uint key=root.Key;
                    float bias=root.Bias,u=root.U,v=root.V,roll=root.Roll,jitter=root.Jitter;
                    float fx=(j%6+.16f+.68f*u)/6, fz=(j/6+.16f+.68f*v)/6;
                    if(!grain)
                    {
                        fx=u;
                        fz=v;
                    }
                    float dist=RootDistance(dx,dz,fx,fz,dh);
                    int shape;
                    float scale;
                    float yaw=roll*360;
                    if(grain)
                    {
                        float offset=cell.Across((float)(x-chunk.MinEastM)-gx*2+fx,(float)(z-chunk.MinSouthM)-gz*2+fz);
                        float bank=RegionFieldGrid.Cell.Lane(offset,cell.Compact);
                        if(bank<1.48f+.14f*roll || (cell.Margin<3 && cell.Track>.28f)) continue;
                        float lane=Mathf.Abs(offset/.31f-Mathf.Round(offset/.31f));
                        if(lane>.32f || dist>=42 || (r>42 && !densityBlend)) continue;
                        // A stable lottery per root, independent of lean and maturity.
                        // Stop the thinning curve short of its asymptote. The last
                        // heads still need to cover the soil during the height fade.
                        float keep=densityBlend ? 1-.78f*Mathf.SmoothStep(0,1,Mathf.InverseLerp(14,46,dist))
                            : Mathf.InverseLerp(42,15,dist)*.78f+.22f;
                        if(bias>keep) continue;
                        if(holdWind)
                        {
                            if(dist<3.25f) near++;
                            else if(dist<13) middleBand++;
                            else if(dist<34) outer++;
                            else tip++;
                        }
                        float pick=detail?RegionNoise.Hash01(x,z,key+7):roll;
                        float close=detail?2.07f+1.34f*pick:2.35f+.9f*pick;
                        float middle=detail?6.75f+8.05f*pick:9+4*pick;
                        shape=dist<close?Wheat:dist<middle?Rows:Heads;
                        float fade=keepHeight ? Mathf.SmoothStep(0,1,Mathf.InverseLerp(42,36+3*roll,dist))
                            : Mathf.InverseLerp(42,34,dist);
                        scale=(.76f+.24f*jitter+.14f*density)*fade*
                            Mathf.Lerp(.42f,1,Mathf.InverseLerp(1.5f,2.15f,bank));
                        yaw=cell.Angle*Mathf.Rad2Deg+roll*67;
                    }
                    else
                    {
                        if(fringe && bias>.07f+.48f*density) continue;
                        if(Level(dist,0)!=0 || !root.TrySpread(x,z,wet,slope,salt,density,meadowShare,out float spread)) continue;
                        yaw=root.Yaw(spread,slope);
                        if(!fringe && j<2 && cell.Crop==0 && root.PanicleAt(spread))
                        {
                            shape=dist<4.4f+1.7f*roll?Crown:Panicle;
                            scale=root.PanicleScale(spread);
                        }
                        else
                        {
                            if(dist>11+6*roll) continue;
                            shape=dist<5+2*roll?Turf:Thin;
                            scale=1.03f+.48f*spread+.34f*jitter;
                        }
                        // Panicles continue past 18 m as the same plant, so only shrink
                        // them there when nothing takes over (-meadowBands false).
                        bool continues=BandsEnabled && !fringe && shape!=Turf && shape!=Thin;
                        scale*=(continues ? 1 : Mathf.InverseLerp(18,11,dist))*(1-cell.Track);
                        if(fringe) scale*=Mathf.InverseLerp(14,8,dist)*(.46f+.33f*density);
                    }
                    if(scale<.03f) continue;
                    double e=x+(double)fx,s=z+(double)fz;
                    var foot=new Vector3((float)(e-east),chunk.HeightAt(e,s)-.007f,(float)(south-s));
                    var rot=Quaternion.Euler(0,yaw,0);
                    if(!grain)
                    {
                        int n=3*index;
                        var normals=chunk.MeshPart.Normals;
                        rot=Quaternion.FromToRotation(Vector3.up,new Vector3(normals[n],normals[n+1],-normals[n+2]))*rot;
                    }
                    int variant=root.Variant;
                    // Keep a comparable projected width as the five tillers give way
                    // to three coarse stems. Preserve height and the grounded pivot.
                    float width=detail && shape==Heads ? Mathf.Lerp(.97f,1.055f,Mathf.InverseLerp(10,25,dist)) : 1;
                    int group=shape*Variants+variant;
                    var matrix=Matrix4x4.TRS(foot,rot,new Vector3(width,1,width)*scale);
                    if(grain || Visible(planes,meshBounds[group],matrix))
                        batches[group].Add(matrix);
                }
            }
            if(holdWind && coverageStudy)
                Debug.Log($"[FieldRange] {Review} <3.25={near} <13={middleBand} <34={outer} <42={tip}");
        }
    }
}
