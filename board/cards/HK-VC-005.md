---
id: HK-VC-005
title: check-foundation の6検査の所要時間と読み方をまとめる
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: 6検査すべての行に時間と終了コードがある（ツールが無くて回らない検査は、終了コード2と足りないツール名）。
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
# HK-VC-005 check-foundation の6検査の所要時間と読み方をまとめる

Status: open
種類: 定型の検証
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 読むファイル1本、実行1〜7回、30分以内の想定
作成: Claude Opus 2026-12-20

## 目的

`scripts/check-foundation.ps1` は Unity を使わない6検査（state・assemblies・structure・region-core・textures・model-trials）を1コマンドで回す。どれが何秒かかり、失敗したときに何を見ればよいかを書き出し、変更の種類ごとに最小の検査を選べるようにする。

## 読むファイル

- `scripts/check-foundation.ps1`（先頭の説明と各検査の定義）

## やること

1. 実行前に `git status --short` を保存する。
2. `pwsh scripts/check-foundation.ps1 -ShowOutput` を1回実行し、全体の時間・終了コードを記録する。
3. 6つの検査を1つずつ `-Only <名前>` で実行し、それぞれの時間・終了コード・最後の5行を記録する。
4. 実行後に `git status --short` を取り、手順1と違えば差分のパスを結果に書く（戻さない）。
5. 検査ごとに1行の表を作る：名前、何を確かめるか（スクリプトの説明から）、時間、結果、失敗したときに最初に見るもの（スクリプトが出す行や参照する文書）、どんな変更のときに回すとよいか。

## やってはいけないこと

- 検査が指摘したものを直す。
- `unity-slot.ps1` の枠を取る、Unity を起動する検査（`check-compile.ps1`・`run-tests.ps1`）を回す。

## 書いてよい場所

- `docs/haiku/out/HK-VC-005.md`
- `docs/haiku/cards/HK-VC-005.md` の `Status:` 行

## 完了条件

- 6検査すべての行に時間と終了コードがある（ツールが無くて回らない検査は、終了コード2と足りないツール名）。
- 手順4の比較結果がある。

## 確認方法

- 表の行数が6で、各行の時間の合計が手順2の全体の時間とおおむね合う。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-005.md から移した）
- 2027-01-01T09:29:05Z later put: 控えへ移した（前の状態 ready） owner: 本人再指示のVGS-007をpromoteするため一時退避（完了後に再昇格）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
