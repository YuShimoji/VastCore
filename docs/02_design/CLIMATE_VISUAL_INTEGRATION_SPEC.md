# Climate Visual Integration 仕様書

- **最終更新日時**: 2026-03-08
- **ステータス**: Draft
- **難易度**: 低〜中
- **前提**: Phase C 完了

---

## 1. 目的

既存の ClimateSystem が算出する気候データ（温度・湿度・風・季節）を、
テレインの視覚表現にリアルタイム反映する。
ClimateSystem 自体は改変せず、一方向のデータブロードキャストで実現する。

---

## 2. 既存インフラ

| コンポーネント | 状態 | 役割 |
|--------------|------|------|
| ClimateSystem | 動作中 (LEGACY マーク) | GetClimateAt(Vector3) → ClimateData |
| ClimateData | 動作中 | 11フィールド構造体 (温度/湿度/風/季節等) |
| TerrainTexturingSystem | 動作中 | 高度/傾斜ベース4層テクスチャ + BiomePreset 色調 |
| BiomeMaterialSettings | 動作中 | terrainTint, ambientColor |
| ClimateTerrainFeedbackSystem | スタブのみ | ハードコード値を返す (未実装) |

---

## 3. アーキテクチャ

```
ClimateSystem.GetClimateAt(pos)
        |
        v
ClimateVisualBridge (新規 MonoBehaviour)
        |
        +---> Shader.SetGlobalXxx()       -- 気候ユニフォーム
        +---> MaterialPropertyBlock       -- タイル別色調
        +---> ParticleSystem              -- 天候パーティクル
        +---> URP Volume                  -- フォグ密度/色
```

**設計原則**: ゼロカップリング。ブリッジが存在しなくても既存システムに影響なし。

---

## 4. フェーズ分割

### Phase V1: Shader Globals (3h)
- ClimateVisualBridge MonoBehaviour 作成
- OnClimateDataUpdated / OnSeasonChanged にサブスクライブ
- 以下のグローバル変数をブロードキャスト:
  - `_VCTemperature` (float, -50~50)
  - `_VCMoisture` (float, 0~5000)
  - `_VCHumidity` (float, 0~100)
  - `_VCWindDirection` (Vector4)
  - `_VCWindSpeed` (float)
  - `_VCSeasonProgress` (float, 0~1)

### Phase V2: テレイン色調 (4h)
- 季節 → terrainTint マッピング (春:緑/夏:深緑/秋:橙/冬:白)
- TerrainTexturingSystem の Snow レイヤー閾値を温度連動に変更
  - 現在: 固定高度 120-300m
  - 変更後: `snowLine = baseAltitude - temperature * factor`

### Phase V3: 風アニメーション (6h)
- 草/植生用頂点シェーダー作成
- `_VCWindDirection` / `_VCWindSpeed` で頂点オフセット
- 高さに比例した揺れ強度

### Phase V4: 天候パーティクル (8h)
- 雨: humidity > 閾値で ParticleSystem 有効化、rate = humidity 連動
- 雪: temperature < 閾値で切り替え
- 砂塵: 砂漠バイオーム + windSpeed > 閾値

### Phase V5: フォグ (10h, オプション)
- URP Volume Profile の Fog 密度を moisture 連動
- Fog 色を temperature + 季節で変化

---

## 5. リスク

- ClimateSystem が LEGACY マークだが機能は完全。本仕様で依存しても問題なし
- ClimateTerrainFeedbackSystem のスタブは本仕様では不要（一方向ブロードキャストのため）
- Phase V3 以降はカスタムシェーダーが必要。URP ShaderGraph または HLSL

---

## 6. 完了条件

- [ ] Phase V1: 任意のシェーダーで `_VCTemperature` が読めること
- [ ] Phase V2: 季節変化でテレイン色が変わること
- [ ] Phase V3: 風速に応じて草が揺れること
- [ ] Phase V4: 気候条件に応じて天候が変化すること

## 7. 地上景観の気象パッケージ

2026-11-28 の依頼は、街路から地平線まで地形と気象で縮尺を見せること、複数の天候を組み替えられること、今回外した案を次の自然地形パッケージへ残すこと。`Packages/com.vastcore.weather` はシーンで気象の位置・向き・時刻を指定する。1 Unity unit を 1 m として扱う。上記の ClimateSystem 接続と地域探索への取込は別工程。

| プリセット | 地形と気象の組み合わせ | 画面で確かめること |
|---|---|---|
| 街路・局地雷雨 | 側溝脇の水たまり。短い時間で通過する雨域を雨脚・滴・雷・濡れに共有 | 同じ角度で接近前・降雨中・通過後を比べる。雨域外は乾き、通過後は波紋が消えて水が残る。[気象庁の局地的大雨](https://www.jma.go.jp/jma/kishou/know/yougo_hp/kousui.html)・[雨滴の着水実験](https://pure.tue.nl/ws/files/1414355/Metis133016.pdf) |
| 山岳の谷霧 | 冷えた空気が流れ込む夜明けの谷。高さの異なる霧の体積を谷筋に置く | 尾根の重なり、谷底の霞、霧の中に入ったときの視程。[NWS](https://www.weather.gov/safety/fog-mountain-valley) |
| 海・山の向こうの積乱雲 | 共通の塔・かなとこを対岸と稜線裏に配置。雨脚は塔の下 | 遠方の地形が雲底を隠し、雲頂と風下のかなとこで高さ・向きが分かる。[気象衛星センターの対岸写真とレーダー](https://www.data.jma.go.jp/mscweb/ja/prod/pattern_04.html) |
| モーニング・グローリー | 低い海岸の夜明け。先頭ロールは長さ 106 km、幅 1.82 km、厚さ 1.12 km。約 12 m/s で軸に直交して進む | 地平線と雲底の間に空があり、斜めから先頭と後続を読める。[現地観測と写真](https://www.meteo.physik.uni-muenchen.de/~roger/AustralianProjects/TheMorningGlory/TheMorningGlory.html) |
| 創作・稜線の雲帯 | 高さの違う3つのレンズ状の帯。輪郭を山に留め、内部の流れる向きを層ごとに変える | 帯に厚みを持たせ、地形への固定と内部の流れが別々に見える。[山岳波に伴うレンズ雲](https://www.weather.gov/abq/features_acsl) |
| 大平原・スーパーセル | 傾いた回転上昇流、底の低い雲、風下側の雨脚を分ける。手前に道と電柱 | 視点を変えても非対称な構造と地上の縮尺が読み取れる。[NWS の構造と写真](https://www.weather.gov/spotterguide/supercell2) |

### Unity で使う

- `Vastcore > Weather > Open Environment Sample` から開き、Play で地点、3視点、晴天比較、seed、時刻を切り替える。`Street thunderstorm` は 42 秒で街路に雨が入り、77 秒で水たまりが残る。`Play time` を押すと時刻が進む。
- 自分のシーンでは `WeatherField` に `WeatherPreset` を設定する。サンプルカメラの Inspector で Site を変え、`Vastcore > Weather > Save Current Preset` で編集できる Asset を作る。体積の位置・寸法・向き・密度と、雨域の範囲・移動・乾燥時間を組み替えられる。URP カメラで Depth Texture を有効にし、不透明パスの後に深度をコピーする。雨滴を表示するカメラと太陽を割り当てる。`WeatherPuddle` は側溝などの平らなくぼみに置き、サイズと参照する `WeatherField` を設定する。
- 既存の Weather Maker 8.0.4 には濡れ・雨ゾーン・嵐のデモがある。導入済み端末で比較できる。気象パッケージは形・遮蔽・通過を複数視点から確かめるために配置可能な体積を使う。背景素材は視点が固定された遠景、Weather Maker は既設の空と一般天候を使う構成の候補。

### Unity の結果と次の素材

- Unity 6000.3.6f1／URP／Direct3D 11 で7プリセットを撮影した。各地点で同じ視点の晴天と気象あり、追加2視点、街路の降雨前後と遠景の時刻差を比較。Play Mode はメニューから開き、街路の降雨・残留濡れと、seed 53 のモーニング・グローリーへの切替を確認した。[構図ラフ・初回と最終の画面・計測](<D:/AI-Runs/VastCore/weather-environments/index.html>)
- 初回のスーパーセルは手前の電柱に重なった。体積の入口も不透明物の深度と比べて遮蔽を直した。積乱雲は雲塔を太くして対岸と稜線に重ね、谷霧は斜面の境で薄くした。雨脚のサンプル数を8〜16に絞り、同じ街路画面で雨脚と波紋の両方を確認した。
- 1600×900、RTX 4060 Ti で晴天に対する増分は0.62〜3.40 ms、場面生成は9.87〜40.41 ms。カメラ描画と同期ピクセル読み戻しの中央値を7回から計算。Player のGPU計測と実地形での性能は未確認。
- 差が大きいのは低い視点での街路の建物反射、後続ロールが先頭の陰に入る角度、スーパーセルの渦と雨脚の内部の濃淡。次は側溝の低点と反射対象を持つ舗装、ロールの間隔を変えた別の海岸、雲の内部の陰影と雨脚を比較する。次の自然地形でも晴天／気象ありを同じ視点で撮り、近景の材質不足と遠景の輪郭・遮蔽不足を特定してから素材を加える。

### 自然地形へ持ち越す候補

- 雨の次は舗装の低点・側溝から水たまりを配置する仕組み、植生や崖の湿り、雨陰・風上斜面の霧。海岸では海霧と雨の境界を試せる。必要な地形入力は高さ、低点、風上の遮蔽、水域の外洋への接続。[自然地形パッケージ](NATURAL_ENVIRONMENT_PACKAGES_SPEC.md)
- 雪と吹雪は降下・堆積・融雪の時間差、砂埃と砂嵐は乾いた地表・吹き出す位置・視程を設計する候補。ひょう、海上の渦状の雲、雷鳴は別の拡張候補。地域の2D雲に出す段階では、地上と同じ気象の位置・範囲・風向・時刻を渡す。

## 8. 街路・局地雷雨の写実化

起点は `f3ffbd5`。本人所見「一応形にはなっていますが、明らかにローポリ感があり、写実的な表現にはなっていません。また参考画像もないので調査・分析・設計のループが回っていないと思います。」実写と映像を近・中・遠で照合し、本人が A 側溝と水たまりを選択した。B 交差点と雨域の境界は比較案として残す。[出典付き実写・映像、ラフ、Unity 比較](<D:/AI-Runs/VastCore/weather-environments/street-realism/index.html>)

| 再利用するもの | 配置・接続の条件 |
|---|---|
| `Vastcore/Weather/Street Paving` | Asphalt010 と PavingStones073 の色・GL 法線・粗さをメートル単位で貼る。区画の四隅で `WeatherField.WetnessAt` を取り、色・粗さ・空の弱い反射に補間する。側溝に沿った濡れには、必要に応じて水面と同じ反射画像のぼけた値を重ねる。既存の sRGB 登録の法線と粗さはシェーダーで元の値へ戻す。[素材の出所](../../Assets/Resources/MapGenerator/Textures/texture-source.json) |
| `WeatherPuddle` の `Ground Defines Shore` | オブジェクトの高さを満水時の水平水位に置く。四辺が不透明の舗装で囲まれる範囲を選び、カメラの Depth Texture を有効にする。路面より低い箇所に水が現れ、濡れが減ると `Drawdown Meters` の範囲で水位が下がる。反射カメラを使うサンプルは水面の向きと視点を合わせ、撮影範囲を近所の街並みに絞る。 |
| 街路の部品 | Modern City の入口・窓・庇、排水格子を使用。建物の足元は歩道高に合わせ、隣の建物と奥行きに差を付ける。主視点に近い建物は室内を含む立体を使い、遠い街区は輪郭と窓の明暗を残した軽い形状でつなぐ。 |

A のサンプル固有の値は、道路の横断勾配1.35%、歩道高0.145 m、近い縁石は1.25 m間隔で継ぎ、道路側の角を28 mmの高さで面取り。水たまり中心 X −5.05 m／Z −25.5 m、満水時の水位 −0.028 m、最大水位低下0.013 m。反射は主な水たまりと周囲の濡れで1枚を共有し、1600×900では640×360、描画距離56 m。カメラ・水位・時刻に応じて更新し、固定状態では結果を再利用する。

Unity の入口は `Vastcore > Weather > Open Environment Sample`。街路の近景、目の高さ、上からの3視点を、seed 17、太陽高度26°で固定した。晴天、雨域内42秒、通過後77秒をそれぞれ揃える。`Vastcore.Weather.Editor.WeatherReview.CaptureStreetComparisonFromCommandLine` は `-weatherOut` に両版の画像、カメラ設定、同期計測、反射と雨脚を外した比較を出す。

低い視点では水際に沿って窓と庇が反転し、42秒に細かな波紋、77秒に波紋の消えた反射が見える。店の入口、窓奥の床と階段に厚みがあり、雨脚を入れると奥の舗装の輝度が手前より大きく変わる。実写との差は、縁石の欠け・濡れむら・飛沫の少なさと、遠い建物列や雨雲の均質さ。上空からは試作街区の端も見える。反射を入れた後、奥の建物を軽くし、近景の水際に濡れと石の継ぎ目を加えた。次の場面でも無地の材質を当てた画面で輪郭と接地を確かめ、形の不足と素材の不足を個別に直す。

低い視点の同条件計測は、晴天2.76 → 7.37 ms、雨中5.71 → 15.47 ms、通過後2.40 → 11.71 ms。雨中、反射なし7.11 ms、固定カメラで反射を再利用すると6.93 ms。Unity 6000.3.6f1／Direct3D 11／RTX 4060 Ti／1600×900。同期読み戻し込みの7回の中央値で、Player の GPU 時間は未計測。[3視点の原寸画像・計測表](<D:/AI-Runs/VastCore/weather-environments/street-realism/index.html#results>)

谷霧では、谷の断面と前・中・奥の尾根を先に選び、霧の上面と斜面の遮蔽を比べた。結果は下記。海岸では、岬・水際・対岸の輪郭が重なる地点を選び、同じ雲を違う距離の稜線で隠して比較する。[自然地形パッケージ](NATURAL_ENVIRONMENT_PACKAGES_SPEC.md)

## 9. 山岳の谷霧の写実化

本人選択は A 山腹から谷の断面。Kienberg の霧と斜面の境、Shenandoah の尾根の重なり、Tuckaleechee と Sparks Lane の谷床の目印を参照した。[実写の出典・完成想定・同一カメラ比較](<D:/AI-Runs/VastCore/weather-environments/valley-fog-realism/index.html>)

| 再利用するもの | 配置・接続の条件 |
|---|---|
| `Vastcore/Weather/Valley Surface` | Forest Floor と Mossy Granite Outcrop の色・GL 法線・粗さをメートル単位で使う。既存の地表画像を流用し、斜面と植生の被覆率で配分する。URP が SSAO 用の深度・法線パスを使う場合は、地表と植生を `DepthNormalsOnly` に描画する。カメラの深度で霧の積分を止め、近景を霧で覆わない。 |
| `WeatherShape.StratifiedFog` | 谷底と尾根を先に作り、谷筋に霧体積の長軸を合わせる。底側に濃度を寄せ、位置・寸法・密度・上面の揺らぎを調整する。霧あり／なし、地形を無地にした画面を同じカメラで比べる。 |

A の固有値は体積の中心 (−140, 154, 5190) m、寸法 5600 × 356 × 17350 m、密度補正前の消散係数 7.1 km⁻¹。谷底のくぼみと左右の支尾根を別の位置に置き、Z=7900 m の中央区間（X=±1200 m）の最低標高は426 → 140 m。比較は山腹、地表2.2 mの谷床、対岸を seed 17、12秒、垂直画角49°で撮影。太陽方向を固定し、環境光と距離霞は谷に合わせた。

`Vastcore > Weather > Open Environment Sample` から Play、`Mountain valley fog` に切り替え、山腹・谷床・谷床の霧なしを確認。再撮影は `Vastcore.Weather.Editor.WeatherReview.CaptureValleyComparisonFromCommandLine` に `-weatherOut` を渡す。Unity 6000.3.6f1／Direct3D 11／RTX 4060 Ti／1600×900、同期読み戻し込み7回の中央値は山腹の霧あり3.79 → 2.69 ms、谷床6.50 → 4.47 ms。場面生成47.65 → 798.22 ms。Player の GPU 時間は未計測。

谷床の霧ありで約29 mの枝葉と106 mの木が読め、約221 mは樹冠の輪郭が残る。約434 mと726 mは霧なしでも地形が一部を遮る。海岸で素材を選ぶ際も、岬と対岸の輪郭を無地で先に確認し、水際の岩や植生を遮蔽と縮尺に効く場所に配置する。

山腹では広葉樹の複数の葉群と針葉樹の段状の枝を重ねる。固定の山腹地点から約645〜955 mにかけて、簡略樹形の比率を上げる。再利用時は先に同配置の詳細・簡略メッシュで輪郭と奥行きを比較する。露岩は斜面で途切れる数か所に分け、小片を添え、既存の苔岩色を三方向投影する。霧は一体積のまま、中腹側の上端に薄い流れを作る。

再撮影の `-weatherRefinement` は前版9acbb02、現版、山腹の追加樹林を全て簡略化した状態を同条件で出力する。露岩と霧上端の入切、霧の12秒・36秒も出力する。前版の再現9枚と現版の霧なし谷床は前回の画像に全画素一致。山腹の追加樹林は詳細試写1,158,396 → 現版617,917三角形、同じ配置の全簡略は170,292。近景の葉先、岩の割れ目、浮いた霧の高さにはラフとの差が残る。[今回の比較と負荷](<D:/AI-Runs/VastCore/weather-environments/valley-fog-realism/index.html#refinement>)

通常メニューの Play 検証は `Vastcore.Weather.Editor.WeatherReview.VerifyValleyPlayFromCommandLine` に `-batchmode -weatherOut <出力先>` を付けて実行できる。Play 後に登録メニューから作った場面で3視点・霧なし、街路の降雨と通過後、海上の積乱雲と谷霧への復帰を確認した。[Play の画像と結果](<D:/AI-Runs/VastCore/weather-environments/valley-fog-realism/index.html#refinement-play>)

## 10. 積乱雲と体積雲の立体化・極限陰影・HDRワールド照明連携（2026-11-30）

`Packages/com.vastcore.weather/` の体積雲表現（`CumulonimbusAcrossSea`・`CumulonimbusBeyondRidge` を中心に、`GreatPlainsSupercell`・`MorningGlory`・`RidgeCloudBands`・`StreetThunderstorm` の各雲形）を、旧2オクターブ雑音の均一な塊から多層散乱・自己陰影・対流運動を持つ立体積雲およびワールド全体の HDR コントラスト連携へ刷新した（`ValleyFog` と `StratifiedFog` は変更せず非回帰を維持）。

- **シームレス 3D ノイズ生成（`WeatherCloudNoise.compute` / `WeatherCloudNoise.cs`）**: 起動時に GPU Compute Shader で周期境界の `128^3` 3D Perlin-Worley + 先鋭化 Worley（`pow(..., 0.85)` によるカリフラワー境界強調）形状テクスチャ（`GenerateShape`）と、`32^3` 高周波 Worley＋疑似 Curl 乱流テクスチャ（`GenerateDetail`）を生成・キャッシュする。Editor から PlayMode への遷移で GPU バッファが再生成された場合も `IsCreated()` を検査して即座に再構築する。
- **単一統合 `CumulonimbusSuper` と極限多段散乱（`Volume.shader` / `WeatherPreset.cs`）**: 分割ボック構成から単一統合ボックスの `WeatherShape.CumulonimbusSuper`（`shape == 9`、連続対流斜塔＋右方向へ広がるかなとこ＋微小ベール雲・84ステップ・周辺積雲 `CumulusField`＋暗色 `RainCurtain`）へ転換し、上部のかなとこが下部の塔体と嵐心へ直接自己影を落とすようにした。8段の実寸光線マーチ（非等方スケールを保つ `_WeatherSun` 行列変換）・微細勾配法線（`microSlope`）・2タップ上向き空遮蔽・高度別大気霞・Beer-Powder・Dual-Lobe Henyey-Greenstein 位相・HDR ラジアンス出力（`_CloudHDR`）・内部雷発光を組み合わせ、Round 4 調整により `CumulonimbusAcrossSea` で全画面輝度 `p50=111.4 / p99=234.9 / std=35.5`（目標 `target.png`: `p50=111.9 / p99=234.6`）へ収束させた。
- **ワールド照明・空・地形/海面・URP ACES 連携（`SampleSky.shader` / `SampleSurface.shader` / `WeatherSampleGeometry.cs` / `WeatherField.cs` / `WeatherEnvironmentSample.cs`）**: `Vastcore.Weather.asmdef` に URP Runtime 参照を追加し、積乱雲・風系サンプル限定（`IsDramaticCloudSite`）で URP `Volume`（`ACES` Tonemapping・`ColorAdjustments`・`SplitToning`・`Bloom`・`Vignette`）および HDR 出力（`_WeatherCloudHDR`）を有効化した（`StreetThunderstorm` と `MountainValleyFog` は `renderPostProcessing = false` / `_WeatherCloudHDR = 0` で非回帰）。`WeatherField` が積乱雲の座標・強さ（`_WeatherCloudShadow` / `_WeatherCloudShadowStrength`）をグローバル配信し、`SampleSky.shader` の Rayleigh＋Mie HDR 空・流れる高層巻雲と、`SampleSurface.shader`＋`WeatherSampleGeometry.cs` の稜線 FBM 山岳・地形落影・4オクターブ Fresnel 海面・HDR 水面閃光を雲のコントラストと同期させた。
- **生きた対流運動・画面操作・Unity 検証**: 積乱雲・スーパーセル・ロール雲・レンズ雲で上昇対流・頂部放射発散・かなとこ高度シア・Curl ドメインワープおよび移動ドリフトを有効化し、72秒間で29.4%の画素変化（全体平均RGB差 9.40 / 上部領域 11.64）を確認した。`WeatherEnvironmentSample` は PlayMode 自動進行・速度切替（`1x / 4x / 12x`）・太陽切替（`3/4 Day / Noon / Golden / Backlit`）・`Dramatic Grade` 切替を備える。入口は `Vastcore > Weather > Open Cumulonimbus Sample`（および `Open Environment Sample`）。`CaptureCumulonimbusComparisonFromCommandLine`（Unity 6000.3.6f1 / D3D11 / RTX 4060 Ti / 1600×900 同期ReadPixels込み中央値: `CumulonimbusBeyondRidge` 7.89 ms、`GreatPlainsSupercell` 5.55 ms、`MorningGlory` 8.02 ms、`RidgeCloudBands` 3.18 ms、`CumulonimbusAcrossSea` 初回常駐+84-step+HDR込み 22.14 ms）および `VerifyValleyPlayFromCommandLine`（街路雷雨・山岳谷霧・海上積乱雲の PlayMode 非回帰）を `ExitCode=0` で確認済み。[積乱雲比較・動きGIF・太陽スイープ](<D:/AI-Runs/VastCore/cumulonimbus-realism/index.html>)

## 11. 湖岸・川・住宅の局所気象比較

既存の `LakesideRetreat`、`AlpineRiverReach`、`UrbanSuburbanResidential` を使う Editor 試作。固定視点、反射の基準、比較する各コマの元の流水位相を揃える。再撮影は `Vastcore.RegionMap.Editor.RegionWeatherResponseReview.CaptureFromCommandLine` に `-weatherOut <出力先>` を渡し、対象は `-weatherResponse all|lake|river|rain`、連写は `-weatherFrames true` で指定する。[参考写真・撮影条件・動画](<D:/AI-Runs/VastCore/weather-environments/local-response-review/index.html>)

| 再利用する入力 | 代表場面での調整 |
|---|---|
| 水平風の世界座標方向、風速、到達時刻。草の曲がりと水面の細波に別の応答を与える。 | 静穏、1.25 m/s、最大2.4 m/sを比較。草は既存の描画タイルへ入力し、水は既存の水面へ細波を重ねる。反射は静穏で固定し、川では元の流れと白波を風の入力から独立させる。時定数0.22秒と0.93秒は試作値。連写で見える順序には画面内の位置差も含まれる。 |
| 雨の強さ・進行方向、屋根の捕捉面、地表の高さと材質。雨の露出、水膜、土が吸った水を別々に持つ。 | カーポート1か所、30 mm/hで180秒、98×98セル。屋根は直達雨を減らし、接地後の水は地表の勾配に沿って移る。裸土の判定は地面の頂点塗りを使う。薄い水膜の光沢と輪、土の湿りの暗さは同じカメラで照合する。 |

描画が出ない場合は、固定カメラで水面・地面の単色表示と入力チャネルを確認する。風紋と濡れで画素を破棄する条件は明示的に分岐する。濡れは表示先の色に直接減衰と光沢を合成し、影と地面の細部を保つ。`-weatherQuick true -weatherDiagnostics true` で初回確認用の比較と地面の診断を再生成できる。

通常メニューの Play で谷霧3視点と谷床の霧なし、街路の降雨と残留水、海上積乱雲から谷霧への復帰を確認した。湖の波の規則性、川の弱い風紋、日陰の裸土の色差を次の比較へ残す。GPU 時間は専有枠で測る。
