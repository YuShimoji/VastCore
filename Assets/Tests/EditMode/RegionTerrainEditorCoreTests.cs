using System;
using System.Collections.Generic;
using NUnit.Framework;
using Vastcore.RegionMap;
using Vastcore.RegionMap.TerrainEditor;

namespace Vastcore.Tests.EditMode
{
    /// <summary>
    /// VTE-001 共通編集基盤の単体試験（仮適用・確定・部分取消・再実行・保存再読込・境界不変・保護域・旧版拒否）。
    /// </summary>
    public class RegionTerrainEditorCoreTests
    {
        private sealed class SyntheticWorldAdapter : ITerrainEditWorldAdapter
        {
            public int WorldSeed { get; set; } = 49;
            public float RegionSizeKm => 256f;
            public string GeneratorVersion => "Synthetic/v1";
            public string BaseWorldFingerprint { get; set; } = "world_test_seed49";

            public TerrainEditSample SampleBaseAt(double eastM, double southM)
            {
                float h = (float)(120.0 + 0.12 * (eastM - 77200.0) + 2.5 * Math.Sin(eastM * 0.04) * Math.Cos(southM * 0.03));
                return new TerrainEditSample
                {
                    EastM = eastM,
                    SouthM = southM,
                    BaseHeightM = h,
                    HeightM = h,
                    BedrockM = h,
                    SoilM = 1.1f,
                    DebrisM = 0.2f,
                    Exposure = 0.15f,
                    Wetness = 0.45f,
                    VegetationDensityMultiplier = 1f,
                    SurfaceFace = TerrainEditSurfaceFace.Ground,
                    LastCommandId = "",
                };
            }
        }

        [Test]
        public void Preview_Commit_PartialUndo_Redo_And_JsonRoundTrip_WorkAcross512mBoundary()
        {
            var world = new SyntheticWorldAdapter();
            var session = new TerrainEditSession(world);

            // 編集なしは基準と完全一致
            Assert.AreEqual(0f, session.SampleAt(77312.0, 198400.0).HeightDeltaM);

            // 固定主岩を登録
            string rockId = TerrainEditDeterministicId.FormatStableEntityId(49, "rock", "anchor", 77270.0, 198405.0, 1u);
            session.RegisterBaseEntity(new TerrainEditStableEntity
            {
                StableId = rockId,
                EntityKind = "rock",
                CatalogId = "anchor",
                EastM = 77270.0,
                SouthM = 198405.0,
                HeightM = 128f,
                Locked = true,
            });

            var ledge = new TerrainEditCommand
            {
                CommandId = "cmd-ledge-1",
                Author = "human",
                Layer = TerrainEditLayer.Geology,
                Kind = TerrainEditOperationKind.GeologicalLedge,
                Face = TerrainEditSurfaceFace.Bedrock,
                Bounds = new TerrainEditBounds(77292.0, 77332.0, 198386.0, 198414.0, 4.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Parameters = new Dictionary<string, double> { { "ledgeHeightM", 1.5 }, { "exposureBoost", 0.6 } },
            };

            // 仮適用は履歴を変更しない
            var preview = session.Preview(ledge);
            Assert.IsTrue(preview.Inspection.Passed);
            Assert.AreEqual(0, preview.Inspection.OutOfBoundsChanges);
            Assert.AreEqual(0, session.Revision);

            // 確定と同一操作再送の拒否
            Assert.IsTrue(session.Commit(ledge, out var commitReport));
            Assert.GreaterOrEqual(commitReport.AffectedChunks.Count, 2);
            Assert.IsFalse(session.Commit(ledge, out var dupReport));
            Assert.IsTrue(dupReport.DuplicateCommandBlocked);

            // 固定物の移動拒否
            var moveLocked = new TerrainEditCommand
            {
                CommandId = "cmd-move-locked",
                Author = "ai",
                Layer = TerrainEditLayer.Object,
                Kind = TerrainEditOperationKind.ObjectTransform,
                TargetStableId = rockId,
                TargetParentRevision = world.BaseWorldFingerprint,
                Bounds = TerrainEditBounds.FromCircle(77270.0, 198405.0, 4.0),
                Parameters = new Dictionary<string, double> { { "deltaEastM", 5.0 } },
            };
            Assert.IsFalse(session.Commit(moveLocked, out var lockReport));
            Assert.Greater(lockReport.LockedEntityDisplacements, 0);

            // 非同期トークンと AI 植生編集 → 旧非同期結果拒否
            var staleToken = session.BeginAsyncEvaluation();
            var aiVeg = new TerrainEditCommand
            {
                CommandId = "cmd-ai-veg",
                Author = "ai",
                Layer = TerrainEditLayer.Vegetation,
                Kind = TerrainEditOperationKind.VegetationBrush,
                Bounds = new TerrainEditBounds(77292.0, 77332.0, 198386.0, 198414.0, 4.0),
                TargetParentRevision = world.BaseWorldFingerprint,
                Parameters = new Dictionary<string, double> { { "densityMultiplier", 0.2 } },
            };
            Assert.IsTrue(session.Commit(aiVeg, out _));
            Assert.IsFalse(session.TryAcceptAsyncResult(staleToken, out _));

            // AI の植生層だけを部分取消しても岩棚は残る
            float heightWithLedge = session.SampleAt(77312.0, 198400.0).HeightM;
            Assert.AreEqual(1, session.UndoByFilter(TerrainEditLayer.Vegetation, "ai", null));
            Assert.AreEqual(1.0f, session.SampleAt(77312.0, 198400.0).VegetationDensityMultiplier, 1e-5f);
            Assert.AreEqual(heightWithLedge, session.SampleAt(77312.0, 198400.0).HeightM, 1e-5f);

            // Redo と JSON 往復
            Assert.IsTrue(session.Redo());
            string json = session.ExportJson();
            var reloaded = TerrainEditSession.ImportJson(world, json);
            Assert.AreEqual(session.SampleAt(77312.0, 198400.0).HeightM, reloaded.SampleAt(77312.0, 198400.0).HeightM, 1e-5f);
            Assert.AreEqual(session.SampleAt(77312.0, 198400.0).VegetationDensityMultiplier, reloaded.SampleAt(77312.0, 198400.0).VegetationDensityMultiplier, 1e-5f);

            // 親版・別世界への誤適用拒否
            var otherWorld = new SyntheticWorldAdapter { WorldSeed = 38, BaseWorldFingerprint = "world_other_38" };
            Assert.Throws<InvalidOperationException>(() => TerrainEditSession.ImportJson(otherWorld, json));

            // 地表露出と植生密度マスクの連動および範囲外不変
            Assert.IsTrue(reloaded.TrySampleSurfaceAndVegetationMask(77312.0, 198400.0, out float expDelta, out _, out _, out float vegMul));
            Assert.GreaterOrEqual(expDelta, 0.35f);
            Assert.Less(vegMul, 0.5f);
            Assert.Less(reloaded.SampleVegetationDensityMultiplier(77312.0, 198400.0), 0.1f);
            Assert.AreEqual(1.0f, reloaded.SampleVegetationDensityMultiplier(77200.0, 198400.0), 1e-6f);
        }
    }
}
