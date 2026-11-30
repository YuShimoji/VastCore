#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using NarrativeGen.Serialization;

namespace NarrativeGen
{
    /// <summary>What one character expects of a thing in a premise.</summary>
    public sealed class PremiseBelief
    {
        [JsonProperty("character")]
        public string Character { get; set; } = string.Empty;

        [JsonProperty("entity")]
        public string Entity { get; set; } = string.Empty;

        [JsonProperty("domain")]
        public string Domain { get; set; } = string.Empty;

        [JsonProperty("expectations")]
        public Dictionary<string, double> Expectations { get; set; } = new();
    }

    /// <summary>Inquiry display metadata inside premise wording.</summary>
    public sealed class PremiseInquiryWording
    {
        [JsonProperty("region")]
        public string Region { get; set; } = string.Empty;

        [JsonProperty("place")]
        public string Place { get; set; } = string.Empty;

        [JsonProperty("goal")]
        public string Goal { get; set; } = string.Empty;
    }

    /// <summary>Author-provided wording overrides for generated scenes and choices.</summary>
    public sealed class PremiseWording
    {
        [JsonProperty("inquiry")]
        public PremiseInquiryWording? Inquiry { get; set; }

        [JsonProperty("propertyNames")]
        public Dictionary<string, string>? PropertyNames { get; set; }

        [JsonProperty("patterns")]
        public Dictionary<string, string>? Patterns { get; set; }
    }

    /// <summary>Author intent for selecting the main unfolding from a premise.</summary>
    public sealed class StoryIntent
    {
        [JsonProperty("include")]
        public List<string>? Include { get; set; }

        [JsonProperty("ending")]
        public string? Ending { get; set; }
    }

    /// <summary>Entity wording overrides extracted or overlaid as an expression layer.</summary>
    public sealed class EntityExpressionOverlay
    {
        [JsonProperty("description")]
        public string? Description { get; set; }
    }

    /// <summary>Author-editable expression layer separated from premise skeleton structure (A1).</summary>
    public sealed class StoryExpressionLayer
    {
        [JsonProperty("wording")]
        public PremiseWording? Wording { get; set; }

        [JsonProperty("stageWording")]
        public Dictionary<string, PremiseWording>? StageWording { get; set; }

        [JsonProperty("paraphraseLexicon")]
        public Dictionary<string, List<ParaphraseVariant>>? ParaphraseLexicon { get; set; }

        [JsonProperty("conversationTemplates")]
        public List<ConversationTemplate>? ConversationTemplates { get; set; }

        [JsonProperty("entityDescriptions")]
        public Dictionary<string, EntityExpressionOverlay>? EntityDescriptions { get; set; }
    }

    /// <summary>Initial single-scene focus and participants.</summary>
    public sealed class PremiseScene
    {
        [JsonProperty("place")]
        public string? Place { get; set; }

        [JsonProperty("speaker")]
        public string? Speaker { get; set; }

        [JsonProperty("archetype")]
        public string? Archetype { get; set; }

        [JsonProperty("present")]
        public List<string> Present { get; set; } = new();

        [JsonProperty("focus")]
        public string Focus { get; set; } = string.Empty;
    }

    /// <summary>One stage in a multi-stage premise world chain.</summary>
    public sealed class PremiseStage
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("place")]
        public string? Place { get; set; }

        [JsonProperty("speaker")]
        public string? Speaker { get; set; }

        [JsonProperty("archetype")]
        public string? Archetype { get; set; }

        [JsonProperty("present")]
        public List<string> Present { get; set; } = new();

        [JsonProperty("focus")]
        public string Focus { get; set; } = string.Empty;

        [JsonProperty("intent")]
        public StoryIntent? Intent { get; set; }

        [JsonProperty("wording")]
        public PremiseWording? Wording { get; set; }

        [JsonProperty("environment")]
        public Dictionary<string, object>? Environment { get; set; }

        [JsonProperty("continueOn")]
        public List<string>? ContinueOn { get; set; }

        [JsonProperty("transitionText")]
        public string? TransitionText { get; set; }
    }

    /// <summary>Input premise specification matching engine-ts <c>StoryPremise</c>.</summary>
    public sealed class StoryPremise
    {
        [JsonProperty("title")]
        public string? Title { get; set; }

        [JsonProperty("entities")]
        public Dictionary<string, Entity> Entities { get; set; } = new();

        [JsonProperty("characters")]
        public Dictionary<string, NarrativeCharacter> Characters { get; set; } = new();

        [JsonProperty("beliefs")]
        public List<PremiseBelief> Beliefs { get; set; } = new();

        [JsonProperty("scene")]
        public PremiseScene Scene { get; set; } = new();

        [JsonProperty("intent")]
        public StoryIntent? Intent { get; set; }

        [JsonProperty("wording")]
        public PremiseWording? Wording { get; set; }

        [JsonProperty("environment")]
        public Dictionary<string, object>? Environment { get; set; }

        [JsonProperty("paraphraseLexicon")]
        public Dictionary<string, List<ParaphraseVariant>>? ParaphraseLexicon { get; set; }

        [JsonProperty("conversationTemplates")]
        public List<ConversationTemplate>? ConversationTemplates { get; set; }

        [JsonProperty("stages")]
        public List<PremiseStage>? Stages { get; set; }
    }

    /// <summary>Generation options matching TS <c>GenerateStoryOptions</c>.</summary>
    public sealed class GenerateStoryOptions
    {
        public int? Seed { get; set; }
        public int Alternatives { get; set; } = 2;
        public double MinProbability { get; set; } = 0.1;
        public int MaxStates { get; set; } = 200000;
    }

    /// <summary>One engine perception judgment for a character and entity.</summary>
    public sealed class PerceptionFact
    {
        public string Character { get; set; } = string.Empty;
        public string Entity { get; set; } = string.Empty;
        public string Domain { get; set; } = string.Empty;
        public string ProfileMatch { get; set; } = "none";
        public double Accuracy { get; set; }
        public double Tolerance { get; set; }
        public string Property { get; set; } = string.Empty;
        public double Expected { get; set; }
        public double Actual { get; set; }
        public double RangeMin { get; set; }
        public double RangeMax { get; set; }
        public double Deviation { get; set; }
        public bool Noticed { get; set; }
        public int Severity { get; set; }
        public List<string>? HeardFrom { get; set; }
        public double? OwnExpected { get; set; }
        public double? OwnTolerance { get; set; }
    }

    /// <summary>Probability share of an ending across all unfoldings.</summary>
    public sealed class EndingShare
    {
        public string Ending { get; set; } = string.Empty;
        public double Probability { get; set; }
    }

    /// <summary>One possible or chosen action in a premise state.</summary>
    public sealed class StoryAction
    {
        public string Key { get; set; } = string.Empty;
        public string Kind { get; set; } = string.Empty;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public string? Archetype { get; set; }
        public string Actor { get; set; } = string.Empty;
        public string? Target { get; set; }
        public string? Result { get; set; }
        public double Weight { get; set; }
        public double Probability { get; set; }
        public PerceptionFact? Perception { get; set; }
        public string? EventId { get; set; }
    }

    /// <summary>One step on the selected main line.</summary>
    public sealed class StoryStep
    {
        public string From { get; set; } = string.Empty;
        public string To { get; set; } = string.Empty;
        public StoryAction Action { get; set; } = new();
        public List<StoryAction> Options { get; set; } = new();
    }

    /// <summary>Per-node derivation metadata.</summary>
    public sealed class SceneDerivation
    {
        public List<StoryAction> Options { get; set; } = new();
        public Dictionary<string, string> Choices { get; set; } = new();
        public string? Main { get; set; }
        public string? Ending { get; set; }
    }

    /// <summary>Derivation record explaining why the generated story was constructed.</summary>
    public sealed class StoryDerivation
    {
        public string Title { get; set; } = string.Empty;
        public string Focus { get; set; } = string.Empty;
        public List<PerceptionFact> Perceptions { get; set; } = new();
        public List<StoryStep> MainLine { get; set; } = new();
        public Dictionary<string, SceneDerivation> Scenes { get; set; } = new();
        public string Ending { get; set; } = string.Empty;
        public double MainLineProbability { get; set; }
        public StoryIntent? Intent { get; set; }
        public double IntentShare { get; set; }
        public List<EndingShare> Endings { get; set; } = new();
        public int StatesExplored { get; set; }
        public bool Truncated { get; set; }
        public int NodeCount { get; set; }
        public List<string> Warnings { get; set; } = new();
    }

    /// <summary>Generated <see cref="NarrativeModel"/> paired with its <see cref="StoryDerivation"/>.</summary>
    public sealed class GeneratedStory
    {
        public NarrativeModel Model { get; set; } = new();
        public StoryDerivation Derivation { get; set; } = new();
    }

    /// <summary>
    /// Deterministic premise-driven story generator (SP-PREMISE-001) with full TS parity.
    /// </summary>
    public static class PremiseStoryGenerator
    {
        private static readonly string[] Beats =
        {
            "noticed", "missed", "heard", "shared", "disagreement", "letGo",
            "verified", "asked", "realized", "dissolved", "confirmed", "unmoved"
        };

        private static readonly Dictionary<string, string> DefaultPatterns = new(StringComparer.Ordinal)
        {
            ["start"] = "[{focus}]がある。{present}がいる。",
            ["lookNoticed"] = "{actor}は[{focus}]を見る。{property}は[{noticeEvent}.expected_value]のはずだと思っていた。実際は[{noticeEvent}.actual_value]。{actor}は違和感を覚える。",
            ["lookMissed"] = "{actor}は[{focus}]を見る。{property}は{expected}のはずだと思っていて、実際の[{focus}.{propertyKey}]はその見込みの幅に収まる。{actor}は何も気に留めない。",
            ["tellHeard"] = "{actor}は{target}に、[{focus}]の{property}が思っていたのと違うと話す。{target}はまだそれを見ていない。",
            ["tellShared"] = "{actor}は{target}に、[{focus}]の{property}が思っていたのと違うと話す。{target}も同じ違和感を覚えていた。二人に共通の話題ができる。",
            ["tellDisagreement"] = "{actor}は{target}に、[{focus}]の{property}が思っていたのと違うと話す。{target}は自分で見て何も気に留めなかった。二人の見方は食い違う。",
            ["ask"] = "{actor}は{target}に、[{focus}]のどこが気になるのかを尋ねる。{target}は、{property}が思っていたのと違うと答える。",
            ["relookRealized"] = "{actor}は{heardFrom}の話を踏まえて、[{focus}]をもう一度見る。{property}は[{noticeEvent}.expected_value]のはず。実際は[{noticeEvent}.actual_value]。今度は{actor}も違和感を覚える。",
            ["relookDissolved"] = "{actor}は{heardFrom}の話を踏まえて、[{focus}]をもう一度見る。実際の[{focus}.{propertyKey}]は、改めた見込みの幅に収まる。{actor}の違和感は消える。",
            ["relookConfirmed"] = "{actor}は{heardFrom}の話を踏まえて、[{focus}]をもう一度見る。{property}は[{noticeEvent}.expected_value]のはず。実際は[{noticeEvent}.actual_value]。{actor}の違和感は残る。",
            ["relookUnmoved"] = "{actor}は{heardFrom}の話を踏まえて、[{focus}]をもう一度見る。実際の[{focus}.{propertyKey}]は、やはり見込みの幅に収まる。{actor}は何も気に留めない。",
            ["verify"] = "{actor}は[{focus}]の{property}を確かめる。[{focus}.{propertyKey}]。見込みの{expected}とは違っていた。",
            ["letGo"] = "{actor}は違和感をそのままにする。",
            ["endVerified"] = "違和感は確かめられ、事実として残った。",
            ["endFaded"] = "違和感は誰にも確かめられないまま流れた。",
            ["endNothing"] = "誰も違和感を覚えなかった。この前提からは出来事が起きない。",
            ["choiceLook"] = "{actor}が見る",
            ["choiceTell"] = "{actor}が{target}に話す",
            ["choiceAsk"] = "{actor}が{target}に尋ねる",
            ["choiceRelook"] = "{actor}が見直す",
            ["choiceVerify"] = "{actor}が確かめる",
            ["choiceLetGo"] = "{actor}がそのままにする",
        };

        private static readonly Dictionary<string, Dictionary<string, string>> ArchetypePatterns = new(StringComparer.Ordinal)
        {
            ["hazard"] = new(StringComparer.Ordinal)
            {
                ["start"] = "前方には[{focus}]という障害がある。{present}が状況を見ている。",
                ["lookNoticed"] = "{actor}は[{focus}]の危険を読む。{property}は[{noticeEvent}.expected_value]のはずだったが実際は[{noticeEvent}.actual_value]。警戒が必要になる。",
                ["lookMissed"] = "{actor}は[{focus}]を見るが、{property}は{expected}の見込みと大差なく([{focus}.{propertyKey}])、通り抜けられそうだと見る。",
                ["tellHeard"] = "{actor}は{target}に、[{focus}]の{property}が危険域にあると伝える。{target}はまだ見ていない。",
                ["tellShared"] = "{actor}は{target}に[{focus}]の危険を伝え、{target}も同じ懸念を抱いていたと分かる。",
                ["tellDisagreement"] = "{actor}は{target}に危険を伝えるが、{target}は安全範囲だと見ており判断が割れる。",
                ["ask"] = "{actor}は{target}に[{focus}]をどう抜けるか見立てを聞く。{target}は{property}の異常を挙げる。",
                ["relookRealized"] = "{actor}は{heardFrom}の警戒を踏まえて[{focus}]を見直す。実際は[{noticeEvent}.actual_value]で危険だと分かる。",
                ["relookDissolved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直す。実際の[{focus}.{propertyKey}]は許容範囲に収まり警戒が解ける。",
                ["relookConfirmed"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直す。やはり実際は[{noticeEvent}.actual_value]で危険が残る。",
                ["relookUnmoved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直すが、[{focus}.{propertyKey}]は許容範囲に見える。",
                ["verify"] = "{actor}は[{focus}]の{property}([{focus}.{propertyKey}])に合わせて対策を講じ、安全な通過路を開く。",
                ["letGo"] = "{actor}は[{focus}]への強行を避け、安全な迂回路を選ぶ。",
                ["endVerified"] = "危険に対策を講じて突破した。",
                ["endFaded"] = "強行を避けて迂回を選んだ。",
                ["endNothing"] = "障害は予期通りで、そのまま通過できた。",
                ["choiceLook"] = "{actor}が状況を読む",
                ["choiceTell"] = "{actor}が{target}に警戒を伝える",
                ["choiceAsk"] = "{actor}が{target}に見立てを聞く",
                ["choiceRelook"] = "{actor}が進路を見直す",
                ["choiceVerify"] = "{actor}が対策して突破する",
                ["choiceLetGo"] = "{actor}が迂回を選ぶ",
            },
            ["exchange"] = new(StringComparer.Ordinal)
            {
                ["start"] = "[{focus}]を前に、{present}が条件の交渉を始める。",
                ["lookNoticed"] = "{actor}は[{focus}]の提示値を見る。{property}は[{noticeEvent}.expected_value]と見込んでいたが実際は[{noticeEvent}.actual_value]。折り合いが必要になる。",
                ["lookMissed"] = "{actor}は[{focus}]を見る。{property}は{expected}の見込みに沿う([{focus}.{propertyKey}])ため差し支えないと見る。",
                ["tellHeard"] = "{actor}は{target}に、[{focus}]の{property}が相場や条件と違うと伝える。{target}はまだ検めていない。",
                ["tellShared"] = "{actor}は{target}に評価の食い違いを話し、{target}も同じ点を見ていたと確かめる。",
                ["tellDisagreement"] = "{actor}は{target}に条件の違和感を話すが、{target}は妥当だと見て折り合わない。",
                ["ask"] = "{actor}は{target}に、[{focus}]のどの条件が釣り合わないのか尋ねる。{target}は{property}を挙げる。",
                ["relookRealized"] = "{actor}は{heardFrom}の指摘を踏まえて[{focus}]を見直す。実際は[{noticeEvent}.actual_value]で再交渉が必要だと気付く。",
                ["relookDissolved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直す。[{focus}.{propertyKey}]は折り合える範囲に収まる。",
                ["relookConfirmed"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直す。やはり実際は[{noticeEvent}.actual_value]で再調整が要る。",
                ["relookUnmoved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を見直すが、[{focus}.{propertyKey}]は予定通りと見る。",
                ["verify"] = "{actor}は[{focus}]の{property}([{focus}.{propertyKey}])を踏まえて条件を詰め、取り決めに合意する。",
                ["letGo"] = "{actor}はこの条件では折り合えないと判断し、取引を見送る。",
                ["endVerified"] = "条件の摺り合わせが成立した。",
                ["endFaded"] = "今回は取り決めを見送って離れた。",
                ["endNothing"] = "条件の食い違いはなく、交渉は発生しなかった。",
                ["choiceLook"] = "{actor}が条件を見極める",
                ["choiceTell"] = "{actor}が{target}に評価を共有する",
                ["choiceAsk"] = "{actor}が{target}に見立てを尋ねる",
                ["choiceRelook"] = "{actor}が条件を見直す",
                ["choiceVerify"] = "{actor}が条件を詰めて合意する",
                ["choiceLetGo"] = "{actor}が取引を見送る",
            },
            ["inquiry"] = new(StringComparer.Ordinal)
            {
                ["start"] = "[{focus}]をめぐり、{present}が聞き込みと照合を行う。",
                ["lookNoticed"] = "{actor}は[{focus}]の証言と現場を比べる。{property}は[{noticeEvent}.expected_value]のはずが実際は[{noticeEvent}.actual_value]。矛盾が見つかる。",
                ["lookMissed"] = "{actor}は[{focus}]を見る。{property}は{expected}という説明通りに([{focus}.{propertyKey}])見える。",
                ["tellHeard"] = "{actor}は{target}に、[{focus}]の{property}で話が合わない点を伝える。{target}はまだ聞いていない。",
                ["tellShared"] = "{actor}は{target}に矛盾を伝え、{target}も別の証言から同じ違和感を掴んでいたと分かる。",
                ["tellDisagreement"] = "{actor}は{target}に矛盾を話すが、{target}は裏が取れていると見て意見が割れる。",
                ["ask"] = "{actor}は{target}に、[{focus}]の証言のどこに食違いがあるか詳しく尋ねる。{target}は{property}を指摘する。",
                ["relookRealized"] = "{actor}は{heardFrom}の証言を踏まえて[{focus}]を見直す。実際は[{noticeEvent}.actual_value]で食違いがはっきりする。",
                ["relookDissolved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を照合し直す。[{focus}.{propertyKey}]は説明と一致し疑問が晴れる。",
                ["relookConfirmed"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を照合し直す。やはり[{noticeEvent}.actual_value]の食違いが残る。",
                ["relookUnmoved"] = "{actor}は{heardFrom}の話を踏まえて[{focus}]を照合し直すが、[{focus}.{propertyKey}]に不審な点を見いだせない。",
                ["verify"] = "{actor}は[{focus}]の{property}([{focus}.{propertyKey}])の裏付けを取り、見込みの{expected}との差を記録する。",
                ["letGo"] = "{actor}はこれ以上の追及を控え、聞き込みを切り上げる。",
                ["endVerified"] = "裏付けが取れ、記録として残った。",
                ["endFaded"] = "裏付けを取れないまま聞き込みを終えた。",
                ["endNothing"] = "証言に食違いはなく、それ以上の調査は不要だった。",
                ["choiceLook"] = "{actor}が証言の手掛かりを見る",
                ["choiceTell"] = "{actor}が{target}に食違いを伝える",
                ["choiceAsk"] = "{actor}が{target}に詳しく尋ねる",
                ["choiceRelook"] = "{actor}が証言を照らし合わせる",
                ["choiceVerify"] = "{actor}が裏付けを記録する",
                ["choiceLetGo"] = "{actor}が聞き込みを切り上げる",
            },
        };

        private static string[] StageOutcomeFlags(string archetype, string stageKey) => archetype switch
        {
            "hazard" => new[] { $"hazard_cleared_{stageKey}", $"hazard_detoured_{stageKey}" },
            "exchange" => new[] { $"deal_settled_{stageKey}", $"deal_declined_{stageKey}" },
            "inquiry" => new[] { $"inquiry_recorded_{stageKey}" },
            _ => Array.Empty<string>(),
        };

        private static T DeepClone<T>(T value)
        {
            var settings = JsonSettings.Create();
            return JsonConvert.DeserializeObject<T>(JsonConvert.SerializeObject(value, settings), settings)!;
        }

        /// <summary>Extracts authored expression layer (wording, lexicon, templates, entity descriptions) from a model.</summary>
        public static StoryExpressionLayer ExtractExpressionLayer(NarrativeModel model, StoryPremise? premise = null)
        {
            if (model == null) throw new ArgumentNullException(nameof(model));
            var layer = new StoryExpressionLayer();
            if (premise?.Wording != null) layer.Wording = DeepClone(premise.Wording);
            if (premise?.Stages != null)
            {
                var sw = new Dictionary<string, PremiseWording>(StringComparer.Ordinal);
                foreach (var st in premise.Stages)
                {
                    if (st.Wording != null) sw[st.Id] = DeepClone(st.Wording);
                }
                if (sw.Count > 0) layer.StageWording = sw;
            }
            if (model.ParaphraseLexicon != null && model.ParaphraseLexicon.Count > 0)
                layer.ParaphraseLexicon = DeepClone(model.ParaphraseLexicon);
            else if (premise?.ParaphraseLexicon != null && premise.ParaphraseLexicon.Count > 0)
                layer.ParaphraseLexicon = new Dictionary<string, List<ParaphraseVariant>>();

            if (model.ConversationTemplates != null && model.ConversationTemplates.Count > 0)
                layer.ConversationTemplates = DeepClone(model.ConversationTemplates);
            else if (premise?.ConversationTemplates != null && premise.ConversationTemplates.Count > 0)
                layer.ConversationTemplates = new List<ConversationTemplate>();

            if (model.Entities != null)
            {
                var descs = new Dictionary<string, EntityExpressionOverlay>(StringComparer.Ordinal);
                foreach (var kv in model.Entities)
                {
                    if (kv.Key == "world_env" || kv.Value == null) continue;
                    if (!string.IsNullOrEmpty(kv.Value.Description))
                        descs[kv.Key] = new EntityExpressionOverlay { Description = kv.Value.Description };
                }
                if (descs.Count > 0) layer.EntityDescriptions = descs;
            }
            return layer;
        }

        /// <summary>Overlays an expression layer onto a cloned premise without mutating the source premise.</summary>
        public static StoryPremise ApplyExpressionLayerToPremise(StoryPremise premise, StoryExpressionLayer expression)
        {
            if (premise == null) throw new ArgumentNullException(nameof(premise));
            if (expression == null) throw new ArgumentNullException(nameof(expression));
            var json = JsonConvert.SerializeObject(premise, JsonSettings.Create());
            var next = FromJson(json);
            if (expression.Wording != null) next.Wording = MergeWording(next.Wording, expression.Wording);
            if (next.Stages != null && expression.StageWording != null)
            {
                foreach (var stage in next.Stages)
                {
                    if (expression.StageWording.TryGetValue(stage.Id, out var overlay))
                        stage.Wording = MergeWording(stage.Wording, overlay);
                }
            }
            if (expression.ParaphraseLexicon != null)
            {
                next.ParaphraseLexicon = expression.ParaphraseLexicon.Count > 0
                    ? DeepClone(expression.ParaphraseLexicon)
                    : null;
            }
            if (expression.ConversationTemplates != null)
            {
                next.ConversationTemplates = expression.ConversationTemplates.Count > 0
                    ? DeepClone(expression.ConversationTemplates)
                    : null;
            }
            if (expression.EntityDescriptions != null)
            {
                foreach (var kv in expression.EntityDescriptions)
                {
                    if (next.Entities.TryGetValue(kv.Key, out var ent) && kv.Value.Description != null)
                        ent.Description = kv.Value.Description;
                }
            }
            return next;
        }

        /// <summary>Regenerates the skeleton graph from updated premises while keeping human-authored expression data.</summary>
        public static GeneratedStory RegenerateWithExpression(
            StoryPremise premise,
            NarrativeModel existingModel,
            GenerateStoryOptions? options = null)
        {
            var layer = ExtractExpressionLayer(existingModel, premise);
            var merged = ApplyExpressionLayerToPremise(premise, layer);
            return GenerateStory(merged, options);
        }

        private static readonly Regex s_Fill = new(@"\{(\w+)\}", RegexOptions.Compiled);

        /// <summary>Deserializes a <see cref="StoryPremise"/> JSON string.</summary>
        public static StoryPremise FromJson(string json)
        {
            var settings = JsonSettings.Create();
            settings.MissingMemberHandling = MissingMemberHandling.Ignore;
            var premise = JsonConvert.DeserializeObject<StoryPremise>(json, settings)
                          ?? throw new ArgumentException("Failed to parse StoryPremise JSON");
            NormalizeEnvironmentDict(premise.Environment);
            if (premise.Stages != null)
            {
                foreach (var stage in premise.Stages)
                    NormalizeEnvironmentDict(stage.Environment);
            }
            return premise;
        }

        private static void NormalizeEnvironmentDict(Dictionary<string, object>? dict)
        {
            if (dict == null) return;
            foreach (var key in dict.Keys.ToList())
            {
                if (dict[key] is long l) dict[key] = (double)l;
                else if (dict[key] is int i) dict[key] = (double)i;
                else if (dict[key] is JValue jv) dict[key] = jv.Value ?? string.Empty;
            }
        }

        /// <summary>Generates a deterministic <see cref="NarrativeModel"/> and <see cref="StoryDerivation"/> from premises.</summary>
        public static GeneratedStory GenerateStory(StoryPremise premise, GenerateStoryOptions? options = null)
        {
            if (premise == null) throw new ArgumentNullException(nameof(premise));
            options ??= new GenerateStoryOptions();
            if (premise.Stages == null || premise.Stages.Count == 0)
            {
                return GenerateSingleStage(premise, options, null);
            }

            var stages = premise.Stages;
            var nodes = new Dictionary<string, Node>();
            var scenes = new Dictionary<string, SceneDerivation>();
            var knowledgeRules = new Dictionary<string, KnowledgeRuleData>();
            var characters = new Dictionary<string, NarrativeCharacter>();
            foreach (var kv in premise.Characters)
            {
                characters[kv.Key] = new NarrativeCharacter
                {
                    Id = kv.Value.Id,
                    Name = kv.Value.Name,
                    Profiles = kv.Value.Profiles != null
                        ? kv.Value.Profiles.Select(p => new NarrativeKnowledgeProfile { Domain = p.Domain, Accuracy = p.Accuracy, Tolerance = p.Tolerance }).ToList()
                        : new List<NarrativeKnowledgeProfile>()
                };
            }

            var perceptions = new List<PerceptionFact>();
            var warnings = new List<string>();
            var mainLine = new List<StoryStep>();
            var statesExplored = 0;
            var truncated = false;
            var mainLineProbability = 1.0;
            var stageNodeIds = new List<List<string>>();
            var stageResults = new List<GeneratedStory>();

            var allEnvKeys = new Dictionary<string, object>(StringComparer.Ordinal);
            if (premise.Environment != null)
                foreach (var kv in premise.Environment) allEnvKeys[kv.Key] = kv.Value;
            foreach (var stage in stages)
                if (stage.Environment != null)
                    foreach (var kv in stage.Environment) allEnvKeys[kv.Key] = kv.Value;

            for (int i = 0; i < stages.Count; i++)
            {
                var stage = stages[i];
                var mergedWording = MergeWording(premise.Wording, stage.Wording);
                var stagePremise = new StoryPremise
                {
                    Title = premise.Title,
                    Entities = premise.Entities,
                    Characters = premise.Characters,
                    Beliefs = premise.Beliefs,
                    Scene = new PremiseScene { Archetype = stage.Archetype, Present = stage.Present, Focus = stage.Focus },
                    Intent = stage.Intent ?? (i == stages.Count - 1 ? premise.Intent : null),
                    Wording = mergedWording,
                };
                var res = GenerateSingleStage(stagePremise, options, new StagePrefixOptions(stage.Id, stage.Place, stage.Speaker, stage.Archetype));
                stageResults.Add(res);
                stageNodeIds.Add(res.Model.Nodes.Keys.ToList());
                foreach (var kv in res.Model.Nodes) nodes[kv.Key] = kv.Value;
                foreach (var kv in res.Derivation.Scenes) scenes[kv.Key] = kv.Value;
                if (res.Model.KnowledgeRules != null)
                    foreach (var kv in res.Model.KnowledgeRules) knowledgeRules[kv.Key] = kv.Value;
                if (res.Model.Characters != null)
                {
                    foreach (var kv in res.Model.Characters)
                    {
                        var target = characters[kv.Key];
                        target.Profiles ??= new List<NarrativeKnowledgeProfile>();
                        var seenDomains = new HashSet<string>(target.Profiles.Select(p => p.Domain), StringComparer.Ordinal);
                        if (kv.Value.Profiles != null)
                        {
                            foreach (var kp in kv.Value.Profiles)
                            {
                                if (seenDomains.Add(kp.Domain)) target.Profiles.Add(kp);
                            }
                        }
                    }
                }
                perceptions.AddRange(res.Derivation.Perceptions);
                warnings.AddRange(res.Derivation.Warnings);
                mainLine.AddRange(res.Derivation.MainLine);
                statesExplored += res.Derivation.StatesExplored;
                truncated = truncated || res.Derivation.Truncated;
                mainLineProbability = RoundJs(mainLineProbability * res.Derivation.MainLineProbability, 6);
            }

            for (int i = 0; i < stages.Count - 1; i++)
            {
                var stage = stages[i];
                var nextStage = stages[i + 1];
                var continueOn = new HashSet<string>(stage.ContinueOn ?? new List<string> { "verified", "faded" }, StringComparer.Ordinal);
                var nextStartId = $"{nextStage.Id}__start";
                var goId = $"go_{nextStage.Id}";
                var goText = stage.TransitionText ?? (!string.IsNullOrEmpty(nextStage.Place) ? $"{nextStage.Place}へ向かう" : "次の調査へ進む");
                var effects = new List<Effect>
                {
                    new SetVariableEffect { Type = "setVariable", Key = "現在段階", Value = nextStage.Id }
                };
                if (!string.IsNullOrEmpty(nextStage.Place))
                {
                    effects.Add(new SetVariableEffect { Type = "setVariable", Key = "場所", Value = nextStage.Place! });
                }
                if (nextStage.Environment != null)
                {
                    foreach (var kv in nextStage.Environment)
                    {
                        if (kv.Value is bool b)
                            effects.Add(new SetFlagEffect { Type = "setFlag", Key = kv.Key, Value = b });
                        else
                            effects.Add(new SetVariableEffect { Type = "setVariable", Key = kv.Key, Value = NormalizeEnvValue(kv.Value) });
                    }
                }
                foreach (var nodeId in stageNodeIds[i])
                {
                    var node = nodes[nodeId];
                    var sceneDeriv = scenes[nodeId];
                    if ((node.Choices == null || node.Choices.Count == 0) &&
                        sceneDeriv.Ending != null &&
                        continueOn.Contains(sceneDeriv.Ending))
                    {
                        node.Choices = new List<Choice>
                        {
                            new()
                            {
                                Id = goId,
                                Text = goText,
                                Target = nextStartId,
                                Effects = effects.Count > 0 ? effects : null
                            }
                        };
                        sceneDeriv.Ending = null;
                        sceneDeriv.Choices[$"go:{nextStage.Id}"] = goId;
                    }
                }
            }

            var lastResult = stageResults[stageResults.Count - 1];
            var firstStage = stages[0];
            var initialVars = new Dictionary<string, object>();
            if (premise.Wording?.Inquiry != null)
            {
                initialVars["表示形式"] = "聞き込み";
                initialVars["地域"] = premise.Wording.Inquiry.Region;
                initialVars["依頼名"] = premise.Title ?? firstStage.Focus;
                initialVars["依頼"] = premise.Wording.Inquiry.Goal;
            }
            if (!string.IsNullOrEmpty(firstStage.Place))
            {
                initialVars["場所"] = firstStage.Place!;
            }
            initialVars["現在段階"] = firstStage.Id;

            var initialFlags = new Dictionary<string, bool>();
            foreach (var stage in stages)
            {
                foreach (var fk in StageOutcomeFlags(stage.Archetype ?? "anomaly", stage.Id))
                    initialFlags[fk] = false;
            }

            var model = new NarrativeModel
            {
                ModelType = "adventure-playthrough",
                StartNode = $"{firstStage.Id}__start",
                InitialFlags = initialFlags,
                InitialResources = new Dictionary<string, double>(),
                InitialVariables = initialVars,
                Entities = new Dictionary<string, Entity>(premise.Entities),
                Characters = characters,
                KnowledgeRules = knowledgeRules,
                Nodes = nodes,
                ParaphraseLexicon = premise.ParaphraseLexicon,
                ConversationTemplates = premise.ConversationTemplates,
            };

            var initialEnv = new Dictionary<string, object>(StringComparer.Ordinal);
            if (premise.Environment != null)
                foreach (var kv in premise.Environment) initialEnv[kv.Key] = kv.Value;
            if (firstStage.Environment != null)
                foreach (var kv in firstStage.Environment) initialEnv[kv.Key] = kv.Value;
            ApplyEnvironmentToModel(model, initialEnv, allEnvKeys);

            var reachProb = 1.0;
            var compound = new Dictionary<string, double>(StringComparer.Ordinal)
            {
                ["verified"] = 0.0,
                ["faded"] = 0.0,
                ["nothing"] = 0.0,
            };
            for (int i = 0; i < stages.Count; i++)
            {
                var shareMap = stageResults[i].Derivation.Endings.ToDictionary(e => e.Ending, e => e.Probability, StringComparer.Ordinal);
                if (i < stages.Count - 1)
                {
                    var continueOn = new HashSet<string>(stages[i].ContinueOn ?? new List<string> { "verified", "faded" }, StringComparer.Ordinal);
                    var contProb = 0.0;
                    foreach (var e in new[] { "verified", "faded", "nothing" })
                    {
                        var p = shareMap.TryGetValue(e, out var pv) ? pv : 0.0;
                        if (continueOn.Contains(e)) contProb += p;
                        else compound[e] += reachProb * p;
                    }
                    reachProb *= contProb;
                }
                else
                {
                    foreach (var e in new[] { "verified", "faded", "nothing" })
                    {
                        var p = shareMap.TryGetValue(e, out var pv) ? pv : 0.0;
                        compound[e] += reachProb * p;
                    }
                }
            }
            var compoundEndings = new List<EndingShare>();
            foreach (var e in new[] { "verified", "faded", "nothing" })
            {
                var rounded = RoundJs(compound[e], 4);
                if (rounded > 0) compoundEndings.Add(new EndingShare { Ending = e, Probability = rounded });
            }
            var compoundIntentShare = RoundJs(reachProb * lastResult.Derivation.IntentShare, 4);

            var derivation = new StoryDerivation
            {
                Title = premise.Title ?? firstStage.Focus,
                Focus = firstStage.Focus,
                Perceptions = perceptions,
                MainLine = mainLine,
                Scenes = scenes,
                Ending = lastResult.Derivation.Ending,
                MainLineProbability = mainLineProbability,
                Intent = premise.Intent,
                IntentShare = compoundIntentShare,
                Endings = compoundEndings,
                StatesExplored = statesExplored,
                Truncated = truncated,
                NodeCount = nodes.Count,
                Warnings = warnings,
            };

            return new GeneratedStory { Model = model, Derivation = derivation };
        }

        private static PremiseWording? MergeWording(PremiseWording? parent, PremiseWording? child)
        {
            if (parent == null && child == null) return null;
            var propNames = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parent?.PropertyNames != null) foreach (var kv in parent.PropertyNames) propNames[kv.Key] = kv.Value;
            if (child?.PropertyNames != null) foreach (var kv in child.PropertyNames) propNames[kv.Key] = kv.Value;
            var patterns = new Dictionary<string, string>(StringComparer.Ordinal);
            if (parent?.Patterns != null) foreach (var kv in parent.Patterns) patterns[kv.Key] = kv.Value;
            if (child?.Patterns != null) foreach (var kv in child.Patterns) patterns[kv.Key] = kv.Value;
            return new PremiseWording
            {
                Inquiry = child?.Inquiry ?? parent?.Inquiry,
                PropertyNames = propNames.Count > 0 ? propNames : null,
                Patterns = patterns.Count > 0 ? patterns : null,
            };
        }

        private static object NormalizeEnvValue(object val) =>
            RuntimeNumber.TryRead(val, out var d) ? d : (Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty);

        private static void ApplyEnvironmentToModel(
            NarrativeModel model,
            Dictionary<string, object> initialEnv,
            Dictionary<string, object> allEnvKeys)
        {
            if (initialEnv.Count == 0 && allEnvKeys.Count == 0) return;
            model.InitialFlags ??= new Dictionary<string, bool>();
            model.InitialVariables ??= new Dictionary<string, object>();
            foreach (var kv in initialEnv)
            {
                if (kv.Value is bool b) model.InitialFlags[kv.Key] = b;
                else model.InitialVariables[kv.Key] = NormalizeEnvValue(kv.Value);
            }

            model.Entities ??= new Dictionary<string, Entity>();
            model.Entities.TryGetValue("world_env", out var existingEnv);
            var props = existingEnv?.Properties != null
                ? new Dictionary<string, PropertyDef>(existingEnv.Properties)
                : new Dictionary<string, PropertyDef>();
            foreach (var kv in allEnvKeys)
            {
                var val = initialEnv.TryGetValue(kv.Key, out var initVal) ? initVal : kv.Value;
                var type = val is bool ? "boolean" : (RuntimeNumber.TryRead(val, out _) ? "number" : "string");
                props[kv.Key] = new PropertyDef
                {
                    Key = kv.Key,
                    Type = type,
                    DefaultValue = val is bool b ? b : NormalizeEnvValue(val),
                };
            }
            model.Entities["world_env"] = new Entity
            {
                Id = "world_env",
                Name = existingEnv?.Name ?? "環境",
                Description = existingEnv?.Description ?? string.Empty,
                ParentEntity = existingEnv?.ParentEntity,
                Properties = props,
            };
        }

        private sealed class StagePrefixOptions
        {
            public string StageId { get; }
            public string? Place { get; }
            public string? SpeakerOverride { get; }
            public string? Archetype { get; }
            public StagePrefixOptions(string stageId, string? place, string? speakerOverride, string? archetype = null)
            {
                StageId = stageId;
                Place = place;
                SpeakerOverride = speakerOverride;
                Archetype = archetype;
            }
        }

        private sealed class Participant
        {
            public string Id = string.Empty;
            public string Name = string.Empty;
            public NarrativeCharacter Character = new();
            public PremiseBelief? Belief;
            public NarrativeKnowledgeProfile? Profile;
            public string ProfileMatch = "none";
            public double Accuracy;
        }

        private sealed class View
        {
            public string Key = string.Empty;
            public List<string> Sources = new();
            public string Domain = string.Empty;
            public Dictionary<string, double> Expectations = new();
            public double Tolerance;
            public string EventId = string.Empty;
            public PerceptionFact Fact = new();
        }

        private sealed class SimState
        {
            public Dictionary<string, string> Looked = new();
            public Dictionary<string, List<string>> Sources = new();
            public Dictionary<string, string> LetGo = new();
            public string? VerifiedBy;
            public bool Felt;
        }

        private sealed class WalkResult
        {
            public double ShareVerified;
            public double ShareFaded;
            public double ShareNothing;
            public double Satisfied;
            public double BestProbability;
            public StoryAction? BestAction;
        }

        private static GeneratedStory GenerateSingleStage(
            StoryPremise premise,
            GenerateStoryOptions options,
            StagePrefixOptions? stageOpts)
        {
            var alternatives = options.Alternatives;
            var minProbability = options.MinProbability;
            var maxStates = options.MaxStates;
            var warnings = new List<string>();
            var focus = premise.Scene.Focus;
            var prefix = stageOpts != null ? $"{stageOpts.StageId}__" : string.Empty;
            var domainSeg = stageOpts != null ? $"+{stageOpts.StageId}" : string.Empty;
            var archetype = !string.IsNullOrEmpty(stageOpts?.Archetype)
                ? stageOpts!.Archetype!
                : (!string.IsNullOrEmpty(premise.Scene.Archetype) ? premise.Scene.Archetype! : "anomaly");
            var stageFlagKey = stageOpts?.StageId ?? focus;

            var patterns = new Dictionary<string, string>(DefaultPatterns, StringComparer.Ordinal);
            if (ArchetypePatterns.TryGetValue(archetype, out var archPatterns))
            {
                foreach (var kv in archPatterns) patterns[kv.Key] = kv.Value;
            }
            if (premise.Wording?.Patterns != null)
            {
                foreach (var kv in premise.Wording.Patterns) patterns[kv.Key] = kv.Value;
            }

            if (!premise.Entities.TryGetValue(focus, out var focusEntity))
                throw new InvalidOperationException($"場の物「{focus}」が物の定義にありません");

            var people = new List<Participant>();
            foreach (var id in premise.Scene.Present)
            {
                if (!premise.Characters.TryGetValue(id, out var ch))
                {
                    warnings.Add($"場にいる「{id}」が人物の定義にありません");
                    continue;
                }
                var belief = premise.Beliefs.FirstOrDefault(b => b.Character == id && b.Entity == focus);
                var domain = belief?.Domain ?? "general";
                var exactProfile = ch.Profiles?.FirstOrDefault(p => p.Domain == domain);
                var profile = exactProfile ?? ch.Profiles?.FirstOrDefault(p => p.Domain == "general");
                var profileMatch = profile == null ? "none" : (belief != null && profile.Domain == belief.Domain ? "exact" : "general");
                people.Add(new Participant
                {
                    Id = id,
                    Name = ch.Name,
                    Character = ch,
                    Belief = belief,
                    Profile = profile,
                    ProfileMatch = profileMatch,
                    Accuracy = profile?.Accuracy ?? 0,
                });
            }

            var byId = people.ToDictionary(p => p.Id);
            var viewCache = people.ToDictionary(p => p.Id, _ => new Dictionary<string, View?>(StringComparer.Ordinal));
            var actionsCache = new Dictionary<string, List<StoryAction>>(StringComparer.Ordinal);
            var nextCache = new Dictionary<string, List<(SimState State, string Key, int Beat)>>(StringComparer.Ordinal);

            View? BuildView(Participant p, List<string> sources)
            {
                var members = new List<Participant> { p };
                foreach (var sid in sources) members.Add(byId[sid]);
                var holders = members.Where(m => m.Belief != null).ToList();
                var judges = members.Where(m => m.Profile != null).ToList();
                if (holders.Count == 0 || judges.Count == 0) return null;

                string domain;
                Dictionary<string, double> expectations;
                double tolerance;
                NarrativeCharacter character;
                if (sources.Count == 0)
                {
                    if (p.Belief == null || p.Profile == null || !p.Profile.Tolerance.HasValue) return null;
                    domain = p.Belief.Domain;
                    expectations = p.Belief.Expectations;
                    tolerance = p.Profile.Tolerance.Value;
                    character = p.Character;
                }
                else
                {
                    var keys = new List<string>();
                    var seenK = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var m in holders)
                    {
                        foreach (var k in m.Belief!.Expectations.Keys)
                        {
                            if (seenK.Add(k)) keys.Add(k);
                        }
                    }
                    expectations = new Dictionary<string, double>();
                    foreach (var k in keys)
                    {
                        var known = holders.Where(m => m.Belief!.Expectations.ContainsKey(k)).ToList();
                        expectations[k] = RoundJs(Blend(known.Select(m => (m.Accuracy, m.Belief!.Expectations[k]))), 6);
                    }
                    tolerance = RoundJs(Blend(judges.Select(m => (m.Accuracy, m.Profile!.Tolerance ?? 0))), 6);
                    var keyStr = string.Join("+", sources);
                    domain = $"{(p.Belief ?? holders[0].Belief!).Domain}{domainSeg}+{keyStr}";
                    character = new NarrativeCharacter
                    {
                        Id = p.Id,
                        Name = p.Name,
                        Profiles = new List<NarrativeKnowledgeProfile>
                        {
                            new() { Domain = domain, Accuracy = p.Accuracy, Tolerance = tolerance }
                        }
                    };
                }

                var anomalies = DetectAllAnomalies(focus, expectations, tolerance, premise.Entities);
                var primary = anomalies.FirstOrDefault(a => a.Anomalous) ?? anomalies.FirstOrDefault();
                if (primary == null) return null;
                var totalRaw = anomalies.Sum(a => a.Deviation);
                var total = !double.IsNaN(totalRaw) && !double.IsInfinity(totalRaw) ? totalRaw : 0;
                var fact = new PerceptionFact
                {
                    Character = p.Id,
                    Entity = focus,
                    Domain = domain,
                    ProfileMatch = sources.Count == 0 ? p.ProfileMatch : "exact",
                    Accuracy = p.Accuracy,
                    Tolerance = tolerance,
                    Property = primary.PropertyKey,
                    Expected = primary.ExpectedValue,
                    Actual = primary.ActualValue,
                    RangeMin = RoundJs(primary.RangeMin, 6),
                    RangeMax = RoundJs(primary.RangeMax, 6),
                    Deviation = RoundJs(!double.IsNaN(primary.Deviation) && !double.IsInfinity(primary.Deviation) ? primary.Deviation : 0, 4),
                    Noticed = anomalies.Any(a => a.Anomalous),
                    Severity = Math.Min(100, (int)Math.Floor(total * 20 + 0.5)),
                };
                if (sources.Count > 0)
                {
                    fact.HeardFrom = new List<string>(sources);
                    if (p.Belief != null && p.Belief.Expectations.TryGetValue(primary.PropertyKey, out var ownExp))
                        fact.OwnExpected = ownExp;
                    if (p.Profile?.Tolerance != null)
                        fact.OwnTolerance = p.Profile.Tolerance;
                }
                var joined = sources.Count > 0 ? $"_heard_{string.Join("_", sources)}" : string.Empty;
                return new View
                {
                    Key = string.Join("+", sources),
                    Sources = sources,
                    Domain = domain,
                    Expectations = expectations,
                    Tolerance = tolerance,
                    EventId = $"{prefix}notice_{p.Id}{joined}",
                    Fact = fact,
                };
            }

            View? ViewAt(string personId, string key)
            {
                var own = viewCache[personId];
                if (!own.TryGetValue(key, out var found))
                {
                    var srcs = string.IsNullOrEmpty(key) ? new List<string>() : key.Split('+').ToList();
                    found = BuildView(byId[personId], srcs);
                    own[key] = found;
                }
                return found;
            }

            var perceptions = new List<PerceptionFact>();
            var focusName = focusEntity.Name;
            foreach (var p in people)
            {
                var own = ViewAt(p.Id, string.Empty);
                if (own != null) perceptions.Add(own.Fact);
                else if (p.Belief == null) warnings.Add($"{p.Name}には「{focusName}」への思い込みがありません。誰かの話を聞くまで、見ても比べるものがありません");
                else if (p.Profile == null) warnings.Add($"{p.Name}に分野「{p.Belief.Domain}」の知識も「general」の知識もありません。誰かの話を聞くまで、見ても違和感の幅が決まりません");
                else warnings.Add($"{p.Name}の見込みは、「{focusName}」の数値の性質と比べられません");
            }
            if (perceptions.Count == 0) throw new InvalidOperationException("場にいて、場の物への思い込みを持つ人物が一人もいません");

            string StateKey(SimState s)
            {
                var parts = people.Select(p =>
                {
                    var l = s.Looked.TryGetValue(p.Id, out var lv) ? lv : "-";
                    var src = s.Sources.TryGetValue(p.Id, out var sv) ? string.Join("+", sv) : string.Empty;
                    var g = s.LetGo.TryGetValue(p.Id, out var gv) ? gv : "-";
                    return $"{l}/{src}/{g}";
                });
                return $"{string.Join(",", parts)}|{s.VerifiedBy ?? string.Empty}|{(s.Felt ? 1 : 0)}";
            }

            View? Latest(SimState s, string c) => s.Looked.TryGetValue(c, out var k) ? ViewAt(c, k) : null;

            List<StoryAction> PossibleActions(SimState s, string? key = null)
            {
                if (s.VerifiedBy != null) return new List<StoryAction>();
                key ??= StateKey(s);
                if (actionsCache.TryGetValue(key, out var cached)) return cached;

                var standing = people.Select(p =>
                {
                    var before = Latest(s, p.Id);
                    var noticed = before?.Fact.Noticed ?? false;
                    var heard = s.Sources.TryGetValue(p.Id, out var sv) ? sv : new List<string>();
                    var sev = noticed ? before!.Fact.Severity / 100.0 : 0.0;
                    var letGoMatches = s.LetGo.TryGetValue(p.Id, out var lg) && s.Looked.TryGetValue(p.Id, out var lk) && lg == lk;
                    return new
                    {
                        Id = p.Id,
                        Acc = p.Accuracy,
                        Heard = heard,
                        Before = before,
                        Sev = sev,
                        Tension = noticed && !letGoMatches,
                    };
                }).ToList();
                var of = standing.ToDictionary(x => x.Id);
                var actions = new List<StoryAction>();
                var archForAction = archetype != "anomaly" ? archetype : null;

                foreach (var me in standing)
                {
                    var c = me.Id;
                    var now = ViewAt(c, string.Join("+", me.Heard));
                    if (now != null && (me.Before == null || me.Before.Key != now.Key))
                    {
                        string? strongest = null;
                        foreach (var o in me.Heard)
                        {
                            if (me.Before != null && me.Before.Sources.Contains(o)) continue;
                            if (of[o].Sev > (strongest != null ? of[strongest].Sev : 0.0)) strongest = o;
                        }
                        var weight = me.Acc;
                        if (strongest != null) weight += of[strongest].Sev;
                        var resStr = me.Before == null
                            ? (now.Fact.Noticed ? "noticed" : "missed")
                            : (now.Fact.Noticed ? (me.Before.Fact.Noticed ? "confirmed" : "realized") : (me.Before.Fact.Noticed ? "dissolved" : "unmoved"));
                        actions.Add(new StoryAction
                        {
                            Key = $"{(me.Before != null ? "relook" : "look")}:{c}",
                            Kind = me.Before != null ? "relook" : "look",
                            Archetype = archForAction,
                            Actor = c,
                            Result = resStr,
                            Weight = weight,
                            Perception = now.Fact,
                            EventId = now.EventId,
                        });
                    }

                    if (!me.Tension)
                    {
                        foreach (var o in standing)
                        {
                            if (o.Id == c || !o.Tension || me.Heard.Contains(o.Id)) continue;
                            var askWeight = archetype switch
                            {
                                "hazard" => o.Sev * (1 - me.Acc * 0.5),
                                "exchange" => o.Sev * (1 - me.Acc * 0.6),
                                "inquiry" => o.Sev * (1.2 - 0.8 * me.Acc),
                                _ => o.Sev * (1 - me.Acc),
                            };
                            actions.Add(new StoryAction
                            {
                                Key = $"ask:{c}>{o.Id}",
                                Kind = "ask",
                                Archetype = archForAction,
                                Actor = c,
                                Target = o.Id,
                                Weight = askWeight,
                            });
                        }
                        continue;
                    }

                    var listeners = standing.Where(o => o.Id != c && !o.Heard.Contains(c)).ToList();
                    var tellMul = archetype switch
                    {
                        "hazard" => 1.25,
                        "exchange" => 0.9,
                        "inquiry" => 1.4,
                        _ => 1.0,
                    };
                    foreach (var o in listeners)
                    {
                        var resStr = o.Before == null ? "heard" : (o.Before.Fact.Noticed ? "shared" : "disagreement");
                        actions.Add(new StoryAction
                        {
                            Key = $"tell:{c}>{o.Id}",
                            Kind = "tell",
                            Archetype = archForAction,
                            Actor = c,
                            Target = o.Id,
                            Result = resStr,
                            Weight = (me.Sev * tellMul) / listeners.Count,
                        });
                    }
                    var verifyWeight = archetype switch
                    {
                        "hazard" => me.Sev * (0.4 + 0.6 * me.Acc),
                        "exchange" => me.Sev * (0.3 + 0.7 * me.Acc),
                        "inquiry" => me.Sev * (0.5 + 0.5 * me.Acc),
                        _ => me.Sev * me.Acc,
                    };
                    actions.Add(new StoryAction
                    {
                        Key = $"verify:{c}",
                        Kind = "verify",
                        Archetype = archForAction,
                        Actor = c,
                        Weight = verifyWeight,
                    });
                    var letGoWeight = archetype switch
                    {
                        "hazard" => (0.4 + 0.6 * me.Sev) * (1 - 0.7 * me.Acc),
                        "exchange" => (0.3 + 0.7 * (1 - me.Acc)) * (0.5 + 0.5 * (1 - me.Sev)),
                        _ => (1 - me.Sev) * (1 - me.Acc),
                    };
                    actions.Add(new StoryAction
                    {
                        Key = $"letGo:{c}",
                        Kind = "letGo",
                        Archetype = archForAction,
                        Actor = c,
                        Weight = letGoWeight,
                    });
                }

                var usable = actions.Where(a => a.Weight > 0).ToList();
                var total = usable.Sum(a => a.Weight);
                foreach (var a in usable)
                {
                    a.Probability = RoundJs(a.Weight / total, 4);
                    a.Weight = RoundJs(a.Weight, 4);
                }
                usable.Sort((a, b) =>
                {
                    var cmp = b.Probability.CompareTo(a.Probability);
                    return cmp != 0 ? cmp : string.CompareOrdinal(a.Key, b.Key);
                });
                actionsCache[key] = usable;
                return usable;
            }

            static Dictionary<string, List<string>> WithSource(Dictionary<string, List<string>> src, string listener, string source)
            {
                var next = new Dictionary<string, List<string>>(src);
                var had = next.TryGetValue(listener, out var list) ? new List<string>(list) : new List<string>();
                if (!had.Contains(source))
                {
                    had.Add(source);
                    had.Sort(StringComparer.Ordinal);
                    next[listener] = had;
                }
                return next;
            }

            SimState ApplyAction(SimState s, StoryAction a)
            {
                if (a.Kind is "look" or "relook")
                {
                    var looked = new Dictionary<string, string>(s.Looked)
                    {
                        [a.Actor] = string.Join("+", s.Sources.TryGetValue(a.Actor, out var sv) ? sv : Enumerable.Empty<string>())
                    };
                    return new SimState
                    {
                        Looked = looked,
                        Sources = s.Sources,
                        LetGo = s.LetGo,
                        VerifiedBy = s.VerifiedBy,
                        Felt = s.Felt || (a.Perception?.Noticed ?? false),
                    };
                }
                if (a.Kind == "tell")
                {
                    var sources = WithSource(s.Sources, a.Target!, a.Actor);
                    if (a.Result != "heard") sources = WithSource(sources, a.Actor, a.Target!);
                    return new SimState { Looked = s.Looked, Sources = sources, LetGo = s.LetGo, VerifiedBy = s.VerifiedBy, Felt = s.Felt };
                }
                if (a.Kind == "ask")
                {
                    var sources = WithSource(s.Sources, a.Actor, a.Target!);
                    return new SimState { Looked = s.Looked, Sources = sources, LetGo = s.LetGo, VerifiedBy = s.VerifiedBy, Felt = s.Felt };
                }
                if (a.Kind == "letGo")
                {
                    var letGo = new Dictionary<string, string>(s.LetGo) { [a.Actor] = s.Looked[a.Actor] };
                    return new SimState { Looked = s.Looked, Sources = s.Sources, LetGo = letGo, VerifiedBy = s.VerifiedBy, Felt = s.Felt };
                }
                return new SimState { Looked = s.Looked, Sources = s.Sources, LetGo = s.LetGo, VerifiedBy = a.Actor, Felt = s.Felt };
            }

            static string EndingOf(SimState s) => s.VerifiedBy != null ? "verified" : (s.Felt ? "faded" : "nothing");
            static int BeatMask(IEnumerable<string> beats) => beats.Aggregate(0, (mask, b) => mask | (1 << Array.IndexOf(Beats, b)));
            static string BeatOf(StoryAction a) => a.Kind == "verify" ? "verified" : a.Kind == "letGo" ? "letGo" : a.Kind == "ask" ? "asked" : a.Result!;

            var emptyState = new SimState();
            var truncated = false;

            (int Need, Dictionary<string, WalkResult> Memo, Func<SimState, int, string?, WalkResult> Walk, WalkResult Root) Explore(StoryIntent intentObj)
            {
                var need = BeatMask(intentObj.Include ?? Enumerable.Empty<string>());
                var memo = new Dictionary<string, WalkResult>(StringComparer.Ordinal);
                WalkResult Walk(SimState s, int seen, string? here = null)
                {
                    here ??= StateKey(s);
                    var mask = seen & need;
                    var key = $"{here}#{mask}";
                    if (memo.TryGetValue(key, out var known)) return known;
                    var result = new WalkResult();
                    memo[key] = result;
                    var actions = PossibleActions(s, here);
                    if (actions.Count == 0 || memo.Count > maxStates)
                    {
                        if (actions.Count > 0) truncated = true;
                        var ending = EndingOf(s);
                        if (ending == "verified") result.ShareVerified = 1;
                        else if (ending == "faded") result.ShareFaded = 1;
                        else result.ShareNothing = 1;
                        if ((mask & need) == need && (string.IsNullOrEmpty(intentObj.Ending) || intentObj.Ending == ending))
                        {
                            result.Satisfied = 1;
                            result.BestProbability = 1;
                        }
                        return result;
                    }
                    if (!nextCache.TryGetValue(here, out var next))
                    {
                        next = actions.Select(a =>
                        {
                            var st = ApplyAction(s, a);
                            return (st, StateKey(st), BeatMask(new[] { BeatOf(a) }));
                        }).ToList();
                        nextCache[here] = next;
                    }
                    for (int i = 0; i < actions.Count; i++)
                    {
                        var a = actions[i];
                        var sub = Walk(next[i].State, mask | next[i].Beat, next[i].Key);
                        result.ShareVerified += a.Probability * sub.ShareVerified;
                        result.ShareFaded += a.Probability * sub.ShareFaded;
                        result.ShareNothing += a.Probability * sub.ShareNothing;
                        result.Satisfied += a.Probability * sub.Satisfied;
                        var through = a.Probability * sub.BestProbability;
                        if (through > result.BestProbability)
                        {
                            result.BestProbability = through;
                            result.BestAction = a;
                        }
                    }
                    return result;
                }
                return (need, memo, Walk, Walk(emptyState, 0, null));
            }

            var hasIntent = premise.Intent != null && ((premise.Intent.Include?.Count ?? 0) > 0 || !string.IsNullOrEmpty(premise.Intent.Ending));
            var activeIntent = hasIntent ? premise.Intent! : new StoryIntent();
            var space = Explore(activeIntent);
            var intentShare = space.Root.Satisfied;
            if (hasIntent && space.Root.BestProbability == 0)
            {
                warnings.Add("意図を満たす展開がこの前提にはありません。意図なしで最も蓋然な展開を出します");
                activeIntent = new StoryIntent();
                space = Explore(activeIntent);
            }

            List<StoryAction> BestPath()
            {
                var path = new List<StoryAction>();
                var s = emptyState;
                var mask = 0;
                for (;;)
                {
                    var a = space.Walk(s, mask, null).BestAction;
                    if (a == null) return path;
                    path.Add(a);
                    s = ApplyAction(s, a);
                    mask |= BeatMask(new[] { BeatOf(a) });
                }
            }

            List<StoryAction>? SampledPath(int seedVal)
            {
                var rand = Seeded(seedVal);
                for (int attempt = 0; attempt < 500; attempt++)
                {
                    var path = new List<StoryAction>();
                    var s = emptyState;
                    var mask = 0;
                    for (;;)
                    {
                        var actions = PossibleActions(s);
                        if (actions.Count == 0) break;
                        var r = rand();
                        var chosen = actions[actions.Count - 1];
                        foreach (var a in actions)
                        {
                            r -= a.Probability;
                            if (r <= 0) { chosen = a; break; }
                        }
                        path.Add(chosen);
                        s = ApplyAction(s, chosen);
                        mask |= BeatMask(new[] { BeatOf(chosen) });
                    }
                    if ((mask & space.Need) == space.Need && (string.IsNullOrEmpty(activeIntent.Ending) || activeIntent.Ending == EndingOf(s)))
                        return path;
                }
                return null;
            }

            var mainActions = BestPath();
            if (options.Seed.HasValue)
            {
                var sampled = SampledPath(options.Seed.Value);
                if (sampled != null) mainActions = sampled;
                else warnings.Add("この種では意図を満たす展開を引けなかったため、最も蓋然な展開を出します");
            }

            var nodes = new Dictionary<string, Node>();
            var nodeIds = new Dictionary<string, string>(StringComparer.Ordinal);
            var scenes = new Dictionary<string, SceneDerivation>();
            var pending = new Queue<(string Id, SimState State)>();
            var derivedProfiles = new Dictionary<string, Dictionary<string, NarrativeKnowledgeProfile>>();
            string CharName(string id) => premise.Characters.TryGetValue(id, out var ch) ? ch.Name : id;
            string PropName(string key) => premise.Wording?.PropertyNames != null && premise.Wording.PropertyNames.TryGetValue(key, out var pn) ? pn : key;
            string ChoiceIdOf(StoryAction a) => prefix + a.Key.Replace(':', '_').Replace('>', '_');

            Dictionary<string, string> TextValues(StoryAction? a, SimState s)
            {
                var subject = a != null ? Latest(s, a.Kind == "ask" ? a.Target! : a.Actor) : null;
                var fact = subject?.Fact;
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["focus"] = focus,
                    ["present"] = string.Join("、", people.Select(p => p.Name)),
                    ["actor"] = a != null ? CharName(a.Actor) : string.Empty,
                    ["target"] = a?.Target != null ? CharName(a.Target) : string.Empty,
                    ["property"] = fact != null ? PropName(fact.Property) : string.Empty,
                    ["propertyKey"] = fact?.Property ?? string.Empty,
                    ["expected"] = fact != null ? Convert.ToString(fact.Expected, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty,
                    ["noticeEvent"] = subject?.EventId ?? string.Empty,
                    ["heardFrom"] = subject != null ? string.Join("と", subject.Sources.Select(CharName)) : string.Empty,
                };
            }

            string ArrivalText(StoryAction? a, SimState s)
            {
                var id = a == null ? "start" : a.Kind switch
                {
                    "ask" => "ask",
                    "verify" => "verify",
                    "letGo" => "letGo",
                    _ => a.Result switch
                    {
                        "noticed" => "lookNoticed",
                        "missed" => "lookMissed",
                        "realized" => "relookRealized",
                        "dissolved" => "relookDissolved",
                        "confirmed" => "relookConfirmed",
                        "unmoved" => "relookUnmoved",
                        "heard" => "tellHeard",
                        "shared" => "tellShared",
                        _ => "tellDisagreement",
                    }
                };
                var body = Fill(patterns[id], TextValues(a, s));
                if (PossibleActions(s).Count > 0) return body;
                var end = EndingOf(s);
                var closing = end == "verified" ? patterns["endVerified"] : end == "faded" ? patterns["endFaded"] : patterns["endNothing"];
                return $"{body}\n\n{closing}";
            }

            string NodeFor(SimState s, StoryAction? arriving)
            {
                var key = $"{StateKey(s)}#{(arriving?.Key ?? "start")}";
                if (nodeIds.TryGetValue(key, out var existing)) return existing;
                var rawId = arriving != null
                    ? $"s{nodeIds.Count}_{arriving.Kind}_{arriving.Actor}{(arriving.Target != null ? $"_{arriving.Target}" : string.Empty)}"
                    : "start";
                var id = prefix + rawId;
                nodeIds[key] = id;
                var node = new Node { Id = id, Text = ArrivalText(arriving, s) };
                if (!string.IsNullOrEmpty(stageOpts?.SpeakerOverride))
                {
                    node.Speaker = stageOpts!.SpeakerOverride;
                }
                else if (premise.Wording?.Inquiry != null || !string.IsNullOrEmpty(stageOpts?.Place))
                {
                    var placeLabel = stageOpts?.Place ?? premise.Wording?.Inquiry?.Place ?? stageOpts?.StageId ?? string.Empty;
                    node.Speaker = $"{placeLabel}｜{(arriving != null ? CharName(arriving.Actor) : focusName)}";
                }
                nodes[id] = node;
                pending.Enqueue((id, s));
                return id;
            }

            List<Effect> EffectsOf(StoryAction a, SimState from)
            {
                if (a.Kind is "look" or "relook")
                {
                    var srcs = from.Sources.TryGetValue(a.Actor, out var sv) ? sv : new List<string>();
                    var view = ViewAt(a.Actor, string.Join("+", srcs))!;
                    if (view.Sources.Count > 0)
                    {
                        if (!derivedProfiles.TryGetValue(a.Actor, out var own))
                        {
                            own = new Dictionary<string, NarrativeKnowledgeProfile>(StringComparer.Ordinal);
                            derivedProfiles[a.Actor] = own;
                        }
                        own[view.Domain] = new NarrativeKnowledgeProfile
                        {
                            Domain = view.Domain,
                            Accuracy = view.Fact.Accuracy,
                            Tolerance = view.Tolerance,
                        };
                    }
                    return new List<Effect>
                    {
                        new PerceiveEntityEffect
                        {
                            Type = "perceiveEntity",
                            Character = a.Actor,
                            Entity = focus,
                            Domain = view.Domain,
                            Expectations = view.Expectations,
                            EventId = view.EventId,
                            EventName = $"{CharName(a.Actor)}の違和感",
                            OnlyIfNoticed = true,
                        }
                    };
                }
                if (a.Kind == "ask")
                {
                    return new List<Effect>
                    {
                        new CreateEventEffect
                        {
                            Type = "createEvent",
                            Id = $"{prefix}ask_{a.Actor}_{a.Target}",
                            Name = $"{CharName(a.Actor)}が{CharName(a.Target!)}に尋ねた",
                            Properties = new Dictionary<string, CreateEventPropertyInput>
                            {
                                ["asker"] = new() { DefaultValue = a.Actor },
                                ["answerer"] = new() { DefaultValue = a.Target! },
                                ["source_entity"] = new() { DefaultValue = focus },
                                ["severity"] = new() { DefaultValue = (double)Latest(from, a.Target!)!.Fact.Severity },
                            }
                        }
                    };
                }
                var held = Latest(from, a.Actor)!;
                var fact = held.Fact;
                if (a.Kind == "tell")
                {
                    return new List<Effect>
                    {
                        new CreateEventEffect
                        {
                            Type = "createEvent",
                            Id = $"{prefix}tell_{a.Actor}_{a.Target}",
                            Name = $"{CharName(a.Actor)}が{CharName(a.Target!)}に話した",
                            Properties = new Dictionary<string, CreateEventPropertyInput>
                            {
                                ["speaker"] = new() { DefaultValue = a.Actor },
                                ["listener"] = new() { DefaultValue = a.Target! },
                                ["source_entity"] = new() { DefaultValue = focus },
                                ["outcome"] = new() { DefaultValue = a.Result! },
                                ["severity"] = new() { DefaultValue = (double)fact.Severity },
                            }
                        }
                    };
                }
                if (a.Kind == "verify")
                {
                    var verifyEffects = new List<Effect>
                    {
                        new CreateEventEffect
                        {
                            Type = "createEvent",
                            Id = $"{prefix}verify_{a.Actor}",
                            Name = $"{CharName(a.Actor)}が確かめた",
                            Properties = new Dictionary<string, CreateEventPropertyInput>
                            {
                                ["observer"] = new() { DefaultValue = a.Actor },
                                ["source_entity"] = new() { DefaultValue = focus },
                                ["primary_property"] = new() { DefaultValue = fact.Property },
                                ["actual_value"] = new() { DefaultValue = fact.Actual },
                            }
                        }
                    };
                    if (archetype == "hazard")
                        verifyEffects.Add(new SetFlagEffect { Type = "setFlag", Key = $"hazard_cleared_{stageFlagKey}", Value = true });
                    else if (archetype == "exchange")
                        verifyEffects.Add(new SetFlagEffect { Type = "setFlag", Key = $"deal_settled_{stageFlagKey}", Value = true });
                    else if (archetype == "inquiry")
                        verifyEffects.Add(new SetFlagEffect { Type = "setFlag", Key = $"inquiry_recorded_{stageFlagKey}", Value = true });
                    return verifyEffects;
                }
                var letGoJoined = held.Sources.Count > 0 ? $"_heard_{string.Join("_", held.Sources)}" : string.Empty;
                var letGoEffects = new List<Effect>
                {
                    new CreateEventEffect
                    {
                        Type = "createEvent",
                        Id = $"{prefix}letgo_{a.Actor}{letGoJoined}",
                        Name = $"{CharName(a.Actor)}がそのままにした",
                        Properties = new Dictionary<string, CreateEventPropertyInput>
                        {
                            ["observer"] = new() { DefaultValue = a.Actor },
                            ["source_entity"] = new() { DefaultValue = focus },
                        }
                    }
                };
                if (archetype == "hazard")
                    letGoEffects.Add(new SetFlagEffect { Type = "setFlag", Key = $"hazard_detoured_{stageFlagKey}", Value = true });
                else if (archetype == "exchange")
                    letGoEffects.Add(new SetFlagEffect { Type = "setFlag", Key = $"deal_declined_{stageFlagKey}", Value = true });
                return letGoEffects;
            }

            List<Condition>? ConditionsOf(StoryAction a, SimState from)
            {
                if (a.Kind is "look" or "relook") return null;
                string GapOf(string c) => Latest(from, c)!.EventId;
                if (a.Kind == "ask") return new List<Condition> { new HasEventCondition { Type = "hasEvent", Key = GapOf(a.Target!), Value = true } };
                var conditions = new List<Condition> { new HasEventCondition { Type = "hasEvent", Key = GapOf(a.Actor), Value = true } };
                if (a.Kind == "tell" && a.Result == "shared")
                    conditions.Add(new HasEventCondition { Type = "hasEvent", Key = GapOf(a.Target!), Value = true });
                if (a.Kind == "tell" && a.Result == "disagreement")
                    conditions.Add(new HasEventCondition { Type = "hasEvent", Key = GapOf(a.Target!), Value = false });
                return conditions;
            }

            string ChoiceText(StoryAction a, SimState from)
            {
                var pKey = a.Kind switch
                {
                    "look" => "choiceLook",
                    "relook" => "choiceRelook",
                    "tell" => "choiceTell",
                    "ask" => "choiceAsk",
                    "verify" => "choiceVerify",
                    _ => "choiceLetGo",
                };
                var pct = (int)Math.Floor(a.Probability * 100.0 + 0.5);
                return $"{Fill(patterns[pKey], TextValues(a, from))} 〔蓋然 {pct}%〕";
            }

            Choice ChoiceFor(SimState from, StoryAction a) => new()
            {
                Id = ChoiceIdOf(a),
                Text = ChoiceText(a, from),
                Target = NodeFor(ApplyAction(from, a), a),
                Conditions = ConditionsOf(a, from),
                Effects = EffectsOf(a, from),
            };

            var mainLine = new List<StoryStep>();
            var cursor = emptyState;
            var cursorId = NodeFor(cursor, null);
            foreach (var a in mainActions)
            {
                var all = PossibleActions(cursor);
                var main = all.First(o => o.Key == a.Key);
                var kept = new List<StoryAction> { main };
                kept.AddRange(all.Where(o => o.Key != main.Key && o.Probability >= minProbability).Take(alternatives));
                var from = cursor;
                nodes[cursorId].Choices = kept.Select(o => ChoiceFor(from, o)).ToList();
                scenes[cursorId] = new SceneDerivation
                {
                    Options = all,
                    Choices = kept.ToDictionary(o => o.Key, ChoiceIdOf),
                    Main = main.Key,
                };
                var next = ApplyAction(cursor, main);
                var nextId = NodeFor(next, main);
                mainLine.Add(new StoryStep { From = cursorId, To = nextId, Action = main, Options = all });
                cursor = next;
                cursorId = nextId;
            }

            var finalState = cursor;
            while (pending.Count > 0)
            {
                var (id, st) = pending.Dequeue();
                if (nodes[id].Choices != null) continue;
                var all = PossibleActions(st);
                if (all.Count > 0)
                {
                    nodes[id].Choices = new List<Choice> { ChoiceFor(st, all[0]) };
                    scenes[id] = new SceneDerivation
                    {
                        Options = all,
                        Choices = new Dictionary<string, string> { [all[0].Key] = ChoiceIdOf(all[0]) }
                    };
                }
                else
                {
                    scenes[id] = new SceneDerivation { Ending = EndingOf(st) };
                }
            }

            var knowledgeRules = new Dictionary<string, KnowledgeRuleData>();
            foreach (var p in people)
            {
                if (p.Belief == null) continue;
                knowledgeRules[$"belief_{prefix}{p.Id}_{focus}"] = new KnowledgeRuleData
                {
                    Character = p.Belief.Character,
                    Entity = p.Belief.Entity,
                    Domain = p.Belief.Domain,
                    Expectations = p.Belief.Expectations,
                };
            }

            var characters = new Dictionary<string, NarrativeCharacter>();
            foreach (var kv in premise.Characters)
            {
                var list = kv.Value.Profiles != null
                    ? kv.Value.Profiles.Select(p => new NarrativeKnowledgeProfile { Domain = p.Domain, Accuracy = p.Accuracy, Tolerance = p.Tolerance }).ToList()
                    : new List<NarrativeKnowledgeProfile>();
                if (derivedProfiles.TryGetValue(kv.Key, out var derivedMap))
                {
                    var sortedDerived = derivedMap.Values.OrderBy(d => d.Domain, StringComparer.Ordinal);
                    list.AddRange(sortedDerived);
                }
                characters[kv.Key] = new NarrativeCharacter { Id = kv.Value.Id, Name = kv.Value.Name, Profiles = list };
            }

            var initialVars = new Dictionary<string, object>();
            if (premise.Wording?.Inquiry != null)
            {
                initialVars["表示形式"] = "聞き込み";
                initialVars["地域"] = premise.Wording.Inquiry.Region;
                initialVars["依頼名"] = premise.Title ?? focus;
                initialVars["依頼"] = premise.Wording.Inquiry.Goal;
            }

            var singleFlags = new Dictionary<string, bool>();
            foreach (var fk in StageOutcomeFlags(archetype, stageFlagKey))
                singleFlags[fk] = false;

            var model = new NarrativeModel
            {
                ModelType = "adventure-playthrough",
                StartNode = $"{prefix}start",
                InitialFlags = singleFlags,
                InitialResources = new Dictionary<string, double>(),
                InitialVariables = initialVars,
                Entities = new Dictionary<string, Entity>(premise.Entities),
                Characters = characters,
                KnowledgeRules = knowledgeRules,
                Nodes = nodes,
            };

            if (stageOpts == null)
            {
                if (premise.Environment != null && premise.Environment.Count > 0)
                    ApplyEnvironmentToModel(model, premise.Environment, premise.Environment);
                model.ParaphraseLexicon = premise.ParaphraseLexicon;
                model.ConversationTemplates = premise.ConversationTemplates;
            }

            var sharesList = new List<EndingShare>();
            void AddShare(string ending, double share)
            {
                if (share > 0) sharesList.Add(new EndingShare { Ending = ending, Probability = RoundJs(share, 4) });
            }
            AddShare("verified", space.Root.ShareVerified);
            AddShare("faded", space.Root.ShareFaded);
            AddShare("nothing", space.Root.ShareNothing);

            var mainProb = mainLine.Aggregate(1.0, (p, step) => p * step.Action.Probability);
            var derivation = new StoryDerivation
            {
                Title = premise.Title ?? focus,
                Focus = focus,
                Perceptions = perceptions,
                MainLine = mainLine,
                Scenes = scenes,
                Ending = EndingOf(finalState),
                MainLineProbability = RoundJs(mainProb, 6),
                Intent = hasIntent ? premise.Intent : null,
                IntentShare = RoundJs(intentShare, 4),
                Endings = sharesList,
                StatesExplored = space.Memo.Count,
                Truncated = truncated,
                NodeCount = nodes.Count,
                Warnings = warnings,
            };

            return new GeneratedStory { Model = model, Derivation = derivation };
        }

        private sealed class AnomalyItem
        {
            public string PropertyKey = string.Empty;
            public double ExpectedValue;
            public double ActualValue;
            public double RangeMin;
            public double RangeMax;
            public double Deviation;
            public bool Anomalous;
        }

        private static List<AnomalyItem> DetectAllAnomalies(
            string entityId,
            Dictionary<string, double> expectations,
            double tolerance,
            Dictionary<string, Entity> entities)
        {
            var results = new List<AnomalyItem>();
            foreach (var kv in expectations)
            {
                var prop = Entity.ResolveProperty(entities, entityId, kv.Key);
                if (prop == null || !RuntimeNumber.TryRead(prop.DefaultValue, out var actual)) continue;
                var tol = Math.Abs(kv.Value * tolerance);
                var min = tol > 0 ? kv.Value - tol : kv.Value;
                var max = tol > 0 ? kv.Value + tol : kv.Value;
                var diff = Math.Abs(actual - kv.Value);
                var dev = tol > 0 ? diff / tol : (diff == 0 ? 0 : double.PositiveInfinity);
                results.Add(new AnomalyItem
                {
                    PropertyKey = kv.Key,
                    ExpectedValue = kv.Value,
                    ActualValue = actual,
                    RangeMin = min,
                    RangeMax = max,
                    Deviation = dev,
                    Anomalous = dev > 1,
                });
            }
            return results;
        }

        private static double Blend(IEnumerable<(double Weight, double Value)> items)
        {
            var list = items.ToList();
            var total = list.Sum(i => i.Weight);
            if (total > 0) return list.Sum(i => i.Weight * i.Value) / total;
            return list.Sum(i => i.Value) / list.Count;
        }

        private static double RoundJs(double value, int digits)
        {
            var factor = Math.Pow(10, digits);
            return Math.Floor(value * factor + 0.5) / factor;
        }

        private static string Fill(string pattern, Dictionary<string, string> values)
        {
            return s_Fill.Replace(pattern, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);
        }

        private static Func<double> Seeded(int seed)
        {
            uint a = unchecked((uint)seed);
            return () =>
            {
                unchecked
                {
                    a += 0x6d2b79f5u;
                    uint t = a;
                    t = (t ^ (t >> 15)) * (t | 1u);
                    t ^= t + (t ^ (t >> 7)) * (t | 61u);
                    return (t ^ (t >> 14)) / 4294967296.0;
                }
            };
        }
    }
}
