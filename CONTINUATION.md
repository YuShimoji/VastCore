# VastCore 再開先

作業ツリーと端末の現物・信頼評価・Next Action の詳細は [docs/runtime-state.md](docs/runtime-state.md)、全体工程は [SP-021](docs/02_design/REGION_MAP_EXPLORATION_SPEC.md) 4節。
この文書は現在地・判断待ち・再開点だけを持つ。

## 目標と完成条件

seed から地域一帯の詳細な鳥瞰図を自動で作り、その上にポイントクリック的な宝探しの探索ゲームを載せられるようにする（[SSOT_WORLD](docs/SSOT_WORLD.md) 1節・1.1節）。
今回の増分は SP-021 現代試作（2都市・幹線・空港・郊外を航空写真の縮尺まで描く）。詳細は [docs/project-context.md](docs/project-context.md)。

## 現在地

- 対象: `codex/vc-development-readiness-20260711` @ `f27a0d6d`（読書室・作業室・屋外の細部）。
- 通常入口: `./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9`。Unity 6000.3.6f1（Hub 必須）。
- 段9 は素材が先（2026-11-29 本人）。近景の街路樹2種・戸建て・2〜8階の中層棟・物置・駐車車両は着地確認済み。
- PC Player の街（seed 9）は着地後2秒の最大 15.4〜20.9 ms・草 0.847〜1.238秒で合格。
- 巨大構造物は形の画像の道具待ち（記名ノート `01M826EJVYAQ286JCV61M303BM`）。

## 判断待ち

| ID | 問い | 選択肢 | 選ぶと変わること | 止まっている作業 | Recordinator Q |
|---|---|---|---|---|---|
| V1 | 地域の規模と解像度（SP-021 9節） | 256km・1024² のまま／広げる／細かくする | 生成範囲と負荷、街・道路の配置 | なし（回答まで今の規模で現代試作を進める） | `01M8ZG0T44CW665SKVNS19N318` |
| V2 | 平野の筋を減らすしきい値 `RegionSpec.IncisionThreshold` | 0／0.05／0.08／0.12 | 0.05 で seed 9 の都市が移り、0.08 以上では都市を置けない | 既定値の変更（決まるまで 0） | `01M8ZG2TGRQWTVM966SVCRBR5N` |
| V3 | 段9 近景の駐車車両の個別美術 | 受け入れる／直す点を書く／未確認 | 他の街区へ展開するか | 車の美術の確定 | `01M8ZG0W9K19EX6NWGC6ZEG6WV` |
| V4 | 写真の縮尺の細部と Voyage 手動操作・物理パッドの本人確認 | 項目ごとに受け入れる／直す点を書く／未確認 | 受入済みとして記録するか | 両機能の受入記録 | `01M8ZG2VYJJZ3B3FY9MTJEF7N1` |
| V5 | Hydrology（住宅の流下・河川の増減水）の美術 | 採用／直す点を書く／保留 | Mission 03・04 の美術が確定する | Hydrology の美術確定 | `01M8ZG2Y7P9HH64FAMVEJ63473` |

止めているもの（動き・音・サーチのゲーム性・命名・段6）は本人の再開指示を待つ停止で、判断の問いではないため表に入れない。

## 次の一手

- 開発担当（Claude または Codex）: [台帳の RES-009](docs/02_design/environment-readiness.json) を確認し、遠景の木を写実部品で SP-021 4.2節の 9-3 へ進める。終了条件は着地の負荷の範囲で遠景樹が出ること。
- 都市構造物・屋外設備は都市路面・建築物と別の開発ライン。[既存の接続管担当](codex://threads/01a235ae-c620-7772-affa-394d02405ea9) が物置の反映・追加計測と住宅 Hydrology Pilot のタンク・接続管を継承し、一般の本編住宅区画への配置候補を作る。終了条件は通常入口で接続・材質・LOD を比較できること。[個別監修](https://chatgpt.com/c/6b0e46e4-56d0-83ec-bf71-b2eee32e0214)
- 開発担当: AlpineRiverReach の最終比較を独立検収へ渡す（`escalated_boundary`）。
- 本人: V1〜V5 に回答する。巨大構造物用の画像生成の道具を用意する。

## ブロッカー

- 巨大構造物: 形の方向を決める4枚の画像の道具が無い。解消は本人の道具の用意で、届いたら開発担当が4枚を生成して問いを送る。
- Unity バッチ: Hub 必須（`No valid Unity Editor license found`、exit 198）。起動中の Editor がプロジェクトを占有する時は写し `D:\vcv\VastCore` で確かめる。
- 状態文書の統一が途中: [docs/runtime-state.md](docs/runtime-state.md) は `.github/workflows/project-pulse.yml`・`scripts/check-project-state.ps1`・`scripts/build-work-hub.py` が読む。一本化には Pulse と検査スクリプトの付け替えが要り、持ち主の判断を待つ。

## 引き継ぎ

- 実装commit: `f27a0d6d`。HEAD はこの文書を追加したcommit。
- テスト: 段9 の PC Player 計測（seed 9、3回合格）と EditMode `VoyageNarrativeTests` 5/5（2026-12-01）。この文書の追加ではテストを再実行していない。
- 上流: origin より18件先行（他担当の未pushのcommit）。この文書のcommitを含め未push。他担当の push を待つ。
- 作業ツリー: 他担当の未コミット変更（ModernCity の material・QualitySettings・packages-lock など21件）を保持し、このcommitに含めない。
