# VastCore

seed から地域一帯の詳細な鳥瞰図を自動で作り、その上にポイントクリック的な宝探しの探索ゲームを載せるための Unity プロジェクト。目的と優先順位は [docs/SSOT_WORLD.md](docs/SSOT_WORLD.md)、全体工程は [SP-021](docs/02_design/REGION_MAP_EXPLORATION_SPEC.md) が持つ。

- **今どこにいるか**: [CONTINUATION.md](CONTINUATION.md)（現在地・判断待ち・次の一手）。詳細は [docs/runtime-state.md](docs/runtime-state.md)。
- **どの文書がどこにあるか**: [docs/NAV.md](docs/NAV.md)。
- **開発 branch**: `codex/vc-development-readiness-20260711`。GitHub の既定 branch `master` は歴史的なもので、現在の開発の正本ではない。

以前の主経路（DualGrid + HeightMap + Prefab Stamp による構造物配置）は 2026-11-21 から保留で、コードは `Assets/Scripts/` の Core・Generation・Terrain などに残っている。2025-10 時点の「v1.0.0」の説明はこの README から外した（git の履歴に残る）。

## 必要なもの

| 用途 | 必要なもの |
|---|---|
| Editor で開く・コンパイル・テスト | Unity `6000.3.6f1`（[ProjectVersion.txt](ProjectSettings/ProjectVersion.txt) が正）、Unity Hub へのサインイン |
| モデル・テクスチャの取得 | Git LFS（`git lfs pull`） |
| Unity を使わない確認と検査 | .NET SDK 9 以上、Python 3、Node.js 22 以上、PowerShell |

晴天の空に使う Weather Maker は購入済みの Asset Store パッケージで、このリポジトリには含めない（各端末で導入する）。

## 動かす

```powershell
git switch codex/vc-development-readiness-20260711
git lfs pull

# 探索画面を Editor で開いて再生する（現代試作の地域、seed 9）
./scripts/region-map.ps1 -Mode play -ModernDevelopment -Seed 9

# Unity を起動せずに鳥瞰図を書き出す
dotnet run --project tools/RegionMapPreview -c Release -- --seed 9 --out artifacts/region-map
```

`region-map.ps1` のほかのモード（`setup`・`explore`・`view3d`・`build-windows`）は、スクリプト冒頭の説明を見る。

## 確かめる

| コマンド | 確かめること | Unity |
|---|---|---|
| `./scripts/check-foundation.ps1` | 状態文書、アセンブリ構成、`.meta` と GUID、`RegionMap/Core` の単体コンパイル、テクスチャの規則 | 不要 |
| `./scripts/check-compile.ps1` | 全アセンブリのコンパイル | バッチ起動 |
| `./scripts/run-tests.ps1 -TestMode editmode` | EditMode / PlayMode のテスト。失敗したテスト名を出す | バッチ起動 |

終了コードは共通で、`0` = 通過、`1` = 検査して問題あり、`2` = 検査できなかった（Unity が無い・ライセンスが無い・同じプロジェクトを別の Unity が開いている、など）。Editor を開いたまま確かめる方法と、エラーが出た時の手順は [COMPILATION_GUARD_PROTOCOL](docs/03_guides/COMPILATION_GUARD_PROTOCOL.md)。

## 構成

| 場所 | 中身 |
|---|---|
| `Assets/Scripts/RegionMap/` | 地域の生成と鳥瞰図（`Core/`、Unity 非依存）、3D 表示と探索画面（`View/`）、Editor の入口（`Editor/`） |
| `Assets/Scripts/Voyage/` | タイトル・船内・会話・画面遷移 |
| `Packages/com.vastcore.weather/`・`com.vastcore.water/` | 気象と水の共有パッケージ |
| `Assets/Art/`・`Assets/Resources/` | モデル・テクスチャ・環境パッケージ |
| `tools/RegionMapPreview/`・`tools/TextureAudit/` | Unity を使わないコンソール（鳥瞰図の書き出し、テクスチャの検査） |
| `scripts/` | 入口と検査のスクリプト |
| `docs/` | 仕様（`02_design/`）、手順（`03_guides/`）、状態と規則 |

アセンブリの依存と名前空間の規則は [ASSEMBLY_ARCHITECTURE](docs/02_design/ASSEMBLY_ARCHITECTURE.md)、作業の規則は [REPO_LOCAL_RULES](docs/REPO_LOCAL_RULES.md)。
