using System;
using System.Collections.Generic;
using System.IO;
using Vastcore.RegionMap.Preview;

namespace Vastcore.RegionMap.Quality
{
    /// <summary>
    /// Diagnostic only. Derive farm candidates from the ordinary near chunks;
    /// never paint the terrain or modify the biome used by the Player.
    /// --parcels --at X,Y --modern --water --streets --relief 1
    /// </summary>
    internal sealed class FieldParcelProbe
    {
        // An N-cell connected set can be certified within N-1 steps of any member.
        // Keep this halo beyond the output so islands survive consistently across loads.
        const int Step = 2, Size = 256, MinCells = 25, Radius = 5, Pad = Radius + MinCells - 1;
        readonly RegionData region;
        readonly RegionChunkPlanner planner = new RegionChunkPlanner();
        readonly Dictionary<RegionChunkId,RegionChunkData> chunks = new Dictionary<RegionChunkId,RegionChunkData>();
        readonly RegionDetailGroundSampler terrain;
        readonly uint seed;

        FieldParcelProbe(RegionData data)
        {
            region = data;
            terrain = new RegionDetailGroundSampler(data);
            seed = unchecked((uint)data.Spec.Seed);
        }

        RegionChunkData Get(RegionChunkId id)
        {
            if (!chunks.TryGetValue(id, out var c))
                chunks.Add(id, c = RegionChunkBuilder.Build(region, planner, id, true));
            return c;
        }

        // Position and orientation depend only on the world and the parcel,
        // never on the order or local origin of a loaded chunk.
        (int row,int col,int crop,double direction,double phase,double margin) Parcel(double e,double s)
        {
            float x = (float)e, z = (float)s;
            float shift = RegionNoise.Fbm(x/220f,z/220f,2,seed+19)*14;
            float rowCoord = (z+shift)/RegionRoadPlan.FieldDepth+x*RegionRoadPlan.FieldSkew;
            int row = (int)Math.Floor(rowCoord);
            float u = RegionRoadMargin.FieldColumn(x+shift,z,row,seed,out float width);
            int col = (int)Math.Floor(u);
            // Evaluate the long axis along the contour at a shared anchor.
            double cx = width*(col+.5-.5*RegionNoise.Hash01(row,9,seed));
            double cz = (row+.5-cx*RegionRoadPlan.FieldSkew)*RegionRoadPlan.FieldDepth;
            cx = (cx+width*cz*.0011)/(1+width*.0011*RegionRoadPlan.FieldDepth*RegionRoadPlan.FieldSkew);
            cz = (row+.5-cx*RegionRoadPlan.FieldSkew)*RegionRoadPlan.FieldDepth;
            double dhx = terrain.HeightAt(cx+12,cz)-terrain.HeightAt(cx-12,cz);
            double dhz = terrain.HeightAt(cx,cz+12)-terrain.HeightAt(cx,cz-12);
            double angle = Math.Abs(dhx)+Math.Abs(dhz)<.35 ? 0 : Math.Atan2(-dhx,dhz);
            double phase = ((e-cx)*Math.Sin(angle)-(s-cz)*Math.Cos(angle))/.94;
            double edge = Math.Min(Math.Abs(u-Math.Round(u))*width,
                Math.Abs(rowCoord-Math.Round(rowCoord))*RegionRoadPlan.FieldDepth);
            float kind = RegionNoise.Hash01(col,row,seed+41);
            return (row,col,kind<.43f?1:kind<.85f?2:3,angle,phase,edge);
        }

        // Only a broad field, not a local strip of dry texture, can be a candidate.
        bool Ground(int x,int z, out float h)
        {
            return Ground(Get(planner.ChunkAt(RegionChunkRing.Near,x,z)),x,z,out h);
        }

        static bool Ground(RegionChunkData c,int x,int z,out float h)
        {
            var data = c.TerrainData;
            int i = (int)Math.Round((x-c.MinEastM)/c.CellMeters)
                + c.Resolution*(int)Math.Round((z-c.MinSouthM)/c.CellMeters);
            h = c.HeightAt(x,z);
            return data.Biome[i]==RegionBiome.Grassland && h>1 && data.LakeDepth[i]<=0
                && (data.WaterCoverage?[i]??0)<.01f && (data.StructureCoverage?[i]??0)<.01f;
        }

        public static void Write(RegionData data, SamplePoint point, string folder)
        {
            new FieldParcelProbe(data).Measure(point,folder);
        }

        void Measure(SamplePoint p,string folder)
        {
            int west = Step*((int)Math.Round(p.EastM/Step)-Size/2);
            int north = Step*((int)Math.Round(p.SouthM/Step)-Size/2);
            int world = (int)(region.SizeKm*1000);
            if (west<Pad*Step || north<Pad*Step || Math.Max(west,north)+(Size+Pad)*Step>=world)
                throw new ArgumentException("Probe needs a complete 512 m window and a 58 m border");
            int n=Size+Pad*2;
            var height=new float[n,n];
            var valid=new bool[n,n];
            var gentle=new bool[n,n];
            for(int z=0;z<n;z++)
            for(int x=0;x<n;x++)
                valid[x,z]=Ground(west+(x-Pad)*Step,north+(z-Pad)*Step,out height[x,z]);
            for(int z=2;z<n-2;z++)
            for(int x=2;x<n-2;x++)
            {
                float dx=(height[x+2,z]-height[x-2,z])/(4*Step);
                float dz=(height[x,z+2]-height[x,z-2])/(4*Step);
                gentle[x,z]=valid[x,z] && dx*dx+dz*dz<=.14054f*.14054f;
            }

            var eligibleCell=new bool[n,n];
            var idsAt=new (int row,int col)?[n,n];
            for(int z=Radius;z<n-Radius;z++)
            for(int x=Radius;x<n-Radius;x++)
            {
                int good=0;
                bool clear=true;
                for(int b=-3;b<=3;b++)
                for(int a=-3;a<=3;a++)
                {
                    if(gentle[x+a,z+b]) good++;
                    if(Math.Abs(a)<=1 && Math.Abs(b)<=1 && !valid[x+a,z+b]) clear=false;
                }
                if(!clear || !gentle[x,z] || good<35) continue;
                eligibleCell[x,z]=true;
                var candidate=Parcel(west+(x-Pad)*Step,north+(z-Pad)*Step);
                if(candidate.margin>=2) idsAt[x,z]=(candidate.row,candidate.col);
            }
            var visited=new bool[n,n];
            var component=new List<(int,int)>();
            for(int z=Radius;z<n-Radius;z++)
            for(int x=Radius;x<n-Radius;x++)
            {
                var id=idsAt[x,z];
                if(!id.HasValue || visited[x,z]) continue;
                component.Clear();
                void Visit(int a,int b)
                {
                    if(visited[a,b] || idsAt[a,b]!=id) return;
                    visited[a,b]=true;
                    component.Add((a,b));
                }
                Visit(x,z);
                for(int k=0;k<component.Count;k++)
                {
                    var (a,b)=component[k];
                    Visit(a-1,b); Visit(a+1,b); Visit(a,b-1); Visit(a,b+1);
                }
                if(component.Count<MinCells)
                    foreach(var (a,b) in component) idsAt[a,b]=null;
            }

            const int scale=3, pixels=Size*scale;
            byte[] image=new byte[pixels*pixels*4];
            int eligible=0, fields=0, seam=0, mismatches=0;
            var ids=new HashSet<(int,int)>();
            string file=Path.Combine(folder,"seed"+region.Spec.Seed+"-"+p.Label);
            using var csv=new StreamWriter(file+".csv");
            csv.WriteLine("east,south,eligible,crop,row,column,angleRadians,phaseCycles,edgeM");
            for(int j=0;j<Size;j++)
            for(int i=0;i<Size;i++)
            {
                int e=west+i*Step, s=north+j*Step, x=i+Pad, z=j+Pad;
                bool suitable=eligibleCell[x,z];
                var plot=Parcel(e,s);
                int crop=idsAt[x,z].HasValue ? plot.crop : 0;
                if(suitable) eligible++;
                if(crop>0) { fields++; ids.Add((plot.row,plot.col)); }
                csv.WriteLine(FormattableString.Invariant($"{e},{s},{(suitable?1:0)},{crop},{plot.row},{plot.col},{plot.direction:F6},{plot.phase:F4},{plot.margin:F2}"));

                // Sample both representations of the same shared vertex, once per axis.
                var id=planner.ChunkAt(RegionChunkRing.Near,e,s);
                var chunk=Get(id);
                void Check(int dx,int dz)
                {
                    var adjacent=Get(new RegionChunkId(RegionChunkRing.Near,id.X+dx,id.Z+dz));
                    double ax=adjacent.MinEastM+(dx<0?adjacent.SizeMeters:e-adjacent.MinEastM);
                    double az=adjacent.MinSouthM+(dz<0?adjacent.SizeMeters:s-adjacent.MinSouthM);
                    seam++;
                    bool other=Ground(adjacent,(int)ax,(int)az,out float h);
                    if(other!=valid[x,z] || Math.Abs(h-height[x,z])>.001f ||
                        !Parcel(ax,az).Equals(plot)) mismatches++;
                }
                if(chunk.MinEastM==e) Check(-1,0);
                if(chunk.MinSouthM==s) Check(0,-1);

                int rgb=crop==1?0xdfb756:crop==2?0x609963:crop==3?0xac7555:
                    suitable?0x222f29:valid[x,z]?0x627069:0x383f44;
                float light=Math.Clamp(1+(height[x-1,z]-height[x+1,z])*.19f+
                    (height[x,z-1]-height[x,z+1])*.13f,.6f,1.32f);
                for(int v=0;v<scale;v++)
                for(int u=0;u<scale;u++)
                {
                    int k=((j*scale+v)*pixels+i*scale+u)*4;
                    double stripe=(u*Math.Sin(plot.direction)-v*Math.Cos(plot.direction))*Step/scale;
                    // Wide guide strokes, not an attempt to resolve individual rows.
                    float shade=crop>0 && Math.Cos((.94*plot.phase+stripe)*Math.PI/4)>.67 ? light*.74f : light;
                    for(int ch=0;ch<3;ch++) image[k+ch]=(byte)Math.Min(255,((rgb>>(16-8*ch))&255)*shade);
                    image[k+3]=255;
                }
            }
            PngWriter.Write(file+".png",image,pixels,pixels);
            Console.WriteLine($"{file}: origin {west},{north} biome {p.Biome} eligible {eligible} crop {fields}/{Size*Size} parcels {ids.Count} shared vertices {seam} ground/layout mismatches {mismatches}");
            if(seam==0 || mismatches!=0) throw new InvalidDataException("Parcel coordinate continuity");
        }
    }
}
