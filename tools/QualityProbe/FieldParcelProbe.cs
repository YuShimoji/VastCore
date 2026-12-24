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
        const int Step=RegionFieldGrid.Step,Size=256,Pad=RegionFieldGrid.Pad;
        readonly RegionData region;
        readonly RegionChunkPlanner planner = new RegionChunkPlanner();
        readonly Dictionary<RegionChunkId,RegionChunkData> chunks = new Dictionary<RegionChunkId,RegionChunkData>();
        FieldParcelProbe(RegionData data)
        {
            region = data;
        }

        // --field-halo --seed 39 --modern --water --streets --relief 1 [--surface-state]
        // Compare the actual PrepareFields padding with the same vertices in full neighbours.
        internal static void CheckHalo(RegionData region)
        {
            const int left = 105984, top = 150016, n = Size + 1, full = n + 2 * Pad;
            RegionData Window(int east, int south, int count, int pad) =>
                RegionChunkBuilder.BuildDetailData(region, east, south, (count - 1) * Step,
                    count, Step, out _, out _, out _, pad);
            var halo = Window(left - Pad * Step, top - Pad * Step, full, Pad);
            int exposure = 0, valid = 0, state = 0;
            foreach (var (dx, dy) in new[] { (0, -1), (0, 1), (-1, 0), (1, 0) })
            {
                var neighbour = Window(left + dx * Size * Step, top + dy * Size * Step, n, 0);
                for (int depth = 1; depth <= Pad; depth++)
                for (int along = 0; along < n; along++)
                {
                    int x = dx == 0 ? along : dx < 0 ? -depth : Size + depth;
                    int y = dy == 0 ? along : dy < 0 ? -depth : Size + depth;
                    int a = x + Pad + (y + Pad) * full;
                    int b = x - dx * Size + (y - dy * Size) * n;
                    if (RegionFieldGrid.Valid(halo, a) != RegionFieldGrid.Valid(neighbour, b)) valid++;
                    if (!RegionSurfaceState.Enabled) continue;
                    if (halo.Exposure[a] != neighbour.Exposure[b]) exposure++;
                    if (halo.Soil[a] != neighbour.Soil[b] || halo.Debris[a] != neighbour.Debris[b] ||
                        halo.Wetness[a] != neighbour.Wetness[b]) state++;
                }
                Console.WriteLine($"offset {dx},{dy}: cumulative Exposure={exposure}, other state={state}, Valid={valid}");
            }
            Console.WriteLine($"Compared {4 * Pad * n} field halo vertices");
            if (exposure + valid + state != 0) throw new InvalidDataException("Field halo differs from neighbour");
        }

        RegionChunkData Get(RegionChunkId id)
        {
            if (!chunks.TryGetValue(id, out var c))
            {
                c = RegionChunkBuilder.Build(region, planner, id, true);
                RegionChunkBuilder.PrepareFields(region,c);
                chunks.Add(id,c);
            }
            return c;
        }

        static RegionFieldGrid.Cell At(RegionChunkData chunk,int e,int s)
        {
            int x=(int)((e-chunk.MinEastM)/Step),z=(int)((s-chunk.MinSouthM)/Step);
            return chunk.TerrainData.Fields?.Cells[x+z*chunk.Resolution]??default;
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
                throw new ArgumentException("Probe needs a complete 512 m window and a 60 m border");
            var grid=new RegionFieldGrid(region,west,north,Size,Ground);
            const int scale=3, pixels=Size*scale;
            byte[] image=new byte[pixels*pixels*4];
            int eligible=0, fields=0, seam=0, mismatches=0, sharedWheat=0, access=0, different=0;
            var ids=new HashSet<(int,int)>();
            int protectedOverlap=0;
            double farthest=0;
            string file=Path.Combine(folder,"seed"+region.Spec.Seed+"-"+p.Label);
            using var csv=new StreamWriter(file+".csv");
            // Version comparisons must use the actual placement inputs, not the
            // rounded presentation columns or two instances of today's algorithm.
            using var exact=new BinaryWriter(File.Create(file+".cells"));
            exact.Write(region.Spec.Seed);
            exact.Write(west);
            exact.Write(north);
            exact.Write(Step);
            exact.Write(Size);
            csv.WriteLine("east,south,eligible,crop,row,column,angleRadians,phaseCycles,edgeM,access,slopeDeg");
            for(int j=0;j<Size;j++)
            for(int i=0;i<Size;i++)
            {
                int e=west+i*Step, s=north+j*Step;
                var cell=grid.Cells[i+j*Size];
                bool suitable=cell.Eligible;
                var plot=grid.Parcel(e,s);
                int crop=cell.Crop;
                bool valid=Ground(e,s,out float height);
                if(suitable) eligible++;
                if(crop>0) { fields++; ids.Add((plot.row,plot.col)); }
                var owner=Get(planner.ChunkAt(RegionChunkRing.Near,e,s));
                var live=At(owner,e,s);
                exact.Write(live.Eligible);
                exact.Write(live.Crop);
                exact.Write(live.Row);
                exact.Write(live.Column);
                exact.Write(live.Angle);
                exact.Write(live.Phase);
                exact.Write(live.Margin);
                exact.Write(live.Track);
                if(!live.Equals(cell)) different++;
                if(live.Track>.28f) access++;
                double slope=Math.Atan(owner.SlopeAt(e,s))*180/Math.PI;
                csv.WriteLine(FormattableString.Invariant($"{e},{s},{(suitable?1:0)},{crop},{plot.row},{plot.col},{plot.direction:F6},{plot.phase:F4},{plot.margin:F2},{live.Track:F3},{slope:F2}"));

                // Sample both representations of the same shared vertex, once per axis.
                var id=planner.ChunkAt(RegionChunkRing.Near,e,s);
                var chunk=Get(id);
                void Check(int dx,int dz)
                {
                    var adjacent=Get(new RegionChunkId(RegionChunkRing.Near,id.X+dx,id.Z+dz));
                    double ax=adjacent.MinEastM+(dx<0?adjacent.SizeMeters:e-adjacent.MinEastM);
                    double az=adjacent.MinSouthM+(dz<0?adjacent.SizeMeters:s-adjacent.MinSouthM);
                    seam++;
                    if(live.Crop==1) sharedWheat++;
                    bool other=Ground(adjacent,(int)ax,(int)az,out float h);
                    if(!At(adjacent,(int)ax,(int)az).Equals(live) || other!=valid || Math.Abs(h-height)>.001f ||
                        !grid.Parcel(ax,az).Equals(plot)) mismatches++;
                }
                if(chunk.MinEastM==e) Check(-1,0);
                if(chunk.MinSouthM==s) Check(0,-1);

                int rgb=live.Track>.28f?0xe0ceaf:crop==1?0xdfb756:crop==2?0x609963:crop==3?0xac7555:
                    suitable?0x222f29:valid?0x627069:0x383f44;
                Ground(e-Step,s,out float left); Ground(e+Step,s,out float right);
                Ground(e,s-Step,out float up); Ground(e,s+Step,out float down);
                if(crop>0 || live.Track>0)
                {
                    Ground(e-4,s,out float w); Ground(e+4,s,out float r);
                    Ground(e,s-4,out float n); Ground(e,s+4,out float b);
                    float dx=(r-w)/8,dz=(b-n)/8;
                    if(!valid || dx*dx+dz*dz>.14054f*.14054f) protectedOverlap++;
                    farthest=Math.Max(farthest,Math.Abs(plot.phase*.94));
                }
                float light=Math.Clamp(1+(left-right)*.19f+(up-down)*.13f,.6f,1.32f);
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
            var key=planner.ChunkAt(RegionChunkRing.Near,p.EastM,p.SouthM);
            var original=Get(key);
            chunks.Remove(key);
            var reloaded=Get(key);
            int reloadDiff=0;
            for(int i=0;i<original.Resolution*original.Resolution;i++)
                if(!(original.TerrainData.Fields?.Cells[i]??default(RegionFieldGrid.Cell)).Equals(
                    reloaded.TerrainData.Fields?.Cells[i]??default(RegionFieldGrid.Cell))) reloadDiff++;
            Console.WriteLine($"shared wheat {sharedWheat}, track {access}, probe vs chunk {different}, reload mismatch {reloadDiff}");
            Console.WriteLine($"protected overlap {protectedOverlap}, max cross-row offset {farthest:F2} m");
            if(protectedOverlap!=0 || farthest>150) throw new InvalidDataException("Unsuitable land or remote field anchor");
            if(seam==0 || mismatches!=0 || reloadDiff!=0 || different!=0) throw new InvalidDataException("Parcel coordinate continuity");
        }
    }
}
