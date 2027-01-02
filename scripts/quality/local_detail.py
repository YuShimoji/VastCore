"""Build the same CPU diagnostic against both source trees without opening Unity."""
import argparse
import io
import json
import difflib
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import zipfile

import evidence as ev

CORE = "Assets/Scripts/RegionMap/Core"
VIEW = "Assets/Scripts/RegionMap/View/RegionEcologyLayers.cs"
PROFILE = "Assets/Resources/RegionMap3D/Biomes/grassland.json"
CATALOG = "docs/02_design/environment-props-catalog.json"
BASE = "1b436497"
PROBE = "tools/QualityProbe/LocalDetailProbe.cs"
DETAIL = CORE + "/RegionLocalDetail.cs"


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ev.ROOT)


def overlay(path):
    """Export only the diagnostic hunks, not intervening changes to the baseline."""
    patches = []
    for name, markers in {
        VIEW: [],
        "scripts/region-map.ps1": [("  [int]$Seed =", 1, False), ("$regionArgs = @()", 4, False)],
        "scripts/exploration-player.ps1": [("  [int]$Seed =", 1, False), ("if ($NoWarmup)", 4, False)]
    }.items():
        base = git("show", BASE+":"+name).decode().splitlines(True)
        current = (ev.ROOT/name).read_text(encoding="utf-8").splitlines(True)
        modified = base.copy()
        if name==VIEW:
            index=next(i for i,l in enumerate(base) if "int key = (l << 17)" in l)
            modified[index:index]=["                            lod = RegionLocalDetail.Active.Select(batch.MinEastM + cell.Poses[i].m03, batch.MinSouthM - cell.Poses[i].m23, lod);\n"]
        for token, count, before in markers:
            i = next(i for i,l in enumerate(current) if l.startswith(token))
            j = next(i for i,l in enumerate(modified) if l.startswith(token))
            addition = current[i-count:i] if before else current[i+1:i+1+count]
            if "localdetail" not in "".join(addition).lower():
                raise ValueError("diagnostic anchor changed: "+name)
            offset = j if before else j+1
            modified[offset:offset] = addition
        patches.extend(difflib.unified_diff(base,modified,"a/"+name,"b/"+name))
    for name in (DETAIL, DETAIL+".meta"):
        patches.extend(difflib.unified_diff([], (ev.ROOT/name).read_text().splitlines(True), "/dev/null","b/"+name))
    path.write_bytes("".join(patches).encode())
    with tempfile.TemporaryDirectory(dir=path.parent) as temp:
        env = dict(os.environ, GIT_INDEX_FILE=str(Path(temp)/"index"))
        subprocess.run(["git","read-tree",BASE],cwd=ev.ROOT,env=env,check=True)
        subprocess.run(["git","apply","--cached","--check",str(path)],cwd=ev.ROOT,env=env,check=True)


KIT="Assets/Resources/RegionMap3D/FoliageKit"


def check_requests(work, view):
    rows=view["rows"]
    src=work/"requests.json"
    dst=work/"keys.json"
    src.write_text(json.dumps(rows))
    for mode in ("normal","detail","restored"):
        cmd=["dotnet","bin/Release/net10.0/Probe.dll","requests",str(src),str(dst)]
        if mode=="detail":
            cmd+=["-localDetail",view["arg"]]
        subprocess.run(cmd,cwd=work,check=True)
        expected=[]
        for row in rows:
            prefix=(row["idx"]<<17)|(row["slot"]<<2)
            if row["kit"] and row["casts"] and row["d2"]<75*75:
                expected.append(prefix|3)
            expected.append(prefix|row[mode])
        actual=json.loads(dst.read_text())
        shadows=[not r["kit"] and r["casts"] and r[mode]==0 for r in rows]
        if actual["colourShadows"]!=shadows or actual["keys"]!=expected:
            raise ValueError("draw order, LOD or shadow mismatch")
        view[mode+"Keys"]=actual["keys"]
        view[mode+"ColourShadows"]=actual["colourShadows"]
    if view["normalColourShadows"]!=view["restoredColourShadows"]:
        raise ValueError("colour shadow restoration failed")


def run(rev, poses, target):
    with tempfile.TemporaryDirectory(dir=target.parent) as temp:
        work = Path(temp)
        extra=[KIT] if git("ls-tree",rev,KIT) else []
        blob = git("archive", "--format=zip", rev, CORE, PROFILE, CATALOG, VIEW,*extra)
        with zipfile.ZipFile(io.BytesIO(blob)) as archive:
            archive.extractall(work)
        if extra:
            shutil.copyfile(work/KIT/"foliage-kit.json",work/"kit.json")
        shutil.copyfile(ev.ROOT / DETAIL, work / DETAIL)
        shutil.copyfile(ev.ROOT / PROBE, work / "Program.cs")
        shutil.copyfile(work / PROFILE, work / "grassland.json")
        shutil.copyfile(work / CATALOG, work / "catalog.json")
        (work / "views.json").write_text(json.dumps(poses))
        (work / "Probe.csproj").write_text("""<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework>
<DefineConstants>QUALITY_PROBE</DefineConstants><EnableDefaultCompileItems>false</EnableDefaultCompileItems>
</PropertyGroup><ItemGroup><Compile Include="Program.cs"/><Compile Include="Assets/Scripts/RegionMap/Core/**/*.cs"/></ItemGroup>
</Project>""")
        subprocess.run(["dotnet", "run", "-c", "Release", "--", str(target)], cwd=work, check=True)
        rendered=json.loads(target.read_text())
        for view,pose in zip(rendered,json.loads((work/"views.json").read_text())):
            view["pose"]=pose
            check_requests(work,view)
        target.write_text(json.dumps(rendered))


def main():
    parser = argparse.ArgumentParser()
    ev.options(parser)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    ev.configure(parser, args)
    if args.card != "VAD-001":
        parser.error("--card VAD-001 required")
    out = args.out.resolve()
    out.mkdir(exist_ok=True, parents=True)
    poses = json.loads((ev.ROOT/"scripts/quality/vte_benchmark_contract.json").read_text(encoding="utf-8"))["baselineSite"]["vgs001FixedCameraPoses"]
    inputs = dict(seed=49, resolution=1024, modern=True, relief=1, water=True, streets=True,
                  views=poses, dimensions=[1920,1080], route="VGS-001 fixed poses", radiusM=64, maxProbeDistanceM=160,
                  time=None, weather=None, exposure=None, windPhase=None, timestep=None, graphics=None,
                  pending="No capture until clock, weather, exposure, wind, timestep and graphics are bound by VAD-003/007",
                  source=ev.files([ev.ROOT / f for f in [DETAIL, VIEW, PROBE, "scripts/quality/local_detail.py",
                                  "scripts/quality/evidence.py", "scripts/region-map.ps1", "scripts/exploration-player.ps1"]]))
    inputs["budget"]=dict(radiusM=64,maxProbeDistanceM=160,extraIndividuals=0,drawRange="existing profile",gpuMs=None)
    inputs["common"]={k:v for k,v in inputs.items() if k not in ("source","pending")}
    inputs["allowedDifferences"]={"withinPair":["localDetail","colourLOD","nonKitColourShadowOnAtLOD0"],"betweenPairs":["revision","dependencies","generated roots","draw keys"]}
    versions = {"AB":git("rev-parse", BASE).decode().strip(), "CD":args.candidate}
    inputs["versions"] = {pair:dict(revision=rev, dependencies=ev.fingerprint(
        git("ls-tree","-r",rev,CORE,VIEW,CATALOG,"Assets/Resources/RegionMap3D","Assets/Art/PropRecipes").decode()))
        for pair,rev in versions.items()}
    summary=out/"pairs.json"
    stage=ev.Stage(args,out,"local-detail",inputs,[out/"AB.json",out/"CD.json",summary,out/"baseline.patch"],
                   "VAD-003 and VAD-007: bind the unmeasured conditions before capture")
    if not stage.begin():
        return
    overlay(out/"baseline.patch")
    pairs={}
    for pair,rev in versions.items():
        path=out/(pair+".json")
        run(rev,poses,path)
        data=json.loads(path.read_text())
        pairs[pair]={}
        for view in data:
            rows=view["rows"]
            if len({r["key"] for r in rows})!=len(rows):
                raise ValueError("duplicate individual")
            changes=[r for r in rows if r["normal"]!=r["detail"]]
            if any(not r["inside"] for r in changes) or any(r["normal"]!=r["restored"] for r in rows):
                raise ValueError("leak")
            pairs[pair][view["view"]]=dict(localDetail=view["arg"],count=len(rows),
                changed={k:sum(r["layer"]==k for r in changes) for k in sorted({r["layer"] for r in changes})},
                outside=sum(not r["inside"] for r in rows), captures=[None,None],
                excluded="No corresponding individual" if not rows else None)
        print(pair,pairs[pair],flush=True)
        measured=dict(inputs["common"],views=[v["pose"] for v in data])
        ev.check_detail_pair(inputs["common"],measured,path)
    ab,cd=[json.loads((out/(pair+".json")).read_text()) for pair in ("AB","CD")]
    contrast={}
    for old,new in zip(ab,cd,strict=True):
        if (old["pose"],old["arg"])!=(new["pose"],new["arg"]):
            raise ValueError("cross-version camera or area mismatch")
        left,right=({r["key"] for r in v["rows"]} for v in (old,new))
        contrast[old["view"]]=dict(shared=len(left&right),onlyAB=len(left-right),onlyCD=len(right-left))
    if not any(k%4==2 for v in cd for k in v["normalKeys"]):
        raise ValueError("missing LOD2 coverage")
    if not any(k%4==3 for v in cd for k in v["normalKeys"]):
        raise ValueError("missing shadow coverage")
    for data in (ab,cd):
        if not any(v["normalColourShadows"]!=v["detailColourShadows"] for v in data):
            raise ValueError("missing non-kit shadow transition")
    summary.write_text(json.dumps(pairs,indent=2))
    if not stage.finish(True,pairs=pairs,contrast=contrast):
        raise ValueError("Incomplete receipt")


if __name__=="__main__":
    main()
