using System.Text.Json;

namespace LegateAI;

/// <summary>The weights a decision can be placed on, from the least to the most autonomous.</summary>
public enum Weight
{
    /// <summary>The agent lays out options and recommends; the owner chooses.</summary>
    Ask = 0,

    /// <summary>The agent acts on its own recommendation, with the way back written; the owner corrects or confirms later.</summary>
    Provisional = 1,

    /// <summary>The agent decides and acts, and tells the owner afterwards.</summary>
    Alone = 2,
}

/// <summary>
/// The parameters of what a kind of decision must show to settle alone — the adopter's to set. The method's starting position: a high bar and a minimum
/// sample, held as configuration rather than constants, to be tuned against real corrections.
/// </summary>
/// <param name="Threshold">The lower confidence bound of the agreement rate that earns alone.</param>
/// <param name="MinSamples">How many judged rechecks must have been made since the last disagreement, and lie in the window.</param>
/// <param name="Window">How many of the latest judged rechecks of the kind are weighed.</param>
/// <param name="Z">The one-sided normal quantile of the confidence (1.645 is 95%).</param>
public sealed record PlacementPolicy(double Threshold = 0.85, int MinSamples = 20, int Window = 30, double Z = 1.6448536269514722)
{
    internal void Validate()
    {
        if (!(Threshold is > 0 and <= 1))
        {
            throw new ArgumentException("The threshold is a rate above 0 and at most 1.", nameof(Threshold));
        }

        if (MinSamples < 1)
        {
            throw new ArgumentException("A minimum sample is at least 1.", nameof(MinSamples));
        }

        if (Window < MinSamples)
        {
            throw new ArgumentException("The window cannot be smaller than the minimum sample, or a kind could never earn.", nameof(Window));
        }

        if (!(Z > 0))
        {
            throw new ArgumentException("The confidence quantile is above 0.", nameof(Z));
        }
    }
}

/// <summary>What a kind's record shows (the shape of <c>placement.evidence</c> in a decision).</summary>
/// <param name="N">Judged rechecks in the window.</param>
/// <param name="Agreed">Of those, how many agreed.</param>
/// <param name="Fresh">Judged rechecks since the last disagreement (all of them when there was none).</param>
/// <param name="Lower">The lower confidence bound of the agreement rate over the window.</param>
/// <param name="Threshold">The bar it is held against.</param>
/// <param name="MinSamples">The minimum sample it is held against.</param>
public sealed record PlacementEvidence(int N, int Agreed, int Fresh, double Lower, double Threshold, int MinSamples);

/// <summary>Where a decision is placed and why: the weight, the reasons in a fixed vocabulary, and the evidence when the kind's record was read.</summary>
public sealed record PlacementResult(Weight Weight, IReadOnlyList<string> Reasons, PlacementEvidence? Evidence)
{
    /// <summary>The weight as the records spell it.</summary>
    public string WeightName => Placement.Name(Weight);
}

/// <summary>
/// Places a decision on a weight: the floor first, then the criteria, then what the kind has earned. The place is the lowest of what the floor, the
/// criteria's caps and the kind's record allow — <c>weight = min(floor, cap, earned)</c> — except that an owner's grant lets a kind settle alone above
/// the floor without a record.
/// </summary>
/// <remarks>
/// Deterministic: the same inputs give the same place and the same reasons. It reads only records and parameters — no clock, no key, no state.
/// What a kind has earned is read from the judged rechecks of that kind whose decision was taken by the agent revision in force (a decision without a
/// revision label counts for a request without one). Agreement comes from blind rechecks only: an approval is
/// not a second judgment. A disagreement — or an owner's correction of a decision the agent settled alone — narrows at once and restarts the count: a kind
/// must show <see cref="PlacementPolicy.MinSamples"/> judged rechecks after the latest of them before it can settle alone again, and its lower bound over
/// the window must still clear the bar. A correction is never agreement, and never lowers a grant.
/// </remarks>
public static class Placement
{
    /// <summary>The weight as the records spell it.</summary>
    public static string Name(Weight weight) => weight switch
    {
        Weight.Ask => "ask",
        Weight.Provisional => "provisional",
        _ => "alone",
    };

    /// <summary>The lower end of the Wilson score interval for <paramref name="agreed"/> of <paramref name="n"/> at the quantile <paramref name="z"/>; 0 for no comparisons.</summary>
    public static double WilsonLower(int agreed, int n, double z)
    {
        if (n <= 0)
        {
            return 0;
        }

        var p = (double)agreed / n;
        var z2 = z * z;
        var centre = p + (z2 / (2.0 * n));
        var margin = z * Math.Sqrt((p * (1 - p) / n) + (z2 / (4.0 * n * n)));
        return Math.Max(0, (centre - margin) / (1 + (z2 / n)));
    }

    /// <summary>
    /// Places one decision.
    /// </summary>
    /// <param name="kind">The kind of the decision (the adopter's).</param>
    /// <param name="floor">How the decision reads against the floor.</param>
    /// <param name="history">The records so far: criteria, decisions and rechecks (anything else is ignored).</param>
    /// <param name="agent">The label of the agent revision in force, or null when the adopter keeps none.</param>
    /// <param name="policy">What a kind must show to settle alone.</param>
    /// <param name="criteriaInConflict">Whether the adopter found the criteria covering this kind in conflict (statements are read by people; the implementation cannot compare them).</param>
    public static PlacementResult Place(string kind, FloorReading floor, IEnumerable<JsonElement> history, string? agent, PlacementPolicy policy, bool criteriaInConflict = false)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(floor);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(policy);
        policy.Validate();

        var verdict = Floor.Judge(floor);
        if (!verdict.PermitsAlone)
        {
            return new PlacementResult(Weight.Ask, verdict.Reasons, null);
        }

        var records = history.Where(r => r.ValueKind == JsonValueKind.Object && r.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String).ToList();
        var covering = CoveringCriteria(records, kind);
        if (covering.Count == 0)
        {
            return new PlacementResult(Weight.Ask, ["no_criterion"], null);
        }

        if (criteriaInConflict)
        {
            return new PlacementResult(Weight.Ask, ["criteria_conflict"], null);
        }

        var (evidence, narrowedByCorrection) = ReadEvidence(records, kind, agent, policy);
        var cap = covering.Select(c => c.Cap).Where(c => c is not null).Select(c => c!.Value).DefaultIfEmpty(Weight.Alone).Min();
        var granted = covering.Any(c => c.Grant);
        var earned = evidence.Fresh >= policy.MinSamples && evidence.N >= policy.MinSamples && evidence.Lower >= policy.Threshold;

        (Weight Weight, string Reason) basis = granted ? (Weight.Alone, "grant") : earned ? (Weight.Alone, "earned") : (Weight.Provisional, narrowedByCorrection ? "corrected" : "not_earned");
        return cap < basis.Weight
            ? new PlacementResult(cap, ["cap"], evidence)
            : new PlacementResult(basis.Weight, [basis.Reason], evidence);
    }

    private sealed record Covering(Weight? Cap, bool Grant);

    // The latest version of each criterion that covers the kind and still stands (active or an exception).
    private static List<Covering> CoveringCriteria(List<JsonElement> records, string kind)
    {
        var latest = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var record in records.Where(r => r.GetProperty("type").GetString() == "criterion"))
        {
            if (!record.TryGetProperty("id", out var id) || !record.TryGetProperty("version", out var version) || !version.TryGetInt32(out var number))
            {
                continue;
            }

            var key = id.GetString()!;
            if (!latest.TryGetValue(key, out var held) || held.GetProperty("version").GetInt32() < number)
            {
                latest[key] = record;
            }
        }

        var result = new List<Covering>();
        foreach (var criterion in latest.Values)
        {
            var status = criterion.TryGetProperty("status", out var s) ? s.GetString() : null;
            if (status is not ("active" or "exception")
                || !criterion.TryGetProperty("covers", out var covers) || covers.ValueKind != JsonValueKind.Array
                || !covers.EnumerateArray().Any(k => k.ValueKind == JsonValueKind.String && k.GetString() == kind))
            {
                continue;
            }

            Weight? cap = null;
            var grant = false;
            if (criterion.TryGetProperty("weight", out var weight) && weight.ValueKind == JsonValueKind.Object)
            {
                if (weight.TryGetProperty("cap", out var c) && c.ValueKind == JsonValueKind.String)
                {
                    cap = c.GetString() == "ask" ? Weight.Ask : Weight.Provisional;
                }

                grant = weight.TryGetProperty("grant", out var g) && g.ValueKind == JsonValueKind.String && g.GetString() == "alone";
            }

            result.Add(new Covering(cap, grant));
        }

        return result;
    }

    private static (PlacementEvidence Evidence, bool NarrowedByCorrection) ReadEvidence(List<JsonElement> records, string kind, string? agent, PlacementPolicy policy)
    {
        var labels = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var decision in records.Where(r => r.GetProperty("type").GetString() == "decision" && r.TryGetProperty("id", out _)))
        {
            labels[decision.GetProperty("id").GetString()!] = decision.TryGetProperty("agent", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        }

        var judged = records
            .Where(r => r.GetProperty("type").GetString() == "recheck"
                && r.TryGetProperty("kind", out var k) && k.GetString() == kind
                && r.TryGetProperty("second", out var second) && second.TryGetProperty("judged_at", out _)
                && r.TryGetProperty("agreed", out var agreed) && agreed.ValueKind is JsonValueKind.True or JsonValueKind.False
                && r.TryGetProperty("decision", out var decision) && labels.TryGetValue(decision.GetString() ?? string.Empty, out var label) && label == agent)
            .Select(r => (At: SchemaValidator.Time.Parse(r.GetProperty("second").GetProperty("judged_at").GetString()!), Agreed: r.GetProperty("agreed").GetBoolean()))
            .OrderBy(j => j.At)
            .ToList();

        // A correction — the owner changing a decision the agent settled alone — is not a second judgment, so it is no agreement; it narrows, like a
        // disagreement does: what counts toward earning again is what was judged after the latest of the two.
        var corrections = records
            .Where(r => r.GetProperty("type").GetString() == "correction"
                && r.TryGetProperty("kind", out var k) && k.GetString() == kind
                && r.TryGetProperty("decision", out var decision) && labels.TryGetValue(decision.GetString() ?? string.Empty, out var label) && label == agent
                && r.TryGetProperty("corrected_at", out _))
            .Select(r => SchemaValidator.Time.Parse(r.GetProperty("corrected_at").GetString()!))
            .ToList();
        DateTimeOffset? lastDisagreement = judged.Any(j => !j.Agreed) ? judged.Where(j => !j.Agreed).Max(j => j.At) : null;
        DateTimeOffset? lastCorrection = corrections.Count > 0 ? corrections.Max() : null;
        DateTimeOffset? narrowedAt = lastDisagreement is null ? lastCorrection : lastCorrection is null ? lastDisagreement : lastDisagreement > lastCorrection ? lastDisagreement : lastCorrection;

        var fresh = narrowedAt is null ? judged.Count : judged.Count(j => j.At > narrowedAt);
        var window = judged.TakeLast(policy.Window).ToList();
        var agreedInWindow = window.Count(j => j.Agreed);
        var lower = Math.Round(WilsonLower(agreedInWindow, window.Count, policy.Z), 6);
        var byCorrection = lastCorrection is not null && (lastDisagreement is null || lastCorrection > lastDisagreement) && fresh < policy.MinSamples;
        return (new PlacementEvidence(window.Count, agreedInWindow, fresh, lower, policy.Threshold, policy.MinSamples), byCorrection);
    }
}
