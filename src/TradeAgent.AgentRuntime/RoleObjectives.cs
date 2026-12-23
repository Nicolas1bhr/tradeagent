using TradeAgent.Core;
using TradeAgent.Core.Db;

namespace TradeAgent.AgentRuntime;

/// <summary>
/// ONE OPEN PIECE OF WORK A ROLE OWNS: which objective it is an instance of, and the entity it is about —
/// an owner message's event id, a request id, a boundary id, a position, a deployment.
/// </summary>
public sealed record RoleObjective(string Kind, string Entity, RoleObjectiveUnit? Unit = null);

/// <summary>
/// THE UNIT AN OBJECTIVE IS ABOUT, as the chart holds it (<c>U-head-staffs</c>): its id, its kind and the instant the fact behind the objective
/// was recorded — the unit's charter for a vacant head, the head's hire for a head with no mandate — and, for a vacant head, the positions
/// the unit holds that have not ended, so its line never calls a unit with members empty (0 on the other kind). App rows only, so the packet
/// can say what is wanted in the app's words; null on every kind that is not about a unit.
/// </summary>
public sealed record RoleObjectiveUnit(string Id, string Kind, DateTimeOffset Since, int Positions = 0);

/// <summary>
/// WHAT EACH ROLE IS FOR, AS THE APP RECORDS IT — the desired world of <c>docs/VISION.md</c> § 6.7, as app data
/// (<c>U-reconcile-wakes</c>).
///
/// <para><b>Kinds in code, instances derived at read.</b> The kinds are this class's constants, per role, and
/// versioned with the build as the canon is: <see cref="Version"/> rides every attempt's context, so two builds are
/// compared by what their attempts say, with no rung and no table. An instance is never stored: it is read from the
/// rows that open it — the wake queue, the request ledger, the boundary ledger, the deployments — so nothing is copied,
/// a restart loses nothing, and the only way to open one is for the app to have recorded the fact it is about.</para>
///
/// <para><b>Nothing an agent writes opens one.</b> No op, verb, argument, setting or file names an objective; this
/// class has no writer at all, and the one thing it is handed that is not a row — the chair's book — is the host's own
/// last read of the platform, never anything a role said about it. An objective says WHAT is wanted and never how
/// (<c>docs/PRINCIPLES.md</c>, "Autonomy is the default inside authority"): it decides only whether the app's own look
/// is worth paying for.</para>
///
/// <para><b>What it decides.</b> <c>MissionLoop.Schedule</c> raises a role's scheduled look only while it holds an
/// open instance, and closes a pending one when it holds none. Every real event still wakes the role it is for —
/// this is about the clock, not about the queue.</para>
/// </summary>
public static class RoleObjectives
{
    /// <summary>
    /// THE OBJECTIVES' VERSION, written into every attempt's context (<c>objectives_version</c>). Raised whenever a
    /// kind is added, removed or derived differently — the attempt that ran under the old meaning stays true about
    /// what it ran under.
    /// </summary>
    public const int Version = 7;

    /// <summary>Operations: every message the owner typed reaches a turn, and that turn's outcome is written.</summary>
    public const string OwnerAnswered = "owner-message-answered";

    /// <summary>
    /// Operations: every request in its book reaches a final state. A paper deployment's requests are the app's own
    /// run of a Research version and are not the chair's.
    /// </summary>
    public const string RequestFinal = "request-final";

    /// <summary>Operations: every position in its book is watched — and an unread book counts as one.</summary>
    public const string PositionWatched = "position-watched";

    /// <summary>Both: every consequential boundary open to the director is assessed by it.</summary>
    public const string BoundaryAssessed = "boundary-assessed";

    /// <summary>Research: every verdict the referee delivered on its versions is taken by a turn.</summary>
    public const string VerdictRead = "verdict-read";

    /// <summary>Research: every forward run of its versions is followed while it runs.</summary>
    public const string ForwardRunFollowed = "forward-run-followed";

    /// <summary>
    /// Research: its research mandate — hypotheses, data, backtests. STANDING, so always open: research is the work
    /// that has no event behind it, and its look keeps the decayed pace <c>U-quiet-review</c> gave it.
    /// </summary>
    public const string ResearchMandate = "research-mandate";

    /// <summary>
    /// A MANDATE THIS POSITION HOLDS AND OWES WORK ON (<c>U-org-assignments-a</c>): issued to it, retried by code or sent back by a
    /// rejection. Closed by its delivery, its decline, or its decider's cancellation; the entity is the mandate's id.
    /// </summary>
    public const string MandateOwed = "mandate-owed";

    /// <summary>A SEALED DELIVERY ON A MANDATE THIS POSITION DECIDES, waiting on its judgment (<c>mandate-accept</c> / <c>mandate-reject</c>).</summary>
    public const string DeliveryToJudge = "delivery-to-judge";

    /// <summary>A MANDATE THIS POSITION DECIDES THAT CODE ESCALATED: retries stopped, and the decision is its own.</summary>
    public const string EscalationOpen = "escalation-open";

    /// <summary>A MANDATE THIS POSITION DECIDES THAT PASSED ITS DEADLINE, until a turn of its own has been woken for it.</summary>
    public const string MandateExpired = "mandate-expired";

    /// <summary>
    /// A PROPOSAL A HOLDER MADE ON A MANDATE THIS POSITION DECIDES (<c>U-org-verbs-a</c>), until a turn of its own has been woken
    /// for it: an off-path finding always reaches the head (ORCHESTRATION § 2.5). The entity is the mandate's id.
    /// </summary>
    public const string ProposalUnread = "proposal-unread";

    /// <summary>
    /// A UNIT DIRECTLY UNDER THE ONE THIS POSITION HEADS WHOSE HEAD IS VACANT (<c>U-head-staffs</c>, v5; D13-hire): only its parent's head may
    /// appoint one, so the vacancy is that head's open work until it does. Closed by the hire with its head flag, or the unit's closing. The
    /// entity is the unit's id.
    /// </summary>
    public const string UnitUnstaffed = "unit-unstaffed";

    /// <summary>
    /// AN ACTIVE HEAD OF A UNIT UNDER THE ONE THIS POSITION HEADS, HOLDING NO OPEN MANDATE THIS POSITION DECIDES (<c>U-head-staffs</c>, v5): the
    /// same gap one arrow after the appointment. Closed by one mandate-assign. The entity is that head's position id.
    /// </summary>
    public const string HeadUnmandated = "head-unmandated";

    /// <summary>
    /// AN ACTIVE EXECUTOR THIS POSITION ANSWERS FOR, HOLDING NO OPEN MANDATE FROM ANYONE (<c>U-kit-reach</c>, v6): a member of the unit it
    /// heads, or of one under its own with no active head. The same gap at the last arrow: an executor has no clock, so nothing else ever
    /// says one is there. Closed by any mandate it is given, or its end. The entity is the executor's position id. (Since <c>U-own-ideas</c> it is
    /// woken for an idea of its own meanwhile; it is still its head's to use.)
    /// </summary>
    public const string ExecutorUnmandated = "executor-unmandated";

    /// <summary>
    /// AN IDEA OF ITS OWN, TESTED (<c>U-own-ideas</c>, v7): an active executor's while it holds no open mandate from anyone. It used to own nothing then, so
    /// the one seat that can run code slept until somebody authorised a question. Closed by any mandate it is given. The entity is its own position id.
    /// </summary>
    public const string OwnIdea = "own-idea";

    /// <summary>The entity of <see cref="PositionWatched"/> when the host has no reading of the book to give.</summary>
    public const string UnreadBook = "the book has not been read";

    /// <summary>The request ledger's rows not in a final state, every non-terminal state of the machine named.</summary>
    static readonly string NotFinal = "execution_state IN ("
        + string.Join(",", Enum.GetValues<ExecutionState>().Where(s => !OrderStateMachine.IsTerminal(s)).Select(s => $"'{s}'"))
        + ")";

    /// <summary>
    /// The objective kinds a role holds, in this build (<c>U-org-assignments-a</c>, version 3; <c>U-org-verbs-a</c>, version 4 — a
    /// head also owns the proposals it has not yet been woken for; <c>U-head-staffs</c>, version 5 — and a unit under its own with no head,
    /// or whose head holds no mandate from it; <c>U-kit-reach</c>, version 6 — and an executor it answers for with no open
    /// mandate): the legacy pair's, each by its exact id, unchanged; a HEAD after them (<paramref name="kind"/> as the chart derives it)
    /// owns the owner's words addressed to it (<c>U-org-wakes</c>), the mandates it holds, and — as a decider — its deliveries to judge, its escalations and its
    /// mandates past their deadline; the staff owns the mandates it holds and nothing else; an executor the mandates it holds and, while it holds
    /// none, an idea of its own (<c>U-own-ideas</c>, version 7; ORCHESTRATION § 2.5); a position whose kind is not given holds NONE.
    /// </summary>
    public static IReadOnlyList<string> KindsOf(string role, string? kind = null) => role switch
    {
        CouncilRoles.Operations => [OwnerAnswered, RequestFinal, PositionWatched, BoundaryAssessed],
        CouncilRoles.Research => [ResearchMandate, VerdictRead, ForwardRunFollowed, BoundaryAssessed],
        _ when kind == OrgPositionKind.Head => [OwnerAnswered, MandateOwed, DeliveryToJudge, EscalationOpen, MandateExpired, ProposalUnread,
            UnitUnstaffed, HeadUnmandated, ExecutorUnmandated],
        _ when kind == OrgPositionKind.Member => [MandateOwed, OwnIdea],
        _ when kind is not null => [MandateOwed],
        _ => []
    };

    /// <summary>
    /// EVERY INSTANCE OPEN FOR <paramref name="role"/> NOW, read from the rows that open them.
    ///
    /// <para><paramref name="book"/> is the chair's positions as the host last read them from the platform — one
    /// line each — or null where it holds no reading (none taken yet, or the last one failed): an unknown book is not
    /// an empty one, so null opens <see cref="PositionWatched"/> rather than closing it. It is a read the host already
    /// made: this never calls the platform.</para>
    ///
    /// <para>It throws when a ledger cannot be read; the loop then treats the role as one the host cannot speak for
    /// and keeps its look, the direction that costs a look rather than work.</para>
    /// </summary>
    public static IReadOnlyList<RoleObjective> Open(Database db, string role, IReadOnlyList<string>? book)
    {
        var open = new List<RoleObjective>();
        var events = new MissionEventStore(db);

        switch (role)
        {
            case CouncilRoles.Operations:
                // OPEN WHILE A TURN CAN STILL CLOSE IT, not only until a launch took it (review 1, finding 2): a
                // message no turn has taken, and one a launch took that has no outcome yet while that launch is in
                // flight or was lost — the loop re-raises a lost turn's words to the chair's next turn, and that
                // turn's outcome closes both. Nothing is open that no turn can close.
                foreach (var e in events.OwnerWordsOpen(role))
                    open.Add(new RoleObjective(OwnerAnswered, e.Id));

                // EVERY STATE THE STATE MACHINE CAN STILL LEAVE, from the machine itself: a request written and
                // not yet dispatched, or waiting for the owner's approval, has not reached a final state either.
                // `ExecutionRequestStore.Open()` is what is at the broker, and leaves both out.
                var deployments = new Deployments(db);
                foreach (var r in new ExecutionRequestStore(db).Query(NotFinal))
                    if (deployments.OpById(r.RequestId) is null)
                        open.Add(new RoleObjective(RequestFinal, r.RequestId));

                if (book is null) open.Add(new RoleObjective(PositionWatched, UnreadBook));
                else foreach (var p in book) open.Add(new RoleObjective(PositionWatched, p));
                break;

            case CouncilRoles.Research:
                open.Add(new RoleObjective(ResearchMandate, role));
                foreach (var e in events.Pending(MissionEventKind.Verdict, role))
                    open.Add(new RoleObjective(VerdictRead, e.Id));
                foreach (var d in new Deployments(db).Open())
                    open.Add(new RoleObjective(ForwardRunFollowed, d.Id));
                break;

            default:
                // A POSITION AFTER THE LEGACY PAIR, by the kind the chart derives for it now (U-org-wakes): a head owns the
                // owner's words addressed to it, read as the chair's are; anyone else owns nothing here.
                var org = new OrgStore(db);
                var kinds = KindsOf(role, org.Standing(role)?.Kind);
                if (kinds.Contains(OwnerAnswered))
                    foreach (var e in events.OwnerWordsOpen(role))
                        open.Add(new RoleObjective(OwnerAnswered, e.Id));

                // AND THE MANDATE'S LIFE (U-org-assignments-a, v3): a member owns its open mandates; a head also its deliveries
                // to judge, its escalations and its mandates past their deadline — each read from the mandate's latest event.
                if (kinds.Contains(MandateOwed))
                    foreach (var m in org.MandatesOwedBy(role)) open.Add(new RoleObjective(MandateOwed, m));
                if (kinds.Contains(OwnIdea) && org.WorksOnItsOwn(role)) open.Add(new RoleObjective(OwnIdea, role));
                if (kinds.Contains(DeliveryToJudge))
                    foreach (var m in org.DeliveriesToJudge(role)) open.Add(new RoleObjective(DeliveryToJudge, m));
                if (kinds.Contains(EscalationOpen))
                    foreach (var m in org.EscalationsFor(role)) open.Add(new RoleObjective(EscalationOpen, m));
                if (kinds.Contains(MandateExpired))
                    foreach (var m in org.ExpiredUnread(role)) open.Add(new RoleObjective(MandateExpired, m));
                if (kinds.Contains(ProposalUnread))
                    foreach (var m in org.ProposalsUnread(role)) open.Add(new RoleObjective(ProposalUnread, m));

                // AND THE UNITS UNDER ITS OWN (U-head-staffs, v5): one whose head is vacant, and one whose active head holds no mandate
                // from it — each read from the chart's rows, which only the app's own verbs write.
                if (kinds.Contains(UnitUnstaffed))
                    foreach (var u in org.UnstaffedUnder(role))
                        open.Add(new RoleObjective(UnitUnstaffed, u.Id, new RoleObjectiveUnit(u.Id, u.Kind, u.CreatedAt, org.PositionsNotEnded(u.Id))));
                if (kinds.Contains(HeadUnmandated))
                    foreach (var h in org.UnmandatedUnder(role))
                        open.Add(new RoleObjective(HeadUnmandated, h.Head!, new RoleObjectiveUnit(h.Unit.Id, h.Unit.Kind, h.HeadSince!.Value)));

                // AND THE EXECUTORS IT ANSWERS FOR WITH NOTHING ASKED OF THEM (U-kit-reach, v6): its own unit's, whoever hired them, and those
                // of a unit under it with no active head.
                if (kinds.Contains(ExecutorUnmandated))
                    foreach (var e in org.IdleExecutors(role))
                        open.Add(new RoleObjective(ExecutorUnmandated, e.Position, new RoleObjectiveUnit(e.Unit.Id, e.Unit.Kind, e.Since)));
                return open;
        }

        foreach (var b in new CouncilBoundaries(db).OpenFor(role))
            if (!b.Assessed) open.Add(new RoleObjective(BoundaryAssessed, b.Row.Id));

        return open;
    }
}
