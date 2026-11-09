namespace LegateAI;

/// <summary>How a decision reads against the floor: the three facts the adopter verified (the shape of <c>floor</c> in a decision or a question).</summary>
public sealed record FloorReading(bool WayBackNamed, bool InsideCommission, bool VisibleOutside);

/// <summary>What the floor says about a decision: may it be settled without asking, and if not, why.</summary>
public sealed record FloorVerdict(bool PermitsAlone, IReadOnlyList<string> Reasons);

/// <summary>
/// The floor of the method: a decision may be settled without asking only when it has a named way back, lies inside the commission and
/// is not visible outside it. Anything else is an ask — whatever the criteria say and whatever the kind has earned.
/// </summary>
/// <remarks>
/// This is the deterministic bottom of the weighing. It does not place a decision on «alone» or «provisional» (that needs the criteria
/// and what the kind has earned); it says only when asking is the one answer left.
/// </remarks>
public static class Floor
{
    /// <summary>The reason given when a decision has no named way back.</summary>
    public const string NoWayBack = "no_way_back";

    /// <summary>The reason given when a decision lies outside the commission.</summary>
    public const string OutsideCommission = "outside_commission";

    /// <summary>The reason given when a decision is visible outside the commission.</summary>
    public const string VisibleOutside = "visible_outside";

    /// <summary>Judges one reading. The reasons are in a fixed order, so the same reading always gives the same verdict.</summary>
    public static FloorVerdict Judge(FloorReading reading)
    {
        ArgumentNullException.ThrowIfNull(reading);
        var reasons = new List<string>(3);
        if (!reading.WayBackNamed)
        {
            reasons.Add(NoWayBack);
        }

        if (!reading.InsideCommission)
        {
            reasons.Add(OutsideCommission);
        }

        if (reading.VisibleOutside)
        {
            reasons.Add(VisibleOutside);
        }

        return new FloorVerdict(reasons.Count == 0, reasons);
    }
}
