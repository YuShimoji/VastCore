#!/usr/bin/env python3
"""アセンブリ構成の検査（Unity を使わない）。

正本は docs/02_design/ASSEMBLY_ARCHITECTURE.md。その「アセンブリ一覧」の表と
実際の .asmdef を突き合わせ、同じ文書の規則 R1〜R6 と Unity 非依存の領域、
中身の無いフォルダの .meta を確かめる。C# の意味やコンパイルは確かめない。

    python scripts/check-assemblies.py              # 検査
    python scripts/check-assemblies.py --mermaid    # 実際の依存グラフを Mermaid で出す
    python scripts/check-assemblies.py --self-test  # 検査そのものの試験

終了コード: 0 = 通過、1 = 指摘あり、2 = 実行できない。
"""
import argparse
import json
import os
import re
import subprocess
import sys
from collections import defaultdict

DOC = "docs/02_design/ASSEMBLY_ARCHITECTURE.md"
KINDS = ("Runtime", "Editor", "Test")
KIND_RANK = {"Runtime": 0, "Editor": 1, "Test": 2}
# 型名の走査から外す、持ち込んだままのソース
THIRD_PARTY = ("Assets/TextMesh Pro/", "Assets/WeatherMaker/", "Assets/Plugins/", "Assets/Samples/")


class Findings:
    def __init__(self):
        self.errors = []
        self.warnings = []

    def error(self, code, where, message):
        self.errors.append(f"ERROR {code} {where}: {message}")

    def warn(self, code, where, message):
        self.warnings.append(f"WARNING {code} {where}: {message}")


# ---------------------------------------------------------------- 文書の表

def _section(text, name):
    match = re.search(rf"<!--\s*{name}:begin\s*-->(.*?)<!--\s*{name}:end\s*-->", text, re.S)
    return match.group(1) if match else None


def _cells(line):
    return [cell.strip() for cell in line.strip().strip("|").split("|")]


def _names(cell):
    return sorted(set(re.findall(r"`([^`]+)`", cell)))


def parse_doc(text, findings):
    """文書の表を {assembly: {kind, layer, dir, auto, refs}}、Unity 非依存の領域、R3 の既知の件数にする。"""
    documented, islands, known_r3 = {}, [], {}
    block = _section(text, "assemblies")
    if block is None:
        findings.error("AS000", DOC, "<!-- assemblies:begin --> 〜 <!-- assemblies:end --> の表が無い")
    else:
        for line in block.splitlines():
            if not line.lstrip().startswith("| `"):
                continue
            cells = _cells(line)
            if len(cells) != 6:
                findings.error("AS000", DOC, f"表の列が6つでない: {line.strip()}")
                continue
            name = cells[0].strip("`")
            kind, layer_text, auto_text = cells[1], cells[2], cells[4].lower()
            if kind not in KINDS:
                findings.error("AS000", DOC, f"{name} の種別 '{kind}' は {' / '.join(KINDS)} のどれかにする")
                continue
            if kind == "Runtime" and not layer_text.isdigit():
                findings.error("AS000", DOC, f"{name} は Runtime なので層を整数で書く（今は '{layer_text}'）")
                continue
            if auto_text not in ("true", "false"):
                findings.error("AS000", DOC, f"{name} の autoReferenced は true か false で書く（今は '{cells[4]}'）")
                continue
            if name in documented:
                findings.error("AS000", DOC, f"{name} が表に2回ある")
                continue
            documented[name] = {
                "kind": kind,
                "layer": int(layer_text) if layer_text.isdigit() else None,
                "dir": cells[3].strip("`").strip("/"),
                "auto": auto_text == "true",
                "refs": _names(cells[5]),
            }
    block = _section(text, "unity-free")
    if block is None:
        findings.error("AS000", DOC, "<!-- unity-free:begin --> 〜 <!-- unity-free:end --> の表が無い")
    else:
        for line in block.splitlines():
            if line.lstrip().startswith("| `"):
                islands.append(_cells(line)[0].strip("`").strip("/") + "/")
    block = _section(text, "known-namespace-drift")
    if block is None:
        findings.error("AS000", DOC, "<!-- known-namespace-drift:begin --> 〜 <!-- known-namespace-drift:end --> の表が無い")
    else:
        for line in block.splitlines():
            if not line.lstrip().startswith("| `"):
                continue
            cells = _cells(line)
            if len(cells) < 2 or not cells[1].isdigit():
                findings.error("AS000", DOC, f"既知の件数は整数で書く: {line.strip()}")
                continue
            known_r3[cells[0].strip("`")] = int(cells[1])
    return documented, islands, known_r3


# ---------------------------------------------------------------- 実物の読み取り

def list_files(root, include_untracked=True):
    """追跡中のファイル。include_untracked なら ignore されていない未追跡も足す（コミット前の追加も見るため）。"""
    command = ["git", "ls-files", "--cached", "-z"]
    if include_untracked:
        command += ["--others", "--exclude-standard"]
    result = subprocess.run(command + ["--", "Assets", "Packages"], cwd=root, capture_output=True)
    if result.returncode != 0:
        raise RuntimeError(result.stderr.decode("utf-8", "replace").strip() or "git ls-files が失敗した")
    return sorted({path for path in result.stdout.decode("utf-8").split("\0")
                   if path and os.path.lexists(os.path.join(root, path))})


def read_text(root, path):
    with open(os.path.join(root, path), encoding="utf-8-sig", errors="replace") as handle:
        return handle.read()


def load_asmdefs(root, files, findings):
    asmdefs, guid_names = {}, {}
    for path in files:
        if not path.endswith(".asmdef"):
            continue
        try:
            data = json.loads(read_text(root, path))
        except ValueError as error:
            findings.error("AS001", path, f"JSON として読めない（{error}）")
            continue
        name = data.get("name") or ""
        if name in asmdefs:
            findings.error("AS001", path, f"アセンブリ名 {name} が {asmdefs[name]['path']} と重なる")
            continue
        constraints = data.get("defineConstraints") or []
        is_test = "TestAssemblies" in (data.get("optionalUnityReferences") or []) or "UNITY_INCLUDE_TESTS" in constraints
        kind = "Test" if is_test else ("Editor" if data.get("includePlatforms") == ["Editor"] else "Runtime")
        asmdefs[name] = {
            "path": path,
            "dir": os.path.dirname(path),
            "kind": kind,
            "auto": data.get("autoReferenced", True),
            "root_namespace": data.get("rootNamespace") or "",
            "raw_refs": data.get("references") or [],
        }
        meta = os.path.join(root, path + ".meta")
        if os.path.exists(meta):
            match = re.search(r"^guid:\s*([0-9a-fA-F]{32})", read_text(root, path + ".meta"), re.M)
            if match:
                guid_names[match.group(1).lower()] = name
    for name, info in asmdefs.items():
        refs = set()
        for ref in info["raw_refs"]:
            target = guid_names.get(ref[5:].lower()) if ref.startswith("GUID:") else ref
            if target in asmdefs:
                refs.add(target)
        info["refs"] = sorted(refs)
    return asmdefs


# ---------------------------------------------------------------- 規則

def find_cycles(graph):
    cycles, state = [], {}

    def visit(node, stack):
        state[node] = 1
        for nxt in graph.get(node, ()):
            if nxt not in graph:
                continue
            if state.get(nxt) == 1:
                cycles.append(stack[stack.index(nxt):] + [nxt])
            elif nxt not in state:
                visit(nxt, stack + [nxt])
        state[node] = 2

    for node in sorted(graph):
        if node not in state:
            visit(node, [node])
    return cycles


def check_against_doc(asmdefs, documented, findings):
    for name in sorted(set(asmdefs) - set(documented)):
        findings.error("AS010", asmdefs[name]["path"], f"{name} が {DOC} の表に無い。先に表へ種別・層・参照先を書く")
    for name in sorted(set(documented) - set(asmdefs)):
        findings.error("AS011", DOC, f"表の {name} に当たる .asmdef が無い。表から消すか asmdef を戻す")
    for name in sorted(set(asmdefs) & set(documented)):
        actual, doc = asmdefs[name], documented[name]
        where = actual["path"]
        if actual["dir"] != doc["dir"]:
            findings.error("AS012", where, f"置き場所が表と違う（表 {doc['dir']}/、実物 {actual['dir']}/）")
        if actual["kind"] != doc["kind"]:
            findings.error("AS013", where, f"種別が表と違う（表 {doc['kind']}、実物 {actual['kind']}）")
        if actual["auto"] != doc["auto"]:
            findings.error("AS014", where, f"autoReferenced が表と違う（表 {str(doc['auto']).lower()}、実物 {str(actual['auto']).lower()}）")
        added = sorted(set(actual["refs"]) - set(doc["refs"]))
        removed = sorted(set(doc["refs"]) - set(actual["refs"]))
        if added:
            findings.error("AS015", where, f"表に無い参照がある: {', '.join(added)}")
        if removed:
            findings.error("AS015", where, f"表にある参照が asmdef に無い: {', '.join(removed)}")


def check_rules(asmdefs, documented, findings):
    graph = {name: info["refs"] for name, info in asmdefs.items()}
    for cycle in find_cycles(graph):
        findings.error("AS020", asmdefs[cycle[0]]["path"], "循環参照（R1）: " + " -> ".join(cycle))
    referenced_by = defaultdict(list)
    for name, info in asmdefs.items():
        for ref in info["refs"]:
            referenced_by[ref].append(name)
            target = asmdefs[ref]
            if KIND_RANK[info["kind"]] < KIND_RANK[target["kind"]]:
                findings.error("AS021", info["path"], f"{info['kind']} の {name} が {target['kind']} の {ref} を参照している（R2）")
            layer, target_layer = documented.get(name, {}).get("layer"), documented.get(ref, {}).get("layer")
            if info["kind"] == "Runtime" and target["kind"] == "Runtime" and layer is not None and target_layer is not None \
                    and target_layer >= layer:
                findings.error("AS022", info["path"], f"層 {layer} の {name} が層 {target_layer} の {ref} を参照している。参照は下の層へだけ向ける（R2）")
    for name, info in sorted(asmdefs.items()):
        if info["auto"] and referenced_by.get(name):
            findings.warn("AS023", info["path"], f"autoReferenced が true のまま {', '.join(sorted(referenced_by[name]))} から参照されている（R6）")


# ---------------------------------------------------------------- 型名（R3・R4）

_STRIP = re.compile(r"//[^\n]*|/\*.*?\*/|@\"(?:[^\"]|\"\")*\"|\$?\"(?:\\.|[^\"\\\n])*\"|'(?:\\.|[^'\\\n])'", re.S)
_TOKEN = re.compile(r"\bnamespace\s+([\w.]+)|\b(class|struct|interface|enum)\s+([A-Za-z_]\w*)\s*(<[^>{;()]*>)?|[{};]")


def top_level_types(text):
    """名前空間直下の型を (namespace, name, 型引数の数, partial か) で返す。入れ子の型は数えない。"""
    code = _STRIP.sub(" ", text)
    stack, pending, statement_start, found = [], None, 0, []
    for match in _TOKEN.finditer(code):
        token = match.group(0)
        if token == "{":
            stack.append(pending or ("block", None))
            pending, statement_start = None, match.end()
        elif token == "}":
            if stack:
                stack.pop()
            pending, statement_start = None, match.end()
        elif token == ";":
            pending, statement_start = None, match.end()
        elif match.group(1):
            pending = ("namespace", match.group(1))
        else:
            if all(kind == "namespace" for kind, _ in stack):
                namespace = ".".join(name for _, name in stack)
                arity = match.group(4).count(",") + 1 if match.group(4) else 0
                partial = bool(re.search(r"\bpartial\b", code[statement_start:match.start()]))
                found.append((namespace, match.group(3), arity, partial))
            pending = ("type", match.group(3))
    return found


def owner_of(path, asmdef_dirs):
    for directory, name in asmdef_dirs:
        if path.startswith(directory + "/"):
            return name
    return "Assembly-CSharp-Editor" if "Editor" in path.split("/") else "Assembly-CSharp"


def check_types(root, files, asmdefs, known_r3, findings, verbose=False):
    asmdef_dirs = sorted(((info["dir"], name) for name, info in asmdefs.items()), key=lambda pair: -len(pair[0]))
    declared = defaultdict(list)
    drift = defaultdict(list)
    for path in files:
        if not path.endswith(".cs") or path.startswith(THIRD_PARTY):
            continue
        owner = owner_of(path, asmdef_dirs)
        root_namespace = asmdefs.get(owner, {}).get("root_namespace", "")
        seen_namespaces = set()
        for namespace, name, arity, partial in top_level_types(read_text(root, path)):
            declared[(namespace, name, arity)].append((owner, path, partial))
            seen_namespaces.add(namespace)
        for namespace in sorted(seen_namespaces):
            if root_namespace and namespace and namespace != root_namespace and not namespace.startswith(root_namespace + "."):
                drift[owner].append(f"{path}（{namespace}）")
    # R3 は既存のずれを文書の件数で止め、増えたら失敗にする。減ったら文書の数も下げる。
    for owner in sorted(set(drift) | set(known_r3)):
        actual, known = len(drift.get(owner, ())), known_r3.get(owner, 0)
        where = asmdefs[owner]["path"] if owner in asmdefs else DOC
        if actual > known:
            findings.error("AS031", where, f"rootNamespace の外の名前空間を使うファイルが {known} から {actual} に増えた（R3）: "
                           + "、".join(drift[owner][:5]) + ("…" if actual > 5 else "") + "。--verbose で全件")
        elif actual < known:
            findings.error("AS032", DOC, f"{owner} の R3 のずれが {known} から {actual} に減った。「既知の名前空間のずれ」の表を {actual} に下げる")
        if verbose:
            for item in drift.get(owner, ()):
                print(f"INFO AS031 {owner}: {item}")
    for (namespace, name, arity), places in sorted(declared.items()):
        # 同じファイルの中の重なりは #if / #else の書き分けなので数えない
        if len({path for _, path, _ in places}) < 2 or all(partial for _, _, partial in places):
            continue
        full = (namespace + "." if namespace else "") + name + (f"`{arity}" if arity else "")
        owners = sorted({owner for owner, _, _ in places})
        listing = "、".join(path for _, path, _ in sorted(places))
        if len(owners) > 1:
            findings.error("AS030", places[0][1], f"{full} を複数のアセンブリ（{', '.join(owners)}）に定義している（R4）: {listing}")
        else:
            findings.error("AS030", places[0][1], f"{full} を {owners[0]} の中で重ねて定義している: {listing}")


# ---------------------------------------------------------------- Unity 非依存の領域

_UNITY_USE = re.compile(r"\busing\s+(?:static\s+)?(?:\w+\s*=\s*)?Unity(?:Engine|Editor)\b|\bUnity(?:Engine|Editor)\s*\.")


def check_unity_free(root, files, islands, findings):
    for island in islands:
        sources = [path for path in files if path.startswith(island) and path.endswith(".cs")]
        if not sources:
            findings.error("AS040", DOC, f"Unity 非依存の領域 {island} に .cs が無い。表を実物に合わせる")
        for path in sources:
            code = _STRIP.sub(" ", read_text(root, path))
            match = _UNITY_USE.search(code)
            if match:
                line = code.count("\n", 0, match.start()) + 1
                findings.error("AS041", f"{path}:{line}", "UnityEngine / UnityEditor を使っている。この領域は dotnet のコンソールからもコンパイルする")


# ---------------------------------------------------------------- 空フォルダの .meta

def check_folder_metas(root, files, findings):
    directories = set()
    for path in files:
        parent = os.path.dirname(path)
        while parent:
            directories.add(parent)
            parent = os.path.dirname(parent)
    for path in files:
        if not path.endswith(".meta"):
            continue
        target = path[:-5]
        if target in directories or os.path.isfile(os.path.join(root, target)):
            continue
        if re.search(r"^folderAsset:\s*yes\s*$", read_text(root, path), re.M):
            findings.error("AS050", path, "中身の無いフォルダの .meta。git は空フォルダを運ばないので、別の端末では Unity がこの .meta を消す。.meta を消す")


# ---------------------------------------------------------------- 入口

def mermaid(asmdefs):
    lines = ["graph TD"]
    for kind in KINDS:
        members = sorted(name for name, info in asmdefs.items() if info["kind"] == kind)
        if members:
            lines.append(f"    subgraph {kind}")
            lines += [f"        {name.replace('.', '_')}[\"{name}\"]" for name in members]
            lines.append("    end")
    for name, info in sorted(asmdefs.items()):
        lines += [f"    {name.replace('.', '_')} --> {ref.replace('.', '_')}" for ref in info["refs"]]
    return "\n".join(lines)


def run(root, show_mermaid=False, verbose=False):
    findings = Findings()
    doc_path = os.path.join(root, DOC)
    if not os.path.isfile(doc_path):
        print(f"{DOC} が無い。", file=sys.stderr)
        return 2
    try:
        files = list_files(root)
        tracked = list_files(root, include_untracked=False)
    except (OSError, RuntimeError) as error:
        print(f"ファイルの一覧を取れない: {error}", file=sys.stderr)
        return 2
    asmdefs = load_asmdefs(root, files, findings)
    if show_mermaid:
        print(mermaid(asmdefs))
        return 0
    documented, islands, known_r3 = parse_doc(read_text(root, DOC), findings)
    check_against_doc(asmdefs, documented, findings)
    check_rules(asmdefs, documented, findings)
    check_types(root, files, asmdefs, known_r3, findings, verbose=verbose)
    check_unity_free(root, files, islands, findings)
    # 未追跡の置き場（他の担当が手元に持つもの）は commit されないので、追跡中だけを見る
    check_folder_metas(root, tracked, findings)
    for line in findings.warnings + findings.errors:
        print(line)
    print(f"assembly check: asmdef {len(asmdefs)} 件、error {len(findings.errors)}・warning {len(findings.warnings)}")
    return 1 if findings.errors else 0


def self_test():
    failures = []

    def expect(label, condition):
        if not condition:
            failures.append(label)

    expect("循環を見つける", find_cycles({"A": ["B"], "B": ["C"], "C": ["A"]}) == [["A", "B", "C", "A"]])
    expect("循環が無ければ空", find_cycles({"A": ["B", "C"], "B": ["C"], "C": []}) == [])

    source = """
    using System;
    namespace Outer.Inner {
        // class Commented {}
        public sealed partial class First<TKey, TValue> where TKey : class { class Nested {} }
        internal struct Second { string text = "class Fake { }"; }
        public enum Third : byte { A, B }
        public static class Helper { void Run<T>() where T : struct { } }
    }
    public interface IGlobal { }
    """
    types = top_level_types(source)
    expect("名前空間直下の型だけを拾う", [(ns, name, arity) for ns, name, arity, _ in types] == [
        ("Outer.Inner", "First", 2), ("Outer.Inner", "Second", 0), ("Outer.Inner", "Third", 0),
        ("Outer.Inner", "Helper", 0), ("", "IGlobal", 0)])
    expect("partial を見分ける", [partial for _, _, _, partial in types] == [True, False, False, False, False])

    table = "\n".join([
        "<!-- assemblies:begin -->",
        "| Assembly | 種別 | 層 | Directory | autoReferenced | 参照先 |",
        "|---|---|---|---|---|---|",
        "| `Low` | Runtime | 0 | `Assets/Low/` | false | - |",
        "| `High` | Runtime | 1 | `Assets/High/` | false | `Low` |",
        "| `Tool` | Editor | - | `Assets/Tool/` | false | `High`, `Low` |",
        "<!-- assemblies:end -->",
        "<!-- unity-free:begin -->",
        "| `Assets/Low/Pure/` | 理由 |",
        "<!-- unity-free:end -->",
        "<!-- known-namespace-drift:begin -->",
        "| `High` | 3 |",
        "<!-- known-namespace-drift:end -->",
    ])
    findings = Findings()
    documented, islands, known_r3 = parse_doc(table, findings)
    expect("表を読む", not findings.errors and documented["High"] == {
        "kind": "Runtime", "layer": 1, "dir": "Assets/High", "auto": False, "refs": ["Low"]})
    expect("Unity 非依存の領域を読む", islands == ["Assets/Low/Pure/"])
    expect("R3 の既知の件数を読む", known_r3 == {"High": 3})

    def asmdef(kind, directory, refs, auto=False):
        return {"path": f"{directory}/x.asmdef", "dir": directory, "kind": kind, "auto": auto,
                "root_namespace": "", "refs": refs}

    actual = {"Low": asmdef("Runtime", "Assets/Low", []), "High": asmdef("Runtime", "Assets/High", ["Low"]),
              "Tool": asmdef("Editor", "Assets/Tool", ["High", "Low"])}
    findings = Findings()
    check_against_doc(actual, documented, findings)
    check_rules(actual, documented, findings)
    expect("表どおりなら指摘なし", not findings.errors and not findings.warnings)

    drifted = dict(actual, Low=asmdef("Runtime", "Assets/Low", ["High"]), Extra=asmdef("Runtime", "Assets/Extra", []))
    findings = Findings()
    check_against_doc(drifted, documented, findings)
    check_rules(drifted, documented, findings)
    codes = sorted({line.split()[1] for line in findings.errors})
    expect("表に無い asmdef・参照のずれ・循環・層の逆転を指摘する", codes == ["AS010", "AS015", "AS020", "AS022"])

    upward = dict(actual, Low=asmdef("Runtime", "Assets/Low", ["Tool"]))
    findings = Findings()
    check_rules(upward, documented, findings)
    expect("Runtime から Editor への参照を指摘する", any(" AS021 " in line for line in findings.errors))

    findings = Findings()
    check_rules(dict(actual, Low=asmdef("Runtime", "Assets/Low", [], auto=True)), documented, findings)
    expect("参照される autoReferenced:true を警告する", any(" AS023 " in line for line in findings.warnings))

    expect("Unity の使用を見つける", bool(_UNITY_USE.search("using UnityEngine;")) and bool(_UNITY_USE.search("var v = UnityEngine.Vector3.zero;")))
    expect("コメント内の UnityEngine は数えない", not _UNITY_USE.search(_STRIP.sub(" ", "/// UnityEngine 非依存。\nclass A {}")))

    # ファイルを読む検査は、一時フォルダに小さな構成を作って確かめる
    import tempfile
    with tempfile.TemporaryDirectory() as temp:
        sources = {
            "Assets/Low/A.cs": "namespace Low { public class Shared {} }",
            "Assets/Low/Pure/P.cs": "using UnityEngine;\nnamespace Low { public class Pure {} }",
            "Assets/High/B.cs": "namespace Low { public class Shared {} }",
            "Assets/High/C.cs": "namespace High {\n#if X\n public class Twice {}\n#else\n public class Twice {}\n#endif\n}",
            "Assets/High/D.cs": "namespace High { public partial class Split {} }",
            "Assets/High/E.cs": "namespace High { public partial class Split {} }",
            "Assets/Gone.meta": "fileFormatVersion: 2\nguid: 0123456789abcdef0123456789abcdef\nfolderAsset: yes\n",
            "Assets/Low.meta": "fileFormatVersion: 2\nguid: 1123456789abcdef0123456789abcdef\nfolderAsset: yes\n",
        }
        for relative, body in sources.items():
            os.makedirs(os.path.dirname(os.path.join(temp, relative)), exist_ok=True)
            with open(os.path.join(temp, relative), "w", encoding="utf-8") as handle:
                handle.write(body)
        files = sorted(sources)
        named = {"Low": dict(asmdef("Runtime", "Assets/Low", []), root_namespace="Low"),
                 "High": dict(asmdef("Runtime", "Assets/High", ["Low"]), root_namespace="High")}

        findings = Findings()
        check_types(temp, files, named, {"High": 1}, findings)
        expect("別アセンブリの同名型だけを R4 として指摘する（#if の書き分けと partial は除く）",
               [line.split()[1] for line in findings.errors] == ["AS030"] and "Low.Shared" in findings.errors[0])
        findings = Findings()
        check_types(temp, files, named, {}, findings)
        expect("R3 のずれが既知の件数より増えたら失敗にする", any(" AS031 " in line for line in findings.errors))
        findings = Findings()
        check_types(temp, files, named, {"High": 2}, findings)
        expect("R3 のずれが減ったら表を下げるよう求める", any(" AS032 " in line for line in findings.errors))

        findings = Findings()
        check_unity_free(temp, files, ["Assets/Low/Pure/", "Assets/None/"], findings)
        expect("Unity 非依存の領域の違反と、実物の無い領域を指摘する",
               sorted(line.split()[1] for line in findings.errors) == ["AS040", "AS041"])

        findings = Findings()
        check_folder_metas(temp, files, findings)
        expect("中身の無いフォルダの .meta だけを指摘する",
               len(findings.errors) == 1 and "Assets/Gone.meta" in findings.errors[0])

    for label in failures:
        print(f"FAIL {label}")
    print(f"self-test: {'失敗 ' + str(len(failures)) + ' 件' if failures else '通過'}")
    return 1 if failures else 0


def main():
    for stream in (sys.stdout, sys.stderr):
        if hasattr(stream, "reconfigure"):
            stream.reconfigure(encoding="utf-8")
    parser = argparse.ArgumentParser(description="アセンブリ構成の検査（Unity を使わない）")
    parser.add_argument("--root", default=os.path.abspath(os.path.join(os.path.dirname(__file__), "..")))
    parser.add_argument("--mermaid", action="store_true", help="実際の依存グラフを Mermaid で出して終わる")
    parser.add_argument("--self-test", action="store_true", help="検査そのものの試験")
    parser.add_argument("--verbose", action="store_true", help="R3 のずれを1件ずつ出す")
    args = parser.parse_args()
    if args.self_test:
        return self_test()
    return run(os.path.abspath(args.root), show_mermaid=args.mermaid, verbose=args.verbose)


if __name__ == "__main__":
    sys.exit(main())
