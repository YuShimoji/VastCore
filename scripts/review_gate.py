"""Issue-level environment review. Only explicit presentation changes history."""
import csv
import hashlib
import json
import os
import sys
import tempfile
from pathlib import Path


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, ensure_ascii=False).encode()).hexdigest()


def load(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def require(condition, message):
    if not condition:
        raise ValueError(message)


def media(root, ev):
    p = root / ev["file"]
    require(p.stat().st_size and hashlib.sha256(p.read_bytes()).hexdigest() == ev["sha256"], "証拠不一致 " + str(p))
    if p.suffix.lower() in (".jpg", ".jpeg", ".png", ".webp"):
        from PIL import Image
        with Image.open(p) as im:
            # Coarse appearance for detecting reused frames. Source ids survive re-encoding.
            return list(im.convert("RGB").resize((16, 16)).tobytes())
    return ev["sha256"]


def similar(a, b):
    if isinstance(a, list) and isinstance(b, list):
        return sum(abs(x-y) for x, y in zip(a, b)) / len(a) < 2
    return a == b


def hold(reason):
    return dict(route="evidence", next="開発側で証拠を照合・再取得", reasons=[reason], eligible=False)


def contract(root):
    ledger = load(Path(__file__).resolve().parents[1] / "docs/02_design/environment-readiness.json")
    for track in ledger.get("workHub", {}).get("tracks", []):
        for target in track["targets"]:
            if str(target.get("reviewDir", "")).casefold() == root.name.casefold():
                return target.get("reviewContract", {})
    return None


def evaluate(path, required=False):
    path = Path(path).resolve()
    try:
        doc = load(path)
        policy = contract(path.parent)
        if not (required or "reviewRequired" in doc or "reviewCase" in doc or policy is not None):
            return None
        return assess(path.parent, doc, policy)
    except (KeyError, TypeError, ValueError, OSError, AttributeError, IndexError) as exc:
        return hold("未検証 " + str(exc))


def timing(root, ev, spec):
    """A strict measurement must actually include a full window and live layer submissions."""
    with (root / ev["file"]).open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream))
    start = next((float(r["seconds"]) for r in rows if r["mode"] == spec["mode"]), None)
    require(start is not None, "着地なし")
    window = [r for r in rows if start <= float(r["seconds"]) <= start + spec["seconds"]]
    require(window and float(rows[-1]["seconds"]) >= start + spec["seconds"], "着地後の記録不足")
    ready = [r for r in window if int(r["grass_missing"]) == int(r["chunks_pending"]) == 0 and
             int(r["blade_patches"]) > 0 and 0 <= int(r["frame"]) - int(r["blade_frame"]) <= 1 and
             r["blade_ready"].lower() == "true"]
    require(ready, "新層の描画不足")
    return {spec["ready"]: float(ready[0]["seconds"]) - start,
            spec["longest"]: max(float(r["frame_ms"]) for r in window)}


def assess(root, doc, policy):
    c = doc["reviewCase"]
    scope = [c[k] for k in ("project", "target", "entry", "branch", "base")]
    require(all(scope) and scope[1] == doc["packageId"] and scope[2] == doc["entryMenu"], "案件不一致")
    version, conditions, maker = c["candidate"], c["conditions"], c["maker"]
    require(version and conditions and maker.strip() and c["change"] and c["limits"], "版・条件・制約不足")
    issues = c["issues"]
    keys = [i["id"] for i in issues]
    require(len(set(keys)) == len(keys) and all(keys) and any(i["required"] is True for i in issues), "必須指摘不足")
    if policy:
        require(policy["scope"] == scope, "由来版・入口不一致")
        require(policy["conditions"] == conditions or any(
            e.get("kind") == "conditions" and e.get("actor") == "user" and e.get("reason")
            and e.get("old") == policy["conditions"] and e.get("new") == conditions for e in c["events"]),
            "比較条件変更の権限・根拠不足")
        mandatory = {i["id"]: i for i in issues if i["required"] is True}
        for key, roles in policy["issues"].items():
            require(set(roles) <= set(mandatory[key]["roles"]), key + " 必須観察不足")
        require(set(policy["tests"]) <= c["technical"].keys(), "技術項目不足")
        require(all(g in c.get("distinct", []) for g in policy["distinct"]), "連続証拠不足")
    evidence, missing, defects, pivots, summary = {}, [], [], [], []
    for role, ev in c["evidence"].items():
        try:
            require(ev["candidate"] == version and ev["conditions"] == conditions and ev["source"], "版・条件違い")
            evidence[role] = media(root, ev)
        except (KeyError, OSError, ValueError) as exc:
            missing.append(f"{role} {exc}")
    for group in c.get("distinct", []):
        frames = [c["evidence"].get(role, {}) for role in group]
        if (not group or not frames[0].get("run") or len({e.get("run") for e in frames}) != 1
                or any(not isinstance(e.get("phase"), (int, float)) for e in frames)
                or any(x["phase"] >= y["phase"] for x, y in zip(frames, frames[1:]))):
            missing.append("撮影系列または位相不足")
        for n, role in enumerate(group):
            if role not in evidence or any(other in evidence and
                    (c["evidence"][other]["source"] == c["evidence"][role]["source"] or
                     evidence[other] == evidence[role]) for other in group[:n]):
                missing.append("時系列の不足・再利用 " + role)
    resolved_by = {}
    for i in issues:
        key = i["id"]
        require(all(i[k] for k in ("quote", "reproduce", "preserve", "observe", "roles", "counter")) and
                type(i["required"]) is bool, key + " 条件不足")
        require(i["history"] or not i["required"], key + " 履歴なし")
        failures, returns, state, reason = set(), set(), "未検証", "候補の証拠なし"
        for h in i["history"]:
            require(h["actor"] and h["candidate"] and h["reason"], key + " 履歴不足")
            require(h["state"] in ("未検証", "未解消", "部分改善", "解消確認", "再発"), "指摘状態不正")
            if h.get("returned"):
                returns.add(h["candidate"])
            if h.get("pivot"):
                p = h["pivot"]
                require(all(p[k] for k in ("cause", "limit", "method", "test", "delta")) and
                        p["delta"] == h["candidate"] and p["delta"] != p["previous"] and p["issue"] == key and
                        hashlib.sha256((root / p["patch"]).read_bytes()).hexdigest() == p["delta"], "構造変更の根拠不足")
                failures.clear()
                returns.clear()
            if h.get("comparable") is True and h.get("refs"):
                if h["state"] in ("未解消", "部分改善", "再発"):
                    failures.add(h["candidate"])
                elif h["state"] == "解消確認" and len(failures) < 2:
                    failures.clear()
            if h["candidate"] == version:
                state, reason = h["state"], h["reason"]
                if i["required"] and state == "解消確認":
                    resolved_by[key] = h["actor"].strip().casefold()
                if h.get("comparable") is not True or h.get("conditions") != conditions or not set(i["roles"]) <= set(h.get("refs", [])):
                    state = "未検証"
        absent = sorted(set(i["roles"]) - evidence.keys())
        if absent:
            state = "未検証"
        summary.append(f"{key} {i['quote']} / {i['reproduce']} / 維持 {i['preserve']} / {state} {reason} / 反証 {i['counter']}")
        if not i["required"]:
            continue
        if max(len(failures), len(returns)) >= 2:
            pivots.append(key)
        if state == "未検証":
            missing.append(key + " " + ",".join(absent))
        elif state != "解消確認":
            defects.append(key)
    technical = c["technical"]
    if not technical:
        missing.append("技術証拠なし")
    if policy and policy.get("window"):
        spec = policy["window"]
        if spec["role"] in evidence:
            try:
                actual = timing(root, c["evidence"][spec["role"]], spec)
                for key, value in actual.items():
                    if abs(value - technical[key]["value"]) > 0.001:
                        missing.append(key + " 実測記録と不一致")
            except (ValueError, KeyError, TypeError, OSError) as error:
                missing.append("計測不能 " + str(error))
    for name, test in technical.items():
        if policy and name in policy["tests"]:
            spec = policy["tests"][name]
            value = test.get("value")
            if (not isinstance(value, (int, float)) or isinstance(value, bool) or not 0 <= value < float("inf")
                    or value > spec.get("max", float("inf")) or test.get("mode") != spec["mode"]
                    or test.get("role") != spec["role"] or test.get("otherGpuPercent", 100) > 1):
                missing.append(name + " 計測条件不足")
        if test.get("candidate") != version or test.get("role") not in evidence or test.get("pass") is not True:
            missing.append(name)
    required_roles = {r for i in issues if i["required"] for r in i["roles"]}
    images = {k: v for k, v in evidence.items() if isinstance(v, list) and k in required_roles}
    if not images:
        missing.append("通常画面の証拠なし")
    topic = digest([scope, "art", sorted(i["id"] for i in issues if i["required"]), conditions])
    basis = digest([topic, sorted(c["evidence"][k]["source"] for k in images)])
    review = c.get("independent", {})
    approved = False
    if review.get("role") in evidence:
        record = load(root / c["evidence"][review["role"]]["file"])
        reviewer = record["actor"].strip().casefold()
        if record.get("verdict") == "fail":
            defects.append("独立評価で未達")
        approved = bool(reviewer and reviewer != maker.strip().casefold() and
                        record["candidate"] == version and record["verdict"] == "pass" and
                        all(actor == reviewer and record["issues"].get(k) == "解消確認"
                            for k, actor in resolved_by.items()) and
                        record["comparison"] == {k: c["evidence"][k]["sha256"] for k in review["images"]} and
                        set(review["images"]) >= {r for r in required_roles if r in evidence and
                            Path(c["evidence"][r]["file"]).suffix.lower() in (".png", ".jpg", ".jpeg", ".webp", ".mp4")}
                        and all(r in evidence for r in review["images"]) and review["images"])
    events = c["events"]
    relevant = [e for e in events if e.get("kind") == "art" and e.get("basis") == basis]
    repeated = any(e.get("topic") == topic and e.get("kind") == "art" and
                   e.get("images", {}).keys() == images.keys() and
                   all(similar(e["images"][k], v) for k, v in images.items()) for e in events)
    adopted = False
    for e in relevant:
        if e["candidate"] == version and e["action"] in ("adopt", "cancel", "reject", "expire"):
            adopted = e["action"] == "adopt" and e.get("actor") == "user" and bool(e.get("quote"))
    if any(e.get("kind") == "art" and e.get("candidate") == version and
           e.get("action") in ("cancel", "reject", "expire") and not e.get("basis") for e in events):
        repeated = True
        adopted = False
    if pivots:
        route, action = "pivot", "同方式を止めて構造再検討 " + ", ".join(pivots)
    elif defects:
        route, action = "repair", "開発へ差し戻し " + ", ".join(defects)
    elif missing:
        route, action = "evidence", "不足証拠の取得"
    elif not approved:
        route, action = "independent", "制作担当と別の画面評価者へ"
    elif adopted:
        route, action = "adopted", "当該版の本人採択記録あり"
    elif relevant or repeated:
        route, action = "history", "既出資料。履歴参照のみ"
    else:
        route, action = "eligible", "新資料を一度提示可能（未送信）"
    return dict(route=route, next=action, eligible=route == "eligible", basis=basis,
                technical=not missing, unresolved=defects,
                candidate=version, scope=scope, issues=summary, topic=topic, images=images, reasons=missing + defects,
                independent=approved, adopted=adopted, receipt=c.get("receipt"), applied=c.get("applied"),
                limits=c["limits"], change=c["change"], previous=events[-1:])


def describe(result):
    previous = [{k: v for k, v in e.items() if k != "images"} for e in result.get("previous", [])]
    return " | ".join([result["next"], *result.get("issues", []), *result["reasons"],
                       str(result.get("change", "")), str(result.get("limits", "")),
                       json.dumps(previous, ensure_ascii=False)])


def present(path):
    # Lock directory creation is atomic across processes. A crashed writer fails closed.
    path = Path(path).resolve()
    if path.name != "package-review.json":
        return hold("正本の比較記録が必要")
    lock = path.with_suffix(".presenting")
    try:
        lock.mkdir()
    except FileExistsError:
        return hold("提示処理中。履歴とロックを照合")
    try:
        if not path.is_file():
            return hold("正本の比較記録が必要")
        original = path.read_bytes()
        result = evaluate(path, True)
        if not result["eligible"]:
            return result
        doc = json.loads(original.decode("utf-8-sig"))
        doc["reviewCase"]["events"].append(dict(kind="art", action="presented", basis=result["basis"],
                                                candidate=result["candidate"], actor="local", topic=result["topic"], images=result["images"]))
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf8", dir=path.parent, delete=False) as f:
            json.dump(doc, f, ensure_ascii=False, indent=2)
            f.flush()
            os.fsync(f.fileno())
        if path.read_bytes() != original:
            Path(f.name).unlink()
            return hold("検収中に候補が更新されたため再照合")
        os.replace(f.name, path)
        result.update(route="presented", next="本人判断用の資料を表示。外部送信・受領・採択なし", eligible=False)
        return result
    finally:
        lock.rmdir()


if __name__ == "__main__":
    sys.stdout.reconfigure(encoding="utf8")
    path = Path(sys.argv[1])
    result = present(path) if "--present" in sys.argv else evaluate(path, "--required" in sys.argv)
    if result:
        print(describe(result))
        sys.exit(0 if result["route"] in ("eligible", "presented", "adopted") else 3)
