using System.Globalization;

namespace TradeAgent.Core.Db;

/// <summary>
/// A HIRE THE ACTIVATION GATE DID NOT ADMIT WHEN IT WAS WRITTEN, and nothing has touched since (<see cref="OrgStore.WaitingHires"/>): the
/// position, the head that hired it, the launch it was hired from — whose price the activation's second turn is counted at — and the
/// <c>hired</c> event that decided it.
/// </summary>
public sealed record WaitingHire(string Position, string Hirer, string? HirerLaunch, long HiredEvent);

public sealed partial class OrgStore
{
    /// <summary>
    /// THE HIRES STILL WAITING FOR THE GATE (<c>U-kit-reach</c>). <see cref="Hire"/> asks it once, in its own write, and most of what it can answer
    /// passes: a day with no room for the two turns an activation wakes, an unconfined turn open beside it, a proof this host has not recorded
    /// yet. Asked once, such an answer was final — no verb activates a position, so its unit stood headed by a seat that never turns, or its
    /// executor never ran, until the owner pressed. The decision to hire was made; only the moment was wrong.
    ///
    /// <para><b>Only what its head decided and nothing has changed:</b> dormant, in an active unit, hired into that unit by a position that is
    /// active and still heads its parent, and neither activated, retired nor vetoed since, nor its unit closed, merged or restored. So a position the
    /// owner's veto restored stays dormant, as he left it, and so does one whose hirer no longer has the right to hire it.</para>
    /// </summary>
    public IReadOnlyList<WaitingHire> WaitingHires() => db.Read(_ =>
    {
        using var c = db.Cmd("""
            SELECT p.id, h.decider, h.id, h.detail
              FROM org_position p
              JOIN org_unit u ON u.id = p.unit_id AND u.status = $active
              JOIN org_unit above ON above.id = u.parent_id
              JOIN org_event h ON h.position_id = p.id AND h.kind = $hired AND h.unit_id = u.id
              JOIN org_position by_whom ON by_whom.id = h.decider AND by_whom.status = $active
             WHERE p.status = $dormant AND above.head_position_id = h.decider
               AND NOT EXISTS (SELECT 1 FROM org_event since WHERE since.id > h.id
                                  AND ((since.position_id = p.id AND since.kind IN ($activated, $retired, $vetoed))
                                    OR (since.unit_id = u.id AND since.position_id IS NULL AND since.kind IN ($closed, $merged, $vetoed))))
             ORDER BY h.id
            """, ("$active", OrgPositionStatus.Active), ("$dormant", OrgPositionStatus.Dormant), ("$hired", OrgEventKind.Hired),
            ("$activated", OrgEventKind.Activated), ("$retired", OrgEventKind.Retired), ("$vetoed", OrgEventKind.Vetoed),
            ("$closed", OrgEventKind.Closed), ("$merged", OrgEventKind.Merged));
        var found = new List<(string Position, string Hirer, long Event, string Detail)>();
        using (var r = c.ExecuteReader())
            while (r.Read()) found.Add((r.GetString(0), r.GetString(1), r.GetInt64(2), r.GetString(3)));
        return (IReadOnlyList<WaitingHire>)
        [
            .. found.Select(f => new WaitingHire(f.Position, f.Hirer,
                DetailValue(f.Detail, "decision") is { } decision ? Decision(decision)?.Attempt : null, f.Event))
        ];
    });

    /// <summary>
    /// ASKS THE GATE AGAIN FOR ONE WAITING HIRE, and activates it where the answer is now yes — the same question, the same write and the same two
    /// wakes as at its hire (<see cref="Hire"/>): <paramref name="activation"/> answers null where it may run, else why not; its <c>activated</c>
    /// event is decided by the head that hired it and names that hire; its hirer's wake keeps its floor. False, and nothing written, where the
    /// answer is still no, where it throws, or where the hire no longer waits.
    /// </summary>
    public bool ActivateWaiting(WaitingHire hire, Func<string, string?> activation, RewakeFloors floors, DateTimeOffset now) => db.Write(_ =>
    {
        if (!WaitingHires().Contains(hire) || Position(hire.Position) is not { } row) return false;
        try { if (activation(hire.Position) is not null) return false; }
        catch (Exception) { return false; }
        using (var c = db.Cmd("UPDATE org_position SET status = $active WHERE id = $p AND status = $dormant",
                   ("$active", OrgPositionStatus.Active), ("$p", hire.Position), ("$dormant", OrgPositionStatus.Dormant)))
            if (c.ExecuteNonQuery() != 1) return false;
        var activated = Event(now, row.UnitId, hire.Position, OrgEventKind.Activated, hire.Hirer,
            $"position={hire.Position} unit={row.UnitId} was={OrgPositionStatus.Dormant} by=hire event={hire.HiredEvent.ToString(CultureInfo.InvariantCulture)} asked=again");
        WakeActivated(hire.Position, hire.Hirer, activated, now, floors);
        return true;
    });
}
