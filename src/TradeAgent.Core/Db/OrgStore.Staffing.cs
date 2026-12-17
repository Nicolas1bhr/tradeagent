namespace TradeAgent.Core.Db;

/// <summary>A unit directly under one a position heads, with what its staffing reads on the chart (<c>U-head-staffs</c>).</summary>
public sealed record StaffedUnit(OrgUnitRow Unit, string? Head, DateTimeOffset? HeadSince);

/// <summary>An active executor that holds no open mandate, with the unit it is in and when it was hired (<c>U-kit-reach</c>).</summary>
public sealed record IdleExecutor(string Position, OrgUnitRow Unit, DateTimeOffset Since);

/// <summary>
/// ONE POSITION OF A UNIT AS THE HEAD ANSWERABLE FOR IT READS IT (<c>U-kit-reach</c>): its id — the only name <c>mandate-assign</c> takes —
/// its place (<see cref="OrgPlace.Head"/>, <see cref="OrgPlace.Staff"/> or <see cref="OrgPlace.Executor"/>), its status and how many open
/// mandates it holds, whoever decides them.
/// </summary>
public sealed record UnitPosition(string Id, string Place, string Status, int OpenMandates);

public sealed partial class OrgStore
{
    // ---- what a head owes the units under its own (RoleObjectives v5, U-head-staffs; D13-hire § 4.1) --------------------------------

    /// <summary>
    /// THE UNITS DIRECTLY UNDER THE ONE <paramref name="head"/> HEADS, not closed, in the order they were created — read in one snapshot. The
    /// root is under nobody, so it is never among them. Empty for a position that heads no unit.
    /// </summary>
    IReadOnlyList<OrgUnitRow> UnitsUnder(string head)
    {
        var units = Units();
        var mine = units.Where(u => u.HeadPositionId == head).Select(u => u.Id).ToHashSet(StringComparer.Ordinal);
        return [.. units.Where(u => u.ParentId is { } parent && mine.Contains(parent) && u.Status != OrgUnitStatus.Closed)];
    }

    /// <summary>
    /// EVERY UNIT UNDER <paramref name="head"/>'S OWN WHOSE HEAD IS VACANT: its parent's head is the one the rights matrix lets appoint it, so the
    /// vacancy is that head's open work until it does — whatever the unit already holds. A member is never its unit's head: a team's members
    /// are hired by the head above it, and led by the team's own head (docs/ORGANISATION.md § 2, "a head manager who decides"), so a member
    /// hired without the head flag, or a head retired while its members stay, leaves the vacancy open (Mac review 1). A staff unit has no head
    /// by design; the legacy divisions are headed. Rows only: the chart the app's own verbs wrote.
    /// </summary>
    public IReadOnlyList<OrgUnitRow> UnstaffedUnder(string head) => db.Read(_ =>
        (IReadOnlyList<OrgUnitRow>)[.. UnitsUnder(head).Where(u => u.HeadPositionId is null && u.Kind != OrgUnitKind.Staff)]);

    /// <summary>
    /// EVERY ACTIVE HEAD OF A UNIT UNDER <paramref name="head"/>'S OWN THAT HOLDS NO OPEN MANDATE <paramref name="head"/> DECIDES — the same gap one
    /// arrow later: appointed, and given no work by the one who appointed it. A dormant head runs nothing yet, and the legacy pair, who head the
    /// legacy divisions, are never counted: their work is not the organisation's mandates. One mandate-assign closes it; a mandate decided by
    /// anyone else does not.
    /// </summary>
    public IReadOnlyList<StaffedUnit> UnmandatedUnder(string head) => db.Read(_ =>
    {
        var closing = MandateEventKind.Closing.Select((_, i) => $"$c{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToArray();
        var found = new List<StaffedUnit>();
        foreach (var unit in UnitsUnder(head))
        {
            if (unit.HeadPositionId is not { } sitting || CouncilRoles.IsKnown(sitting)) continue;
            if (Position(sitting) is not { Status: OrgPositionStatus.Active } position) continue;
            using var c = db.Cmd($"""
                SELECT COUNT(*) FROM org_mandate m
                 WHERE m.holder = $holder AND m.decider = $decider
                   AND {LatestStatus} NOT IN ({string.Join(",", closing)})
                """, [("$holder", (object?)sitting), ("$decider", head),
                      .. closing.Select((n, i) => (n, (object?)MandateEventKind.Closing[i]))]);
            if (Convert.ToInt64(c.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 0)
                found.Add(new StaffedUnit(unit, sitting, position.CreatedAt));
        }
        return (IReadOnlyList<StaffedUnit>)found;
    });

    /// <summary>
    /// EVERY ACTIVE EXECUTOR <paramref name="head"/> ANSWERS FOR THAT HOLDS NO OPEN MANDATE, whoever would decide it (<c>U-kit-reach</c>): the
    /// members of the unit it heads, and those of a unit under its own with no ACTIVE head to give them work. An executor has no clock — it
    /// turns for a mandate and its own requests alone — so one nobody is told of sleeps for good; and a team's head never hired its
    /// executors, the head above it did, so its own packet is where it first reads that it has one. Any open mandate closes it, the head
    /// above's included: the executor then has work. A dormant one runs nothing yet. Rows only.
    /// </summary>
    public IReadOnlyList<IdleExecutor> IdleExecutors(string head) => db.Read(_ =>
    {
        var positions = Positions();
        bool Led(OrgUnitRow u) => u.HeadPositionId is { } h && positions.Any(p => p.Id == h && p.Status == OrgPositionStatus.Active);
        var answersFor = Units().Where(u => u.HeadPositionId == head && u.Status != OrgUnitStatus.Closed)
            .Concat(UnitsUnder(head).Where(u => u.Kind != OrgUnitKind.Staff && !Led(u)));
        return (IReadOnlyList<IdleExecutor>)
        [
            .. from unit in answersFor
               from p in positions
               where p.UnitId == unit.Id && p.Id != unit.HeadPositionId && p.Status == OrgPositionStatus.Active
                     && !CouncilRoles.IsKnown(p.Id) && OpenMandatesHeldBy(p.Id) == 0
               select new IdleExecutor(p.Id, unit, p.CreatedAt)
        ];
    });

    /// <summary>
    /// THE POSITIONS OF <paramref name="unitId"/> THAT HAVE NOT ENDED, its head first, then in the order they were hired — what <c>org-show</c>
    /// lists of the caller's own unit and of each under it (<c>U-kit-reach</c>). Read in one snapshot.
    /// </summary>
    public IReadOnlyList<UnitPosition> PositionsIn(string unitId) => db.Read(_ =>
    {
        if (Units().FirstOrDefault(u => u.Id == unitId) is not { } unit) return (IReadOnlyList<UnitPosition>)[];
        return
        [
            .. Positions().Where(p => p.UnitId == unitId && p.Status != OrgPositionStatus.Ended)
                .OrderBy(p => p.Id == unit.HeadPositionId ? 0 : 1)
                .Select(p => new UnitPosition(p.Id,
                    p.Id == unit.HeadPositionId ? OrgPlace.Head : unit.Kind == OrgUnitKind.Staff ? OrgPlace.Staff : OrgPlace.Executor,
                    p.Status, OpenMandatesHeldBy(p.Id)))
        ];
    });

    /// <summary>How many open mandates <paramref name="holder"/> holds, whoever decides them.</summary>
    public int OpenMandatesHeldBy(string holder) => OpenMandatesHeld(holder).Count;

    /// <summary>The open mandates <paramref name="holder"/> holds, by id, oldest first, whoever decides them.</summary>
    public IReadOnlyList<string> OpenMandatesHeld(string holder) => db.Read(_ =>
    {
        var closing = MandateEventKind.Closing.Select((_, i) => $"$c{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToArray();
        using var c = db.Cmd($"SELECT m.id FROM org_mandate m WHERE m.holder = $holder AND {LatestStatus} NOT IN ({string.Join(",", closing)}) ORDER BY m.created_at, m.id",
            [("$holder", (object?)holder), .. closing.Select((n, i) => (n, (object?)MandateEventKind.Closing[i]))]);
        using var r = c.ExecuteReader();
        var ids = new List<string>();
        while (r.Read()) ids.Add(r.GetString(0));
        return (IReadOnlyList<string>)ids;
    });

    /// <summary>
    /// THE UNITS DIRECTLY UNDER <paramref name="unitId"/>, not closed, in the order they were created, each with its head (null: vacant) — what
    /// <c>org-show</c> lists below the caller's own unit. Read in one snapshot.
    /// </summary>
    public IReadOnlyList<OrgUnitRow> Children(string unitId) => db.Read(_ =>
        (IReadOnlyList<OrgUnitRow>)[.. Units().Where(u => u.ParentId == unitId && u.Status != OrgUnitStatus.Closed)]);

    /// <summary>The positions of <paramref name="unitId"/> that have not ended, a dormant one included — as the hire's bound counts them.</summary>
    public int PositionsNotEnded(string unitId) => db.Read(_ =>
        Positions().Count(p => p.UnitId == unitId && p.Status != OrgPositionStatus.Ended));

    /// <summary>
    /// A UNIT'S COLLAPSE DATE WHERE IT WAS CHARTERED AS A BOUNDED EXPERIMENT, read from its <c>chartered</c> event as the earning test reads it,
    /// or null.
    /// </summary>
    public DateTimeOffset? CollapseBy(string unitId) => db.Read(_ => ExperimentUntil(unitId));
}
