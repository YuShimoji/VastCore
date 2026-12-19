# HK-VC-101 探索の一巡の状態遷移と入口のコードを書き出す

Status: accepted 2026-12-20 05:22 JST（done claude-haiku-5-5 2026-12-20 05:07）
種類: 構造の書き出し
基準: branch `codex/vc-development-readiness-20260711`（commit `e068fab` 以降）
大きさ: 検索が主、読む範囲は各ファイルの該当メソッドだけ、30分以内の想定
作成: Claude Opus 2026-12-20
計画: [ワールドマップ探索までの最短の道筋](../EXPLORATION_PLAN.md)

## 目的

探索 v1 の一巡（地図→サーチ→降下→地上の移動→帰還→別の地点）を、上位モデルが自動の通し試験に組むための地図にする。どの状態からどの操作でどこへ移り、それがどのクラス・メソッドで起きるかを表にする。

## 読むファイル

- `Assets/Scripts/RegionMap/View/RegionExplorer.cs`（約4,000行。全部は読まない。`git grep -n "public\|void \|enum " -- <ファイル>` で宣言の行を拾い、必要なメソッドだけ開く）
- `Assets/Scripts/RegionMap/View/DiveTransitionController.cs`（約200行）
- `Assets/Scripts/RegionMap/Core/RegionWorldMode.cs`（約90行）
- `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` の6節（探索のルールと操作）
- `docs/02_design/VOYAGE_SPEC.md` の画面遷移の節（`git grep -n "遷移\|タイトル" docs/02_design/VOYAGE_SPEC.md` で探す）

## やること

1. 状態の一覧を作る（タイトル、地図、拡大、降下中、地上の徒歩・バギー・ドローン、帰還中 など。コードの enum や変数の名前を使う）。
2. 状態の移り変わりを1行ずつ表にする：元の状態、操作（キーボード・マウス・ゲームパッドの割り当て）、先の状態、その処理のクラス.メソッド（ファイル:行）。
3. 発見済みの保存と復元（`SaveDiscoveredIds`・`Restore`）が、どの時点で呼ばれているかを書く。呼ばれていなければ「呼び出し無し」と書く。
4. 通し試験で操作を外から入れられそうな入口（公開メソッド・`MoveCursor`・`SearchAtCursor`・`SetView` など）を一覧にする。
5. 状態遷移を Mermaid の図にして結果に貼る。

## やってはいけないこと

- コードを変える。試験を書く（それは上位の作業）。
- Unity を開く。

## 書いてよい場所

- `docs/haiku/out/HK-VC-101.md`
- `docs/haiku/cards/HK-VC-101.md` の `Status:` 行

## 完了条件

- 一巡の5つの段階（地図・サーチ・降下・地上の移動・帰還）すべてに、少なくとも1行の遷移とファイル:行がある。
- 手順3・4の答えがある。

## 確認方法

- 表から3行を選び、書いたファイル:行を開いてメソッド名が合っていることを確かめる。
