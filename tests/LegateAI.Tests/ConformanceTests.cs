using System.Text.Json;
using LegateAI;

namespace LegateAI.Tests;

/// <summary>The data the specification publishes: every implementation must accept the valid records and refuse the invalid ones.</summary>
public class ConformanceTests
{
    private static string Examples => Path.Combine(AppContext.BaseDirectory, "spec", "examples");

    public static TheoryData<string> ValidRecords() => Files("valid", "*.json");

    public static TheoryData<string> InvalidRecords() => Files("invalid", "*.json", skip: "expected.json");

    public static TheoryData<string> InvalidLogs() => Files(Path.Combine("logs", "invalid"), "*.jsonl");

    [Theory]
    [MemberData(nameof(ValidRecords))]
    public void A_valid_record_is_accepted(string file)
    {
        using var record = JsonDocument.Parse(File.ReadAllText(file));
        Assert.Empty(RecordLog.ValidateRecord(record.RootElement));
    }

    [Theory]
    [MemberData(nameof(InvalidRecords))]
    public void An_invalid_record_is_refused(string file)
    {
        using var record = JsonDocument.Parse(File.ReadAllText(file));
        Assert.NotEmpty(RecordLog.ValidateRecord(record.RootElement));
    }

    [Fact]
    public void Every_invalid_record_has_a_stated_reason()
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Examples, "invalid", "expected.json")));
        var listed = expected.RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        var present = Directory.GetFiles(Path.Combine(Examples, "invalid"), "*.json").Select(f => Path.GetFileName(f)!).Where(n => n != "expected.json").Order().ToList();
        Assert.Equal(present, listed);
    }

    public static TheoryData<string> ValidLogs() => Files(Path.Combine("logs", "valid"), "*.jsonl");

    [Theory]
    [MemberData(nameof(ValidLogs))]
    public void A_consistent_log_conforms(string file)
    {
        Assert.Empty(RecordLog.Check(ReadLog(file)));
    }

    [Theory]
    [MemberData(nameof(InvalidLogs))]
    public void An_inconsistent_log_is_refused_by_the_rule_it_breaks(string file)
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Examples, "logs", "invalid", "expected.json")));
        var rule = expected.RootElement.GetProperty(Path.GetFileName(file)).GetProperty("rule").GetString();

        var errors = RecordLog.Check(ReadLog(file));

        // Exactly the rule it names — a log that breaks one rule must not also trip another, or the data would not say what it tests.
        Assert.NotEmpty(errors);
        Assert.All(errors, e => Assert.Equal(rule, e.Rule));
    }

    [Fact]
    public void Every_inconsistent_log_has_a_stated_rule()
    {
        using var expected = JsonDocument.Parse(File.ReadAllText(Path.Combine(Examples, "logs", "invalid", "expected.json")));
        var listed = expected.RootElement.EnumerateObject().Select(p => p.Name).Order().ToList();
        var present = Directory.GetFiles(Path.Combine(Examples, "logs", "invalid"), "*.jsonl").Select(f => Path.GetFileName(f)!).Order().ToList();
        Assert.Equal(present, listed);
        Assert.Equal(["1", "2", "3", "4", "5", "7", "log"], expected.RootElement.EnumerateObject().Select(p => p.Value.GetProperty("rule").GetString()!).Distinct().Order().ToArray());
    }

    private static List<JsonElement> ReadLog(string file) =>
        File.ReadAllLines(file).Where(l => l.Length > 0).Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();

    private static TheoryData<string> Files(string folder, string pattern, string? skip = null)
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Examples, folder), pattern).Order().Where(f => Path.GetFileName(f) != skip))
        {
            data.Add(file);
        }

        return data;
    }
}
