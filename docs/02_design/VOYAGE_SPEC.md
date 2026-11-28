# SP-022 Voyage — タイトルから飛空艇・地図・地上までの遊びの流れ

地域探索（[SP-021](REGION_MAP_EXPLORATION_SPEC.md)）の外側に、タイトル・メニュー・画面遷移・船内の拠点・音を置く。
依頼の原文と回答は [USER_REQUEST_LEDGER](../USER_REQUEST_LEDGER.md) の 2026-11-28（Voyage）。

## 1. 流れ

タイトル → 船内を一人称で歩く → 艦橋の端末を調べる → 2D 地図 → 地点を選んでダイブ → 地上（三人称）→ Esc/M で地図へ → 「船内へ戻る」（Tab）で艦橋へ。

| 段階 | 入口 | 出口 |
|---|---|---|
| タイトル | 起動。雲海の上の船を回り込んで映す。何かのキーでメニュー（つづきから・はじめから・設定・終了） | はじめから: 確認のうえ新しい保存。船へ寄って一人称へ |
| 船内 | 一人称（歩く 2.6 m/s・走る 4.5 m/s）。E で調べる・話す。Esc で一時停止 | 端末 → 地図。寝台で保存 |
| 地図 | `RegionExplorer` の 2D 画面。船の印がダイブ先へ動く（演出のみ） | ダイブ → 地上。Tab/Backspace/Select → 艦橋 |
| 地上 | 既存の三人称移動。F 乗り降り・B バギー呼び・V ドローン・M 地図 | M/Esc → 地図 |

一時停止は Pause・Settings・Confirm を重ねる。会話中は時間を止めない。保存は自動（120 秒ごと・端末を出る時）と寝台。

## 2. 決まっていること（2026-11-28 本人回答）

| 項目 | 決定 |
|---|---|
| 船内の視点 | 一人称（地上は三人称のまま） |
| 船の作り | コンテナを組んだノマド風の拠点をコードで組む。部屋: 艦橋・厨房と食堂・居住・格納庫・倉庫・展望デッキ・シャワー |
| タイトル | 雲海の上の飛空艇。開始で船へ寄る |
| 地図上の船 | 印のみ。移動は演出 |
| 保存 | 自動保存。タイトルに つづきから/はじめから/設定/終了。寝台で手動保存 |
| ロボット | 案内ドローン・整備ロボ（車輪）・在庫ロボ・調理ロボ。会話文は仮の文で `Resources/Voyage/Dialogue/*.json` で差し替え。新しい固有名・過去の出来事を作らない |
| 選択肢の効果 | 既存の機能だけに効かせる（ドローンの周回、次のダイブでバギー、地図の表示、音楽）。料理は会話と演出のみ |
| 音 | 所有素材 + CC0 + Pixabay。合成の効果音は使わない（本人「合成だとサイン波っぽいのでだめ」）。曲は聴き比べで全 10 場面とも合成に決めた |
| 画像 | ロゴは「積み荷の刷り込み」（ステンシル文字＋コンテナの隅金具、[想定](https://claude.ai/artifact/7a1b1vFjTtLG21tPNCRwZZ) の A）。取得は OFL 書体 1 つだけ許可（Kenney Input Prompts は不許可。キーの形は自前） |

## 3. 構成

- アセンブリ `Vastcore.Voyage`（`Assets/Scripts/Voyage/`）は `Vastcore.RegionMap` の上位。下位からは `RegionHost`（静的な切替）だけを見せ、逆参照しない。表は [ASSEMBLY_ARCHITECTURE](ASSEMBLY_ARCHITECTURE.md) 10節。
- 入口シーン `Assets/Scenes/Voyage.unity`（ビルドの先頭）。`Vastcore/Voyage/Create Or Update Voyage Scene` が作り直し、模型（ModernCity・CNT）を欄へ入れる。
- 音: `VoyageAudio` が cue 名で `Resources/GameAudioLocal/` → `Resources/GameAudio/` の順に探す（`_01`〜`_16` は揺らぎ）。無ければ鳴らさない。公開する音は `Assets/Audio/CC0`・`Assets/Audio/Generated`、所有・Pixabay は gitignore の `Assets/Audio/Local`。出所は [Assets/Audio/SOURCES.md](../../Assets/Audio/SOURCES.md)。
- 画像: `Resources/Voyage/UI/`（ロゴ・行動と部屋の印・話し相手の顔・キーの形）。`VoyageUiImport` が Sprite（mipmap なし・無圧縮、keycap は 9 分割）で取り込む。リポジトリ外の `D:\AI-Runs\VastCoreoyage	ools\make_ui_images.py` が線画を描き、ロゴの文字は Big Shoulders Stencil（OFL 1.1、google/fonts。書体ファイルはリポジトリに入れない）で描き出す。
- 環境の切替: `VoyageSoundscape` が場所（タイトル・船内の部屋・地図・地上の生物群系）から曲と環境音の重みを決め、曲は 4.5 秒、環境音は 2.5 秒で重ねて入れ替える。

## 4. 全体工程

| 段 | 現在地 | 不足・ずれ | 次の一手（誰が） |
|---|---|---|---|
| 1 流れ（タイトル〜地上〜戻る） | 2026-11-28 撮影 21 枚で一巡（例外 0、部屋名の切替・端末→ダイブ→地図→船内→外観まで） | 地上は RegionMap の三人称のまま | 本人: 手で遊んで操作感を確かめる |
| 2 船内の作り込み | 7 部屋・小物・照明・外装。キーボード等の大きさ、合板の木目、尾翼の形を撮影で直した | 部屋ごとの生活感の追加は撮影の範囲外 | 本人: 見て足りない部屋を挙げる |
| 3 ロボットと会話 | 4 体・巡回・選択肢・効果。調理ロボの前で会話と選択肢を撮影で確認 | 残り 3 体の会話は撮影していない | Claude: 次の撮影で 3 体を足す |
| 4 音 | 効果音・環境音・UI 音・声を配置。曲は全 10 場面とも合成（本人の聴き比べ）。川・水・タイル・格子の足音は別セッションが Local に補充 | 手で遊んでの音量の釣り合いは未確認 | 本人: 遊んで気になる音を挙げる |
| 5 画像 | ロゴ（案 A）・行動と部屋の印・話し相手の顔 4・キーの形・地図の船の印を組み込み、撮影で確認 | アプリのアイコン（ProjectSettings）は未設定 | 本人: 要否を決める |

## 5. 確かめ方

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.3.6f1\Editor\Unity.exe" -projectPath . -executeMethod Vastcore.Voyage.Editor.VoyageSmoke.RunFromCommandLine -voyageOut D:/AI-Runs/VastCore/voyage-shots/run5
```

タイトルから地上へ降りて戻るまで 21 枚を撮り、`log.txt` に各段の状態を書き、撮り終えると Editor を閉じる。保存は `voyage-save-smoke.json` を使い、本人の保存を上書きしない。
