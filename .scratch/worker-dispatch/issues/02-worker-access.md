# 3種の担当は票の置き場の候補を読み書きできるか
Type: research
Label: wayfinder:research
Status: resolved
Assignee: YuShimoji

## Question

置き場の候補は、Recordinator の Task、git 内の `.scratch`、git 外の台帳（`unity-slot.ps1` と同じ方式）の3つ。Codex のスレッド、Codex の外部起動、Claude のセッション、Antigravity の CLI は、それぞれを読み、書き、同時更新を検出できるか。実際に書いた記録がある経路と、未確認の経路を分ける。

## Answer

2026-12-15。記録・設定・コードを読んだ結果で、書き込みの試験はしていない。「実績」は VastCore の記録で確かめたもの、「設定」は設定やコードの上で書けるもの。

| 担当の経路 | Recordinator の Task | git 内の `.scratch` | git 外の台帳 |
|---|---|---|---|
| Codex のスレッド（既存スレッドの再開を含む） | 実績（23件、11-30〜12-03） | 設定（全権限） | 設定（全権限） |
| Codex の外部起動・新規スレッド | 書けない見込み | 書けない（12-09 の受領票が読み取り専用） | 書けない（同じ） |
| Claude のセッション | 実績（16件、12-05〜12-08） | 実績 | 設定 |
| Antigravity の CLI | 未確認。`recordinator-forms` も MCP も入っていない | 設定。VastCore での実績なし | 設定。VastCore での実績なし |

2人が同時に同じ票を取ろうとしたとき：

- **Recordinator**：同じ版を指定した2つの書き込みは、後の方が拒否される（`work_tasks.py:690`）。ただし版を省くか `--auto-revision` を付けると、直前の版を読み直すので両方通る（`cli.py:765`）。「未着手のときだけ取れる」という検査は無い。排他は同じ端末の中だけ。
- **`.scratch`**：検出しない。同じ worktree では後の書き込みが残り、別の worktree では互いに見えず merge で衝突する。
- **git 外の台帳**：`unity-slot.ps1` と同じ Mutex なら先の1人だけが取れる。排他は同じ端末の中だけ。票用の形式と命令は新しく作る必要がある。

どの置き場でも足りないもの：

- 担当の識別子。Recordinator の記名は client 名だけで、Codex のスレッド10本を区別できない。
- 外部起動した新規 Codex の書き込み。既存スレッドの再開なら書けるが、そのスレッドが開いていると拒否される。
- Antigravity が票を取る手順。外部起動の実行モードは権限確認を省く引数を使う（`Invoke-AntigravityTask.ps1:150`）。

未確認は、同じ版の同時書き込みの実測、新規 Codex の現在の権限、Antigravity からの書き込み。どれも票10の通し試験で確かめられる。
