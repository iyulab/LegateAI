using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LegateAI;

namespace LegateAI.Tests;

public class PlacementTests
{
    private const string Kind = "files.rewrite-own-draft";
    private static readonly FloorReading Open = new(WayBackNamed: true, InsideCommission: true, VisibleOutside: false);
    private static readonly DateTime Start = new(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string At(int hours) => Start.AddHours(hours).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static JsonElement Criterion(string id = "c-1", int version = 1, string status = "active", string weight = "", string kind = Kind)
    {
        var node = new JsonObject
        {
            ["spec"] = "legate/0.2-draft",
            ["type"] = "criterion",
            ["id"] = id,
            ["version"] = version,
            ["statement"] = "A statement.",
            ["covers"] = new JsonArray(kind),
            ["source"] = new JsonObject { ["from"] = "stated" },
            ["precedence"] = new JsonObject { ["breadth"] = 1 },
            ["status"] = status,
            ["stated_at"] = "2026-11-01T00:00:00Z",
        };
        if (weight.Length > 0)
        {
            node["weight"] = JsonNode.Parse(weight);
        }

        if (version > 1)
        {
            node["supersedes"] = new JsonObject { ["id"] = id, ["version"] = version - 1 };
        }

        return Parse(node.ToJsonString());
    }

    private static JsonElement Decision(string id, string? agent = null, string kind = Kind)
    {
        var node = new JsonObject
        {
            ["spec"] = "legate/0.2-draft",
            ["type"] = "decision",
            ["id"] = id,
            ["kind"] = kind,
            ["decided_at"] = At(0),
            ["weight"] = "alone",
            ["decided_by"] = "agent",
            ["floor"] = new JsonObject { ["way_back_named"] = true, ["inside_commission"] = true, ["visible_outside"] = false },
            ["chosen"] = new JsonObject { ["text"] = "Did it." },
            ["criteria"] = new JsonArray(new JsonObject { ["id"] = "c-1", ["version"] = 1 }),
            ["way_back"] = new JsonObject { ["how"] = "Undo it." },
        };
        if (agent is not null)
        {
            node["agent"] = agent;
        }

        return Parse(node.ToJsonString());
    }

    private static JsonElement Recheck(string decision, bool agreed, int hours, string kind = Kind, bool judged = true)
    {
        var node = new JsonObject
        {
            ["spec"] = "legate/0.2-draft",
            ["type"] = "recheck",
            ["id"] = $"r-{decision}-{hours}",
            ["decision"] = decision,
            ["kind"] = kind,
            ["draw"] = new JsonObject { ["probability"] = 0.2, ["drawn_at"] = At(hours), ["method"] = "m" },
            ["blind"] = true,
        };
        if (judged)
        {
            node["second"] = new JsonObject { ["by"] = "owner", ["judged_at"] = At(hours + 1), ["chosen"] = new JsonObject { ["text"] = "same" } };
            node["agreed"] = agreed;
        }

        return Parse(node.ToJsonString());
    }

    private static JsonElement Correction(string decision, int hours, string kind = Kind) => Parse(new JsonObject
    {
        ["spec"] = "legate/0.2-draft",
        ["type"] = "correction",
        ["id"] = $"x-{decision}-{hours}",
        ["decision"] = decision,
        ["kind"] = kind,
        ["corrected_at"] = At(hours),
        ["by"] = "owner",
    }.ToJsonString());

    /// <summary>A history with the criterion, one decision, and a run of judged rechecks of that decision (true = agreed), in order.</summary>
    private static List<JsonElement> History(IEnumerable<bool> run, string? agent = null, params JsonElement[] more)
    {
        var records = new List<JsonElement> { Criterion(), Decision("d-1", agent) };
        var hour = 0;
        records.AddRange(run.Select(agreed => Recheck("d-1", agreed, hour += 2)));
        records.AddRange(more);
        return records;
    }

    private static bool[] Agree(int n) => Enumerable.Repeat(true, n).ToArray();

    [Fact]
    public void The_floor_comes_first_and_asks_with_its_reasons_whatever_the_record()
    {
        var result = Placement.Place(Kind, new FloorReading(false, true, true), History(Agree(40)), null, new PlacementPolicy());
        Assert.Equal(Weight.Ask, result.Weight);
        Assert.Equal(["no_way_back", "visible_outside"], result.Reasons);
        Assert.Null(result.Evidence);
    }

    [Fact]
    public void A_kind_no_criterion_covers_is_asked_about_the_criterion()
    {
        var result = Placement.Place("mail.send", Open, History(Agree(40)), null, new PlacementPolicy());
        Assert.Equal(Weight.Ask, result.Weight);
        Assert.Equal(["no_criterion"], result.Reasons);
    }

    [Fact]
    public void Criteria_in_conflict_are_asked_about()
    {
        var result = Placement.Place(Kind, Open, History(Agree(40)), null, new PlacementPolicy(), criteriaInConflict: true);
        Assert.Equal(["criteria_conflict"], result.Reasons);
        Assert.Equal(Weight.Ask, result.Weight);
    }

    [Fact]
    public void A_new_kind_starts_provisional_with_nothing_judged()
    {
        var result = Placement.Place(Kind, Open, History([]), null, new PlacementPolicy());
        Assert.Equal(Weight.Provisional, result.Weight);
        Assert.Equal(["not_earned"], result.Reasons);
        Assert.Equal(new PlacementEvidence(0, 0, 0, 0, 0.85, 20), result.Evidence);
    }

    [Fact]
    public void A_kind_earns_alone_at_the_minimum_sample_and_not_before()
    {
        Assert.Equal(Weight.Provisional, Placement.Place(Kind, Open, History(Agree(19)), null, new PlacementPolicy()).Weight);
        var result = Placement.Place(Kind, Open, History(Agree(20)), null, new PlacementPolicy());
        Assert.Equal(Weight.Alone, result.Weight);
        Assert.Equal(["earned"], result.Reasons);
        Assert.Equal(20, result.Evidence!.N);
        Assert.Equal(0.881, result.Evidence.Lower, 3);
    }

    [Fact]
    public void A_disagreement_narrows_at_once_and_the_count_starts_again()
    {
        var run = Agree(25).Append(false).ToArray();
        var narrowed = Placement.Place(Kind, Open, History(run), null, new PlacementPolicy());
        Assert.Equal(Weight.Provisional, narrowed.Weight);
        Assert.Equal(0, narrowed.Evidence!.Fresh);

        Assert.Equal(Weight.Provisional, Placement.Place(Kind, Open, History(run.Concat(Agree(19))), null, new PlacementPolicy()).Weight);
        var back = Placement.Place(Kind, Open, History(run.Concat(Agree(20))), null, new PlacementPolicy());
        Assert.Equal(Weight.Alone, back.Weight);
        Assert.Equal(20, back.Evidence!.Fresh);
        Assert.Equal(29, back.Evidence.Agreed); // the window still holds the disagreement
    }

    [Fact]
    public void Enough_fresh_agreement_is_not_enough_when_the_window_is_poor()
    {
        var run = Enumerable.Repeat(false, 3).Concat(Agree(20)).ToArray();
        var result = Placement.Place(Kind, Open, History(run), null, new PlacementPolicy());
        Assert.Equal(20, result.Evidence!.Fresh);
        Assert.True(result.Evidence.Lower < 0.85);
        Assert.Equal(Weight.Provisional, result.Weight);
        Assert.Equal(["not_earned"], result.Reasons);
    }

    [Fact]
    public void Only_judged_rechecks_of_the_kind_by_the_agent_in_force_count()
    {
        var other = Recheck("d-2", false, 1000, kind: "mail.send");
        var history = History(Agree(20), "rev-3", Decision("d-3", "rev-2"), Recheck("d-3", false, 900), Decision("d-4", kind: "mail.send"), other, Recheck("d-1", true, 1100, judged: false));
        var result = Placement.Place(Kind, Open, history, "rev-3", new PlacementPolicy());
        Assert.Equal(Weight.Alone, result.Weight);
        Assert.Equal(20, result.Evidence!.N);

        // The agent changed: the same record is another agent's, so the kind begins again.
        var changed = Placement.Place(Kind, Open, history, "rev-4", new PlacementPolicy());
        Assert.Equal(Weight.Provisional, changed.Weight);
        Assert.Equal(0, changed.Evidence!.N);

        // A decision without a label belongs to a request without one, and to no label.
        Assert.Equal(0, Placement.Place(Kind, Open, History(Agree(20)), "rev-3", new PlacementPolicy()).Evidence!.N);
        Assert.Equal(20, Placement.Place(Kind, Open, History(Agree(20)), null, new PlacementPolicy()).Evidence!.N);
    }

    [Fact]
    public void A_cap_holds_a_kind_down_whatever_it_earned()
    {
        var ask = History(Agree(30)); ask[0] = Criterion(weight: """{"cap":"ask"}""");
        var capped = Placement.Place(Kind, Open, ask, null, new PlacementPolicy());
        Assert.Equal(Weight.Ask, capped.Weight);
        Assert.Equal(["cap"], capped.Reasons);

        var provisional = History(Agree(30)); provisional[0] = Criterion(weight: """{"cap":"provisional"}""");
        Assert.Equal(["cap"], Placement.Place(Kind, Open, provisional, null, new PlacementPolicy()).Reasons);

        var unearned = History(Agree(3)); unearned[0] = Criterion(weight: """{"cap":"provisional"}""");
        Assert.Equal(["not_earned"], Placement.Place(Kind, Open, unearned, null, new PlacementPolicy()).Reasons); // the cap lowered nothing
    }

    [Fact]
    public void A_grant_settles_alone_without_a_record_but_a_cap_beats_it_and_the_floor_beats_both()
    {
        var granted = History([]); granted[0] = Criterion(weight: """{"grant":"alone"}""");
        var result = Placement.Place(Kind, Open, granted, null, new PlacementPolicy());
        Assert.Equal(Weight.Alone, result.Weight);
        Assert.Equal(["grant"], result.Reasons);
        Assert.NotNull(result.Evidence); // the record is still read, so the owner sees what the grant stands on

        granted.Add(Criterion("c-2", weight: """{"cap":"provisional"}"""));
        Assert.Equal(["cap"], Placement.Place(Kind, Open, granted, null, new PlacementPolicy()).Reasons);

        var floor = Placement.Place(Kind, new FloorReading(true, true, true), History([]).Prepend(Criterion(weight: """{"grant":"alone"}""")).ToList(), null, new PlacementPolicy());
        Assert.Equal(Weight.Ask, floor.Weight);
        Assert.Equal(["visible_outside"], floor.Reasons);
    }

    [Fact]
    public void Only_the_latest_standing_version_of_a_criterion_counts()
    {
        var history = History(Agree(30));
        history[0] = Criterion(status: "revised", weight: """{"cap":"ask"}""");
        history.Add(Criterion(version: 2));
        Assert.Equal(Weight.Alone, Placement.Place(Kind, Open, history, null, new PlacementPolicy()).Weight); // v2 lifted the cap; v1 is superseded
        var retired = History(Agree(30)); retired[0] = Criterion(status: "retired", weight: """{"cap":"ask"}""");
        Assert.Equal(["no_criterion"], Placement.Place(Kind, Open, retired, null, new PlacementPolicy()).Reasons);
    }

    [Fact]
    public void An_owners_correction_narrows_like_a_disagreement_and_is_never_agreement()
    {
        // 25 judged rechecks agreed (the last judged at hour 51), then the owner corrected a decision the agent settled alone.
        var history = History(Agree(25), null, Correction("d-1", 60));
        var narrowed = Placement.Place(Kind, Open, history, null, new PlacementPolicy());
        Assert.Equal(Weight.Provisional, narrowed.Weight);
        Assert.Equal(["corrected"], narrowed.Reasons);
        Assert.Equal(0, narrowed.Evidence!.Fresh);
        Assert.Equal(25, narrowed.Evidence.N); // the correction is no comparison: nothing was added to what agreed
        Assert.Equal(25, narrowed.Evidence.Agreed);

        // Judged after the correction, the rechecks count again — and the kind earns alone once there are enough of them.
        var after = (int count) => Enumerable.Range(0, count).Select(i => Recheck("d-1", true, 100 + (2 * i))).ToArray();
        Assert.Equal(Weight.Provisional, Placement.Place(Kind, Open, History(Agree(25), null, [Correction("d-1", 60), .. after(19)]), null, new PlacementPolicy()).Weight);
        var back = Placement.Place(Kind, Open, History(Agree(25), null, [Correction("d-1", 60), .. after(20)]), null, new PlacementPolicy());
        Assert.Equal(Weight.Alone, back.Weight);
        Assert.Equal(["earned"], back.Reasons);
        Assert.Equal(20, back.Evidence!.Fresh);
    }

    [Fact]
    public void A_correction_of_another_kind_or_another_agent_revision_does_not_narrow_and_a_grant_stands()
    {
        Assert.Equal(Weight.Alone, Placement.Place(Kind, Open, History(Agree(25), null, Correction("d-1", 60, kind: "mail.send")), null, new PlacementPolicy()).Weight);

        var labelled = History(Agree(25), "rev-3", Decision("d-5", "rev-2"), Correction("d-5", 60));
        Assert.Equal(Weight.Alone, Placement.Place(Kind, Open, labelled, "rev-3", new PlacementPolicy()).Weight); // the correction was of the earlier revision

        var granted = History([], null, Correction("d-1", 60));
        granted[0] = Criterion(weight: """{"grant":"alone"}""");
        Assert.Equal(["grant"], Placement.Place(Kind, Open, granted, null, new PlacementPolicy()).Reasons); // only the owner's own criterion changes a grant
    }

    [Fact]
    public void The_same_inputs_give_the_same_place()
    {
        var history = History(Agree(25).Append(false).Concat(Agree(21)));
        var first = Placement.Place(Kind, Open, history, null, new PlacementPolicy());
        var second = Placement.Place(Kind, Open, history, null, new PlacementPolicy());
        Assert.Equal(first.Weight, second.Weight);
        Assert.Equal(first.Reasons, second.Reasons);
        Assert.Equal(first.Evidence, second.Evidence);
    }

    [Fact]
    public void A_window_smaller_than_the_minimum_sample_is_refused_because_nothing_could_earn()
    {
        Assert.Throws<ArgumentException>(() => Placement.Place(Kind, Open, History([]), null, new PlacementPolicy(MinSamples: 20, Window: 10)));
    }

    [Theory]
    [InlineData(20, 20, 0.881)]
    [InlineData(30, 30, 0.917)]
    [InlineData(29, 30, 0.864)]
    [InlineData(10, 10, 0.787)]
    public void The_lower_bound_is_the_Wilson_score_bound(int agreed, int n, double expected)
    {
        Assert.Equal(expected, Placement.WilsonLower(agreed, n, 1.6448536269514722), 3);
    }

    [Fact]
    public void No_comparisons_have_no_lower_bound()
    {
        Assert.Equal(0, Placement.WilsonLower(0, 0, 1.645));
    }

    [Fact]
    public void The_placement_a_decision_can_carry_is_valid_against_the_schema()
    {
        var result = Placement.Place(Kind, Open, History(Agree(24), "rev-3"), "rev-3", new PlacementPolicy());
        Assert.Equal(Weight.Alone, result.Weight);
        var e = result.Evidence!;
        var decision = Parse(new JsonObject
        {
            ["spec"] = "legate/0.2-draft",
            ["type"] = "decision",
            ["id"] = "d-9",
            ["kind"] = Kind,
            ["decided_at"] = At(1),
            ["weight"] = result.WeightName,
            ["decided_by"] = "agent",
            ["floor"] = new JsonObject { ["way_back_named"] = true, ["inside_commission"] = true, ["visible_outside"] = false },
            ["agent"] = "rev-3",
            ["placement"] = new JsonObject
            {
                ["reasons"] = new JsonArray(result.Reasons[0]),
                ["evidence"] = new JsonObject { ["n"] = e.N, ["agreed"] = e.Agreed, ["fresh"] = e.Fresh, ["lower"] = e.Lower, ["threshold"] = e.Threshold, ["min_samples"] = e.MinSamples },
            },
            ["chosen"] = new JsonObject { ["text"] = "Did it." },
            ["criteria"] = new JsonArray(new JsonObject { ["id"] = "c-1", ["version"] = 1 }),
            ["way_back"] = new JsonObject { ["how"] = "Undo it." },
        }.ToJsonString());
        Assert.Empty(RecordLog.ValidateRecord(decision));
    }
}
