# HK-VC-001 アセンブリの依存地図を書き出す

Status: accepted 2026-12-20 05:10 JST（done 2026-12-20 04:55 JST。当初 UTC を JST と書いていたのを上位が直した）
種類: 構造の書き出し
基準: branch `codex/vc-development-readiness-20260711`（commit `0921218` 以降）
大きさ: 読むファイル2本、15分以内の想定
作成: Claude Opus 2026-12-20

## 目的

どのアセンブリが何に依存しているかを1枚の表にし、上位モデルが変更の影響範囲を素早く見積もれるようにする。カードの流れ（取る→結果→done）を確かめる最初の1枚でもある。

## 読むファイル

- `docs/02_design/ASSEMBLY_ARCHITECTURE.md`（アセンブリ一覧の表と規則 R1〜R6）
- `scripts/check-assemblies.py` の先頭の説明（使い方と終了コード）

## やること

1. `python scripts/check-assemblies.py` を実行し、終了コードと最後の行を記録する（2026-12-20 の試走では「asmdef 29 件、error 0・warning 0」、終了コード0）。
2. `python scripts/check-assemblies.py --mermaid` を実行し、出力の Mermaid をそのまま結果に貼る。
3. Mermaid と `find Assets Packages -name '*.asmdef'` から、アセンブリごとに1行の表を作る：名前、種類（Runtime・Editor・Test）、フォルダ、依存先、依存されている数。
4. 依存されている数が多い順に上位5つを挙げる（変更の影響が広いもの）。

## やってはいけないこと

- `.asmdef` と `ASSEMBLY_ARCHITECTURE.md` を変える。指摘が出ても直さず、結果に書くだけ。

## 書いてよい場所

- `docs/haiku/out/HK-VC-001.md`
- `docs/haiku/cards/HK-VC-001.md` の `Status:` 行

## 完了条件

- 表の行数が手順1の asmdef の件数と同じ。
- 手順1・2の終了コードが記録されている。

## 確認方法

- 表の行数を数え、手順1の件数と比べる。
