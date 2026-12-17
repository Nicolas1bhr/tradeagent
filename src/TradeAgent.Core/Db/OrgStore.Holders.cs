using System.Globalization;

namespace TradeAgent.Core.Db;

/// <summary>What became of a holder on a mandate its decider waits on: that it cannot be started, and why, or that it ran again (<c>U-org-stalls</c>).</summary>
public sealed record HolderNews(long EventId, string MandateId, string Holder, bool Runs, DateTimeOffset At, string Why);

/// <summary>
/// A HOLDER THE HOST CANNOT START, SAID TO WHOEVER DECIDES ITS MANDATE (<c>U-org-stalls</c> item 2). The host keeps such a position's wakes and tries it
/// again under its backoff, and tells the owner; the position that asked for the work saw an issued mandate and no word until its deadline. The two
/// events here are ANNOTATIONS (<see cref="MandateEventKind.Annotations"/>): the mandate owes, admits and is judged exactly as before, its holder's
/// wakes are untouched, and nothing the gate, a cell or a proof decides is asked or changed here.
///
/// <para><b>Once, and once when it is over.</b> One <see cref="MandateEventKind.HolderHeld"/> opens it and the next
/// <see cref="MandateEventKind.HolderRuns"/> ends it; while it is open no refusal writes another, whatever its words. Each wakes the decider at most
/// once, and the second only where the first was read: a decider that was never shown the one has nothing to be told back.</para>
/// </summary>
public sealed partial class OrgStore
{
    /// <summary>
    /// <paramref name="holder"/> CANNOT BE STARTED, IN THE HOST'S OWN WORDS: each open mandate it owes work on, that says so nowhere yet, records it
    /// and wakes its decider once. Answers how many. A mandate that waits on its decider is left alone — nothing of it waits on the holder —
    /// and so is one past its deadline, which the sweep closes.
    /// </summary>
    public int HolderHeld(string holder, string why, DateTimeOffset now)
    {
        bool Untold(string id) => OpenHold(id) is null && Mandate(id)!.Deadline > now;
        if (!MandatesOwedBy(holder).Any(Untold)) return 0;   // the look at every refused pass: it takes the writer's place only with something to write
        return db.Write(_ =>
        {
            var told = 0;
            foreach (var m in MandatesOwedBy(holder).Where(Untold).Select(id => Mandate(id)!))
            {
                var held = AppendMandateEvent(m.Id, now, MandateEventKind.HolderHeld, AppActor, null, why, []);
                new MissionEventStore(db).Raise(MissionEventIds.HolderHeld(m.Id, held.Id), MissionEventKind.Escalation, now, payload: m.Id, role: m.Decider);
                told++;
            }
            return told;
        });
    }

    /// <summary>
    /// <paramref name="holder"/> RAN A TURN TO ITS END, so nothing holds it: each open mandate that said it could not be started says it can again. Its
    /// decider is woken once for it where it had read the first and still waits on the holder; where it had not, the first wake is withdrawn and
    /// nothing is said at all. A mandate whose own wake the refusal had settled (<see cref="RefusalKind.Position"/>) is given one again: nothing
    /// else would ever ask the holder for it. Answers how many it ended.
    /// </summary>
    public int HolderRuns(string holder, DateTimeOffset now)
    {
        List<string> Held() => [.. OpenMandatesHeld(holder).Where(id => OpenHold(id) is not null)];
        if (Held().Count == 0) return 0;
        return db.Write(_ =>
        {
            var events = new MissionEventStore(db);
            var ended = 0;
            foreach (var m in Held().Select(id => Mandate(id)!))
            {
                var held = OpenHold(m.Id)!;
                var told = ToldOf(m, held.Id);
                var runs = AppendMandateEvent(m.Id, now, MandateEventKind.HolderRuns, AppActor, null, null, [held.Id.ToString(CultureInfo.InvariantCulture)]);
                HoldOver(m.Id, now, $"its holder {holder} runs again");
                ended++;
                if (MandateStatus(m.Id) is not (MandateEventKind.Issued or MandateEventKind.Retry or MandateEventKind.Rejected)) continue;
                if (told)
                    events.Raise(MissionEventIds.HolderRuns(m.Id, runs.Id), MissionEventKind.Escalation, now, payload: m.Id, role: m.Decider);
                if (!HasUntakenWake(m.Id) && !LaunchedSince(m.Id, held.At)) RaiseMandateWake(m, runs, now);
            }
            return ended;
        });
    }

    /// <summary>
    /// WHAT <paramref name="decider"/> HAS NOT BEEN SHOWN OF THE HOLDERS IT WAITS ON, oldest first, over the open mandates it decides: the hold that
    /// stands, or the end of one it was shown. One that came and went between two of its turns is not there.
    /// </summary>
    public IReadOnlyList<HolderNews> HolderNewsUnshown(string decider) => db.Read(_ =>
    {
        var news = new List<HolderNews>();
        foreach (var m in MandatesOf(decider).Where(m => m.Decider == decider && IsOpen(m.Id)))
        {
            if (MandateEvents(m.Id).LastOrDefault(IsHold) is not { } last || Shown(decider, last.Id)) continue;
            var runs = last.Kind == MandateEventKind.HolderRuns;
            if (runs && !Shown(decider, long.Parse(last.Evidence[0], CultureInfo.InvariantCulture))) continue;
            news.Add(new HolderNews(last.Id, m.Id, m.Holder, runs, last.At, last.Reason ?? ""));
        }
        return (IReadOnlyList<HolderNews>)[.. news.OrderBy(n => n.EventId)];
    });

    static bool IsHold(MandateEventRow e) => e.Kind is MandateEventKind.HolderHeld or MandateEventKind.HolderRuns;

    /// <summary>The standing <see cref="MandateEventKind.HolderHeld"/> of <paramref name="mandateId"/>, or null where its holder is held by nothing recorded.</summary>
    MandateEventRow? OpenHold(string mandateId) =>
        MandateEvents(mandateId).LastOrDefault(IsHold) is { Kind: MandateEventKind.HolderHeld } held ? held : null;

    /// <summary>The wakes of <paramref name="mandateId"/>'s holds to its decider, oldest first: the id, and the launch that took it or null.</summary>
    List<(string Id, string? By)> HoldWakes(string mandateId)
    {
        using var c = db.Cmd("SELECT id, consumed_by FROM mission_event WHERE kind = $k AND payload = $m ORDER BY rowid", ("$k", MissionEventKind.Escalation), ("$m", mandateId));
        using var r = c.ExecuteReader();
        var wakes = new List<(string, string?)>();
        while (r.Read())
            if (r.GetString(0) is var id && (MissionEventIds.IsHolderHeld(id) || MissionEventIds.IsHolderRuns(id))) wakes.Add((id, Sql.S(r.GetValue(1))));
        return wakes;
    }

    /// <summary>
    /// A HOLD THAT IS OVER, OR WHOSE MANDATE IS, WAKES NOBODY: its untaken wakes are closed by no launch. Called only inside a writer's own write.
    /// </summary>
    void HoldOver(string mandateId, DateTimeOffset at, string why) =>
        new MissionEventStore(db).CloseMandateWakes(mandateId, at, MissionEventDisposition.Withdrawn, why,
            [.. HoldWakes(mandateId).Where(w => w.By is null).Select(w => w.Id)], MissionEventKind.Escalation);

    /// <summary>Whether the decider was told of hold <paramref name="held"/>: shown it, or a turn that took its wake runs now and reads it.</summary>
    bool ToldOf(MandateRow m, long held)
    {
        if (Shown(m.Decider, held)) return true;
        var mine = MissionEventIds.HolderHeld(m.Id, held);
        if (HoldWakes(m.Id).LastOrDefault(w => w.Id.StartsWith(mine, StringComparison.Ordinal)).By is not { } by) return false;
        using var c = db.Cmd("SELECT EXISTS (SELECT 1 FROM ai_attempt WHERE id = $a AND state = 'LAUNCHED')", ("$a", by));
        return Convert.ToInt64(c.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>Whether a committed launch of <paramref name="position"/> was shown the mandate event <paramref name="eventId"/> (<c>ai_attempt_input</c>).</summary>
    bool Shown(string position, long eventId)
    {
        using var c = db.Cmd("""
            SELECT EXISTS (SELECT 1 FROM ai_attempt_input i JOIN ai_attempt a ON a.id = i.attempt_id
                            WHERE i.kind = $kind AND i.ref_id = $e AND a.role = $p)
            """, ("$kind", PacketInputKind.MandateEvent), ("$e", eventId.ToString(CultureInfo.InvariantCulture)), ("$p", position));
        return Convert.ToInt64(c.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }

    /// <summary>Whether a launch was charged to <paramref name="mandateId"/> at or after <paramref name="since"/>.</summary>
    bool LaunchedSince(string mandateId, DateTimeOffset since)
    {
        using var c = db.Cmd("SELECT EXISTS (SELECT 1 FROM ai_attempt WHERE mandate_id = $m AND started_at >= $at)", ("$m", mandateId), ("$at", Sql.T(since)));
        return Convert.ToInt64(c.ExecuteScalar(), CultureInfo.InvariantCulture) != 0;
    }
}
