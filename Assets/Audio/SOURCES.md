# Assets/Audio 出所記録（公開リポジトリに入れる音）

`Resources/GameAudio/<cue>.ogg` と `<cue>_01..16.ogg` を `VoyageAudio` が名前で引く。
`Local/`（gitignore）は所有・Pixabay 素材で、出所は `Local/SOURCES.md`。同名の cue は Local が優先される。

住宅の降雨パイロットは、導入済みの DJ Digital Ruby (Jeff Johnson) [Weather Maker](https://assetstore.unity.com/packages/tools/particles-effects/weather-maker-volumetric-clouds-and-weather-system-for-unity-60955) のローカルクリップ `WeatherMakerRainHeavy.ogg` を参照する。[Unity Asset Store 標準 EULA](https://unity.com/legal/as-terms) の素材で、クリップ本体は管理対象外の `Assets/WeatherMaker/` に置く。素材が未導入の端末では雨の映像と操作を利用でき、雨音は鳴らない。

## CC0/（CC0 1.0。取得日 2026-11-28。ffmpeg/numpy で 44.1kHz ogg 化、単発は無音を切りピーク正規化、ループは終わりを頭へ等電力で重ねて継ぎ目を消した）

| cue | 元のファイル | 取得元 |
|---|---|---|
| foot_grass / foot_wood / foot_carpet / foot_concrete | footstep_<面>_000〜004 | Kenney Impact Sounds https://kenney.nl/assets/impact-sounds |
| foot_leaves | footstep00〜09 | Kenney RPG Audio https://kenney.nl/assets/rpg-audio |
| sfx_cloth / sfx_metal_click / sfx_valve / sfx_metal_pot | cloth1〜4 / metalClick / metalLatch / metalPot1〜3 | Kenney RPG Audio |
| sfx_radio_tune | computerNoise_000〜003（先頭 1.3 秒） | Kenney Sci-fi Sounds https://kenney.nl/assets/sci-fi-sounds |
| foot_snow / foot_gravel | Walking_on_snow_covered_gravel_01〜08 / _and_ice_01〜08 | Corsica_S（抽出 qubodup）https://opengameart.org/content/42-snow-and-gravel-footsteps |
| foot_sand / foot_stone | Fantozzi-Sand* / Fantozzi-Stone* | Fantozzi（qubodup）https://opengameart.org/content/fantozzis-footsteps-grasssand-stone |
| amb_forest | Forest_Ambience.mp3 | tinyworlds https://opengameart.org/content/forest-ambience |

## Generated/（このリポジトリで合成。外部素材なし。CC0 として扱う）

music_title / ship / map / plains / ground / forest / desert / coast / snow / highland（2026-11-28 本人が聴き比べで全曲を合成に決めた）。
デチューンしたノコギリ波のパッド、Karplus-Strong の撥弦、FM の鐘、帯域ノイズ、減衰ノイズの畳み込み残響で作り、尾を頭へ足して継ぎ目なくループする。
生成スクリプトはリポジトリ外（`D:\AI-Runs\VastCore\voyage\tools\synth_music.py`）。
