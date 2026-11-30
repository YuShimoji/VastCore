using System;
using System.Collections.Generic;
using System.Linq;
using NarrativeGen.Runtime;

namespace NarrativeGen
{
    /// <summary>
    /// engine-ts の <c>resolveNarrativeDisplayTextTracked</c> に相当（段階0〜3 + 会話テンプレ連結）。
    /// </summary>
    public sealed class ResolveNarrativeDisplayTextTrackedOptions
    {
        public IReadOnlyDictionary<string, HashSet<string>>? DescriptionState { get; set; }
        public int DescriptionSeed { get; set; }
        public bool AppendConversationTemplates { get; set; } = true;
        public IReadOnlyDictionary<string, int>? TemplateUsageState { get; set; }
        public IReadOnlyDictionary<string, int>? LexiconUsageState { get; set; }
    }

    public sealed class ResolveNarrativeDisplayTextTrackedResult
    {
        public string Text { get; set; } = string.Empty;
        public Dictionary<string, HashSet<string>> DescriptionState { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> TemplateUsageState { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, int> LexiconUsageState { get; set; } =
            new(StringComparer.Ordinal);
    }

    public static class NarrativeDisplayText
    {
        public static ResolveNarrativeDisplayTextTrackedResult ResolveNarrativeDisplayTextTracked(
            string? rawText,
            NarrativeModel model,
            Session session,
            ResolveNarrativeDisplayTextTrackedOptions? options = null)
        {
            var emptyState = CloneDescriptionState(options?.DescriptionState);
            var emptyLexicon = NarrativeText.CloneLexiconUsage(options?.LexiconUsageState);
            if (rawText == null)
            {
                return new ResolveNarrativeDisplayTextTrackedResult
                {
                    Text = rawText ?? string.Empty,
                    DescriptionState = emptyState,
                    LexiconUsageState = emptyLexicon
                };
            }

            var appendTemplates = options?.AppendConversationTemplates ?? true;
            var descIn = options?.DescriptionState;
            var lexIn = options?.LexiconUsageState;
            var seed = options?.DescriptionSeed ?? 0;
            var usageState = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (options?.TemplateUsageState != null)
            {
                foreach (var kv in options.TemplateUsageState)
                    usageState[kv.Key] = kv.Value;
            }

            string resolved;
            Dictionary<string, HashSet<string>> descriptionState;
            Dictionary<string, int> lexiconUsage;

            var body = rawText ?? string.Empty;
            // TS resolveNarrativeDisplayTextTracked always expands here because a session
            // always has an events object; conditional prose ({?flag:…}) must work without entities.
            var tracked = NarrativeText.ExpandTemplateWithTracking(body, model, session, descIn, seed, lexIn);
            resolved = tracked.Text;
            descriptionState = tracked.DescriptionState;
            lexiconUsage = tracked.LexiconUsage;

            if (appendTemplates &&
                model.ConversationTemplates is { Count: > 0 } templates)
            {
                var matches = ConversationTemplateMatcher.FindMatchingTemplatesTracked(
                    templates, session, model, usageState, descriptionState, lexiconUsage, seed,
                    (d, l) => { descriptionState = d; lexiconUsage = l; });
                if (matches.Count > 0)
                {
                    // TS appendMatchingText: [text, ...expanded].filter(Boolean).join(' ')
                    resolved = string.Join(" ", new[] { resolved }.Concat(matches.Select(m => m.ExpandedText))
                        .Where(part => !string.IsNullOrEmpty(part)));
                    foreach (var match in matches)
                    {
                        usageState = ConversationTemplateMatcher.RecordTemplateUsage(usageState, match.TemplateId);
                    }
                }
            }

            return new ResolveNarrativeDisplayTextTrackedResult
            {
                Text = resolved,
                DescriptionState = descriptionState,
                TemplateUsageState = usageState,
                LexiconUsageState = lexiconUsage
            };
        }

        private static Dictionary<string, HashSet<string>> CloneDescriptionState(
            IReadOnlyDictionary<string, HashSet<string>>? src)
        {
            var d = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            if (src == null) return d;
            foreach (var kv in src)
                d[kv.Key] = new HashSet<string>(kv.Value, StringComparer.OrdinalIgnoreCase);
            return d;
        }
    }
}
