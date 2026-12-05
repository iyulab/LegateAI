using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LegateAI;

/// <summary>
/// The parameters of the draw rate — the adopter's to set. The method's starting position is a small rate that falls as agreement is shown and rises
/// on disagreement, always recorded; these numbers are how small, how fast, and how far.
/// </summary>
/// <param name="Base">The rate for a kind with no recheck judged yet, and the rate agreement brings down from.</param>
/// <param name="Floor">The rate never falls below this — a kind that always agreed is still sampled.</param>
/// <param name="Ceiling">The rate never rises above this (1 draws every decision).</param>
/// <param name="Window">How many of the latest judged rechecks of the kind count for «disagreed lately».</param>
public sealed record DrawPolicy(double Base = 0.2, double Floor = 0.02, double Ceiling = 1.0, int Window = 5);

/// <summary>What a draw decided and how: the rate it used, the method in words (so the draw can be repeated), and — when drawn — the recheck record.</summary>
public sealed record DrawOutcome(bool Drawn, double Probability, string Method, JsonObject? Recheck);

/// <summary>
/// Draws decisions for blind re-judgment: a share of the decisions the agent settled (alone or provisionally) is picked deterministically, with the probability recorded
/// first. The draw is the adopter's (it holds the key), never the agent's, so the agent cannot know which decisions will be looked at again.
/// </summary>
public static class RecheckDraw
{
    /// <summary>The method as the recheck records it, so anyone with the key can repeat the draw.</summary>
    public const string Method = "HMAC-SHA256 of the decision id under the adopter's key; the first 8 bytes as a fraction of 2^64 below the probability";

    /// <summary>
    /// The rate for a kind from the rechecks already judged: <c>Base × 2^(disagreements among the latest Window) ÷ (1 + the run of agreements that ended
    /// the history)</c>, held between Floor and Ceiling. Only the judged rechecks of the kind whose decision — present in the history — was taken by the
    /// agent revision in force count (a decision without a label counts for a request without one): a new revision begins the rate anew, as it begins
    /// its placement evidence anew. Rechecks not yet judged, of other kinds, or of other revisions do not count. A judged recheck of the kind whose decision
    /// the history does not carry is refused rather than dropped: its revision cannot be read, and dropping it would silently lose a disagreement.
    /// </summary>
    /// <param name="history">The records so far: the decisions (for their agent label) and the rechecks.</param>
    /// <param name="kind">The kind whose rate is read.</param>
    /// <param name="agent">The label of the agent revision in force, or null when the adopter keeps none.</param>
    /// <param name="policy">The rate parameters.</param>
    public static double RateFor(IEnumerable<JsonElement> history, string kind, string? agent, DrawPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(policy);
        var records = history.ToList();
        var labels = AgentRevision.Labels(records);
        var orphans = AgentRevision.Judged(records, kind, labels).Where(j => j.Decision is null || !labels.ContainsKey(j.Decision)).ToList();
        if (orphans.Count > 0)
        {
            throw new ArgumentException($"A judged recheck of «{kind}» is about decision «{orphans[0].Decision}», which the history does not carry — the rate reads the decisions for their agent revision.", nameof(history));
        }

        var judged = AgentRevision.Judged(records, kind, agent, labels).Select(j => j.Agreed).ToList();
        var recent = judged.TakeLast(Math.Max(1, policy.Window)).Count(agreed => !agreed);
        var streak = 0;
        for (var i = judged.Count - 1; i >= 0 && judged[i]; i--)
        {
            streak++;
        }

        var rate = policy.Base * Math.Pow(2, recent) / (1 + streak);
        return Math.Clamp(rate, policy.Floor, policy.Ceiling);
    }

    /// <summary>Whether <paramref name="decisionId"/> falls below <paramref name="probability"/> under <paramref name="key"/> — the draw itself, repeatable.</summary>
    public static bool Falls(ReadOnlySpan<byte> key, string decisionId, double probability)
    {
        ArgumentNullException.ThrowIfNull(decisionId);
        if (key.IsEmpty)
        {
            throw new ArgumentException("A draw needs the adopter's key.", nameof(key));
        }

        var mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(decisionId));
        var fraction = BitConverter.ToUInt64(mac, 0) / 18446744073709551616.0;
        return fraction < probability;
    }

    /// <summary>
    /// Draws one decision. Only a decision the agent settled — alone, or provisionally — is drawn (a recheck of an asked decision would compare the owner with themselves). A provisional decision is drawn too because a kind that is not yet alone has no other way to show agreement: its second judgment is the owner's, made before seeing the recommendation the agent acted on. When it is
    /// drawn, the returned recheck record is valid against the schema and carries the probability and the method recorded before any judgment.
    /// </summary>
    /// <param name="decision">The decision record.</param>
    /// <param name="history">The records so far — the decisions and their rechecks; only the rechecks of the decision's kind whose decision was taken by the same agent revision count for the rate.</param>
    /// <param name="key">The adopter's key for the draw.</param>
    /// <param name="at">When the draw is made (RFC 3339) — given, never read from a clock, so a draw can be replayed.</param>
    /// <param name="recheckId">The id the recheck record gets.</param>
    /// <param name="policy">The rate parameters.</param>
    public static DrawOutcome Draw(JsonElement decision, IEnumerable<JsonElement> history, ReadOnlySpan<byte> key, string at, string recheckId, DrawPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(recheckId);
        ArgumentNullException.ThrowIfNull(policy);
        if (decision.ValueKind != JsonValueKind.Object || decision.TryGetProperty("type", out var type) is false || type.GetString() != "decision")
        {
            throw new ArgumentException("Only a decision record can be drawn.", nameof(decision));
        }

        if (!decision.TryGetProperty("weight", out var weight) || weight.GetString() is not ("alone" or "provisional"))
        {
            throw new ArgumentException("Only a decision settled alone or provisionally is drawn for a recheck.", nameof(decision));
        }

        if (RecordLog.ValidateRecord(decision).Count > 0)
        {
            throw new ArgumentException("The decision is not a valid record.", nameof(decision));
        }

        if (!SchemaValidator.Time.TryParse(at, out _))
        {
            throw new ArgumentException("The time of the draw is not an RFC 3339 date-time.", nameof(at));
        }

        var kind = decision.GetProperty("kind").GetString()!;
        var id = decision.GetProperty("id").GetString()!;
        var agent = decision.TryGetProperty("agent", out var label) && label.ValueKind == JsonValueKind.String ? label.GetString() : null;
        var probability = RateFor(history, kind, agent, policy);
        if (!Falls(key, id, probability))
        {
            return new DrawOutcome(false, probability, Method, null);
        }

        var recheck = new JsonObject
        {
            ["spec"] = decision.GetProperty("spec").GetString(),
            ["type"] = "recheck",
            ["id"] = recheckId,
            ["decision"] = id,
            ["kind"] = kind,
            ["draw"] = new JsonObject
            {
                ["probability"] = Math.Round(probability, 6),
                ["drawn_at"] = at,
                ["method"] = Method,
            },
            ["blind"] = true,
        };
        using var check = JsonDocument.Parse(recheck.ToJsonString());
        var problems = RecordLog.ValidateRecord(check.RootElement);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"The recheck made is not valid: {problems[0].Path} {problems[0].Message} (the recheck id?)");
        }

        return new DrawOutcome(true, probability, Method, recheck);
    }

    internal static string Format(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
