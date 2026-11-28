# DS-014 自然地形パッケージ

地域の高さ場と座標を使い、海岸、洞窟、森林・密林・自然公園を作る。環境を移して使える地形部品、植生の形と配置条件、材質、接続寸法を一緒に整える。[SP-021](REGION_MAP_EXPLORATION_SPEC.md) 段5の景観と局所地形を対象にする。

本人指定（2026-11-28）。海岸は「全て欲しいですが、まずAから着手してください。推奨順で良いです。」。順は A 硬岩の岬と入り江 → C 岩礁とポケットビーチ → B 砂浜と砂丘。洞窟の最初は「A 崩落岩の裂け目と二層の石橋（推奨）」。制作途中の判断と実物・理想の差を、次のパッケージに反映する。

## 作業と受入

| 作業 | 実行と成果の持ち主 | 受入条件 |
|---|---|---|
| 海岸Aの形と海面 | 開発担当が Unity サンプルを作り、本人が景観を確認 | 遠くで岬と入り江、中距離で割れ目・岩棚・河口、近くで濡れた低い岩と乾いた高い岩が読める。地域の海陸・河口を保ち、別の生成地点でも形を比較できる |
| 洞窟Aのモジュール化 | 開発担当が `layered-cave` の既存歩行を拡張し、本人が探索体験を確認 | 同じ接合断面で長さと曲がりの違う二配置を組み、屋外から別シーンへ入り石橋の上下を歩く。出口から同じ屋外に戻り、同じ配置で再入場できる |
| Props・材質の拡充 | 開発担当が [DS-011](ENVIRONMENT_PROPS_CATALOG_SPEC.md) の FBX・LOD・出所を揃え、本人が見た目を採用 | 配置対象と支持面を明示。固定視点の前後で、浮き・重なり・通路の侵入・形の反復を確認する。配置条件と形の種を別々に変えられる |
| Player と別地点での確認 | 開発担当が比較を取り、本人が作品性を確認 | 同一版・同じ固定視点の前後、適地2地点、太陽60/38/20/10°。1600×900のPC Playerで地形増分合計1.2 msのGPU予算と場面作成時間を確認する |
| 横展開 | 開発担当が次の海岸プロファイルを試作し、本人が景観を確認 | Aの試作で確かめた境界・撮影・配置をC、Bに使う。洞窟は入口の接続を維持して部屋・分岐・Propsを拡張する |

## 海岸の形と素材

| 方向 | 遠・中・近で見るもの | 実装と負荷の見込み |
|---|---|---|
| A 硬岩の岬と入り江 | 岬の輪郭。節理の方向で割れる岩盤と、湾に向かって低くなる棚。水に濡れた低い岩、崖の下の角礫、湾奥の丸礫と漂着物 | 高さ場の岸近くに棚・崖を作る。岩の硬さと外洋への開きで連続する面と途切れを作る。岩面と局地的な泡が負荷の中心。[遠 Schoodic Point](https://www.nps.gov/places/schoodic.htm)・[中 Monument Cove](https://www.nps.gov/acad/learn/nature/images/IMG_5048_1.JPG)・[近 Schoodic の岩脈](https://www.nps.gov/articles/images/cropped1.jpg) |
| C 岩礁とポケットビーチ | 沖の低い岩礁と湾奥の砂。波食棚の凹み。浅い砂底・暗い礁底・低い潮だまり | Aの岩と水深を再利用し、砂が集まる場所と孤立した水面を追加。岩棚と水面が重なる画素、2水位の撮影が増える。[遠 Sand Beach](https://www.nps.gov/articles/000/geologic-story-of-sand-beach.htm)・[中 Point Reyes の波食棚](https://www.usgs.gov/media/images/a-photo-tide-pools-0)・[近 Olympic の潮間帯](https://www.nps.gov/olym/learn/nature/tidal-life.htm) |
| B 砂浜と砂丘 | 広い緩斜面と砂丘の稜線。鏡面に近い濡れ砂と漂着帯。裸砂の間に塩風に沿う草の群落 | 低地を選び、砂浜から砂丘へ連続した断面を作る。草の描画距離と濡れ面の画素が負荷の中心。[遠 High Head](https://www.nps.gov/caco/learn/nature/sand-dunes.htm)・[中 Cape Cod Beach](https://www.nps.gov/caco/learn/nature/beaches.htm)・[近 砂丘の植生](https://www.nps.gov/caco/learn/nature/images/Nblinick_8004659.jpg) |

海は外周につながる水域を選ぶ。波の白さ・浅瀬・濡れ帯は、地面の高さとは独立した海面で表現し、深度・外洋への開き・岩底と砂底で変える。岩の張り出しが必要になった箇所は、承認済みの局所体積の範囲で扱う。[NASA 浅瀬の底質・水深](https://science.nasa.gov/earth/earth-observatory/landsat-plumbs-the-shallow-depths/)・[NOAA 波の屈折と湾の空撮](https://repository.library.noaa.gov/view/noaa/43643/noaa_43643_DS1.pdf#page=39)

### 再生成

- 海岸の基準絵は、地域導出の候補から高低差の大きい岸、低い外洋岸、遮蔽候補を選ぶ。高さは岸から内陸1 kmまでの標高、海側の開きは0.5〜2 kmの7方向の遮られ方で比較する。簡易描画の俯瞰・遠中近と CSV が出る。

  ```powershell
  dotnet run --project tools/RegionMapPreview -c Release -- --seed 8 --coast-survey --out artifacts/region-map
  ```

- Unity の `Vastcore > Region Map > Rocky Coast Sample > Seed 8 / Seed 9` で海岸Aを開く。`Vastcore.RegionMap.Editor.RegionRockyCoastMenu.CaptureFromCommandLine` は `-regionSeed`、`-regionOut`、`-sunAltitudes` を受け、`-coastHeight`、`-coastShelfWidth`、`-coastShapeSeed`、`-coastPropsSeed` で崖・岩棚・Propsを再生成できる。
- 代表区間の前後比較は `Vastcore.RegionMap.Editor.RegionRockyCoastMenu.CaptureRockfallFromCommandLine` に同じ引数を渡す。前回Aと今回Aで、拡大地形の標高0 mを横切る岸を共有する。岸から沖まで外洋の連結水域に含まれることを確かめ、近景は水際から沖20 m・海面上3.4 mに置く。前後で遠・中・近のカメラ、太陽の方向と高度、波の時刻を固定する。
- 岩肌と水際の仕上げを比較する場合は `Vastcore.RegionMap.Editor.RegionRockyCoastMenu.CaptureAppearanceFromCommandLine` に `-regionSeed`、`-regionOut`、`-sunAltitudes` を渡す。通常の `Seed 8 / Seed 9` メニューから現行の場面を開き、`0da4d2a` 時点の代表区間と同じ視点で撮る。太陽38°では、水面と礫の接地を見るため岸に沿う低い視点も撮る。
- 海岸Cは `Vastcore > Region Map > Pocket Beach Sample > Seed 8 / Seed 9`。同じメニューの `Low Tide` と `High Tide` で潮位を切り替える。`Vastcore.RegionMap.Editor.RegionPocketBeachMenu.CaptureFromCommandLine` に `-regionSeed`、`-regionOut`、`-sunAltitudes` を渡すと、通常メニューから開いて遠・中・潮だまりの近景を2水位で撮る。
- Cの代表カットは `Pocket Beach Sample > Seed 8` を開き、`Low Tide` と `Concept View` を選ぶ。`Vastcore.RegionMap.Editor.RegionPocketBeachMenu.CaptureConceptFromCommandLine` は同じメニューから1枚を撮る。`-coastStudy true` で対岸の岩層と反射を一つずつ入切した画像も撮る。
- 海岸Bは `Vastcore > Region Map > Dune Beach Sample > Seed 8 / Seed 9`。`Low Tide` と `High Tide` で水際と濡れ砂が一緒に移る。`Vastcore.RegionMap.Editor.RegionDuneBeachMenu.CaptureFromCommandLine` に `-regionSeed`、`-regionOut`、`-sunAltitudes` を渡すと、通常メニューから遠・中・漂着帯の近景を撮る。`-coastStudy true` は各潮位で遡上・引き波・次の波の前を2.05、4.50、5.95秒に止め、草と水膜・残泡の入切も記録する。

## 洞窟Aの接続と部品

屋外座標と入口は既存の崖試作を使う。入口 → 曲がりのある通路 → 二層の広間 → 奥の壁を断面でつなぎ、石橋・上り下り・下段を共通にする。入口・曲がり・広間・終端の断面は中心線、床高、幅、天井高を共有する。各接続では同じ断面頂点を使い、歩行用のメッシュも共有する。

`layered-cave` の `Vastcore > Region Map > Open 3D Cliff And Cave Prototype` と `(Long Passage)`。Play で WASD、矢印または右ドラッグで見回し、入口付近の E で出入りする。長い通路版では入口から広間までの曲がりと距離、奥の形、周辺の岩を変える。[現実の崩落岩の隙間と外光](https://www.nps.gov/places/balconies-cave.htm)

比較した案は、旧水路と石灰洞（低い水路と乾いた棚、滴下・堆積の材質）、海食の入口と乾いた奥室（波の当たる入口に限って海岸材を共用）。最初のAでは、崩落の向き、石橋の床、頭上の安全な余白を優先する。[石灰洞の形成条件](https://www.nps.gov/cave/learn/nature/cave.htm)

## Propsを拡充する順序

1. 共通の棚岩・礫・岩屑を再利用する。幅、粒径、露出面、斜面の向きで役割を与える。海岸Aの流木は高い棚の漂着帯に寄せ、洞窟の低い通路には岩片の密集を避ける。
2. 画面で不足した役から追加する。海岸は波で丸くなった礫、濡れた棚の小岩、岸に沿う漂着群、塩風を受ける草。洞窟は岩の壁際、薄い崩落片と天井片、支点付近の岩塊、奥の部屋の目印。支持面と通路幅を決めてから形を増やす。
3. 試作で配置を前後比較し、足りない役と再利用できた役を確認してから DS-011 に登録する。出所、材質、LOD、ピボット、通行判定を FBX と一緒に確認する。Player にはモデルを含める参照を持たせ、Editor の読込結果と比較する。

形状と配置には別の seed を持たせる。プロファイルは地質・外洋への開き・岩棚幅・Props密度などの景観差、seed は形と個体の組み合わせを受け持つ。入口、接合面、主動線は装飾の seed と独立させる。

## Unity試作で確かめたことと次の比較

| 対象 | Unity 6000.3.6f1 で確認 | 現地写真や目標との差 → 次の比較 |
|---|---|---|
| 海岸A seed 8・9 | 遠中近×太陽4条件×2地点の加工前後48枚。地形とPropsのシーン構築時間は、地域生成を除いて seed 8 が818→838 ms、9が729→1,075 ms（各1回）。広域と拡大の海陸一致98.56%・99.27%。棚岩・礫・流木は既存の実モデル44・58点 | 入り江を分ける高低差は見える。中近景の平たい崖、PBRの弱い岩肌、岩屑の少ない崖の裾が残る。節理の方向と合わせた岩面～棚～転石を先に作り、岩片の数と配置を決める |
| 海面 | 遠い細波を抑え、浅瀬と局地的な泡で棚の位置を読めるようにした。海面は比較用 | 反射に周期が残り、砕波と遡上の時間変化が必要。並行のDS-013水パッケージは沿岸方向に対して岸の位置を1つ渡す。曲がった岸を区間に分けて接触データを渡し、同じ海況で確認する |
| 洞窟A `3208964` | 短い左曲がり・10 m長い右曲がりを、同じ屋外から往復。橋の上下差は約6.9 m、岩片の配置は179・170点。通常メニューからPlayし歩行コントローラーで両配置の地上復帰・再入場を確認 | 床の岩片は同じ形に見え、長い配置は帰路が暗い。崩落源から岩塊と小礫までの粒径と並びを共有し、曲がり角の反射光で帰路の床が読めるか撮る |

最初の基準絵では標高だけで海を判定し、閉じた水域を海岸として拾った。外周への水域の接続を候補条件に加え、近景の注視点を拡大した地形の水際に移した。別環境でも、景観の欠陥と候補・カメラの誤りを先に切り分ける。[現地写真、ラフ、Unityの前後とログ](<D:/AI-Runs/VastCore/coast-and-cave/index.html>)

### Aの代表区間の前後比較

| 対象 | 実景との差が縮まった点 | 残った差 |
|---|---|---|
| 海岸 seed 8・9 | 外洋に面した崖で主節理と交差節理を決め、その交点から崖面を後退させた。割れ目の脇に傾きの浅い岩棚が残り、直下の岩塊から沖側へ角礫が小さくなる。中近景で差が見え、遠景で岬と入り江の輪郭を保った。遠・中・近の各視点で太陽60/38/20/10°の前後を撮影した。[Acadiaの節理と岩岸](https://www.nps.gov/acad/learn/nature/geology.htm) | 岩肌は滑らかで濡れの変化も少なく、切れ目の一部は同じ幅の縦溝に見える。棚の前縁と礫の広がりが2地点で似ており、水際で摩耗した礫への変化も残る |
| 洞窟 短い配置・長い配置 | 天井と壁の欠けから落下位置を決め、同じ節理方向の角岩3点と、周りに小さくなる岩片を置いた。長い帰路では曲がり角の内壁を起点とする反射光の近似を追加し、出口が見える手前から床の向きが読める。短・長とも前後で入場、石橋の下と上の通過、同じ屋外地点への復帰、同じ入口からの再入場を確認した。[Balconies Caveの崩落岩と外光](https://www.nps.gov/places/balconies-cave.htm) | 欠けの縁に丸みが残り、天井と岩片の間に影が入る角度では落下の対応を追いにくい。長い帰路も一部の足元は暗く、照らした範囲内で岩の凹凸が平たく見える |

別地点で再利用できた部品は、海岸の棚岩・割れ岩・角礫（DS-011のFBXをseed 8で32点、9で31点使用）と、洞窟の欠け・角岩・小岩片（短・長で同じ構成）。海岸では元の海陸と水路を保ち、支持面の傾斜31°以下で岩を地面に沈める。洞窟では入口と断面を共有し、崩落を橋の上下の歩行帯から外す。環境をまたいで使う配置条件は、先に崩落の起点と支持面を決め、起点に大きい岩、広がる方向へ小岩を置くこと。光は通路の長さと遮蔽に合わせて調整する。

洞窟Aの差分は `layered-cave` の `0f39183`。歩行比較の `RegionCaveWalkSmoke.Run` は `-caveRevision before|after` で形と光を切り替える。[海岸の前後48枚、洞窟の前後と短・長の帰路、Unityログ](<D:/AI-Runs/VastCore/coast-and-cave/refinement/index.html>)

#### 海岸Aの岩盤と水際の仕上げ

前回は写真材質を指定しても頂点に重みがなく、岩面の色と法線が効いていなかった。細密メッシュに重みを渡し、崖と棚は既存の `rock_boulder_cracked`、浜は `rocks_ground_06` を使う。海面からの高さで濡れを変え、水際の緩斜面には既存FBX `wash_sorted_cobbles` を小群で配置する。崖直下の角礫から浜の丸礫へつなぐ。横切れ目の最初の試作で鋭い三角が出たため、傾いた面の付近だけ勾配を弱め、縦の節理に短い段差を交差させる方式に変えた。

丸礫は海面上0.09〜1.27 m、傾斜25°以下を配置候補とする。群れを斜面に沿わせ、礫ごとにLOD0・1の底を地表へ2.4 cm沈める。最初は群れの端で影と礫が離れて見えたが、石ごとの接地後に収まった。通常メニューのseed 8・9で丸礫33・25群を確認し、遠・中・近を太陽4条件、水際視点を38°で前後撮影した。[NPSの実景、完成想定図、Unityの前後52枚とメニューの画面](<D:/AI-Runs/VastCore/coast-and-cave/refinement/coast-appearance.html>)

近景で岩肌の凹凸と、岩盤・濡れた地面・丸礫の区別が付いた。完成想定図に比べて中景の縦溝は大きく、岩棚の横の張り出しが弱い。礫も浜全体を埋める厚みには達しておらず、水際の泡の間隔が揃って見える。別地点では塗り分けと水際の高低差に従う配置を再利用し、礫の密度と岩棚の形を独立に変える。

### 海岸C 岩礁とポケットビーチ

本人がAの比較を確認し、Cの代表区間を指定した。外洋岸の seed 8・9 の低い候補に、岬に挟まれる砂浜と湾口の離れ岩を組んだ。沖の岩礁が波を受け、湾奥に砂が集まる関係を [NPSのSand BeachとOld Soaker](https://www.nps.gov/articles/000/geologic-story-of-sand-beach.htm)、低い岩棚に水が残る形を [USGSのPoint Reyes](https://www.usgs.gov/media/images/a-photo-tide-pools-0) で参照した。

Aの割れ棚・丸礫、岩肌 `rock_boulder_cracked` と礫ごとの接地を再利用した。岩棚は傾斜27°以下の支持面に低く埋め込み、平らな面にも岩肌を水平投影する。`Ground054` の砂は湾内に続け、丸礫は砂と岩の境界に寄せる。水面は最終地形から水深・底質・外洋への開きと連結を取り、溢れ口の周りは岩棚を空ける。低潮 −0.55 mでは海と別の水面（＋0.27 m）が凹部に残り、満潮 ＋1.02 mでは溢れ口を通って海とつながる。

通常メニューを使い、2 seed・遠中近・太陽4条件・2水位で、岩棚を仕上げる前後の48組とメニューを開いた直後の2枚を撮った。seed 8・9の棚は31・43点、丸礫は15・13群。露出した砂浜の集計面積は低潮から満潮で2,881→1,342 m²、3,090→1,454 m²。地域生成後の構築は494・390 ms（Unity Editor、各1回）。[実景・完成想定図・固定視点の前後・低潮と満潮](<D:/AI-Runs/VastCore/coast-and-cave/pocket-beach/index.html>)

初回は手前の斜面が潮だまりを隠したため、視点を固定して手前を低い波食棚にした。浅い段に割れ棚を埋め、短い節理を重ねて岩盤の縁を出す。Cでは地形自身の影が対岸に縦線を作ったため、地形の影の投射を切り、棚岩の接地影を残す。完成想定図に合わせた代表カットは、seed 8の低潮、太陽38°、縦FOV45°、俯角14°、波の時刻4.50秒を使う。[代表カットと完成想定図](<D:/AI-Runs/VastCore/coast-and-cave/pocket-beach/concept-comparison.html>)

対岸へ別メッシュの棚を重ねると出端が黒い帯に見えた。標高1.65 m以上の対岸の露岩で段の幅と高さを変え、既存地形の頂点を持ち上げると崖面と棚がつながった。浅瀬では底色・高さマップと水面法線を使い、空と対岸の反射を重ねても水底を読めるようにした。seed 8は667頂点を変更し、地形の三角形は増えない。湾の反射は既存マップを5点読む。潮だまりは2 seedとも低潮で孤立し満潮で外海へつながる。想定図との差は岩層の細かい割れ目と、映り込みの輪郭。再利用する場合は露岩・満潮位・溢れ口から岩層の範囲を決め、反射と底色を別々に評価する。[追加比較・代表カット・負荷](<D:/AI-Runs/VastCore/coast-and-cave/coast-polish.html#c>)

潮間帯の配置見本は [Intertidal rock shelf.prefab](../../Assets/Art/Models/NAT/nat_stratified_slab/Intertidal%20rock%20shelf.prefab)。DS-011の水平棚、割れた棚、先細りの棚を重ね、Poly Havenの `rock_boulder_cracked` を使ったURP/Lit 1材質で組む。幅4.86 m、岸方向ローカル＋Zに9.25 m、支持面Y=0から上に1.09 m、下に0.25 m。LOD 0・1は11,520・4,424三角形。支持面と岸の向きを合わせ、路肩と溢れ口を空ける。Unityの仮設水面で接地と位置替えを確認した。DS-013の3地点は水環境側で照合する。[配置画像、GUID、元FBX](<D:/AI-Runs/VastCore/coast-and-cave/pocket-beach/intertidal-shelf-placement.html>)

### 海岸B 砂浜と砂丘

本人がCの比較を確認し、Bの代表区間を指定した。外洋につながる低い岸2地点を選び、緩い斜面を波打ち際から前砂丘まで続けた。湿砂と乾砂の境、砂浜上部の高潮による漂着、裸砂を挟む草の分布を参照した。[Cape Codの砂浜と植生](https://www.nps.gov/caco/learn/nature/beaches.htm)・[High Headの砂丘](https://www.nps.gov/caco/learn/nature/sand-dunes.htm)

Cの海への連結判定、水深と砂底のマップ、砂の `Ground054`、潮位から0.03〜0.83 mの範囲で弱まる濡れを共用した。海面と濡れ砂で同じ潮位・波の時刻を使い、遡上後の水膜に残った泡が引き波でちぎれ、次の波の前に薄くなる。高潮位＋1.02 mより10 cm以上高い緩斜面に漂着片をまとめ、Aの流木・Cの丸礫を傾斜20°以下の支持面に置く。礫の底を個別に沈め、株の配置点は漂着帯から陸側3 m以上にする。草株アトラスは低い群落と奥に使い、前砂丘の長い葉は根元・中ほど・先で曲げ、根元をずらして重ねる。[USGSの遡上帯](https://www.usgs.gov/media/images/waves-flow-a-beach-after-a-wave-break-area-called-a-swash-zone)

通常メニューから seed 8・9、遠・中・近、日照4条件、2水位で固定視点を再撮影した。中央断面では低潮から満潮へ水際が陸側に15.41・15.79 m動き、露出砂は12,638→6,100 m²、12,602→6,123 m²。漂着帯と草の位置は共通。前砂丘の近景で葉が重なり、引き波の泡が砂の上に残る。想定図と比べ、奥の草群の密度と波の厚みに差が残る。緩斜面では高潮位を基準に漂着帯を固定し、草と波の可動範囲を分けて再利用する。[参考写真・完成想定図・前後と引き波の位相](<D:/AI-Runs/VastCore/coast-and-cave/coast-polish.html#b>)

地形の近距離格子は20.48万三角形。seed 8の草はアトラス80,310→75,882、立体の葉52,974→119,045三角形。草を入切した描画・読み戻しの中央値は8.28 ms（切）・9.04 ms（入）、Unity Editor・1600×900・RTX 4060 Ti、各36回。水膜・残泡の入切とCの計測は比較ページに掲載する。

景観の採否と横展開は、本人が比較を見て決める。PC Playerでの1.2 ms予算と地域探索から洞窟入口への接続は、段5の残りの確認項目。

## 森林・密林・自然公園

本人の依頼は、調査とデザイン提示を繰り返し、全体のまとまりから各植生の形へ落とし込み、後続の自然地形でも使える部品とバリエーションにすること。比較では2つの地域 seed から、傾斜と水域を見て選んだ森林の地点に3案を載せる。密林や公園を同じ地形に載せたのは、植生と地表の差を見比べるため。実際の熱帯や公園の適地選びは別途確かめる。

| 景観 | 遠景・中景・近景で出す違い | 参照 |
|---|---|---|
| 温帯の森林 | 針葉樹と広葉樹の群れと切れ間。歩行時に幹の間から奥が見え、足もとには落葉と倒木際のシダがある | [遠 ブルーリッジ](https://www.nps.gov/places/chestnut-cove-overlook.htm)・[中 林床と道](https://www.nps.gov/media/photo/gallery-item.htm?gid=03151F2A-155D-4519-3E325ACD1F3E1115&id=024234bd-155d-4519-3e8c-508657815a21)・[近 シダ](https://www.nps.gov/places/deerfield-nature-trail-stop-14-marginal-wood-fern.htm) |
| 湿潤な密林 | 幅のある樹冠が重なり、下の樹冠や大きな葉で見通しが短くなる。手前で張り出す根、幹に沿うツル、湿った石を読む | [遠 エルユンケの斜面](https://www.usgs.gov/media/images/rainforest-el-yunque-national-forest)・[中 USDAの森林アトラス Tabonuco forest](https://research.fs.usda.gov/download/treesearch/56095.pdf)・[近 幹の着生面](https://npgallery.nps.gov/AssetDetail/CED05EAC-1DD8-B71B-0B5652C658C8F777) |
| 林縁の自然公園 | 草地が空いた面として続き、道から林縁の段差が見える。踏まれた土、低い草、低木、高木へつなぐ | [遠 ヨセミテの草地](https://www.nps.gov/yose/learn/nature/meadows.htm)・[中 草地と遊歩道](https://home.nps.gov/yose/planyourvisit/meadows.htm) |

樹冠の高さ・広がり・開口を先に決め、林床と支持面の部品は各視点で必要になったところへ追加する。[樹冠の高さと半径から林の層を調べたUSFS研究](https://research.fs.usda.gov/treesearch/25032)と、開口だけでは林床を説明しきれない[下層植生と地形の観測](https://research.fs.usda.gov/download/treesearch/6246.pdf)を設計の根拠にした。写真に合わせる寸法や密度は試作値。

| 見せる役割 | 共通化する部品と配置条件 |
|---|---|
| 高木・若木 | 針葉、枝が広がる樹形、高い広葉樹の3形。幹、枝の高さ、樹冠、根を組み替える。若木は広がる樹形を小さくして密林の中層に使う |
| 低木・下草・シダ | 低木・細葉の草・羽状のシダ・大きな広葉草本。日陰と開けた草地で形と量を変える。道の縁は株の張り出しを見込んで空ける |
| ツル・菌類 | ツルは幹に沿わせる。菌類の子実体は腐朽した木片の表面に限って付ける。既存の倒木と岩7点を各景観で再利用する |
| 苔・藻 | 苔は湿った岩・倒木の露出面を、将来は幹と枝の着生面も使う。藻は水辺側で水面高・接水・流れ・基質を受けて決める。沢や岸の岩では露出面の植生と接水面の被膜を同じ位置で比較する。[NPSの着生・倒木](https://www.nps.gov/olym/learn/nature/temperate-rain-forests.htm)・[EPAの付着藻類と水深・流速・基質](https://archive.epa.gov/water/archive/web/html/ch06main.html) |

形の種を替えると、同じ位置・高さ・向き・道を保ったまま個体のメッシュ6変種が入れ替わる。配置の種を替えると、群れ・植物の構成・個体の寸法が変わる。地点の seed は地域地形を替える。道と樹木の位置は場面に固定し、カメラ移動で再配置しない。

### 比較と再生成

Unityの入口は `Vastcore > Region Map > Woodland Samples`。全方向の撮影は次のPowerShellで実行できる。

```powershell
.\scripts\region-woodland.ps1
.\scripts\region-woodland.ps1 -Preset Forest -Seeds 8 -LayoutSeed 8 -ShapeSeed 17 -SunAltitudes 38 -OutDir artifacts/region-map/woodland-shape17
```

seed 8 と 9 の2地点で遠・中・近、日照角60/38/20/10°の既存植生と再試作を撮影。38°では間に「樹冠と道」の版を入れ、林床と下層を足した影響を比較した。初回は林床が一様な緑で、針葉樹は平たい葉の段に見えた。再試作では樹冠に厚みと枝の高さ差を入れ、落葉側の色を樹冠と合わせ、道の縁に落葉を散らした。葉を増やすのは確認用の道の近くに絞った。[ラフ、初回、2地点の画像162枚](<D:/AI-Runs/VastCore/woodland-environments/index.html>)

| 景観 | 再試作から理想形までの差と次に試すこと |
|---|---|
| 森林 | 針葉と広葉の差、日陰と道は読める。遠景は群落の塊がまだ細かく散り、林床の粒と樹皮の粗さも弱い。既存形の樹冠をまとまりごとに寄せ、空いた部分に落葉・光をつなげて再撮影する |
| 密林 | 若木の低い樹冠が所々で張り出し、幹と枝を結ぶツルやシダの重なりが見える。仕上げの比較と残る差は下の「湿潤な密林の仕上げ」 |
| 自然公園 | 草丈と被覆を踏まれた土から林縁まで変え、枝先の葉群の間から路肩へ木漏れ日が落ちる。2地点の比較は下の「林縁の自然公園の仕上げ」。 |

Unity 6000.3.6f1、PC品質、1600×900。植生・道・林床・Props の追加構築は地域と基準地形を除いて0.47〜1.22秒（各地点各案1回）。密林は樹木と下層で約373〜376万三角形（場面全体）。次のパッケージでも種数を足す前に、遠景の群れと中景の余白、近景の接地を前後で見比べ、足りない役を1つずつ追加する。PC PlayerのGPU増分、地域探索からの接続、接水面の実描画が未確認。

### 温帯の森林の先行仕上げ

本人は先行する案に温帯の森林を選んだ。遠景は数十〜100 mのまとまりで樹冠の疎密と針葉樹の割合を変え、まとまりの中に切れ間を残す。背丈は群落と個体の両方で変える。近景には実寸2.1 mの写真材質1組で落葉、小枝、露出土を入れ、道の脇だけに盛り上がった落葉を重ねる。参照は[Acadiaのマツと広葉樹の混交林](https://irma.nps.gov/DataStore/FileSource/Get/2166804?filename=1+acadrpt.pdf) の WPM と [Poly Haven Forest Floor](https://polyhaven.com/a/forest_floor)。

同じカメラと日照で先行見本を2地点56枚撮影。遠景で群落の間に地面がまとまって見え、近景で倒木・シダの周りの落葉が読めるようになった。樹形を増やさず、樹木はseed 8で2,715→3,062本、9で2,646→3,046本。追加構築は各0.99・0.58秒。形だけの変更で位置・高さ・向きが保たれ、水域と道を空ける EditMode 検査を含む50件が通過。落葉の色・法線・粗さは素材検査で指摘なし。[先行見本と試作の比較](<D:/AI-Runs/VastCore/woodland-environments/index.html>)

近景の広葉は枝先で重なる葉に分け、針葉は細い葉房を枝に沿って重ねた。途中の試写で針葉樹の枝が透けすぎたため、枝の中ほどにも小さな葉房を戻した。道は同じ地面の上で踏まれた土から落葉へ移り、凹凸と落葉の量が道の中央ほど小さくなる。葉の変更を近景に絞り、森林の道と路肩は別々に接地を判定する。

seed 8 と 9、同じカメラと日照4条件で前後112枚を撮影。通常の `Vastcore > Region Map > Woodland Samples > Forest` からも seed 8 の Game ビューを確認し、RegionMap の EditMode 検査31件が通過した。場面全体の樹冠と下層植生は seed 8 / 9 で約229万 / 231万から270万 / 282万三角形に増えた。PC Player の GPU 負荷は未計測。[参考写真、完成想定図、Unityの前後比較と通常画面](<D:/AI-Runs/VastCore/woodland-environments/closeup-review/index.html>)

完成想定図に比べ、葉房の大きな面、落葉の厚み、樹皮の粗さ、樹林の外の遠い丘に差が残る。密林は低い樹冠の疎密を先に変え、公園は道の縁に沿って裸地から草丈へ段階を設ける。別パッケージでも、群落のまとまりと足元の接地を同一視点・別地点で比較し、形を細かくする距離と描画負荷を一緒に見直す。

2026-11-28、DS-015 パイプライン（共有資産再利用＋CC0素材＋2巡自律収束）を温帯の森林へ適用した。Tier 1 として既存の `RegionParkFoliage.shader` と `meadow_foliage_blade_diff_1k.jpg` を共有し、Tier 2 として CC0 樹皮 1K PBR（[Poly Haven bark_brown_02](https://polyhaven.com/a/bark_brown_02)）と、Blender 5.2 Cycles＋CC0 針葉からベイクした 2×2 アルファ抜き枝葉アトラス `WoodlandFoliage.png`（`scripts/bake-woodland-foliage.py`、`tree_small_02`・`fir_sapling_medium`）を導入。広葉樹・針葉樹・低木・`FloorMat` を実シルエット影付きの交差カードへ置換し、三角形数を 314万→137万（−56.3%）、追加構築を 1,015→701 ms（seed 9: 1,119→697 ms）へ削減しつつ質感を向上した。seed 8・9 の遠中近×太陽4条件、`RegionMapTests` EditMode 37/37、`check-env-package-review.ps1 -RequireGroundEvidence` を通過（PC Player GPU 時間は未計測）。[DS-015 枝葉カード比較ページ](<D:/AI-Runs/VastCore/woodland-ds015-cards/index.html>)

### 湿潤な密林の仕上げ

約4〜8 mの若木の枝を低く広げ、配置seedで低い樹冠の群れと切れ間を散らす。道脇は接地と通路の幅を確かめて、近くのシダに小さな株を重ねる。ツルは幹の根元に沿って上がり、その木の外側の枝へ弧を描く。温帯林の広葉と落葉、地表上で土から落葉へ移る道を再利用した。参照は[エルユンケの斜面](https://www.usgs.gov/media/images/rainforest-el-yunque-national-forest)、[ブキティマの林内](https://commons.wikimedia.org/wiki/File:Jungle_off_trail_in_Bukit_Timah_Preserve,_Singapore.jpg)、[岩際に重なるシダ](https://www.usgs.gov/media/images/marl-limestone-outcropping)。

初回の試写では縦に長いツルが反復し、近景以外にも細部が多かった。ツルの本数と遠いシダ・葉房の形を絞り、最終調整で幹に沿う部分と大小のシダの組を加えた。seed 8 / 9 の植生は修正前の約376万 / 373万三角形から、最初の試写で約483万 / 506万、最終で約433万 / 438万。追加構築は最終で1.93 / 1.38秒（地形生成を除く各1回）。PC PlayerのGPU時間は未計測。

同じカメラと日照4条件、seed 8・9で前後108枚を撮影。通常の `Vastcore > Region Map > Woodland Samples > Rainforest` からseed 8のGameビューを確認した。RegionMapのEditMode検査は33件通過し、配置seed 8・9のテストで、形seedを変えても群れの位置と道・水際の間隔が保たれた。[写真・完成想定図・Unity前後比較と通常画面](<D:/AI-Runs/VastCore/woodland-environments/rainforest-finish/index.html>)

完成想定図と比べ、道脇に広い裸地が残り、近いツルの一部に曲がりの角が見える。次の植生では、樹冠の切れ間と林床の被覆を独立に調整し、支持面に沿う節を近景と別地点で確かめる。

### 林縁の自然公園の仕上げ

既存の遊歩道の形と共通の樹木・低木を活かした。道は地面の材質で踏まれた土から低い草へつなぎ、草地は草丈と株の間隔を変え、林縁に背の高い草と低木を寄せた。最初の試写で草の面が太く、日陰に入る道が見えにくかったため、近くの株は葉を細く曲げ、路面は日陰でも追えるよう明度を調整した。参照は [Cook’s Meadowの遊歩道](https://www.nps.gov/yose/planyourvisit/cooksmeadowtrail.htm)、[草地と林縁](https://home.nps.gov/yose/blogs/a-view-from-cooks-meadow.htm)、[木陰の草株](https://npgallery.nps.gov/AssetDetail/b6c396513b3b41a791fa3d8a43e08b7a)。

`Vastcore > Region Map > Woodland Samples > Nature Park` で開き、PlayのGameビューで Space が自動歩行と停止、W / S が前後移動、A / D が見回し、Home が開始位置に戻る操作。道幅にわたって接地できる連続区間に沿い、高さ1.64 mで進む。Unityの登録メニューを実行し、別起動のseed 8と9でそれぞれ約144.2 mの終点まで到達した。両方の開始・草地・林内をPlayで撮影し、RegionMapのEditMode検査34件が通過した。別の地形で歩くときはEditor起動引数 `-regionSeed` を指定する。バッチ撮影は `.\scripts\region-woodland.ps1 -Preset NaturePark -Seeds '8,9' -SunAltitudes 38` で、`-LayoutSeed` と `-ShapeSeed` で配置と形を個別に調整できる。

同じカメラと日照4条件で、修正前後各54枚を比較した。植生はseed 8で約166万→184万、seed 9で約163万→182万三角形。最終の追加構築はseed 8で0.61秒、seed 9で0.55秒（地形生成を除く各1回）。PC PlayerのGPU時間は未計測。[参考写真・完成想定図・Unityの前後比較とPlayの画像](<D:/AI-Runs/VastCore/woodland-environments/nature-park-finish/index.html>)

完成想定図との再比較では、短草を立体メッシュだけで加えた試写で平らな隙間が残り、短草は約100万三角形になった。既存の草株アトラスを2方向から重ね、歩道から10 m以内で曲げた葉を併用した。根元は投影の両端で地面を確かめ、路肩で草丈と配置密度を徐々に下げた。草地の写真材質と、葉の表面テクスチャは既存のものを再利用した。[草株アトラスの元素材](https://polyhaven.com/a/grass_medium_01)

樹冠は枝先の大きな面を小さな葉群に分け、向きと重なりで明暗をつけた。影の濃さを変えた試写では影の大きな輪郭が残った。葉群の隙間を太陽の方向にそろえて影へ映すと、葉が重なっても木漏れ日の穴が残る。幹と岩の接地影も見える。同じ構図で短草、葉群の隙間、影の強さを一つずつ切り替えた。

最終版はseed 8・9の同じカメラと日照4条件で再撮影し、Unityの登録メニューからPlayで各144.2 mを歩いた。RegionMapのEditMode検査は34件通過。植生は約310万・298万三角形、追加構築は1.94・1.33秒（地形生成を除く各1回）。PC PlayerのGPU時間は未計測。[参考写真・完成想定図・3巡のUnity比較とPlayの画像](<D:/AI-Runs/VastCore/woodland-environments/nature-park-finish/refinement/index.html>)

想定図より、手前まで続く広い木陰と細かな葉の重なりが弱い。別の景観でも、立体の草丈、地表の被覆、影の穴と濃さを個別に切り替えて見分ける。インポスターの検討には同じ歩行経路を使い、輪郭と接地影を比較する。

### 林縁の涸れ沢と小径

自然公園の独立試作。浅い沢の内側に砂州と丸礫、段の上に落葉とシダ・草株・倒木を置き、隣の小径を約47 m歩けるようにした。砂・Wash・Talus・Forest Floorの実寸PBR、DS-011の丸礫と倒木、MeadowTussocksを再利用し、立体の樹木とシダにCC0モデルを使った。

`Vastcore > Region Map > Woodland Samples > Dry Creek and Footpath` からPlay。Spaceで自動歩行と停止、W / Sで前後、A / Dで見回し、Homeで開始位置へ戻る。既定はseed 8。seed 9はEditorの起動引数 `-regionSeed 9`。Unity 6000.3.6f1の登録メニューから、両seedで終点まで歩行した。

同じ目線と俯瞰で2 seed・日照4条件を3巡比較した。岸の断面を浅くし、落葉と砂礫の境界を高さに沿わせた。同数の配置では丸礫を曲がりの内側に寄せると裸地を残せた。淡い岸の帯と奥の樹冠の薄さは監修用の比較に残した。[完成想定・Unity比較・Playと計測](<D:/AI-Runs/VastCore/woodland-dry-creek/index.html>)

Windows Development Playerはビルドと起動まで確認。通常起動と `-batchmode` でGPUフレーム時間の計測に必要な標本を取得できず、1600×900での1.2 ms増分予算は未確認。比較ページにEditorでの構築時間と、描画から1画素を読み戻すまでの時間を掲載した。
