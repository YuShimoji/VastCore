#!/usr/bin/env python3
"""できていない物を、できていないと出す検査（docs/quality/README.md「できていない物の検査」）。

かんばん（board/cards）・品質の盤（BOARD.md）・本人の指摘（complaints.json）を突き合わせ、
「閉じたが終わっていない」「落ちたのに直す担当が居ない」を拾う。何も書き換えない。Unity は使わない。

  python scripts/quality/unfinished.py            # 穴と、完了の内訳を出す
  python scripts/quality/unfinished.py --json
  python scripts/quality/unfinished.py --self-test

終了コード: 0 = 穴なし、1 = 穴あり、2 = 入力の誤り。
"""

from __future__ import annotations

import argparse
import json
import re
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
MERGED = re.compile(r"^統合先 ([A-Z][A-Z0-9-]*-\d+)")
ROW = re.compile(r"^\| \d+ \| (fail|warn) \| `([^`]+)`[^|]*\| ([^|]+) \| ([^|]+) \|", re.M)
# 証拠とみなす物：commit・ファイル・画像や測定の置き場・URL
EVIDENCE = re.compile(r"\b(?=[0-9a-f]*\d)[0-9a-f]{7,40}\b|[\w-]+\.(?:md|py|cs|json|jpg|png|mp4|csv|ps1|html|shader|hlsl|asset)\b"
                      r"|D:[/\\]|https?://|の行が盤から消えた")
UNSEEN = re.compile(r"[^。、（）()]*(?:未確認|未検証|未採択|未測|採否待ち|採否は本人)[^。、（）()]*")
RETURN = re.compile(r"^- (\S+) (reject|release) (.*)$", re.M)


def read_card(path: Path) -> dict:
    parts = path.read_text(encoding="utf-8-sig").replace("\r\n", "\n").split("---\n", 2)
    if len(parts) != 3:
        raise ValueError(f"{path}: 見出しが読めない")
    card = {}
    for line in parts[1].splitlines():
        key, sep, value = line.partition(":")
        if sep:
            card[key.strip()] = value.strip()
    card["body"], _, card["history"] = parts[2].partition("\n## 履歴")
    return card


def names(card: dict, criterion: str) -> bool:
    """完了条件か、まだ印の付いていない条件の行が、この基準を名指ししているか。"""
    text = "\n".join([card.get("done_when", "")] + re.findall(r"^- \[ \].*$", card["body"], re.M))
    short = criterion.rsplit(".", 1)[-1]
    return re.search(rf"(?<![\w]){re.escape(criterion)}(?![\w])|(?<![\w.]){re.escape(short)}(?![\w])", text) is not None


def counted_rejects(readiness: dict, complaints: dict) -> list[tuple[str, str]]:
    """未解決の指摘に当たる素材を使いながら「基準到達」になっている部品。"""
    rejected = [(c["id"], asset) for c in complaints.get("complaints", []) if c.get("status") == "open"
                for asset in c.get("assets", [])]
    parts = [(f"{b['id']}.{name}", part, part.get("existing") or [])
             for b in readiness.get("biomes", []) for name, part in (b.get("parts") or {}).items()]
    parts += [(s["id"], s, [s.get("path", ""), s.get("notes", "")]) for s in readiness.get("sharedComponents", [])]
    found = []
    for target, part, used in parts:
        if (part.get("quality") or {}).get("status") != "meets_target":
            continue
        hit = next(((i, asset) for i, asset in rejected if any(asset in u for u in used)), None)
        if hit:
            found.append((target, f"指摘 {hit[0]} の素材 {hit[1]} を使うのに、基準到達になっている"))
    return found


def inspect(cards: dict[str, dict], board: str, complaints: dict, readiness: dict | None = None) -> dict:
    holes: list[dict] = []
    add = lambda kind, target, text: holes.append({"kind": kind, "target": target, "text": text})
    is_open = lambda i: i in cards and cards[i].get("status") != "done"
    merged = {i: m[1] for i, c in cards.items() if c.get("status") == "done" and (m := MERGED.match(c.get("result", "")))}
    rows = {m[2]: {"verdict": m[1], "count": m[3].strip(), "worst": m[4].strip()} for m in ROW.finditer(board)}

    for criterion, row in rows.items():
        if any(is_open(i) and (c.get("source") == f"quality:{criterion}" or names(c, criterion)) for i, c in cards.items()):
            continue
        closed = [i for i, c in cards.items() if c.get("source") == f"quality:{criterion}" and i not in merged]
        why = f"{closed[0]} は完了のまま、また落ちている" if closed else "カードが1枚も無い"
        add("担当なし", criterion, f"{row['verdict']} {row['count']}（最悪 {row['worst']}）。{why}")

    for i, target in merged.items():
        line = re.search(rf"^- \[([ x])\] \[{re.escape(i)}\]", cards.get(target, {}).get("body", ""), re.M)
        criterion = cards[i].get("source", "").removeprefix("quality:")
        if not line:
            add("統合で消えた", i, f"統合先 {target} に、引き継いだ条件が無い")
        elif not is_open(target) and line[1] == " " and not (cards[i].get("source", "").startswith("quality:") and criterion not in rows):
            add("統合で消えた", i, f"統合先 {target} は完了したが、この条件に印が無い")

    for i, card in cards.items():
        if is_open(i):
            for need in filter(None, (x.strip() for x in card.get("depends", "").split(","))):
                if need in merged:
                    add("偽の前提", i, f"前提 {need} は統合で閉じただけで、作業は終わっていない（今は {merged[need]}）")
            asked = card.get("question", "")
            if card.get("status") == "blocked" and asked and (answer := next(
                    (j for j, c in cards.items() if c.get("status") == "done" and asked in c.get("done_when", "")), None)):
                add("止まったまま", i, f"待っている問いは {answer} で回答済み")
        elif i not in merged and not EVIDENCE.search(card.get("result", "")):
            add("証拠なし", i, f"完了の結果に commit・ファイル・測定が無い：「{card.get('result', '')[:60]}」")

    for item in complaints.get("complaints", []):
        if item.get("status") == "open" and not item.get("criteria") and not any(is_open(i) for i in item.get("cards", [])):
            add("指摘の置き去り", item["id"], f"「{item['words']}」に、基準も開いたカードも無い")

    for target, text in counted_rejects(readiness or {}, complaints):
        add("不合格を完成に計上", target, text)

    done = [i for i, c in cards.items() if c.get("status") == "done"]
    unseen = {i: found[0].strip() for i in done if i not in merged and (found := UNSEEN.findall(cards[i].get("result", "")))}
    repeat = {}
    for i, card in cards.items():
        if is_open(i):
            turns = RETURN.findall(card["history"])
            if len(turns) >= 2:
                repeat[i] = {"returns": len(turns), "last": turns[-1][2][:80]}
    return {
        "holes": holes,
        "done": {"total": len(done), "merged_unfinished": len(merged), "finished": len(done) - len(merged),
                 "finished_but_unverified": unseen},
        "waiting_review": sorted(i for i, c in cards.items() if c.get("status") == "review"),
        "returned_twice": repeat,
        "board_rows": len(rows),
    }


def show(r: dict) -> None:
    d = r["done"]
    print(f"完了と書かれた {d['total']} 枚のうち、結果を出して閉じたのは {d['finished']} 枚。"
          f"{d['merged_unfinished']} 枚は統合で閉じただけで、終わっていない。")
    print(f"結果を出した {d['finished']} 枚のうち {len(d['finished_but_unverified'])} 枚は、結果に未確認・採否待ちが残る。"
          f"盤で落ちている基準は {r['board_rows']} 件、検収待ちは {len(r['waiting_review'])} 枚。")
    for i, text in d["finished_but_unverified"].items():
        print(f"  残り  {i}: {text[:90]}")
    for i, row in r["returned_twice"].items():
        print(f"  往復  {i}: {row['returns']}回返却。{row['last']}")
    print(f"\n穴 {len(r['holes'])} 件")
    for h in r["holes"]:
        print(f"  {h['kind']}  {h['target']}: {h['text']}")


def self_test() -> int:
    card = lambda **k: {"status": "ready", "body": "", "history": "", **k}
    board = "| 1 | fail | `a.b.crest` 稜（本人の指摘） | 23/23 | 4.7 ratio | upper | x |\n"
    kinds = lambda cards, b="", k=None: [h["kind"] for h in inspect(cards, b, {"complaints": k or []})["holes"]]
    moved = card(status="done", result="統合先 T-002（未完了）", source="quality:a.b.crest")
    cases = [
        ("戻った基準", kinds({"T-001": card(status="done", source="quality:a.b.crest", result="abc1234")}, board), ["担当なし"]),
        ("短い名前で担当あり", kinds({"T-001": card(done_when="crest が合格")}, board), []),
        ("別の基準の一部は担当でない", kinds({"T-001": card(done_when="crest_strength が合格")}, board), ["担当なし"]),
        ("印の付いた条件は担当でない", kinds({"T-001": card(body="- [x] `a.b.crest` の行が消える")}, board), ["担当なし"]),
        ("統合先に条件なし", kinds({"T-001": moved, "T-002": card()}), ["統合で消えた"]),
        ("統合先が未確認のまま完了", kinds({"T-001": {**moved, "source": ""}, "T-002": card(status="done", result="abc1234", body="- [ ] [T-001](T-001.md)")}), ["統合で消えた"]),
        ("盤で合格した統合", kinds({"T-001": moved, "T-002": card(status="done", result="abc1234", body="- [ ] [T-001](T-001.md)")}), []),
        ("偽の前提", kinds({"T-001": moved, "T-002": card(body="- [ ] [T-001](T-001.md)"), "T-003": card(depends="T-001")}), ["偽の前提"]),
        ("回答済みで停止", kinds({"T-001": card(status="blocked", question="Q1"), "T-002": card(status="done", result="abc1234", done_when="Q1 を書いた commit")}), ["止まったまま"]),
        ("証拠なし", kinds({"T-001": card(status="done", result="commit がある")}), ["証拠なし"]),
        ("指摘の置き去り", kinds({}, k=[{"id": "C-1", "words": "崖", "status": "open", "criteria": []}]), ["指摘の置き去り"]),
        ("指摘にカードあり", kinds({"T-001": card()}, k=[{"id": "C-1", "words": "崖", "status": "open", "criteria": [], "cards": ["T-001"]}]), []),
    ]
    ledger = lambda state, used="A/Board.png": {"biomes": [{"id": "g", "parts": {"textures": {"existing": [used], "quality": {"status": state}}}}]}
    reject = lambda state: {"complaints": [{"id": "C-1", "words": "草", "status": state, "criteria": ["a"], "assets": ["Board"]}]}
    counted = lambda r, c: [h["kind"] for h in inspect({}, "", c, r)["holes"]]
    cases += [
        ("指摘された素材が基準到達", counted(ledger("meets_target"), reject("open")), ["不合格を完成に計上"]),
        ("基準未達なら計上でない", counted(ledger("below_target"), reject("open")), []),
        ("別の素材は計上でない", counted(ledger("meets_target", "A/Leaf.png"), reject("open")), []),
        ("本人が解決とした指摘", counted(ledger("meets_target"), reject("resolved")), []),
    ]
    bad = [(name, got, want) for name, got, want in cases if got != want]
    for name, got, want in bad:
        print(f"NG {name}: {got} != {want}", file=sys.stderr)
    print(f"self-test {len(cases) - len(bad)}/{len(cases)}")
    return 1 if bad else 0


def main(argv=None) -> int:
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--repo", type=Path, default=REPO)
    ap.add_argument("--json", action="store_true")
    ap.add_argument("--self-test", action="store_true")
    a = ap.parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8")
    if a.self_test:
        return self_test()
    try:
        cards = {p.stem: read_card(p) for p in sorted((a.repo / "board/cards").glob("*.md"))}
        board = (a.repo / "docs/quality/BOARD.md").read_text(encoding="utf-8-sig")
        complaints = json.loads((a.repo / "docs/quality/complaints.json").read_text(encoding="utf-8-sig"))
        readiness = json.loads((a.repo / "docs/02_design/environment-readiness.json").read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as error:
        print(error, file=sys.stderr)
        return 2
    result = inspect(cards, board, complaints, readiness)
    print(json.dumps(result, ensure_ascii=False, indent=2)) if a.json else show(result)
    return 1 if result["holes"] else 0


if __name__ == "__main__":
    sys.exit(main())
