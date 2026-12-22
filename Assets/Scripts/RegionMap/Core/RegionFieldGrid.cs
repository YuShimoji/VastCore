using System;
using System.Collections.Generic;

namespace Vastcore.RegionMap
{
    /// <summary>Shared contour rows and suitability mask. Samples use absolute metres, south positive.</summary>
    public sealed class RegionFieldGrid
    {
        public struct Cell
        {
            public bool Eligible;
            public byte Crop;
            public bool Compact;
            public int Row, Column;
            public float Angle, Phase, Margin, Track;
            public float Across(float east,float south) =>
                Phase*.94f+east*(float)Math.Sin(Angle)-south*(float)Math.Cos(Angle);
            public static float Lane(float across,bool compact)
            {
                // On subdivided shoulders keep shorter runs between access strips.
                float pitch=(compact?24:32)*.94f;
                return Math.Abs(across-pitch*(float)Math.Round(across/pitch));
            }
        }

        public readonly Cell[] Cells;
        public delegate bool GroundAt(int east,int south,out float height);
        readonly RegionDetailGroundSampler terrain;
        readonly uint seed;
        public const int Step=2, Radius=5, MinCells=25, Pad=Radius+MinCells;
        readonly Dictionary<(int,int), (double x,double z,double angle)> centers = new Dictionary<(int,int),(double,double,double)>();
        readonly Dictionary<(int,int), double> divisions = new Dictionary<(int,int),double>();

        public RegionFieldGrid(RegionData region,int west,int north,int size,GroundAt ground)
        {
            terrain=new RegionDetailGroundSampler(region);
            seed=unchecked((uint)region.Spec.Seed);
            Cells=new Cell[size*size];
            Build(west,north,size,ground);
            centers.Clear();
            divisions.Clear();
        }

        public (int row,int col,int crop,double direction,double phase,double margin,bool compact) Parcel(double e,double s)
        {
            float x = (float)e, z = (float)s;
            float shift = RegionNoise.Fbm(x/220f,z/220f,2,seed+19)*14;
            float rowCoord = (z+shift)/RegionRoadPlan.FieldDepth+x*RegionRoadPlan.FieldSkew;
            int row = (int)Math.Floor(rowCoord);
            float u = RegionRoadMargin.FieldColumn(x+shift,z,row,seed,out float width);
            int parent = (int)Math.Floor(u);
            // Solve the skewed row and column together. The row intercept must
            // exclude the skew correction already accounted for in the divisor.
            double depth=RegionRoadPlan.FieldDepth;
            double skew=RegionRoadPlan.FieldSkew*depth;
            double intercept=(row+.5)*depth;
            double Center(double index) =>
                width*(index-.5*RegionNoise.Hash01(row,9,seed)+.0011*intercept)/(1+width*.0011*skew);

            // Leave a broad valley floor intact. Subdivide across a shoulder,
            // giving more of the width to the flatter end of the same strip.
            if(!divisions.TryGetValue((row,parent),out double split))
            {
                double cx=Center(parent+.5),cz=intercept-cx*skew;
                double span=width*.37;
                double mid=terrain.HeightAt(cx,cz);
                double left=Math.Abs(terrain.HeightAt(cx-span,cz+span*skew)-mid);
                double right=Math.Abs(terrain.HeightAt(cx+span,cz-span*skew)-mid);
                split=left+right>span*.22 ? .5+.16*(right-left)/(left+right) : 1;
                divisions.Add((row,parent),split);
            }
            bool second=u-parent>=split;
            int col=parent*2+(second?1:0);
            double start=second?split:0, end=second?1:split;
            if(!centers.TryGetValue((row,col),out var anchor))
            {
                double cx=Center(parent+(start+end)*.5);
                double cz=intercept-cx*skew;
                double dhx = terrain.HeightAt(cx+12,cz)-terrain.HeightAt(cx-12,cz);
                double dhz = terrain.HeightAt(cx,cz+12)-terrain.HeightAt(cx,cz-12);
                double angle = Math.Abs(dhx)+Math.Abs(dhz)<.35 ? 0 : Math.Atan2(-dhx,dhz);
                anchor=(cx,cz,angle);
                centers.Add((row,col),anchor);
            }
            double phase = ((e-anchor.x)*Math.Sin(anchor.angle)-(s-anchor.z)*Math.Cos(anchor.angle))/.94;
            double edge = Math.Min(Math.Min(u-parent-start,end-(u-parent))*width,
                Math.Abs(rowCoord-Math.Round(rowCoord))*RegionRoadPlan.FieldDepth);
            float kind = RegionNoise.Hash01(parent,row,seed+41);
            return (row,col,kind<.43f?1:kind<.85f?2:3,anchor.angle,phase,edge,split<1);
        }


        void Build(int west,int north,int size,GroundAt ground)
        {
            int n=size+Pad*2;
            var height=new float[n,n];
            var valid=new bool[n,n];
            var gentle=new bool[n,n];
            for(int z=0;z<n;z++)
            for(int x=0;x<n;x++)
                valid[x,z]=ground(west+(x-Pad)*Step,north+(z-Pad)*Step,out height[x,z]);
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
                if(!gentle[x,z]) continue;
                bool clear=true;
                for(int b=-1;b<=1 && clear;b++)
                for(int a=-1;a<=1;a++)
                    if(!valid[x+a,z+b]) {clear=false;break;}
                if(!clear) continue;
                int good=0;
                for(int b=-3;b<=3;b++)
                for(int a=-3;a<=3;a++)
                    if(gentle[x+a,z+b]) good++;
                if(good<35) continue;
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

            for(int z=0;z<size;z++)
            for(int x=0;x<size;x++)
            {
                int a=x+Pad,b=z+Pad;
                if(!eligibleCell[a,b]) continue;
                int e=west+x*Step,s=north+z*Step;
                var p=Parcel(e,s);
                // Access follows the shared contour of the parcel boundary.
                // Do not run a track through water, buildings, steep slopes or small isolated patches.
                float track=0;
                if(p.margin<3.2)
                {
                    bool nearby=false;
                    for(int j=-2;j<=2&&!nearby;j++)
                    for(int i=-2;i<=2;i++)
                        if(idsAt[a+i,b+j].HasValue) { nearby=true; break; }
                    if(nearby) track=(float)Math.Clamp((2.7-p.margin)/1.65,0,1);
                }
                if(idsAt[a,b].HasValue && p.crop==1)
                {
                    float distance=Cell.Lane((float)p.phase*.94f,p.compact);
                    track=Math.Max(track,Math.Clamp((2.65f-distance)/1.75f,0,1));
                }
                Cells[x+size*z]=new Cell { Eligible=true, Row=p.row, Column=p.col, Compact=p.compact,
                    Crop=idsAt[a,b].HasValue ? (byte)p.crop : (byte)0,
                    Angle=(float)p.direction, Phase=(float)p.phase, Margin=(float)p.margin, Track=track };
            }
        }

        public static bool Valid(RegionData data,int i) =>
            data.Biome[i]==RegionBiome.Grassland && data.Height[i]>1 && data.LakeDepth[i]<=0 &&
            (data.WaterCoverage?[i]??0)<.01f && (data.StructureCoverage?[i]??0)<.01f;
    }
}
