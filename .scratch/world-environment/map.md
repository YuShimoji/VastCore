# VastCore の景観と世界の変化を分野ごとに検証する
Label: wayfinder:map

## Destination

植生の再挑戦と各分野の研究・実装を始められるよう、分野ごとの初回の題材、比較方法、合格条件、依存関係を決める。個別に欠点が見える場所を選び、合流時は同じ場所で比較する。

## Notes

- [植生ライン](codex://threads/01a26df4-f502-7070-8d23-e88ca737505a)の基準版は `6a208de7`。草一株は独立評価で不合格。G0（単体）を維持し、俯瞰は並行研究。G1（5 m）→ G2（30 m）→ G3（150 m）→ 本編 → 複数地域の段階は植生用。[SP-011](../../docs/02_design/ECOSYSTEM_GENERATION_SPEC.md) §7–8 は地図作成時にローカル差分で、基準版には未収録。
- [制作手順](../../docs/02_design/ENVIRONMENT_PRODUCTION_PIPELINE.md)・[描画仕様](../../docs/02_design/SPATIAL_RENDERING_TECH_SPEC.md)・[段9の順序](../../docs/02_design/REGION_MAP_EXPLORATION_SPEC.md)・[現況](../../docs/runtime-state.md)を優先。既存の採択と保留を引き継ぐ。新しい景観は完成想定図の本人確認後に制作する。
- 分野担当は現行版、別方式、要素を省いた場合を、参考と同構図のUnity実画面で比べる条件を決める。最高品質を先に残し、負荷計測と最適化を分ける。制作担当と独立評価担当を分け、技術確認と本人の表現・素材採択を区別する。
- 各回答には比較地点・変える条件・固定条件・失敗の見分け方・次工程の前提・担当と戻し先を含める。統括が[依頼単位](../../docs/OPERATOR_WORKFLOW.md)へ分けられれば完了。チケットの解決は製品の合格を意味しない。
- Wayfinder で [子票](issues/) を番号順に参照。未解決の依存がない open を選び、着手前に claimed にする。種類に応じて prototype、research、または grilling と domain-modeling を使う。回答は子票の Answer に残し resolved にする。

## Decisions so far

- [同じ風を草木と水面で見分ける観察根拠は何か](issues/08-wind-evidence.md)　弱い風の目印を整理し、草・湖・川で別々に確かめる条件を特定した。

## Not yet specified

- どの局所的な差が遠景や別地域で再発するか。個別比較で判明した原因から、通常ダイブでの追加観察を絞る。
- 痕跡のうち何が天候や再訪で変わる必要があるか。初回の見え方を決めてから、経過時間を扱う範囲を切り出す。

## Out of scope

初回の生き物・人物の姿と行動は後続。今回は痕跡まで。製品実装、素材購入、本編への統合、最終美術採択はこの地図の完了条件に含めない。
