using System.Text.Json;

namespace LegateAI;

/// <summary>A problem found in a log: which record (by position and id), which rule, and what.</summary>
/// <param name="Index">The record's position in the log, from 0.</param>
/// <param name="Id">The record's id, when it has one.</param>
/// <param name="Rule">«schema» for a record that is not valid on its own; «log» for a duplicate id; «1» to «5» and «7» for the rules across records in the specification.</param>
/// <param name="Path">Where in the record, as a JSON pointer, or empty.</param>
/// <param name="Message">What is wrong.</param>
public sealed record LogError(int Index, string? Id, string Rule, string Path, string Message);

/// <summary>
/// Checks a log of records: each record against its schema, and the rules that need the whole set (the specification's «Rules across records»).
/// </summary>
/// <remarks>
/// Rule 6 of the specification — agreement is counted from rechecks, never from approvals — is about counting, not about whether a log is
/// well-formed; it belongs to whatever reads the trust port, so it is not checked here.
/// </remarks>
public static class RecordLog
{
    /// <summary>Checks one record on its own: the schema its <c>type</c> names. An empty list means it conforms.</summary>
    public static IReadOnlyList<SchemaError> ValidateRecord(JsonElement record)
    {
        if (record.ValueKind != JsonValueKind.Object)
        {
            return [new SchemaError(string.Empty, "a record is a JSON object")];
        }

        if (!record.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String || SchemaValidator.SchemaOf(type.GetString()!) is not { } schema)
        {
            return [new SchemaError("/type", "must be one of criterion, question, counsel, decision, recheck, correction")];
        }

        return SchemaValidator.Default.Validate(record, schema);
    }

    /// <summary>
    /// Checks every record on its own, then — over the records that conform — the rules that need the set. An empty list means the log conforms.
    /// </summary>
    public static IReadOnlyList<LogError> Check(IReadOnlyList<JsonElement> records)
    {
        ArgumentNullException.ThrowIfNull(records);
        var errors = new List<LogError>();
        var valid = new List<(int Index, JsonElement Record)>();
        for (var index = 0; index < records.Count; index++)
        {
            var problems = ValidateRecord(records[index]);
            foreach (var problem in problems)
            {
                errors.Add(new LogError(index, IdOf(records[index]), "schema", problem.Path, problem.Message));
            }

            if (problems.Count == 0)
            {
                valid.Add((index, records[index]));
            }
        }

        CheckAcrossRecords(valid, errors);
        return errors;
    }

    private static void CheckAcrossRecords(List<(int Index, JsonElement Record)> records, List<LogError> errors)
    {
        void Report(int index, JsonElement record, string rule, string path, string message) => errors.Add(new LogError(index, IdOf(record), rule, path, message));

        // Ids are unique within a type; a criterion is identified by its id and version.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var criteria = new Dictionary<(string Id, int Version), JsonElement>();
        var questions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var decisions = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var (index, record) in records)
        {
            var type = record.GetProperty("type").GetString()!;
            var key = type == "criterion" ? $"criterion:{IdOf(record)}@{record.GetProperty("version").GetInt32()}" : $"{type}:{IdOf(record)}";
            if (!seen.Add(key))
            {
                Report(index, record, "log", "/id", type == "criterion" ? "this id and version already appear in the log" : $"this {type} id already appears in the log");
                continue;
            }

            switch (type)
            {
                case "criterion":
                    criteria[(IdOf(record)!, record.GetProperty("version").GetInt32())] = record;
                    break;
                case "question":
                    questions[IdOf(record)!] = record;
                    break;
                case "decision":
                    decisions[IdOf(record)!] = record;
                    break;
            }
        }

        foreach (var (index, record) in records)
        {
            switch (record.GetProperty("type").GetString())
            {
                case "decision":
                    CheckDecision(index, record, criteria, questions, Report);
                    break;
                case "question":
                    CheckQuestion(index, record, criteria, Report);
                    break;
                case "counsel":
                    CheckCited(index, record, record.GetProperty("read_at").GetString()!, criteria, Report);
                    break;
                case "recheck":
                    CheckRecheck(index, record, decisions, Report);
                    break;
                case "correction":
                    CheckCorrection(index, record, decisions, Report);
                    break;
            }
        }
    }

    private delegate void Reporter(int index, JsonElement record, string rule, string path, string message);

    private static void CheckDecision(int index, JsonElement decision, Dictionary<(string Id, int Version), JsonElement> criteria, Dictionary<string, JsonElement> questions, Reporter report)
    {
        var decidedAt = decision.GetProperty("decided_at").GetString()!;
        CheckCited(index, decision, decidedAt, criteria, report);

        // 2. The option a decision recommends or chose is one of its options.
        var options = OptionIds(decision);
        if (decision.TryGetProperty("recommended", out var recommended) && !options.Contains(recommended.GetString()!))
        {
            report(index, decision, "2", "/recommended", "names no option of this decision");
        }

        if (decision.GetProperty("chosen").TryGetProperty("option", out var chosen) && !options.Contains(chosen.GetString()!))
        {
            report(index, decision, "2", "/chosen/option", "names no option of this decision");
        }

        // 3. A decision that cites a question cites one of the same kind, asked before it was decided.
        if (decision.TryGetProperty("question", out var questionId))
        {
            if (!questions.TryGetValue(questionId.GetString()!, out var question))
            {
                report(index, decision, "3", "/question", "cites a question that is not in the log");
            }
            else
            {
                if (question.GetProperty("kind").GetString() != decision.GetProperty("kind").GetString())
                {
                    report(index, decision, "3", "/question", "cites a question of another kind");
                }

                if (!Earlier(question.GetProperty("asked_at").GetString()!, decidedAt))
                {
                    report(index, decision, "3", "/question", "cites a question asked at or after the decision");
                }
            }
        }

        // 4. An override answered «revise» cites a criterion whose new version supersedes one the decision relied on; «exception» cites an exception.
        if (decision.TryGetProperty("override", out var overrideAnswer) && overrideAnswer.TryGetProperty("criterion", out var cited))
        {
            var reference = (cited.GetProperty("id").GetString()!, cited.GetProperty("version").GetInt32());
            if (criteria.TryGetValue(reference, out var criterion))
            {
                switch (overrideAnswer.GetProperty("answer").GetString())
                {
                    case "revise":
                        var relied = decision.GetProperty("criteria").EnumerateArray().Select(c => (c.GetProperty("id").GetString()!, c.GetProperty("version").GetInt32())).ToHashSet();
                        if (!criterion.TryGetProperty("supersedes", out var supersedes) || !relied.Contains((supersedes.GetProperty("id").GetString()!, supersedes.GetProperty("version").GetInt32())))
                        {
                            report(index, decision, "4", "/override/criterion", "is a revision, but not of a criterion this decision relied on");
                        }

                        break;
                    case "exception":
                        if (criterion.GetProperty("status").GetString() != "exception")
                        {
                            report(index, decision, "4", "/override/criterion", "must be a criterion with status «exception»");
                        }

                        break;
                }
            }
            else
            {
                report(index, decision, "4", "/override/criterion", "cites a criterion that is not in the log");
            }
        }
    }

    private static void CheckQuestion(int index, JsonElement question, Dictionary<(string Id, int Version), JsonElement> criteria, Reporter report)
    {
        CheckCited(index, question, question.GetProperty("asked_at").GetString()!, criteria, report);

        // 2. The option a question recommends is one of its options.
        var proposal = question.GetProperty("proposal");
        if (proposal.TryGetProperty("recommended", out var recommended))
        {
            var options = proposal.TryGetProperty("options", out var list) ? list.EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToHashSet() : [];
            if (!options.Contains(recommended.GetString()!))
            {
                report(index, question, "2", "/proposal/recommended", "names no option of this question");
            }
        }
    }

    private static void CheckRecheck(int index, JsonElement recheck, Dictionary<string, JsonElement> decisions, Reporter report)
    {
        // 5. The draw was made before the second judgment, and the decision drawn was settled by the agent (alone or provisionally) and is of the same kind.
        if (recheck.TryGetProperty("second", out var second)
            && !Earlier(recheck.GetProperty("draw").GetProperty("drawn_at").GetString()!, second.GetProperty("judged_at").GetString()!))
        {
            report(index, recheck, "5", "/draw/drawn_at", "must be before the second judgment");
        }

        if (!decisions.TryGetValue(recheck.GetProperty("decision").GetString()!, out var decision))
        {
            report(index, recheck, "5", "/decision", "draws a decision that is not in the log");
            return;
        }

        if (decision.GetProperty("weight").GetString() is not ("alone" or "provisional"))
        {
            report(index, recheck, "5", "/decision", "draws a decision that was settled by asking");
        }

        if (decision.GetProperty("kind").GetString() != recheck.GetProperty("kind").GetString())
        {
            report(index, recheck, "5", "/kind", "is not the kind of the decision it draws");
        }
    }

    // 7. A correction names a decision of the log that the agent settled alone and is of the same kind, and is made after the decision was.
    private static void CheckCorrection(int index, JsonElement correction, Dictionary<string, JsonElement> decisions, Reporter report)
    {
        if (!decisions.TryGetValue(correction.GetProperty("decision").GetString()!, out var decision))
        {
            report(index, correction, "7", "/decision", "corrects a decision that is not in the log");
            return;
        }

        if (decision.GetProperty("weight").GetString() != "alone")
        {
            report(index, correction, "7", "/decision", "corrects a decision that was not settled alone");
        }

        if (decision.GetProperty("kind").GetString() != correction.GetProperty("kind").GetString())
        {
            report(index, correction, "7", "/kind", "is not the kind of the decision it corrects");
        }

        if (!Earlier(decision.GetProperty("decided_at").GetString()!, correction.GetProperty("corrected_at").GetString()!))
        {
            report(index, correction, "7", "/corrected_at", "must be after the decision it corrects");
        }
    }

    // 1. Every criterion a record cites exists at that id and version, and was active at the time it was cited.
    private static void CheckCited(int index, JsonElement record, string at, Dictionary<(string Id, int Version), JsonElement> criteria, Reporter report)
    {
        var isQuestion = record.GetProperty("type").GetString() == "question";
        var path = isQuestion ? "/proposal/conflicting" : "/criteria";
        var list = record.ValueKind == JsonValueKind.Object && !isQuestion
            ? record.GetProperty("criteria")
            : record.GetProperty("proposal").TryGetProperty("conflicting", out var conflicting) ? conflicting : default;
        if (list.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var cited in list.EnumerateArray())
        {
            var reference = (cited.GetProperty("id").GetString()!, cited.GetProperty("version").GetInt32());
            if (!criteria.TryGetValue(reference, out var criterion))
            {
                report(index, record, "1", path, $"cites the criterion {reference.Item1} version {reference.Item2}, which is not in the log");
            }
            else if (!ActiveAt(criterion, at, criteria))
            {
                report(index, record, "1", path, $"cites the criterion {reference.Item1} version {reference.Item2}, which was not active then");
            }
        }
    }

    /// <summary>
    /// A version is active from its own statement until the next version, the one that names it in <c>supersedes</c>, is stated.
    /// (A retirement carries no time, so a retired version is active from its statement on.)
    /// </summary>
    private static bool ActiveAt(JsonElement criterion, string at, Dictionary<(string Id, int Version), JsonElement> criteria)
    {
        if (!Earlier(criterion.GetProperty("stated_at").GetString()!, at, orEqual: true))
        {
            return false;
        }

        var id = criterion.GetProperty("id").GetString()!;
        var version = criterion.GetProperty("version").GetInt32();
        var successor = criteria.Values.FirstOrDefault(c => c.TryGetProperty("supersedes", out var s)
            && s.GetProperty("id").GetString() == id && s.GetProperty("version").GetInt32() == version);
        return successor.ValueKind != JsonValueKind.Object || !Earlier(successor.GetProperty("stated_at").GetString()!, at, orEqual: true);
    }

    private static HashSet<string> OptionIds(JsonElement decision) =>
        decision.TryGetProperty("options", out var options) ? options.EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToHashSet(StringComparer.Ordinal) : [];

    private static bool Earlier(string first, string second, bool orEqual = false)
    {
        // Only records that passed their schema reach here, and the schema holds every time to RFC 3339.
        var a = SchemaValidator.Time.Parse(first);
        var b = SchemaValidator.Time.Parse(second);
        return orEqual ? a <= b : a < b;
    }

    private static string? IdOf(JsonElement record) => record.ValueKind == JsonValueKind.Object && record.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
}
