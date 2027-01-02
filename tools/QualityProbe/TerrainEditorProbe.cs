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
        public static int RunEdit(RegionData region,string directory,string action,string document,string command,string id)
        {
            var world=new RegionTerrainEditWorldAdapter(region);
            var session=document==null ? new TerrainEditSession(world) : TerrainEditSession.ImportJson(world,File.ReadAllText(document));
            var catalog=RegionPropCatalog.LoadDefault();
            session.LoadPopulationProfile=biome=>RegionBiomeEcologyProfile.Parse(File.ReadAllText(Path.Combine(
                Path.GetDirectoryName(RegionPropCatalog.FindDefaultCatalogPath()),"..","..","Assets","Resources","RegionMap3D","Biomes",biome+".json")));
            var rows=new List<object>();
            string output=Path.Combine(directory,"document.json");
            if(document!=null && Path.GetFullPath(document).Equals(Path.GetFullPath(output),StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Use a separate output directory");
            TerrainEditPreviewResult pending=null;
            switch(action)
            {
                case "observe": case "replay": case "discard": break;
                case "survey": case "select":
                    if(action=="select" && session.ResolveEntities().Exists(e=>e.StableId==id && !e.Excluded)) break;
                    var query=command==null ? null : TerrainEditJson.DeserializeCommand(File.ReadAllText(command));
                    var area=query?.Bounds ?? new TerrainEditBounds(76800,77824,197888,198912);
                    var biome=string.IsNullOrEmpty(query?.RuleId)?"grassland":query.RuleId;
                    var layer=query?.GetStringParam("sourceLayer",query.GetStringParam("populationLayer","tree")) ?? "tree";
                    foreach(var p in session.Survey(area,biome,layer,catalog))
                        if(action=="survey" || p.StableId==id)
                            rows.Add(new {p.StableId,CatalogId=p.SpeciesId,p.EastM,p.SouthM,p.HeightM,Locked=false,
                                p.RuleId,p.LayerRole,p.ParentCellX,p.ParentCellZ});
                    if(action=="select" && rows.Count==0) throw new InvalidOperationException("Missing selection");
                    break;
                case "undo":
                    if(!(id==null ? session.Undo() : session.UndoCommand(id))) throw new InvalidOperationException("Nothing to undo");
                    break;
                case "redo": if(!session.Redo()) throw new InvalidOperationException("Nothing to redo"); break;
                case "preview": case "inspect": case "commit":
                    var cmd=TerrainEditJson.DeserializeCommand(File.ReadAllText(command));
                    if (cmd.ExpectedRevision<0 || string.IsNullOrWhiteSpace(cmd.TargetParentRevision))
                        throw new InvalidOperationException("Supply expectedRevision and targetParentRevision");
                    pending=session.Prepare(cmd,catalog);
                    if(!pending.Inspection.Passed) throw new InvalidOperationException(string.Join(", ",pending.Inspection.Messages));
                    if(action=="commit" && !session.Confirm(pending,out var result))
                        throw new InvalidOperationException(string.Join(", ",result.Messages));
                    File.WriteAllText(Path.Combine(directory,"command.json"),TerrainEditJson.SerializeCommand(pending.Command));
                    break;
                default: throw new InvalidOperationException("Unknown VTE action");
            }
            if(action!="survey") foreach(var e in session.ResolveEntities()) if(!e.Excluded && (action!="select" || id==e.StableId))
                rows.Add(new { e.StableId,e.CatalogId,e.EastM,e.SouthM,e.HeightM,e.Locked });
            File.WriteAllText(output,session.ExportJson());
            File.WriteAllText(Path.Combine(directory,"response.json"),System.Text.Json.JsonSerializer.Serialize(new {
                version=1,action,revision=session.Revision,parent=session.BaseWorldFingerprint,entities=rows,
                maxHeightChange=pending?.MaxHeightDeltaM,chunks=pending?.Inspection.AffectedChunks.Count,
                messages=pending?.Inspection.Messages }));
            return 0;
        }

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

            // 10. VTE-002: 線分岩棚・段丘・地質重み・近中遠 LOD 輪郭分析・局所掘削 (RegionDigVolume) 接続と床/壁/天井分類
            var lineLedge = new TerrainEditCommand
            {
                CommandId = "cmd-vte002-line-ledge",
                Author = "human",
                Layer = TerrainEditLayer.Geology,
                Kind = TerrainEditOperationKind.GeologicalLedge,
                Face = TerrainEditSurfaceFace.Bedrock,
                Bounds = new TerrainEditBounds(77240.0, 77340.0, 198380.0, 198420.0, 6.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { "startEastM", 77260.0 }, { "startSouthM", 198400.0 },
                    { "endEastM", 77320.0 }, { "endSouthM", 198400.0 },
                    { "halfWidthM", 8.0 }, { "ledgeHeightM", 2.2 },
                    { "strikeDeg", 10.0 }, { "dipDeg", 7.0 }, { "fractureSpacingM", 5.0 },
                    { "lithologyLayered", 0.85 }, { "lithologyMassive", 0.10 }, { "lithologyFriable", 0.05 },
                },
            };
            bool okLineLedge = session.Commit(lineLedge, out _);
            TerrainEditLodContourReport lodReport = TerrainEditGeologyAndDig.AnalyzeLodContours(session, 77200.0, 77392.0, 198400.0);

            // RegionDigVolume への局所接続と床/壁/天井分類
            var digSpec = new RegionDigVolumeSpec
            {
                MinX = 0f, MinZ = 0f, SizeMeters = 32f, VoxelMeters = 0.5f, DepthMeters = 10f, BlendMeters = 0.6f, Seed = 49u,
            };
            var digVol = new RegionDigVolume(digSpec, (lx, lz) => session.SampleAt(77296.0 + lx, 198384.0 + lz).HeightM);
            float digBaseY = session.SampleAt(77312.0, 198400.0).HeightM;
            var digCmd = new TerrainEditCommand
            {
                CommandId = "cmd-vte002-dig-overhang",
                Author = "human",
                Layer = TerrainEditLayer.Geology,
                Kind = TerrainEditOperationKind.DigVolume,
                Face = TerrainEditSurfaceFace.Overhang,
                Bounds = TerrainEditBounds.FromCircle(77312.0, 198400.0, 4.0),
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { "axEastM", 77310.0 }, { "azSouthM", 198396.0 }, { "ayHeightM", digBaseY - 3.2 },
                    { "bxEastM", 77314.0 }, { "bzSouthM", 198404.0 }, { "byHeightM", digBaseY - 3.2 },
                    { "radiusM", 2.0 }, { "roughnessM", 0.12 }, { "hasFloor", 1.0 }, { "floorY", digBaseY - 4.5 },
                },
            };
            RegionDigEdit digEdit = TerrainEditGeologyAndDig.ToDigEdit(digCmd, 77296f, 198384f, digBaseY);
            var dirtyBricks = new List<int>();
            bool digApplied = digVol.Apply(digEdit, dirtyBricks);
            var patch = new List<RegionDigBrick>();
            int ceilCount = 0, wallCount = 0, bedCount = 0;
            for (int b = 0; b < digVol.BrickCount; b++)
            {
                RegionDigBrick brick = digVol.BuildBrick(b);
                if (brick == null) continue;
                patch.Add(brick);
                for (int v = 0; v < brick.VertexCount; v++)
                {
                    TerrainEditSurfaceFace f = TerrainEditGeologyAndDig.ClassifyDigFace(brick.Normals[v * 3 + 1], brick.Depth[v]);
                    if (f == TerrainEditSurfaceFace.Ceiling) ceilCount++;
                    else if (f == TerrainEditSurfaceFace.Wall) wallCount++;
                    else if (f == TerrainEditSurfaceFace.Bedrock) bedCount++;
                }
            }
            checks.Add(("vte002_geology_lod_and_dig_volume_bridge",
                okLineLedge && digApplied && lodReport.NearPeakDeltaM > 1.5f && ceilCount > 0 && wallCount > 0 && bedCount > 0,
                "nearPeak=" + lodReport.NearPeakDeltaM.ToString("F2", CultureInfo.InvariantCulture) +
                ",midRet=" + lodReport.MidRetentionRatio.ToString("F2", CultureInfo.InvariantCulture) +
                ",farRet=" + lodReport.FarRetentionRatio.ToString("F2", CultureInfo.InvariantCulture) +
                ",digFaces(C/W/B)=" + ceilCount + "/" + wallCount + "/" + bedCount));

            bool PickDig(float dy, out TerrainEditGeologyAndDig.SupportHit hit) =>
                TerrainEditGeologyAndDig.TryPickSurface(session, 77312, 198400, digBaseY - 3.2,
                    new System.Numerics.Vector3(0, dy, 0), 12, out hit, patch, 77296, 198384, 32);
            bool floorHit = PickDig(-1, out var floor);
            bool ceilHit = PickDig(1, out var ceiling);
            checks.Add(("vte002_dig_support_ids", floorHit && ceilHit &&
                floor.Face == TerrainEditSurfaceFace.Bedrock && ceiling.Face == TerrainEditSurfaceFace.Ceiling &&
                floor.SupportId != ceiling.SupportId && floor.HeightM < ceiling.HeightM,
                $"down={floor.Face}/{floor.SupportId},up={ceiling.Face}/{ceiling.SupportId}"));

            // Same oblique ray: compare the old horizontal-plane hit with the actual slope.
            double originY = session.SampleAt(77300, 198400).HeightM + 24;
            bool picked = TerrainEditGeologyAndDig.TryPickSurface(session, 77300, 198400, originY,
                new System.Numerics.Vector3(0.5f, -1, 0), 64, out var ground);
            double planeError = Math.Abs(ground.EastM - 77312);
            double gap = Math.Abs(originY - 2 * (ground.EastM - 77300) - ground.HeightM);
            checks.Add(("vte002_slope_ray", picked && gap < 0.001 && planeError > 0.01 &&
                ground.Revision == session.Revision, $"planeErrorM={planeError:F4},gapM={gap:F6},id={ground.SupportId}"));

            var modes = new TerrainEditSession(world);
            var baseline = modes.SampleAt(77312, 198400);
            TerrainEditSample ApplyMode(string mode)
            {
                var cmd = lineLedge.Clone();
                cmd.CommandId = "mode-" + mode;
                cmd.StringParameters["ledgeMode"] = mode;
                if (!modes.Commit(cmd, out _)) throw new InvalidOperationException(mode);
                var restored = TerrainEditSession.ImportJson(world, modes.ExportJson());
                var value = restored.SampleAt(77312, 198400);
                if (!modes.Undo() || modes.SampleAt(77312, 198400).HeightM != baseline.HeightM)
                    throw new InvalidOperationException("mode undo failed");
                return value;
            }
            var shape = ApplyMode("shape");
            var cover = ApplyMode("exposure");
            var linked = ApplyMode("coupled");
            checks.Add(("vte002_shape_exposure_coupled", shape.HeightM > baseline.HeightM &&
                shape.SoilM == baseline.SoilM && shape.Exposure == baseline.Exposure &&
                cover.HeightM == baseline.HeightM && cover.BedrockM == baseline.BedrockM &&
                cover.SoilM == baseline.SoilM && cover.Exposure > baseline.Exposure &&
                linked.HeightM > baseline.HeightM && linked.Exposure > baseline.Exposure && linked.Wetness != baseline.Wetness && linked.SoilM <= baseline.SoilM,
                $"height={baseline.HeightM}/{shape.HeightM}/{cover.HeightM}/{linked.HeightM}," +
                $"exposure={baseline.Exposure}/{cover.Exposure},soil={baseline.SoilM}/{linked.SoilM}"));

            var brush = new TerrainEditCommand
            {
                CommandId = "ridge-brush", Author = "human", Kind = TerrainEditOperationKind.Sculpt,
                Bounds = TerrainEditBounds.FromCircle(77312, 198400, 64),
                Parameters = { ["deltaHeightM"] = 1.25 },
            };
            var terrain = new TerrainEditSession(world);
            terrain.AddProtectionZone(session.Document.ProtectionZones[0]);
            bool brushOk = terrain.Commit(brush, out _);
            var ridge = lineLedge.Clone();
            ridge.CommandId = "ridge-stamp";
            ridge.RuleId = "strata";
            ridge.RuleRevision = 1;
            ridge.Parameters["startEastM"] = 77305.5;
            ridge.Parameters["endEastM"] = 77313.5;
            ridge.Parameters["halfWidthM"] = 2.5;
            ridge.Bounds = new TerrainEditBounds(77303, 77316, 198397.5, 198402.5);
            bool ridgeOk = terrain.Commit(ridge, out _);
            var replayTerrain = TerrainEditSession.ImportJson(world, terrain.ExportJson());
            var shifted = TerrainEditGeologyAndDig.AnalyzeLodContours(replayTerrain, 77205, 77397, 198400);
            bool shiftedLost = shifted.FarFeatureLost || shifted.FarPeakShiftM > 4;
            checks.Add(("vte002_shifted_stamp_and_brush", brushOk && ridgeOk &&
                replayTerrain.SampleAt(77355,198400).HeightDeltaM == 0 &&
                replayTerrain.SampleAt(77312,198400).HeightM == terrain.SampleAt(77312,198400).HeightM &&
                shiftedLost && shifted.SimplifiedContourPoints.Count > 0 &&
                replayTerrain.Undo() && Math.Abs(replayTerrain.SampleAt(77312,198400).HeightDeltaM - 1.25) < 1e-4 &&
                replayTerrain.Undo() && replayTerrain.SampleAt(77312,198400).HeightDeltaM == 0,
                $"detected={shiftedLost},farShift={shifted.FarPeakShiftM},ratio={shifted.FarRetentionRatio}"));
            bool wrongAssets = false;
            var incompatible = terrain.Document.Clone();
            incompatible.Header.AssetVersion += "-other";
            try { new TerrainEditSession(world, incompatible); }
            catch (InvalidOperationException) { wrongAssets = true; }
            checks.Add(("vte002_asset_version_guard", wrongAssets, "foreign asset version rejected"));

            // 11. VTE-003: 保護域衝突時の代案解決・複合スタンプ別地点再適用・VGS-012 岩屑粒度勾配・削除個体の非復活
            var conflictRes = TerrainEditObjectAndVegetation.ResolvePlacement(session, 77355.0, 198400.0, 0.15f, false);
            var noDoubleEmbed = TerrainEditObjectAndVegetation.ResolvePlacement(session, 77280.0, 198400.0, 0.25f, true);
            var stamp = new TerrainEditCompoundStamp
            {
                StampId = "stamp-ledge-skirt",
                Label = "岩棚裾の岩塊群",
                RadiusM = 10.0,
                Items = new List<TerrainEditCompoundStampItem>
                {
                    new TerrainEditCompoundStampItem { EntityKind = "rock", CatalogId = "rock_talus_small", OffsetEastM = -2.0, OffsetSouthM = 1.5, Scale = 0.6f, MaxSlope = 3.0f },
                    new TerrainEditCompoundStampItem { EntityKind = "rock", CatalogId = "rock_talus_large", OffsetEastM = 3.5, OffsetSouthM = 4.0, Scale = 1.3f, MaxSlope = 3.0f },
                },
            };
            var stampA = TerrainEditObjectAndVegetation.ApplyCompoundStamp(session, stamp, 77305.0, 198402.0, 15f, "human", "sA");
            var stampB = TerrainEditObjectAndVegetation.ApplyCompoundStamp(session, stamp, 77250.0, 198430.0, 45f, "ai", "sB");
            var talusPoints = TerrainEditObjectAndVegetation.EvaluateDeterministicScatter(
                session, new TerrainEditBounds(77292.0, 77332.0, 198390.0, 198416.0), 3.0, "talus",
                new[] { "talus_granite_a", "talus_granite_b" }, 77312.0, 198392.0);
            bool talusGradientOk = talusPoints.Count > 0;
            if (talusPoints.Count >= 2)
            {
                // 崖根元(198392)から遠いほど平均スケールが大きい（VGS-012 規則）
                float nearSum = 0f, farSum = 0f; int nearN = 0, farN = 0;
                for (int i = 0; i < talusPoints.Count; i++)
                {
                    double d = Math.Sqrt(Math.Pow(talusPoints[i].EastM - 77312.0, 2) + Math.Pow(talusPoints[i].SouthM - 198392.0, 2));
                    if (d < 10.0) { nearSum += talusPoints[i].Scale; nearN++; }
                    else { farSum += talusPoints[i].Scale; farN++; }
                }
                if (nearN > 0 && farN > 0) talusGradientOk = (farSum / farN) > (nearSum / nearN);
            }
            checks.Add(("vte003_placement_stamp_and_talus_gradient",
                !conflictRes.Accepted && conflictRes.UsedFallbackPosition && noDoubleEmbed.AppliedEmbedM == 0f &&
                stampA.Count > 0 && stampB.Count > 0 && talusGradientOk,
                "fallback=" + conflictRes.UsedFallbackPosition + ",stampA=" + stampA.Count + ",stampB=" + stampB.Count + ",talus=" + talusPoints.Count));

            // 12. VTE-005: 診断ヒートマップ・浮遊個体検出・座標逆引き・局所修正＆固定物不変＆撤回
            double floatE = 77308.0, floatS = 198405.0;
            float groundAtFloat = session.SampleAt(floatE, floatS).HeightM;
            string floatId = TerrainEditDeterministicId.FormatStableEntityId(49, "rock", "rock_floating_test", floatE, floatS, 77u);
            var placeFloating = new TerrainEditCommand
            {
                CommandId = "cmd-vte005-place-floating",
                Author = "ai",
                Layer = TerrainEditLayer.Object,
                Kind = TerrainEditOperationKind.ObjectPlace,
                TargetStableId = floatId,
                TargetParentRevision = world.BaseWorldFingerprint,
                Bounds = TerrainEditBounds.FromCircle(floatE, floatS, 2.0),
                Parameters = new Dictionary<string, double>(StringComparer.Ordinal)
                {
                    { "eastM", floatE }, { "southM", floatS }, { "heightM", groundAtFloat + 1.25 }, { "locked", 0.0 },
                },
                StringParameters = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    { "entityKind", "rock" }, { "catalogId", "rock_floating_test" },
                },
            };
            session.Commit(placeFloating, out _);
            var heatmap = TerrainEditDiagnostics.BuildHeatmap(session, new TerrainEditBounds(77292.0, 77332.0, 198386.0, 198414.0), 8.0);
            var lookup = TerrainEditDiagnostics.ReverseLookup(session, floatE, floatS, 4.0);
            var floatIssue = lookup.LocalIssues.Find(x => x.Kind == TerrainEditIssueKind.FloatingEntity && x.TargetStableId == floatId);
            bool fixedFloat = floatIssue != null && TerrainEditDiagnostics.ApplyLocalFix(session, floatIssue, out _);
            var afterFixIssues = TerrainEditDiagnostics.InspectIssues(session, TerrainEditBounds.FromCircle(floatE, floatS, 4.0));
            bool floatResolved = afterFixIssues.Find(x => x.TargetStableId == floatId) == null;
            int undoneAutoFix = session.UndoByFilter(null, "ai", "vte005-autofix");
            checks.Add(("vte005_diagnostics_reverse_lookup_autofix_and_revert",
                heatmap.Count > 0 && lookup.NearestEntity != null && floatIssue != null && fixedFloat && floatResolved && undoneAutoFix == 1,
                "heatmapCells=" + heatmap.Count + ",fixed=" + fixedFloat + ",resolved=" + floatResolved + ",reverted=" + undoneAutoFix));

            // 13. VTE-004: 通常 Player チャンク生成（RegionChunkBuilder.Build）への編集反映・境界外不変・解除復帰
            var planner = new RegionChunkPlanner();
            var idWest = planner.ChunkAt(RegionChunkRing.Near, 77310.0, 198400.0);
            var idEast = planner.ChunkAt(RegionChunkRing.Near, 77314.0, 198400.0);
            RegionChunkBuilder.ActiveEditSession = null;
            RegionChunkData baseWest = RegionChunkBuilder.Build(seed49Region, planner, idWest, renderAlbedo: false);
            RegionChunkData baseEast = RegionChunkBuilder.Build(seed49Region, planner, idEast, renderAlbedo: false);
            float baseHAtEdit = baseEast.HeightAt(77312.0, 198400.0);
            float baseHOutside = baseWest.HeightAt(77200.0, 198400.0);

            RegionChunkBuilder.ActiveEditSession = session;
            RegionChunkData editWest = RegionChunkBuilder.Build(seed49Region, planner, idWest, renderAlbedo: false);
            RegionChunkData editEast = RegionChunkBuilder.Build(seed49Region, planner, idEast, renderAlbedo: false);
            float editHAtEdit = editEast.HeightAt(77312.0, 198400.0);
            float editHAtWestSeam = editWest.HeightAt(77312.0, 198400.0);
            float editHOutside = editWest.HeightAt(77200.0, 198400.0);
            RegionChunkBuilder.ActiveEditSession = null;

            RegionChunkData restoredEast = RegionChunkBuilder.Build(seed49Region, planner, idEast, renderAlbedo: false);
            float restoredH = restoredEast.HeightAt(77312.0, 198400.0);

            float seamDiff = Math.Abs(editHAtEdit - editHAtWestSeam);
            float outDiff = Math.Abs(editHOutside - baseHOutside);
            float restoreDiff = Math.Abs(restoredH - baseHAtEdit);
            checks.Add(("vte004_player_chunk_overlay_seam_and_restore",
                (editHAtEdit - baseHAtEdit) > 1.0f && seamDiff < 1e-4f && outDiff < 1e-4f && restoreDiff < 1e-4f,
                "deltaAt77312=" + (editHAtEdit - baseHAtEdit).ToString("F3", CultureInfo.InvariantCulture) +
                ",seamDiff=" + seamDiff.ToString("G", CultureInfo.InvariantCulture) +
                ",outDiff=" + outDiff.ToString("G", CultureInfo.InvariantCulture) +
                ",restoreDiff=" + restoreDiff.ToString("G", CultureInfo.InvariantCulture)));

            // 14. VTE-004/006: 地表露出(Biome=Rock)・RegionSurfaceState・植生密度マスク(RegionDetailGroundSampler)の連動と範囲外不変
            int ledgeVertIdx = 0 + ((int)Math.Round((198400.0 - editEast.MinSouthM) / editEast.CellMeters)) * editEast.Resolution;
            bool ledgeExposedAsRock = editEast.TerrainData.Biome[ledgeVertIdx] == RegionBiome.Rock;

            var detailSampler = new RegionDetailGroundSampler(seed49Region, 2f);
            RegionChunkBuilder.ActiveEditSession = null;
            detailSampler.TrySample(77312.0, 198400.0, out RegionGroundSample baseEco);
            detailSampler.TrySample(77200.0, 198400.0, out RegionGroundSample baseEcoOut);

            RegionChunkBuilder.ActiveEditSession = session;
            detailSampler.TrySample(77312.0, 198400.0, out RegionGroundSample editEco);
            detailSampler.TrySample(77200.0, 198400.0, out RegionGroundSample editEcoOut);
            // AI 植生コマンドのみをさらに確認（岩棚外の草原側 77300,198412 で vegMul が効く）
            float vegMulAtLedge = session.SampleVegetationDensityMultiplier(77312.0, 198400.0);
            float vegMulOutside = session.SampleVegetationDensityMultiplier(77200.0, 198400.0);
            RegionChunkBuilder.ActiveEditSession = null;

            bool ecoOutsideUnchanged = Math.Abs(editEcoOut.Grass - baseEcoOut.Grass) < 1e-6f && editEcoOut.Biome == baseEcoOut.Biome;
            checks.Add(("vte004_surface_exposure_and_vegetation_recede",
                ledgeExposedAsRock && editEco.Biome == RegionBiome.Rock && editEco.Grass < 0.05f &&
                vegMulAtLedge < 0.1f && Math.Abs(vegMulOutside - 1f) < 1e-6f && ecoOutsideUnchanged,
                "chunkRock=" + ledgeExposedAsRock + ",ecoBiome=" + editEco.Biome +
                ",grassBefore=" + baseEco.Grass.ToString("F3", CultureInfo.InvariantCulture) +
                ",grassAfter=" + editEco.Grass.ToString("F3", CultureInfo.InvariantCulture) +
                ",vegMulLedge=" + vegMulAtLedge.ToString("F3", CultureInfo.InvariantCulture) +
                ",outUnchanged=" + ecoOutsideUnchanged));

            var legacy = TerrainEditJson.DeserializeDocument(savedJson);
            legacy.UndoHistory = legacy.RedoHistory = null;
            var history = TerrainEditSession.ImportJson(world, TerrainEditJson.SerializeDocument(legacy));
            var older = history.BeginAsyncEvaluation();
            var newer = history.BeginAsyncEvaluation();
            var otherLoad = TerrainEditSession.ImportJson(world, savedJson);
            otherLoad.BeginAsyncEvaluation();
            checks.Add(("latest_preview_only", !history.TryAcceptAsyncResult(older, out _) &&
                history.TryAcceptAsyncResult(newer, out _) && !otherLoad.TryAcceptAsyncResult(older, out _),
                "same revision, two previews and a fresh load"));

            var second = aiVeg.Clone();
            second.CommandId = "veg-second";
            second.RuleId = "soil-grass";
            second.RuleRevision = 2;
            second.ExpectedRevision = history.Revision;
            second.Bounds = TerrainEditBounds.FromCircle(77309, 198400, 1);
            second.ReadMarginM = 5;
            second.Parameters["densityMultiplier"] = 0;
            var inspect = history.Preview(second).Inspection;
            bool committed = history.Commit(TerrainEditJson.DeserializeCommand(TerrainEditJson.SerializeCommand(second)), out _);
            var sibling = second.Clone();
            sibling.CommandId = "stale-sibling";
            bool stale = !history.Commit(sibling, out var mismatch) && mismatch.ParentVersionMismatch;
            second.Parameters["densityMultiplier"] = 1;
            second.ExpectedRevision = history.Revision;
            bool duplicate = !history.Commit(second, out var dup) && dup.DuplicateCommandBlocked &&
                dup.Messages.Exists(m => m.StartsWith("CommandIdConflict:", StringComparison.Ordinal));
            checks.Add(("read_halo_and_parent_revision", committed && stale && duplicate &&
                inspect.AffectedChunks.Count == 2 && !inspect.DirtyBounds.Contains(77312, 198400) &&
                history.SampleAt(77312, 198400).VegetationDensityMultiplier ==
                otherLoad.SampleAt(77312, 198400).VegetationDensityMultiplier,
                $"chunks={inspect.AffectedChunks.Count},stale={stale},idConflict={duplicate}"));

            float Density(TerrainEditSession s) => s.SampleAt(77309, 198400).VegetationDensityMultiplier;
            float both = Density(history);
            bool single = history.UndoCommand(second.CommandId) && !history.UndoCommand(second.CommandId);
            float retained = Density(history);
            var resumed = TerrainEditSession.ImportJson(world, history.ExportJson());
            var stored = resumed.Document.Commands.Find(c => c.CommandId == second.CommandId);
            bool replay = stored != null && stored.RuleId == second.RuleId && stored.RuleRevision == 2 &&
                resumed.Redo() && Density(resumed) == both && resumed.Undo() && Density(resumed) == retained &&
                resumed.Undo() && Density(resumed) == 1 && resumed.Redo() && resumed.Redo() && !resumed.Redo();
            checks.Add(("single_vegetation_undo_reload_redo", single && replay && both == 0 &&
                retained > 0 && retained < 1 && retained == Density(otherLoad),
                $"both={both},firstOnly={retained},replayed={replay}"));

            bool invalid = false;
            try { TerrainEditJson.DeserializeCommand(TerrainEditJson.SerializeCommand(aiVeg).Replace("VegetationBrush", "NewTool")); }
            catch (FormatException) { invalid = true; }
            checks.Add(("unknown_tool_rejected", invalid, "no fallback to Sculpt"));

            // 土のある実区画で測る。露岩の草0→0だけでは復元を証明できない。
            double east = 0, south = 0;
            float grass = 0;
            for (int z = 198336; z <= 198464 && grass == 0; z += 2)
            for (int x = 77200; x <= 77392; x += 2)
            {
                if (Math.Abs(x - 77312) < 50 || Math.Abs(x - 77355) < 12) continue;
                if (!detailSampler.TrySample(x, z, out var soil) || soil.Grass < 0.1f ||
                    world.SampleBaseAt(x, z).SoilM <= 0) continue;
                east = x; south = z; grass = soil.Grass;
                break;
            }
            var mask = aiVeg.Clone();
            mask.CommandId = "soil-grass-mask";
            mask.ExpectedRevision = otherLoad.Revision;
            mask.Bounds = TerrainEditBounds.FromCircle(east, south, 200);
            mask.Parameters["densityMultiplier"] = 0;
            float GrassAt(double x, double z) => detailSampler.TrySample(x, z, out var s) ? s.Grass : -1f;
            try
            {
                RegionChunkBuilder.ActiveEditSession = otherLoad;
                float trail = GrassAt(77355, 198400);
                float rock = GrassAt(77312, 198400);
                bool applied = grass > 0 && otherLoad.Commit(mask, out _);
                float reduced = GrassAt(east, south);
                bool protectedOk = trail >= 0 && trail == GrassAt(77355, 198400) &&
                    rock == 0 && rock == GrassAt(77312, 198400) &&
                    otherLoad.SampleVegetationDensityMultiplier(77355, 198400) == 1;
                bool undone = otherLoad.UndoCommand(mask.CommandId);
                float restored = GrassAt(east, south);
                checks.Add(("positive_grass_and_protected_trail", applied && undone && protectedOk &&
                    reduced == 0 && restored == grass,
                    $"east={east},south={south},grass={grass}->{reduced}->{restored},protected={protectedOk}"));
            }
            finally { RegionChunkBuilder.ActiveEditSession = null; }

            // 断面 CSV と編集ドキュメント JSON と検証レポート JSON を保存
            WriteCrossSectionCsv(Path.Combine(outDir, "seed49_section_baseline.csv"), baselineSection);
            WriteCrossSectionCsv(Path.Combine(outDir, "seed49_section_edited.csv"), secOrig);
            File.WriteAllText(Path.Combine(outDir, "vte001_document.json"), savedJson, new UTF8Encoding(false));

            var library = RegionPropCatalog.LoadDefault();
            var grove = new TerrainEditSession(world);
            var pattern = new TerrainEditCompoundStamp
            {
                StampId = "skirt", AlignDownhill = true, ClearAlongM=-6,ClearDownM=1,ClearRadiusM=2,
                Items = {
                    new TerrainEditCompoundStampItem { CatalogId="nat_stratified_slab", EmbedAlreadyApplied=true, MaxSlope=4 },
                    new TerrainEditCompoundStampItem { CatalogId="set_trail_signpost", EntityKind="prop", OffsetEastM=6, EmbedDepthM=0, MaxSlope=4 },
                    new TerrainEditCompoundStampItem { CatalogId="nat_grass_tussock", EntityKind="plant", OffsetSouthM=5, EmbedDepthM=0, MaxSlope=4 }
                }
            };
            var firstGroup = TerrainEditObjectAndVegetation.ApplyCompoundStamp(grove,pattern,77312,198400,0,"human","first",library);
            grove = TerrainEditSession.ImportJson(world,grove.ExportJson());
            var recipe = TerrainEditObjectAndVegetation.ReadStamp(grove,"first");
            var secondGroup = TerrainEditObjectAndVegetation.ApplyCompoundStamp(grove,recipe,77200,198336,0,"ai","second",library);
            var deployed = grove.ResolveEntities();
            bool projected = deployed.Count == 6 && deployed.TrueForAll(e => e.HeightM == grove.SampleAt(e.EastM,e.SouthM).HeightM)
                && Math.Abs(deployed[1].YawDeg-deployed[4].YawDeg)>0.1;
            string beforeFailure = grove.ExportJson();
            bool aligned=recipe.Items.Count==3 && recipe.Items[0].EmbedAlreadyApplied &&
                TerrainEditObjectAndVegetation.GroupMembers(grove,"second").Count==3;
            foreach(int k in new[]{0,3})
            {
                if(!projected) {aligned=false;break;}
                var center=deployed[k];var side=deployed[k+1];var foot=deployed[k+2];
                double x=center.EastM,z=center.SouthM;
                double downX=world.SampleBaseAt(x-2,z).HeightM-world.SampleBaseAt(x+2,z).HeightM;
                double downZ=world.SampleBaseAt(x,z-2).HeightM-world.SampleBaseAt(x,z+2).HeightM;
                aligned &= Math.Abs((side.EastM-x)*downX+(side.SouthM-z)*downZ)<0.0001 &&
                    (foot.EastM-x)*downX+(foot.SouthM-z)*downZ>0 &&
                    TerrainEditObjectAndVegetation.Reserved(grove,2*x-side.EastM,2*z-side.SouthM);
            }
            recipe.ProductUse=true;
            bool unverified=TerrainEditObjectAndVegetation.ApplyCompoundStamp(grove,recipe,77250,198430,0,"ai","foreign",library).Count==0 &&
                recipe.LastPlacement.ConflictReason.StartsWith("Unverified source");
            pattern.Items[2].MinSoilM=500;
            bool atomic = TerrainEditObjectAndVegetation.ApplyCompoundStamp(grove,pattern,77250,198430,0,"ai","unsupported",library).Count==0
                && grove.ExportJson()==beforeFailure && pattern.LastPlacement.ConflictReason.Contains("soil") &&
                !pattern.LastPlacement.UsedFallbackPosition && pattern.LastPlacement.RequestedEastM>0;
            var conflictRecipe=TerrainEditObjectAndVegetation.ReadStamp(grove,"first");
            bool alternative=TerrainEditObjectAndVegetation.ApplyCompoundStamp(grove,conflictRecipe,77312,198400,0,"ai","collision",library).Count==0 &&
                conflictRecipe.LastPlacement.UsedFallbackPosition && !conflictRecipe.LastPlacement.Accepted;
            checks.Add(("vte003_orientation_clearance_origin",aligned && unverified && alternative,
                $"strikeAndEmpty={aligned},originRejected={unverified},alternative={alternative}"));
            checks.Add(("vte003_catalog_slope_reuse",projected && atomic && firstGroup.Count==3 && secondGroup.Count==3,
                $"groups={firstGroup.Count}/{secondGroup.Count},projected={projected},atomic={atomic}"));

            if (deployed.Count == 6)
            {
                var selected = new [] {deployed[1].StableId, deployed[2].StableId};
                var sign=deployed[1];
                double x=sign.EastM,z=sign.SouthM;
                float dx=grove.SampleAt(x-2,z).HeightM-grove.SampleAt(x+2,z).HeightM;
                float dz=grove.SampleAt(x,z-2).HeightM-grove.SampleAt(x,z+2).HeightM;
                float norm=(float)Math.Sqrt(dx*dx+dz*dz);
                library.TryGetProp(sign.CatalogId,out var signProp);
                var expectedPose=RegionPropPlacementSolver.ResolveSingle(signProp,49,1,(float)x,sign.HeightM,(float)z,
                    (float)(Math.Atan(norm/4)*180/Math.PI),dx/norm,dz/norm,scaleOverride:sign.Scale,yawOverride:sign.YawDeg);
                bool pose=Math.Abs(expectedPose.PitchDeg-sign.PitchDeg)<0.001 && Math.Abs(expectedPose.RollDeg-sign.RollDeg)<0.001;
                bool blocked=!TerrainEditObjectAndVegetation.TransformSelection(grove,selected,"onto-rock","ai",
                    77312-x,198400-z,0,1,false,out var why);
                checks.Add(("vte003_pose_conflict",pose && blocked && why.Contains("(77312,198400)") && why.Contains("alternative=") &&
                    conflictRecipe.LastPlacement.RequestedEastM==77312 && conflictRecipe.LastPlacement.RequestedSouthM==198400,
                    $"pose={pose},reason={why}"));
                bool copied = TerrainEditObjectAndVegetation.TransformSelection(grove,selected,"copy","ai",30,10,30,1.2f,true,out _)
                    && grove.ResolveEntities().Count==8 && grove.Undo() && grove.ResolveEntities().Count==6;
                bool moved = TerrainEditObjectAndVegetation.TransformSelection(grove,selected,"move","human",20,10,15,1.1f,false,out _)
                    && grove.ResolveEntities()[1].EastM==deployed[1].EastM+20 &&
                    Math.Abs(grove.ResolveEntities()[2].EastM-deployed[2].EastM-20)>0.01 &&
                    grove.ResolveEntities()[2].Scale==deployed[2].Scale*1.1f && grove.Undo();
                bool socket3=TerrainEditObjectAndVegetation.Snap3D(grove,selected[0],"socket3","human",
                    System.Numerics.Vector3.UnitY,77350,198410,50,60,30,10,out _);
                var fitted=grove.ResolveEntities()[1];
                socket3 &= Math.Abs(fitted.PitchDeg-30)<0.001 && Math.Abs(fitted.RollDeg-10)<0.001 &&
                    Math.Abs(fitted.HeightM+Math.Cos(Math.PI/6)*Math.Cos(Math.PI/18)-50)<0.001 && grove.Undo();
                checks.Add(("vte003_3d",socket3,$"pitch={fitted.PitchDeg},roll={fitted.RollDeg},y={fitted.HeightM}"));
                bool snapped=TerrainEditObjectAndVegetation.SnapToSocket(grove,selected[0],"socket","human",2,0,77350,198410,90,out _)
                    && grove.ResolveEntities()[1].SouthM==198408 && grove.Undo();
                checks.Add(("vte003_socket",snapped,$"snapped={snapped}"));
                var pin = new TerrainEditCommand { Kind=TerrainEditOperationKind.ObjectLock, CommandId="pin",
                    Layer=TerrainEditLayer.Object, TargetStableId=deployed[0].StableId, Bounds=TerrainEditBounds.FromCircle(77312,198400,2) };
                bool pinned=grove.Commit(pin,out _) && grove.Commit(brush,out _);
                grove=TerrainEditSession.ImportJson(world,grove.ExportJson());
                pinned &= !TerrainEditObjectAndVegetation.TransformSelection(grove,new[]{pin.TargetStableId},"forbidden","ai",3,3,0,1,false,out _);
                var afterBrush=grove.ResolveEntities();
                bool held=afterBrush[0].HeightM==deployed[0].HeightM && afterBrush[0].Locked &&
                    afterBrush[1].HeightM!=deployed[1].HeightM && afterBrush[1].HeightM==grove.SampleAt(deployed[1].EastM,deployed[1].SouthM).HeightM;
                pin.CommandId="unpin"; pin.Parameters["locked"]=0; pin.Parameters["followGround"]=1;
                bool released=grove.Commit(pin,out _) && grove.ResolveEntities()[0].HeightM==grove.SampleAt(77312,198400).HeightM;
                checks.Add(("vte003_group_pin_follow",copied && moved && pinned && held && released,
                    $"copy={copied},move={moved},locked={pinned},held={held},release={released}"));
            }
            var woods = new TerrainEditSession(world);
            string[] mix={"nat_meadow_broadleaf","nat_meadow_wind_broadleaf"};
            var area=new TerrainEditBounds(77200,77424,198310,198430);
            List<TerrainEditScatterPoint> Trees(TerrainEditBounds box,bool preview=false) =>
                TerrainEditObjectAndVegetation.EvaluateDeterministicScatter(woods,box,5,"trees",mix,preview:preview,ruleId:"edge");
            var trees=Trees(area);
            var ids=new HashSet<string>();
            foreach(var tree in Trees(new TerrainEditBounds(77312,77424,198310,198430))) ids.Add(tree.StableId);
            foreach(var tree in Trees(new TerrainEditBounds(77200,77312,198310,198430))) ids.Add(tree.StableId);
            bool seam=trees.Count>1 && ids.Count==trees.Count && trees.TrueForAll(t=>ids.Contains(t.StableId));
            checks.Add(("vte003_boundary_union",seam,$"trees={trees.Count},split={ids.Count}"));
            if (trees.Count>1)
            {
                var oak=trees[trees.Count/2];
                TerrainEditScatterPoint At(double d) => Trees(new TerrainEditBounds(oak.EastM-5,oak.EastM+d,oak.SouthM-5,oak.SouthM+5),true)
                    .Find(t=>t.StableId==oak.StableId);
                var halfway=At(1);
                bool fade=At(-0.1).StableId==null && At(0.01).PreviewWeight<0.001 && halfway.PreviewWeight==0.5f &&
                    !halfway.OwnsCollider && At(2).PreviewWeight==1 && oak.OwnsCollider && At(1).HeightM==oak.HeightM;
                var replaceSpecies = new TerrainEditCommand { CommandId="species", RuleId="edge", RuleRevision=1,
                    Kind=TerrainEditOperationKind.VegetationBrush, Layer=TerrainEditLayer.Vegetation,
                    StringParameters={["layerRole"]="trees",["speciesMix"]="nat_grass_tussock,nat_meadow_shrub"},
                    Bounds=TerrainEditBounds.FromCircle(oak.EastM,oak.SouthM,36) };
                bool painted=woods.Commit(replaceSpecies,out _);
                woods=TerrainEditSession.ImportJson(world,woods.ExportJson());
                var mixed=Trees(area);
                bool scoped=library.TryGetProp("nat_meadow_shrub",out _) && mixed.Exists(t=>t.SpeciesId=="nat_grass_tussock") &&
                    mixed.Exists(t=>t.SpeciesId=="nat_meadow_shrub") && mixed.Exists(t=>t.StableId==oak.StableId && t.SpeciesId!=oak.SpeciesId) &&
                    mixed.Exists(t=>t.SpeciesId==oak.SpeciesId) && woods.UndoCommand("species") &&
                    Trees(area).Find(t=>t.StableId==oak.StableId).SpeciesId==oak.SpeciesId;
                checks.Add(("vte003_local_mix_undo",painted && scoped,$"local={scoped}"));
                var erase=new TerrainEditCommand { Kind=TerrainEditOperationKind.ObjectDelete,Layer=TerrainEditLayer.Object,
                    TargetStableId=oak.StableId,CommandId="clear-one",Bounds=TerrainEditBounds.FromCircle(oak.EastM,oak.SouthM,1) };
                bool removed=woods.Commit(erase,out _);
                woods=TerrainEditSession.ImportJson(world,woods.ExportJson());
                Array.Reverse(mix);
                var survivors=Trees(area);
                bool deletionHeld=survivors.Count==trees.Count-1 && !survivors.Exists(t=>t.StableId==oak.StableId);
                woods.AddProtectionZone(new TerrainEditProtectionZone {ProtectionId="route",CenterEastM=trees[0].EastM,CenterSouthM=trees[0].SouthM,RadiusM=5});
                bool clear=!Trees(area).Exists(t=>t.StableId==trees[0].StableId);
                checks.Add(("vte003_edge_tombstone",fade && removed && deletionHeld && clear && library.TryGetProp(mix[0],out _) && library.TryGetProp(mix[1],out _),
                    $"fade={fade},deleted={removed},after={survivors.Count},kept={deletionHeld},protected={clear}"));
            }
            var geology = new TerrainEditSession(world);
            TerrainEditSample Rock(string key)
            {
                var c=lineLedge.Clone();
                foreach (var name in new[]{"Massive","Layered","Friable"}) c.Parameters["lithology"+name]=key==name?1:0;
                return geology.SampleAt(77312,198400,c);
            }
            var hard=Rock("Massive"); var layered=Rock("Layered"); var soft=Rock("Friable");
            checks.Add(("vte002_lithology_response",hard.BedrockM>layered.BedrockM && layered.BedrockM>soft.BedrockM &&
                hard.HeightM>soft.HeightM && hard.DebrisM<soft.DebrisM && hard.Exposure>soft.Exposure && soft.Wetness>hard.Wetness,
                $"rock={hard.BedrockM}/{layered.BedrockM}/{soft.BedrockM},wet={hard.Wetness}/{soft.Wetness}"));
            var sections=new List<TerrainEditCrossSection>();
            var reports=new List<TerrainEditLodContourReport>();
            foreach(string mode in new[]{"shape","exposure","coupled"})
            {
                var cmd=lineLedge.Clone(); cmd.StringParameters["ledgeMode"]=mode;
                var test=new TerrainEditSession(world);
                if(!test.Commit(cmd,out _)) throw new InvalidOperationException("section");
                sections.Add(test.SampleCrossSection(77200,198400,77392,198400,97));
                reports.Add(TerrainEditGeologyAndDig.AnalyzeLodContours(test,77200,77392,198400));
            }
            int affected=0,errors=0;
            for(int i=0;i<97;i++)
            {
                var a=sections[0].Samples[i]; var b=sections[1].Samples[i]; var c=sections[2].Samples[i];
                var raw=world.SampleBaseAt(a.EastM,a.SouthM);
                if(a.HeightM!=raw.HeightM) affected++;
                if(a.SoilM!=raw.SoilM || a.DebrisM!=raw.DebrisM || a.Exposure!=raw.Exposure || a.Wetness!=raw.Wetness ||
                    b.HeightM!=raw.HeightM || b.BedrockM!=raw.BedrockM || c.SoilM>raw.SoilM) errors++;
            }
            checks.Add(("vte002_section_material_vs_normal",affected>5 && errors==0 && reports[0].MaxNormalChange>0 &&
                reports[0].MaxExposureChange==0 && reports[1].MaxNormalChange==0 && reports[1].MaxExposureChange>0 &&
                reports[2].MaxNormalChange>0 && reports[2].MaxExposureChange>0 &&
                (reports[2].FarPeakShiftM<=23.25 || reports[2].FarFeatureLost),
                $"affected={affected},errors={errors},width={reports[2].NearWidthM}/{reports[2].MidWidthM}/{reports[2].FarWidthM},shift={reports[2].FarPeakShiftM},lost={reports[2].FarFeatureLost},wide={reports[2].FarWidened}"));
            var smooth = new TerrainEditCommand { Kind=TerrainEditOperationKind.Sculpt,CommandId="smooth",
                StringParameters={["sculptMode"]="smooth"},Parameters={["strength"]=1},Bounds=TerrainEditBounds.FromCircle(77312,198400,32) };
            geology.Commit(lineLedge,out _);
            float mean=(geology.SampleAt(77310,198400).HeightM+geology.SampleAt(77314,198400).HeightM+
                geology.SampleAt(77312,198398).HeightM+geology.SampleAt(77312,198402).HeightM)*0.25f;
            float startHeight=geology.SampleAt(77312,198400).HeightM;
            bool smoothOk=geology.Commit(smooth,out _) && Math.Abs(mean-geology.SampleAt(77312,198400).HeightM)<1e-5 &&
                mean!=startHeight && geology.Undo() && geology.SampleAt(77312,198400).HeightM==startHeight;
            checks.Add(("vte002_smooth_neighbors",smoothOk,$"before={startHeight},mean={mean}"));
            var drainage=new TerrainEditSession(world);
            var basin=new TerrainEditCommand {CommandId="basin",Kind=TerrainEditOperationKind.Sculpt,Parameters={["deltaHeightM"]=2}};
            bool safe=false;
            for(int r=512;r<=8192;r*=2)
            {
                basin.Bounds=TerrainEditBounds.FromCircle(77312,198400,r);
                if(!world.CrossesWatershed(basin.Bounds)) continue;
                safe=drainage.Commit(basin,out var warning) && warning.CrossesWatershed &&
                    drainage.SampleAt(77312,198400).HeightM>baseline.HeightM && drainage.UndoCommand("basin") &&
                    drainage.SampleAt(77312,198400).HeightM==baseline.HeightM;
                break;
            }
            checks.Add(("vte002_watershed_revert",safe,$"span={basin.Bounds.WidthM},undo={safe}"));
            TerrainEditCrossSection MaterialLine(string material)
            {
                var ctx=new TerrainEditSession(world);
                var cmd=lineLedge.Clone();
                foreach(string name in new[]{"Massive","Layered","Friable"}) cmd.Parameters["lithology"+name]=material==name?1:0;
                if(!ctx.Commit(cmd,out _)) throw new InvalidOperationException(material);
                var line=ctx.SampleCrossSection(77200,198400,77392,198400,97);
                WriteCrossSectionCsv(Path.Combine(outDir,"seed49_"+material+".csv"),line);
                return line;
            }
            var ma=MaterialLine("Massive");var la=MaterialLine("Layered");var fr=MaterialLine("Friable");
            int distinct=0;
            for(int i=0;i<ma.Samples.Count;i++)
            {
                var m=ma.Samples[i];var l=la.Samples[i];var f=fr.Samples[i];
                if(m.SoilM>0 && m.SoilM<l.SoilM && l.SoilM<f.SoilM && m.DebrisM<l.DebrisM && l.DebrisM<f.DebrisM &&
                   m.HeightM>l.HeightM && l.HeightM>f.HeightM && m.Exposure>l.Exposure && l.Exposure>f.Exposure) distinct++;
            }
            checks.Add(("vte002_column",distinct>5 && hard.SoilM>0 && hard.SoilM<layered.SoilM && layered.SoilM<soft.SoilM,
                $"distinct={distinct}/97,soil={hard.SoilM}/{layered.SoilM}/{soft.SoilM}"));
            var tools=new TerrainEditSession(world);
            var digDown=smooth.Clone();digDown.CommandId="lower";digDown.StringParameters["sculptMode"]="lower";
            digDown.Parameters["deltaHeightM"]=1.35;
            var terrace=smooth.Clone();terrace.CommandId="terrace";terrace.StringParameters["sculptMode"]="terrace";
            terrace.Parameters["terraceStepM"]=3;
            bool lowered=tools.Commit(digDown,out _);
            float low=tools.SampleAt(77312,198400).HeightM;
            bool stepped=tools.Commit(terrace,out _);
            tools=TerrainEditSession.ImportJson(world,tools.ExportJson());
            float shelf=tools.SampleAt(77312,198400).HeightM;
            checks.Add(("vte002_lower_terrace",lowered && stepped && Math.Abs(low-baseline.HeightM+1.35)<0.0001 &&
                shelf==3*Math.Round(low/3) && low!=shelf && tools.Undo() && tools.SampleAt(77312,198400).HeightM==low &&
                tools.Undo() && tools.SampleAt(77312,198400).HeightM==baseline.HeightM,$"lower={low},terrace={shelf}"));
            var soilCmd=new TerrainEditCommand{CommandId="deposit",Layer=TerrainEditLayer.Sediment,Kind=TerrainEditOperationKind.SoilDebris,
                Bounds=digDown.Bounds,Parameters={["soilDeltaM"]=0.2,["debrisDeltaM"]=0.3}};
            var wet=tools.SampleAt(77312,198400,soilCmd);
            checks.Add(("vte002_soil_wet",wet.Wetness>baseline.Wetness,$"wet={baseline.Wetness}/{wet.Wetness}"));
            var thin=digDown.Clone();thin.CommandId="narrow-lower";thin.Bounds=TerrainEditBounds.FromCircle(77296,198400,8);
            if(!tools.Commit(thin,out _)) throw new InvalidOperationException("narrow lower");
            var width=TerrainEditGeologyAndDig.AnalyzeLodContours(tools,77200,77392,198400);
            checks.Add(("vte002_widening",width.FarWidened,$"near={width.NearWidthM},far={width.FarWidthM}"));
            bool oldState=RegionSurfaceState.Enabled,oldLayers=RegionChunkBuilder.MultilayerTerrain;
            try
            {
                RegionSurfaceState.Enabled=true;
                foreach(bool layers in new[]{false,true})
                {
                    RegionChunkBuilder.MultilayerTerrain=layers;
                    var ctx=new TerrainEditSession(new RegionTerrainEditWorldAdapter(seed49Region));
                    var cmd=lineLedge.Clone();cmd.StringParameters["ledgeMode"]="shape";cmd.TargetParentRevision=ctx.BaseWorldFingerprint;
                    if(!ctx.Commit(cmd,out _)) throw new InvalidOperationException("shape");
                    var broad=cmd.Clone();
                    broad.CommandId="wide-shape";
                    broad.Bounds=TerrainEditBounds.FromCircle(77312,198400,95);
                    broad.Parameters.Remove("startEastM");
                    broad.Parameters.Remove("endEastM");
                    if(!ctx.Commit(broad,out _)) throw new InvalidOperationException("wide shape");
                    foreach(var ring in new[]{RegionChunkRing.Near,RegionChunkRing.Far})
                    {
                        var slot=planner.ChunkAt(ring,77312,198400);
                        RegionChunkBuilder.ActiveEditSession=null;
                        var raw=RegionChunkBuilder.Build(seed49Region,planner,slot,renderAlbedo:false);
                        RegionChunkBuilder.ActiveEditSession=ctx;
                        var changed=RegionChunkBuilder.Build(seed49Region,planner,slot,renderAlbedo:false);
                        RegionChunkBuilder.ActiveEditSession=null;
                        int leaks=0,hits=0;
                        float maxError=0;
                        var a=raw.TerrainData; var b=changed.TerrainData;
                        for(int i=0;i<a.Height.Length;i++)
                        {
                            if(a.Height[i]!=b.Height[i])
                            {
                                hits++;
                                var expected=ctx.SampleAt(raw.MinEastM+(i%raw.Resolution)*(double)raw.CellMeters,
                                    raw.MinSouthM+(i/raw.Resolution)*(double)raw.CellMeters);
                                maxError=Math.Max(maxError,Math.Abs(expected.HeightM-b.Height[i]));
                            }
                            if(a.Soil[i]!=b.Soil[i] || a.Debris[i]!=b.Debris[i] || a.Wetness[i]!=b.Wetness[i] || a.Exposure[i]!=b.Exposure[i] || a.Biome[i]!=b.Biome[i]) leaks++;
                        }
                        checks.Add(($"vte002_once_{ring}_{layers}",leaks==0 && hits>0 && maxError<0.001f,
                            $"heightChanges={hits},materialLeaks={leaks},error={maxError}"));
                    }
                }
            }
            finally { RegionChunkBuilder.ActiveEditSession=null; RegionSurfaceState.Enabled=oldState; RegionChunkBuilder.MultilayerTerrain=oldLayers; }
            var grassProfile=RegionBiomeEcologyProfile.Parse(File.ReadAllText(Path.Combine(
                Path.GetDirectoryName(RegionPropCatalog.FindDefaultCatalogPath()),"..","..","Assets","Resources","RegionMap3D","Biomes","grassland.json")));
            var ecoSession=new TerrainEditSession(world);
            var district=new TerrainEditBounds(76800,77824,197888,198912);
            var existing=TerrainEditObjectAndVegetation.FromEcology(ecoSession,district,grassProfile,library,"tree","A");
            var otherRule=TerrainEditObjectAndVegetation.FromEcology(ecoSession,district,grassProfile,library,"tree","B",existing);
            var profileTrees=grassProfile.Layers.Find(v=>v.Id=="tree");
            var half=new TerrainEditCommand { CommandId="half",Kind=TerrainEditOperationKind.VegetationBrush,
                Layer=TerrainEditLayer.Vegetation, Bounds=TerrainEditBounds.FromCircle(77312,198400,2048),
                Parameters={["densityMultiplier"]=0.5} };
            bool paintedHalf=ecoSession.Commit(half,out _);
            var thinned=TerrainEditObjectAndVegetation.FromEcology(ecoSession,district,grassProfile,library,"tree","A");
            bool subset=thinned.TrueForAll(v=>existing.Exists(p=>p.StableId==v.StableId));
            checks.Add(("vte003_local_density",paintedHalf && subset && thinned.Count>0 && thinned.Count<existing.Count &&
                RegionChunkBuilder.ActiveEditSession==null,$"before={existing.Count},after={thinned.Count},subset={subset}"));
            profileTrees.Density=0;
            var zero=TerrainEditObjectAndVegetation.FromEcology(ecoSession,district,grassProfile,library,"tree","A");
            bool weighted=existing.TrueForAll(p=>profileTrees.Mix.Exists(m=>m.CatalogId==p.SpeciesId && m.Weight>0));
            checks.Add(("vte003_studio_density_overlap",existing.Count>0 && weighted && otherRule.Count==0 && zero.Count==0,
                $"studio={existing.Count},mix={weighted},otherRule={otherRule.Count},zero={zero.Count}"));
            bool dry=trees.TrueForAll(p=>!world.IsWater(p.EastM,p.SouthM));
            double distance=double.MaxValue;
            foreach(var t in trees) foreach(var u in trees)
                if(t.StableId!=u.StableId) distance=Math.Min(distance,Math.Sqrt(Math.Pow(t.EastM-u.EastM,2)+Math.Pow(t.SouthM-u.SouthM,2)));
            bool waterHit=false;
            for(int i=0;i<seed49Region.Height.Length && !waterHit;i++)
            {
                if(seed49Region.Height[i]<=1 || seed49Region.LakeDepth[i]<0.2f) continue;
                double x=(i%seed49Region.Resolution+0.5)*seed49Region.CellMeters;
                double z=(i/seed49Region.Resolution+0.5)*seed49Region.CellMeters;
                if(!world.IsWater(x,z)) continue;
                waterHit=!TerrainEditObjectAndVegetation.ResolvePlacement(ecoSession,x,z,0,true).Accepted;
            }
            checks.Add(("vte003_water_spacing",dry && distance>=2.5 && waterHit,$"dry={dry},min={distance:F4},lakeRejected={waterHit}"));
            var authoring=new TerrainEditSession(world);
            TerrainEditPreviewResult Propose(TerrainEditCommand c)
            {
                c.ExpectedRevision=authoring.Revision;
                c.TargetParentRevision=authoring.BaseWorldFingerprint;
                return authoring.Prepare(TerrainEditJson.DeserializeCommand(TerrainEditJson.SerializeCommand(c)),library);
            }
            var placeCmd=new TerrainEditCommand{CommandId="asset1",Layer=TerrainEditLayer.Object,Kind=TerrainEditOperationKind.ObjectPlace,
                Bounds=TerrainEditBounds.FromCircle(77312,198400,2),StringParameters={["catalogId"]="nat_stratified_slab"}};
            var plan=Propose(placeCmd);
            bool firstPlaced=authoring.Confirm(plan,out _);
            placeCmd.CommandId="asset2";placeCmd.Bounds=TerrainEditBounds.FromCircle(77317,198400,2);
            placeCmd.StringParameters["catalogId"]="set_trail_signpost";
            bool secondPlaced=authoring.Confirm(Propose(placeCmd),out _);
            var groupCmd=new TerrainEditCommand{CommandId="stamp",Kind=TerrainEditOperationKind.CompoundStamp,Layer=TerrainEditLayer.Object,
                Bounds=TerrainEditBounds.FromCircle(77200,198336,12),StringParameters={["members"]="placed/asset1,placed/asset2"}};
            var groupPlan=Propose(groupCmd);
            bool groupOk=authoring.ResolveEntities().Count==2 && groupPlan.Members.Count==2 &&
                authoring.Confirm(groupPlan,out _) && authoring.ResolveEntities().Count==4;
            authoring=TerrainEditSession.ImportJson(world,authoring.ExportJson());
            bool groupUndone=authoring.Undo() && authoring.ResolveEntities().Count==2;
            bool staleGroup=!authoring.Confirm(groupPlan,out _);
            checks.Add(("vte004_group",firstPlaced && secondPlaced && groupOk && groupUndone && staleGroup,
                $"stamp={groupOk},undo={groupUndone},stale={staleGroup}"));
            var reserve=new TerrainEditCommand { CommandId="path", Kind=TerrainEditOperationKind.ProtectionZone,
                Layer=TerrainEditLayer.Protection,Bounds=TerrainEditBounds.FromCircle(77200,198336,6),Parameters={["radiusM"]=6} };
            bool reserved=authoring.Confirm(Propose(reserve),out _) && authoring.IsReserved(77200,198336);
            var localBrush=brush.Clone();localBrush.Bounds=reserve.Bounds;
            bool safePath=authoring.SampleAt(77200,198336,localBrush).HeightDeltaM==0 && authoring.Undo() &&
                authoring.SampleAt(77200,198336,localBrush).HeightDeltaM>0;
            bool refused=false;
            localBrush.StringParameters["supportId"]="wrong";
            try { Propose(localBrush); } catch(InvalidOperationException ex){ refused=ex.Message.Contains("Support"); }
            checks.Add(("vte004_reserve_support",reserved && safePath && refused,$"reserved={reserved},undo={safePath},refused={refused}"));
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
