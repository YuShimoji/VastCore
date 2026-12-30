# VastCore Runtime State

Last Updated: 2026-12-30

## Current Position

| Field | Value |
|---|---|
| Project | VastCore Terrain Engine |
| Branch | `codex/vc-development-readiness-20260711` |
| Integrated baseline | 湖と平野の筋 `9e825c5` と3D砂岩 `a7907cb` を統合。探索画面の拡大 `63e0fc9`、写真の縮尺の細部 `b8795a6`、現代試作 `439a92b`。以前の版は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md) |
| Active outcome | SP-021 現代試作。2都市・都市間幹線・空港・郊外を同じ座標で広域と拡大に描く。×4 で地形、×128〜512（1画素3 m未満）で敷地・屋根・屋上設備・樹木・車・車線・影を描く。[道路パッケージ](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#61-平野田園の高速道路と一般幹線)は3プリセットと幹線から敷地への入口を持つ。路肩の短草・礫と舗装際を2 seedで確認（通常生成・接地・負荷）。 |
| Active artifact | `docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` |
| Next mission | 地表の作り直し（2026-12-23 本人依頼）。岩盤・土の厚さ・土砂・露出を1つの場にし、形・絵・岩・植生が全部それを読む形へ変える。設計は [DS-017 7節](02_design/TERRAIN_SURFACE_COVER_DESIGN.md)、作業は [VGS-001〜021](../board/cards/VGS-001.md)。最初の場所は seed 49 の草原と岩の斜面（X30.2 Y77.5）で、その自動判定（VGS-014、[DS-018](02_design/PROP_AUTO_GATE_SPEC.md)）が通るまで他のバイオームと名所 LOC-003〜010 へ広げない。段9 の素材（[SP-021 4.2節](02_design/REGION_MAP_EXPLORATION_SPEC.md#42-段9-の工程素材が先)、[台帳](02_design/environment-readiness.json) の RES-009）は並行できる分だけ続ける。 |
| Current bottleneck | 地表。鋭さと斜面の被覆は測った23地点すべて不合格、作り込みが効く面積は 0（[盤](quality/BOARD.md)、seed 9）。以前の 0.309 は組み込んだだけの面積で、部品の合否を見ていなかった（2026-12-30 に数え方を修正）。草原は中・遠景の草が幅広の板に見える（C-20261230-1、[VPR-011](../board/cards/VPR-011.md)）。草原の絵と散布がチャンク単位で切り替わる。[VGS-006](../board/cards/VGS-006.md) は岩の4判定を露出に統一（既定は切）。畑の外周も8 m先の岩盤を参照し、seed 39 の四辺30,840点で隣接地形と一致。ほかに、街の個別美術は本人確認待ち、地域の規模と平野の筋は未決（SP-021 9節）、巨大構造物は形の画像の道具待ち（`01M821KYJMRRFKP1VY1F6Q1HS2`）。 |
| Change relation | 訂正（2026-11-24、本人「今現在のこのプロジェクトで間違った方向に進みつつあるので訂正してほしいです。」。本人が選んだ訂正は作業対象と進め方の2つ）。同日の差し戻し3件・動きの回答・段6の「保留」と所見「色々ゲーム部分を勝手に決めすぎ」も同じ向き。2026-11-22 の依頼「複数のタスクの軸が考えられるため整理して、そのまま可能なら開発を継続」で開発担当が作った軸 A〜H の順（SP-021 4.1節）は、次の作業の順として使わない |

目的は [SSOT_WORLD](SSOT_WORLD.md) 1節と1.1節。目標アンカー：

- 開発目標：seedから地域一帯の詳細な鳥瞰図を自動で作り、その上にポイントクリック的な宝探しの探索ゲームを載せられる。
- 今回の増分：現代の土地利用を地形に重ね、鳥瞰図で2都市と幹線と空港を見分け、拡大して街区・道路・施設の接続を確かめられる。さらに寄ると、建物・屋根・樹木・車が航空写真の縮尺で見える（探索画面では ×128 以上）。
- 現在のボトルネック：上の表の Current bottleneck。

全体工程（段1〜6）と現在地の表は [SP-021](02_design/REGION_MAP_EXPLORATION_SPEC.md) 4節が持つ。SP-017 / SP-020（Arch・Prefab Stamp・DualGridの経路）は未実施のまま保留で、2026-11-21再開準備時の状態本文は [再開履歴](restart/VC_RESTART_20261101_HISTORY.md) の「2026-11-21 thank版（SP-017再開準備）」へ原文のまま移した。`af36a0e` の当時の確認（EditMode 603/603・PlayMode 9/9、修正版の通常GUI往復は未実施、そのコードは以後変えていない）も同じ節。

## 作業ツリーと端末の現物（2026-11-22 thank観測）

- SP-021：`Assets/Scripts/RegionMap/`（Core・View・Editor、asmdef 2件）、`Assets/Scenes/RegionExplorer.unity`、`Assets/Tests/EditMode/RegionMapTests.cs`、`tools/RegionMapPreview/`、`scripts/region-map.ps1`。Core に拡大地形・構造物の形の案・命名がある。
- 砂岩の台地の骨格・転石・固定視点は `48974a3`、表面材質は `ddb06ac`、植生は `0f70616`。通常シーンの崖下のアルコーブは `RegionMesaAlcove` が地層の境目を選び、`RegionAlcoveView` が局所の体積・崩落岩・しみ出しの緑・追加視点を組み込む。軸 G の旧記録は履歴の「2026-11-25 3D化の見え方の第1区切り」。
- DS-011 Props（2026-11-27）：`Core/RegionJson.cs`・`RegionPropCatalog.cs`・`RegionPropPlacement.cs`・`View/RegionPropView.cs`・`RegionPropCatalogTests.cs` で `environment-props-catalog.json`（7ドメイン・38原型・V1〜V7）の P0 代表6種を仮配置（既定 `RegionLookSpec.Props = false`）。実モデルの差し替えは `View/RegionPropAssets.cs`・`Editor/RegionPropAssetDatabase.cs`・`Resources/RegionMap3D/RegionProp.shader`・`RegionPropAssetsTests.cs`（`Assets/Art/Models/<Domain>/<CatalogId>/`、既定 `PropsRealAssets = false`、[DS-011 8節](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md)）。Poly Haven 2組は `Assets/Art/Textures/`。地上の割れ岩は再照明LOD。
- 砂岩の通い道は地域探索の左下から seed 8 の地上を開く。W/Sで歩き、Tabで従来の岩棚と新PBR候補を比較し、Escで地図へ戻る。[本編Playerの撮影・描画計測](<D:/AI-Runs/GameProjects/operations/wilderness-variations-20261126/structure/vastcore/urp/index.html#native>)。岩棚の初期表示は従来版。
- 未commitのまま保持するもの（前から同じ）：`.serena/project.yml`、`docs/04_reports/LEGACY_UI_MIGRATION_REPORT.md` の差分、untrackedの `Assets/Resources/Stamps/`（旧失敗候補）とそのmeta。どれも上書き・削除しない。PLANNER007 ではほかに Unity・IDE が自動で書いた3件（2026-11-29 確認）：`QualitySettings.asset`（Editor の品質 Mobile→PC と Unity 6000.3 の形式の更新）、`VastCore.slnx`（asmdef の一覧の再生成）、probuilder の `Settings.json`（改行だけ）。
- UnityバッチはHub必須（`No valid Unity Editor license found`、exit 198）。同じプロジェクトは起動中のEditorが占有する（`another Unity instance is running`）。写し `D:\vcv\VastCore` はAssets・Packages・ProjectSettings・scriptsとLibrary、git管理外。不要時は削除可。割れ岩計測の一時入力は写しのUnity終了後に復元。
- 残しているローカル限定の履歴（`master`、`feature/mcp-verification`、stash 2件）とworktree `.codex-tmp/cloud-codex-20261011/VastCore` は再開準備時のまま。砂岩の照明・雲・探索の独立比較は [mesa-lighting-comparison](https://github.com/YuShimoji/VastCore/tree/mesa-lighting-comparison) の `edb73dce` に保存。

## Current Trust Assessment

- [現代の地上10景](../board/README.md#再現したいロケーション) は構想画の比較用。通常ダイブへの実装・本人採用は未了。
- [LOC-002 塩原](../board/cards/LOC-002.md) 2巡。粒径・遠景はTD-036へ。

- 12-17 Unity・seed 9：`FlowRouter` 並列化で生成5.64→4.03秒（各3回の中央値、標高・流量・流れ先一致）。拡大8場面は中間0.93秒・完成2.20秒、完成画像一致。連続操作も通過（SP-021 8節）。
- 人の痕跡12（独立部品・未採択）[玄関への近道](<D:/AI-Runs/VastCore/human-shortcut/r2/index.html>)。Unity 9条件×4構図を2巡。独立評価で裸土だけでも読め、裸土＋縁の摩耗が最も自然。斜めの均幅感と草株の反復が残る。次は地表・植生の分布改善、厳密枠で別計測。道路・玄関との合流は05・07確定後。


- [Rural Coastal・環境パッケージ10件・3トラック刷新・AlpineRiverReach・着地の負荷（2026-11-29〜12-02）](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-10-文書の容量のために正本から移した行原文のまま) は履歴へ原文のまま移動。

## Next Action

- **制作ループ（2026-12-30 本人依頼）**：着手列は10枚。先頭は [VPR-011](../board/cards/VPR-011.md)（草原の中・遠景）。回し方は [品質 README の「制作ループ」](quality/README.md#制作ループ)、前後の撮影は `scripts/visual-loop.ps1`。
- **地表の作り直し（2026-12-23）**：`recordinator board next` で取る。先頭は [VGS-001](../board/cards/VGS-001.md)（固定視点と「切断」の切り分け）・[VCQ-007](../board/cards/VCQ-007.md)（山の規模）。[VGS-002](../board/cards/VGS-002.md) は草原の絵・散布・岩の不一致を測定（[DS-017](02_design/TERRAIN_SURFACE_COVER_DESIGN.md#測り方品質の盤の基準と合格線)）。修正はVGS-003・004・006・010。VCQ-023・024 の試作は採らず、VGS-009・012 の後に測り直す。写真との差（VCQ-026〜031）は形の物差しとして使う。
- 探索 v1：K1・K2・K3・K6・K7 合格（fix12、12-20）。残りは[計画](haiku/EXPLORATION_PLAN.md)の表。
- 中間層の試作（VCQ-033、2026-12-21、既定オフ、2巡で停止）：250 m と 2 m の間に水の流れで谷を刻む約8 m の層を試した。細かい波打ちは消えたが、谷が格子の向きに揃う。見た目の採否は本人。測定値・使えない条件・再開手順は [DS-017 6節](02_design/TERRAIN_SURFACE_COVER_DESIGN.md)。
次の作業は SP-021 4節の工程表の不足から選ぶ。段9 は4.2節の順（素材→LOD・遠景→実行時の経路→接続→展開）で、部品の品質の天井を確かめる前に接続の巡を重ねない（2026-11-24 の訂正では段1・2・5。2026-11-25 以後の本人の依頼で段7〜10 が加わった）。本人の回答の「次に足したいもの」と表面の軸の受入を、工程表と照合せずに次の作業にしない。SP-017のArch往復検証も自動で次の作業にしない。

- 段9 の街の完成想定図は、本人が方向2（豪州・北米の地方都市）を選び（2026-11-29）、2D 街区を作り直して3視点で出し直した。街区は 201×101 m（NSW の町割り）で、用途（目抜き通り・店・大型店・工場・公園・学校・川沿いの林・住宅）を持つ。中景の建物は 3×3 チャンクで約3倍（三角形 9.5万→30万）。本人が受け入れた（2026-11-29）。[比較](<D:/AI-Runs/VastCore/stage9-town-round4/index.html>)・[参照](<D:/AI-Runs/VastCore/stage9-town-reference/index.html>)
- 段9 の街路 prop（2026-12-09、本人選択は方向3 混成、CC0 は形の参考だけ）：P1 表面・P2 prop 14種は `138bba33`、P3 の Core（`street-props.json` の規則で歩道上に配置、seed 9 で車道上0）は `beb09303`。View・結線・prefab 作成は Unity 枠待ちの [パッチ](<D:/AI-Runs/VastCore/stage9-street-props-p3/p3-view-editor.patch>)。次は枠で向き・接地・33 ms を確認→P4→P5。
- **props・植生の体系化（2026-12-22 本人承認）**：旧い板草を通常ダイブから外し、編集できるレシピと共通変形、全バイオームの props 表、素材の補給へ移す。規則と書式は [DS-011 10節](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#10-モデルの使用編集補給2026-12-22-本人承認)、作業は [VPR-001〜013](../board/cards/VPR-001.md)。通常ダイブの板草は0（旧表示は `-legacyGrassBoards true`）。草は150 mまでつながり、レシピの木2種・低木2種が出る（seed 38・49・39）。残り：011 の草花（株の無い隙間 `gapM` へ移した。2026-12-23 本人判定：進捗として合格、見た目は未採択で `candidate` のまま。見た目の最終判定は草・木・低木・地表が揃った草原全体で行う）、012 の厳密計測（003 を統合。GPU 待ち。Editor では着地後の33 ms は未達）・自動判定と区切り（[DS-018](02_design/PROP_AUTO_GATE_SPEC.md)）。
- 植生の基盤：[SP-011](02_design/ECOSYSTEM_GENERATION_SPEC.md)。[12-22 VCL-005](<D:/AI-Runs/VastCore/meadow-comparison/routes/index.html>) のD案（`fcd9c443`）を土台にする。麦畑・農道は既定オフのまま、統合美術は未採択。以前の経緯と残り（`UrbanMainStreet` 再撮影ほか）は[履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-22-文書の容量のために正本から移した行原文のまま)。
- **森と木（2026-12-23 本人承認）**：設計は [SP-011 9節](02_design/ECOSYSTEM_GENERATION_SPEC.md#9-森と木2026-12-23-本人承認)、作業は [VFR-001〜025](../board/cards/VFR-001.md)。実装は未着手。最初は 001（今の森の撮影）・003（測定）・008（高木）・010（林床）。3場面を1回ずつ作った後、VFR-017 で本人が順番を決め直す。
- 地表の第1段は完了（2026-12-12）。水際の濡れの帯は2巡で不合格、本人の判断待ち（[原文](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-21-文書の容量のために正本から移した行原文のまま)）。
- 段9-3は遠景LODの通常ダイブ検証。実測0回。12-14 の不成立は3つの原因が重なっていた。(1) 計測道具の `Get-Counter` が無効サンプルで例外を出し「GPU競合」と誤記録（道具と `unity-slot.ps1` を修正）。(2) `run-dive.ps1` が Player を `-WindowStyle Hidden` で起動しており、隠れたウィンドウは描画されないため草・GPU時間・着地の負荷が出ない（Normal に直し、GPU サンプル0の回は証拠にしない）。(3) 計測コードが `FindObjectsByType<LODGroup>` で木を探していたが、これは `HideFlags.DontSave` の街路樹を返さない（`Resources.FindObjectsOfTypeAll` に直した）。(3) のため12-14夜に写しから Player を作り直した（計測コード以外は12-03版と同じ。RegionMap DLL `b56898a5`、旧版は `player-dive-1203` に保存）。枠の外の確認で compare が住宅地2874本・中心街5627本で最後まで通った（性能値は不採用）。[確認](<D:/AI-Runs/VastCore/stage9-tree-lod/diag-1214-2205-rebuilt>)。`D:/AI-Runs/VastCore/strict-queue/run-strict-queue.ps1` が条件を待ち、段9-3→水W1→路面R1を自動で測る（段9-2店は開発版Playerが未ビルド）。合格線は着地33 ms・草2秒以内とLOD切替。[再開手順](<D:/AI-Runs/VastCore/stage9-tree-lod/resume.md>)
1. 写真の縮尺の細部は `dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --development-details --development-size 8,1,0.5 --development-at "110.8:202.5" --out <出力>` で出す（`--development-size` は窓の一辺 km の並び、`--development-at` は追加で切り出す位置 km を `x:y;x:y`）。探索画面で見るには `./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9` で開き、街の上でホイールを回して ×128 以上へ寄る（`-Mode explore` に付けると4か所を撮る）。
   - 現代試作は `./scripts/region-map.ps1 -Mode setup -Seed 9 -ModernDevelopment` または RegionMapPreview の `--seed 9 --development-details` で広域・拡大を出す。Unity は `Vastcore > Region Map > Export Modern Development PNG...` でも広域を書き出せる。開発担当はこの試作を基準に次段の配置と見え方を比較する。
2. 本人（段5）：巨大構造物の形の方向を決める4枚の画像のための、画像生成の道具の用意（記名ノート `01M826EJVYAQ286JCV61M303BM`）。使えたら開発担当が4枚を生成し、方向を選ぶ問いを1つ送る。地形つきの画像と形への起こし方は、方向が決まった後。それまで構造物の形は作らない（プリミティブからの案は不採用。承認済みの計画は [SP-021 履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md)）。
3. 開発担当（段1・SP-021 8節）：地域を広げる。seed 9 の現代試作で一辺256→384 km（250 m/セル）を単体生成し、探索地点は各18件、幹線・空港への道も生成。各1回で4.0→6.9秒。既定変更前に街・道路の配置と探索開始の待ち時間を比較し、タイル分割の要否を判断する。
   - 起動元（判断）：平野の筋を減らすしきい値 `RegionSpec.IncisionThreshold`（0／0.05／0.08／0.12、SP-021 8節・9節）。0.05 で seed 9 の都市が別の場所へ移り（Next Action 1 の `--development-at` も変わる）、0.08 以上では都市を置けない。決まるまで既定0。
4. 止めているもの（再開は本人の指示）：動き（軸 E）、音（軸 F）、サーチのゲーム性と遠征の規則（軸 H）、命名の響きと表示、段6。コード・確認ページ・回答の記録は残す。本人が挙げた直す点（波紋が距離に見える、矢印が答えの座標を指す、演出が機能に見える、発見物の分類を開発担当が決めた）は SP-021 4.1節と9節。命名の数えられる生成の欠陥は第3版で直した（2026-11-25、`1c69f16`。数は履歴）。
5. 進め方：問いは、答えで方式が分かれる時だけ送る（[INTERACTION_NOTES](INTERACTION_NOTES.md)、[INVARIANTS](INVARIANTS.md)）。本人が Unity Editor を開いている間は写し `D:\vcv\VastCore` で確かめて1回で戻し、写しの Unity が動いている間は写しの C# を編集しない。
6. 砂岩の3Dはアルコーブ・光と空気・表面の段3まで。晴れは Weather Maker、砂塵は自作。本人の選択は Linear・雲量上限0.8（形を優先）・夕方の雲は今の淡さ（2026-11-27、sky-trial m36）。空・雲・霞の作業は終了。終了後の追加は本人の選択「模様を2Dの風で流す」で、塊が2Dと同じ向き・速さで流れる（一周で戻さない。m43）。thank 端末にも Weather Maker を導入し、PC・Mobile の描画設定を維持した。探索から地上へ地点と雲の時刻を渡せる。個々の雲の輪郭の照合には差が残る。[通常の入口と確認結果](02_design/REGION_TERRAIN_LOOK_SPEC.md#scene-workflow)・[本人の選択](USER_REQUEST_LEDGER.md)。砂岩表面/崖/Props/地表被覆/水DS-013の旧記録は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-11-30-文書の容量のために-runtime-state-から移した行原文のまま) へ移した。
- [Voyage SP-022](02_design/VOYAGE_SPEC.md) とゲームプレイ総点検（2026-11-30〜12-01）の詳細は [履歴](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-10-文書の容量のために正本から移した行原文のまま) へ原文のまま移動。

- 水（2026-12-09 本人選択 W1）：厳格評価で、地域探索の3Dに海・湖・川の水面が無いこと（色分けのみ）を最重大とした。W1 は湖・川の水面をチャンクごとに作り、海をカメラ追従の同心リングで水平線まで覆う。合格線と評価は [DS-013 末尾](02_design/COASTAL_WATER_SPEC.md#2026-12-09-厳格評価とw1本流へ水を通す)。Hydrology Mission 03・04 と海岸 M05 は本人の美術採否待ちのまま。
- 都市の路面（2026-12-09 本人承認 R1）：街路を立体の道路にする R1 を実装した（`-regionStreets true`、既定は切）。評価・実装・残りは [DS-011 6.2節](02_design/ENVIRONMENT_PROPS_CATALOG_SPEC.md#62-都市の路面の厳格評価と-r12026-12-09)。残りは、空いた機械での着地の負荷の再計測（その後に既定を入れる）。既存の着地計測（`D:/AI-Runs/VastCore/street-r1/measure.ps1`、runner の `Measure-Street`）も Player を隠したウィンドウで起動しており、描画されていない疑いがある（12-14 に段9-3で判明。過去の `after-*`・`before-*` の多くが `grass -1`）。起動方法は 2026-12-16 に両方とも表示ウィンドウへ直した（直した後の計測はまだ0回。草が `-1` の回は証拠にしない）。
- 崖：r3・方式 A 試作は不合格。12-14 本人決定：合格線（11点、SP-021 5.5節）、素材は取得より生成（新規取得は事前相談）、DS-015 2.3・6節を書き換え（生成物は同じ視点の比較で本人合格まで比較試作）。方式 C 想定図 3巡目（AI-Runs cliff-overhaul/method-c）は11点中5点が見えず不合格（[VC-022](../board/cards/VC-022.md)）。5巡目は別の会話の判定で11点すべて見える（[VC-024](../board/cards/VC-024.md)、美術の採用は本人の判断待ち）。残り：Unity への移し方、方式 A のコードの扱い。[SP-021 5.5節](02_design/REGION_TERRAIN_LOOK_SPEC.md#55-2026-12-09-崖の厳格評価と案1)。
- 2D鳥瞰図の案Aは完了。都市の見分け・幹線の行き止まりは案B（未承認）。EditMode試験は2026-12-24 端末 J（Unity 6000.3.6f1）で通過：61/61（RegionMapTests 54・RegionDetailLayerTests 6・RegionForestMetricsTests 1、失敗0・スキップ0。VC-003、[原文](archive/REGION_MAP_EXPLORATION_HISTORY.md#2026-12-21-文書の容量のために正本から移した行原文のまま)）。
- 図案からの3D化（2026-12-30 本人依頼、[VIM-001](../board/cards/VIM-001.md)）：`tools/image_modeling/run.py` で機関棟・大水路・火口丘の3点を生成。実測は [台帳](02_design/environment-readiness.json) の building と TD-037。ゲームには未配置、見た目の採否は本人。
- **図鑑・経緯データ化・画面理論再構築（2026-12-27）**: [DS-019](02_design/ASSET_ENCYCLOPEDIA_AND_PROVENANCE_SPEC.md)（10大系統 [asset-encyclopedia.json](02_design/asset-encyclopedia.json)・6演算子＋CCA展開・メタレビュー7手法・[経緯スキーマ](02_design/proposal-provenance.schema.json)・検査 `check_proposal_provenance.py`）と [DS-020](02_design/SCREEN_LINEAGE_AND_UI_THEORY_SPEC.md)（Round 3: 5画面分離・2D地図9必須機能固定・12軸パラメータ駆動・1画面2〜4案並置＋自動差分表の比較スタジオ `D:\AI-Runs\VastCore\screen-redesign-studio\index.html`）を整備。Unity UI 書換えは方向選択後。

## External Pulse And Remote Resume

[#48 Project Pulse](https://github.com/YuShimoji/VastCore/issues/48) は `.github/workflows/project-pulse.yml` による本ファイルの外部投影。`PROJECT_PULSE_BRANCH` はこのreadiness branch。Draft [PR #49](https://github.com/YuShimoji/VastCore/pull/49) は祖先 `f145df6` のworkflow変更。GitHubのdefault branchは歴史的な `master` のまま。

既存checkoutで再開するときは、readiness branchを明示する。Unity は `6000.3.6f1`。Git LFS の取得を省略した環境では `git lfs pull` でモデルとテクスチャを取得してから開く。

```powershell
git fetch origin --prune
git switch codex/vc-development-readiness-20260711
git pull --ff-only
.\scripts\check-project-state.ps1 -ExpectedBranch codex/vc-development-readiness-20260711
```

追跡branchが無い場合は、switchの代わりに `git switch --track origin/codex/vc-development-readiness-20260711` を使う。その後 `AGENTS.md`、`docs/REPO_LOCAL_RULES.md`、本ファイルを読む。`D:/AI-Runs/` の比較資料は端末ごとの出力。Weather Maker を使う確認には購入済みパッケージを各端末に導入する。
