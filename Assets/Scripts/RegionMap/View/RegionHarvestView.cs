using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    /// <summary>Near layer of the opt-in exploration trial. All roots are in world metres.
    /// Recentring only changes the render transforms, never the sowing pattern.</summary>
    internal sealed class RegionHarvestView : MonoBehaviour
    {
        public static readonly bool Enabled=Argument();
        static bool Argument()
        {
            string[] args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-regionHarvest");
            return i>=0 && i+1<args.Length && args[i+1]=="true";
        }

        const int Variants=4;
        const int Crown=0, Panicle=1, Turf=2, Thin=3, Wheat=4, Rows=5, Heads=6;
        readonly Mesh[] meshes=new Mesh[7*Variants];
        readonly List<Matrix4x4>[] batches=new List<Matrix4x4>[7*Variants];
        Material material;
        RegionChunkStreamer stream;
        Camera eye;
        Func<bool> onGround;
        Vector3 cameraPosition;
        double east,south;
        bool first=true;

        internal static void Attach(RegionChunkStreamer stream,Camera camera,Func<bool> active)
        {
            var view=stream.gameObject.AddComponent<RegionHarvestView>();
            view.stream=stream;
            view.eye=camera;
            view.onGround=active;
        }

        void Start()
        {
            // The referenced material keeps the instanced variants in the built Player.
            material=new Material(Resources.Load<Material>("RegionMap3D/RegionHarvest")) { enableInstancing=true };
            material.SetFloat("_OrganStudy",1);
            for(int i=0;i<meshes.Length;i++)
            {
                uint seed=(uint)(8+i%Variants*13);
                int id=i/Variants;
                meshes[i]=id==Crown?RegionOrchardGrass.BuildMeadow(seed,true,true):
                    id<Wheat?RegionOrchardGrass.BuildUnderstory(seed,id==Thin,id==Panicle):
                    RegionOrchardGrass.BuildWheat(seed,id-Wheat);
                batches[i]=new List<Matrix4x4>(512);
            }
        }

        void OnDestroy()
        {
            foreach(var m in meshes) if(m) Destroy(m);
            if(material) Destroy(material);
        }

        void LateUpdate()
        {
            if(!eye || !eye.enabled || !stream || stream.Coordinates==null || !onGround() || !SystemInfo.supportsInstancing) return;
            cameraPosition=eye.transform.position;
            east=stream.Coordinates.OriginEastM;
            south=stream.Coordinates.OriginSouthM;
            if(Math.Abs(cameraPosition.y-stream.SampleGroundHeight(east+cameraPosition.x,south-cameraPosition.z))>53) return;
            foreach(var b in batches) b.Clear();
            Collect();
            material.SetFloat("_Phase",Time.time);
            int total=0;
            long triangles=0;
            for(int i=0;i<meshes.Length;i++)
            {
                var list=batches[i];
                if(list.Count==0) continue;
                total+=list.Count;
                triangles+=meshes[i].GetIndexCount(0)/3*list.Count;
                var rp=new RenderParams(material) {camera=eye,receiveShadows=true,
                    shadowCastingMode=i/Variants==Crown || i/Variants==Wheat ? ShadowCastingMode.On:ShadowCastingMode.Off,
                    lightProbeUsage=LightProbeUsage.Off};
                for(int k=0;k<list.Count;k+=500)
                    Graphics.RenderMeshInstanced(rp,meshes[i],0,list,Math.Min(500,list.Count-k),k);
            }
            SubmittedTriangles=triangles;
            SubmittedInstances=total;
            if(first && total>0)
            {
                Debug.Log($"[Harvest] first ground {total} instances, {triangles} triangles");
                first=false;
            }
        }

        public long SubmittedTriangles { get; private set; }
        public int SubmittedInstances { get; private set; }

        void Collect()
        {
            uint salt=(uint)stream.Region.Spec.Seed;
            int x0=(int)Math.Floor(east+cameraPosition.x),z0=(int)Math.Floor(south-cameraPosition.z);
            var view=eye.transform.forward;
            for(int z=z0-43;z<=z0+43;z++)
            for(int x=x0-43;x<=x0+43;x++)
            {
                float dx=(float)(x+.5-east)-cameraPosition.x, dz=(float)(south-z-.5)-cameraPosition.z;
                float r=Mathf.Sqrt(dx*dx+dz*dz);
                if(r>42 || view.x*dx+view.z*dz<.36f*r-2f-12f*Mathf.Abs(view.y)) continue;
                var chunk=stream.NearChunkAt(x+.5,z+.5);
                if(chunk==null) continue;
                var data=chunk.TerrainData;
                int gx=(int)((x+1-chunk.MinEastM)/2), gz=(int)((z+1-chunk.MinSouthM)/2);
                int index=gx+gz*chunk.Resolution;
                if(!RegionFieldGrid.Valid(data,index)) continue;
                var cell=data.Fields?.Cells[index]??default;
                if((cell.Track>.28f && cell.Crop!=1) || cell.Crop==3) continue;
                bool grain=cell.Crop==1;
                if(!grain && r>19) continue;
                float h=data.Height[index];
                float dh=h-cameraPosition.y;
                if(view.x*dx+view.z*dz+view.y*dh<.42f*Mathf.Sqrt(r*r+dh*dh)-2) continue;
                float slope=chunk.SlopeAt(x+.5,z+.5);
                if(slope>.86f) continue;
                float wet=Mathf.Clamp01(data.Moisture[index]);
                float density=RegionOrchardGrass.PatchDensity(x+.5f,z+.5f,wet,slope,salt);
                int count=grain ? 36 : 18;
                for(int j=0;j<count;j++)
                {
                    uint key=salt+(uint)j*2729;
                    float bias=RegionNoise.Hash01(x,z,key+9);
                    float u=RegionNoise.Hash01(x,z,key),v=RegionNoise.Hash01(x,z,key+1);
                    float roll=RegionNoise.Hash01(x,z,key+4);
                    float jitter=RegionNoise.Hash01(x,z,key+3);
                    float fx=(j%6+.16f+.68f*u)/6, fz=(j/6+.16f+.68f*v)/6;
                    if(!grain)
                    {
                        fx=u;
                        fz=v;
                    }
                    float dist=Mathf.Sqrt((dx+fx-.5f)*(dx+fx-.5f)+(dz-fz+.5f)*(dz-fz+.5f)+dh*dh);
                    int shape;
                    float scale;
                    float yaw=roll*360;
                    if(grain)
                    {
                        float offset=cell.Across((float)(x-chunk.MinEastM)-gx*2+fx,(float)(z-chunk.MinSouthM)-gz*2+fz);
                        float bank=RegionFieldGrid.Cell.Lane(offset);
                        if(bank<1.48f+.14f*roll || (cell.Margin<3 && cell.Track>.28f)) continue;
                        float lane=Mathf.Abs(offset/.31f-Mathf.Round(offset/.31f));
                        if(lane>.32f || bias>Mathf.InverseLerp(42,15,dist)*.78f+.22f) continue;
                        shape=dist<2.35f+.9f*roll?Wheat:dist<9+4*roll?Rows:Heads;
                        scale=(.76f+.24f*jitter+.14f*density)*Mathf.InverseLerp(42,34,dist)*
                            Mathf.Lerp(.42f,1,Mathf.InverseLerp(1.5f,2.15f,bank));
                        yaw=cell.Angle*Mathf.Rad2Deg+roll*67;
                    }
                    else
                    {
                        if(bias>.58f+.42f*density || dist>18) continue;
                        float spread=RegionOrchardGrass.PatchDensity(x+fx,z+fz,wet,slope,salt);
                        if(spread<.05f && bias>.26f) continue;
                        yaw=roll*150+spread*90+slope*70;
                        if(j<2 && cell.Crop==0 && jitter<.28f+.67f*spread)
                        {
                            shape=dist<4.4f+1.7f*roll?Crown:Panicle;
                            scale=.72f+.43f*spread+.11f*roll;
                        }
                        else
                        {
                            if(dist>11+6*roll) continue;
                            shape=dist<5+2*roll?Turf:Thin;
                            scale=1.03f+.48f*spread+.34f*jitter;
                        }
                        scale*=Mathf.InverseLerp(18,11,dist)*(1-cell.Track);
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
                    int variant=Math.Min(Variants-1,(int)(jitter*Variants));
                    batches[shape*Variants+variant].Add(Matrix4x4.TRS(foot,rot,Vector3.one*scale));
                }
            }
        }
    }
}
