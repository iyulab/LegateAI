using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LegateAI;

/// <summary>One thing a record got wrong: where (a JSON pointer into the record) and what.</summary>
public sealed record SchemaError(string Path, string Message);

/// <summary>
/// Checks a JSON value against the specification's schemas (JSON Schema 2020-12).
/// </summary>
/// <remarks>
/// This is not a general JSON Schema engine. It implements the keywords the specification's schemas use and <b>refuses any other keyword</b>
/// (a schema that grows a keyword this engine does not know fails loudly instead of being checked less than it says). That keeps the
/// library free of package dependencies, and what it checks is exactly the schema files the specification publishes, embedded as-is.
/// Where a keyword is a pattern, <c>$</c> at the end means the end of the text, never «before a final newline» (as in ECMAScript).
/// </remarks>
public sealed class SchemaValidator
{
    private static readonly HashSet<string> Annotations = ["$schema", "$id", "$defs", "title", "description"];

    private readonly Dictionary<Uri, JsonElement> _documents;
    private readonly Dictionary<string, Regex> _patterns = [];

    private SchemaValidator(Dictionary<Uri, JsonElement> documents) => _documents = documents;

    /// <summary>The validator over the schemas that travel with this library (the files in the specification's <c>spec/</c> folder).</summary>
    public static SchemaValidator Default { get; } = LoadEmbedded();

    /// <summary>A validator over schema documents given directly (each must carry its <c>$id</c>). For tests of the engine itself.</summary>
    public static SchemaValidator FromDocuments(IEnumerable<string> schemaJson)
    {
        ArgumentNullException.ThrowIfNull(schemaJson);
        var documents = new Dictionary<Uri, JsonElement>();
        foreach (var json in schemaJson)
        {
            var root = JsonDocument.Parse(json).RootElement.Clone();
            if (!root.TryGetProperty("$id", out var id) || id.ValueKind != JsonValueKind.String)
            {
                throw new ArgumentException("A schema document needs an $id.", nameof(schemaJson));
            }

            documents[new Uri(id.GetString()!)] = root;
        }

        return new SchemaValidator(documents);
    }

    /// <summary>The schema identifier of a record type (<c>criterion</c>, <c>question</c>, <c>counsel</c>, <c>decision</c>, <c>recheck</c>, <c>correction</c>), or null.</summary>
    public static Uri? SchemaOf(string recordType) => recordType switch
    {
        "criterion" or "question" or "counsel" or "decision" or "recheck" or "correction" => new Uri($"{SpecBase}{recordType}.schema.json"),
        _ => null,
    };

    private const string SpecBase = "https://github.com/iyulab/LegateAI/spec/";

    private static SchemaValidator LoadEmbedded()
    {
        var assembly = typeof(SchemaValidator).Assembly;
        var documents = new Dictionary<Uri, JsonElement>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("spec/", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            var root = JsonDocument.Parse(stream).RootElement.Clone();
            documents[new Uri(root.GetProperty("$id").GetString()!)] = root;
        }

        return new SchemaValidator(documents);
    }

    /// <summary>Checks <paramref name="instance"/> against the schema identified by <paramref name="schemaId"/>. An empty list means it conforms.</summary>
    public IReadOnlyList<SchemaError> Validate(JsonElement instance, Uri schemaId)
    {
        ArgumentNullException.ThrowIfNull(schemaId);
        if (!_documents.TryGetValue(schemaId, out var schema))
        {
            throw new ArgumentException($"No schema {schemaId} is known.", nameof(schemaId));
        }

        var errors = new List<SchemaError>();
        Evaluate(schema, schemaId, instance, string.Empty, errors);
        return errors;
    }

    private void Evaluate(JsonElement schema, Uri document, JsonElement instance, string path, List<SchemaError> errors)
    {
        if (schema.ValueKind == JsonValueKind.True)
        {
            return;
        }

        if (schema.ValueKind == JsonValueKind.False)
        {
            errors.Add(new SchemaError(path, "nothing is allowed here"));
            return;
        }

        foreach (var keyword in schema.EnumerateObject())
        {
            var value = keyword.Value;
            switch (keyword.Name)
            {
                case var name when Annotations.Contains(name):
                    break;
                case "$ref":
                    var (target, targetDocument) = Resolve(value.GetString()!, document);
                    Evaluate(target, targetDocument, instance, path, errors);
                    break;
                case "type":
                    if (!HasType(instance, value.GetString()!))
                    {
                        errors.Add(new SchemaError(path, $"must be of type {value.GetString()}"));
                    }

                    break;
                case "const":
                    if (!Equal(instance, value))
                    {
                        errors.Add(new SchemaError(path, $"must be {value.GetRawText()}"));
                    }

                    break;
                case "enum":
                    if (!value.EnumerateArray().Any(candidate => Equal(instance, candidate)))
                    {
                        errors.Add(new SchemaError(path, $"must be one of {value.GetRawText()}"));
                    }

                    break;
                case "properties":
                    if (instance.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var property in value.EnumerateObject())
                        {
                            if (instance.TryGetProperty(property.Name, out var member))
                            {
                                Evaluate(property.Value, document, member, $"{path}/{Escape(property.Name)}", errors);
                            }
                        }
                    }

                    break;
                case "required":
                    if (instance.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var required in value.EnumerateArray())
                        {
                            if (!instance.TryGetProperty(required.GetString()!, out _))
                            {
                                errors.Add(new SchemaError(path, $"is missing «{required.GetString()}»"));
                            }
                        }
                    }

                    break;
                case "additionalProperties":
                    if (instance.ValueKind == JsonValueKind.Object)
                    {
                        var declared = schema.TryGetProperty("properties", out var props)
                            ? props.EnumerateObject().Select(p => p.Name).ToHashSet(StringComparer.Ordinal)
                            : [];
                        foreach (var member in instance.EnumerateObject().Where(m => !declared.Contains(m.Name)))
                        {
                            Evaluate(value, document, member.Value, $"{path}/{Escape(member.Name)}", errors);
                            if (value.ValueKind == JsonValueKind.False)
                            {
                                // Evaluate said «nothing is allowed here» at the member's path; say it as the schema means it.
                                errors[^1] = new SchemaError($"{path}/{Escape(member.Name)}", "is not a field of this record");
                            }
                        }
                    }

                    break;
                case "items":
                    if (instance.ValueKind == JsonValueKind.Array)
                    {
                        var index = 0;
                        foreach (var item in instance.EnumerateArray())
                        {
                            Evaluate(value, document, item, $"{path}/{index++}", errors);
                        }
                    }

                    break;
                case "minItems":
                    if (instance.ValueKind == JsonValueKind.Array && instance.GetArrayLength() < value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"needs at least {value.GetInt32()} entries"));
                    }

                    break;
                case "maxItems":
                    if (instance.ValueKind == JsonValueKind.Array && instance.GetArrayLength() > value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"allows at most {value.GetInt32()} entries"));
                    }

                    break;
                case "uniqueItems":
                    if (value.GetBoolean() && instance.ValueKind == JsonValueKind.Array)
                    {
                        var items = instance.EnumerateArray().ToList();
                        if (items.Where((a, i) => items.Skip(i + 1).Any(b => Equal(a, b))).Any())
                        {
                            errors.Add(new SchemaError(path, "must not repeat an entry"));
                        }
                    }

                    break;
                case "minLength":
                    if (instance.ValueKind == JsonValueKind.String && Length(instance) < value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"needs at least {value.GetInt32()} characters"));
                    }

                    break;
                case "maxLength":
                    if (instance.ValueKind == JsonValueKind.String && Length(instance) > value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"allows at most {value.GetInt32()} characters"));
                    }

                    break;
                case "pattern":
                    if (instance.ValueKind == JsonValueKind.String && !PatternFor(value.GetString()!).IsMatch(instance.GetString()!))
                    {
                        errors.Add(new SchemaError(path, $"does not match {value.GetString()}"));
                    }

                    break;
                case "format":
                    if (instance.ValueKind == JsonValueKind.String && !FormatHolds(value.GetString()!, instance.GetString()!))
                    {
                        errors.Add(new SchemaError(path, $"is not a valid {value.GetString()}"));
                    }

                    break;
                case "minimum":
                    if (instance.ValueKind == JsonValueKind.Number && instance.GetDouble() < value.GetDouble())
                    {
                        errors.Add(new SchemaError(path, $"must be at least {value.GetRawText()}"));
                    }

                    break;
                case "maximum":
                    if (instance.ValueKind == JsonValueKind.Number && instance.GetDouble() > value.GetDouble())
                    {
                        errors.Add(new SchemaError(path, $"must be at most {value.GetRawText()}"));
                    }

                    break;
                case "exclusiveMinimum":
                    if (instance.ValueKind == JsonValueKind.Number && instance.GetDouble() <= value.GetDouble())
                    {
                        errors.Add(new SchemaError(path, $"must be more than {value.GetRawText()}"));
                    }

                    break;
                case "minProperties":
                    if (instance.ValueKind == JsonValueKind.Object && instance.EnumerateObject().Count() < value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"needs at least {value.GetInt32()} fields"));
                    }

                    break;
                case "maxProperties":
                    if (instance.ValueKind == JsonValueKind.Object && instance.EnumerateObject().Count() > value.GetInt32())
                    {
                        errors.Add(new SchemaError(path, $"allows at most {value.GetInt32()} fields"));
                    }

                    break;
                case "dependentRequired":
                    if (instance.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var dependency in value.EnumerateObject().Where(d => instance.TryGetProperty(d.Name, out _)))
                        {
                            foreach (var needed in dependency.Value.EnumerateArray().Where(n => !instance.TryGetProperty(n.GetString()!, out _)))
                            {
                                errors.Add(new SchemaError(path, $"«{dependency.Name}» needs «{needed.GetString()}»"));
                            }
                        }
                    }

                    break;
                case "allOf":
                    foreach (var part in value.EnumerateArray())
                    {
                        Evaluate(part, document, instance, path, errors);
                    }

                    break;
                case "not":
                    var forbidden = new List<SchemaError>();
                    Evaluate(value, document, instance, path, forbidden);
                    if (forbidden.Count == 0)
                    {
                        errors.Add(new SchemaError(path, $"must not satisfy {value.GetRawText()}"));
                    }

                    break;
                case "if":
                    var condition = new List<SchemaError>();
                    Evaluate(value, document, instance, path, condition);
                    var branch = condition.Count == 0 ? "then" : "else";
                    if (schema.TryGetProperty(branch, out var chosen))
                    {
                        Evaluate(chosen, document, instance, path, errors);
                    }

                    break;
                case "then" or "else":
                    break; // evaluated with their «if»
                default:
                    throw new NotSupportedException($"The keyword «{keyword.Name}» is not one this engine implements; it will not check a schema less than it says.");
            }
        }
    }

    private (JsonElement Schema, Uri Document) Resolve(string reference, Uri current)
    {
        var target = new Uri(current, reference);
        var document = new Uri(target.GetLeftPart(UriPartial.Path));
        if (!_documents.TryGetValue(document, out var root))
        {
            throw new InvalidOperationException($"The reference {reference} names a document, {document}, that is not known.");
        }

        var fragment = Uri.UnescapeDataString(target.Fragment.TrimStart('#'));
        var node = root;
        foreach (var segment in fragment.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = segment.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
            if (!node.TryGetProperty(key, out node))
            {
                throw new InvalidOperationException($"The reference {reference} points at nothing ({segment}).");
            }
        }

        return (node, document);
    }

    private Regex PatternFor(string pattern)
    {
        if (!_patterns.TryGetValue(pattern, out var regex))
        {
            // ECMAScript's «$» is the end of the text; .NET's also matches before a final newline, which would let «abc\n» through a pattern meant to refuse it.
            var anchored = pattern.EndsWith('$') && !pattern.EndsWith("\\$", StringComparison.Ordinal) ? string.Concat(pattern.AsSpan(0, pattern.Length - 1), "\\z") : pattern;
            regex = new Regex(anchored, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            _patterns[pattern] = regex;
        }

        return regex;
    }

    private static bool HasType(JsonElement value, string type) => type switch
    {
        "object" => value.ValueKind == JsonValueKind.Object,
        "array" => value.ValueKind == JsonValueKind.Array,
        "string" => value.ValueKind == JsonValueKind.String,
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "null" => value.ValueKind == JsonValueKind.Null,
        "number" => value.ValueKind == JsonValueKind.Number,
        "integer" => value.ValueKind == JsonValueKind.Number && (value.TryGetInt64(out _) || value.GetDouble() % 1 == 0),
        _ => throw new NotSupportedException($"The type «{type}» is not one this engine implements."),
    };

    private static bool Equal(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
        {
            return false;
        }

        return a.ValueKind switch
        {
            JsonValueKind.String => a.GetString() == b.GetString(),
            JsonValueKind.Number => a.GetDouble() == b.GetDouble(),
            JsonValueKind.Object => a.EnumerateObject().Count() == b.EnumerateObject().Count()
                && a.EnumerateObject().All(p => b.TryGetProperty(p.Name, out var other) && Equal(p.Value, other)),
            JsonValueKind.Array => a.GetArrayLength() == b.GetArrayLength() && a.EnumerateArray().Zip(b.EnumerateArray(), Equal).All(same => same),
            _ => true,
        };
    }

    /// <summary>The length of a string in characters as JSON Schema counts them: Unicode code points, not UTF-16 units.</summary>
    private static int Length(JsonElement text) => text.GetString()!.EnumerateRunes().Count();

    private static bool FormatHolds(string format, string text) => format switch
    {
        "date-time" => Time.TryParse(text, out _),
        _ => throw new NotSupportedException($"The format «{format}» is not one this engine implements."),
    };

    private static string Escape(string name) => name.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    internal static class Time
    {
        private static readonly string[] Formats = ["yyyy-MM-dd'T'HH:mm:ssK", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK"];

        /// <summary>RFC 3339 date-time: «T» between date and time, seconds present, a zone (Z or ±hh:mm).</summary>
        public static bool TryParse(string text, out DateTimeOffset value)
        {
            // «K» also accepts a time with no zone at all (read in the local zone), which RFC 3339 does not: the zone is required.
            var zoned = text.EndsWith('Z') || (text.Length > 6 && text[^6] is '+' or '-' && text[^3] == ':');
            value = default;
            return zoned && DateTimeOffset.TryParseExact(text, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
        }

        /// <summary>Parses a time already known to be an RFC 3339 date-time.</summary>
        public static DateTimeOffset Parse(string text) =>
            TryParse(text, out var value) ? value : throw new FormatException($"«{text}» is not an RFC 3339 date-time.");
    }
}
