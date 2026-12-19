# VastCore の Haiku 作業カード一覧

回す順は上から。最初の3枚（HK-VC-001〜003）は互いに依存しない。基準 branch は `codex/vc-development-readiness-20260711`。

| ID | 種類 | 終わると分かること | Status |
|---|---|---|---|
| [HK-VC-001](HK-VC-001.md) | 構造の書き出し | 29個のアセンブリの依存地図（形の確かめ用の小さいカード） | open |
| [HK-VC-002](HK-VC-002.md) | 調査 | Unity なしで地図を作る RegionMapPreview の全オプションと使い方 | open |
| [HK-VC-003](HK-VC-003.md) | 試作 | 判断待ち V2（`IncisionThreshold`）の4案で seed 9 の都市がどう動くかの数値と画像 | open |
| [HK-VC-004](HK-VC-004.md) | 調査 | `scripts/` の道具44本が何をし、Unity や GPU 枠が要るか | open |
| [HK-VC-005](HK-VC-005.md) | 定型の検証 | `check-foundation.ps1` の6検査の所要時間と、失敗したときの読み方 | open |
| [HK-VC-006](HK-VC-006.md) | 調査 | 再開時に読む文書の参照切れ | open |

カードを足すときは `../CARD_TEMPLATE.md` から作り、この表に1行足す。Status は各カードの `Status:` 行が正本で、この表は検収のときに上位が合わせる。
