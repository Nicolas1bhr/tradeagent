namespace TradeAgent.Core.Db;

public sealed partial class OrgStore
{
    /// <summary>
    /// HOW OFTEN AN EXECUTOR NOBODY HAS ASKED ANYTHING IS WOKEN TO TEST AN IDEA OF ITS OWN (<c>U-own-ideas</c>), or null where it is not. It is the
    /// organisation's one seat with a shell, and until this it had no clock at all: it turned for a mandate and never without one, so an idea waited
    /// for somebody to authorise it. It applies to an active member — never a head, staff, the legacy pair or a position whose unit is closed — while it
    /// holds no open mandate, and it ends at the pass after one is given.
    ///
    /// <para><b>It buys nothing by itself.</b> The interval is the chief's own backstop (<see cref="ChiefFloorEvery"/>: the board's floor, never under the
    /// four hours shipped), so an executor that does nothing costs at most six turns a day; each turn is admitted against its unit's envelope up to the
    /// day-total like any other, each run against the trial budgets, and it places no order. An executor in the middle of something asks for its next
    /// wake itself, held to its own level's floor. A board that holds no ceiling holds no clock for it either.</para>
    /// </summary>
    public TimeSpan? OwnIdeaEvery(string position, RewakeFloors policy) => db.Read(_ =>
        ChiefFloorEvery(policy) is { } every && WorksOnItsOwn(position) ? every : (TimeSpan?)null);

    /// <summary>
    /// WHETHER <paramref name="position"/> IS FREE TO WORK ON AN IDEA OF ITS OWN: an active executor in an open unit that holds no open mandate, whoever
    /// would decide one. Rows only: no agent writes one of them.
    /// </summary>
    public bool WorksOnItsOwn(string position) => db.Read(_ =>
        !CouncilRoles.IsKnown(position)
        && OrgPlace.Of(Standing(position)) == OrgPlace.Executor
        && Position(position) is { Status: OrgPositionStatus.Active } row
        && Units().Any(u => u.Id == row.UnitId && u.Status != OrgUnitStatus.Closed)
        && OpenMandatesHeldBy(position) == 0);
}
