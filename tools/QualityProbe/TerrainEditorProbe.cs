using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Vastcore.RegionMap.TerrainEditor;

namespace Vastcore.RegionMap.Quality
{
    /// <summary>
    /// VTE-001 の CPU 実データ検証プローブ（Unity 不使用）。
    /// Seed 49 の実区画（X30.2 Y77.5、東 77200〜77392 m・南 198400 m、512 m 境界 77312 m 跨ぎ）で
    /// 仮適用・確定・部分取消・再実行・保存再読込・512 m 境界・読込順入替・原点移動・非同期旧結果拒否・
    /// 同一操作再送・親版不一致拒否を検証し、証拠 JSON と断面 CSV を出力する。
    /// </summary>
    internal static class TerrainEditorProbe
    {
        public static int VerifyVte001(RegionData seed49Region, string outDir)
        {
            Directory.CreateDirectory(outDir);
            var checks = new List<(string Name, bool Passed, string Detail)>();

            var world = new RegionTerrainEditWorldAdapter(seed49Region);
            var session = new TerrainEditSession(world);

            // 1. 基準一致（編集なし）: Seed 49 東 77200〜77392 m・南 198400 m（512 m 境界 77312 m を跨ぐ）
            var baselineSection = session.SampleCrossSection(77200.0, 198400.0, 77392.0, 198400.0, 97);
            float maxUntouchedDelta = 0f;
            for (int i = 0; i < baselineSection.Samples.Count; i++)
            {
                TerrainEditSample s = baselineSection.Samples[i];
                maxUntouchedDelta = Math.Max(maxUntouchedDelta, Math.Abs(s.HeightDeltaM));
            }
            checks.Add(("untouched_matches_baseline", maxUntouchedDelta == 0f,
                "maxDeltaM=" + maxUntouchedDelta.ToString("G", CultureInfo.InvariantCulture) + ",samples=" + baselineSection.Samples.Count));

            // 保護域（主岩・登り道）と固定エンティティを登録（中心座標 77312,198400 に固定しない）
            double anchorEast = 77268.5;
            double anchorSouth = 198408.0;
            float anchorBaseH = session.SampleAt(anchorEast, anchorSouth).HeightM;
            string anchorRockId = TerrainEditDeterministicId.FormatStableEntityId(49, "rock", "rock_anchor_hero", anchorEast, anchorSouth, 101u);

            session.RegisterBaseEntity(new TerrainEditStableEntity
            {
                StableId = anchorRockId,
                EntityKind = "rock",
                CatalogId = "rock_anchor_hero",
                EastM = anchorEast,
                HeightM = anchorBaseH,
                SouthM = anchorSouth,
                YawDeg = 35f,
                Scale = 1.4f,
                Face = TerrainEditSurfaceFace.Ground,
                Locked = true,
                RuleBased = false,
                SourceCommandId = "base-anchor",
            });
            session.AddProtectionZone(new TerrainEditProtectionZone
            {
                ProtectionId = "prot-trail-shoulder",
                Label = "Seed49_ClimbTrail",
                Kind = TerrainEditProtectionKind.Trail,
                CenterEastM = 77355.0,
                CenterSouthM = 198400.0,
                RadiusM = 6.0,
                AllowVegetationOnly = false,
                Immutable = true,
            });

            // 2. 人間による地質岩棚コマンド（512 m 境界 77312 m を跨ぐ範囲）の仮適用（Preview）と確定（Commit）
            var humanLedge = new TerrainEditCommand
            {
                CommandId = "cmd-human-ledge-001",
                Author = "human",
                Layer = TerrainEditLayer.Geology,
                Kind = TerrainEditOperationKind.GeologicalLedge,
                Face = TerrainEditSurfaceFace.Bedrock,
                RandomSeed = 4901u,
                Bounds = new TerrainEditBounds(77292.0, 77332.0, 198386.0, 198414.0, 4.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Tag = "strata-ledge",
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { "ledgeHeightM", 1.8 },
                    { "soilStripM", 0.9 },
                    { "exposureBoost", 0.72 },
                },
            };

            int revBeforePreview = session.Revision;
            TerrainEditPreviewResult preview = session.Preview(humanLedge);
            bool previewNonMutating = session.Revision == revBeforePreview &&
                Math.Abs(session.SampleAt(77312.0, 198400.0).HeightDeltaM) == 0f;
            checks.Add(("preview_non_mutating_and_valid",
                previewNonMutating && preview.Inspection.Passed && preview.MaxHeightDeltaM > 1.0f && preview.Inspection.OutOfBoundsChanges == 0,
                "revSame=" + previewNonMutating + ",maxDeltaH=" + preview.MaxHeightDeltaM.ToString("F3", CultureInfo.InvariantCulture) +
                ",oob=" + preview.Inspection.OutOfBoundsChanges + ",chunks=" + preview.Inspection.AffectedChunks.Count));

            bool committedLedge = session.Commit(humanLedge, out TerrainEditInspectionReport ledgeReport);
            float ledgeAtBoundary = session.SampleAt(77312.0, 198400.0).HeightDeltaM;
            checks.Add(("commit_ledge_across_512m_boundary",
                committedLedge && ledgeReport.Passed && ledgeAtBoundary > 1.0f && ledgeReport.AffectedChunks.Count >= 2,
                "deltaAt77312=" + ledgeAtBoundary.ToString("F3", CultureInfo.InvariantCulture) + ",affectedChunks=" + ledgeReport.AffectedChunks.Count));

            // 3. 同一操作再送（二重適用 0）
            bool dupAccepted = session.Commit(humanLedge, out TerrainEditInspectionReport dupReport);
            float ledgeAfterDup = session.SampleAt(77312.0, 198400.0).HeightDeltaM;
            checks.Add(("duplicate_command_blocked",
                !dupAccepted && dupReport.DuplicateCommandBlocked && Math.Abs(ledgeAfterDup - ledgeAtBoundary) < 1e-6f,
                "blocked=" + dupReport.DuplicateCommandBlocked + ",deltaDiff=" + Math.Abs(ledgeAfterDup - ledgeAtBoundary).ToString("G", CultureInfo.InvariantCulture)));

            // 4. 固定物（主岩）への移動・削除の遮断（固定物の移動 0）
            var badMoveLocked = new TerrainEditCommand
            {
                CommandId = "cmd-ai-move-locked-001",
                Author = "ai",
                Layer = TerrainEditLayer.Object,
                Kind = TerrainEditOperationKind.ObjectTransform,
                TargetStableId = anchorRockId,
                TargetParentRevision = world.BaseWorldFingerprint,
                Bounds = TerrainEditBounds.FromCircle(anchorEast, anchorSouth, 4.0),
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal) { { "deltaEastM", 3.5 } },
            };
            bool lockedMoved = session.Commit(badMoveLocked, out TerrainEditInspectionReport lockReport);
            var entitiesAfterLockTest = session.ResolveEntities();
            TerrainEditStableEntity anchorAfter = entitiesAfterLockTest.Find(e => e.StableId == anchorRockId);
            bool anchorUnmoved = anchorAfter != null &&
                Math.Abs(anchorAfter.EastM - anchorEast) < 1e-9 &&
                Math.Abs(anchorAfter.SouthM - anchorSouth) < 1e-9 &&
                !anchorAfter.Excluded;
            checks.Add(("locked_entity_displacement_zero",
                !lockedMoved && lockReport.LockedEntityDisplacements > 0 && anchorUnmoved,
                "rejected=" + (!lockedMoved) + ",displacements=" + lockReport.LockedEntityDisplacements + ",unmoved=" + anchorUnmoved));

            // 5. 親版不一致の拒否（旧版/別世界への誤適用 0）
            var wrongParentCmd = humanLedge.Clone();
            wrongParentCmd.CommandId = "cmd-wrong-parent-001";
            wrongParentCmd.TargetParentRevision = "world_0000000000000000";
            bool wrongParentAccepted = session.Commit(wrongParentCmd, out TerrainEditInspectionReport parentReport);
            checks.Add(("parent_version_mismatch_rejected",
                !wrongParentAccepted && parentReport.ParentVersionMismatch,
                "rejected=" + (!wrongParentAccepted) + ",mismatch=" + parentReport.ParentVersionMismatch));

            // 6. AI による岩屑（Sediment）と植生（Vegetation）の追編集、および「AIの変更のうち植生だけを人が部分取消」
            var aiDebris = new TerrainEditCommand
            {
                CommandId = "cmd-ai-debris-001",
                Author = "ai",
                Layer = TerrainEditLayer.Sediment,
                Kind = TerrainEditOperationKind.SoilDebris,
                Face = TerrainEditSurfaceFace.Ground,
                RandomSeed = 4902u,
                Bounds = new TerrainEditBounds(77296.0, 77328.0, 198392.0, 198412.0, 3.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Tag = "talus-skirt",
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal) { { "debrisDeltaM", 0.65 }, { "soilDeltaM", 0.10 } },
            };
            var aiVeg = new TerrainEditCommand
            {
                CommandId = "cmd-ai-veg-001",
                Author = "ai",
                Layer = TerrainEditLayer.Vegetation,
                Kind = TerrainEditOperationKind.VegetationBrush,
                Face = TerrainEditSurfaceFace.Ground,
                RandomSeed = 4903u,
                Bounds = new TerrainEditBounds(77290.0, 77334.0, 198386.0, 198416.0, 3.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Tag = "grass-restore",
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal) { { "densityMultiplier", 0.25 } },
            };

            // 非同期トークン発行 → AI 編集コミット → 旧非同期結果が確実に拒否されることを確認（旧版混入 0）
            TerrainEditAsyncToken staleToken = session.BeginAsyncEvaluation();
            bool okDebris = session.Commit(aiDebris, out _);
            bool okVeg = session.Commit(aiVeg, out _);
            bool staleAccepted = session.TryAcceptAsyncResult(staleToken, out string staleReason);
            checks.Add(("stale_async_result_rejected",
                okDebris && okVeg && !staleAccepted && staleReason.StartsWith("StaleRevision", StringComparison.Ordinal),
                "staleAccepted=" + staleAccepted + ",reason=" + staleReason));

            TerrainEditSample beforePartialUndo = session.SampleAt(77312.0, 198400.0);
            int undoneVeg = session.UndoByFilter(TerrainEditLayer.Vegetation, "ai", null);
            TerrainEditSample afterPartialUndo = session.SampleAt(77312.0, 198400.0);
            bool vegRevertedAndLedgeKept =
                undoneVeg == 1 &&
                Math.Abs(beforePartialUndo.VegetationDensityMultiplier - 0.25f) < 0.05f &&
                Math.Abs(afterPartialUndo.VegetationDensityMultiplier - 1.0f) < 1e-5f &&
                Math.Abs(afterPartialUndo.HeightM - beforePartialUndo.HeightM) < 1e-5f &&
                afterPartialUndo.DebrisM == beforePartialUndo.DebrisM;
            checks.Add(("partial_undo_ai_vegetation_only",
                vegRevertedAndLedgeKept,
                "undone=" + undoneVeg + ",vegBefore=" + beforePartialUndo.VegetationDensityMultiplier.ToString("F3", CultureInfo.InvariantCulture) +
                ",vegAfter=" + afterPartialUndo.VegetationDensityMultiplier.ToString("F3", CultureInfo.InvariantCulture)));

            // 再実行（Redo）確認
            bool redone = session.Redo();
            TerrainEditSample afterRedo = session.SampleAt(77312.0, 198400.0);
            checks.Add(("redo_restores_partial_undo",
                redone && Math.Abs(afterRedo.VegetationDensityMultiplier - beforePartialUndo.VegetationDensityMultiplier) < 1e-5f,
                "redone=" + redone + ",vegAfterRedo=" + afterRedo.VegetationDensityMultiplier.ToString("F3", CultureInfo.InvariantCulture)));

            // 7. 保護域（登り道 77355,198400）と範囲外（77200,198400）の変化が 0
            TerrainEditSample trailSample = session.SampleAt(77355.0, 198400.0);
            TerrainEditSample outsideSample = session.SampleAt(77200.0, 198400.0);
            bool oobZero = Math.Abs(trailSample.HeightDeltaM) < 1e-6f && Math.Abs(outsideSample.HeightDeltaM) < 1e-6f;
            checks.Add(("outside_and_protected_change_zero",
                oobZero,
                "trailDelta=" + trailSample.HeightDeltaM.ToString("G", CultureInfo.InvariantCulture) +
                ",outsideDelta=" + outsideSample.HeightDeltaM.ToString("G", CultureInfo.InvariantCulture)));

            // 8. 保存再読込（JSON 往復）一致
            string savedJson = session.ExportJson();
            TerrainEditSession reloaded = TerrainEditSession.ImportJson(world, savedJson);
            var secOrig = session.SampleCrossSection(77200.0, 198400.0, 77392.0, 198400.0, 97);
            var secReload = reloaded.SampleCrossSection(77200.0, 198400.0, 77392.0, 198400.0, 97);
            float maxReloadDiff = 0f;
            for (int i = 0; i < secOrig.Samples.Count; i++)
            {
                maxReloadDiff = Math.Max(maxReloadDiff, Math.Abs(secOrig.Samples[i].HeightM - secReload.Samples[i].HeightM));
                maxReloadDiff = Math.Max(maxReloadDiff, Math.Abs(secOrig.Samples[i].SoilM - secReload.Samples[i].SoilM));
                maxReloadDiff = Math.Max(maxReloadDiff, Math.Abs(secOrig.Samples[i].DebrisM - secReload.Samples[i].DebrisM));
                maxReloadDiff = Math.Max(maxReloadDiff, Math.Abs(secOrig.Samples[i].Exposure - secReload.Samples[i].Exposure));
                maxReloadDiff = Math.Max(maxReloadDiff, Math.Abs(secOrig.Samples[i].VegetationDensityMultiplier - secReload.Samples[i].VegetationDensityMultiplier));
            }
            checks.Add(("json_save_reload_exact_match",
                maxReloadDiff < 1e-5f,
                "maxReloadDiff=" + maxReloadDiff.ToString("G", CultureInfo.InvariantCulture) + ",jsonBytes=" + savedJson.Length));

            // 9. 読込順入替（512 m 境界の東西チャンクを AB / BA 順で評価）と Floating Origin 原点移動の不変性
            var coordsA = new RegionWorldCoordinates(seed49Region.SizeKm, 76800.0, 198144.0);
            var coordsB = new RegionWorldCoordinates(seed49Region.SizeKm, 77312.0, 198656.0);
            double[] testEasts = { 77308.0, 77312.0, 77316.0 };
            float maxOrderOriginDiff = 0f;
            for (int i = 0; i < testEasts.Length; i++)
            {
                double e = testEasts[i];
                double s = 198400.0;
                TerrainEditSample a = session.SampleAt(e, s);
                // 原点A→ローカル→原点B復元
                coordsA.WorldToLocal(e, a.HeightM, s, out float lx, out float ly, out float lz);
                coordsA.LocalToWorld(lx, ly, lz, out double reE, out _, out double reS);
                coordsB.WorldToLocal(reE, a.HeightM, reS, out float lx2, out float ly2, out float lz2);
                coordsB.LocalToWorld(lx2, ly2, lz2, out double reE2, out _, out double reS2);
                TerrainEditSample b = session.SampleAt(reE2, reS2);
                maxOrderOriginDiff = Math.Max(maxOrderOriginDiff, Math.Abs(a.HeightM - b.HeightM));
            }
            // 逆順評価
            for (int i = testEasts.Length - 1; i >= 0; i--)
            {
                TerrainEditSample fwd = session.SampleAt(testEasts[i], 198400.0);
                TerrainEditSample rev = reloaded.SampleAt(testEasts[i], 198400.0);
                maxOrderOriginDiff = Math.Max(maxOrderOriginDiff, Math.Abs(fwd.HeightM - rev.HeightM));
            }
            checks.Add(("chunk_order_and_origin_recenter_invariant",
                maxOrderOriginDiff < 1e-4f,
                "maxDiffM=" + maxOrderOriginDiff.ToString("G", CultureInfo.InvariantCulture)));

            // 断面 CSV と編集ドキュメント JSON と検証レポート JSON を保存
            WriteCrossSectionCsv(Path.Combine(outDir, "seed49_section_baseline.csv"), baselineSection);
            WriteCrossSectionCsv(Path.Combine(outDir, "seed49_section_edited.csv"), secOrig);
            File.WriteAllText(Path.Combine(outDir, "vte001_document.json"), savedJson, new UTF8Encoding(false));

            bool allPassed = true;
            var sb = new StringBuilder();
            sb.Append("{\n  \"card\": \"VTE-001\",\n  \"seed\": 49,\n  \"worldFingerprint\": \"")
              .Append(world.BaseWorldFingerprint)
              .Append("\",\n  \"allPassed\": ");
            for (int i = 0; i < checks.Count; i++) if (!checks[i].Passed) allPassed = false;
            sb.Append(allPassed ? "true" : "false").Append(",\n  \"checks\": [\n");
            for (int i = 0; i < checks.Count; i++)
            {
                var c = checks[i];
                sb.Append("    {\"name\": \"").Append(c.Name)
                  .Append("\", \"passed\": ").Append(c.Passed ? "true" : "false")
                  .Append(", \"detail\": \"").Append(c.Detail.Replace("\"", "\\\"")).Append("\"}");
                if (i + 1 < checks.Count) sb.Append(',');
                sb.Append('\n');
                Console.WriteLine($"[VTE-001] {(c.Passed ? "PASS" : "FAIL")} {c.Name}: {c.Detail}");
            }
            sb.Append("  ]\n}\n");
            File.WriteAllText(Path.Combine(outDir, "vte001_verify_report.json"), sb.ToString(), new UTF8Encoding(false));
            return allPassed ? 0 : 1;
        }

        private static void WriteCrossSectionCsv(string path, TerrainEditCrossSection section)
        {
            var sb = new StringBuilder();
            sb.AppendLine("east_m,south_m,base_height_m,height_m,delta_m,bedrock_m,soil_m,debris_m,exposure,wetness,veg_mul,face");
            for (int i = 0; i < section.Samples.Count; i++)
            {
                TerrainEditSample s = section.Samples[i];
                sb.AppendFormat(
                    CultureInfo.InvariantCulture,
                    "{0:F2},{1:F2},{2:F4},{3:F4},{4:F4},{5:F4},{6:F4},{7:F4},{8:F4},{9:F4},{10:F4},{11}\n",
                    s.EastM, s.SouthM, s.BaseHeightM, s.HeightM, s.HeightDeltaM,
                    s.BedrockM, s.SoilM, s.DebrisM, s.Exposure, s.Wetness, s.VegetationDensityMultiplier, s.SurfaceFace);
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
        }
    }
}
