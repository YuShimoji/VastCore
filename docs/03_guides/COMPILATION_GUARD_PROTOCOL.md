# Compilation Guard Protocol

本ドキュメントは、Unity コンパイルエラーの**予防**と**発生時の体系的診断**手順を定める。
「エラーが出た → とりあえず直す → 新しいエラー → また直す」の泥沼ループを断ち切るためのプロトコルである。

最終更新: 2026-12-05

---

## 1. 予防 (実装前)

### 1.1 事前チェック (Pre-flight)

コード変更を開始する**前に**確認する:

```
1. 変更対象ファイルがどのアセンブリに属するか特定する
2. そのアセンブリの参照先を ASSEMBLY_ARCHITECTURE.md で確認する
3. 追加する using / 参照する型がその参照先に含まれるか確認する
4. 同名の型が他のアセンブリに存在しないか検索する
```

2〜4 のうち、表と asmdef の一致・参照の向き・同名型の重複は `python scripts/check-assemblies.py` が Unity 無しで確かめる（数秒）。asmdef や型を足した後は、Unity を起動する前にこれを通す。

### 1.2 禁止パターン一覧

| パターン | 症状 | 予防策 |
|---------|------|--------|
| 別アセンブリに同名型を定義 | CS0029, CS0433 | 型追加前に `rg "class TypeName"` で検索 |
| interface を FindFirstObjectByType に渡す | CS0311 | Tag + GetComponent パターンを使用 |
| asmdef にない参照先の using | CS0234, CS0246 | using 追加前に asmdef の references を確認 |
| C# 10 以降の機能使用 | CS8773 等 | struct コンストラクタ等は使わない |
| #if の外にオプショナルシンボル | CS0103, CS1061 | コード全体を #if で囲む |
| autoReferenced:false のアセンブリの型を Assembly-CSharp から使用 | CS0246 | autoReferenced を確認、または asmdef を作成 |
| 下位から上位への参照追加 | 循環参照 | DAG を事前確認 |

---

## 2. 検証 (実装後)

### 2.1 最小検証 (必須)

実装完了後、以下の順序で検証する:

#### 2.1.1 自動検証 (推奨)
リポジトリルートから以下のスクリプトを実行することで、Unity をバックグラウンドで起動し、コンパイルエラーの有無を確認できる。

```powershell
.\scripts\check-compile.ps1
```

- 成功時: `✓ Compilation check passed.` と表示され、終了コード `0` を返す。
- 失敗時: エラー内容がコンソールおよび `artifacts/logs/compile-check.log` に出力され、非ゼロの終了コードを返す。
- 終了コードは `check-compile.ps1` と `run-tests.ps1` で共通（`scripts/lib/unity-batch.ps1`）: `0` = 通過、`1` = 検査して問題あり（コンパイルエラー、失敗テスト、実行0件）、`2` = **検査できなかった**（Unity の版が未導入、ライセンス無し、同じプロジェクトを別の Unity が開いている、パッケージ解決の失敗、時間切れ）。`2` を「失敗した」とも「通った」とも報告しない。
- 起動前に `Temp/UnityLockfile` と同じ `-projectPath` の Unity プロセスを調べ、使用中なら Unity を起動せず `2` で返す。別の場所を確かめる時は `-ProjectPath <写し>`。
- Unity は `ProjectVersion.txt` と同じ版だけを使う。無ければ `2` で止まり、別の版では開かない（別の版で開くと ProjectSettings・Packages・Library が書き換わる）。別の場所の同じ版は `-UnityPath` か `UNITY_PATH` で渡す。
- `run-tests.ps1` は結果 XML から件数と失敗したテスト名を出す。絞る時は `-TestFilter <名前か正規表現>`、既にある XML（`unity test` の出力を含む）の要約だけなら `-Summarize <XML>`。止まった Unity を待ち続けないためには `-TimeoutMinutes <分>`。

#### 2.1.2 Editor を開いているとき（Unity CLI と `com.unity.pipeline`）
`Packages/manifest.json` に `com.unity.pipeline` 1.0.1 がある。Unity CLI（`unity`、Hub 導入分）で、開いている Editor に直接聞ける。同じプロジェクトを開く Editor が複数あり得るので、`--project-path` を毎回付ける。

```powershell
unity status --until-ready --project-path <プロジェクト>      # ready になるまで待つ
unity recompile --project-path <プロジェクト> --format json   # 0=通過、6=コンパイルエラー（file/line/code 付き）、7=Editor に届かない
unity command console get --project-path <プロジェクト> -- --level error --tail 20
```

- Editor が起動時からコンパイルエラーを抱えていると Safe Mode になり Pipeline が読み込まれない（exit 7）。そのときは `unity status` でエラーを読み、2.1.1 の経路を使う。
- テストは Editor を閉じて `unity test <プロジェクト> --mode EditMode --output <Assets 外の XML>`（0=合格、8=失敗あり、6=判定なし）。**該当0件でも exit 0** になるので、XML の `test-run/@total` が 0 なら不合格として扱う（`scripts/run-tests.ps1` は常にこの判定をする。`-Summarize <XML>` に渡せば `unity test` の出力も同じ判定で読める）。開いている Editor では `unity command test run --project-path <プロジェクト> -- --mode editor` が使え、こちらは0件一致を exit 2 で拒否する。
- 2026-11-30 の試験（HEAD `fcff13e`）: `unity recompile` はエラー検出 24 秒・修正後 11 秒、EditMode 759 件は開いた Editor で 125 秒・バッチで 152〜157 秒、`run-tests.ps1` と `unity test` の XML は件数と失敗名が一致。

### 2.2 エラー発生時の診断フロー

エラーが発生した場合、**場当たり修正を禁止**し、以下のフローに従う:

```mermaid
flowchart TD
    A[コンパイルエラー発生] --> B{エラーコードの分類}
    B -->|CS0234, CS0246| C[型/名前空間が見つからない]
    B -->|CS0029, CS0433| D[型の重複/競合]
    B -->|CS0311| E[generic 制約違反]
    B -->|CS8773| F[C# バージョン非対応]
    B -->|CS0103, CS1061| G[シンボル未定義]

    C --> C1[1. 型の定義元アセンブリを特定]
    C1 --> C2[2. 参照元の asmdef に参照があるか確認]
    C2 --> C3{参照がある?}
    C3 -->|No| C4[asmdef に参照を追加 + ASSEMBLY_ARCHITECTURE.md 更新]
    C3 -->|Yes| C5[using 文が正しいか、autoReferenced を確認]

    D --> D1[1. 同名型を全アセンブリから検索]
    D1 --> D2[2. 正式な定義元を ASSEMBLY_ARCHITECTURE.md で確認]
    D2 --> D3[3. 重複側を削除し、正式定義のみ残す]

    E --> E1[interface を直接 Unity API に渡していないか確認]
    E1 --> E2[Tag + GetComponent パターンに変更]

    F --> F1[C# 9.0 で利用不可の機能を特定]
    F1 --> F2[代替パターンで書き換え]

    G --> G1[#if 条件コンパイルの範囲を確認]
    G1 --> G2[すべてのオプショナルシンボル参照を #if 内に移動]
```

### 2.3 エラー修正の原則

1. **1 エラーにつき 1 原因を特定してから修正する。** 原因不明のまま修正しない。
2. **修正後は全エラーが消えたことを確認してから次の作業に移る。** 新規エラーが出た場合、それも同じ診断フローで処理する。
3. **asmdef の変更は ASSEMBLY_ARCHITECTURE.md を同時に更新する。**
4. **「以前動いていたから戻す」は正当な修正ではない。** なぜ壊れたかを理解してから修正する。

---

## 3. エージェントの責務分担

### リードエージェント (Claude Code) の責務
- タスク分解時に **変更対象アセンブリ名** を明記する
- サブエージェントへの委譲時に ASSEMBLY_ARCHITECTURE.md を参照先として指定する
- レポートに「コンパイル確認済み」が含まれていない場合、DONE にしない

### サブエージェントの責務
- 実装前に ASSEMBLY_ARCHITECTURE.md を読み、変更対象アセンブリの依存関係を把握する
- コード変更後に「2.1 最小検証」を実施する
- エラーが出た場合「2.2 診断フロー」に従い、レポートに原因と対応を記録する
- レポートに「Unity Editor コンパイル成功」を必ず記載する

---

## 4. よくある失敗パターンと対策

### 4.1 「using を追加したらコンパイル通らない」
**原因**: 参照先のアセンブリが asmdef の references に含まれていない。
**対策**: using を追加する前に、現在のアセンブリの asmdef を開き、参照先を確認する。

### 4.2 「型を移動したら別の場所でエラーが出た」
**原因**: 移動元と移動先でアセンブリが異なり、参照が切れた。
**対策**: 型を移動する前に、その型を参照しているすべてのアセンブリを `rg` で洗い出す。

### 4.3 「同じ名前のクラスを別ファイルに作ったら CS0029」
**原因**: 同名型が別アセンブリに存在し、ビルド時に別の型として扱われる。
**対策**: 型を追加する前に `rg "class TypeName\b"` で重複チェックする。

### 4.4 「#if DEFORM_AVAILABLE の外でエラーが出る」
**原因**: #if ブロックの外にオプショナルパッケージのシンボルが残っている。
**対策**: #if の開始行から #endif の終了行まで、囲まれた範囲にすべてのシンボル参照が収まっているか目視確認する。

### 4.5 「autoReferenced を変えたら Assembly-CSharp 側でエラーが出た」
**原因**: Assembly-CSharp から暗黙参照されていたアセンブリの autoReferenced を false にした。
**対策**: autoReferenced を変更する前に、Assembly-CSharp に属するスクリプトがそのアセンブリの型を使っていないか確認する。
