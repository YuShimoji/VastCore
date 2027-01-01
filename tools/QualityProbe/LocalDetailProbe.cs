using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Vastcore.RegionMap;

internal static class LocalDetailProbe
{
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        if(args[0]=="requests")
        {
            using var input=JsonDocument.Parse(File.ReadAllText(args[1]));
            var keys=new List<int>();
            var colourShadows=new List<bool>();
            foreach(var r in input.RootElement.EnumerateArray())
            {
                int key=RegionLocalDetail.Active.Request(r.GetProperty("idx").GetInt32(),r.GetProperty("slot").GetInt32(),
                    r.GetProperty("e").GetDouble(),r.GetProperty("s").GetDouble(),r.GetProperty("d2").GetSingle(),
                    r.GetProperty("first").GetSingle(),r.GetProperty("second").GetSingle(),r.GetProperty("both").GetBoolean(),
                    r.GetProperty("kit").GetBoolean(),r.GetProperty("casts").GetBoolean(),out int shadow);
                if(shadow>=0) keys.Add(shadow);
                keys.Add(key);
                colourShadows.Add(RegionLocalDetail.ColourCasts(key & 3,
                    r.GetProperty("kit").GetBoolean(),r.GetProperty("casts").GetBoolean()));
            }
            File.WriteAllText(args[2],JsonSerializer.Serialize(new {keys,colourShadows}));
            return;
        }
        var kits=new Dictionary<string,JsonElement>();
        var bindings=new Dictionary<string,JsonElement>();
        if(File.Exists("kit.json"))
        {
            using var table=JsonDocument.Parse(File.ReadAllText("kit.json"));
            foreach(var k in table.RootElement.GetProperty("kits").EnumerateArray()) kits[k.GetProperty("id").GetString()]=k.Clone();
            foreach(var b in table.RootElement.GetProperty("binds").EnumerateArray()) bindings[b.GetProperty("catalogId").GetString()]=b.Clone();
        }
        var spec=new RegionSpec { Seed=49, Resolution=1024, ModernDevelopment=true, NameStyle=RegionNameStyle.Systematic };
        RegionChunkBuilder.ExtraRelief=1;
        RegionChunkBuilder.WaterChannels=true;
        RegionChunkBuilder.StreetMeshes=true;
        var region=RegionGenerator.Generate(spec);
        RegionChunkBuilder.ReliefMask=RegionChunkBuilder.DevelopmentReliefMask(region.Development);
        var profile=RegionBiomeEcologyProfile.Parse(File.ReadAllText("grassland.json"));
        var pool=RegionEcologyPools.Resolve(profile,RegionPropCatalog.LoadFromFile("catalog.json"));
        var world=new RegionEcologyWorld(profile,region);
        var planner=new RegionChunkPlanner();
        var near=new Dictionary<RegionChunkId,RegionChunkData>();
        var output=new List<object>();
        using var views=JsonDocument.Parse(File.ReadAllText("views.json"));
        foreach(var view in views.RootElement.EnumerateArray())
        {
            double x=view.GetProperty("eastM").GetDouble(), z=view.GetProperty("southM").GetDouble();
            double yaw=view.GetProperty("yawDeg").GetDouble()*Math.PI/180;
            double cx=x+52*Math.Sin(yaw), cz=z-52*Math.Cos(yaw);
            string arg=$"{cx:R},{cz:R},64";
            var on=RegionLocalDetail.FromArguments(new[]{"-localDetail",arg});
            var off=RegionLocalDetail.FromArguments(Array.Empty<string>());
            var rows=new List<object>();
            var visited=new HashSet<RegionChunkId>();
            double eye=world.Ground.HeightAt(x,z)+view.GetProperty("eyeHeightM").GetDouble();
            foreach(int dx in new[]{-160,0,160})
            foreach(int dz in new[]{-160,0,160})
            {
                var id=planner.ChunkAt(RegionChunkRing.Near,x+dx,z+dz);
                if(!visited.Add(id)) continue;
                if(!near.TryGetValue(id,out var tile))
                    near.Add(id,tile=RegionChunkBuilder.Build(region,planner,id,false));
                var before=RegionEcologyScatter.ForChunk(tile,world);
                var during=RegionEcologyScatter.ForChunk(tile,world);
                var after=RegionEcologyScatter.ForChunk(tile,world);
                if(before.Length!=during.Length || before.Length!=after.Length) throw new Exception("Count changed");
                for(int n=0;n<before.Length;n++)
                    if(!before[n].Equals(during[n]) || !before[n].Equals(after[n])) throw new Exception("Root or variant changed");
                foreach(var p in before)
                {
                    var l=profile.Layers[p.Layer];
                    if(!pool.TryPick(p.Layer,p.VariantHash,out var asset)) continue;
                    double e=tile.MinEastM+(float)(p.East-tile.MinEastM), s=tile.MinSouthM+(float)(p.South-tile.MinSouthM);
                    double d=Math.Sqrt((x-e)*(x-e)+(z-s)*(z-s)+(eye-p.Height)*(eye-p.Height));
                    if(d>Math.Min(160,l.DrawM)) continue;
                    int idx=p.Layer, slot=(int)(p.VariantHash%(uint)pool.ByLayer[idx].Length);
                    float first=l.Lod1M, second=(l.Lod1M+l.DrawM)*.5f, d2=(float)(d*d);
                    bool kit=false,both=false,casts=l.KeepOutM>0;
                    string kitId=null;
                    if(bindings.TryGetValue(asset.PropId,out var bind))
                    {
                        var choices=bind.GetProperty("kits");
                        kitId=choices[slot%choices.GetArrayLength()].GetString();
                        var k=kits[kitId];
                        int v=slot/choices.GetArrayLength()%k.GetProperty("variants").GetInt32();
                        bool Has(int level)=>File.Exists($"Assets/Resources/RegionMap3D/FoliageKit/{kitId}/{kitId}__{v}_lod{level}.fbx");
                        if(Has(0))
                        {
                            kit=true;both=Has(1)&&Has(2);
                            first=k.GetProperty("lod1M").GetSingle();
                            second=k.GetProperty("lod2M").GetSingle();
                        }
                    }
                    first*=first;second*=second;
                    int normal=d2<=first?0:both && d2>second?2:1;
                    int detail=on.Select(e,s,normal), restored=off.Select(e,s,normal);
                    bool inside=(cx-e)*(cx-e)+(cz-s)*(cz-s)<=64*64;
                    if(restored!=normal || detail!=(inside?0:normal)) throw new Exception("LOD leak");
                    rows.Add(new {key=$"{l.Id}/{p.VariantHash}/{e:R}/{s:R}",layer=l.Id,e,s,p.Height,p.Scale,p.YawDeg,
                        asset.PropId,asset.Variant,idx,slot,d2,first,second,both,kit,kitId,casts,normal,detail,restored,inside});
                }
            }
            output.Add(new {view=view.GetProperty("id").GetString(),arg,rows});
        }
        File.WriteAllText(args[0],JsonSerializer.Serialize(output));
    }
}
