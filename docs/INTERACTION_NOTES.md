# Interaction Notes

Project-local notes for reporting, asks, manual verification, and user-facing
style.

## Reporting Style

- Use Japanese unless the user requests otherwise.
- Keep ordinary updates short and concrete.
- Explain what changed and why it matters before listing file paths.
- Do not use fixed closeout templates unless the user asks for a fixed format.
- When reporting residual work, include purpose, effect, requirements, current
  state, owner, and next move.
- Keep Git sync, mechanical validation, and human/visual acceptance as separate
  claims. A clean branch or written checklist is not Unity acceptance.

## Progress Rhythm

- Report a meaningful change in direction, a reviewable intermediate result, or
  a long-running tool wait; do not narrate every command.
- Close one coherent outcome with what changed, why it changes the workflow or
  decision, evidence, uncertainty, and two to four genuinely different next
  entrances when a choice is useful.
- Mark one recommended default. Explain what becomes possible after each option,
  rather than asking the user to choose an implementation procedure.

## Manual Verification Asks

- Put verification instructions in normal text.
- Ask only one decision at a time.
- Use `OK / NG` or `PASS / FAIL` only after the target, actor, owner artifact,
  and success meaning are explicit.
- Ask for next direction separately from manual verification.
- Group related Editor checks into one batch. Do not return with a new manual ask
  after every small fix.

## Framing Environment / Look Requests

Observed 2026-11-27..29 (commit history): one broad request for many packages
produced fast but cheap samples (vertex-colour blobs, Box/Tube) and dozens of
"Refine" rounds; single-package requests with a target image, reuse of existing
or CC0 assets, a measured pass line and two rounds (DS-015) closed smoothly.

When the user asks for look/environment work, reframe before building using the 6-gate flow:

1. Check overall progress & existing parts first (`python scripts/build-work-hub.py --summary` and `docs/02_design/environment-readiness.json`), split a multi-package request into one package per unit ordered by the SP-021 bottleneck (main dive, not standalone sample, counts).
2. State in one short block: target image to make/compare first, existing/CC0 assets reused vs. missing parts (objects, full-PBR textures, shaders), DS-016 3D spatial rendering techniques applied automatically vs. proposed next, pass line (picture comparison plus a number), rounds.
3. If required objects, full-PBR textures (Albedo+NormalGL+Roughness+AO), or shaders are missing: never leave single-channel Albedo/Lambert shaders waiting for the user to ask for a texture swap; procure/wire them upfront, or propose delegating heavy part creation via a DS-015 §6.2 Mission Packet instead of forcing box/procedural fallbacks in the same session.
4. Ask only what changes the method (target image acceptance, part delegation/route choice, which package first) with AskUserQuestion; otherwise start the first unit at once.
5. Do not hand a broad request to another agent as is; write it as a DS-015 §6 (landscape) or §6.2 (parts) Mission Packet per unit.
6. On close, generate the standardized review page (`scripts/build-env-review-page.py`), update `environment-readiness.json` and the work hub (`scripts/build-work-hub.py`), record residual tasks with all 6 fields (purpose, effect, requirements, current state, owner, next move), and propose the next concrete entry to the user.

## Avoid

- Broad "please explain the context again" questions when repo docs can answer.
- Options whose only axis is commit / do not commit.
- Large markdown tables for short asks.
- Reporting historical handoff text as if it were current evidence.
- Safety language without a named hazard, consequence, and decision.
- Micro-prompts for work that remains inside an approved outcome.
- Broad visual implementation before direction intent is established.
- An acceptance or direction form after every increment (2026-11-24 correction).
  Send a question only when the answer selects between methods that repo
  evidence cannot decide. Do not turn the "what to add next" field of an answer
  into the next task without checking the SP-021 stage table.
- Preference questions about defects the developer can count and fix.
- Asking the user to accept a screen that fell out of implementation (2026-11-25
  correction). For look work, research references and write the expected look
  (what must read at far, middle and near range, with reference images) before
  building; then compare the screen against that target.
- Treating partial user praise ("the foreground improved, keep it") as a freeze
  on old assets, old UV crops, or old mesh layers; preserve the visual outcome,
  not the legacy structure.
- Answering an eye-level volume or concept-art gap by citing improvements in
  secondary metrics such as 2D ground coverage.

Durable user preferences belong in `docs/USER_REQUEST_LEDGER.md`; this file owns
only interaction behavior.
