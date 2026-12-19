# HK-VC-101 結果

Status: done
実行: claude-haiku-5-5 2026-12-20 05:06 JST / 基準 commit a0786574

## 結論
探索一巡の5段階（地図・サーチ・降下・地上の移動・帰還）すべてに遷移と ファイル:行 がある。状態の正は `RegionWorldMode`（Overview2D / Diving / DroneRecon3D / OpenWorld3D / Ascending）と `RegionExplorer` の `HasOpenCard`・`_rules`。発見済みの保存・復元は RegionExplorer の中では呼ばれず、`VoyageFlow.cs` の 1446 行（保存）と 687 行（復元）だけが呼ぶ。

## 状態

| 状態 | 正の所在 |
|---|---|
| タイトル | `docs/02_design/VOYAGE_SPEC.md` 12行の記述のみ。コードは未確認 |
| 船内（一人称） | `VoyageFlow`。未確認（今回は読んでいない） |
| 地図（2D） | `RegionWorldMode.Overview2D`（`RegionWorldSession.cs:456` FinishOverview） |
| サーチ結果カード | `RegionExplorer` の `HasOpenCard`（カード表示中） |
| 降下準備 | `RegionWorldMode.Diving` + `_terrainPreparation`（コルーチン `PrepareDive`） |
| 降下中 | `RegionWorldMode.Diving` + `DiveTransitionController.IsTransitioning` |
| 地上（徒歩・乗物） | `RegionWorldMode.OpenWorld3D`（`RegionLocomotion.EnterOpenWorld`） |
| ドローン上空 | `RegionWorldMode.DroneRecon3D`（`EnterDroneView`） |
| 帰還中 | `RegionWorldMode.Ascending` |
| 洞窟内 | `RegionHost.InsideCave`（地上の中の状態。未確認の細部あり） |

## 遷移の表

| 元 | 操作 | 先 | 処理（ファイル:行） |
|---|---|---|---|
| 地図 | 地図を左クリック | 地図（カーソル移動） | `RegionExplorer.cs:1556` HandlePointer |
| 地図 | 矢印キー | 地図（カーソル移動） | `RegionExplorer.cs:1609-1613` HandleKeys → `MoveCursor` 1033 |
| 地図 | Space / Enter（カード無し） | サーチ | `RegionExplorer.cs:1593-1597` → `SearchAtCursor` 1055 |
| 地図 | Gamepad West | サーチ | `RegionExplorer.cs:1641` |
| サーチ | 結果 Found | サーチ結果カード（`HasOpenCard`） | `RegionExplorer.cs:1067-1069` → `ShowCard` |
| サーチ | 結果 Strong / Faint / None | 地図（メッセージのみ） | `RegionExplorer.cs:1072-1079` |
| サーチ（遠征規則） | 日数を使う | 地図（終了時は `ShowEnd`） | `RegionExplorer.cs:1087` SearchOnExpedition |
| 地図 | Enter（カード開）/ F | 降下（地上） | `RegionExplorer.cs:1591`・`1596` → `DiveToFocusedOrCursor` 732 → `DiveToOpenWorldAtCursor` 446 |
| 地図 | Gamepad South | 降下（地上） | `RegionExplorer.cs:1639` → `DiveToOpenWorldAtCursor` 446 |
| 地図 | 地点へのファストトラベル | 降下（地上） | `RegionExplorer.cs:719` FastTravelTo → `RegionWorldSession.cs:144` |
| 地図 | R / Gamepad North | 降下（ドローン・全画面） | `RegionExplorer.cs:1592`・`1640` → `DispatchDroneAtCursor` 453 → `RegionWorldSession.cs:150` StartDiveToDrone |
| 地図 | P / Gamepad RB（PiP） | 地図のまま（PiP 小窓） | `RegionExplorer.cs:1590`・`1642` → `RegionWorldSession.cs:249` ToggleDronePiP |
| 降下準備（地図） | 準備完了 | 降下中 | `RegionWorldSession.cs:318` PrepareDive → `DiveController.BeginDive` 393 |
| 降下中 | 完了（enterGround） | 地上 | `RegionWorldSession.cs:376-384`（`Mode = OpenWorld3D` は 380） |
| 降下中（ドローン） | 完了（EnterDroneView） | ドローン上空 | `RegionWorldSession.cs:366-367`・`404-409` |
| 降下準備・降下中 | ReturnKey（Esc / M / Gamepad East） | 地図（取消） | `RegionWorldSession.cs:681` → `AscendToOverview2D` 165 の Diving 分岐（167-175） |
| 地上 | V / Gamepad North | 降下準備 → ドローン上空 | `RegionWorldSession.cs:789-791` → `ToggleDroneAndOpenWorld` 213-223、`BeginGroundApproach` 226 |
| ドローン上空 | V / Gamepad North | 降下準備 → 地上 | `RegionWorldSession.cs:213` 第2分岐 244 PrepareDive（OpenWorld3D, fromDrone） |
| 地上 | F（乗降）/ B（バギー）/ Space（跳ぶ） | 地上（乗物の状態のみ変化） | `RegionLocomotion.cs:1032`・`1035`・`245` |
| 地上 / ドローン上空 | ReturnKey（Esc / M / Gamepad East）、「2D 地図へ戻る」 | 帰還中 | `RegionWorldSession.cs:785`（3D ホットキー）・`764`（UI ボタン）→ `AscendToOverview2D` 165、Mode=Ascending は 200 |
| 帰還中 | 上昇完了（FinishOverview） | 地図 | `RegionWorldSession.cs:208-209` BeginAscend → 完了 `FinishOverview` 454-456 |
| 地上 / ドローン上空 | 船内へ戻る（即時） | 地図（演出なし） | `RegionWorldSession.cs:269` ReturnToOverviewImmediate ← `VoyageFlow.cs:745` |
| 地上 | ワークハブ確認地点へ戻る | 帰還中 | `RegionExplorer.cs:946` ReturnToWorkHubSite → `AscendToOverview2D` |

## 発見済みの保存と復元

| 関数 | 呼び出し元 | 時点 |
|---|---|---|
| `ExplorationSession.SaveDiscoveredIds` / `SaveDiscoveredDungeonIds`（`Core/ExplorationSession.cs:202,209`） | `VoyageFlow.cs:1446-1447` | 保存の時点（この箇所の前後の契機は未確認） |
| `RegionExplorer.RestoreDiscoveries`（`RegionExplorer.cs:674`） | `VoyageFlow.cs:687` | 復元の時点（同上、未確認） |
| `RegionExplorer` 自身からの `SaveDiscoveredIds` 呼び出し | 無し | — |

## 入口（通し試験で外から入れられそうな公開操作）

| 入口 | ファイル:行 | 用途 |
|---|---|---|
| `MoveCursor(x, y)` | `RegionExplorer.cs:1033` | カーソル |
| `SearchAtCursor()` | `RegionExplorer.cs:1055` | サーチ |
| `SetView(zoom, mapX, mapY)` | `RegionExplorer.cs:1299` | 表示 |
| `SetRules(SearchRules)` / `RestartExpedition()` | `RegionExplorer.cs:1139` / `1148` | 規則・遠征 |
| `ReadClue(clue)` | `RegionExplorer.cs:1163` | 手掛かり |
| `NextRegion` / `NextStyle` / `NextCloudOpacity` / `NextAreaDisplay` | `RegionExplorer.cs:1238` / `1248` / `1264` / `1273` | 表示切替 |
| `ShowWholeRegion` / `ShowFullWidth` | `RegionExplorer.cs:1282` / `1290` | 表示範囲 |
| `NextListFilter` / `OpenDiscovered(site)` / `CloseCard` | `RegionExplorer.cs:2398` / `1048` / `1041` | 一覧・カード |
| `DiveToOpenWorldAtCursor` / `DiveToFocusedOrCursor` / `FastTravelTo` | `RegionExplorer.cs:446` / `732` / `719` | 降下 |
| `DispatchDroneAtCursor` | `RegionExplorer.cs:453` | ドローン |
| `OpenFootpath` / `OpenAlpineRiver` | `RegionExplorer.cs:460` / `496` | 別の画面への入口（未確認の細部あり） |
| `RestoreDiscoveries` / `DiscoverFromWorld` | `RegionExplorer.cs:674` / `694` | 発見の復元・追加 |
| `WorldSession.StartDiveToOpenWorld` / `StartDiveToDrone` / `AscendToOverview2D` / `ToggleDroneAndOpenWorld` / `ToggleDronePiP` / `ReturnToOverviewImmediate` | `RegionWorldSession.cs:138` / `150` / `165` / `213` / `249` / `269` | 3D 側の遷移 |
| `DiveTransitionController.BeginDive` / `BeginAscend` / `BeginGroundApproach` / `Cancel` | `DiveTransitionController.cs:53` / `82` / `109` / `137` | 遷移の演出 |

注: `RegionExplorer.Update` は `_worldSession.Mode != Overview2D` のとき地図の入力を止める（`RegionExplorer.cs:1022`）。

## 状態遷移（Mermaid）

```mermaid
stateDiagram-v2
    [*] --> Overview2D
    Overview2D --> Diving : F / Enter / GamepadSouth / R（ドローン）
    Diving --> OpenWorld3D : BeginDive 完了
    Diving --> DroneRecon3D : ドローン降下の完了
    Diving --> Overview2D : ReturnKey（取消）
    OpenWorld3D --> Diving : V（ドローンへ）
    DroneRecon3D --> Diving : V（地上へ）
    OpenWorld3D --> Ascending : ReturnKey
    DroneRecon3D --> Ascending : ReturnKey
    Ascending --> Overview2D : FinishOverview
    OpenWorld3D --> Overview2D : ReturnToOverviewImmediate（船内へ）
```

## 根拠

- 行番号: 上の表の各行。`RegionWorldSession.cs` の 138・150・165・200・213・269・305・358・380・409・456、`RegionExplorer.cs` の 446・453・674・694・719・732・946・1055・1556・1593・1639 は PowerShell の `Get-Content` で該当行を開き、メソッド名・代入文と一致することを確かめた（確認コマンドの終了コード 0）。`RegionLocomotion.cs:1032` も同様に確認。
- 検索: `Grep` で `Dive|Ascend|RegionWorldMode|SaveDiscoveredIds|RestoreDiscoveries` を `Assets/Scripts/RegionMap` と `Assets/Scripts` に当てた。`RegionWorldMode` の参照は多数で、出力は長すぎたためツールの保存先に退避した。
- `VOYAGE_SPEC.md:8, 12-15` の画面遷移の記述（タイトル→船内→地図→地上→M/Esc→地図→艦橋）。

## 確かめていないこと

- タイトル・船内（`VoyageFlow`）の状態と遷移は読んでいない。表の「タイトル」「船内」行は仕様書の記述のみ。
- `SaveDiscoveredIds` / `RestoreDiscoveries` が `VoyageFlow` 内のどの契機（保存ボタン・寝台・起動時など）で呼ばれるかは未確認。
- `RegionLocomotion.cs:477` の `R` キーの用途、洞窟内（`RegionHost.InsideCave`）の遷移の細部は未確認。
- `OpenFootpath` / `OpenAlpineRiver` の遷移先の画面は未確認。
- 実行時の挙動（Unity は開いていない）。表はコードの記述上の遷移であり、通し試験で動くかは未確認。

## 次のカード案
1. `VoyageFlow` の保存・復元の契機（1446・687 行付近）と、タイトル・船内の遷移を書き出すカード。
2. `RegionLocomotion` の操作（R・乗降・バギー）と洞窟内の遷移を書き出すカード。
