---
id: HK-VC-006
title: 再開時に読む文書の参照切れを洗い出す
status: later
device: any
agent: claude,codex,antigravity,haiku
review: peer
depends:
done_when: 6本すべてについて、拾った参照の数と無かった数が書かれている。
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
# HK-VC-006 再開時に読む文書の参照切れを洗い出す

Status: open
種類: 調査
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 読むファイル6本、20分以内の想定
作成: Claude Opus 2026-12-20

## 目的

再開のたびに読む文書が、無いファイルや古い名前を指していると、担当がそのたびに探して時間を使う。参照切れを一覧にし、上位モデルが直す。

## 読むファイル

- `AGENTS.md`・`CLAUDE.md`・`CONTINUATION.md`
- `docs/REPO_LOCAL_RULES.md`・`docs/runtime-state.md`・`docs/NAV.md`

## やること

1. 6本から、相対パスのリンク（`[..](path)`）と、バッククォートで囲まれたパス（`docs/`・`scripts/`・`Assets/`・`tools/` で始まるもの）を拾う。
2. それぞれが今の checkout に在るかを `test -e` で確かめる（`#` 以降は外す。`D:/` などリポジトリ外のパスは対象外として別にまとめる）。
3. 無いものを1行ずつ表にする：参照している文書と行番号、参照先、近い名前のファイルがあればその候補（`git ls-files | grep` で探す）。

## やってはいけないこと

- 文書を直す。直すのは上位モデル。

## 書いてよい場所

- `docs/haiku/out/HK-VC-006.md`
- `docs/haiku/cards/HK-VC-006.md` の `Status:` 行

## 完了条件

- 6本すべてについて、拾った参照の数と無かった数が書かれている。

## 確認方法

- 表の各行の参照先で `test -e` をもう一度実行し、すべて「無い」ことを確かめる。

## 履歴
- 2027-01-01T09:28:50Z add agent:recordinator-harvest（docs/haiku/cards/HK-VC-006.md から移した）
- 2027-01-01T09:28:50Z later full: 着手列が満杯（前の状態 ready）
- 2027-01-01T12:47:00Z note antigravity-app@J: かんばんトリアージでユニバーサル担当指定（AGENTS.md 2026-12-25）へ統一
