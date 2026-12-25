# AGENTS.md - VastCore entry pointer

This file is only a repo entry pointer. Do not grow it into procedures, status,
roadmaps, closeout templates, option menus, or history.

## Read Order

Normal restart / continue reads only:

1. `docs/REPO_LOCAL_RULES.md`
2. `docs/runtime-state.md`

Use `docs/NAV.md` when you are unsure where a specific spec, guide, task, or
report lives. Read additional docs only when the current task needs them.
For Cloud Codex setup and available checks, use `docs/CLOUD_CODEX.md`.

## Authority

- User / developer instructions override this file.
- Project-local docs override global Codex fallback rules and global prompt
  helpers.
- `docs/REPO_LOCAL_RULES.md` owns daily hard rules, restart budget, ask hygiene,
  reporting expectations, git/test follow-through, and residual-work reporting.
- `docs/runtime-state.md` owns current position, active artifact, bottleneck,
  and next action.
- `docs/INVARIANTS.md` owns non-negotiable product and engineering boundaries.
- `docs/ai/*.md` owns vendor-neutral gates and semantics.

If a referenced file is missing, treat the reference as stale, not as a blocker.
Use the nearest repo-local instruction file and then the docs it names.

## Anti-Growth Rule

Put changes in the narrow owner instead:

- Rules / ask / closeout behavior: `docs/REPO_LOCAL_RULES.md` or
  `docs/INTERACTION_NOTES.md`
- Current state / next action: `docs/runtime-state.md`
- Durable decisions / handoff history: `docs/project-context.md` when present
- Document map: `docs/NAV.md`
- Feature status: `docs/spec-index.json`, `docs/tasks/`, or the owning spec

## Document size limits

`docs/runtime-state.md` 100 lines and 24 KB; specs in `docs/02_design/*.md`
40 KB. `scripts/check-project-state.ps1` enforces both. When a document is over,
move old lines verbatim to `docs/archive/` (not read on restart) and leave a
one-line pointer; do not move them into another active document.

## PromptPalette workflow map

- 地図は `.promptpalette/flow.json`（形式は PromptPalette の `docs/completion-design.md` 11章）。PromptPalette は読むだけで、登録・整理はこのリポジトリで作業するAIが行う。
- 本人が同じ依頼を2回以上送った、または「毎回」「いつも」と言った依頼は、該当する場面の `prompts` へ登録する。名前は10文字前後。本文は本人の原文を基にし、送信・実行の意味を足さない。全体の登録Prompt（`global:<id>`）にある本文は二重に書かない。
- 場面とつながりが実際の進め方とずれたら直す。`owner: user` のPromptの本文は変えず、変える案を報告する。秘密情報・個人情報・会話の内容を書かない。
- 編集したら `PromptPalette.exe --check-flow .promptpalette/flow.json | Out-String`（Bash は `| cat`）で、終了コード0と「注意」行が無いことを確かめてから commit する。
- 報告の最後に本人が次に送るとよい依頼を書くときは、情報文字列 `next-prompt` のコードブロックに依頼文だけを入れ、進む場面が分かれば `next-prompt step=<場面id>`（例 `step=review`。idは半角英数字と `_ . -`）と付ける。

Global files under `C:\Users\thank\.codex\` are fallback helpers, not VastCore
authority.

## Haiku 作業レーン

- 調査・構造の書き出し・試作・定型の検証は、`docs/haiku/` の作業カードにして Claude Haiku に回せる。設計メモは `docs/haiku/README.md`、カードの一覧は `docs/haiku/cards/INDEX.md`、Haiku が毎回読むのは `docs/haiku/RUNBOOK.md`。
- `docs/haiku/` のカードは、書く回・実行する回・検収する回を分ける。どの回もモデルは問わず、実行する回はカード1枚とその結果ファイルだけを変える。
- 取得・配置・変換・実行はAIが行う。本人に回すのはログインなど本人にしかできない一歩だけ（2026-12-20 本人）。
- モデル名を理由に、3Dや景観の作業から外さない（本人 2026-12-25「モデル能力に関係なくクオリティや精度が出る仕組みづくりが重要であり、そのためにOpusでもHaikuでも問題なく動作するよう全体を組み上げたい」）。画面操作・Unity・GPU枠は、カードの `needs` と `scripts/unity-slot.ps1` の枠で扱う。

## 作業の振り分け

- 新しい作業は自分で始めず、`recordinator board add` でカードにしてから `board next` で振り分ける（2026-12-21 本人）。
- 担当AIと検収AIは名指ししない（本人 2026-12-25「他のカードもモデル指定はユニバーサルにしたい」）。書き方（AIの案）は `--for-agent claude,codex,antigravity,haiku --review peer`。要る端末は `--for-device`、画面・配備・clone外への保存などは `--needs` に書く。`--kind` と `--prefer` は名指しが入るので、REC-124（Recordinator）が済むまで付けない。
