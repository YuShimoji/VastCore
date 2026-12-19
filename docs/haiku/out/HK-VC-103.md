# HK-VC-103 結果

Status: done
実行: Haiku 5.5 2026-12-20 05:13 JST / 基準 commit fffa9c0c（読んだ版は作業ツリーの現物。`docs/02_design/environment-readiness.json` は未commitの変更あり）

## 結論

1. 探索の一巡（地図・サーチ・降下・地上の移動・帰還）を「止める」と書かれた記述は、読んだ6文書では見つからなかった。開発側の検証で未追跡の `Assets/Resources/Stamps/` が消えた事例のみ（CONTINUATION.md:55）。
2. 「遅くする」は3点: 地図の起動待ち（Editor で約9〜11秒）、拡大の完成（中央値 2.10 秒、段階表示込み 2.20 秒）、降下の初回フレーム（車室中央の参考試験で 36.991 ms、合格線 33 ms）。
3. 「未確認」が最も多く、降下の実機計測（段9-3 の LOD・路面 R1・GPU 単独値）は合格の根拠になる計測がまだ0回。Unity EditMode は 2026-12-05 以後未実行。

## 見つけたこと

### 止める・遅くする・未確認（一巡の段階つき）

| 分類 | 内容（短く） | 段階 | 出典 | 日付 |
|---|---|---|---|---|
| 遅くする | 探索画面は開始時に生成が終わるまで待つ。Unity Editor で約9〜11秒（湖の前の値。Player は未確認）。1024² で 17.0 秒のうち 13.3 秒が侵食（1本のスレッド） | 地図（起動） | REGION_MAP_EXPLORATION_SPEC.md:207 | 未記載（12-17 に seed 9 の生成は 5.64→4.03 秒、runtime-state.md:40） |
| 遅くする | 写真の縮尺の細部（×128/512）の完成は中央値 2.10 秒（段階表示込み 2.20 秒）。旧測定の 10〜36 秒は未再現で、原因は未特定 | 地図（拡大） | REGION_MAP_EXPLORATION_SPEC.md:210 | 2026-12-17 |
| 遅くする | 探索画面の細部の地形は作成に約3〜9秒、その間は広域の絵のまま | 地図（拡大） | REGION_MAP_EXPLORATION_SPEC.md:212 | 未記載 |
| 遅くする | 降下の初回フレーム: 車室中央（58.0518,70.9309）の参考試験で 36.991 ms（合格線 33 ms 以下）。描画は 9.612 ms | 降下 | environment-readiness.json:3784（currentState） | 車の記録（2026-12-02）と同項目 |
| 遅くする | 降下の最後の2割は、生成待ちが0になって0.2秒たつまで遅く進める（設計上の遅さ） | 降下 | environment-readiness.json:3784 | 未記載 |
| 遅くする（候補） | 高山の渓流の反射は GPU 負荷が未計測（独立検収待ち） | 降下・地上の移動（川辺） | environment-readiness.json:3911 | 未記載 |
| 未確認 | 段9-3 遠景 LOD の通常ダイブ実測は0回。GPU 単独値は取得できず。12-14 の不成立3原因（計測道具・Player の起動・木の探し方）は文書上は修正済みだが、修正後の実測は0回 | 降下 | runtime-state.md:56、environment-readiness.json:3784 | 12-14 |
| 未確認 | 路面 R1 の着地計測: 起動方法は 12-16 に直したが、直した後の計測は0回。過去の多くは草が `-1`（証拠にしない） | 降下・地上の移動 | runtime-state.md:69 | 12-16 |
| 未確認 | 車室直上（車室中央）の独立再現と段9-5 の通常ダイブ比較は未実施 | 降下 | CONTINUATION.md:35、environment-readiness.json:3784 | 未記載 |
| 未確認 | 計測の自動判定で草の値と GPU を確かめるかは未確認。GPU 競合の判定は `run-strict-queue.ps1:87-88` にある（草の判定は読んでいない） | 降下 | D:/AI-Runs/VastCore/strict-queue/run-strict-queue.ps1:87-88 | 未記載 |
| 未確認 | 水 W1 は `queue.json` に無く、strict-queue 側だけで待っている（再確認していない） | 降下（水） | .scratch/worker-dispatch/issues/01-inventory.md:32 | 12-15 |
| 未確認 | RES-002（水）・RES-003（森林）・RES-004（洞窟・海岸）は単独サンプルのみ、本編ダイブ未接続 | 降下 | environment-readiness.json:3809、:3822、:3835 | 未記載 |
| 未確認 | RES-006: 草原・街・森林の PC Player の GPU 時間は未計測（区間B〜D統合後の一括計測） | 降下・地上の移動 | environment-readiness.json:3861〜3863 | 未記載 |
| 未確認 | 地上の操作: Voyage の手で遊んでの操作感・音量は未確認。残り3体のロボットの会話は未撮影 | 帰還（船内）・全段 | VOYAGE_SPEC.md:45、:47、:48 | 2026-11-28 撮影時 |
| 未確認 | Voyage の手動操作・物理ゲームパッド・2D写真縮尺の細部は本人確認待ち | 地図・帰還 | CONTINUATION.md:27（V4）、environment-readiness.json:3885（RES-008） | 未記載 |
| 未確認 | 建築 Phase I: 実キー・マウス、建築対応 Player の性能、再起動後の復元は未確認。図書館は構造見直し警告 | 地上の移動（建物内） | environment-readiness.json:3935、:3937（RES-013） | 2026-12-04 |
| 未確認 | Unity EditMode は 2026-12-05 以後未実行。PlayMode と PC Player 計測も未実行 | 全段 | CONTINUATION.md:18、:52 | 2026-12-05 |
| 未確認 | この端末の Unity テストと PC Player 計測は未確認 | 全段 | runtime-state.md:44 | 2026-11-30 |
| 未確認 | 2D 鳥瞰図（round4）の Unity EditMode は別 Unity 稼働中のため未実行 | 地図 | runtime-state.md:71 | 2026-12-10 |
| 未確認 | 作成中の地形の滑らかさと実マウスの操作感は未確認 | 地図（拡大） | REGION_MAP_EXPLORATION_SPEC.md:212 | 未記載 |
| 未確認 | 縦長の画面は未対応（崩れ方は未記載） | 地図 | REGION_MAP_EXPLORATION_SPEC.md:214 | 未記載 |

### 「止める」の中で探索に関わらないもの（開発側の検証）

| 分類 | 内容 | 出典 |
|---|---|---|
| 止める（開発側） | EditMode 全件を回すと、未追跡の空フォルダ `Assets/Resources/Stamps/` が消える（2026-12-05 に実際に起きた） | CONTINUATION.md:55 |
| 止める（開発側） | Unity バッチは Hub 必須（exit 198）。起動中の Editor がプロジェクトを占有する | runtime-state.md:35、CONTINUATION.md:46 |

### 見た目だけ（良し悪しは書かない。事実のみ）

| 内容 | 出典 |
|---|---|
| 湖の岸は1セルの段 | REGION_MAP_EXPLORATION_SPEC.md:205 |
| なだらかな平野に薄い平行な筋が残る | REGION_MAP_EXPLORATION_SPEC.md:206 |
| 街区の格子・建物の枠は粗い。曲がった道・不整形の敷地・立体交差は無い。建物の壁面は見えない | REGION_MAP_EXPLORATION_SPEC.md:210 |
| サーチの輪は ×40 以上で画面より大きく見えない。境界線・エリア名の位置は広域の細かさ | REGION_MAP_EXPLORATION_SPEC.md:212 |
| 道・岩と草の境に直線が残る。水際の濡れ帯は2巡で不合格（本人の判断待ち） | runtime-state.md:55 |
| 中層棟の9〜10階は箱のまま。プラタナスの色と大きさは関連の不足 | environment-readiness.json:3786 |

### 対象外（意図的に止めているもの）

- 動き・音・サーチのゲーム性・命名・段6 は本人の再開指示まで止めている（REGION_MAP_EXPLORATION_SPEC.md:209、runtime-state.md:62）。不具合ではないので分類に入れていない。

### 記述が古いもの（1件）

- `01-inventory.md:31` は「`street-r1/measure.ps1:41` と `run-strict-queue.ps1:198` が `-WindowStyle Hidden`」と書く（12-15 時点）。現在は両方とも `-WindowStyle Normal`（ファイル更新 12-16 11:09）。この点は解消済み。残るのは上の「計測の自動判定」の未確認。

## 根拠

- 読んだ文書（行は作業ツリーの現物）: `docs/runtime-state.md`（86行）、`CONTINUATION.md`（55行）、`docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` の8節（205〜214行）、`docs/02_design/environment-readiness.json` の `residualBacklog`（3775行〜）、`.scratch/worker-dispatch/issues/01-inventory.md`（34行）、`docs/02_design/VOYAGE_SPEC.md`（57行）。
- 確認コマンド: `grep -n "36.991" docs/02_design/environment-readiness.json` → 3784 行、exit 0。`grep -n "約9〜11秒" docs/02_design/REGION_MAP_EXPLORATION_SPEC.md` → 207 行、exit 0（`grep` の対象語は「約9〜11秒」で、行の本文は 207 行の「生成の下地・気候と描画・雲は行ごとに…」の続き）。`grep -n "WindowStyle" .../measure.ps1 .../run-strict-queue.ps1` → measure.ps1:41 と run-strict-queue.ps1:198 が Normal、exit 0。
- 参照のみで、開いていない: `D:/AI-Runs/VastCore/stage9-*` の比較ページ、各 mission packet。

## 確かめていないこと

- VOYAGE_SPEC.md に「既知の問題」の節は無い（節は 1〜5）。代わりに §4 の「不足・ずれ」列を見た。
- 出典の日付が無い項目は「未記載」とした。日付は出典の文に書かれたものだけ。
- 文書の数値（9〜11秒、2.10秒、36.991 ms など）は再実行していない。Unity は動かしていない。
- `street-r1/measure.ps1` と `run-strict-queue.ps1` の草の値の判定は読んでいない（GPU の判定だけ確認）。
- 12-13 の比較 commit の中身、待ち列の各担当が今も動いているかは確かめていない（01-inventory の記録を引いただけ）。

## 次のカード案

- 降下の初回フレーム（車室中央 36.991 ms）を、枠を取って同条件で再計測する（車室直上の独立再現。CONTINUATION.md:35）。
- 路面 R1 の計測の判定に草の値と GPU 競合の確認が入っているか読んでから、再計測カードを切る。
- 段9-3 の GPU 単独計測（RES-009）を、他 Unity が無い時間に実施する。
