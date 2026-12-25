# 品質の自動検査（quality-kit/1）

2026-12-20 作成（Claude Opus、開発担当の設計。しきい値は案で、本人の採用ではない）。

## 本人の依頼（2026-12-20、原文）

> 画面見ていたの絵大体わかりました。
> ワールドマップの作り込みが普遍化出来ていないことや、モデル自体の差し替えの必要がより多くあるという課題があります。また、自動生成のマップにも切れ目のようなものが有りました。
> 地面地形の山肌ものっぺりとしていて、規模感もかなり足りませんでした。

> こうしたクオリティ周りや不統一関係はユーザー側指摘での駆動は危ないと思うので、今後はちゃんとしたシステムを構築したいです。これはブロックアニメスタジオとも通じると思います。

## 考え方

1. **指摘を待たない。** 指摘されがちな質と不統一を、機械で測れる量に置き換え、毎回全部測る。
2. **見せ場でなく世界全体を測る。** 測る地点は地図を升に分けて自動で選ぶ。作り込んだ場所だけ良い、を見逃さない。
3. **本人の指摘は必ず基準になる。** 指摘は `complaints.json` に1行足し、捉える基準をつなぐ。基準の無い指摘と、検査は合格なのに未解決の指摘は、判定が「検査の穴」として盤に出す。本人が問題を見た状態で検査が合格するなら、その検査は指摘を捉えていない（検査の較正）。
4. **値と形を分ける。** しきい値は台帳（`criteria.json`）、測り方はコード。しきい値は `agent_proposal`（開発担当の案）で、本人が決めた値だけ `human` にする（変えるのは本人だけ）。
5. **合否から直しへ。** 判定は盤（`BOARD.md`）に、本人の指摘から来た基準・fail・優先度の順で1行ずつ並べる。直す担当は盤の上から取り、直したら同じ測定を回して行が消えることを確かめる。誰が見ても分かる欠陥はこの盤で先に潰す。prop の見た目も盤で進め、本人には区切りでまとめて見せる（[DS-018](../02_design/PROP_AUTO_GATE_SPEC.md)）。

## 部品

| 部品 | 場所 | 中身 |
|---|---|---|
| 判定（共通） | `scripts/quality/judge.py` | 台帳としきい値で pass / warn / fail、盤・報告・直しの票・検査の穴・前回との差。block-anime-studio の `tools/quality/judge.py` と同じ内容 |
| 基準の台帳 | `docs/quality/criteria.json` | 基準ごとに id・測る量・向き（max/min）・warn/fail・根拠・出どころの指摘・直す場所と方針 |
| 指摘の台帳 | `docs/quality/complaints.json` | 本人の指摘の原文・日付・状態（open/resolved/dropped）・つないだ基準 |
| 盤 | `docs/quality/BOARD.md` | 判定が書く（手で書き換えない）。今落ちている基準を直す順に |
| 地形の測定 | `tools/QualityProbe/`（C#、Unity 不要） | Player と同じ `RegionGenerator`・`RegionChunkBuilder` で、地域全体の規模と、格子で選んだ地点ごとの継ぎ目・起伏 |
| 適用範囲の測定 | `scripts/quality/probe_coverage.py` | バイオームの面積と、環境パッケージの探索の世界への組み込み（対応表 `coverage-map.json`） |
| モデルの測定 | `scripts/quality/probe_assets.py` | FBX（バイナリ）を直接読み、大きさ・面の細かさ・UV・マテリアル。目録（DS-011）と LOD との食い違い |
| 1コマンド | `scripts/quality/run.py` | 測定3つ → 判定 → 盤の更新（約50秒） |

## prop の変種別判定（DS-018）

リポジトリ直下で `python scripts/quality/prop_gate.py` を実行する。出力は `D:/AI-Runs/VastCore/prop-gate/<日時>/prop-gate.json` と同名の CSV。`--ids nat_meadow_forb,nat_meadow_leafy_shrub` または `--ids 品目ID/変種名` で表示を絞れる。入力を変えていない場合だけ `--assets <測定先>/assets` で材質名入りの測定を再利用できる。未コミットの変更は検出しない。

JSON の `rows` は目録の `meshVariants` ごとに1行。登録名は `registeredVariant` に残し、登録表だけの変種も `catalogVariant=false` で併記する。`checks` の比較なし（6件未満）と検査なしは総合判定 `verdict` で警告扱い。登録やモデルが欠けた行は未判定。出所はファイルに対応する記録の有無と形式を調べる。ハッシュの再計算や採用状態の変更は行わない。

## 面密度の比較範囲

`assets.csv` の各行から、同じ `density_group` の行を集めると比較相手（`density_group_size` は自身込み）が分かる。全群とも近景で LOD0 が表示される距離を対象とし、LOD 表記なしは単体の原寸モデルとして扱う。パッケージの LOD ペアは画面高比が各配置の lod0ScreenHeight 以上（未指定時 0.10）。切替距離は配置側に従う（目録の草原広葉樹は 0〜60 m、海岸低木は 0〜18 m）。50 m はモデルの最大寸法で、カメラ距離とは別。遠景・下位 LOD と寸法超過を回帰前に除き、6 件未満・用途不明は未判定。理由は `density_status`、盤にはその集計を残す。

- 環境パッケージは場所をまたいで `probe_assets.py` の `PACKAGE_ROLES` と連番規則で比較する。薄板、葉カード、外殻、接近して見る主役建物、内装一式、内装器具は別群。配置表の context の住宅と店舗は街路の背景建物として比較し、産業施設や主役建物と分ける。畑の畝と葦原はそれぞれ同用途の区画同士で比べる。
- NAT は目録の用途（樹木、低木、岩、礫など）でまとめ、倒木・根株は林床の cluster とも比較する。柱状節理などの専用形状は同じ品目の変種で比べる。街路の車両は備品と分ける。その他は既存の種類を使う。新規パッケージ部品は用途を登録するまで未判定。
- 各群で外接箱表面積に対する三角形数の対数回帰を行う。[VC-015 の回答](../../board/cards/VC-015.md)に従い、残差の絶対値（log10）が 0.7 以下なら pass、0.7 超〜1.0 以下なら warn、1.0 超なら fail とする。比較不足は合格に含めず、残る外れ値の実機確認は [VCQ-011](../../board/cards/VCQ-011.md) で行う。

## 共通の形

測定は合否を付けずに値だけ出す。どのリポジトリの測定もこの形にすれば、同じ判定にかけられる。

```json
{
  "kit": "quality-kit/1",
  "probe": "vastcore.terrain",
  "probe_version": "1",
  "measured_at": "2026-12-20T05:56:03Z",
  "run": {"seed": "9", "commit": "0e3c598"},
  "measurements": [
    {"metric": "relief.fine_detail_index", "subject": "seed9/X68.33Y74.05", "value": 0.386, "unit": "ratio",
     "where": "biome=forest;origin=grid;town=0", "evidence": "samples/X68.33Y74.05-shade.png"}
  ]
}
```

- `metric` は基準の `metric`（`*` が使える）と照らす。`where` は `key=value;...` で、基準の `applies_to`（値の一覧、または `<key>_min`・`<key>_max`）で絞る。
- 判定の出力は `<run>/judgment/` に `judgment.json`・`report.md`・`fix-cards/QF-<基準>.md`。盤は `--board` を付けたときだけ書く。
- 終了コード: 0 = fail なし、1 = fail あり、2 = 入力の誤り。台帳の形だけ確かめるのは `judge.py check`。

## 回し方

```text
python scripts/quality/run.py                # 測定 → 判定 → BOARD.md の更新
python scripts/quality/run.py --no-assets    # FBX の LFS 実体が無い端末
python scripts/quality/judge.py check --criteria docs/quality/criteria.json --complaints docs/quality/complaints.json
```

要るもの: .NET SDK 9 以上（8 でも可。`run.py` が自動で読み替える。J 端末は SDK 10 が `%USERPROFILE%\.dotnet` にあり PATH に無いので、先に `$env:PATH = "$HOME\.dotnet;$env:PATH"; $env:DOTNET_ROOT = "$HOME\.dotnet"`）、Python 3.9 以上。出力は既定で `D:/AI-Runs/VastCore/quality/<日時>-seed<seed>/`（D: が無い端末は `artifacts/quality/`）。

### 元カードの候補から再開する

同じ出力先と元カードの候補コミットを指定する。例はリポジトリ直下から実行。出力は Git 管理外に置き、カードには元 ID・実行 ID・保存先を残す。

```text
python scripts/quarter_rooms.py --comparisons --output artifacts/quality/VC-018/VC-012 --card VC-012 --candidate 52555fa9 --device J --resume
python scripts/check-prop-usage.py --out artifacts/quality/VC-018/VC-011 --card VC-011 --candidate aadcc1f0 --device J --resume
python scripts/quality/run.py --inspect --out artifacts/quality/VC-018
```

- 品質測定も `--out` と同じ4引数で再開できる。比較版・seed・測定工程ごとに入力と証拠のハッシュを確認し、判定は毎回実行する。候補版は来歴、依存ファイルのハッシュは実際に使った入力。独立試験は `--independent` と別出力先を使う。同じ seed の反復は省略しない。
- 探索版の担当は `exploration-player.ps1 -Mode smoke` に `-EvidenceCard VC-013 -Candidate 7490f791 -Device J -Out <空の出力先>` を追加できる。中断時は記録を確認して別の空の出力先で全周を取り直す。従来の専有・消音条件は同じ。
- 過去の資料は `run.py --reference <撮影フォルダー・測定フォルダー・失敗ログ・元カードのいずれか> --out <記録専用の別フォルダー> --card <ID> --candidate <版> --device J` で参照する。開始記録のない画像は参考のみ。描画なし・失敗・欠落は不採用。
- VPR-017 と REC-099/101 は `--inspect` の JSON Lines（各工程の `evidence.json` と所在・検査理由）を共用できる。終了値は全件技術通過で0、参考・中断・失敗・欠落を含めば1、記録なしは2。現入力との照合は元のコマンドで行う。`stage` の技術通過はその工程に限る。`visual_improvement`・`owner_accepted`・`product_applied` は別々で、未確認は null。

## 担当の分け方

| 担当 | すること |
|---|---|
| Haiku | `run.py` を回して、盤の変化（新しく fail・直った）を記録する（カード HK-VC-201）。判定・しきい値・直し方は扱わない |
| 上位 | 盤の上から直す。新しい指摘を `complaints.json` に足し、基準が無ければ測り方を作る。しきい値の案を出す |
| 本人 | 方向を変える判断。しきい値を決めるとき（`human` にする）。区切りの画面を見たい時に見る |

区切りごとに盤の1行目から次の直しへ進む。本人の確認は進む条件にしない。

## 指摘の種類の洗い出し（2026-12-20、`docs/USER_REQUEST_LEDGER.md` と今回の指摘から）

| 種類 | これまでの指摘（例） | 測り方 | 状態 |
|---|---|---|---|
| 継ぎ目・切れ目 | 自動生成のマップに切れ目（12-20）、街の近くの境界線（11-29） | チャンクの辺の高さ・法線・色の線、近景と中景の段と色、地面の色の直線の継ぎはぎ | 測定あり |
| のっぺり（細部の起伏が無い） | 山肌がのっぺり（12-20）、初期状態の Terrain（11-25） | 10〜30 m と 66〜258 m の起伏の比（自己アフィンの期待値と比べる）、格子の折れ目、急な面の割合 | 測定あり |
| 規模感 | 規模感がかなり足りない（12-20） | 山地の定義（Kapos 2000）を満たす割合、地平線の見上げ角 | 測定あり（見上げ角は指摘の状態を下限にした仮の線） |
| 作り込みの偏り | 作り込みが普遍化できていない（12-20） | 陸の面積のうち、作り込んだパッケージが効く割合 | 測定あり |
| モデルの不揃い・粗さ | 差し替えの必要が多い（12-20）、木や建物が粗いポリゴン（11-29） | 目録の寸法との比、LOD の大きさ、種類内の面の細かさ、単色のマテリアル、UV | 測定あり（テクスチャの密度は画像の実体がある端末だけ） |
| 2Dと3Dの食い違い | 降り立ったら空が別物、は避けたい（11-26） | 2D の地図の色と 3D の地面の色、雲の量の比較 | まだ無い |
| 草のボリュームの不足 | 草のボリュームが足りない（11-28〜30） | Player の固定視点の撮影での緑の被覆の厚み | まだ無い（Player の撮影が要る） |
| 想定図との乖離 | 理想図と提出のスクショがかけ離れる（11-28） | `env_look_preflight.py`（色調と細部の差）。この判定にはまだ入れていない | 別の道具であり |
| 一様さ | 雲の流れが一様に見える（11-22） | 流れの向き・速さのばらつき | まだ無い |

「まだ無い」の行は、次に本人の同じ種類の指摘が来る前に測り方を足す候補。Player の撮影が要るもの（草・光・影）は、通し試験（`RegionExplorationSmoke`）の固定視点の撮影を足して、この判定にかける。

## 最初の判定（2026-12-20、seed 9、探索版の設定、commit 0e3c598）

20基準のうち fail 12・warn 4・pass 4、検査の穴 0（本人の5つの指摘はどれも fail で捉えられた）。

- 地面の色の四角い継ぎはぎ: 街の無い31/43地点で直線の切れ目（自然な模様の1.2倍に対して最大16倍）。
- 山肌の格子の折れ目: 起伏のある23地点すべてで、250 m 格子の線の上に曲率が2.4倍（中央値）集まる。
- 細部の起伏: 23地点中19地点で、10〜30 m の起伏が自然のなめらかな地形の半分ほど（中央値0.53）。
- 近景と中景の境: 最大9.4 m の段、地面の色の差は最大20（0〜255）。
- 作り込みの効く陸: 30.9%（ツンドラ・タイガ・森林の受け持ちパッケージが探索の世界に入っていない）。
- モデル: 目録の寸法と2倍以上違うもの19件、LOD で大きさが26%以上変わるもの3件、種類の中で10倍以上粗い・細かいもの10件。
- 合格: チャンクの辺の高さ（近景・中景とも差0）、UV、生態の層の定義（陸の98%）。

数値の詳細は `BOARD.md` と判定の出力（`report.md`・`fix-cards/`）。
