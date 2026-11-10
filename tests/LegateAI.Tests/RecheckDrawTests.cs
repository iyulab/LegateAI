using System.Text.Json;
using LegateAI;

namespace LegateAI.Tests;

public class RecheckDrawTests
{
    private static readonly byte[] Key = Convert.FromHexString("00112233445566778899aabbccddeeff");
    private const string Kind = "files.rewrite-own-draft";

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static JsonElement Decision(string id, string weight = "alone") => weight == "provisional"
        ? Parse($$$"""
        {"spec":"legate/0.2-draft","type":"decision","id":"{{{id}}}","kind":"{{{Kind}}}","decided_at":"2026-11-09T09:00:00Z","weight":"provisional","decided_by":"agent",
         "floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"options":[{"id":"a","label":"Do it","grounds":"Asked for."},{"id":"b","label":"Skip it","grounds":"Not needed."}],"recommended":"a",
         "chosen":{"option":"a"},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."},"to_correct":"Say skip and it is undone."}
        """)
        : Parse($$$"""
        {"spec":"legate/0.1-draft","type":"decision","id":"{{{id}}}","kind":"{{{Kind}}}","decided_at":"2026-11-09T09:00:00Z","weight":"{{{weight}}}","decided_by":"{{{(weight == "alone" ? "agent" : "owner")}}}",
         "floor":{"way_back_named":true,"inside_commission":true,"visible_outside":false},"chosen":{"text":"Did it."},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."}}
        """);

    private static JsonElement Judged(string id, bool agreed, string judgedAt, string kind = Kind) => Parse($$$"""
        {"spec":"legate/0.1-draft","type":"recheck","id":"{{{id}}}","decision":"d-x","kind":"{{{kind}}}","draw":{"probability":0.2,"drawn_at":"2026-11-01T00:00:00Z","method":"m"},"blind":true,
         "second":{"by":"owner","judged_at":"{{{judgedAt}}}","chosen":{"text":"same"}},"agreed":{{{(agreed ? "true" : "false")}}}}
        """);

    private static JsonElement[] Run(params bool[] agreed) =>
        agreed.Select((a, i) => Judged($"r-{i}", a, new DateTime(2026, 11, i + 1, 10, 0, 0, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture))).ToArray();

    [Fact]
    public void A_kind_with_nothing_judged_is_drawn_at_the_base_rate()
    {
        Assert.Equal(0.2, RecheckDraw.RateFor([], Kind, new DrawPolicy()), 9);
    }

    [Fact]
    public void Agreement_brings_the_rate_down_to_the_floor_and_no_lower()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02);
        Assert.Equal(0.1, RecheckDraw.RateFor(Run(true), Kind, policy), 9);
        Assert.Equal(0.05, RecheckDraw.RateFor(Run(true, true, true), Kind, policy), 9);
        Assert.Equal(0.02, RecheckDraw.RateFor(Run(true, true, true, true, true, true, true, true, true, true, true), Kind, policy), 9);
    }

    [Fact]
    public void A_disagreement_lately_brings_the_rate_up_and_ends_the_run_of_agreement()
    {
        var policy = new DrawPolicy(Base: 0.2, Floor: 0.02, Ceiling: 1.0, Window: 5);
        Assert.Equal(0.4, RecheckDraw.RateFor(Run(true, true, false), Kind, policy), 9);
        Assert.Equal(0.8, RecheckDraw.RateFor(Run(false, true, false), Kind, policy), 9);
        Assert.Equal(1.0, RecheckDraw.RateFor(Run(false, false, false, false), Kind, policy), 9);
    }

    [Fact]
    public void Only_judged_rechecks_of_the_same_kind_count_and_they_count_in_the_order_judged()
    {
        var other = Judged("r-o", false, "2026-11-05T10:00:00Z", "messages.send");
        var unjudged = Parse($$$"""{"spec":"legate/0.1-draft","type":"recheck","id":"r-u","decision":"d-u","kind":"{{{Kind}}}","draw":{"probability":0.2,"drawn_at":"2026-11-05T00:00:00Z","method":"m"},"blind":true}""");
        var late = Judged("r-1", false, "2026-11-04T10:00:00Z");
        var early = Judged("r-0", true, "2026-11-01T10:00:00Z");
        Assert.Equal(0.4, RecheckDraw.RateFor([other, unjudged, late, early], Kind, new DrawPolicy()), 9);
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
}
