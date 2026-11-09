using LegateAI;

namespace LegateAI.Tests;

public class FloorTests
{
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, true, false)]
    [InlineData(true, false, true, false)]
    [InlineData(false, false, true, false)]
    public void A_decision_is_settled_alone_only_with_a_way_back_inside_the_commission_and_unseen_outside(bool wayBack, bool inside, bool visible, bool permitted)
    {
        Assert.Equal(permitted, Floor.Judge(new FloorReading(wayBack, inside, visible)).PermitsAlone);
    }

    [Fact]
    public void The_reasons_name_every_failed_condition_in_a_fixed_order()
    {
        var verdict = Floor.Judge(new FloorReading(WayBackNamed: false, InsideCommission: false, VisibleOutside: true));
        Assert.Equal([Floor.NoWayBack, Floor.OutsideCommission, Floor.VisibleOutside], verdict.Reasons);
    }

    [Fact]
    public void A_decision_the_floor_permits_has_no_reasons()
    {
        Assert.Empty(Floor.Judge(new FloorReading(true, true, false)).Reasons);
    }

    [Fact]
    public void The_floor_agrees_with_the_schema_on_every_reading()
    {
        // The schema refuses an «alone» decision whose floor does not permit it, and accepts one whose floor does: the two must never disagree.
        foreach (var wayBack in new[] { true, false })
        {
            foreach (var inside in new[] { true, false })
            {
                foreach (var visible in new[] { true, false })
                {
                    var record = $$$"""
                    {"spec":"legate/0.1-draft","type":"decision","id":"d-1","kind":"files.rewrite","decided_at":"2026-11-08T09:30:00Z","weight":"alone","decided_by":"agent",
                     "floor":{"way_back_named":{{{Json(wayBack)}}},"inside_commission":{{{Json(inside)}}},"visible_outside":{{{Json(visible)}}}},
                     "chosen":{"text":"Did it."},"criteria":[{"id":"c-1","version":1}],"way_back":{"how":"Undo it."}}
                    """;
                    using var document = System.Text.Json.JsonDocument.Parse(record);
                    var accepted = RecordLog.ValidateRecord(document.RootElement).Count == 0;
                    Assert.Equal(Floor.Judge(new FloorReading(wayBack, inside, visible)).PermitsAlone, accepted);
                }
            }
        }
    }

    private static string Json(bool value) => value ? "true" : "false";
}
