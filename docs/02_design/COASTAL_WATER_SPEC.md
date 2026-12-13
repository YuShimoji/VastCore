# DS-013 水環境と海岸サンプル

地上視点に、沖の波の高さ、岸で崩れる水、陸に残る水が一続きに見える水環境を作る。2026-11-28 本人選択「波面と岸の表現を共用し、地形・波の条件を手軽に差し替えられるようにする（推奨）」。

| 作業 | 所有先 | 完了条件 |
|---|---|---|
| 水面・接触帯のパッケージ | `Packages/com.vastcore.water` | 波高・周期・向き・色をプリセットで切り替え、岸の形と海況を別々に設定できる |
| 浜と海岸道路 | `Assets/Environments/CoastalWater` | Unity で波の接近、砕波と遡上、護岸から道路へ届く水を確認。護岸を高くしたときの比較を同じ波で撮る |
| 素材と比較 | 海岸サンプルの地表材・固定視点 | 完成想定図・平面水・波面と接触・別の岸での絵を比較し、形／素材／時間の不足を次回の素材選定へ反映する |
| 水中の雛形 | `UnderwaterTemplate.prefab` | 水面・水中視点・海底の基準点と、後続が受け取る座標を残す |

## 見え方の基準

- 浜は沖の輪郭、中景の短い崩れ、足元の濡れた砂と薄い泡を読む。低い視点と見下ろしで遡上の端が岸に沿うことを確かめる。[USGS の遡上写真](https://www.usgs.gov/media/images/waves-flow-a-beach-after-a-wave-break)・[NPS の波と海底勾配](https://home.nps.gov/articles/coastal-processes-waves.htm)
- 道路は波の接近、壁を越える高い飛沫、下がって舗装を横切る水、引いた後の路面が順に読めること。車線と護岸の高さを尺度とする。[Natural Resources Wales の実写、25–26頁](https://naturalresources.wales/media/1936/wales-coastal-flooding-review-phase-1.pdf#page=25)・[Aberystwyth の護岸写真](https://www.geograph.org.uk/photo/5643923)
- 平面水に泡を重ねると遠景は軽い。局所の流体を収録して再生する方式は巻き波や水塊に有力で、岸ごとの合わせ込みが必要。今回は地形と波を組み替えるため、沖のうねりを頂点変形、細波を法線、遡上と越波を同じ位相に従う岸の描画部品で組む。[GPU Gems 1 §1.2](https://developer.nvidia.com/gpugems/gpugems/part-i-natural-effects/chapter-1-effective-water-simulation-physical-models)

## Unity での確認と差し替え

Unity 6000.3.6f1、URP 17.3。`Vastcore > Water > Open Coastal Water Sample` または `Assets/Environments/CoastalWater/CoastalWater.unity` を開いて Play。`1` 砂礫浜、`2` 海岸道路、`3` 岬のカーブ、`N` 次の岸、`Tab` 海況、`C` 近／中／遠、`B` 平面水、`Space` 停止。`B` は同じ視点・光・色で波面と岸の効果を比較する。

1. 海況は `Create > Vastcore > Water > Sea State` または `Presets` の複製で作る。振幅（波頂と谷の差の半分、m）、波長（m）、周期（秒）、岸へ向かう軸からの入射角、細波、泡、水色と素材を設定し、サンプルの `Sea States` に登録する。用意した海況は穏やか・うねり・嵐の3種。
2. 岸は `Sites` の設定を複製して `Shore` を編集する。単位は m、+X が陸、+Z が岸沿い、+Y が上。`Offset` の横軸は Z、縦軸は海岸線の X。砂浜は斜度と砕波位置、護岸は天端高・幅、受け側の高さ・最大幅を渡す。水は平面座標の X 方向で岸に沿った距離を扱う。
3. 別の環境では `Shoreline` と `SeaState` を `CoastalWaterRenderer` に渡し、環境側で `ReceivingY` と一致する地表を用意する。波面と接触に同じ時計を使う。海岸線が Z に対して複数の X を持つ地形への対応は複数区間をつないで検証する。
4. 水中は `UnderwaterTemplate.prefab` のルートを `SeaLevel` に置く。`Waterline`、深さ 3 m の `Observation Anchor`、深さ 12 m の `Seabed Anchor` が後続の水面・カメラ／ボリューム・海底の基準。水中材・光・生物・移動は後続で扱う。

再撮影には Unity の `-batchmode -quit -executeMethod Vastcore.CoastalWater.Editor.CoastalWaterReview.CaptureFromCommandLine -coastalOutput <出力先>` を使う。`-coastalFrames` を付けると目の高さの連番を 20 fps で出す。固定の近中遠3視点を3地点で比較。浜と海岸道路では主光源 60／38／20／10° の近景も撮る。

## 素材の拡充と確認結果

1. 地表は手元の CC0 素材（ambientCG の Ground054・Asphalt010・Grass005 と既存の風化岩）を流用した。最初の Unity 画像は、沖に周期的な細波の筋、浜と路面に大きな泡の輪、壁と路面の間に空隙が出た。
2. 微細法線と泡密度を `scripts/bake-coastal-water.py` で別々に焼き、出所・実寸・取り込み設定を `Assets/Art/Textures/NAT/coastal_water/` に揃えた。波の形を保ったまま模様の大きさを更新でき、泡は砕波・遡上・路面で共用できる。壁面の落水を追加し、動画で水塊が大きく尖った箇所は接触部の分割と高さ、飛沫の散り方を調整した。
3. 同じ波・視点・時刻で護岸の天端を 1.88 m から 6.9 m に上げると路面への新しい水膜が消える。岬のカーブでは同じ波の波頂が岸沿い 15 m 離れた点に約 0.73 秒ずれて届く。Unity Play Mode で岸と海況、平面比較、視点、停止のキー操作を確認した。
4. RTX 4060 Ti、PC・1600×900、カメラ描画＋同期読戻しの中央値で平面比 +0.06〜0.44 ms。場面生成は約 18〜38 ms。テクスチャ検査で追加した2枚の指摘はゼロ。全体の厳格検査には既存の重複・テクセル密度の警告20件が残る。

[完成想定図・Unity の静止画と動画](<D:/AI-Runs/VastCore/coastal-water/index.html>)。完成想定図と比べ、巻き込む波頂の透け、飛沫の奥行き、礫を回り込む水に差が残る。次の地形では先に海面高・岸の断面と目の高さの動画で「接近→衝突→広がり→引き」の順を確認し、形・動き・材質のうち不足が観測されたものを足す。任意の生成海岸の取り込み（岸の曲線データと受け側標高を渡す）と水中の演出は後続。

最初の比較までの着手時見込みは30分。成果物の時刻では、完成想定図からUnity初回撮影まで約25分、最終撮影まで約40分。初回の待ちには別のUnity撮影と重なった時間を含む。

## 6487a81 からの改良

本人所見「一応形にはなっていますが、参考画像との違いは明らかです。」。先に海岸道路の一波を試撮し、波頭・飛沫・水膜を一つずつ変更した。Unityの固定カメラ・光・海況・時刻で [接近・衝突・広がり・引きの前後、完成想定図、短い動画](<D:/AI-Runs/VastCore/coastal-water/contact-refinement/index.html>) を比較できる。

| 対象 | 確認した変更 | 次の地形で使う設定 |
|---|---|---|
| 海岸道路の衝突 | 波面に根元を埋め、青緑の厚い水から薄い崩れ縁へつなぐ。波頭から粒が飛び、波頭と護岸上端から時間差で出た薄い霧が重なる。護岸上端から路面までは同じ波の位相で落水を描く | Sea State の `Breaker Curl` で波頭の反り、`Spray` で粒と霧の見え方を調整。嵐の既定は両方 0.73 |
| 路面 | 泡を途切れた模様にし、車線と舗装の隙間が増えた。水膜が引いた後は舗装側に空の反射が残る。同じ嵐・時刻で天端を 1.88 m から 6.9 m に上げると、路面への水膜と濡れ跡が出なくなる | Shoreline の `Film Foam` で水膜上の泡、`Wet Hold Seconds` で跡の持続。道路の既定は 0.39・3.8 秒 |
| 砂礫浜 | 砕ける前は波頂を薄く透かし、砕けた後は泡の薄い層を広げる。浅瀬で海底が帯状に露出する箇所を抑え、手前の礫のまわりで水の縁が分かれ、引き波で泡が沖へ移動する | Shoreline の `Swash Deflection` で礫の影響を調整。`SwashObstacle` の中心と楕円の半径は岸座標の m。サンプルは近くの礫メッシュから最大8件を渡す |

素材は既存の [泡密度と微細法線](../../Assets/Art/Textures/NAT/coastal_water/texture-source.json) を使用。泡は 2.4 m タイルの線形マスク、法線は 2.8 m タイルの法線マップ。泡の濃さと反射を別に制御できるため、浜と路面で同じ素材を使える。濡れ跡は受け側のマテリアルへ同じ波の時刻と岸の断面を渡す。

再撮影は上記バッチ引数に `-coastalContactStudy -coastalFrames` を付ける。基準の動画に合わせて 1280×720・20 fps、波の到達時刻の 1.8 秒前から収録。波頭の反り、飛沫、泡、濡れ跡を各1要因で比較し、岬のカーブと穏やかな海況も別に撮影した。

最初に撮った道路では個々の霧が丸く離れて浮いた。波頭と天端の近くで発生位置をずらし、粒が弧を描く間に薄い霧を横へ広げると、衝突位置と霧のつながりが見えるようになった。完成想定図との差は、強い越波の水塊が一枚の面に見える瞬間、霧の奥行きと飛沫の細かさ、波頂や濡れた路面に映る周囲の物の細部。次の自然地形へ持ち込むときは、別の岸で波頂と水の到達範囲を照合し、既存の泡素材と地形から渡した礫の輪郭で比較する。

今回は道路の比較まで25〜40分と見込んだ。着手時の状態取得から、道路の初回撮影は約11分、道路と浜の同時撮影は約28分、霧の再調整を含む撮り直しは約49分。最後の撮影は他のサンプルの編集中・Unity使用中に待ちが発生した。D3D11 のシェーダーコンパイラが統合した頂点処理でスタックオーバーフローしたため、浜と護岸の頂点処理を分けて撮影し直した。

## c4b43f6 からの衝突カット

本人所見「波がまだ一枚の面に見える」。護岸に届いた波の上部を下げ、別々のメッシュから高低・幅の異なる水の筋が時間差で立ち上がるようにした。古い水膜に穴が広がって、先端から細い筋にほどける。手前の粒は陸側に弧を描き、奥の霧は岸沿いにゆっくり広がる。波が鉛直壁に当たって薄い膜から筋と粒になる順を実験図で参照した。[Watanabe・Ingram の実験図](https://pmc.ncbi.nlm.nih.gov/articles/PMC5095444/figure/RSPA20160423F7/)

海岸道路の目の高さ、光、Storm、波の時刻を合わせて 1280×720・20 fps で再撮影。1.45 秒付近で水塊の輪郭が分かれ、1.80〜2.20 秒で手前に飛ぶ粒と奥の霧が重なる。完成想定図に比べ、壁の真上に密集する飛沫の高さと細かな密度、近距離の水の筋の丸みには差が残る。[完成想定図と前後の静止画・一波の動画](<D:/AI-Runs/VastCore/coastal-water/contact-refinement/impact-split/index.html>)

護岸の設定から射出位置を取り、波と路面で使う位相に同期する。`Breaker Curl` は水の張り出し、`Spray` は粒と霧に効く。既存の泡マスクと、同じ波で天端を高くした対照を再使用した。初回試写までの見込み25〜40分に対し約10分、膜の崩れ方を見直した最終連番は着手から約17分。

## b27ff1b からの護岸の飛沫と水筋

護岸の天端から上がる粒と、陸側に飛ぶ粒の軌道を分けた。既存の粒子の面に複数の細粒を描き、上空では薄い霧に重ねる。若い水筋は凸の断面と連続する法線で丸みを出し、分裂が進むにつれ薄くする。[岩内港の実景と鉛直護岸の実験](https://pmc.ncbi.nlm.nih.gov/articles/PMC5095444/)

通常の入口から Play に入り、2・3・1 で地点、Tab で海況、C で視点、B で平面水、Space で停止を確認。同じ視点・太陽・Storm・位相で一波を 20 fps・163 枚撮り、1.80 秒の Spray 0 で水筋だけを照合した。砂礫浜と天端6.90 mの対照は基準と画素一致。曲岸でも飛沫と路面への水膜を確認した。自然海岸は別の描画経路を使用。[完成想定図・前後・飛沫の入切・通常 Play](<D:/AI-Runs/VastCore/coastal-water/contact-refinement/wall-spray/index.html>)

接触メッシュは前後とも 40,086 頂点・54,596 三角形。RTX 4060 Ti・1600×900・同じ Play で、描画と同期読み戻しを各48回測った中央値は 3.05 → 2.22 ms、p90 は 4.89 → 3.59 ms。消えた飛沫の面は描画に渡す前に退避した。見込み20〜35分に対し初回比較は約16分、最終連番は約21分。

完成想定図と比べると、飛沫は一点から巻き上がる勢いと奥の霧の厚みに差がある。近い空中に粒のまとまりが読める瞬間があり、水筋が泡にほどける細かい枝分かれも残る。

## 6a6108f からの海岸景観と海面

海岸道路・砂礫浜・岬を、光・海況・位相を揃えた近中遠のカットで確認した。引きでは岬の奥の曲線と切土を起こし、地上では路肩に砂利と短草、浜には濡れた礫の先に乾いた帯と低い段を置いた。芝の引き伸ばしと接地から浮く岩は、三方向の投影と法面への埋め込みで抑えた。岬の `Shoreline.Offset` は岸方向135 mより先を変え、比較カメラの構図と手前の波の到達位相を揃えた。[完成想定図・実景の出典・Unity 前後と一波の動画](<D:/AI-Runs/VastCore/coastal-water/coast-landscape/index.html>)

海面の網目は、沖の水面の法線だけを無効にすると消えた。既存の2.8 mの接空間法線を2.8 mと5.65 mの二層で読み、向き・流速・座標をずらした。1画素に入る水面の広さと視線の角度で細波を弱め、沖の波形・岸に渡す位相・Sea State の値を保つ。再利用時は地上の斜め視点と引きの双方で、法線と波面の形を個別に確認する。[法線の入切と改良後](<D:/AI-Runs/VastCore/coastal-water/coast-landscape/index.html#water-pattern>)

- 地表用の Mudstone・Talus は [Poly Haven の導入記録](../../Assets/Resources/RegionMap3D/Surfaces/texture-source.json) に記録された1Kの albedo（保存上はsRGB、Unityは線形で取込）、OpenGL法線と泥岩の粗さ。地形は岩肌2 m、乾いた礫6 mで投影。切土の岩と短草・浜の礫は [DS-011 の既存 FBX](../../Assets/Art/Models/model-source.json) を接地面と見える実寸で配置。
- 自然海岸担当の [潮間帯の岩棚](../../Assets/Art/Models/NAT/nat_stratified_slab/Intertidal%20rock%20shelf.prefab) は4.86×9.25 m、露出1.09 m、埋没0.25 m。浜では遡上帯を空け、両道路では護岸脚へ埋める。道路担当の [砂利と短草のPrefab](../../Assets/Prefabs/CoastalVerge/nat_coastal_verge.prefab) は0.881×1.322 m、草丈0.155〜0.195 m。両方とも既存素材を組んだ2 LOD。岸の接線、舗装端からの離隔、支持面を合わせてから配置の間隔と向きを変える。
- `Landscape Seed` は地形と配置、`Headlands` は背後の起伏、`Shoreline.Offset` は岸の曲線、`ReceivingY` は接地と受け側の高さ、`Sea State` は海況。通常 Play で三地点の移動、海況切替、近中遠、平面水、時計の停止と再開を確認し、天端比較は時刻固定のUnity撮影で行った。1600×900の引きで配置物の負荷は、Unity Editor の描画と同期読み戻しの中央値で+0.81〜0.94 ms。PC PlayerのGPU単独時間は未計測。

## Hydrology Mission 01

- **海岸**は `Vastcore > Water > Open Coastal Water Sample` で Play。目の高さでは WASD で岸沿いを歩き、Q/E で見回し、C で視点を切り替える。沖の既存3波にうねりの群れと方向の交差を加え、岸の位相に戻す。`SeaState` の吸収・濁度・粗さを調整できる。水深と推定光路長を分け、URP の深度・不透明色は浅瀬の海底を透かすために使う。カメラの深度・不透明色の要求はサンプルのカメラに設定する。
- **住宅**は `Vastcore > Region Map > Environment Packages > Open Residential Rain Pilot` で Play。1〜5 が晴天・小雨・雨・豪雨・雨上がり、T が乾燥の試験倍率。W/S で歩行、A/D で見回し、Space で自動歩行の開始・停止、Home で出発点へ戻る。経路は側溝からカーポート、玄関、閉じた室内を通って屋外に戻る。玄関扉は近づくと開き、敷居から離れると閉じる。
- 雨幕は `WeatherField`、近くの雨粒と着弾はワールド座標の Particle System。路面と主要材質の湿り、側溝の水膜は別の値で乾燥する。導入済み Weather Maker の豪雨音を強度に合わせ、軒下と閉じた室内で順に音量と高域を下げる。[素材の出所と利用条件](../../Assets/Audio/SOURCES.md)
- 旧版の比較と録画は [Hydrology Mission 01](<D:/AI-Runs/VastCore/hydrology-mission-01/>)。住宅の PC / Direct3D11 Play Mode で、屋外の着弾と側溝の波紋、カーポートの遮蔽、玄関が閉じた室内、雨粒が消えても残る路面の湿りを確認した。[音声付き連続映像](<D:/AI-Runs/VastCore/hydrology-mission-01/residential-rain-interior.mp4>)・[比較画像](<D:/AI-Runs/VastCore/hydrology-mission-01/residential-rain-interior-comparison.png>)
- 再確認は `Vastcore.RegionMap.Editor.RegionEnvironmentPackageMenu.ReviewResidentialRainFromCommandLine`。同じ経路に `-rainReviewMode capture` で映像・音声を収録し、`-rainReviewMode gpu` で画像読戻しと音声収録を外して、カメラ描画の GPU 時間を GPU Recorder で測る。CPU 側の描画投入にかかった時間も別列に記録する。美術採択は本人が行う。[計測 CSV](<D:/AI-Runs/VastCore/hydrology-mission-01/rain-interior-gpu/UrbanSuburbanResidential/frame-timings.csv>)

完成想定図に対し、沖には揃いすぎた大きな波峰の列、浅い角度に細い筋が残る。浜礫の輪郭も角張る。法面の岩肌の割れ目と草の群生、遠い尾根の植生の塊はさらに実寸の差が必要。条件を変える次の地点では遠景の輪郭と接地を別々に検証し、泡や細波の反復は静止画に加えて動きで照合する。

## Hydrology Mission 02

- `Vastcore > Region Map > Environment Packages > Open Residential Dynamic Hydrology Pilot` で Play。C でタンク・容器・側溝・歩行を切替、1〜5 が Mission 01 と同じ気象操作。H は水量計算の時間のみ 1→60→1200 倍に切替、J で排水。雨停止後も残水は減水を続ける。
- BrickBungalow の片側の軒樋が受ける水平投影は約 52.44 m²、集水効率 90%、密閉タンク 1,130 L・有効水深 0.88 m は試験用の仮定。タンクと Supplemental Asset Order 01 の接続管を、検収時の取り付け位置と同期 LOD で利用する。容器には既存 Mop bucket のシーン内複製を開口して使い、内形に沿う水面を描く。[Phase 02 接続管の実機検収](<D:/AI-Runs/VastCore/blender-phase02-pilot/rainwater-connector-acceptance/index.html>)
- 側溝は実際の路面コライダーを 0.075 m 間隔でサンプリング。低点から連結する地表が計測範囲の外周へ達する高さで容量を決め、三角形を水位で切って容量と水面面積を求める。降雨量は上限水面の水平面積に換算する。タンクの越流・蛇口排水は敷地地表に放流し、離れた側溝はその区画の降雨で増水する。
- 水量を 0.1 秒程度ごとに L で積算し、排水・越流も L および L/s で記録する。降雨描画・路面湿潤と別に蓄え、波紋は水面位置で描く。池や湖にも容量と水位の関係は適用できる。流域からの流入量、貯留区画間の流量と伝達時間、河道断面や広域の氾濫は追加の処理を要する。
- PC Editor Play Mode でタンク 1,130 L、容器 33.38 L の満水・越流、側溝 72.35 L・13.52 m²・最大水深 19.7 mm、降雨停止後の残水と排水後のゼロを確認。再現は `Vastcore.RegionMap.Editor.RegionEnvironmentPackageMenu.ReviewResidentialHydrologyFromCommandLine`。美術採択は本人が行う。[状態比較](<D:/AI-Runs/VastCore/hydrology-mission-02/final/ResidentialHydrology/state-comparison.jpg>)・[水収支 CSV](<D:/AI-Runs/VastCore/hydrology-mission-02/final/ResidentialHydrology/water-balance.csv>)

## Hydrology Mission 03

- 同じ住宅 Pilot で Play。C でタンク・容器・側溝に続いて流下経路の俯瞰と凹地を表示する。タンクを集水して雨を止め、J で蛇口を開く。H の倍率は水量計算に適用し、画面と記録に表示する。
- 蛇口の着水点は `(-18.672, 0.561, 13.812)` m。地表を 0.125 m 間隔で調べ、既存の柵の開口（Z = 11 m）を通って歩道脇の凹地へ至る 18.41 m の経路を採用。幅 0.19 m の中心・両端がタンク台座と柵のメッシュに当たらないことを確認した。凹地は 0.025 m 格子で測り、未検出点を通過不可とした。底の標高は 0.13628 m、歩道側の越流点は約 `(-7.40, 0.16409, 6.40)` m。Mission 02 の離れた側溝の降雨貯留とタンク越流口は従来どおり。
- 蛇口の排水量を斜面の水膜へ渡し、8区間の一時保持と伝達、浸透、凹地の残水、歩道側への越流を積算する。流下速度 0.45 m/s、区間の浸透 0.001 L/s/m、凹地の浸透 0.035 L/s は試験用の仮定。この凹地の収支には蛇口由来の水を計上し、歩道を越えた先の流下は試験範囲外。
- Unity 6000.3.6f1 / Direct3D11 の Play Mode で、乾燥・降雨終了後の放流・到達・越流・閉栓後の残水・減水を確認。蛇口 81.84 L、最大貯留 46.58 L（4.31 m²）、最終浸透 68.32 L、歩道側への累計 13.52 L。再現は `Vastcore.RegionMap.Editor.RegionEnvironmentPackageMenu.ReviewResidentialRunoffFromCommandLine`、地表計測は `SurveyResidentialRunoffFromCommandLine`。[映像](<D:/AI-Runs/VastCore/hydrology-mission-03/verified/ResidentialHydrology/residential-tap-runoff.mp4>)・[平面図](<D:/AI-Runs/VastCore/hydrology-mission-03/verified/ResidentialHydrology/tap-route-plan.png>)・[水収支 CSV](<D:/AI-Runs/VastCore/hydrology-mission-03/verified/ResidentialHydrology/water-balance.csv>)

## Hydrology Mission 04

- `Vastcore > Region Map > Environment Packages > Open River Dynamic Hydrology Pilot` で既存の AlpineRiverReach を開いて Play。W/S で小径を進み、A/D で見回す。1 停止、2 雨（5 mm/h）、3 豪雨（50 mm/h）、H は水量計算の 1→12→30 倍、F8 は計器の表示切替。
- 測定区間は Z = −6～66 m。各 24 m の3区間を +Z から −Z に流れる。既存の水面 FBX と河床のコライダーを縦 0.50 m・横 0.20 m 間隔で照合し、基準水位から 0.88 m まで 0.04 m 刻みで河道につながる岸・容量を計測する。水面の勾配、既存の反射と白水を使い、区間間の水位を補間する。
- 住宅 Pilot と同じ `WeatherField` と湿潤入力を使う。住宅の水量収支と容量から水位を求める考え方を m³・m³/s に移し、河川では流量・断面積から平均流速を推定し、浮遊物の相対量を区間間で運ぶ。基準流量 2 m³/s、陸域集水面積 0.52/0.08/0.07 km²、流出率 0.34、流域応答 34 秒、区間の流出時定数 62/60/59 秒は Pilot の仮定。陸域流出と水面への直接降雨を別に積算する。湿潤は対応する地表への共通入力、水際の履歴は未実装。
- Unity 6000.3.6f1 / Direct3D11 Play Mode で、最大上昇 0.321/0.293/0.270 m、下流最大 5.054 m³/s、雨量ゼロ時の下流 +0.213 m と濡れた状態、減水後の岸の再露出を確認。水収支最大誤差 6.98×10⁻¹² m³（許容 10⁻⁶ m³）。[状態比較](<D:/AI-Runs/VastCore/hydrology-mission-04/review/state-comparison.jpg>)・[計器付き映像](<D:/AI-Runs/VastCore/hydrology-mission-04/review/river-hydrology-measurements.mp4>)・[水収支 CSV](<D:/AI-Runs/VastCore/hydrology-mission-04/review/water-balance.csv>)。流水音と GPU 時間は未確認。美術採択は本人が行う。

## 2026-12-09 厳格評価と W1（本流へ水を通す）

海岸 Mission 05（2026-12-05〜08、沖の波面の方向分散・反射法線・泡3段の素材試作）は `environment-readiness.json` の `water-coastal-m05` と [M05 の比較](<D:/AI-Runs/VastCore/coastal-water/mission-05-visual-assets-20261208/index.html>) にあり、停止理由は `escalated_boundary`、泡3段（各 512²）は Unity 未接続。

本人依頼「水回りの実際の密度および見え方、またアセット自体の充実性についてより厳しく評価して開発案を呈示」への評価：

- 密度：地域探索の3D（チャンク配信）には水面が無い。海・湖・川は地表の種類の色分けだけで、湖は地上で描く経路が無い。水面がある場面は個別の見本（岩礁海岸・入江・砂丘浜・`CoastalWater.unity`・`AlpineRiver`・環境パッケージ3件）に限られる。
- 海：Gerstner 3成分のうねりが一枚の布に揃い、方向分散の前後は画面でほぼ見分けられない。高所視点で海面の端（-2350 m）が切れて見える。砕波は2〜3か所の塊、遡上泡は同じ縞の繰り返し、浜の礫は同形の黒い粒。
- 川：全区間に均一な白い泡、俯瞰で川面にひし形の規則模様、増水 0.32 m は画面で見分けにくい。`RegionAlpineWater` の流れは +Z 固定・増水区間は z 6〜90 m 固定で他の川に使えない。
- 素材：水用テクスチャは 512² が4枚。flow map・多段法線・コースティクス・濡れ岩/砂・礫浜の礫セット・水辺植生・流木・滝・しぶき素材は無い。

開発案は W1 本流へ水を通す → W2 見え方の天井（波のスペクトル・砕波線・瀬淵・湖の波紋）→ W3 素材拡充（W2と並行可）。Crest 5（購入）は別案。本人は W1 を選択（2026-12-09）。

W1 の範囲：地域データから湖（`LakeDepth`）・川（`WaterCoverage`）の水面をチャンクごとにワーカーで作り、`RegionAlpineWater` を流向の頂点属性で一般化して使う。海はカメラ追従の同心リングで水平線まで覆い、`WaterWaves.hlsl` の波と深度差の岸の泡を使う。任意の海岸線に沿う接触帯（`Shoreline`）は W2 以降。合格線は seed 9 の海岸・湖岸・川の3地点で水面が出ること、ドローン俯瞰で湖と川が水として読めること、着地後2秒の最長 33 ms 以下・草2秒以内を保つこと。

W1 の実装（2026-12-09）：湖・川の水面は `RegionChunkWater.cs`（Core。2D 拡大地図と同じ川筋で川床と岸を掘り、湖は平らな水位）と `RegionChunkView.AttachWater` で描く。海はカメラ追従の同心格子 `RegionOpenSea`（`RegionWaterView.cs`・`RegionOpenSea.shader`）。海は `WaterWaves.hlsl` を使わず、方向を散らした 6 成分の波をシェーダー内に持つ（`Shoreline` の直線座標系と独自 CBUFFER に縛られるため）。起動引数 `-regionWater true`（`region-map.ps1 -RegionWater`）のときだけ入り、Unity での確認が済むまでは既定で切る。Unity なしの確認：`RegionWaterSurfaceTests` 5件の通過と、RegionMap アセンブリのコンパイルのエラー 0。Unity での確認（2026-12-12、visual 枠）：写しで2つのシェーダーはエラー 0。seed 9 の3地点で水面が出た。川は太い青の面から掘られた細い水路になり、湖は平らな水面で、海は水面と波紋が付いた。湖の範囲は粗い格子の色分けより小さく、2D 拡大地図と同じ歪ませた座標に合う。岸は 250 m 格子の角ばりが残る（W2）。海岸の近景に白い塊が残る。泡を波打ち際へ寄せ、白波を外す直しを2巡したが消えず、雲の映り込みの可能性を残した（翌日の切り分けは下記）。川岸の地上の着地は最長 10 ms（視覚枠の参考値）。厳密計測の着地は待ち列に残す。再開手順は [README](<D:/AI-Runs/VastCore/water-w1/README.md>)。

W1 海岸近景（2026-12-13、seed 9）：同じカメラ・太陽・位相で泡、空反射、直接反射、深度による透過と色を切り替えた。手前の白塊は泡オフで消え、空反射オフではほぼ同じ。地形の海底高は現地断面の沖180 mまで海面と同じで、浅さだけでは岸を識別できなかった。水面側で、海底に勾配がある所は水際までの距離を推定し、平坦部の泡は周囲3.25 mを基準に水上へ出た地形を検出できる所に絞った。地形支持のない沖の泡を抑え、水際に途切れた泡を残す。既存材質を使用。近景の白塊の範囲（9,519画素）で泡による表示輝度の上乗せは約69%減。最大8回の追加深度参照は、浅く平坦で近くに見える水面に限る。

地域探索の通常メニューから Play・ドローン発進を自動実行し、海岸3視点と太陽高度10°・20°・38°・60°、湖と川各2視点を再撮影。湖と川は目視で連続し、水位とチャンク境界を含む `RegionWaterSurfaceTests` は5件通過。独立評価は海岸3視点、目線高の5位相で改良後を選んだ。写真との差は奥の波筋の反復、浅瀬の角張った水の縁、岸に沿う砕波と濡れた砂の帯。汎用化には海岸帯の海底高と符号付き水際距離が必要（W2候補）。着地の厳密計測と表現の採否は保留。出典、2巡の差分、同位相比較動画は [W1 海岸近景レビュー](<D:/AI-Runs/VastCore/water-w1/shore-comparison/index.html>)。
