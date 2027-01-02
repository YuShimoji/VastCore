---
id: HK-VC-201
title: 品質の自動検査を回して、盤の変化を記録する
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: `out/HK-VC-201.md` に、実行した commit、fail / warn / pass の数、前回との差、検査の穴、出力のフォルダが書いてある。
lease_hours: 2
owner:
claimed_at:
result:
blocked_reason:
question:
source: haiku-card
legacy_status: open
later_reason: full
---
# HK-VC-201 品質の自動検査を回して、盤の変化を記録する

Status: open
種類: 定型の検証
基準: branch `codex/vc-development-readiness-20260711`（`docs/quality/` を含む commit 以降）
大きさ: 読むファイル 3 本、15分以内の想定
作成: Claude Opus 2026-12-20

## 目的

品質の盤（`docs/quality/BOARD.md`）を最新のコードで作り直し、前回から新しく落ちた基準・直った基準を上位へ渡す。上位はそれで次に直すものを選ぶ。

## 読むファイル

- `docs/quality/README.md`（回し方）
- `docs/quality/BOARD.md`（前回の盤）
- `docs/haiku/RUNBOOK.md`

## やること

1. `git pull` のあと、`python scripts/quality/run.py` を実行する（約1分。FBX の LFS 実体が無い端末は `--no-assets`）。
2. 最後に出る `結果:` の行の `report.md` を開き、`新しく fail`・`悪化`・`直った`・`改善` の行と、`fail / warn / pass` の数を写す。
3. `検査の穴` の節があれば、その行をそのまま写す。

## やってはいけないこと

- `docs/quality/criteria.json`・`complaints.json` のしきい値や状態を変えること（上位と本人の仕事）。
- ソースを直すこと。盤を手で書き換えること。

## 書いてよい場所

- `docs/haiku/out/HK-VC-201.md`
- `docs/haiku/cards/HK-VC-201.md` の `Status:` 行
- `docs/quality/BOARD.md`（`run.py` が書いたものだけ）
- 測定の出力（`D:/AI-Runs/VastCore/quality/`。リポジトリに入れない）

## 完了条件

- `out/HK-VC-201.md` に、実行した commit、fail / warn / pass の数、前回との差、検査の穴、出力のフォルダが書いてある。
- `run.py` の終了コードが 2 のときは `returned`（コマンド失敗）にして、エラーの最後の20行を写す。

## 確認方法

- `docs/quality/BOARD.md` の1行目の日時が今回の実行の日時になっている。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-201.md から移した）
- 2027-01-01T09:28:50Z later full: 着手列が満杯（前の状態 ready）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
