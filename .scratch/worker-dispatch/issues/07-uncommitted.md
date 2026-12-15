# 共有 checkout の未commitの変更28件をどう始末するか
Type: grilling
Label: wayfinder:grilling
Status: open

## Question

2026-12-15 時点の28件は次の組に分かれる。各組は commit する・戻す・持ち主へ返すのどれか。持ち主はだれか。

- 運用規則（`OPERATOR_WORKFLOW`・`REPO_LOCAL_RULES`・`NAV`・`USER_REQUEST_LEDGER`）。役割の票の結論で中身が変わる。
- Work Hub と検収ゲート（`build-work-hub.py`・`build-env-review-page.py`・`check-env-package-review.ps1`・`review_gate.py` とその試験・環境台帳）と `model_trial_loop.py`。`test_review_gate.py` は10件中1件がエラー（UTF-8 のファイルを既定の cp932 で読む）。
- 植生の仕様 `ECOSYSTEM_GENERATION_SPEC`・`spec-index.json` と、景観の判断地図の子票01。
- 旧再開文書4件の削除（`docs/restart/`）。
- Unity・IDE が書いた差分（material 3件、`QualitySettings`、`TimeManager`、probuilder、`VastCore.slnx`）と、自動スキャンの `LEGACY_UI_MIGRATION_REPORT`。
- `RegionPropAssetRegistry.asset` の再焼き込みと、`packages-lock.json` の narrativegen の追加。
