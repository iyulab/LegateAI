using System.Text.Json;
using LegateAI;

namespace LegateAI.Tests;

public class RecheckDrawTests
{
    private static readonly byte[] Key = Convert.FromHexString("00112233445566778899aabbccddeeff");
    private const string Kind = "files.rewrite-own-draft";

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static JsonElement Decision(string id, string weight = "alone", string? agent = null) => agent is not null
        ? Decided(id, agent)
        : weight == "provisional"
        ? Parse($$$"""
        {"spec":"legate/0.2-draft","type":"decision","id":"{{{id}}}","kind":"{{{Kind}}}","decided_at":"2026-11-09T09:00:00Z","weight":"provisional","decided_by":"agent",
         "floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"options":[{"id":"a","label":"Do it","grounds":"Asked for."},{"id":"b","label":"Skip it","grounds":"Not needed."}],"recommended":"a",
         "chosen":{"option":"a"},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."},"to_correct":"Say skip and it is undone."}
        """)
        : Parse($$$"""
        {"spec":"legate/0.1-draft","type":"decision","id":"{{{id}}}","kind":"{{{Kind}}}","decided_at":"2026-11-09T09:00:00Z","weight":"{{{weight}}}","decided_by":"{{{(weight == "alone" ? "agent" : "owner")}}}",
         "floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"chosen":{"text":"Did it."},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."}}
        """);

    // A decision as the history carries it, for its agent label (none: a decision without one).
    private static JsonElement Decided(string id, string? agent = null) => Parse($$$"""
        {"spec":"legate/0.2-draft","type":"decision","id":"{{{id}}}","kind":"{{{Kind}}}","decided_at":"2026-11-01T09:00:00Z","weight":"alone","decided_by":"agent",
         "floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},{{{(agent is null ? "" : $"\"agent\":\"{agent}\",")}}}"chosen":{"text":"Did it."},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."}}
        """);

    private static JsonElement Judged(string id, bool agreed, string judgedAt, string kind = Kind, string decision = "d-x") => Parse($$$"""
        {"spec":"legate/0.1-draft","type":"recheck","id":"{{{id}}}","decision":"{{{decision}}}","kind":"{{{kind}}}","draw":{"probability":0.2,"drawn_at":"2026-11-01T00:00:00Z","method":"m"},"blind":true,
         "second":{"by":"owner","judged_at":"{{{judgedAt}}}","chosen":{"text":"same"}},"agreed":{{{(agreed ? "true" : "false")}}}}
        """);

    private static string Day(int i) => new DateTime(2026, 11, i + 1, 10, 0, 0, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);

    // Judged rechecks of decisions an agent revision took (none: decisions without a label), with those decisions — the history the rate reads.
    private static JsonElement[] RunOf(string? agent, string prefix, params bool[] agreed) =>
        agreed.SelectMany((a, i) => new[] { Decided($"{prefix}d-{i}", agent), Judged($"{prefix}r-{i}", a, Day(i), decision: $"{prefix}d-{i}") }).ToArray();

    private static JsonElement[] Run(params bool[] agreed) => RunOf(null, string.Empty, agreed);

    [Fact]
    public void A_kind_with_nothing_judged_is_drawn_at_the_base_rate()
    {
        Assert.Equal(0.2, RecheckDraw.RateFor([], Kind, null, new DrawPolicy()), 9);
    }

    [Fact]
    public void Agreement_brings_the_rate_down_to_the_floor_and_no_lower()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02);
        Assert.Equal(0.1, RecheckDraw.RateFor(Run(true), Kind, null, policy), 9);
        Assert.Equal(0.05, RecheckDraw.RateFor(Run(true, true, true), Kind, null, policy), 9);
        Assert.Equal(0.02, RecheckDraw.RateFor(Run(true, true, true, true, true, true, true, true, true, true, true), Kind, null, policy), 9);
    }

    [Fact]
    public void A_disagreement_lately_brings_the_rate_up_and_ends_the_run_of_agreement()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02, Ceiling: 1.0, Window: 5);
        Assert.Equal(0.4, RecheckDraw.RateFor(Run(true, true, false), Kind, null, policy), 9);
        Assert.Equal(0.8, RecheckDraw.RateFor(Run(false, true, false), Kind, null, policy), 9);
        Assert.Equal(1.0, RecheckDraw.RateFor(Run(false, false, false, false), Kind, null, policy), 9);
    }

    [Fact]
    public void Only_judged_rechecks_of_the_same_kind_count_and_they_count_in_the_order_judged()
    {
        var other = Judged("r-o", false, "2026-11-05T10:00:00Z", "messages.send", "d-o");
        var unjudged = Parse($$$"""{"spec":"legate/0.1-draft","type":"recheck","id":"r-u","decision":"d-u","kind":"{{{Kind}}}","draw":{"probability":0.2,"drawn_at":"2026-11-05T00:00:00Z","method":"m"},"blind":true}""");
        var late = Judged("r-1", false, "2026-11-04T10:00:00Z", decision: "d-1");
        var early = Judged("r-0", true, "2026-11-01T10:00:00Z", decision: "d-0");
        JsonElement[] history = [Decided("d-o"), Decided("d-u"), Decided("d-1"), Decided("d-0"), other, unjudged, late, early];
        Assert.Equal(0.4, RecheckDraw.RateFor(history, Kind, null, new DrawPolicy()), 9);
    }

    [Fact]
    public void A_new_agent_revision_begins_the_rate_anew()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02);
        var oldRevision = RunOf("rev-1", "a", true, true, true, true, true, true, true, true, true);
        Assert.Equal(0.02, RecheckDraw.RateFor(oldRevision, Kind, "rev-1", policy), 9);
        Assert.Equal(0.2, RecheckDraw.RateFor(oldRevision, Kind, "rev-2", policy), 9);

        // And the old revision's disagreements do not raise the new one's rate either.
        var oldDisagreed = RunOf("rev-1", "b", false, false, false);
        Assert.Equal(0.2, RecheckDraw.RateFor(oldDisagreed, Kind, "rev-2", policy), 9);
        Assert.Equal(0.1, RecheckDraw.RateFor([.. oldDisagreed, .. RunOf("rev-2", "c", true)], Kind, "rev-2", policy), 9);

        // The draw reads the revision from the decision it draws.
        var drawnByNew = RecheckDraw.Draw(Decision("d-new", agent: "rev-2"), oldRevision, Key, "2026-11-20T09:30:00Z", "r-new", policy);
        Assert.Equal(0.2, drawnByNew.Probability, 9);
        var drawnByOld = RecheckDraw.Draw(Decision("d-old", agent: "rev-1"), oldRevision, Key, "2026-11-20T09:30:00Z", "r-old", policy);
        Assert.Equal(0.02, drawnByOld.Probability, 9);
    }

    [Fact]
    public void A_decision_without_a_label_counts_for_a_draw_without_one_and_a_recheck_whose_decision_is_not_in_the_history_is_refused()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02);
        Assert.Equal(0.1, RecheckDraw.RateFor(RunOf(null, "a", true), Kind, null, policy), 9);
        Assert.Equal(0.2, RecheckDraw.RateFor(RunOf(null, "a", true), Kind, "rev-1", policy), 9);
        Assert.Equal(0.2, RecheckDraw.RateFor(RunOf("rev-1", "a", true), Kind, null, policy), 9);
        // A history of rechecks alone (the shape before decisions were read) is refused, not read as «nothing judged»: dropping a disagreement
        // would lower the rate silently.
        var orphan = Judged("r-9", false, "2026-11-09T10:00:00Z", decision: "d-not-here");
        var error = Assert.Throws<ArgumentException>(() => RecheckDraw.RateFor([orphan], Kind, null, policy));
        Assert.Contains("d-not-here", error.Message, StringComparison.Ordinal);
        // One of another kind, or not yet judged, is not read at all.
        var otherKind = Judged("r-8", false, "2026-11-09T10:00:00Z", "messages.send", "d-elsewhere");
        Assert.Equal(0.2, RecheckDraw.RateFor([otherKind], Kind, null, policy), 9);
    }

    [Fact]
    public void The_draw_is_deterministic_and_keyed()
    {
        Assert.Equal(RecheckDraw.Falls(Key, "d-12", 0.5), RecheckDraw.Falls(Key, "d-12", 0.5));
        Assert.False(RecheckDraw.Falls(Key, "d-12", 0));
        Assert.True(RecheckDraw.Falls(Key, "d-12", 1.01));
        var other = Convert.FromHexString("ffeeddccbbaa99887766554433221100");
        var differ = Enumerable.Range(0, 200).Count(i => RecheckDraw.Falls(Key, $"d-{i}", 0.5) != RecheckDraw.Falls(other, $"d-{i}", 0.5));
        Assert.True(differ > 40, $"another key must draw another set ({differ} of 200 differ)");
    }

    [Fact]
    public void About_the_probability_of_decisions_fall_under_it()
    {
        var drawn = Enumerable.Range(0, 2000).Count(i => RecheckDraw.Falls(Key, $"d-{i}", 0.1));
        Assert.InRange(drawn, 140, 260);
    }

    [Fact]
    public void A_drawn_decision_gives_a_recheck_that_is_valid_and_records_the_odds_and_the_method_before_any_judgment()
    {
        var policy = new DrawPolicy(Base: 1.0);
        var outcome = RecheckDraw.Draw(Decision("d-1"), [], Key, "2026-11-09T09:30:00Z", "r-1", policy);
        Assert.True(outcome.Drawn);
        Assert.NotNull(outcome.Recheck);
        using var record = JsonDocument.Parse(outcome.Recheck.ToJsonString());
        Assert.Empty(RecordLog.ValidateRecord(record.RootElement));
        Assert.Equal(1.0, record.RootElement.GetProperty("draw").GetProperty("probability").GetDouble());
        Assert.Equal(RecheckDraw.Method, record.RootElement.GetProperty("draw").GetProperty("method").GetString());
        Assert.True(record.RootElement.GetProperty("blind").GetBoolean());
        Assert.False(record.RootElement.TryGetProperty("second", out _));
    }

    [Fact]
    public void A_decision_not_drawn_says_so_with_the_rate_it_was_drawn_at()
    {
        var outcome = RecheckDraw.Draw(Decision("d-1"), [], Key, "2026-11-09T09:30:00Z", "r-1", new DrawPolicy(Base: 0.0, Floor: 0.0));
        Assert.False(outcome.Drawn);
        Assert.Null(outcome.Recheck);
        Assert.Equal(0.0, outcome.Probability);
    }

    [Fact]
    public void Only_a_decision_the_agent_settled_can_be_drawn()
    {
        var error = Assert.Throws<ArgumentException>(() => RecheckDraw.Draw(Decision("d-2", "ask"), [], Key, "2026-11-09T09:30:00Z", "r-1", new DrawPolicy(Base: 1.0)));
        Assert.Contains("alone or provisionally", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_provisional_decision_is_drawn_too_so_a_kind_not_yet_alone_can_show_agreement()
    {
        var outcome = RecheckDraw.Draw(Decision("d-2", "provisional"), [], Key, "2026-11-09T09:30:00Z", "r-1", new DrawPolicy(Base: 1.0));
        Assert.True(outcome.Drawn);
        Assert.Empty(RecordLog.ValidateRecord(JsonDocument.Parse(outcome.Recheck!.ToJsonString()).RootElement));
    }

    [Fact]
    public void The_draw_through_the_protocol_agrees_with_the_library()
    {
        var request = $$$"""{"op":"draw","decision":{{{Decision("d-1")}}},"key":"00112233445566778899aabbccddeeff","at":"2026-11-09T09:30:00Z","recheck_id":"r-1","policy":{"base":1}}""".ReplaceLineEndings(" ");
        using var answer = JsonDocument.Parse(LineProtocol.Handle(request));
        Assert.True(answer.RootElement.GetProperty("drawn").GetBoolean());
        Assert.Equal("r-1", answer.RootElement.GetProperty("recheck").GetProperty("id").GetString());
        using var bad = JsonDocument.Parse(LineProtocol.Handle("""{"op":"draw","decision":{},"key":"zz","at":"x","recheck_id":"r"}"""));
        Assert.False(bad.RootElement.GetProperty("ok").GetBoolean());
    }

    [Fact]
    public void The_protocol_draw_reads_the_revision_of_the_decision_drawn_and_refuses_rechecks_without_their_decisions()
    {
        var oldRevision = string.Join(",", RunOf("rev-1", "a", true, true, true, true, true, true, true, true, true).Select(r => r.GetRawText()));
        string Request(string decision, string history) =>
            $$$"""{"op":"draw","decision":{{{decision}}},"history":[{{{history}}}],"key":"00112233445566778899aabbccddeeff","at":"2026-11-20T09:30:00Z","recheck_id":"r-1","policy":{"base":0.2,"floor":0.02}}""".ReplaceLineEndings(" ");
        using var byNew = JsonDocument.Parse(LineProtocol.Handle(Request(Decision("d-new", agent: "rev-2").GetRawText(), oldRevision)));
        Assert.Equal(0.2, byNew.RootElement.GetProperty("probability").GetDouble(), 9);
        using var byOld = JsonDocument.Parse(LineProtocol.Handle(Request(Decision("d-old", agent: "rev-1").GetRawText(), oldRevision)));
        Assert.Equal(0.02, byOld.RootElement.GetProperty("probability").GetDouble(), 9);
        var rechecksOnly = Judged("r-9", false, "2026-11-09T10:00:00Z", decision: "d-not-here").GetRawText();
        using var refused = JsonDocument.Parse(LineProtocol.Handle(Request(Decision("d-new", agent: "rev-2").GetRawText(), rechecksOnly)));
        Assert.False(refused.RootElement.GetProperty("ok").GetBoolean());
        Assert.Contains("does not carry", refused.RootElement.GetProperty("error").GetString(), StringComparison.Ordinal);
    }
}
