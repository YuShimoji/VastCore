using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NarrativeGen.Serialization
{
    /// <summary>
    /// Provides helpers for configuring JSON serialization across NarrativeGen components.
    /// </summary>
    public static class JsonSettings
    {
        /// <summary>
        /// Creates serializer settings with NarrativeGen converters registered.
        /// </summary>
        /// <returns>Configured <see cref="JsonSerializerSettings"/>.</returns>
        public static JsonSerializerSettings Create()
        {
            var s = new JsonSerializerSettings
            {
                MissingMemberHandling = MissingMemberHandling.Error,
                NullValueHandling = NullValueHandling.Ignore
            };
            s.Converters.Add(new ConditionConverter());
            s.Converters.Add(new EffectConverter());
            s.Converters.Add(new ParaphraseVariantConverter());
            return s;
        }
    }

    /// <summary>
    /// Handles polymorphic serialization for condition types.
    /// </summary>
    public class ConditionConverter : JsonConverter
    {
        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override bool CanConvert(Type objectType) => typeof(Condition).IsAssignableFrom(objectType);

        /// <inheritdoc />
        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            var jo = JObject.Load(reader);
            var type = jo["type"]?.Value<string>() ?? string.Empty;
            Condition result = type switch
            {
                "flag" => new FlagCondition(),
                "resource" => new ResourceCondition(),
                "variable" => new VariableCondition(),
                "property" => new PropertyCondition(),
                "hasItem" => new HasItemCondition(),
                "hasEvent" => new HasEventCondition(),
                "timeWindow" => new TimeWindowCondition(),
                "knowledgeRule" => new KnowledgeRuleCondition(),
                "and" => new AndCondition(),
                "or" => new OrCondition(),
                "not" => new NotCondition(),
                _ => throw new JsonSerializationException($"Unknown condition type '{type}'")
            };
            serializer.Populate(jo.CreateReader(), result);
            return result;
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is null)
            {
                writer.WriteNull();
                return;
            }
            JObject.FromObject(value, serializer).WriteTo(writer);
        }
    }

    /// <summary>
    /// Handles polymorphic serialization for effect types.
    /// </summary>
    public class EffectConverter : JsonConverter
    {
        /// <inheritdoc />
        public override bool CanWrite => false;

        /// <inheritdoc />
        public override bool CanConvert(Type objectType) => typeof(Effect).IsAssignableFrom(objectType);

        /// <inheritdoc />
        public override object ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            var jo = JObject.Load(reader);
            var type = jo["type"]?.Value<string>() ?? string.Empty;
            Effect result = type switch
            {
                "setFlag" => new SetFlagEffect(),
                "addResource" => new AddResourceEffect(),
                "setVariable" => new SetVariableEffect(),
                "modifyVariable" => new ModifyVariableEffect(),
                "addItem" => new AddItemEffect(),
                "removeItem" => new RemoveItemEffect(),
                "goto" => new GotoEffect(),
                "createEvent" => new CreateEventEffect(),
                "perceiveEntity" => new PerceiveEntityEffect(),
                _ => throw new JsonSerializationException($"Unknown effect type '{type}'")
            };
            serializer.Populate(jo.CreateReader(), result);
            return result;
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is null)
            {
                writer.WriteNull();
                return;
            }
            JObject.FromObject(value, serializer).WriteTo(writer);
        }
    }

    /// <summary>
    /// Deserializes string or object entries in <c>paraphraseLexicon</c>.
    /// </summary>
    public class ParaphraseVariantConverter : JsonConverter
    {
        /// <inheritdoc />
        public override bool CanConvert(Type objectType) => objectType == typeof(ParaphraseVariant);

        /// <inheritdoc />
        public override object? ReadJson(JsonReader reader, Type objectType, object? existingValue, JsonSerializer serializer)
        {
            if (reader.TokenType == JsonToken.Null) return null;
            if (reader.TokenType == JsonToken.String)
            {
                return new ParaphraseVariant { Text = Convert.ToString(reader.Value) ?? string.Empty };
            }
            var jo = JObject.Load(reader);
            var variant = new ParaphraseVariant
            {
                Text = jo["text"]?.Value<string>() ?? string.Empty,
                Weight = jo["weight"]?.Value<double?>()
            };
            if (jo["match"] is JObject matchObj)
            {
                variant.Match = new System.Collections.Generic.Dictionary<string, object>();
                foreach (var prop in matchObj.Properties())
                {
                    var val = prop.Value.Type switch
                    {
                        JTokenType.Boolean => (object)prop.Value.Value<bool>(),
                        JTokenType.Integer => prop.Value.Value<long>(),
                        JTokenType.Float => prop.Value.Value<double>(),
                        _ => prop.Value.Value<string>() ?? string.Empty
                    };
                    variant.Match[prop.Name] = val;
                }
            }
            return variant;
        }

        /// <inheritdoc />
        public override void WriteJson(JsonWriter writer, object? value, JsonSerializer serializer)
        {
            if (value is not ParaphraseVariant v)
            {
                writer.WriteNull();
                return;
            }
            if ((v.Match == null || v.Match.Count == 0) && !v.Weight.HasValue)
            {
                writer.WriteValue(v.Text);
                return;
            }
            writer.WriteStartObject();
            writer.WritePropertyName("text");
            writer.WriteValue(v.Text);
            if (v.Match != null && v.Match.Count > 0)
            {
                writer.WritePropertyName("match");
                serializer.Serialize(writer, v.Match);
            }
            if (v.Weight.HasValue)
            {
                writer.WritePropertyName("weight");
                writer.WriteValue(v.Weight.Value);
            }
            writer.WriteEndObject();
        }
    }
}
