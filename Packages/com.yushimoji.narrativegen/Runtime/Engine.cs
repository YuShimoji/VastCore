using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using NarrativeGen.Serialization;

namespace NarrativeGen
{
    /// <summary>
    /// Provides core functionality for loading models and executing narrative sessions.
    /// </summary>
    public static class Engine
    {
        private static bool _initialized;

        private static void EnsureInitialized()
        {
            if (_initialized) return;
            _initialized = true;
            InferenceRegistry.RegisterBuiltins();
        }

        /// <summary>
        /// Deserializes and validates a <see cref="NarrativeModel"/> from JSON.
        /// </summary>
        public static NarrativeModel LoadModel(string json)
        {
            EnsureInitialized();
            var settings = JsonSettings.Create();
            var model = JsonConvert.DeserializeObject<NarrativeModel>(json, settings)
                        ?? throw new ArgumentException("Failed to parse NarrativeModel JSON");
            model.Validate();
            return model;
        }

        /// <summary>
        /// Creates a new runtime session using the model's initial state.
        /// </summary>
        public static Runtime.Session StartSession(NarrativeModel model)
        {
            EnsureInitialized();
            var session = new Runtime.Session(
                model.StartNode,
                model.InitialFlags ?? new Dictionary<string, bool>(),
                model.InitialResources ?? new Dictionary<string, double>(),
                variables: model.InitialVariables,
                inventory: new List<string>(),
                time: 0,
                events: null
            );
            return CharacterKnowledge.ApplyPerceptionPolicies(session, model);
        }

        /// <summary>
        /// Resolves the set of choices currently available for the session's active node.
        /// </summary>
        public static IReadOnlyList<Choice> GetAvailableChoices(Runtime.Session session, NarrativeModel model)
        {
            EnsureInitialized();
            var node = model.Nodes[session.CurrentNodeId];
            var choices = node.Choices ?? new List<Choice>();
            var context = EvaluationContext.FromSession(session, model);
            return choices.Where(c => EvaluateConditions(c.Conditions, context)).ToList();
        }

        /// <summary>
        /// Applies the specified choice, returning a new session state.
        /// </summary>
        public static Runtime.Session ApplyChoice(Runtime.Session session, NarrativeModel model, string choiceId)
        {
            EnsureInitialized();
            var node = model.Nodes[session.CurrentNodeId];
            var choice = (node.Choices ?? new List<Choice>()).FirstOrDefault(c => c.Id == choiceId)
                         ?? throw new ArgumentException($"Choice '{choiceId}' not found at node '{node.Id}'");

            var context = EvaluationContext.FromSession(session, model);
            if (!EvaluateConditions(choice.Conditions, context))
                throw new InvalidOperationException($"Choice '{choiceId}' is not available in current session");

            var registry = InferenceRegistry.Instance;
            var current = session;

            if (choice.Effects != null)
            {
                foreach (var eff in choice.Effects)
                {
                    current = registry.ApplyEffect(eff, current, model);
                }
            }

            // Apply target navigation (unless a goto effect already changed the node)
            var hasGoto = choice.Effects?.Any(e => e is GotoEffect) ?? false;
            if (!hasGoto)
            {
                var resolvedTarget = string.IsNullOrWhiteSpace(choice.Target) ? node.Id : choice.Target;
                if (string.IsNullOrWhiteSpace(resolvedTarget))
                    throw new ArgumentException("Target node id cannot be null or whitespace", nameof(choiceId));
                if (!model.Nodes.ContainsKey(resolvedTarget!))
                    throw new ArgumentException($"Target node '{resolvedTarget}' not found in model", nameof(choiceId));
                current = current.With(currentNodeId: resolvedTarget);
            }

            current = CharacterKnowledge.ApplyPerceptionPolicies(current, model);
            current = current.With(time: current.Time + 1);
            return current;
        }

        private static bool EvaluateConditions(List<Condition>? conditions, EvaluationContext context)
        {
            if (conditions == null || conditions.Count == 0) return true;
            var registry = InferenceRegistry.Instance;
            return conditions.All(c => registry.EvaluateCondition(c, context));
        }

        /// <summary>
        /// Serializes a runtime session to JSON for persistence (flags, resources, variables, inventory, time, node).
        /// </summary>
        public static string Serialize(Runtime.Session session)
        {
            EnsureInitialized();
            var snap = SessionSnapshot.FromSession(session);
            return JsonConvert.SerializeObject(snap, SessionJsonSettings());
        }

        /// <summary>
        /// Restores a session previously written with <see cref="Serialize"/>.
        /// </summary>
        public static Runtime.Session Deserialize(string json)
        {
            EnsureInitialized();
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Session JSON cannot be null or empty", nameof(json));

            var snap = JsonConvert.DeserializeObject<SessionSnapshot>(json, SessionJsonSettings())
                       ?? throw new ArgumentException("Failed to parse session JSON", nameof(json));

            if (string.IsNullOrWhiteSpace(snap.CurrentNodeId))
                throw new ArgumentException("Session JSON missing currentNodeId", nameof(json));

            return snap.ToSession();
        }

        private static JsonSerializerSettings SessionJsonSettings()
        {
            return new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore,
                MissingMemberHandling = MissingMemberHandling.Ignore
            };
        }
    }
}
