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
        const int NearLimit=39*39*RegionMeadow.RootsPerCell, NearCalls=(NearLimit-1)/BatchSize+4*Variants;
        // Crown: 268 ribbons at 48 triangles and at most 1814 four-sided stems.
        const int NearTriangles=15*15*2*(268*48+1814*8)+NearLimit*416;
        // One partial batch per mesh at most, the rest must be full.
        const int MiddleLimit=8192, MiddleTriangles=640000, MiddleCalls=(MiddleLimit-1)/BatchSize+2*Variants;
        const int TurfLimit=6144, TurfTriangles=TurfLimit*36, TurfCalls=(TurfLimit-1)/BatchSize+Variants;
        const int FarLimit=6144, FarTriangles=FarLimit*36, FarCalls=(FarLimit-1)/BatchSize+Variants;
        readonly Plane[] planes=new Plane[6];
        MeadowCache meadow;
        static readonly bool BandsEnabled=ReadBands();

        // Which plants to draw depends on the camera only; wind is in the shader. Keep
        // the selection until the camera has moved enough to see it, for every band at
        // once, so that a plant at a seam never has two owners or none.
        const float ReuseMoveM=.3f, ReuseTurnDeg=1, ReuseMargin=.8f;
        const int RefillFrames=8;
        int chosenFrame;
        Camera chosenFor;
        Vector3 chosenPosition;
        Quaternion chosenRotation;
        double chosenEast,chosenSouth;
        float chosenFov,chosenAspect;
        readonly RegionChunkData[] chosenChunks=new RegionChunkData[4];

        bool CanReuse(Camera camera)
        {
            var rotation=camera.transform.rotation;
            bool same=!CropsEnabled && chosenFor==camera &&
                chosenEast==east && chosenSouth==south &&
                chosenFov==camera.fieldOfView && chosenAspect==camera.aspect &&
                (chosenPosition-cameraPosition).sqrMagnitude<ReuseMoveM*ReuseMoveM &&
                Quaternion.Angle(chosenRotation,rotation)<ReuseTurnDeg;
            // Chunks are 512 m, so the corners reach every one that a band can touch.
            for(int i=0;i<4;i++)
            {
                var chunk=stream.NearChunkAt(east+cameraPosition.x+(i%2==0?-160:160),south-cameraPosition.z+(i<2?-160:160));
                same&=chosenChunks[i]==chunk;
                chosenChunks[i]=chunk;
            }
            if(same) return true;
            chosenFor=camera;
            chosenPosition=cameraPosition;
            chosenRotation=rotation;
            chosenEast=east;
            chosenSouth=south;
            chosenFov=camera.fieldOfView;
            chosenAspect=camera.aspect;
            return false;
        }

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
                Key=RegionMeadow.RootKey(salt,j);
                U=RegionMeadow.RootU(x,z,Key);
                V=RegionMeadow.RootV(x,z,Key);
                Bias=RegionMeadow.RootBias(x,z,Key);
                Roll=RegionNoise.Hash01(x,z,Key+4);
                Jitter=RegionNoise.Hash01(x,z,Key+3);
            }

            public bool TrySpread(int x,int z,float wet,float slope,uint salt,float density,float meadowShare,out float spread)
            {
                spread=0;
                if(meadowShare<1 && RegionNoise.Hash01(x,z,Key+14)>=meadowShare) return false;
                if(!RegionMeadow.StandsInCell(Bias,density)) return false;
                spread=RegionOrchardGrass.PatchDensity(x+U,z+V,wet,slope,salt);
                return RegionMeadow.StandsAt(Bias,spread);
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
            public bool Turf;
        }

        sealed class MeadowCache
        {
            // Near chunks are 512 m and aligned to the same origin as these tiles.
            const int Side=8, Radius=19, Span=2*Radius+1, PerFrame=32;
            const double FillSeconds=.002;
            // Per square metre: two panicles, then two low tufts that stand in for the understory.
            const int Slots=4, Kinds=4;
            struct Tile
            {
                public int X,Z,Count;
                public RegionChunkData Chunk;
                public float Low,High;
            }
            readonly Tile[] tiles=new Tile[Span*Span];
            readonly Plant[] plants=new Plant[Span*Span*Side*Side*Slots];
            readonly Vector2Int[] offsets=new Vector2Int[Span*Span];
            readonly Mesh[] models=new Mesh[Kinds*Variants];
            readonly int[] costs=new int[Kinds*Variants];
            readonly List<Matrix4x4>[] groups=new List<Matrix4x4>[Kinds*Variants];
            public readonly Nearest Middle=new Nearest(MiddleLimit),Far=new Nearest(FarLimit),Turf=new Nearest(TurfLimit);
            public bool Complete { get; private set; }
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
                        i<3*Variants ? RegionOrchardGrass.BuildMeadowClump(seed) :
                        RegionOrchardGrass.BuildMeadowTurf(seed);
                    costs[i]=(int)models[i].GetIndexCount(0)/3;
                    groups[i]=new List<Matrix4x4>(i<2*Variants ? MiddleLimit : i<3*Variants ? FarLimit : TurfLimit);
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
                    float meadowShare=RegionBiomeSurface.MeadowShareAt(data,index);
                    for(int j=0;j<Slots;j++)
                    {
                        bool turf=j>=2;
                        var root=new MeadowRoot(x,z,j,salt);
                        if(!root.TrySpread(x,z,wet,slope,salt,density,meadowShare,out float spread) ||
                            (!turf && !root.PanicleAt(spread))) continue;
                        double e=x+(double)root.U,s=z+(double)root.V;
                        if(chunk.StreetNetwork!=null && chunk.StreetNetwork.SurfaceAt((float)e,(float)s,
                            chunk.StreetLevel.At(e,s),chunk.StreetEntrances,out _)) continue;
                        float h=chunk.HeightAt(e,s)-.007f;
                        int n=3*index;
                        var normals=chunk.MeshPart.Normals;
                        var normal=new Vector3(normals[n],normals[n+1],-normals[n+2]);
                        var rot=Quaternion.FromToRotation(Vector3.up,normal)*Quaternion.Euler(0,root.Yaw(spread,slope),0);
                        plants[start+tile.Count++]=new Plant {
                            East=e,South=s,Height=h,CellHeight=data.Height[index],Variant=root.Variant,Turf=turf,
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

            // Nearest tiles first, within a time limit for each frame.
            public void Prepare(RegionHarvestView view)
            {
                Complete=true;
                double until=Time.realtimeSinceStartupAsDouble+FillSeconds;
                if(frame!=Time.frameCount) { frame=Time.frameCount; built=0; }
                populated=true;
                int cx=(int)Math.Floor((view.east+view.cameraPosition.x)/Side);
                int cz=(int)Math.Floor((view.south-view.cameraPosition.z)/Side);
                foreach(var offset in offsets)
                {
                    int tx=cx+offset.x,tz=cz+offset.y;
                    int slot=((tz%Span+Span)%Span)*Span+(tx%Span+Span)%Span;
                    ref var tile=ref tiles[slot];
                    int start=slot*Side*Side*Slots;
                    int x=tx*Side,z=tz*Side;
                    var chunk=view.stream.NearChunkAt(x+.5,z+.5);
                    if(chunk==null) { tile=default; continue; }
                    if(tile.Chunk!=chunk || tile.X!=tx || tile.Z!=tz)
                    {
                        if(built>=PerFrame || Time.realtimeSinceStartupAsDouble>until) { tile=default; Complete=false; continue; }
                        Fill(view,chunk,tx,tz,start,ref tile);
                        built++;
                    }
                }
            }

            void Gather(RegionHarvestView view)
            {
                for(int slot=0;slot<tiles.Length;slot++)
                {
                    ref var tile=ref tiles[slot];
                    if(tile.Count==0) continue;
                    int start=slot*Side*Side*Slots,x=tile.X*Side,z=tile.Z*Side;
                    var centre=new Vector3((float)(x+Side/2-view.east),(tile.Low+tile.High)*.5f,
                        (float)(view.south-z-Side/2));
                    var box=new Bounds(centre,new Vector3(Side+6,tile.High-tile.Low+6,Side+6));
                    if(!GeometryUtility.TestPlanesAABB(view.planes,box)) continue;
                    for(int i=start;i<start+tile.Count;i++) Consider(view,in plants[i]);
                }
            }

            void Consider(RegionHarvestView view,in Plant p)
            {
                if(!TryPose(in p,view.east,view.south,view.cameraPosition,out var item)) return;
                item.Triangles=costs[item.Group];
                (p.Turf ? Turf : item.Group>=2*Variants ? Far : Middle).Add(item);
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
                if(p.Turf) return TryTurf(in p,dist,foot,out item);
                int level=Level(dist,p.Transition);
                if(level<=0 || dist>=p.End) return false;
                bool far=level==3;
                float keep=far ? Mathf.Lerp(.45f,.25f,Mathf.InverseLerp(60,138,dist)) :
                    Mathf.Lerp(1,.6f,Mathf.InverseLerp(26,60,dist));
                if(p.Lottery>=keep) return false;
                Vector3 size;
                if(far)
                {
                    float width=.9f+.56f*p.Spread;
                    size=new Vector3(width,.4f+.42f*p.Spread,width);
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

            // Takes over from the near understory, which shrinks to nothing from 11 to 18 m.
            static bool TryTurf(in Plant p,float dist,Vector3 foot,out Instance item)
            {
                item=default;
                float keep=Mathf.Lerp(1,.45f,Mathf.InverseLerp(26,72,dist));
                if(dist<=13 || dist>=76 || p.Lottery>=keep) return false;
                float width=(1+.4f*p.Spread)*Mathf.Sqrt(1/keep);
                float grow=Mathf.InverseLerp(13,19,dist)*Mathf.InverseLerp(76,66,dist);
                item.Distance=dist;
                item.Group=3*Variants+p.Variant;
                item.Matrix=Matrix4x4.TRS(foot,p.Rotation,new Vector3(width,.6f+.6f*p.Spread,width)*Mathf.Max(grow,.05f));
                return true;
            }

            public void Select(RegionHarvestView view)
            {
                Middle.Clear();
                Far.Clear();
                Turf.Clear();
                Gather(view);
                Middle.Trim(MiddleTriangles);
                Far.Trim(FarTriangles);
                Turf.Trim(TurfTriangles);
                foreach(var group in groups) group.Clear();
                Batch(Middle);
                Batch(Far);
                Batch(Turf);
            }

            public void Submit(RegionHarvestView view,Camera camera,ref int total,ref long triangles)
            {
                var rp=new RenderParams(view.material) { camera=camera,receiveShadows=true,
                    shadowCastingMode=ShadowCastingMode.Off,lightProbeUsage=LightProbeUsage.Off };
                for(int i=0;i<groups.Length;i++)
                {
                    var list=groups[i];
                    for(int k=0;k<list.Count;k+=BatchSize)
                        Graphics.RenderMeshInstanced(rp,models[i],0,list,Math.Min(BatchSize,list.Count-k),k);
                }
                total+=Middle.Count+Far.Count+Turf.Count;
                triangles+=Middle.Triangles+Far.Triangles+Turf.Triangles;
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
