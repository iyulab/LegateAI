using System.Text.Json;

namespace LegateAI;

/// <summary>
/// A kind's record belongs to the agent revision that decided: a recheck or a correction counts for a revision only when the decision it is about was
/// taken under that revision's label (a decision without a label counts for a request without one). One rule, read by the placement and by the draw.
/// </summary>
internal static class AgentRevision
{
    /// <summary>The agent label of each decision in <paramref name="records"/>, by decision id; null for a decision without a label.</summary>
    public static Dictionary<string, string?> Labels(IEnumerable<JsonElement> records)
    {
        var labels = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var record in records)
        {
            if (record.ValueKind == JsonValueKind.Object && IsType(record, "decision")
                && record.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
            {
                labels[id.GetString()!] = record.TryGetProperty("agent", out var agent) && agent.ValueKind == JsonValueKind.String ? agent.GetString() : null;
            }
        }

        return labels;
    }

    /// <summary>Whether <paramref name="record"/> (a recheck or a correction) is about a decision in the history taken under <paramref name="agent"/>.</summary>
    public static bool About(JsonElement record, IReadOnlyDictionary<string, string?> labels, string? agent) =>
        record.TryGetProperty("decision", out var decision) && decision.ValueKind == JsonValueKind.String
        && labels.TryGetValue(decision.GetString()!, out var label) && label == agent;

    /// <summary>The judged rechecks of <paramref name="kind"/> whose decision was taken under <paramref name="agent"/>, in the order judged.</summary>
    public static List<(DateTimeOffset At, bool Agreed)> Judged(IEnumerable<JsonElement> records, string kind, string? agent, IReadOnlyDictionary<string, string?> labels) =>
        Judged(records, kind, labels).Where(j => j.Decision is not null && labels.TryGetValue(j.Decision, out var label) && label == agent).Select(j => (j.At, j.Agreed)).ToList();

    /// <summary>Every judged recheck of <paramref name="kind"/>, whatever revision, with the decision it is about (null when it names none), in the order judged.</summary>
    public static List<(DateTimeOffset At, bool Agreed, string? Decision)> Judged(IEnumerable<JsonElement> records, string kind, IReadOnlyDictionary<string, string?> labels) =>
        records
            .Where(r => r.ValueKind == JsonValueKind.Object && IsType(r, "recheck")
                && r.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String && k.GetString() == kind
                && r.TryGetProperty("second", out var second) && second.ValueKind == JsonValueKind.Object && second.TryGetProperty("judged_at", out _)
                && r.TryGetProperty("agreed", out var agreed) && agreed.ValueKind is JsonValueKind.True or JsonValueKind.False)
            .Select(r => (
                At: SchemaValidator.Time.Parse(r.GetProperty("second").GetProperty("judged_at").GetString()!),
                Agreed: r.GetProperty("agreed").GetBoolean(),
                Decision: r.TryGetProperty("decision", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null))
            .OrderBy(j => j.At)
            .ToList();

    private static bool IsType(JsonElement record, string type) =>
        record.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() == type;
}
