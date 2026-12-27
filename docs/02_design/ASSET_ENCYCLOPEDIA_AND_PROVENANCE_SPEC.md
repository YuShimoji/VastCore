# 全アセット図鑑・多様化展開・メタレビュー・提案経緯データ化仕様（DS-019）

- **作成日**: 2026-12-27
- **ステータス**: active（全アセット横断の図鑑・展開・メタレビュー・経緯データ化正本）
- **上位仕様**: [SSOT_WORLD.md](../SSOT_WORLD.md) / [INVARIANTS.md](../INVARIANTS.md)
- **機械可読データ**: [asset-encyclopedia.json](asset-encyclopedia.json) / [proposal-provenance.schema.json](proposal-provenance.schema.json)
- **実行ツール**: [check_proposal_provenance.py](../../scripts/check_proposal_provenance.py) / [catalog_expand.py](../../scripts/catalog_expand.py) / [catalog_metareview.py](../../scripts/catalog_metareview.py)
- **関連仕様**: [DS-011 Props カタログ](ENVIRONMENT_PROPS_CATALOG_SPEC.md) / [DS-015 制作パイプライン](ENVIRONMENT_PRODUCTION_PIPELINE.md) / [DS-016 3D空間表現技術](SPATIAL_RENDERING_TECH_SPEC.md) / [DS-017 地表被覆](TERRAIN_SURFACE_COVER_DESIGN.md) / [DS-018 自動判定](PROP_AUTO_GATE_SPEC.md) / [DS-020 画面系統とUI理論](SCREEN_LINEAGE_AND_UI_THEORY_SPEC.md)

---

## 1. 目的と解決する構造課題

従来の目録・提案運用には次の4つの欠陥があった。

1. **目録の平面化と偏り**: `environment-props-catalog.json` の `worldMatrix` 187行のうち89.3%（167/187）が `natural`、出典は79.1%（148/187行、延べ187件）が `en.wikipedia.org` を含み偏りが大きかった。UI・地形形態・建築類型・巨大構造物・移動体・気象・表面材質を横断する図鑑骨格が存在しなかった。
2. **系統的展開の欠落**: 枝葉化・異系統ミックス・状態変化・視点変更を規則的に生成して自律着手する仕組みがなかった。
3. **メタレビューの視野狭窄**: 品質基準の停滞は検知できても（`VC-017`）、目録そのものが扱えていない領域・出典集中・提案バッチの均質化を自動検出し、目録外探索（ランダムWeb調査・異分野移植など）を起動する回路がなかった。
4. **サイレント採用とモデル依存の混入**: 「どの理論・一次資料・決定で定め、どの既存前提を継承/棄却し、どの要素を生成モデルの既定値に委ねたか」がデータ化されていなかった。その結果、UI提案12案中11案がプログラマ暫定配色（暗色スレート `#141920`＋琥珀色 `#E8AA46`）と英語 `//` 定型句・架空英語地名へ収束した。

本書はこれら4点を、**10大系統の図鑑正本・Zwicky 形態素展開・メタレビュー7手法・提案経緯スキーマと機械検証ゲート**で置き換える。

---

## 2. 全アセット10大系統（Lineages）

既存正本（`environment-props-catalog.json`, `environment-readiness.json`, `DS-016`, `SP-022`, `DS-020`）の内容は複製せず、ID 参照で接続する。

| 系統ID | 名称 | 英語名 | 主な対象範囲 | 接続先の既存正本 |
|---|---|---|---|---|
| `TER` | 地形・地質構造 | Landforms & Geology | 露岩・峡谷・段丘・カルスト・柱状節理・氷河谷・扇状地・海食崖 | `DS-017`, `TerrainProbes.cs`, `RegionGenerator` |
| `ECO` | 生態・植生・地被 | Biomes & Flora | 草原・温帯林・針葉樹林・密林・湿地・砂丘・高山・林床遷移 | `SP-011`, `DS-011 worldMatrix`, `Assets/Art/PropRecipes/` |
| `WAT` | 水圏・水際・気象 | Hydrology & Atmosphere | 礫州・入江・塩原・潮間帯・滝・積乱雲・層雲・谷霧・豪雨 | `DS-013`, `CLIMATE_VISUAL_INTEGRATION_SPEC.md` |
| `ARC` | 建築・集落・都市 | Architecture & Urban | 農家・石造村道・舟屋・地方都市街区・中層棟・産業棟・内部空間 | `SP-019`, `ModernCity/`, `build_house.py`, `build_midrise.py` |
| `INF` | インフラ・交通・産業 | Infrastructure & Industry | 高速道路・一般幹線・排水吐口・街路・斜張橋・港湾岸壁・鉱山遺構 | `DS-011 §6.1-6.2`, `RoadDrainage`, `UrbanIndustrialYard` |
| `MEG` | 巨大構造物・遺構 | Megastructures & Landmarks | 水道橋・階段井戸・水没塔・山頂記念碑・地中光庭・凍土貯蔵庫 | `SSOT_WORLD §1`, `SP-021 段5`, `LOC-001〜010`, `VCL-001〜010` |
| `PRP` | 環境小道具・生活痕 | Props, Clutter & Debris | 容器・瓦礫・構造片・野営具・探索標・街路家具（7ドメイン75件） | `DS-011` (`environment-props-catalog.json`) |
| `MOB` | 移動体・拠点・ロボ | Vehicles, Airship & Robots | コンテナ飛空艇・偵察ドローン・探索バギー・巡回ロボット4種・駐車車両 | `SP-022` (`AirshipBuilder`, `ShipRobots`, `DroneController`) |
| `MAT` | 表面材質・空間表現 | Materials & Rendering | フルPBR・Biplanar・HeightBlend・POM・DBufferデカール・濡れ・室内窓・TrimSheet | `DS-012`, `DS-016`, `texture-rules.json` |
| `SCR` | 画面・UI・情報設計 | Screen Lineages & UI | 2D探索地図・3D地上/ドローン・タイトル・飛空艇船内・設定/図鑑（8系統） | `DS-020`, `RegionExplorer.cs`, `VoyageScreens.cs` |

### 2.1 Zwicky 形態素記述子（Morphological Descriptor）

各系統は直交する形態素軸（`morphologicalAxes`）を持つ。全エントリは最低限次の構造で記録する。

- `morphology`: 形態原理・シルエット・構造文法
- `materiality`: 材質・表面物理・色域・光反射
- `scaleAndDistance`: 寸法帯・遠/中/近・画面占有率
- `context`: `climates` / `regions` / `eras` / `landUses`
- `functionalRole`: 探索・誘導・遮蔽・計測・操作・生活痕などの役割
- `references[]`: 一次資料URL・ドメイン・観測特徴（`wikipedia.org` 一辺倒を避ける）
- `repoStatus`: `implemented` / `prototyped` / `cataloged_only` / `unexplored_gap`
- `repoLinks[]`: 既存コード・仕様・カードへの相対リンク

### 2.2 Cross-Consistency Assessment（CCA 整合フィルタ）

展開時の組み合わせ爆発と物理・仕様矛盾を防ぐため、`asset-encyclopedia.json` の `ccaRules[]` に排他規則を置く。

- 例: `climate=polar_ice` × `ecology=tropical_mangrove` を除外
- 例: `diegesisMode=diegetic` × `surfaceGrammar=floating_glass_card` を除外
- 例: `era=uninhabited_wilderness` × `landUse=dense_urban_core` を除外
- 例: `copyLanguage=en_only` × `targetLineage=SCR`（VastCoreは日本語UI）を除外

---

## 3. 多様化展開エンジン（6演算子）と自動着手

`scripts/catalog_expand.py` は `asset-encyclopedia.json` から再現可能なシード付きで展開候補を生成し、すべて `proposal-provenance.schema.json` 準拠の JSON で出力する。

| 演算子ID | 名称 | 操作内容 | 例 |
|---|---|---|---|
| `BRANCH` | 枝葉 | 1エントリの特定軸（気候・工法・縮尺・構造型）を分岐 | `ARC` 住宅 → 急斜面石垣の段々集落 |
| `MIX` | 交配（Bisociation） | 異なる2系統または別枝の「主軸×副軸」を交差（CCA通過のみ） | `INF × ECO` 排水路を覆う湿生植生帯 / `SCR(L1) × SCR(L3)` 地図整飾×物理トグル |
| `MUTATE` | 変化 | 経年・放棄・転用・気象/季節・材質置換・要素削減を適用 | `MEG` 現役→半水没・苔被覆・構造欠落 |
| `VIEWPOINT` | 視点変更 | 高度（衛星/俯瞰/斜め/1.6m/接写）・空間（外観/閾値/内部/断面）・利用者ロールを変更 | `INF` 斜張橋 → 橋脚直下の見上げ視点 |
| `INVERT` | 前提反転 | 現行バッチの支配前提（暗色・角丸・対称・高密度等）を意図的に反転 | `SCR` 暗色ガラスカード → 明色紙面・枠線ゼロ |
| `SERENDIPITY` | 目録外起点 | メタレビューが生成した外部種（ランダムWeb・異分野移植・反例）から新規候補を起票 | 公開アーカイブで抽出した未登録構造形態 |

### 3.1 かんばん自動起票の境界契約（`AGENTS.md`・2026-12-21 / 12-25 準拠）

1. **ゲート通過が前提**: `catalog_expand.py --apply-board` は内部で `check_proposal_provenance.py --batch-diversity` を先に実行する。FAIL なら1件も起票しない。
2. **バッチ上限**: 1回の自動起票は最大 **6件**（`--max-cards 6`）。
3. **モデル非名指し**: 起票コマンドは `--for-agent claude,codex,antigravity,haiku --review peer` とし、`--kind` と `--prefer` は付けない。
4. **承認待ちへの分離**: 外部アセットの新規取得・有料ツール導入・既存仕様/完成条件/優先順の変更を伴う候補は `approvalRequired: true` とし、`pending-approval.json` へ隔離して自動起票しない。

---

## 4. メタレビューと目録外探索7手法

`scripts/catalog_metareview.py` は既存目録・準備度台帳・提案バッチを横断監査し、次を数値化して `report.md` / `audit.json` / `discovery-seeds.json` を出力する。

- **系統網羅率**: 10系統ごとの `implemented` / `prototyped` / `cataloged_only` / `unexplored_gap` 件数
- **出典ドメイン多様性**: シャノンエントロピー（bit）と最頻ドメイン占有率（`worldMatrix` の `en.wikipedia.org` 79.1%行出現・延べ187件などを自動検出）
- **土地利用・気候・時代・地域偏り**: `worldMatrix` の `natural` 89% 集中や非西洋/非自然の空白を自動検出
- **提案バッチの視覚・構造収束**: 色極性・アクセント色・表面文法・レイアウト型の偏りを自動検出

### 4.1 7種の目録外・多様視点探索手法

| 手法ID | 概要 | 具体的な実行源・例 |
|---|---|---|
| `WEB-RAND-ARCHIVE` | 公開アーカイブからのシード付きランダム抽出 | Wikimedia Commons `Special:RandomInCategory` / David Rumsey Map Collection / NDL デジタルコレクション / Smithsonian Open Access / 国土地理院地図記号 |
| `RAND-COORD-EO` | 未網羅のケッペン気候帯・地形帯のランダム座標観測 | 乾燥ステップ・熱帯高地・極地海岸・河口三角州・カルスト台地の緯度経度層化抽出 |
| `DISCIPLINE-PORT` | ゲームUI/3D以外の専門領域から構造文法を移植 | 海図・航空計器・鉄道サイン/ダイヤ・建築図面・博物図譜・計測機器・工業製品パネル |
| `OBLIQUE-DISRUPT` | 既存バッチ共通項を強制禁止する制約カード | 「枠線と角丸を使わず階層化」「無彩色＋機能色1色」「視界92%以上無遮蔽」 |
| `COUNTER-EXAMPLE` | 極端条件・失敗条件から現行設計を壊す反例探索 | 雪原白飛び・砂漠逆光・長文日本語地名・色覚多様性・モノクロ視認 |
| `CULTURAL-ERA-SWEEP` | 欧米現代偏重を崩す地域・時代・書記体系の走査 | 和欧混植・JIS Z 8210・国土地理院整飾・非西洋集落形態・歴史的土木技法 |
| `NEGATIVE-SPACE-SUBTRACT` | 要素を1つずつ削除して冗長構造を抽出する引き算監査 | パネル外枠・背景ぼかし・二重ラベル・装飾セパレータの削減検証 |

---

## 5. 提案経緯データ化契約（`proposal-provenance.schema.json`）

すべての新規提案（アセット・ロケーション・画面/UI・展開カード）は、自然文だけでなく機械可読な経緯 JSON を添付する。

| 必須節 | 必須内容 | 検出・防止する欠陥 |
|---|---|---|
| `origin` | `method`, `trigger`, `operatorChain[]`, `seed`, `searchQueries[]` | 「なぜ今これを出したか」の出所不明化 |
| `evidenceTrace[]` | `url`, `title`, `domain`, `sourceKind`, `fetchedAt`, `observedTraits[]`, `appliedTraits[]`, `excludedTraits[]` | 参照未読・Wikipedia偏重・意匠の無断丸写し |
| `decisionDecomposition.explicitInputs[]` | 各設計軸の値と `decidedBy`（`user_decision` / `theory_derived` / `operator_generated` / `repo_ground_truth` / `agent_hypothesis`）＋ `basis` | 誰/何の理論で決めたかの曖昧化 |
| `decisionDecomposition.inheritedConstraints[]` | 継承した既存制約・出典・決定日・強度（`hard_invariant` / `revisable_precedent`） | 暫定実装のサイレントな確定化 |
| `decisionDecomposition.rejectedDefaults[]` | 明示的に捨てた既存既定・AI手抜きと理由 | 過去の手抜きの無意識な再利用 |
| `decisionDecomposition.modelDependentFills[]` | データ・仕様で固定せず生成モデルに委ねた軸・影響度（`none`〜`high`）・緩和策 | サイレントなモデル依存混入 |
| `visualTokens`（`SCR` 必須） | 色極性・面色・強調色・書記体系・表面文法・レイアウト型・ダイエジェシス・言語・実コピー例 | 名目だけの別案・英語定型句・暫定配色漏れ |
| `critiqueHistory[]` | 各巡で検出した手抜き・再構築内容・差分要約 | 批判的分析の欠落・1発提出 |

### 5.1 機械検証ゲート（`scripts/check_proposal_provenance.py`）

- `SILENT_DEFAULT_LEAK`: 正当化理由なく旧暫定配色（`#141920`, `#0a0d12`, `#e8aa46`, `#4aded2`）を流用したら `ERROR`
- `AI_CLICHE_COPY`: 英語の `//` 軍事風定型ヘッダやAI頻出架空地名（`Aethelgard`, `Vespera`, `Kestrel`, `Aurelia`, `Port Veyra` 等）を検出したら `ERROR`
- `MISSING_JP_COPY`: `SCR` 系統で日本語UIコピーが0件なら `ERROR`
- `UNCONTROLLED_MODEL_FILL`: `impact=high` の緩和策なし、または `prototype`/`screen_system` で構造中核軸（`layout`/`color`/`typography`/`widget_geometry`/`grid`/`structure`）が `medium`/`high` のモデル依存なら `ERROR`
- `BATCH_HOMOGENEITY`（`--batch-diversity`）: 3案以上のバッチで同一 `(colorPolarity, primaryAccent, surfaceGrammar)` または同一 `layoutArchetype` が 50% を超えたら `ERROR`
- `SOURCE_MONOCULTURE` / `SOURCE_CONCENTRATION`: 4案以上で単一ドメイン100%なら `ERROR`、70%超なら `WARN`

```powershell
# 単体・回帰テスト（旧12案相当の均質バッチが確実にFAILすることを含む）
python -m unittest discover -s scripts -p "test_catalog_*.py" -v

# 提案バッチの経緯・均質性検査
python scripts/check_proposal_provenance.py D:\AI-Runs\VastCore\<batch> --batch-diversity

# メタレビュー監査と7手法の外部探索シード生成
python scripts/catalog_metareview.py --audit --out D:\AI-Runs\VastCore\catalog-metareview\latest

# 図鑑からの多様化展開（ドライラン / かんばん起票上限6件）
python scripts/catalog_expand.py --lineage ALL --operators BRANCH,MIX,MUTATE,VIEWPOINT,INVERT,SERENDIPITY --seed 20261227 --count 6 --emit-board-commands
```
