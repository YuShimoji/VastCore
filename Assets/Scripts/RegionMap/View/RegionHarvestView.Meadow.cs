using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Vastcore.RegionMap
{
    public sealed partial class RegionOrchardGrass
    {
        // Last camera submission, excluding crops.
        public static (int near, int middle, int far) MeadowCounts { get; internal set; }
    }

    internal sealed partial class RegionHarvestView
    {
        const int BatchSize=500;
        // Near's fixed scan is itself the cap. Only slots 0 and 1 can be crowns.
        const int NearLimit=39*39*18, NearCalls=(NearLimit-1)/BatchSize+4*Variants;
        // Crown: 268 ribbons at 48 triangles and at most 1814 four-sided stems.
        const int NearTriangles=15*15*2*(268*48+1814*8)+NearLimit*416;
        // One partial batch per mesh at most, the rest must be full.
        const int MiddleLimit=8192, MiddleTriangles=640000, MiddleCalls=(MiddleLimit-1)/BatchSize+2*Variants;
        const int FarLimit=6144, FarTriangles=FarLimit*36, FarCalls=(FarLimit-1)/BatchSize+Variants;
        readonly Plane[] planes=new Plane[6];
        MeadowCache meadow;
        static readonly bool BandsEnabled=ReadBands();

        static bool ReadBands()
        {
            var args=Environment.GetCommandLineArgs();
            int i=Array.IndexOf(args,"-meadowBands");
            return i<0 || i+1>=args.Length || !string.Equals(args[i+1],"false",StringComparison.OrdinalIgnoreCase);
        }

        static uint MeadowSeed(int variant) => (uint)(8+variant*13);

        readonly struct MeadowRoot
        {
            public readonly uint Key;
            public readonly float U,V,Bias,Roll,Jitter;
            public int Variant => Math.Min(Variants-1,(int)(Jitter*Variants));
            public MeadowRoot(int x,int z,int j,uint salt)
            {
                Key=salt+(uint)j*2729;
                U=RegionNoise.Hash01(x,z,Key);
                V=RegionNoise.Hash01(x,z,Key+1);
                Bias=RegionNoise.Hash01(x,z,Key+9);
                Roll=RegionNoise.Hash01(x,z,Key+4);
                Jitter=RegionNoise.Hash01(x,z,Key+3);
            }

            public bool TrySpread(int x,int z,float wet,float slope,uint salt,float density,out float spread)
            {
                spread=0;
                if(Bias>.58f+.42f*density) return false;
                spread=RegionOrchardGrass.PatchDensity(x+U,z+V,wet,slope,salt);
                return !(spread<.05f && Bias>.26f);
            }

            public float Yaw(float spread,float slope) => Roll*150+spread*90+slope*70;
            public bool PanicleAt(float spread) => Jitter<.28f+.67f*spread;
            public float PanicleScale(float spread) => .72f+.43f*spread+.11f*Roll;
        }

        // 0 = original, 1 = full panicle on the outer side of the fade,
        // 2 = reduced panicle, 3 = colony. Density thinning is separate.
        static int Level(float distance,float transition)
        {
            if(distance<=18) return 0;
            if(distance<18+4*transition) return 1;
            if(distance<60) return 2;
            return distance<150 ? 3 : -1;
        }

        static bool Visible(Plane[] planes,Bounds local,Matrix4x4 m)
        {
            var e=local.extents;
            var size=new Vector3(
                Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z+.16f,
                Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z,
                Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z+.16f);
            return GeometryUtility.TestPlanesAABB(planes,new Bounds(m.MultiplyPoint3x4(local.center),2*size));
        }

        struct Instance
        {
            public float Distance;
            public int Group,Triangles;
            public Matrix4x4 Matrix;
        }

        // Fixed max heap. Retain the nearest prefix even if the more expensive
        // meshes are encountered last. Trim the triangle budget after selection.
        sealed class Nearest
        {
            public readonly Instance[] Items;
            public int Count,Triangles;
            public Nearest(int capacity) { Items=new Instance[capacity]; }
            public void Clear() { Count=Triangles=0; }

            public void Add(Instance item)
            {
                if(Count==Items.Length)
                {
                    if(item.Distance>=Items[0].Distance) return;
                    RemoveFarthest();
                }
                int i=Count++;
                while(i>0)
                {
                    int parent=(i-1)/2;
                    if(Items[parent].Distance>=item.Distance) break;
                    Items[i]=Items[parent];
                    i=parent;
                }
                Items[i]=item;
                Triangles+=item.Triangles;
            }

            public void Trim(int budget)
            {
                while(Triangles>budget) RemoveFarthest();
            }

            void RemoveFarthest()
            {
                Triangles-=Items[0].Triangles;
                var tail=Items[--Count];
                int i=0;
                while(2*i+1<Count)
                {
                    int child=2*i+1;
                    if(child+1<Count && Items[child+1].Distance>Items[child].Distance) child++;
                    if(Items[child].Distance<=tail.Distance) break;
                    Items[i]=Items[child];
                    i=child;
                }
                Items[i]=tail;
            }
        }

        struct Plant
        {
            public double East,South;
            public float Height,CellHeight,Scale,Spread,Transition,Lottery,End;
            public Quaternion Rotation;
            public int Variant;
        }

        sealed class MeadowCache
        {
            // Near chunks are 512 m and aligned to the same origin as these tiles.
            const int Side=8, Radius=19, Span=2*Radius+1, PerFrame=32;
            struct Tile
            {
                public int X,Z,Count;
                public RegionChunkData Chunk;
                public float Low,High;
            }
            readonly Tile[] tiles=new Tile[Span*Span];
            readonly Plant[] plants=new Plant[Span*Span*Side*Side*2];
            readonly Vector2Int[] offsets=new Vector2Int[Span*Span];
            readonly Mesh[] models=new Mesh[3*Variants];
            readonly Bounds[] bounds=new Bounds[3*Variants];
            readonly int[] costs=new int[3*Variants];
            readonly List<Matrix4x4>[] groups=new List<Matrix4x4>[3*Variants];
            public readonly Nearest Middle=new Nearest(MiddleLimit),Far=new Nearest(FarLimit);
            bool populated;
            int frame=-1,built;

            public MeadowCache(RegionHarvestView view)
            {
                int n=0;
                for(int z=-Radius;z<=Radius;z++)
                for(int x=-Radius;x<=Radius;x++) offsets[n++]=new Vector2Int(x,z);
                Array.Sort(offsets,(a,b)=>a.sqrMagnitude.CompareTo(b.sqrMagnitude));
                for(int i=0;i<models.Length;i++)
                {
                    uint seed=MeadowSeed(i%Variants);
                    models[i]=i<Variants ? view.meshes[Panicle*Variants+i] :
                        i<2*Variants ? RegionOrchardGrass.BuildMeadowPanicleLod(seed) :
                        RegionOrchardGrass.BuildMeadowClump(seed);
                    bounds[i]=models[i].bounds;
                    costs[i]=(int)models[i].GetIndexCount(0)/3;
                    groups[i]=new List<Matrix4x4>(i<2*Variants ? MiddleLimit : FarLimit);
                }
            }

            public void Release()
            {
                for(int i=Variants;i<models.Length;i++) Destroy(models[i]);
            }

            public void Reset()
            {
                if(populated) Array.Clear(tiles,0,tiles.Length);
                populated=false;
            }

            void Fill(RegionHarvestView view,RegionChunkData chunk,int tx,int tz,int start,ref Tile tile)
            {
                tile=new Tile { X=tx,Z=tz,Chunk=chunk,Low=float.MaxValue,High=float.MinValue };
                var data=chunk.TerrainData;
                uint salt=(uint)view.stream.Region.Spec.Seed;
                for(int z=tz*Side;z<(tz+1)*Side;z++)
                for(int x=tx*Side;x<(tx+1)*Side;x++)
                {
                    int gx=(int)((x+1-chunk.MinEastM)/2),gz=(int)((z+1-chunk.MinSouthM)/2);
                    int index=gx+gz*chunk.Resolution;
                    if(!view.TryGetPlantingCell(data,index,out var cell,out bool fringe) || fringe || cell.Crop!=0) continue;
                    float slope=chunk.SlopeAt(x+.5,z+.5);
                    if(slope>.86f) continue;
                    float wet=Mathf.Clamp01(data.Moisture[index]);
                    float density=RegionOrchardGrass.PatchDensity(x+.5f,z+.5f,wet,slope,salt);
                    for(int j=0;j<2;j++)
                    {
                        var root=new MeadowRoot(x,z,j,salt);
                        if(!root.TrySpread(x,z,wet,slope,salt,density,out float spread) || !root.PanicleAt(spread)) continue;
                        double e=x+(double)root.U,s=z+(double)root.V;
                        if(chunk.StreetNetwork!=null && chunk.StreetNetwork.SurfaceAt((float)e,(float)s,
                            chunk.StreetLevel.At(e,s),chunk.StreetEntrances,out _)) continue;
                        float h=chunk.HeightAt(e,s)-.007f;
                        int n=3*index;
                        var normals=chunk.MeshPart.Normals;
                        var normal=new Vector3(normals[n],normals[n+1],-normals[n+2]);
                        var rot=Quaternion.FromToRotation(Vector3.up,normal)*Quaternion.Euler(0,root.Yaw(spread,slope),0);
                        plants[start+tile.Count++]=new Plant {
                            East=e,South=s,Height=h,CellHeight=data.Height[index],Variant=root.Variant,
                            Scale=root.PanicleScale(spread)*(1-cell.Track),Spread=spread,Rotation=rot,
                            Transition=RegionNoise.Hash01(x,z,root.Key+11),
                            Lottery=RegionNoise.Hash01(x,z,root.Key+12),
                            End=138+12*RegionNoise.Hash01(x,z,root.Key+13)
                        };
                        tile.Low=Mathf.Min(tile.Low,h);
                        tile.High=Mathf.Max(tile.High,h);
                    }
                }
            }

            void Gather(RegionHarvestView view)
            {
                if(frame!=Time.frameCount) { frame=Time.frameCount; built=0; }
                populated=true;
                int cx=(int)Math.Floor((view.east+view.cameraPosition.x)/Side);
                int cz=(int)Math.Floor((view.south-view.cameraPosition.z)/Side);
                foreach(var offset in offsets)
                {
                    int tx=cx+offset.x,tz=cz+offset.y;
                    int slot=((tz%Span+Span)%Span)*Span+(tx%Span+Span)%Span;
                    ref var tile=ref tiles[slot];
                    int start=slot*Side*Side*2;
                    int x=tx*Side,z=tz*Side;
                    var chunk=view.stream.NearChunkAt(x+.5,z+.5);
                    if(chunk==null) { tile=default; continue; }
                    if(tile.Chunk!=chunk || tile.X!=tx || tile.Z!=tz)
                    {
                        if(built>=PerFrame) { tile=default; continue; }
                        Fill(view,chunk,tx,tz,start,ref tile);
                        built++;
                    }
                    if(tile.Count==0) continue;
                    var centre=new Vector3((float)(x+Side/2-view.east),(tile.Low+tile.High)*.5f,
                        (float)(view.south-z-Side/2));
                    var box=new Bounds(centre,new Vector3(Side+6,tile.High-tile.Low+6,Side+6));
                    if(!GeometryUtility.TestPlanesAABB(view.planes,box)) continue;
                    for(int i=start;i<start+tile.Count;i++) Select(view,in plants[i]);
                }
            }

            void Select(RegionHarvestView view,in Plant p)
            {
                if(!TryPose(in p,view.east,view.south,view.cameraPosition,out var item)) return;
                if(!Visible(view.planes,bounds[item.Group],item.Matrix)) return;
                item.Triangles=costs[item.Group];
                (item.Group>=2*Variants ? Far : Middle).Add(item);
            }

            static bool TryPose(in Plant p,double originEast,double originSouth,Vector3 camera,out Instance item)
            {
                item=default;
                var foot=new Vector3((float)(p.East-originEast),p.Height,(float)(originSouth-p.South));
                if((foot-camera).sqrMagnitude>=150*150) return false;
                // Match Collect's cell elevation and arithmetic at the handoff.
                int x=(int)Math.Floor(p.East),z=(int)Math.Floor(p.South);
                float dx=(float)(x+.5-originEast)-camera.x;
                float dz=(float)(originSouth-z-.5)-camera.z;
                float dist=RootDistance(dx,dz,(float)(p.East-x),(float)(p.South-z),p.CellHeight-camera.y);
                int level=Level(dist,p.Transition);
                if(level<=0 || dist>=p.End) return false;
                bool far=level==3;
                float keep=far ? Mathf.Lerp(.24f,.12f,Mathf.InverseLerp(60,138,dist)) :
                    Mathf.Lerp(1,.45f,Mathf.InverseLerp(26,60,dist));
                if(p.Lottery>=keep) return false;
                Vector3 size;
                if(far)
                {
                    float width=.9f+.56f*p.Spread;
                    size=new Vector3(width,.5f+.75f*p.Spread,width);
                }
                else
                {
                    // The understory between panicles ends by 17 m. Spread the plants
                    // that continue, gradually, so they cover its ground as well.
                    float width=Mathf.Sqrt(1/keep)*Mathf.Lerp(1,1.75f,Mathf.InverseLerp(18,30,dist));
                    size=new Vector3(width,1,width)*p.Scale;
                }
                item.Distance=dist;
                item.Group=(level-1)*Variants+p.Variant;
                item.Matrix=Matrix4x4.TRS(foot,p.Rotation,size);
                return true;
            }

            public void Submit(RegionHarvestView view,Camera camera,ref int total,ref long triangles)
            {
                Middle.Clear();
                Far.Clear();
                Gather(view);
                Middle.Trim(MiddleTriangles);
                Far.Trim(FarTriangles);
                foreach(var group in groups) group.Clear();
                Batch(Middle);
                Batch(Far);
                var rp=new RenderParams(view.material) { camera=camera,receiveShadows=true,
                    shadowCastingMode=ShadowCastingMode.Off,lightProbeUsage=LightProbeUsage.Off };
                for(int i=0;i<groups.Length;i++)
                {
                    var list=groups[i];
                    for(int k=0;k<list.Count;k+=BatchSize)
                        Graphics.RenderMeshInstanced(rp,models[i],0,list,Math.Min(BatchSize,list.Count-k),k);
                }
                total+=Middle.Count+Far.Count;
                triangles+=Middle.Triangles+Far.Triangles;
            }

            void Batch(Nearest band)
            {
                for(int i=0;i<band.Count;i++)
                {
                    ref var item=ref band.Items[i];
                    groups[item.Group].Add(item.Matrix);
                }
            }
        }

        static float RootDistance(float dx,float dz,float fx,float fz,float dh) =>
            Mathf.Sqrt((dx+fx-.5f)*(dx+fx-.5f)+(dz-fz+.5f)*(dz-fz+.5f)+dh*dh);
    }
}
