#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using NarrativeGen;
using NarrativeGen.Runtime;
using Vastcore.RegionMap;

namespace Vastcore.Voyage
{
    /// <summary>VastCore 側の現在地・発見状況・進行フラグを NarrativeGen へ渡すためのスナップショット。</summary>
    public sealed class VoyageNarrativeContext
    {
        public int Seed { get; set; }
        public RegionData? Region { get; set; }
        public IReadOnlyCollection<int>? DiscoveredSiteIds { get; set; }
        public IReadOnlyCollection<string>? Flags { get; set; }
    }

    /// <summary>
    /// VastCore の地形・探索状態から動的ストーリー前提（StoryPremise）を組み立て、
    /// NarrativeGen の ScreenFrameBuilder を VoyageDialogue / VoyageFlow へ直結する純 C# 9.0 橋渡し。
    /// 作者が Resources/Voyage/Narrative/*.json にモデルや前提を置いた場合はそちらを優先できる入口を持つ。
    /// </summary>
    public static class VoyageNarrativeSession
    {
        public static GeneratedStory GenerateStoryFromRegion(VoyageNarrativeContext context, out StoryPremise premise)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            premise = BuildRegionPremise(context);
            return PremiseStoryGenerator.GenerateStory(premise);
        }

        public static NarrativeGen.NarrativeModel CreateModelFromJsonOrRegion(
            string? optionalJson,
            VoyageNarrativeContext context,
            out StoryPremise? builtPremise)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            if (!string.IsNullOrEmpty(optionalJson))
            {
                var trimmed = optionalJson!.Trim();
                if (trimmed.Contains("\"modelType\""))
                {
                    builtPremise = null;
                    return Engine.LoadModel(trimmed);
                }
                if (trimmed.Contains("\"entities\"") && trimmed.Contains("\"beliefs\""))
                {
                    builtPremise = PremiseStoryGenerator.FromJson(trimmed);
                    return PremiseStoryGenerator.GenerateStory(builtPremise).Model;
                }
            }

            var generated = GenerateStoryFromRegion(context, out var regionPremise);
            builtPremise = regionPremise;
            return generated.Model;
        }

        public static StoryPremise BuildRegionPremise(VoyageNarrativeContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            var region = context.Region ?? RegionGenerator.Generate(new RegionSpec
            {
                Seed = context.Seed,
                Resolution = 256,
                ErosionIterations = 24,
                SiteCount = 12
            });
            var discovered = context.DiscoveredSiteIds != null
                ? new HashSet<int>(context.DiscoveredSiteIds)
                : new HashSet<int>();
            var flags = context.Flags != null
                ? new HashSet<string>(context.Flags, StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);

            var rankedSites = region.Sites
                .OrderByDescending(s => s.Score)
                .ToList();
            var primary = rankedSites.Count > 0 ? rankedSites[0] : null;
            var secondary = rankedSites.Count > 1 ? rankedSites[1] : primary;

            int CellFor(RegionSite? s) => s != null ? region.CellFromMap(s.MapX, s.MapY) : region.CellFromMap(50f, 50f);
            var c1 = CellFor(primary);
            var c2 = CellFor(secondary);

            double alt1 = Math.Max(40.0, Math.Round(primary != null ? primary.HeightMeters : Math.Max(10f, region.Height[c1]), 1));
            double moistPct = Math.Round(region.Moisture[c1] * 100.0, 1);
            double temp2 = Math.Round(region.Temperature[c2], 1);
            double windLoad = Math.Max(40.0, Math.Round(Math.Abs(alt1) * 0.14 + (100.0 - moistPct) * 0.35, 1));
            double alt2 = Math.Max(40.0, Math.Round(secondary != null ? secondary.HeightMeters : Math.Max(15f, region.Height[c2]), 1));

            string place1 = primary != null ? region.PlaceNameAtMap(primary.MapX, primary.MapY) : "全域航路";
            string kind1 = primary != null ? RegionSiteKinds.Label(primary.Kind) : "観測目標";
            string name1 = primary != null && !string.IsNullOrEmpty(primary.Name) ? primary.Name : "初動目標";
            string name2 = secondary != null && !string.IsNullOrEmpty(secondary.Name) ? secondary.Name : name1;
            string biomeName = primary != null ? primary.Biome.ToString() : region.Biome[c1].ToString();

            bool firstDiscovered = primary != null && discovered.Contains(primary.Id);
            bool anyDiscovered = discovered.Count > 0;
            bool buggyReady = flags.Contains("buggy_next");

            return new StoryPremise
            {
                Title = $"地域 Seed {context.Seed} 観測記録: {name1}／{name2}",
                Environment = new Dictionary<string, object>
                {
                    ["region_seed"] = (double)context.Seed,
                    ["place_name"] = place1,
                    ["biome_name"] = biomeName,
                    ["moisture"] = Math.Round(region.Moisture[c1], 3),
                    ["discovered_count"] = (double)discovered.Count,
                    ["site_discovered"] = firstDiscovered,
                    ["any_discovered"] = anyDiscovered,
                    ["buggy_next"] = buggyReady,
                },
                ParaphraseLexicon = new Dictionary<string, List<ParaphraseVariant>>
                {
                    ["surface_tone"] = new List<ParaphraseVariant>
                    {
                        new() { Text = "雲海の割れ目から乾いた尾根筋が覗いている", Match = new Dictionary<string, object> { ["biome_name"] = "Desert" }, Weight = 2 },
                        new() { Text = "湿地帯の低い霧が計器の端を濡らしている", Match = new Dictionary<string, object> { ["biome_name"] = "Rainforest" }, Weight = 2 },
                        new() { Text = "蒼い稜線の向こうに未踏査の影が伸びている" }
                    },
                    ["survey_posture"] = new List<ParaphraseVariant>
                    {
                        new() { Text = "未発見の地点へ向けて降下針路を詰める段階だ", Match = new Dictionary<string, object> { ["any_discovered"] = false }, Weight = 2 },
                        new() { Text = "既に確認した地点と次の構造物を照合する段階だ", Match = new Dictionary<string, object> { ["any_discovered"] = true }, Weight = 2 },
                        new() { Text = "周囲の観測記録を艦橋で整理する段階だ" }
                    },
                    ["route_condition"] = new List<ParaphraseVariant>
                    {
                        new() { Text = "強い下降気流と横風が渓谷口で渦を巻いている" },
                        new() { Text = "視界は開けているが稜線沿いに乱気流が残っている" }
                    }
                },
                ConversationTemplates = new List<ConversationTemplate>
                {
                    new()
                    {
                        Id = "voyage_discovered_brief",
                        Trigger = new TemplateTrigger
                        {
                            SessionConditions = new List<Condition>
                            {
                                new VariableCondition { Type = "variable", Key = "discovered_count", Op = ">=", Value = 1.0 }
                            }
                        },
                        Text = "記録補足: すでに {discovered_count} か所の地点を踏査済み。次の対象 [site_secondary~] との比較が効く。",
                        InsertContext = "append",
                        Priority = 75,
                        MaxUses = 1
                    },
                    new()
                    {
                        Id = "voyage_buggy_ready_note",
                        Trigger = new TemplateTrigger
                        {
                            SessionConditions = new List<Condition>
                            {
                                new FlagCondition { Type = "flag", Key = "buggy_next", Value = true },
                                new VariableCondition { Type = "variable", Key = "現在段階", Op = "==", Value = "route_hazard" }
                            }
                        },
                        Text = "格納庫連絡: バギー積載の準備が整っている。{@route_condition}。",
                        InsertContext = "append",
                        Priority = 70,
                        MaxUses = 1
                    },
                    new()
                    {
                        Id = "voyage_hazard_cleared_note",
                        Trigger = new TemplateTrigger
                        {
                            SessionConditions = new List<Condition>
                            {
                                new FlagCondition { Type = "flag", Key = "hazard_cleared_route_hazard", Value = true },
                                new VariableCondition { Type = "variable", Key = "現在段階", Op = "==", Value = "field_site" }
                            }
                        },
                        Text = "接近報告: {@survey_posture}。[corridor_wind~] を抜けた余力で [site_secondary~] を調べる。",
                        InsertContext = "append",
                        Priority = 80,
                        MaxUses = 1
                    }
                },
                Entities = new Dictionary<string, Entity>
                {
                    ["site_primary"] = new()
                    {
                        Id = "site_primary",
                        Name = name1,
                        Description = $"{place1} に観測された{kind1}。現在状態: {(firstDiscovered ? "確認済み" : "未確認")}。",
                        Properties = new Dictionary<string, PropertyDef>
                        {
                            ["elevation"] = new() { Key = "elevation", Type = "number", DefaultValue = alt1 }
                        }
                    },
                    ["corridor_wind"] = new()
                    {
                        Id = "corridor_wind",
                        Name = $"{place1}の接近気流",
                        Description = "降下航路上の風圧と地形起伏の観測対象",
                        Properties = new Dictionary<string, PropertyDef>
                        {
                            ["wind_load"] = new() { Key = "wind_load", Type = "number", DefaultValue = windLoad }
                        }
                    },
                    ["site_secondary"] = new()
                    {
                        Id = "site_secondary",
                        Name = name2,
                        Description = $"地上温度 {temp2} ℃ の環境下に立つ調査対象。",
                        Properties = new Dictionary<string, PropertyDef>
                        {
                            ["site_elevation"] = new() { Key = "site_elevation", Type = "number", DefaultValue = alt2 }
                        }
                    }
                },
                Characters = new Dictionary<string, NarrativeCharacter>
                {
                    ["guide_drone"] = new()
                    {
                        Id = "guide_drone",
                        Name = "案内ドローン",
                        Profiles = new List<NarrativeKnowledgeProfile>
                        {
                            new() { Domain = "telemetry", Accuracy = 0.88, Tolerance = 0.14 }
                        }
                    },
                    ["field_scout"] = new()
                    {
                        Id = "field_scout",
                        Name = "観測補助ユニット",
                        Profiles = new List<NarrativeKnowledgeProfile>
                        {
                            new() { Domain = "telemetry", Accuracy = 0.62, Tolerance = 0.28 }
                        }
                    }
                },
                Beliefs = new List<PremiseBelief>
                {
                    new() { Character = "guide_drone", Entity = "site_primary", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["elevation"] = Math.Round(alt1 * 0.45, 1) } },
                    new() { Character = "field_scout", Entity = "site_primary", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["elevation"] = Math.Round(alt1 * 0.85, 1) } },
                    new() { Character = "guide_drone", Entity = "corridor_wind", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["wind_load"] = Math.Round(windLoad * 0.45, 1) } },
                    new() { Character = "field_scout", Entity = "corridor_wind", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["wind_load"] = Math.Round(windLoad * 0.85, 1) } },
                    new() { Character = "guide_drone", Entity = "site_secondary", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["site_elevation"] = Math.Round(alt2 * 0.45, 1) } },
                    new() { Character = "field_scout", Entity = "site_secondary", Domain = "telemetry", Expectations = new Dictionary<string, double> { ["site_elevation"] = Math.Round(alt2 * 0.85, 1) } },
                },
                Scene = new PremiseScene
                {
                    Place = "飛空艇・艦橋",
                    Speaker = "案内ドローン",
                    Archetype = "anomaly",
                    Present = new List<string> { "guide_drone", "field_scout" },
                    Focus = "site_primary"
                },
                Stages = new List<PremiseStage>
                {
                    new()
                    {
                        Id = "ship_bridge",
                        Place = "飛空艇・艦橋",
                        Speaker = "案内ドローン",
                        Archetype = "anomaly",
                        Present = new List<string> { "guide_drone", "field_scout" },
                        Focus = "site_primary",
                        ContinueOn = new List<string> { "verified" },
                        TransitionText = "{@surface_tone}。接近気流の観測へ切り替えます。"
                    },
                    new()
                    {
                        Id = "route_hazard",
                        Place = place1,
                        Speaker = "案内ドローン",
                        Archetype = "hazard",
                        Present = new List<string> { "guide_drone", "field_scout" },
                        Focus = "corridor_wind",
                        ContinueOn = new List<string> { "verified", "faded" },
                        TransitionText = "気流観測を終え、現地照合の報告に移ります。"
                    },
                    new()
                    {
                        Id = "field_site",
                        Place = secondary != null ? region.PlaceNameAtMap(secondary.MapX, secondary.MapY) : place1,
                        Speaker = "観測補助ユニット",
                        Archetype = "inquiry",
                        Present = new List<string> { "guide_drone", "field_scout" },
                        Focus = "site_secondary"
                    }
                },
                Wording = new PremiseWording
                {
                    PropertyNames = new Dictionary<string, string>
                    {
                        ["elevation"] = "予測標高",
                        ["wind_load"] = "気流負荷",
                        ["site_elevation"] = "地点標高"
                    }
                },
                Intent = new StoryIntent
                {
                    Include = new List<string> { "verified" },
                    Ending = "verified"
                }
            };
        }
    }

    /// <summary>
    /// NarrativeGen の <see cref="ScreenFrameBuilder"/> を 1 行ずつ進め、
    /// DialogueRunner / VoyageFlow へ台詞・選択肢・フラグ同期を提供するランタイムアダプタ。
    /// </summary>
    public sealed class VoyageNarrativeRuntime
    {
        private readonly ScreenFrameBuilder _builder;
        private readonly Action<string>? _onFlagChanged;
        private readonly Func<string, string>? _substitute;
        private readonly HashSet<string> _syncedFlags = new(StringComparer.Ordinal);
        private readonly List<ScreenFrame> _history = new();
        private readonly List<string> _lines = new();
        private readonly List<ScreenChoice> _choices = new();
        private int _lineIndex;

        public VoyageNarrativeRuntime(
            NarrativeGen.NarrativeModel model,
            IReadOnlyCollection<string>? initialFlags = null,
            Action<string>? onFlagChanged = null,
            Func<string, string>? substitute = null,
            string? speakerFallback = null)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            _onFlagChanged = onFlagChanged;
            _substitute = substitute;
            Speaker = string.IsNullOrEmpty(speakerFallback) ? "案内ドローン" : speakerFallback!;

            if (initialFlags != null)
            {
                model.InitialFlags ??= new Dictionary<string, bool>(StringComparer.Ordinal);
                foreach (var f in initialFlags)
                {
                    if (!string.IsNullOrEmpty(f)) model.InitialFlags[f] = true;
                }
            }

            _builder = new ScreenFrameBuilder(model);
            foreach (var kv in _builder.Session.Flags)
            {
                if (kv.Value) _syncedFlags.Add(kv.Key);
            }
            ApplyFrame(_builder.Current);
        }

        public ScreenFrame CurrentFrame => _builder.Current;
        public Session Session => _builder.Session;
        public IReadOnlyList<ScreenFrame> FramesHistory => _history;
        public string Speaker { get; private set; }
        public string Line { get; private set; } = string.Empty;
        public bool Finished { get; private set; }
        public int ChoiceCount => _choices.Count;
        public bool AtChoices => !Finished && _lineIndex >= _lines.Count && _choices.Count > 0;
        public bool ChoicesFollowLine => !Finished && _choices.Count > 0 && _lineIndex >= _lines.Count - 1;

        public string ChoiceText(int index)
        {
            if (index < 0 || index >= _choices.Count) return string.Empty;
            var text = _choices[index].Text;
            return _substitute != null ? _substitute(text) : text;
        }

        public void Advance()
        {
            if (Finished || AtChoices) return;
            _lineIndex++;
            if (_lineIndex < _lines.Count)
            {
                Line = _lines[_lineIndex];
                return;
            }
            if (_choices.Count == 0) End();
        }

        public void Choose(int index)
        {
            if (Finished || index < 0 || index >= _choices.Count) return;
            var chosen = _choices[index];
            var next = _builder.Choose(chosen.Id);
            SyncNewFlags();
            ApplyFrame(next);
        }

        public void End()
        {
            Finished = true;
            _lines.Clear();
            _choices.Clear();
        }

        private void SyncNewFlags()
        {
            if (_onFlagChanged == null) return;
            foreach (var kv in _builder.Session.Flags)
            {
                if (kv.Value && _syncedFlags.Add(kv.Key))
                {
                    _onFlagChanged(kv.Key);
                }
            }
        }

        private void ApplyFrame(ScreenFrame frame)
        {
            _history.Add(frame);
            if (!string.IsNullOrEmpty(frame.Speaker))
            {
                Speaker = frame.Speaker!;
            }
            _lines.Clear();
            foreach (var para in frame.ParagraphTexts)
            {
                var text = _substitute != null ? _substitute(para) : para;
                if (!string.IsNullOrEmpty(text)) _lines.Add(text);
            }
            if (_lines.Count == 0) _lines.Add(string.Empty);

            _choices.Clear();
            _choices.AddRange(frame.AllChoices);

            _lineIndex = 0;
            Line = _lines[0];
        }
    }
}
