# VastCore 再開先

作業ツリーと端末の現物・信頼評価・Next Action の詳細は [docs/runtime-state.md](docs/runtime-state.md)、全体工程は [SP-021](docs/02_design/REGION_MAP_EXPLORATION_SPEC.md) 4節。
この文書は現在地・判断待ち・再開点だけを持つ。

## 目標と完成条件

seed から地域一帯の詳細な鳥瞰図を自動で作り、その上にポイントクリック的な宝探しの探索ゲームを載せられるようにする（[SSOT_WORLD](docs/SSOT_WORLD.md) 1節・1.1節）。
今回の増分は SP-021 現代試作（2都市・幹線・空港・郊外を航空写真の縮尺まで描く）。詳細は [docs/project-context.md](docs/project-context.md)。

## 現在地

- [ダイブ後の景観10案](board/README.md#再現したいロケーション)（現代・広域6＋希少4）。VCL-005 [想定図](<D:/AI-Runs/VastCore/VCL-005/index.html>)→[草原・麦・区画のダイブ比較](<D:/AI-Runs/VastCore/meadow-comparison/index.html>)。[地表・麦・区画の統合検証](<D:/AI-Runs/VastCore/meadow-comparison/routes/index.html>)（fcd9c443、VHF-001〜003）。38・49・39・22の往復・再降下・OFF、49の境界横断を確認。既定OFF・統合美術未採択。遠い草の反復と広い露岩が残る。厳密計測はHarvest-VCL005でGPU待ち（routes/harvestFinalを使用）。本人判断は必要時に集約。
  - 操作停止：自動審査が削除を拒否。削除許可後に `D:\AI-Runs\VastCore\dive-landscapes\` の `gallery-check\`、`preview.png`、カード下書き10件（直下の作成済みtxt）のみ片付ける。

- 対象: `codex/vc-development-readiness-20260711`（HEAD はこの文書を更新した commit。見た目の基準は `f27a0d6d` の読書室・作業室・屋外の細部）。
- アプリの完成度（タイトル〜地上〜保存、2D地図と3D地上の画面。2026-12-30 本人依頼）は、同日の本人の指示で停止中。コードは未commit で動かしての確認は未実施。残りと再開の順は [VAP-001](board/cards/VAP-001.md)。
- 通常入口: `./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9`。Unity 6000.3.6f1（Hub 必須）。
- 段9 は素材が先（2026-11-29 本人）。近景の街路樹2種・戸建て・2〜8階の中層棟・物置・駐車車両は着地確認済み。
- 乗り物（VVH-001）は、部品キットとレシピ（JSON）から作る。車を足す時は `Assets/Art/Vehicles/recipes/` に1枚書き、`scripts/blender/build_vehicles.py`、Unity のメニュー Rebuild Vehicles の順に実行する。形を描く仕組み（シェーダー・テクスチャ1枚）は全車で共有。前の見た目は起動引数 `-primitiveVehicles`。運転手はプレイヤーの見た目なので VCH-002 の人物が決まるまで今のまま。
- PC Player の街（seed 9）は着地後2秒の最大 15.4〜20.9 ms・草 0.847〜1.238秒で合格。
- キャラクターエディタは [VCH-002](board/cards/VCH-002.md) の1本（形は自作の Blender 版、組み立ては取り消した版のエディタ画面）。ゲームには未搭載で、プレイヤーは箱の人形のまま。作り直しは本人の開始の指示待ち。始めたら工程2（髪1部品をゲームまで通す）から。
- 巨大構造物（[VIM-004](board/cards/VIM-004.md)）の形は、本人が 2026-12-30 に「5 捻れた流線型」に決定。残りは横と裏の図の生成、土台の直し、石の継ぎ目、Unity への配置と本人の採否（カードの再開手順）。
- 基盤（2026-12-05）: Unity を使わない検査は `./scripts/check-foundation.ps1` の1コマンドで、同じ検査が CI（Foundation Checks、テクスチャは Texture Audit）でも走る。2026-12-14 のローカル実行は6項目（状態・[アセンブリ構成](docs/02_design/ASSEMBLY_ARCHITECTURE.md)・構造・RegionMap Core・テクスチャ・model-trials）すべて通過。CI は 2026-12-13〜14 の push で Foundation Checks・Texture Audit・Project State and Pulse がすべて success（TX002 は解消済み）。全件の Unity EditMode は 2026-12-05 以後は未実行。Unity の検査の終了コードは 0 通過・1 問題あり・2 検査できず（[手順](docs/03_guides/COMPILATION_GUARD_PROTOCOL.md)）。

- V1 は「広げる」（[SP-021](docs/02_design/REGION_MAP_EXPLORATION_SPEC.md) 8節）。一辺384 kmは比較用。既定は256 km。

## 判断待ち

方向の問い V2〜V6 で、答えを待っているものは無い（2027-01-03 に実際の扱いへ合わせた）。

| ID | 扱い | 今の進み方 | Recordinator Q |
|---|---|---|---|
| V2 | 問いは 2026-12-20 に取り下げ | `RegionSpec.IncisionThreshold` は 0 のまま | `01M8ZG2TGRQWTVM966SVCRBR5N` |
| V3 | 問いは 2026-12-20 に取り下げ | 駐車車両は自動判定（DS-018） | `01M8ZG0W9K19EX6NWGC6ZEG6WV` |
| V4 | 問いは 2026-12-20 に取り下げ | 写真の縮尺の細部と Voyage 手動操作・物理パッドは受入記録なし | `01M8ZG2VYJJZ3B3FY9MTJEF7N1` |
| V5 | 本人の回答「保留」 | Hydrology の美術は自動判定で進む（DS-018） | `01M8ZG2Y7P9HH64FAMVEJ63473` |
| V6 | 本人の回答「既定のまま150 m、地平線の測り方を直す」 | 測り方は `bfc6743d` で反映。規模感は下の「次の一手」で直す | `01MAHA296JS2DHHP7357R4029N` |

prop の見た目は種類ごとに問わず、[DS-018](docs/02_design/PROP_AUTO_GATE_SPEC.md) の自動判定で進める（2026-12-24 本人依頼）。この表は方向の判断だけを並べ、答えが無い間の進み方を書く。

止めているもの（動き・音・サーチのゲーム性・命名・段6）は本人の再開指示を待つ停止で、判断の問いではないため表に入れない。

## 次の一手

- **風景の見本との差（2027-01-03 本人依頼、途中で区切り）**：枝 `landscape/reference-gap-loop`（作業場所 `D:/AI-Runs/VastCore/landscape-wt`、LFS 実体なし）。
  - 所見：玄武岩・塩原・白亜海岸・フィヨルド・高原の5風景とも見本に届いていない。空が群青に沈む原因は色の二重変換（`layout.json` の zenith・fog は線形なのに `RegionAtmosphere` が再度線形化する）。玄武岩の黒潰れは、材質の反射率が約0.028（暗い写真×暗い色味）のためという仮説。
  - 済み：二重変換の修正（`RegionEnvironmentPackageMenu.cs`、Unity では未確認）。部位ごとの色差 `regionGap`（`env_look_preflight.py`）と、部位が外れた「not_below」・細部差が悪化した「達成」の拒否（`check-env-package-review.ps1`）。過去の玄武岩とフィヨルドの記録を、新しい検査は拒否した。
  - 未確認：直した後の絵は1枚も無い。改善したとは言えない。検査の自動試験も未作成。
  - 再開：`D:/AI-Runs/VastCore/landscape-critique/round.ps1`（無音・非表示、写しの復元と枠の返却つき）。基準 r0 は撮影を開始済み。`r0/unity.log` と枠の返却を先に確かめる。次に r1＝`-Round r1 -Files Assets/Scripts/RegionMap/Editor/RegionEnvironmentPackageMenu.cs -Packages <r0 と同じ5件>`。予測は、色指定の無い RiverGravelBar が r0 と全画素一致、ほか4件の空の色差が下がる。外れたら修正を見直す。r2 は玄武岩の色味と白亜の環境光を `-Rebuild` で1件ずつ。その後に雲のぼけ、白亜の礫浜とアーチ、フィヨルドの岩壁の反復へ進む。
- MapEditor（2027-01-02）　生成結果と規則を地図から直す。VTE-001〜[004](board/cards/VTE-004.md) 検収済（ab402b01、受入297a7945）。Seed 49で地形・地質・個体・植生のUI/JSON往復、草だけ取消、親セル由来の個体上書き・描画・衝突を非表示で確認。旧座標IDは再検索。Work Hub→実Editorを別デスクトップで自動操作、D:\AI-Runs\VastCore\quality\VTE-004-scene\final.json（Rev26、24命令）再読込。2区画・植生の描画はCLIで本番部品を接続。seated→finalで草復帰、倍率1.65取消前後は同画、岩の段状反復・浮き疑い、道保護は一部。音声peak 0、前面差171/37471で原因不明。写し・配置復元、visual返却済。再開は盤再照合→[VAD-001](board/cards/VAD-001.md)再取得（4d55ab3bをa751819dで差戻し、非kitの影切替を描画要求・許容差に含め原依頼出典照合）→独立受入後に[005 診断](board/cards/VTE-005.md)取得、[VC-013](board/cards/VC-013.md)のみgui解除978469a5、対話取得8d935021、他GPU>1%で返却c8a108c5。strict可時に再取得し通常Player無音・前面不変・3周計測。005とVC-013受入後に[006 通常探索](board/cards/VTE-006.md)で4視点・往復・再降下・再起動を[3方式で実測](scripts/quality/vte_benchmark_contract.json) → [007 独立比較](board/cards/VTE-007.md)。林縁、曲面店舗の増築、机と固定小物は転用候補。空白・支持・隣接を再評価し、原型編集はProp Studioに残す。全域既定は維持。

- **規模感（直す対象）**：本人の所見「実際にプレイヤーを操作すると規模感が明らかに4000ｍではない」。V6 の回答（150 m のまま測り方を直す）とは別に残っている。盤の数値の合格で閉じず、プレイヤー操作の画面で確かめる。担当カードは未作成。
- **最優先：地表の作り直し（2026-12-23 本人依頼）**。[DS-017 7節](docs/02_design/TERRAIN_SURFACE_COVER_DESIGN.md)の設計を、[VGS-001〜021](board/cards/VGS-001.md) の順（依存で決まる）に `recordinator board next` で取って進める。先頭は VGS-001・002 と VCQ-007。名所 LOC-003〜010 は最初の場所の自動判定（VGS-014）の後。全体の区切り A〜E は [SP-021](docs/02_design/REGION_MAP_EXPLORATION_SPEC.md) 4.4節。
- prop の自動判定（DS-018）: [VPR-014〜017](board/cards/VPR-014.md)。014 が草原・地表の区切りの前提なので先に取る。
- 探索 v1（[計画](docs/haiku/EXPLORATION_PLAN.md)）：順2〜4 済み。2026-12-20 の所見を完了条件 K1〜K8 にし、通し試験（`./scripts/exploration-player.ps1 -Mode smoke`）が着地ごとに合否を出す。K6 水中の遺構・K7 バギーは合格、K1〜K5・K8 は不合格（値と次の手は計画の表）。Haiku は HK-VC-106〜108。本人は `-Mode play` の一巡と、起伏の試し（`-Relief`）の採否。
- 森と木（2026-12-23 本人承認）: [VFR-001〜025](board/cards/VFR-001.md) を `board next` で回す。設計は [SP-011 9節](docs/02_design/ECOSYSTEM_GENERATION_SPEC.md)。先に取れるのは 001・003・008・010。通常ダイブの既定は、草原（VPR-012）と森の自動判定（VFR-022）が通ったら切り替える。
- 開発担当（Claude または Codex）: [台帳の RES-009](docs/02_design/environment-readiness.json) を確認し、遠景の木を写実部品で SP-021 4.2節の 9-3 へ進める。終了条件は着地の負荷の範囲で遠景樹が出ること。
- RES-009 のローカル実機検収順は、段9-3のGPU単独計測 → 車室直上の独立再現 → 段9-5の通常ダイブ比較。段9-5に `codex/runtime-asset-placement` の `d9f763b1`（計測CLI基準 `0101234a`、元 `111ff985`）を登録済み、枠は未割当。段9-3の判定後に採用LODを両版で揃え、割当後に分離コピーで専用Playerを作る。seed 9の住宅地 `59.30,68.41` と中心街通路 `58.0485,70.9350` で実体化待ち、着地後2秒の最大33 ms以下・草表示2秒以内、隣接チャンク移動・再入場の欠落と重複を比較する。[CPU比較](<D:/AI-Runs/VastCore/stage9-runtime-placement/comparison.csv>)。
- 都市構造物・屋外設備は都市路面・建築物と別ライン。[既存の接続管担当](codex://threads/01a235ae-c620-7772-affa-394d02405ea9) の別棟 BrickBungalow は Unity 技術検収通過、本人の美術採択・本編反映は保留。通常探索の現行住宅 FBX は LOD0 に 90 mm 角縦樋、既存集水器は丸管用の内径 91.4 mm で、角型にはそのまま流用できない。展開時は角型集水器の壁側離隔と住宅 LOD1 での見え方を検証用区画 1 件で確認する。[個別監修](https://chatgpt.com/c/6b0e46e4-56d0-83ec-bf71-b2eee32e0214)
- 開発担当: AlpineRiverReach の最終比較を独立検収へ渡す（`escalated_boundary`）。
- 屋外設備の担当: [住宅 Hydrology Pilot の出所記録](Assets/Art/EnvironmentPackages/UrbanSuburbanResidentialHydrology/texture-source.json) に Dots Phase 02 の生成元を記録。両 PNG は納品 ZIP・納品マニフェスト・Git LFS の SHA-256 と一致し、納品コードとリポジトリの再生成コードで RGB 全画素が一致。静的監査は 489 枚、error 0・warning 50。上流での確認は共有を許可された版で Texture Audit と対象 EditMode に絞る。
- 各 worktree の持ち主: `docs/04_reports/LEGACY_UI_MIGRATION_REPORT.md` の未コミット差分は、Editor 起動ごとの自動スキャンが書いていたもの（`3626f506` で停止）。この commit を取り込んだ後は `git checkout -- docs/04_reports/LEGACY_UI_MIGRATION_REPORT.md` で戻してよい。
- 統合の節目（`docs/runtime-state.md` を編集中の Codex 側 worktree がこの branch へ統合された時点）で、基盤の担当が2つを行う（2026-12-05 本人決定）: 状態文書を CONTINUATION.md 1本にまとめ、Pulse・`check-project-state.ps1`・`build-work-hub.py` の読み先を付け替える。ProjectSettings の `.asset` 25件を `.gitattributes` の LFS 対象から外して入れ直す。
- 停止中: アプリの完成度（VAP-001〜003、未commit）は本人の再開指示を待つ。
- 空間ライティング・水平線光学（未commit、端末Jのみ）: [VLO-010](board/cards/VLO-010.md)（控え）。始める時は着手列を1枚空けて promote し、カードの「次の一手」から。残る未commitの作業別一覧は端末Jの `D:/AI-Runs/VastCore/removed/pre-merge-20270103/uncommitted-by-task.md`。

## ブロッカー

- Unity バッチ: Hub 必須（`No valid Unity Editor license found`、exit 198）。起動中の Editor がプロジェクトを占有する時は写し `D:\vcv\VastCore` で確かめる。
- 状態文書の統一が途中: [docs/runtime-state.md](docs/runtime-state.md) は `.github/workflows/project-pulse.yml`・`scripts/check-project-state.ps1`・`scripts/build-work-hub.py` が読む。一本化には Pulse と検査スクリプトの付け替えが要り、統合の節目に行う（次の一手）。それまで検査は2本とも見る。

## 引き継ぎ

- 実装commit: 見た目は `f27a0d6d`。基盤は `319dd411`（アセンブリ検査と正本）・`3a22f7f3`（Unity の検査）・`f7ba755d`（検査の入口と CI）・`3626f506`（自動スキャンの停止）。HEAD はこの文書を更新したcommit。
- テスト（2026-12-05、メインの checkout、Unity 6000.3.6f1）: コンパイル通過。EditMode 766件中 765 合格、失敗は `TexturePipelineTests.StaticAudit_ProjectHasNoErrors` の1件（TX002。その後に解消、Texture Audit の CI は success）。以前の「751/759・失敗8件」は写しでの値で、この checkout では再現しない。PlayMode と PC Player の計測は今回再実行していない（段9 の計測は 2026-12-01 の値）。
- 上流: push 済み（2026-12-05、本人の指示。他担当の20件を含む）。`c533d533` の CI は Foundation Checks（初回、状態・アセンブリ・構造・RegionMap Core が通過）と Project State and Pulse が成功、Texture Audit は TX002 2件だけで失敗した（その後に解消。2026-12-13〜14 の push では3種とも success）。CodeQL・Markdown lint は 2026-02-09 から更新の無い `develop` だけで走る設定だったため削除した（本人決定。`.markdownlint.json` は編集器用に残す）。
- 作業ツリー: 他担当の未コミット変更（ModernCity の material・QualitySettings・packages-lock など20件）を保持し、基盤のcommitに含めていない。そのうち内容のある追跡中の変更13件は、Unity の実行前後でハッシュが同じ。
- 注意（2026-12-05 に実際に起きた）: 未追跡の `Assets/Resources/Stamps/` は空フォルダ3つと `.meta` 4件だけで、EditMode を全件回すと `StampExporterPersistenceTests` の後始末（空のフォルダだけ消す）が丸ごと消す。この日の全件実行で消えたため、同じ構成を写し `D:\vcv\VastCore` から戻した（写しと `props-catalog-foundation` で GUID が一致。元のハッシュは取っておらず同一性は未確認）。この checkout で全件を回す前に、未追跡も含めて退避する。
