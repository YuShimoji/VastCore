---
id: HK-VC-004
title: scripts/ の道具を棚卸しする
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: `ls scripts` の全ファイルが表か、サブフォルダの行に入っている。
lease_hours: 2
owner:
claimed_at:
result:
blocked_reason:
question:
source: haiku-card
legacy_status: open
later_reason: put
---
# HK-VC-004 scripts/ の道具を棚卸しする

Status: open
種類: 調査
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 44本の先頭だけを読む、30分以内の想定
作成: Claude Opus 2026-12-20

## 目的

`scripts/` には44本の .py・.ps1 と、`blender/`・`codex/`・`lib/` がある。どれが何をし、Unity や GPU 枠が要るかを一覧にして、担当が道具を探す時間と、要らない Unity 起動を減らす。

## 読むファイル

- `scripts/*.py`・`scripts/*.ps1`・`scripts/*.cs` の先頭（説明・引数の定義）。1本につき先頭60行まで。
- `docs/NAV.md`（どの文書から参照されているかを探す起点）

## やること

1. `ls scripts` で全体を取り、1本につき1行の表を作る：名前、何をするか（先頭の説明から）、主な引数、出力先、Unity Editor の要否、GPU 枠（`unity-slot.ps1`）の要否、外部ネットワークの要否。
2. 各ファイルの名前で `git grep -l <名前> -- docs AGENTS.md CLAUDE.md CONTINUATION.md` を実行し、参照している文書の数を列にする。参照0のものを最後にまとめる。
3. `git log -1 --format=%cs -- <ファイル>` で最後に変わった日を列にする（履歴が浅い clone では空になるので、その旨を書く）。
4. サブフォルダ（`blender/`・`codex/`・`lib/`）は、フォルダごとに1行で中身の種類と本数だけ書く。

## やってはいけないこと

- スクリプトを実行する（読むだけ）。
- 参照0でも消す・移す提案をコミットに含める。提案は「次のカード案」に書くだけ。

## 書いてよい場所

- `docs/haiku/out/HK-VC-004.md`
- `docs/haiku/cards/HK-VC-004.md` の `Status:` 行

## 完了条件

- `ls scripts` の全ファイルが表か、サブフォルダの行に入っている。

## 確認方法

- `ls scripts | wc -l` と、表の行数＋サブフォルダの行数を比べる。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-004.md から移した）
- 2027-01-01T12:47:00Z later put: かんばんトリアージでボトルネック外の棚卸しを控えへ移し、ready枠を優先カードへ譲る（agent/review をユニバーサル化）
