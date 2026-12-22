# Ecosystem Generation 仕様書

- **最終更新日時**: 2026-12-13
- **ステータス**: SP-011 植生共通基盤・重点開発中（地域マップは §7 以降）
- **旧構想**: §1〜6 は WorldGenRecipe 側の案。工数・前提は地域マップに適用しない。
- **前提**: Phase C 完了
- **素材・レシピ・使用規則**: [DS-011 10節](ENVIRONMENT_PROPS_CATALOG_SPEC.md)（2026-12-22 本人承認）。V-013・018 は VPR-007、V-025・040・041 は VPR-011・012 で進める

---

## 1. 目的

バイオーム・気候データに基づき、植生・樹木を生態学的に妥当な密度・分布で自動配置する。
既存の DetailGenerator / TreeGenerator を BiomePreset / ClimateData と連携させ、
WorldGenRecipe パイプラインに統合する。

---

## 2. 既存インフラ

| コンポーネント | 状態 | 役割 |
|--------------|------|------|
| BiomePreset | 動作中 | moisture, temperature, fertility, rockiness (0-1) |
| BiomeTypes | 動作中 | 6種 (Grassland/Forest/Desert/Mountain/Polar/Coastal) |
| ClimateData | 動作中 | 温度/湿度/風/季節/海洋距離 |
| DetailGenerator | 動作中 | 高さ/傾斜フィルタで草を配置 |
| TreeGenerator | 動作中 | グリッド+ジッターで樹木配置、高さ/傾斜フィルタ |
| IDensityField | 動作中 | Sample(Vector3) → float インターフェース |
| FieldLayerType | 動作中 | Heightmap/NoiseDensity/Cave/SDF (4種) |
| CompositeDensityField | 動作中 | IDensityField のブール合成 |
| WorldGenRecipe | 動作中 | ScriptableObject、レイヤー駆動生成 |

---

## 3. アーキテクチャ

```
WorldGenRecipe
  └─ FieldLayer (type: Ecosystem)
       └─ EcosystemDensityField : IDensityField
            ├─ BiomePreset (moisture/fertility → 密度)
            ├─ ClimateData (温度/降水量 → 種類選択)
            └─ TerrainData (高さ/傾斜 → 配置制約)
                    |
                    v
            DetailGenerator / TreeGenerator
            (密度値に基づく配置)
```

---

## 4. フェーズ分割

### Phase E1: BiomePreset 連携 (4h)
- TreeGenerator に BiomePreset 参照を追加
- バイオーム別パラメータ:
  - treeDensity: fertility * moisture → 0~1
  - treeTypes: BiomeType に応じたプリファブリスト
  - maxSlope: バイオーム別 (Forest=30, Mountain=45 等)
- DetailGenerator に humidity フィルタ追加
  - grassDensity *= moisture (乾燥地帯で草を減少)

### Phase E2: IDensityField 統合 (6h)
- FieldLayerType に `Ecosystem` を追加
- EcosystemDensityField クラス作成:
  ```csharp
  public class EcosystemDensityField : IDensityField
  {
      BiomePreset biome;
      ClimateData climate;

      public float Sample(Vector3 pos)
      {
          float base = biome.fertility * biome.moisture;
          float tempFactor = Mathf.InverseLerp(-10, 30, climate.temperature);
          return base * tempFactor;
      }
  }
  ```
- FieldEngineManager.CreateLayerField() の switch に追加

### Phase E3: 種類選択ロジック (4h)
- VegetationProfile ScriptableObject:
  - List<VegetationEntry> entries (プリファブ + 温度範囲 + 湿度範囲 + 密度係数)
- BiomeType → デフォルト VegetationProfile マッピング
- TreeGenerator / DetailGenerator が VegetationProfile を参照

### Phase E4: 季節変動 (4h, オプション)
- SeasonalData → 密度係数 (春1.0 / 夏1.2 / 秋0.8 / 冬0.3)
- 落葉表現: 冬に DetailGenerator 密度 → 0
- Climate Visual Integration (別仕様) との連携

---

## 5. リスク

- DetailGenerator / TreeGenerator はランタイム生成時に呼ばれるため、パフォーマンス影響あり
  - 対策: EcosystemDensityField の Sample() を軽量に保つ (三角関数回避)
- BiomePreset のパラメータ範囲 (0-1) と ClimateData の範囲 (-50~50等) の正規化が必要
- VegetationProfile の適切なデフォルト値はアーティスト判断が必要

---

## 6. 完了条件

- [ ] Phase E1: Forest バイオームで樹木が密に、Desert で疎に配置されること
- [ ] Phase E2: WorldGenRecipe に Ecosystem レイヤーが追加・動作すること
- [ ] Phase E3: 温度/湿度に応じて異なる植生プリファブが選択されること


## 7. 植生共通基盤と夏の混生草原

SP-021 と並行する独立ライン。植生担当が生成・素材・描画・状態の保存を持ち、全体統括が地表・水・気象・建築・音・探索との境界と共有枠を調整する。Work Hub は vegetation / landing-meadow。過去の AlpineRiverReach Hybrid、11月の草原、別ブランチの同番号の課題と区別する。

- 目標は本人指示と既存の参考画像・完成想定図に沿う AAA 相当の写実。特定作品は技術参考に限る。足りない画角は実写・生成画像で補い、出典、生成条件、本人採択の有無を分ける。既製品・実写・独自制作・手続き生成を品質、利用条件、導入費、総工数で比較する。購入、方向・範囲変更、最終採択は本人判断。
- G0 植物単体 → G1 5 m → G2 30 m → G3 150 m → G4 本編 → G5 複数地域。G0 から俯瞰の研究を並行する。各段の最高品質版と条件を保存し、負荷を記録しつつ景観確立後に最適化する。
- GrasslandLanding、seed 8、地図 (37.55,57.86)。同じ地表・光・露出・風位相・姿勢で比較する。ground-38 は同じ板の列が画面幅の半分に及ばず、overview-38 下半分に鱗がなく、稜線に鋸歯がないこと。足首丈、膝丈、疎らな穂、遠景の緑約7割・枯れ色2〜3割を保つ。生成比率と画面の見えを分ける。風3コマと通常ダイブから歩行・旋回までの連続映像、別視点でも同じ群落を追う。
- 「そもそも板ポリになっていて上から見たときにまだら模様が目立つ」を継続追跡。画素差や変更保持だけで解消扱いにしない。制作と独立評価を分け、同じ指摘が比較可能な2巡で未達なら同方式の微調整を止めて構造から変更する。証拠不足は取得経路を直す。未達や誤承認、既出資料を本人に再提示しない。
- 制作原本とは別に Ultra / High / Medium / Low。RTX 4060 Ti 8 GB、High・1080p・60 fps が本編目標。草は着地から2秒以内、着地直後2秒間の最大フレーム33 ms以下。GPU増分は別計測し予算を決める。visual の時間は採用せず strict の他プロセス GPU 1%以下で Editor と Windows Player を分ける。
- 基本植生は seed と環境から再生し、描画品質と独立した状態を持つ。踏圧、伐採、成長等は変化した範囲と時刻のみ保存し、再訪時に経過時間で復元する。風・瞬間接触は保存しない。永続化の設計は初期から、保存形式の導入は互換性確認後。

## 8. 開発タスク

各行は担当・先行条件・完了を示す。進行状況は [環境台帳](environment-readiness.json)、再開先は [現在地](../runtime-state.md)、候補ごとの判定は package-review.json に置く。担当は未達原因を修正し、独立評価者が同条件で再確認する。

| ID | 工程・担当 | 先行条件 | 作業と完了条件 |
|---|---|---|---|
| V-001 | 0 検収 | 開始 | 現行差分と旧候補の所有範囲を特定 |
| V-002 | 0 検収 | 開始 | 誤承認・旧形式への退避を回帰試験で拒否 |
| V-003 | 0 検収 | 開始 | Work Hubと検査・返却の未達理由を一致させる |
| V-004 | 0 検収 | 開始 | 制作者自身の独立判定を拒否 |
| V-005 | 0 検収 | 開始 | 姿勢と風位相を固定して画像と動画を再取得 |
| V-006 | 0 検収 | 開始 | 着地・CPU・GPUを分離して取得 |
| V-007 | 1 研究 | 開始 | 既存画像と不足画角を一覧化 |
| V-008 | 1 研究 | 開始 | 実写で植物種と地際を確認 |
| V-009 | 1 研究 | 開始 | 描画方式と制約を比較 |
| V-010 | 1 研究 | 開始 | 既製素材の品質・費用・利用条件を比較 |
| V-011 | 1 研究 | 開始 | 板・平坦化・横段を層別に切り分ける |
| V-012 | 1 研究 | 開始 | 距離別の維持条件と反証手順を固定 |
| V-013 | 2 素材 | 007・008 | 混生する種と割合の原案を作る |
| V-014 | 2 素材 | 007・008 | 近接で葉の湾曲と茎を確認 |
| V-015 | 2 素材 | 007・008 | 穂・花・種子の形を識別可能にする |
| V-016 | 2 素材 | 007・008 | 枯れ草と倒伏草を緑に混ぜる |
| V-017 | 2 素材 | 007・008 | 表裏・透過光を逆光と順光で比較 |
| V-018 | 2 素材 | 007・008 | 株の反復を個体差で抑える |
| V-019 | 2 素材 | 014〜018 | G0の拡大画像を独立評価。葉鞘の端・穎の反復・表裏差を実写と照合（[初回判定](<D:/AI-Runs/VastCore/vegetation-g0/judge-verified.json>)） |
| V-020 | 3 生成 | 001 | RegionBiomeEcology・RegionEcologyScatter・RegionMeadowBladesの再利用範囲を特定 |
| V-021 | 3 生成 | 001 | 草・花・低木・樹木の共通属性を定義 |
| V-022 | 3 生成 | 001 | 個体・株・群落の責務を分離 |
| V-023 | 3 生成 | 001 | 傾斜・水分等の入力を接続 |
| V-024 | 3 生成 | 001 | 同seed再生成で配置が一致 |
| V-025 | 3 生成 | 024 | 遠近で共通の根元と群落分布を保持 |
| V-026 | 3 生成 | 001 | 種・密度・高さ・LODを個別表示 |
| V-027 | 4 景観 | 019・025 | G1で寝葉・土・根元を接続 |
| V-028 | 4 景観 | 019・025 | 生育条件に沿った混生を生成 |
| V-029 | 4 景観 | 019・025 | 三段の草丈と緑・枯れ色の分布を維持 |
| V-030 | 4 景観 | 019・025 | 小道の二本線と岩際の浮きを解消 |
| V-031 | 5 描画 | 027 | 順光・逆光・曇天で質感を確認 |
| V-032 | 5 描画 | 027 | 自己遮蔽と根元の接触影を確認 |
| V-033 | 5 描画 | 027 | 斜面を伝わる風を連続撮影 |
| V-034 | 5 描画 | 027 | 草丈・硬さに応じた応答を確認 |
| V-035 | 6 景観・評価 | 030・034 | G2とG3で参考画像との差を解消 |
| V-036 | 6 景観・評価 | 035 | 独立評価で必須欠陥と群落断絶の解消を確認 |
| V-037 | 6 景観・評価 | 036 | 原本・視点・描画設定を再現可能に保存 |
| V-038 | 7 性能 | 037 | GPU描画方式を同画面で比較 |
| V-039 | 7 性能 | 037 | カリング時の可視欠落がない |
| V-040 | 7 性能 | 037 | 投影サイズごとのLODを検証 |
| V-041 | 7 性能 | 037 | 遠景で色と起伏を維持 |
| V-042 | 7 性能 | 037 | 旧42〜49m帯と新境界を往復し量感を確認 |
| V-043 | 7 性能 | 037 | 移動時のタイル欠落を解消 |
| V-044 | 7 性能 | 037 | CPU・GPU・VRAMの負荷をプリセット別に計測 |
| V-045 | 8 本編 | 044 | G4通常入口で同じ植生を表示 |
| V-046 | 8 本編 | 045 | 着地2秒・最大33msと欠落時の失敗を確認 |
| V-047 | 8 本編 | 045 | 歩行・旋回・再接近で破綻なし |
| V-048 | 8 本編 | 045 | Windows PlayerでHighの60fpsを検証 |
| V-049 | 8 本編 | 046〜048 | 原本との劣化を独立評価 |
| V-050 | 9 接触 | 049・061 | 接触方向に草を曲げる |
| V-051 | 9 接触 | 049・061 | 草種別に倒伏から回復 |
| V-052 | 9 接触 | 051・063 | 踏み跡を再訪時に復元 |
| V-053 | 10 気象 | 049 | 雨天の濡れと乾燥を確認 |
| V-054 | 10 気象 | 049 | 気象の風向・風速に追従 |
| V-055 | 11 生態 | 052・054 | 季節ごとに発芽・開花・枯れを表現 |
| V-056 | 11 生態 | 055・063 | 経過時間で成長段階を復元 |
| V-057 | 11 生態 | 052・054 | 日照・水分・地質による分布を検証 |
| V-058 | 12 展開 | 057 | G5林床と低木で共通処理を再利用 |
| V-059 | 12 展開 | 057 | 河畔と湿地で水分条件を検証 |
| V-060 | 12 展開 | 058・059 | 地域境界と既存景観の回帰を確認 |
| V-061 | 横断 保存 | 022から設計 | 地域再生成で個体識別が一致 |
| V-062 | 横断 保存 | 061 | 変更範囲だけを保存 |
| V-063 | 横断 保存 | 062 | 再訪時に経過時間を適用 |
| V-064 | 横断 保存 | 062 | 周辺地域の差分だけを取得 |
| V-065 | 横断 保存 | 062 | 生成版更新時に旧保存を復元 |
| V-066 | 横断 保存 | 062・044 | プリセット変更で状態が不変 |
| V-067 | 横断 保存 | 063〜066 | 長期運用時の容量と破損耐性を検証 |
