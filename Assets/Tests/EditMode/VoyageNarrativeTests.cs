using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using NarrativeGen;
using NarrativeGen.Runtime;
using Vastcore.Voyage;

namespace Vastcore.Tests.EditMode
{
    public class VoyageNarrativeTests
    {
        [Test]
        public void Seed8AndSeed9_BuildRegionPremise_AndGenerateDynamicFrames()
        {
            var s8 = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext { Seed = 8 }, out var p8);
            var s9 = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext { Seed = 9 }, out var p9);

            Assert.AreEqual(3, p8.Stages.Count);
            Assert.AreEqual("ship_bridge", p8.Stages[0].Id);
            Assert.AreEqual("anomaly", p8.Stages[0].Archetype);
            Assert.AreEqual("route_hazard", p8.Stages[1].Id);
            Assert.AreEqual("hazard", p8.Stages[1].Archetype);
            Assert.AreEqual("field_site", p8.Stages[2].Id);
            Assert.AreEqual("inquiry", p8.Stages[2].Archetype);

            Assert.AreNotEqual(p8.Title, p9.Title);

            var r8 = new VoyageNarrativeRuntime(s8.Model);
            var r9 = new VoyageNarrativeRuntime(s9.Model);

            var text8 = CollectAllText(r8);
            var text9 = CollectAllText(r9);

            Assert.IsFalse(text8.Contains("{@"));
            Assert.IsFalse(text9.Contains("{@"));
            Assert.AreNotEqual(text8, text9);
        }

        [Test]
        public void Seed8_DiscoveredAndBuggyFlags_ChangeNarrativeOutput()
        {
            var baseStory = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext
            {
                Seed = 8,
                DiscoveredSiteIds = new int[0],
                Flags = new string[0]
            }, out var basePremise);

            var discoveredStory = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext
            {
                Seed = 8,
                DiscoveredSiteIds = new[] { 0, 1 },
                Flags = new[] { "buggy_next" }
            }, out var discoveredPremise);

            var baseText = CollectAllText(new VoyageNarrativeRuntime(baseStory.Model, new string[0]));
            var discoveredText = CollectAllText(new VoyageNarrativeRuntime(discoveredStory.Model, new[] { "buggy_next" }));

            Assert.IsFalse(baseText.Contains("踏査済み"));
            Assert.IsFalse(baseText.Contains("格納庫連絡:"));
            Assert.IsTrue(discoveredText.Contains("踏査済み"));
            Assert.IsTrue(discoveredText.Contains("格納庫連絡:"));
            Assert.AreNotEqual(baseText, discoveredText);
        }

        [Test]
        public void CreateModelFromJsonOrRegion_RespectsModelAndPremiseOverrides()
        {
            var modelJson = "{\"modelType\":\"adventure-playthrough\",\"startNode\":\"s0\",\"nodes\":{\"s0\":{\"id\":\"s0\",\"text\":\"custom model\"}}}";
            var m1 = VoyageNarrativeSession.CreateModelFromJsonOrRegion(modelJson, new VoyageNarrativeContext { Seed = 8 }, out var b1);
            Assert.IsNull(b1);
            Assert.AreEqual("custom model", m1.Nodes["s0"].Text);

            var premiseJson = "{\"title\":\"custom premise\",\"entities\":{\"box\":{\"id\":\"box\",\"name\":\"箱\",\"properties\":{\"weight\":{\"key\":\"weight\",\"type\":\"number\",\"defaultValue\":5}}}},\"characters\":{\"a\":{\"id\":\"a\",\"name\":\"A\",\"knowledgeProfiles\":[{\"domain\":\"check\",\"accuracy\":0.9,\"tolerance\":0.05}]}},\"beliefs\":[{\"character\":\"a\",\"entity\":\"box\",\"domain\":\"check\",\"expectations\":{\"weight\":1}}],\"scene\":{\"present\":[\"a\"],\"focus\":\"box\"}}";
            var m2 = VoyageNarrativeSession.CreateModelFromJsonOrRegion(premiseJson, new VoyageNarrativeContext { Seed = 8 }, out var b2);
            Assert.IsNotNull(b2);
            Assert.AreEqual("custom premise", b2.Title);
            Assert.IsNotEmpty(m2.Nodes);

            var m3 = VoyageNarrativeSession.CreateModelFromJsonOrRegion(null, new VoyageNarrativeContext { Seed = 8 }, out var b3);
            Assert.IsNotNull(b3);
            Assert.IsTrue(b3.Title.Contains("Seed 8"));
            Assert.IsNotEmpty(m3.Nodes);
        }

        [Test]
        public void DialogueRunner_BeginNarrative_PlaysToEndingAndSyncsFlags()
        {
            var flags = new HashSet<string>();
            var synced = new List<string>();
            var story = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext { Seed = 8 }, out _);
            var runtime = new VoyageNarrativeRuntime(story.Model, flags, f =>
            {
                flags.Add(f);
                synced.Add(f);
            });
            var runner = new DialogueRunner(flags.Contains, f => flags.Add(f), _ => { }, s => s);

            Assert.IsTrue(runner.BeginNarrative(runtime, "案内ドローン"));
            Assert.IsTrue(runner.IsNarrativeDynamic);

            int guard = 0;
            while (!runner.Finished && guard++ < 64)
            {
                if (runner.AtChoices || runner.ChoicesFollowLine)
                {
                    if (runner.ChoiceCount > 0)
                    {
                        runner.Choose(0);
                        continue;
                    }
                }
                runner.Advance();
            }

            Assert.IsTrue(runner.Finished);
            Assert.IsTrue(synced.Contains("hazard_cleared_route_hazard"));
            Assert.IsTrue(synced.Contains("inquiry_recorded_field_site"));
        }

        [Test]
        public void GuideDialogueJson_TriggersNarrativeSurveyAction()
        {
            var file = DialogueRunner.Load("guide");
            Assert.IsNotNull(file, "Resources/Voyage/Dialogue/guide.json should load in EditMode");

            var flags = new HashSet<string>();
            string triggeredAction = null;
            DialogueRunner runner = null;
            runner = new DialogueRunner(
                flags.Contains,
                f => flags.Add(f),
                action =>
                {
                    triggeredAction = action;
                    if (action == "narrative:survey")
                    {
                        var story = VoyageNarrativeSession.GenerateStoryFromRegion(new VoyageNarrativeContext { Seed = 8 }, out _);
                        runner.BeginNarrative(new VoyageNarrativeRuntime(story.Model, flags, f => flags.Add(f)), "案内ドローン");
                    }
                },
                s => s);

            Assert.IsTrue(runner.Begin(file, "案内ドローン"));
            int guard = 0;
            while (!runner.Finished && !runner.AtChoices && guard++ < 16)
            {
                runner.Advance();
            }

            Assert.IsTrue(runner.AtChoices);
            int surveyIdx = -1;
            for (int i = 0; i < runner.ChoiceCount; i++)
            {
                if (runner.Choices[i].action == "narrative:survey")
                {
                    surveyIdx = i;
                    break;
                }
            }
            Assert.GreaterOrEqual(surveyIdx, 0, "guide.json menu should expose narrative:survey");

            runner.Choose(surveyIdx);
            Assert.AreEqual("narrative:survey", triggeredAction);
            Assert.IsTrue(runner.IsNarrativeDynamic);
            Assert.IsFalse(string.IsNullOrEmpty(runner.Line));
        }

        private static string CollectAllText(VoyageNarrativeRuntime runtime)
        {
            var parts = new List<string>();
            int guard = 0;
            while (!runtime.Finished && guard++ < 64)
            {
                if (!string.IsNullOrEmpty(runtime.Line)) parts.Add(runtime.Line);
                if (runtime.AtChoices || runtime.ChoicesFollowLine)
                {
                    if (runtime.ChoiceCount > 0)
                    {
                        runtime.Choose(0);
                        continue;
                    }
                }
                runtime.Advance();
            }
            return string.Join("\n", parts);
        }
    }
}
