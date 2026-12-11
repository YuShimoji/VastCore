# Operator Workflow

人間オペレーター、監修AI、開発AIの実ワークフロー・痛点・品質目標を保持する正本。

## Overall Flow

1. 監修AIは `runtime-state`、owning artifact、および `docs/02_design/environment-readiness.json`
   （`python scripts/build-work-hub.py --summary`）を読み、今回変える差分だけを
   Mission Packet にする。重い部品（オブジェクト・テクスチャ・シェーダー）が不足している場合は、
   景観実装を先走らせず DS-015 §6 の Track A への部品調達 Mission Packet へ切り分ける（作り方は DS-015 §2.3）。過去経緯や全手順を Prompt に複製しない。
2. 高コストなUI・ビジュアル・コンテンツ変更だけは、実装前に2〜3方向を
   比較し、ユーザーが選択または混合して design intent を固定する。
3. 開発AIは一つの reviewable outcome までを coherent batch として実装し、
   関連する狭い修正、機械検証、正本同期まで継続する。
4. 進捗共有は、方針が変わった時、意味のある中間成果が出た時、または長い
   ツール待ちの時に行う。ファイル単位・コマンド単位では報告しない。
5. Unity Editor / scene / visual judgement が必要なら、開発AIは機械検証と分離
   した一つの確認バッチとして対象、操作、成功条件を渡す。
6. 開発AIは `runtime-state` と必要な owning docs を同期し、検証済み範囲と
   未検証範囲を分けて commit/push する。
7. GitHub Project Pulse は `runtime-state` から自動更新し、次のPromptは
   その current outcome が閉じたか、stop condition に達した時だけ発行する。

並行枝の記録先と Project Pulse は [State Sync](REPO_LOCAL_RULES.md#state-sync-is-part-of-completion) に従う。

### 環境4系統の成果返却と Work Hub 更新

本人は [Work Hub](<D:/AI-Runs/VastCore/work-hub/index.html>) で現在地・履歴・比較を確認する。担当は対象版・通常入口・成果物・判定・残件を既存のWeb監修先へ直接ツールで報告し、投稿本文と受領返信を読み戻す。Unityの撮影は既存の自動撮影を優先する。直接連携で確認できないときは確認できた段階を記録し、Computer Use が必要な場合は対象操作・理由・使用時間を返却に添える。

成果の詳報は担当の既存記録へ戻す。[環境台帳](02_design/environment-readiness.json) の `workHub` では、対象ごとの `history` に日付・対象版・状態を変えた結果・比較または返信への参照を古い順で記録する。同じ版の代理報告と受領返信は一つの成果返却にまとめ、本人の明示的な採否は対象と条件を添える。末尾の節目に実装・技術検収・監修受領・本人採択と次の一手を記録し、本人の判断が必要なら問いと先頭の比較リンクを添える。`python scripts/build-work-hub.py --check` と `python scripts/build-work-hub.py` を実行し、該当の現在地・履歴・成果物リンクを開いて確認する。

## Supervisor To Developer Mission Packet

一つのPromptで一つの成果単位を渡し、実装手順は任せる。既知の状態は commit と正本パスを参照する。

```text
[VASTCORE MISSION]
Outcome: 完了時に誰が何をできるようになるか
Why now: 解消する現在の bottleneck
Scope: 今回含む境界 / 明示的に含まない境界
Acceptance: 必要なコード・画面・テスト・手動確認の証拠
Risk tier: routine（既定・自律実行）/ boundary-changing（具体的な危険と判断を記述）
Autonomy: outcome 内の実装、関連修正、検証、正本同期、commit/push は開発AI判断
Stop only if: 破壊的変更、依存/DB/認証/API契約、仕様衝突、未確定の高コスト方向
Creative checkpoint: 不要 / 方向案を先に提示 / 選択済み intent と proof slice
Sync on close: runtime-state と今回変わる owning artifact
Start from: branch/commit と必要最小限の task/spec/正本パス
```

画を作る環境・パッケージは、統一正本 [DS-015 環境パッケージ制作パイプライン](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md)
に従う。制作前に `python scripts/build-work-hub.py --summary` と共有資産インベントリ（DS-015 §2）を照合し、
オブジェクト・テクスチャ・シェーダーの不足時は先行調達（重い場合は DS-015 §6.2 で別セッションへ委任）を先に決める。
出典付き参考画像・完成想定図・距離帯ごとの実現手段マップ（§3、プリミティブ/頂点カラー単色の最終利用禁止）を揃える。
`Acceptance` は通常の入口と代表視点。承認済み方向の内側では、初回試写で止めずに「Round 0 構造天井診断（DS-016 §4.4）→ 試写 → 4軸乖離診断（単色・入切）→
原因別修正 → 再撮影」を最低2巡（収束しなければ構造ピボット1回）まで自律完遂し、`scripts/build-env-review-page.py` と
`scripts/build-work-hub.py` を生成して `scripts/check-env-package-review.ps1 -RequirePartsGate -RequireSpatialTechGate`（地表時は `+ -RequireGroundEvidence`）を通したうえで、
参考・想定・Unity 前後、再利用/委任部品、効いた修正、6項目形式の残課題と次導線、負荷を一式で返す。
方向選択が必要な場合も、依存しない調査・資産照合・基準撮影は先に進める。

地表が主役なら、地形・材質・Props の入切比較（DS-015 §3.2・§4.2）と
`-RequireGroundEvidence` を `Acceptance` に指定する。監修は想定図と候補版の差を比較ページで確認する。

インポスターなどの LOD は、通常入口で対象・配置・視点・照明を揃える。現行メッシュや結合 LOD を
基準に生成・CPU・GPU を分けて測り、境界で輪郭・影・照明の飛びを撮る。効いた条件を残し、
対象ごとの画と負荷で採否を判断する。

開発AIは Outcome、Scope、Autonomy の内側を自律で進める。新しいPromptは成果単位の完了、
stop condition、またはユーザーが方向を変えた時に発行する。

## Capture And Input Acceptance

環境の撮影は [DS-015 §4.3](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md#43-撮影計測の統一基準) を使う。建築は `Open Selected Package → Play` から既存の確認カメラ・フレーム取得・動画出力を継承する。同じ候補、入口、条件の動画・画像・計測は比較ページで再利用し、経路を変更する場合は既存方式で成立しない操作を示す。Computer Use は撮影の必須条件にしない。

| 検収 | 操作と証跡 |
|---|---|
| A. 自動撮影 | Play Mode の固定視点・確認カメラで画像や動画を取得する。照明の寄与は同一視点で対象の光源だけを切り替える。 |
| B. ゲーム機能 | `CharacterController.Move`・`TryInteract` などの内部 API で移動・衝突・操作後の状態を確認する。 |
| C. 入力処理 | Unity Input System の仮想キーを通常の入力処理へ通し、イベントとゲーム内の結果を確認する。 |
| D. 実操作受入 | 必要な場合に実キーボード・マウスで Game ビューのフォーカス、カーソル、実操作を確認する。 |

各結果は通した経路を添えて記録する。入力受入を待つ間も自動撮影と機能検証を進める。

## Direction Before Production

手戻りの大きい UI・見た目・コンテンツ変更は次の順で進める。

1. 監修AIまたは開発AIが、表面的な色違いではない2〜3方向を提示する。各案に
   狙い、利用場面、代償、何が可能になるか、推奨案を添える。
2. ユーザーの選択・混合・修正を、短い design intent と anti-goals に固定する。
3. 全面実装ではなく、一画面・一フロー・一代表コンテンツの proof slice を作る。
4. 実物をまとめてレビューし、承認後に横展開する。

同じ懸念が2巡で収束しないか、3件以上の修正が同じ原則に集まれば、個別調整を止めて
direction checkpoint に戻る。方向に依存しない実装は進める。

## 環境（景観）の見た目を作る流れ

砂岩（2026-11-25〜28）と草原・海岸・森林・都市の知見を統合した単一手順は
[DS-015 環境パッケージ制作パイプライン](02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md) を正本とする。
要点は以下のとおり：

1. **参照と資産照合（DS-015 §2）**：実在写真を遠・中・近で各1〜3枚（出典付き）用意し、共有資産、CC0/Blender ベイク、手続き骨格の順に調べる（有料アセットは標準導入しない）。
2. **実現手段マップ（DS-015 §3）**：遠中近の輪郭・構造・実寸材質を資産とシェーダーに結び付ける。
3. **方向選択と制作（DS-015 §4）**：方向未確定なら、負荷・作業量の見込みを添えた2〜3案から選択を得る。確定後は2巡を自律で進め、未収束なら1回手法・素材を切り替える。
4. **同条件撮影・計測・機械検証（DS-015 §4.3・§5）**：通常入口から 2 地点・太陽 4 角（60/38/20/10°）で前後を比較1ページにまとめ、GPU 予算（1600×900 で地形増分 1.2 ms）と構築時間を記録し、`.\scripts\check-env-package-review.ps1 -RequirePartsGate -RequireSpatialTechGate`（地表時は `+ -RequireGroundEvidence`）を通過させる。
5. **記録と知識還流**：結果は該当設計文書と `runtime-state` に反映し、画像・比較ページ・`package-review.json` は `D:\AI-Runs\VastCore\<作業名>\` に置く。さらに画・負荷を押し上げた構造刷新は `DS-016 §3` / 共通シェーダー / 検証スクリプトへ還元する（DS-016 §4.4）。

### 依頼タイプ別の頼み方（3エージェント共通・初回精度とコスト）

初回が弱く指摘後に急伸する原因は、依頼文の詳しさではなく、(1) 既存の弱い構造を温存して数値だけ詰める、(2) 一致した指標だけで収束と記録する、(3) 検証済みの判断が履歴へ移って次の初回に届かない、の3点だった（2026-11-30 調査。積乱雲 Round 1 の差は変更前と同じ）。どのエージェントでも同じ動きになるよう、手順は [DS-016 §4.4](02_design/SPATIAL_RENDERING_TECH_SPEC.md) の3コマンド（`env_look_preflight.py round0`／`compare`／`build-env-review-page.py`）と検査スクリプトに置いた。本人が依頼に書くのは下の表の「書くこと」だけでよい。

| 依頼の種類 | 本人が書くこと | 担当が初回から行うこと | 費用を抑える点 |
|---|---|---|---|
| 既存の画を刷新（積乱雲・既存バイオーム） | 目標画像か実写1〜3枚（無ければ不満を1行）／構造の作り替えまで許可するか | `round0` で天井を判定し、`ceiling` なら Round 1 から構造刷新。各巡 `compare` で差を確認 | Look-Dev は1視点・1太陽角だけ。全視点・太陽4角・PlayMode は収束後に1回 |
| 新しい環境・パッケージ | 対象を1つ、参照写真、使う場所 | 同じ視点の想定図を描いたら**ターンを終えて本人の返事を待つ**。受け入れ後に、目の高さ30 m 以内の一場面だけを作る（遠景は背景で代用、Seed・ダイブへの組み込みは画が通ってから）。部品の照合（DS-015 §2.0）、`round0` | 部品が足りなければ部品調達の依頼（DS-015 §6.2）に分ける |
| 複数エージェントを使う | どの部分を誰に任せるか（任せない場合は書かない） | 同じパッケージを3レーンで競作しない。1制作＋読み取り専用の監査（`R0-independent-review-audit-loop.md`）、または部品・共通シェーダー・本編統合に責務を分ける | 調査・Blender・撮影の費用が1レーン分で済む |

新しいパッケージの依頼の雛形（「1回見せて」だけでは、1ターンで最後まで走るエージェントが待たない。2026-11-30 AlpineRiver は想定図を出した4秒後に実装を始め、谷全体を45分で作って既存品を下回った）:

```text
[参考画像を貼付] これの環境パッケージを作って。
使う場所：単独サンプル（または「本編の湖岸」など）
想定図を描いたら、このターンを終えて私の返事を待って。受け入れたら最後まで進めてよい。
```

返却の受け入れは、比較ページ先頭の「既存パッケージとの並べ比べ」（`env_look_preflight.py baseline`）で既存品を下回っていないかを先に見る。次に「定量比較」（細部・構図の差 `detailGap` と色調の差 `gap`）と、`check-env-package-review.ps1 -RequirePartsGate -RequireSpatialTechGate` の通過を見る。想定図との差の数値は露出で動くうえ、パッケージ同士の品質は比べられない（AlpineRiver の色調の差 0.091 は過去の全パッケージより小さかった）。`一部の差` で「差なし」と書かれていたら差し戻す。草・樹冠の立体量は数値で測れないので、目の高さの画像で判断する。

### 草原での適用（固有コマンド・ベイク手順）

[USGS・NPS の植生調査](https://kindscher.ku.edu/sites/kindscher/files/documents/2011-Vegetation-Classification-and-Mapping-of-Tallgrass-Prairie-National-Preserve.pdf#page=38) の図9・26〜27頁で二層の草丈、斜面と湿り気、露岩まわりを見る。完成図と Unity の同じ目の高さで、短い草の被覆、長い葉と穂の重なり、中遠景のつながりを照合する。Mesa と同様に距離別の形と材質、物の接地を確かめる。

固定サンプルは小道・露岩を含む。同じ seed・晴天の前後をそれぞれの実装版で撮り、地域探索の自動生成も撮る。

```powershell
.\scripts\region-map.ps1 -Mode view3d -GrasslandSample -Seed 8 -LookSky ours -GrasslandTiming -OutDir artifacts/region-map/grassland-before
.\scripts\region-map.ps1 -Mode view3d -GrasslandSample -Seed 8 -LookSky ours -GrasslandTiming -OutDir artifacts/region-map/grassland-after
.\scripts\region-map.ps1 -Mode explore -GrasslandGround -Seed 8 -OutDir artifacts/region-map/grassland-ground
```

固定撮影は遠中近・目の高さ・俯瞰・足元・露岩・柵・小道。既定の `Colonies` は近景の細葉を保ち、中遠景で低い葉と背の高い株を重ねる。`Tussocks` と `TussockGeometry` は別方式の比較用。

`-GrasslandTiming` は足元と目の高さの被覆マスク、視野に重なるタイルの三角形、GPU 同期を含む描画時間を出す。日照は `-SunSweep '60,38,20,10'`、別地点は `-LookBiome auto -LookCenter 'X,Y'`。Editor の入口は `Vastcore > Region Map > Open 3D Grassland Env Sample`。探索では seed 8 の X37.55、Y57.86 から `3Dへダイブ` し、Esc で戻る。

別の環境でも、立体の入切を同じ視点で比べ、輪郭・重なり・影を距離別に見る。被覆率と併せ、小道など意図した空地を除き、地面が帯状に続く箇所や配置の反復を見下ろしで探す。入切の差分で葉から遠い領域を見積もる。素材は透過後の輪郭を実寸で確かめる。草原では草面に沿う低い葉を重ね、背の高い株を群れにした。平らに見える箇所は、前面の識別色、低い面を外した画、距離帯ごとの単独表示を同じ範囲で照合し、投影の未到達・遮蔽・重なりを切り分ける。視点ごとに1タイルで総被覆と葉・穂の見える量を確認してから展開する。走行時は、同じPlayer・経路で形・切替・側面を一つずつ切り替え、草タイル準備の後にGPUの描画区間を測る。CPUの生成時間、頂点・ピクセルシェーダーの呼び出し、1描画あたりの近景タイル数を併記する。素材が足りなければ出所・実寸・見る角度を記録して足す。

元の 1K Blend 2種を付属の `textures` とともに展開し、`python scripts/bake-meadow-tussocks.py <Blender.exe> <素材フォルダ> <作業フォルダ> Assets/Resources/RegionMap3D/MeadowTussocks.png` で PNG と投影範囲 JSON を作る。出所とライセンスは [素材記録](../Assets/Resources/RegionMap3D/texture-source.json) にある。

## Creative Exploration Pulse

主要な成果単位を閉じる前に、ユーザーの依頼語彙の外側から最大2件だけ提案する。
- **3D環境・空間・建築の場合（[DS-016](02_design/SPATIAL_RENDERING_TECH_SPEC.md) の5層レンズ）**:
  (1) 表面PBR・Detail法線・SpecularAA、(2) 深度POM+PDO・実変位LOD+GPU Resident Drawer、
  (3) 継ぎ目Biplanar・HeightBlend・URP DBuffer Decal・Directional Weathering/多孔質濡れ・接地スカート、
  (4) 指向性バウンス+Specular Occlusion・逆光SSS・開口部シャフト霧・窓Interior Mapping、
  (5) Blender Cyclesプロシージャルベイク・2K Trim Sheet・Mipmap Streaming。
  ※なお `T1-PBR`（テクスチャ張替え・法線/粗さ/AO配線）や HeightBlend・Biplanar は提案待ちにせず標準工程として最初から自律実装する。
- **UIの場合**: レイアウト/情報階層、i18n、色/フォント、motion/accessibility、隣接コンテンツを候補レンズにする。
各提案には仮説、利得、コスト（GPU ms / VRAM / `ProjectSettings` 変更有無）、今決める意味を添え、境界変更を伴う未承認提案を成果物へ黙って混ぜない。

## Actor Boundaries

- user: direction checkpoint の選択、final visual/creative judgement、Unity
  Editor acceptance、frozen product frontier の再開。
- supervisor AI: outcome と bottleneck の定義、異なる方向案、stop condition、
  成果レビュー。実装手順の逐次指示は担当しない。
- assistant: source edits, doc sync, static checks, focused tests, readback, gap
  reports, outcome 内の実装判断、creative option の具体化。
- tool: scripted checks, local servers, browser or editor automation when
  available and task-relevant.
- shared: manual Editor verification followed by assistant evidence capture.

## Manual Verification Boundaries

- Unity Editor compile/play/scene behavior is not accepted from prose alone.
- If the assistant cannot run the required Unity verification, it must state the
  missing check and provide the exact user-owned verification target.
- Do not mix manual verification requests with strategic next-direction choices.

### PromptPaletteでの確認と引き渡し

VastCoreの作業フォルダを開いたCodexチャットの入力欄で補完キー（既定は `Ctrl+Space`）を押す。補完窓の帯でプロジェクト名 `vastcore` と場面を確認する。`F6` で候補のプロジェクト、`PgUp` / `PgDn` で場面を切り替え、`↑` / `↓` と `Tab` で選んだ依頼を入力欄に入れる。番号が付いた行は数字キーでも挿入できる。本文と宛先を見て、チャット側で送信する。

次工程のPromptは各ラインの親チャット（個別Web監修またはローカル親）が作る。Web統括に一元化せず、Web統括へは複数ラインにまたがる依存と共有Unity・GPU枠の調整だけを渡す（本人指示 2026-12-07）。

| 場面 | 本人が開く画面と行う操作 | 依頼を受けたCodexが行うこと |
|---|---|---|
| 依頼確認 | 今のCodexチャットで「各ラインの依頼を割振り」を選ぶ。読むだけなら「未送達だけ調べる」を選ぶ | 各ラインの親チャット、既存担当、複数ラインにかかわるWeb統括の投稿を照合する。実行指示と提案を区別し、同じMission・対象版・同等の指示や受領を確認する。Promptは未送達・作成済みで発行条件待ち・送達済み・提案に分け、条件待ちには止めている条件と解消する人を添える。判定はラインごとに同じ回で行い、あるラインの割り振りや保留を理由に他のラインの作成依頼を省かない。前回から条件も待つ相手も変わらない条件待ちと、差分の無い返信待ちは、変化の有無だけを確かめて一覧に残す。0件と判断するのは、必要な履歴を確認できた場合に限る |
| 割り振り | 結果の投稿・担当リンクで送達を確認する。本人転送が必要と出た場合は、指定の担当チャットを開き、転送用ブロックを貼って送る | 未送達と確認した実行指示だけを既存担当へ届ける。送信受付、投稿の読み戻し、担当の受領・着手を観測できた段階まで返す |
| 親へ作成依頼 | 割り振り0件のラインは、結果に付く親チャットの投稿・返信リンクを開く。本人転送が必要な場合は、宛先を開いて転送用ブロックを送る | そのラインの親チャットへ前回報告以降の差分と停止・再開条件を渡し、必要な次工程のPromptを依頼する。複数ラインにまたがる場合だけWeb統括へ依頼する。既存指示で継続できる案件や、依存・枠・本人判断を待つ案件はその条件を返す |
| 保留の解消 | 「保留の条件を解消」を選ぶ。本人の作業がある場合だけ本人確認へ進む | 保留の条件を、Codexが照合して解消できるもの（担当間の編集境界、重複、既存実装の有無、対象版・担当の特定）と、本人承認・共有枠・他工程の完了を待つものに分ける。前者は既存担当と合意してから親チャットへ返し、発行されたPromptを割り振る。後者は待つ相手と再開条件を返し、それが変わるまで照合し直さない |
| 枠待ち | 結果が「全ラインが共有枠待ち」なら、枠が動いたと思ったときに「枠の空きだけ確認」を選ぶ | [共有Unity・GPU枠](#共有unitygpu枠)の状態（`pwsh scripts/unity-slot.ps1 status`）だけを前回と比べる。変化が無ければラインの照合と親への依頼をせず、待っている枠・待つ相手・再開の合図を返す。視覚確認を他プロジェクトの返却待ちにしている担当や、枠が空いているのに待っている担当があれば、その担当へ `acquire` で自分で取るよう知らせる。枠が動いたラインは依頼確認と同じ手順で割り振る |
| 本人確認 | 指定された比較リンクを先に開く。全体を見たい場合は [Work Hub](<D:/AI-Runs/VastCore/work-hub/index.html>) の `全体総合 → 本人の判断待ち`、監修判断は個別Web監修の該当返信を開く。示された回答先に対象版と採否または所見を返す | 前回までに示して未回答の項目を先頭にし、対象版、比較条件、見る箇所、決める一点、選択肢ごとの違い、項目ごとに一つの回答先をまとめる。資料を開ける端末や添付の有無を示す。実装、技術検収、監修受領、本人採択の現在地を示す |

Unityの操作が必要なときは、対象版の通常入口、シーンまたは地点、キー操作、期待結果まで案内する。登録済みの版には Unity の `Vastcore > Debug > Work Hub` から `表示 → 本人確認待ち` で絞り込み、`比較・資料` と `実機を開く` を使える。場面ごとの操作は Game ビューの `F1` で確認できる。対象に起動先の登録がなければ、担当が対象版の通常入口を案内する。Webへ渡す資料は、相手の画面で開ける添付かリンクを使う。

### 共有Unity・GPU枠

この端末のGPU（RTX 4060 Ti、VRAM 8 GB）はVastCoreとPiWashで共有する。枠は2種類に分ける（本人指示 2026-12-08）。枠は借り手（Codex・Claude の担当）が `pwsh scripts/unity-slot.ps1` で自分で取り、返す。台帳は `D:/AI-Runs/VastCore/slots/`（貸出中の枠・待ち列・`events.jsonl`）で、交通整理のチャットが止まっていても貸出と返却は進む（2026-12-12。交通整理への申込が書き手の競合や読み取り専用の実行で登録されず、空いた視覚確認枠の前で6件以上が3日止まった）。

| 枠 | 使う作業 | 他プロジェクトとの同時使用 |
|---|---|---|
| 厳密計測 | GPU時間・フレーム時間・着地時間などの実測（段9-3、車室直上、段9-5） | しない。1件ずつ専有し、起動前に他プロセスのGPU 3D/Compute使用率が1%以下であることを確かめる。1%は緩めず、リモート接続（Chrome Remote Desktop は接続中に約12%）・ブラウザ・他プロジェクトのEditorを閉じた時間に測る（本人指示 2026-12-12） |
| 視覚確認 | 見た目・配置・衝突・歩行の確認と撮影 | してよい。PiWashなど他プロジェクトのEditorの返却を待たない。VastCoreの中では1件ずつ、分離コピー `D:/vcv/VastCore` で行い、正本は編集しない |

- 着手前に `status` で「今取れる」か、取れない理由を見る。取れれば `acquire -Kind visual|strict -Holder <担当名> -Purpose <目的> -Minutes <分> -Restore <写しを戻す命令> -Resume <再開の連絡先>`、延長は `extend`、写しを戻して照合したら `release -Holder <担当名>`。取れないとき（終了2は他の貸出中、3は条件未達）は `-Resume` 付きで待ち列に入り、理由を返却に書いて Unity に依存しない作業を続ける。交通整理への申込や返事を着手の条件にしない。
- 返した担当は、`release` が示す待ち列の先頭へ再開を知らせる（Claude のセッションは SendMessage、Codex は既存の経路。2026-12-04 は返却後に次の担当を起こす者がいなかった）。先頭が準備待ちなら次へ知らせる。厳密計測の順（段9-3→車室直上→段9-5）は準備が同時に整ったときの順で、準備の整っていない先行を待たない。
- 厳密計測の借り手は `acquire -Kind strict -WaitMinutes <分>` を後ろで動かして条件がそろうのを待ち、取れたら（終了0）計測する。計測中に他プロセスの負荷が1%を超えた回は無効にして待ちへ戻す。
- 期限切れの貸出は、次の借り手が `status` に出る復元命令で写しを戻して照合し、`-TakeOverExpired` で引き継ぐ。写しで Editor が動いている間は引き継がず、動かした担当へ返す。
- 「Unity が起動中」は projectPath ごとに判断する。PiWash など他プロジェクトの Editor は、VastCore の視覚確認・EditMode・コンパイル確認を止める理由にしない（止めるのは厳密計測だけ）。`Temp/UnityLockfile` はファイルが残っていても、開ければ残骸（`status` に stale と出る）。
- 交通整理（Codex）の役割は、台帳の競合・超過・中断の後始末と順の変更に限る。
- 視覚確認の空きVRAMは `acquire` が記録する。メモリ不足の警告や描画の欠落が出たら、その確認を止めて枠を返す。視覚確認中に測った時間は計測値に使わない。
- 枠の作業は本人の画面操作を奪わない。Editorを前面に出さず、Play・カメラ移動・撮影はunity CLI・unity-pipelineの命令（eval・screenshot）で行い、画面クリックやキー送信でEditorを操作しない。前面操作が避けられない確認は、本人に時間帯を確かめてから1回10分以内で行い、終わったら前面を戻す（本人指示 2026-12-08。海岸B4の確認が操作を奪い続け、本人が止めた）。
- Web監修やWeb統括はこの文書を読めない。Unityを使う実行指示を担当へ届けるCodex（配布・作成ループ、交通整理）は、この節の決まり（枠の種類、`unity-slot.ps1` で自分で取って返すこと、画面操作を奪わないこと）を要約して指示に添える。親チャットへPromptを依頼するときも、同じ要約をPromptに含めるよう求める（本人指示 2026-12-08）。
- 本人のEscなどで枠の作業が中断したとき、または貸出の終了時刻を過ぎたときは、その枠だけを終える。借り手（不在なら次の借り手か交通整理）がEditorの終了、分離コピーの復元と照合、返却を行い、次の担当へ進める。中断した作業は担当の残工程として待ち列に戻し、本人へは中断した枠と残工程を知らせるだけにする。待ち列全体を止めるのは本人が明示したときだけ（本人指示 2026-12-08。17:10の中断後に約5時間、次の貸出が止まった）。
- 待ち列の見張りは任意で、貸出と返却の前提にしない。置く場合は10分ごとに `status` を見て、期限切れの後始末と待ち列の先頭への連絡だけを行い、変化が無ければ何もせず終える。待ち列が空になったら止める。配布・作成ループの見張りは、送った依頼の受領を確かめた時点で終える。
- 全ラインが同じ枠を待つ間は、配布・作成ループの「枠待ち」で枠の状態だけを確かめ、ラインの照合と親への依頼を繰り返さない。

## Pain Points to Avoid

- Rebuilding context from long historical handoffs when `runtime-state` and the
  owning spec are enough.
- Treating stale March-era progress summaries as current acceptance.
- Spreading the same rule across `AGENTS.md`, `CLAUDE.md`, docs, and tool config.
- Asking the user to choose between commit/no-commit instead of explaining the
  actual bottleneck.
- Treating every safe implementation choice as a new approval gate.
- Delivering a broad visual result before direction is selected, then spending
  repeated blocks on local polish without revisiting the design intent.
- Writing progress only in chat or a historical handoff while leaving
  `runtime-state` and the external Project Pulse stale.

## Quality Goal

The workflow is healthy when a new agent can read the normal 3-file restart set,
identify the current outcome and bottleneck, finish a coherent batch without a
micro-prompt chain, and leave both the repo state and public Project Pulse ready
for the next decision.
