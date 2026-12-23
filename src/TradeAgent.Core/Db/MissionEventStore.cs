using System.Globalization;
using Microsoft.Data.Sqlite;
using TradeAgent.Core.Data;

namespace TradeAgent.Core.Db;

/// <summary>
/// The reasons the AI is allowed to be woken. Strings rather than an enum because the row is
/// read by a human as often as by this code, and an unknown kind arriving from a newer build must
/// read as itself rather than as whichever enum member happens to be zero.
/// </summary>
public static class MissionEventKind
{
    /// <summary>The owner typed something while the AI was working. See <see cref="MissionOwnerMessage"/>.</summary>
    public const string Owner = "owner";

    /// <summary>
    /// A scan pass recorded material that ARRIVED in the owner's <c>inbox/</c>
    /// (<see cref="ScanResult.Arrived"/>). Never a role's own write and never the app's own file, so
    /// the words a turn is told — "new material arrived in <c>../inbox</c>" — are true by construction.
    /// </summary>
    public const string Inbox = "inbox";

    /// <summary>
    /// VALIDATED DATA ARRIVED — an ACCEPTED dataset the AI has never been told about.
    ///
    /// <para><c>docs/COUNCIL.md</c>:89-91 lists "validated data arrival" among the persisted events a
    /// role may be woken for, and until this unit nothing raised one: the owner could collect twelve
    /// months of history and the research process would find out at its next scheduled look, or not at
    /// all. Written only by <c>MarketDataService</c>, which is the app's own collector and has no verb
    /// and no pipe op behind it, and raised for Research — the role whose work it is.</para>
    ///
    /// <para>VALIDATED is the operative word. A REJECTED dataset raises nothing, and neither does a
    /// re-verification: <see cref="DatasetStore.Checked"/> re-hashes a row on every read and finding it
    /// unchanged is not news. The id is the dataset's own SHA-256 — the ENTITY
    /// (<c>docs/COUNCIL.md</c>:64) — so a rebuild that reproduces the same bytes raises an id the table
    /// already holds and buys nobody a turn.</para>
    /// </summary>
    public const string Data = "data";

    /// <summary>An execution reached the fill ledger.</summary>
    public const string Fill = "fill";

    /// <summary>A request reached a terminal state.</summary>
    public const string Order = "order";

    /// <summary>The local day turned over, so the spending allowance is a new one.</summary>
    public const string Renewal = "renewal";

    /// <summary>The AI asked to be woken later, in <c>next.json</c>.</summary>
    public const string Self = "self";

    /// <summary>
    /// Nothing happened and the owner still wants it to look. The heartbeat, and a setting — the
    /// fastest it comes round: it slows while only looks wake a role (<c>MissionLoop.NextLook</c>).
    /// </summary>
    public const string Review = "review";

    /// <summary>
    /// ANOTHER ROLE'S WORK ARRIVED, delivered by the app. The two kinds are the two directions —
    /// <c>report</c> up to the chair, <c>brief</c> down to Research — and both are written ONLY by
    /// <see cref="PublicationStore.Commit"/>, in the same transaction as the artifact they are
    /// about. A role cannot raise one, so neither can hand itself work or a paid turn.
    /// </summary>
    public const string Report = PublicationKind.Report;

    /// <inheritdoc cref="Report"/>
    public const string Brief = PublicationKind.Brief;

    /// <summary>
    /// TRADEAGENT'S OWN NOTE TO A ROLE ABOUT ITS VERSIONS — the paper allocation and the forward-run notes
    /// (<see cref="PublicationKind.Note"/>), written only by <see cref="PublicationStore.Commit"/>. Named here so the wake table
    /// classes it (<see cref="WakePriority"/>): a kind the queue holds and the table does not know is refused at raise.
    /// </summary>
    public const string Note = PublicationKind.Note;

    /// <summary>
    /// THE OTHER DIRECTOR'S ONE BOUNDED CHALLENGE, delivered (<see cref="PublicationKind.Challenge"/>), written only by
    /// <see cref="PublicationStore.Commit"/> from <see cref="CouncilBoundaries"/>. Named here for the wake table, as
    /// <see cref="Note"/> is.
    /// </summary>
    public const string Challenge = PublicationKind.Challenge;

    /// <summary>
    /// THE REFEREE ANSWERED. Written only by <see cref="PublicationStore.Commit"/>, in the same
    /// transaction as the promotion and the note that carries it, and keyed by the PROMOTION — the
    /// entity — so a repeated delivery of one judgement buys no second turn
    /// (<c>docs/COUNCIL.md</c>:64, "deduplicate boundary events by entity and revision, so repeated
    /// proposals cannot manufacture senior spend").
    /// </summary>
    public const string Verdict = PublicationKind.Verdict;

    /// <summary>
    /// A CONSEQUENTIAL BOUNDARY OPENED, and this role owes it an assessment.
    ///
    /// <para>Written only by <see cref="CouncilBoundaries.Open"/>, in the same transaction as the
    /// boundary row, and keyed by the boundary — whose own id is <c>kind:entity:revision</c>. That is
    /// <c>docs/COUNCIL.md</c>:64 twice over: the boundary is deduplicated by entity and revision, and the
    /// wake is deduplicated by the boundary, so a re-proposed promotion raises an id the table already
    /// holds and buys neither director a turn.</para>
    ///
    /// <para>TWO rows per boundary, one per role: one row consumed by whichever director reached it
    /// first would silently deny the other the turn the protocol requires it to take. (New material is
    /// ONE row, the chair's — <c>AppHost.InboxWake</c>; each role's Situation lists it since that role's
    /// own last turn.) "Two assessments are two turns" (:63) is a count of what the owner
    /// pays for, and these are the two.</para>
    /// </summary>
    public const string Boundary = "boundary";

    /// <summary>
    /// A CONSEQUENTIAL BOUNDARY'S DEADLINE IS NEAR AND THIS DIRECTOR HAS NOT ASSESSED IT (<c>U-reconcile-packet</c>).
    ///
    /// <para>Raised by the loop's own schedule, never by an agent: ONE row per boundary and director, keyed
    /// <see cref="MissionEventIds.Deadline"/>, due a quarter of the boundary's window before its deadline, and closed
    /// without a turn (<see cref="MissionEventStore.WithdrawDeadline"/>) once the director has assessed it or the
    /// boundary is settled. The boundary's opening wake is the first call; this is the one reminder, because a director
    /// that missed it would otherwise leave the decision to the app's default, and <c>next.json</c> cannot reach a
    /// deadline more than half an hour away.</para>
    /// </summary>
    public const string Deadline = "deadline";

    /// <summary>
    /// THE TAPE STORED SOMETHING NEW THAT RESEARCH OWNS (<c>U-reconcile-packet</c>): an exchange announcement, or a
    /// reading of a series an active deployment of one of its versions declares as a feature input — and only one
    /// whose source time is outside every holdout window the role's own reads are refused.
    ///
    /// <para>Raised by the app through the collector's delegate, never by an agent, and COALESCED: at most one untaken
    /// row per role (<see cref="MissionEventStore.RaiseCoalesced"/>), so a busy series buys at most one turn per turn
    /// taken. Its payload is <see cref="TapeWakePayload"/> — source, series, subject and count — and never an item's
    /// text: a tape item is untrusted data, and the turn reads it with the tape's own read, under the holdout. The holdout
    /// is asked again when the wake is admitted and when its packet is rendered (<see cref="TapeWakeRow"/>).</para>
    /// </summary>
    public const string Tape = "tape";

    /// <summary>
    /// A POSITION'S OUTPUT THE APP HELD, AND NEVER A WAKE (<c>U-org-rights</c>). A position after the legacy pair has no
    /// recipient for a file: its work reaches its mandate's issuer through <c>mandate-deliver</c> and nothing else
    /// (<c>U-org-assignments-a</c>, RULING Q1), so what it stages in <c>out/</c> STAYS HELD — it passes the relay's fence, is recorded as the app's own copy and published to nobody — and this row is that disposition. It
    /// is written CONSUMED, by no launch (<see cref="MissionEventStore.Hold"/>), so it is never due, buys nobody a turn and
    /// makes no launch look woken; the writer's next Situation reads it (<c>CouncilRelay.HeldNotices</c>).
    /// </summary>
    public const string Output = "output";

    /// <summary>
    /// A HEAD'S MAXIMUM INTERVAL REACHED (<c>U-org-wakes</c>; ORGANISATION §§ 10–11: "a maximum interval floors every head"):
    /// ONE pending row per head after the legacy pair, due at its last woken turn plus its level's maximum interval
    /// (<c>docs/VISION.md</c> § 7.5) — a floor every turn resets, never a periodic tick. Raised by the loop's own schedule,
    /// never by an agent; a pending one is replaced, consumed by no launch and superseded, when a turn moves the floor
    /// (<see cref="MissionEventStore.MoveCeiling"/>). The staff and the legacy pair get none, and a member one only while it holds no open mandate
    /// (<see cref="MissionEventStore.OwnIdeaWake"/>, <c>U-own-ideas</c>).
    /// </summary>
    public const string Ceiling = "ceiling";

    /// <summary>
    /// A MANDATE'S WORK IS OWED BY ITS HOLDER (<c>U-org-assignments-a</c>; ORCHESTRATION § 2.2): raised by the app — never by an
    /// agent — in the write that issued the mandate, that retried it after a clean failure, that a rejection sent back, or by the
    /// once-per-tick sweep for an open mandate nobody is working (§ 4 flow 3). Its payload is the mandate's id, and the launch
    /// that consumes it is charged to that mandate (<c>ai_attempt.mandate_id</c>, <see cref="AiAttemptStore.Begin"/>).
    /// </summary>
    public const string Mandate = "mandate";

    /// <summary>
    /// A SEALED DELIVERY WAITS ON ITS DECIDER (<c>U-org-assignments-a</c>): raised by the app in the delivery's own write when
    /// every check passed or the delivery named a deviation. Its payload is the mandate's id; the decider reads it with
    /// <c>mandate-show</c> and judges it with <c>mandate-accept</c> or <c>mandate-reject</c>.
    /// </summary>
    public const string Delivery = "delivery";

    /// <summary>
    /// A MANDATE CODE STOPPED RETRYING (<c>U-org-assignments-a</c>): the retry limit reached, half the allocation spent with
    /// nothing accepted, a decline, a launch its allocation could not admit, or the deadline passed — raised by the app to the
    /// decider in the very write that found it. Its payload is the mandate's id.
    /// </summary>
    public const string Escalation = "escalation";

    /// <summary>
    /// A HOLDER PROPOSED A FINDING BEYOND ITS MANDATE TO ITS DECIDER (<c>U-org-verbs-a</c>; ORCHESTRATION § 2.5: an off-path finding
    /// always reaches the head): raised by the app, ONCE, in the write that recorded the <c>proposed</c> event. Its payload is the
    /// mandate's id; the proposal is the holder's claim and carries no authority.
    /// </summary>
    public const string Proposal = "proposal";

    /// <summary>
    /// A PROPOSAL BEFORE THE SECURITY BOARD (<c>U-board-b2</c> item 4; R24 § 4.1: a board seat is woken by a proposal, "never on a
    /// heartbeat"): raised by the app, in the write that recorded the act's <c>proposed</c> event, ONCE for every OTHER active seat — never
    /// the proposer. Its payload is the act's id; it closes when the seat decides or the act closes.
    /// </summary>
    public const string Board = "board";

    /// <summary>
    /// A CUT RULE'S REVIEW REACHED ITS REVIEWER (<c>U-org-scorecards-b</c>; ORGANISATION § 8): raised by the app's review sweep, ONCE per
    /// rule, subject and period, in the write that recorded the <c>review</c> event (<see cref="OrgEventKind.Review"/>). Its payload is that
    /// event's id; the reviewer answers it with <c>org-review-answer</c>, a record — the review itself changes nothing.
    /// </summary>
    public const string CutReview = "cut-review";

    /// <summary>
    /// A POSITION WAS ACTIVATED (<c>U-org-autonomy</c> item 2; R25 D3, gap 5): raised by the app in the write that activated it, ONCE to the
    /// position itself and ONCE to the head that hired it — a hire that activated itself, or one the owner activated. Its payload is the
    /// activated position's id. It grants nothing: the activation gate still decides every launch.
    /// </summary>
    public const string Activated = "activated";

    /// <summary>
    /// THE OWNER'S ONE WAKE OF AN ACTIVE CHIEF (<c>U-chief-wake-once</c>): raised ONLY by his two-press "Wake the chief once" on the
    /// organisation's card, through <see cref="OrgStore.WakeChiefOnce"/>, in the write that records the <c>woken-once</c> event decided by
    /// the owner (<see cref="OrgEventKind.WokenOnce"/>); its payload is that event's id. No pipe op, verb or board act raises one. One press
    /// is one row, due now: it moves no ceiling, changes no interval and no value the board holds, and a failed turn is not retried on it.
    /// </summary>
    public const string OwnerWake = "owner-wake";
}

/// <summary>
/// THE PRIORITY CLASSES, IN ORGANISATION § 10'S ORDER AND READ FROM IT — "Priority when the allowance is short: app protection
/// and reconciliation (never AI-dependent) → the owner's words → unblocking an eligible deployment or required data → the
/// chief's strategy → research → housekeeping." A lower value is served first. This enum IS that sentence; nothing else in the
/// product restates the order (<c>U-org-wakes</c>, RULING Q3).
/// </summary>
public enum WakeClass
{
    /// <summary>"app protection and reconciliation (never AI-dependent)".</summary>
    Protection = 1,

    /// <summary>"the owner's words".</summary>
    OwnerWords = 2,

    /// <summary>"unblocking an eligible deployment or required data".</summary>
    Unblocking = 3,

    /// <summary>"the chief's strategy".</summary>
    Strategy = 4,

    /// <summary>"research".</summary>
    Research = 5,

    /// <summary>"housekeeping".</summary>
    Housekeeping = 6
}

/// <summary>
/// EVERY WAKE KIND'S PRIORITY CLASS — ONE CODE TABLE citing ORGANISATION § 10 (<c>U-org-wakes</c>, RULING Q3). The scheduler
/// serves the position holding the highest class among its due wakes, then the oldest due, then the shallowest unit, then the
/// id. A kind this table does not class is REFUSED at raise, in a sentence naming it — fail closed, never defaulted to a class
/// someone would then have to discover.
/// </summary>
public static class WakePriority
{
    /// <summary>The table. Each line names the § 10 words it follows.</summary>
    public static IReadOnlyDictionary<string, WakeClass> Table { get; } = new Dictionary<string, WakeClass>(StringComparer.Ordinal)
    {
        // "app protection and reconciliation": a fill moved the book, an order reached a final state — the book and the
        // broker are reconciled first.
        [MissionEventKind.Fill] = WakeClass.Protection,
        [MissionEventKind.Order] = WakeClass.Protection,

        // "the owner's words": what he typed, and what he dropped in his own folder.
        [MissionEventKind.Owner] = WakeClass.OwnerWords,
        [MissionEventKind.Inbox] = WakeClass.OwnerWords,
        // and his press that wakes the chief once (U-chief-wake-once): his word, as what he typed is.
        [MissionEventKind.OwnerWake] = WakeClass.OwnerWords,

        // "unblocking an eligible deployment or required data": a consequential boundary, its deadline and its challenge decide
        // a deployment; a dataset built and a tape reading stored are the required data.
        [MissionEventKind.Boundary] = WakeClass.Unblocking,
        [MissionEventKind.Deadline] = WakeClass.Unblocking,
        [MissionEventKind.Challenge] = WakeClass.Unblocking,
        [MissionEventKind.Data] = WakeClass.Unblocking,
        [MissionEventKind.Tape] = WakeClass.Unblocking,

        // "the chief's strategy": the agenda handed down.
        [MissionEventKind.Brief] = WakeClass.Strategy,

        // "research": the work itself — a report handed up, the referee's verdict, TradeAgent's note on a version's paper run,
        // and a position's own request to be woken for its work.
        [MissionEventKind.Report] = WakeClass.Research,
        [MissionEventKind.Verdict] = WakeClass.Research,
        [MissionEventKind.Note] = WakeClass.Research,
        [MissionEventKind.Self] = WakeClass.Research,

        // "research", again: the organisation's own work (U-org-assignments-a) — a mandate handed down to its holder, a delivery
        // handed up to its decider, and the escalation code raises when it stops retrying. The work itself, as a report is.
        [MissionEventKind.Mandate] = WakeClass.Research,
        [MissionEventKind.Delivery] = WakeClass.Research,
        [MissionEventKind.Escalation] = WakeClass.Research,

        // "research", too: a holder's proposal of a finding beyond its mandate (U-org-verbs-a) — classed with the escalation, the
        // other thing a mandate's life hands up to its decider; the work itself, as a report is.
        [MissionEventKind.Proposal] = WakeClass.Research,

        // "unblocking an eligible deployment or required data": a proposal before the security board (U-board-b2) holds a change of the
        // limits a deployment runs under until a second seat decides it — the decision another act waits on, as a boundary is.
        [MissionEventKind.Board] = WakeClass.Unblocking,

        // "research", too: a cut rule's review handed up to the head that answers for the unit (U-org-scorecards-b) — classed with the
        // escalation, the other thing the app hands a head when work is not paying; the work itself, as a report is.
        [MissionEventKind.CutReview] = WakeClass.Research,

        // "the chief's strategy": a position just activated, and the head that hired it (U-org-autonomy) — the agenda handed down to a new
        // seat, and the head told its hire runs.
        [MissionEventKind.Activated] = WakeClass.Strategy,

        // "housekeeping": the clock — the look, the day's renewal, a head's ceiling — and a held output, which is never due.
        [MissionEventKind.Review] = WakeClass.Housekeeping,
        [MissionEventKind.Renewal] = WakeClass.Housekeeping,
        [MissionEventKind.Ceiling] = WakeClass.Housekeeping,
        [MissionEventKind.Output] = WakeClass.Housekeeping
    };

    /// <summary>
    /// HOW LONG A DUE HOUSEKEEPING WAKE WAITS BEHIND THE RESEARCH QUEUE BEFORE IT STANDS IN IT (<see cref="MissionEventStore.Queue"/>). An hour:
    /// the floor between a team head's wakes, so an overdue ceiling costs a position at most one more of its own turns' spacing. It moves
    /// a wake in the queue, and raises, spends and admits nothing.
    /// </summary>
    public static readonly TimeSpan HousekeepingAgesAfter = TimeSpan.FromHours(1);

    /// <summary>The class of <paramref name="kind"/>, or null for a kind the table does not know.</summary>
    public static WakeClass? ClassOf(string? kind) =>
        kind is not null && Table.TryGetValue(kind, out var c) ? c : null;

    /// <summary>
    /// REFUSES A WAKE OF A KIND WITH NO CLASS, in a sentence naming it (RULING Q3). Every writer of <c>mission_event</c> asks
    /// this before its INSERT; nothing is written for a refused kind.
    /// </summary>
    /// <exception cref="ArgumentException">The kind has no class.</exception>
    public static void Require(string? kind)
    {
        if (ClassOf(kind) is null)
            throw new ArgumentException(
                $"a wake of kind '{kind}' has no priority class in the wake table, so it was not raised: "
                + "a kind is classed in WakePriority before anything may raise it.", nameof(kind));
    }

    /// <summary>
    /// The class of the row aliased <paramref name="column"/>, as SQL — a CASE over the table's own constants, NULL for a kind
    /// it does not know (such a row is never served).
    /// </summary>
    internal static string Sql(string column) =>
        $"CASE {column} " + string.Join(" ", Table.Select(kv => $"WHEN '{kv.Key}' THEN {(int)kv.Value}")) + " END";
}

/// <summary>One position with due wakes, as the scheduler ranks it: its highest class among them and its oldest due at that class.</summary>
public sealed record DueRole(string Role, WakeClass Class, DateTimeOffset OldestDue);

/// <summary>
/// WHAT A <see cref="MissionEventKind.Tape"/> WAKE SAYS, AND ALL IT SAYS: which source and series, which subject when the
/// new items are all of one (null when they span several), and how many — never an item's text, its URL or a figure.
/// </summary>
public sealed record TapeWakePayload(string Source, string Series, string? Subject, int Count);

/// <summary>
/// WHAT A <see cref="MissionEventKind.Tape"/> ROW HOLDS: what the wake says (<see cref="TapeWakePayload"/>'s four fields,
/// which read it back) and, for the app alone, each counted item's subject and source time — never its text — so the
/// holdout is asked again when the wake is admitted and when its packet is rendered (<c>U-reconcile-packet</c>, review
/// 1): a window declared after the raise takes the items it holds out of the count, and a wake it holds entirely is
/// closed without a turn (<see cref="MissionEventStore.WithdrawTape"/>). Never rendered.
/// </summary>
public sealed record TapeWakeRow(string Source, string Series, string? Subject, int Count, IReadOnlyList<TapeArrived> Items);

/// <summary>
/// WHAT BECAME OF A WAKE.
///
/// <para>The first two are the outcomes of a TURN and are written after one has run. The other three
/// are outcomes the APP reached without one, and that is the whole reason they exist: an owner's
/// message the software delegated, refused for want of allowance, or replaced by the same words sent
/// again is a message with a real answer, and paying for a turn to say so would be spending the
/// owner's money to tell them what the app already knew (<c>docs/COUNCIL.md</c> rule 10, and round
/// 4's "Owner text enters Operations' agenda first, with receipt, disposition and deadline").</para>
/// </summary>
public static class MissionEventDisposition
{
    /// <summary>The turn that consumed it ended with a reply.</summary>
    public const string Answered = "answered";

    /// <summary>The turn that consumed it failed. An owner's message is re-raised once; see the store.</summary>
    public const string Failed = "failed";

    /// <summary>
    /// THE APP TURNED IT INTO WORK FOR ANOTHER ROLE. Written by <c>CouncilRelay</c> when the turn
    /// that consumed the message published a brief, with that publication's id as the detail.
    ///
    /// <para>It is the strongest thing this software can say and it is a MEASURED co-occurrence, not
    /// a reading of the text: the same attempt consumed this wake and produced that artifact. The
    /// report says exactly that and no more.</para>
    /// </summary>
    public const string Delegated = "delegated";

    /// <summary>
    /// NOTHING COULD TAKE IT YET, and the detail is why — today the day's spending ceiling. The row
    /// stays UNCONSUMED, so the message is still owed a turn; this is a standing reason, replaced by
    /// the real outcome the moment one runs.
    /// </summary>
    public const string Blocked = "blocked";

    /// <summary>
    /// THE SAME WORDS ARRIVED AGAIN BEFORE ANYBODY LOOKED, and the later event's id is the detail.
    /// Only ever written on an EXACT text match, because "the same subject" is a judgment and this
    /// software is not entitled to make it — a message quietly superseded by one that merely looked
    /// similar is a question the owner asked and nobody answered.
    ///
    /// <para>Also what a scheduled look reads when the app replaced it with a sooner one
    /// (<see cref="MissionEventStore.BringLookForward"/>): two looks carry no words at all, so the
    /// match is exact by construction, and the sooner look's id is the detail.</para>
    /// </summary>
    public const string Superseded = "superseded";

    /// <summary>
    /// A SCHEDULED LOOK THE APP CLOSED BECAUSE THE ROLE IT WAS FOR HELD NO OPEN WORK
    /// (<see cref="MissionEventStore.WithdrawLooks"/>, <c>U-reconcile-wakes</c>). Consumed by no launch, so nothing can
    /// serve it, and the detail says why. Only two of the app's own wakes are ever closed this way: its payload-less look
    /// — a look is the app paying for the clock, and a role that owns nothing open has nothing for the clock to find — and
    /// a deadline wake whose director has assessed the boundary or whose boundary is settled
    /// (<see cref="MissionEventStore.WithdrawDeadline"/>, <c>U-reconcile-packet</c>).
    /// </summary>
    public const string Withdrawn = "withdrawn";

    /// <summary>
    /// AN OUTPUT PUBLISHED TO NOBODY (<see cref="MissionEventKind.Output"/>, <c>U-org-rights</c>): a position after the
    /// legacy pair staged it, the relay's fence attributed it to that position's launch, and it was recorded and handed to
    /// no one: a position's work reaches its mandate's issuer through <c>mandate-deliver</c>, and a staged file stays held
    /// (<c>U-org-assignments-a</c>, RULING Q1). The detail says so. An outcome the app
    /// reached without a turn, like <see cref="Withdrawn"/>; never a claim about a turn.
    /// </summary>
    public const string Held = "held";

    /// <summary>
    /// A WAKE FOR A POSITION THE ACTIVATION GATE REFUSED FOR WHAT IT IS (<see cref="RefusalKind.Position"/>, <c>U-org-wakes</c>):
    /// consumed by no launch (<see cref="MissionEventStore.NoLaunch"/>), at no cost, with the gate's sentence, and never retried —
    /// no later pass can make the position runnable, so a wake kept for it would be re-read on every pass for nothing. Never
    /// written on the owner's words (they stay owed, <see cref="Blocked"/> with the sentence) and never for a refusal about the
    /// host or the launch, which keeps every wake. An outcome the app reached without a turn, like <see cref="Withdrawn"/>.
    /// </summary>
    public const string Refused = "refused";
}

/// <summary>
/// The payload of an <see cref="MissionEventKind.Owner"/> event: what the owner typed, when it was
/// received, and — on the one retry a failed turn gets — which event this one replaces and what
/// went wrong with it.
///
/// The text is HERE and nowhere else once an event exists for it. A copy kept in memory beside the
/// row is the defect this replaces: the queue was a list on <c>AgentSession</c>, so a restart lost
/// both the words and the receipt the owner had already been shown.
/// </summary>
public sealed record MissionOwnerMessage(
    string Text, DateTimeOffset ReceivedAt, string? RetryOf = null, string? Failure = null);

/// <summary>
/// ONE OWNER MESSAGE STILL OWED A TURN (<see cref="MissionEventStore.OwnerWordsOwed"/>): its id, the role it is addressed to, when it was
/// received, the owner's words (a claim, his; null where the payload is not one this build writes), the reason no turn can take it
/// while it is blocked (the app's), and the launch that holds it, if one does.
/// </summary>
public sealed record OwedOwnerWord(string Id, string Addressee, DateTimeOffset ReceivedAt, string? Text, string? BlockedWhy, string? TakenBy);

/// <summary>
/// ONE REASON THE AI MAY TAKE A TURN, as the app wrote it down.
///
/// <see cref="Id"/> is deterministic per source, so raising the same fact twice is a no-op rather
/// than a second paid turn — see <see cref="MissionEventIds"/>.
/// </summary>
public sealed record MissionEvent
{
    public required string Id { get; init; }
    public required string Kind { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When this becomes eligible. Equal to <see cref="CreatedAt"/> for anything already true.</summary>
    public DateTimeOffset DueAt { get; init; }

    /// <summary>Small JSON, or null. Never large: this table is a queue, not a store of documents.</summary>
    public string? Payload { get; init; }

    public DateTimeOffset? ConsumedAt { get; init; }

    /// <summary>The <c>ai_attempt</c> id of the launch this wake was given to.</summary>
    public string? ConsumedBy { get; init; }

    public string? Disposition { get; init; }

    /// <summary>
    /// WHAT THE DISPOSITION POINTS AT, where it points at something: the publication a message was
    /// delegated into, the later event that superseded it, the reason nothing could take it.
    ///
    /// A column rather than a suffix on <see cref="Disposition"/> because the disposition is a closed
    /// vocabulary a query filters on and the detail is free text a person reads; one field carrying
    /// both would make every future filter a LIKE.
    /// </summary>
    public string? DispositionDetail { get; init; }

    /// <summary>
    /// WHICH COUNCIL ROLE THIS WAKE IS FOR. Null on every row written before the council existed,
    /// and read as the chair's — see <see cref="CouncilRoles.Or"/>. A wake belongs to exactly one
    /// role: a fact that concerns both (new material, the day's renewal) is TWO rows with two ids,
    /// because one row consumed by one role would silently deny the other the turn it was owed.
    /// </summary>
    public string? Role { get; init; }

    /// <summary>
    /// The position this wake is for, with a row that names none reading as the chair's — and a row that names one
    /// reading as exactly that one, never folded into the chair (<c>U-org-principals</c>).
    /// </summary>
    public string For => Role ?? CouncilRoles.Default;

    public bool Consumed => ConsumedAt is not null;
}

/// <summary>
/// THE IDS, WHICH ARE THE DEDUPLICATION.
///
/// Every one of these is a function of the FACT rather than of the moment it was noticed, which is
/// what makes a replay free: a reconnect serves every execution again, a restart re-reads the same
/// scan, a bridge repeats an order transition. Each of those raises an id the table already holds
/// and buys nothing. An id minted from a clock or a Guid would have made every one of them a turn.
/// </summary>
public static class MissionEventIds
{
    public static string Owner(long sequence) =>
        $"{MissionEventKind.Owner}:{sequence.ToString(CultureInfo.InvariantCulture)}";

    public static string Inbox(DateTimeOffset scanAt) =>
        $"{MissionEventKind.Inbox}:{scanAt.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture)}";

    public static string Fill(string executionId) => $"{MissionEventKind.Fill}:{executionId}";

    /// <summary>
    /// THE DATA WAKE, KEYED BY THE DATASET'S OWN SHA-256 AND NEVER BY THE PRESS THAT PRODUCED IT.
    ///
    /// <para>The normalised file's hash IS the dataset's identity — it is what the ledger re-reads to
    /// decide whether the row still stands — so a rebuild of the same raw files raises the id that is
    /// already there, which is what makes "the same evidence, delivered twice" free. Keyed by the
    /// collection attempt, an owner pressing rebuild four times would have bought four paid turns to
    /// be told the same thing (<c>docs/COUNCIL.md</c>:64).</para>
    /// </summary>
    public static string Data(string normalisedSha256) => $"{MissionEventKind.Data}:{normalisedSha256}";

    public static string Order(string requestId, string state) => $"{MissionEventKind.Order}:{requestId}:{state}";

    /// <summary>The LOCAL day, because the allowance the renewal is about is measured on the owner's wall clock.</summary>
    public static string Renewal(DateTimeOffset localMidnight) =>
        $"{MissionEventKind.Renewal}:{localMidnight.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    public static string Self(string attemptId) => $"{MissionEventKind.Self}:{attemptId}";

    /// <summary>
    /// ONE HEAD'S CEILING WAKE, keyed by the instant it is due: the same floor raised twice is one row, and a floor a turn moved
    /// is a new one. <paramref name="again"/> is set only when a floor returns to an instant whose row is already closed — a
    /// superseded floor keeps its record, and the returning one is a new row keyed by when it was raised again
    /// (<see cref="MissionEventStore.MoveCeiling"/>).
    /// </summary>
    public static string Ceiling(string position, DateTimeOffset due, DateTimeOffset? again = null) =>
        ForRole($"{MissionEventKind.Ceiling}:{Instant(due)}{(again is { } a ? $"@{Instant(a)}" : "")}", position);

    static string Instant(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffffZ", CultureInfo.InvariantCulture);

    /// <summary>Rounded to the minute: two ticks scheduled inside one minute are one review.</summary>
    public static string Review(DateTimeOffset at) =>
        $"{MissionEventKind.Review}:{at.LocalDateTime.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture)}";

    /// <summary>
    /// THE ID FOR ONE ROLE'S COPY OF A FACT THAT WAKES MORE THAN ONE OF THEM — new material, the
    /// day's renewal, the scheduled look, a delay a role asked for.
    ///
    /// The chair's copy keeps the bare id. That is not cosmetic: every id already written is the
    /// chair's, and suffixing it would make the whole existing queue look like a set of facts
    /// nobody had answered. A second role's copy is the same id with its name on it, so the pair is
    /// still a function of the fact and a replay of either is still free.
    /// </summary>
    public static string ForRole(string id, string role) =>
        role == CouncilRoles.Default ? id : $"{id}#{role}";

    /// <summary>The task a publication delivered to a role. Uniquely keyed BY THE PUBLICATION.</summary>
    public static string Task(string publicationId) => $"task:{publicationId}";

    /// <summary>
    /// THE HOLD OF ONE PUBLICATION (<see cref="MissionEventKind.Output"/>): keyed by the publication, whose id already
    /// hashes its role, kind and text, so a re-run of the relay over the same file holds it once.
    /// </summary>
    public static string Held(string publicationId) => $"{MissionEventKind.Output}:{publicationId}";

    /// <summary>
    /// A MANDATE'S WAKE TO ITS HOLDER, keyed by the mandate event that raised it — one wake per issue, retry or rejection — and,
    /// for the sweep's re-raise (§ 4 flow 3), by that event and the last launch that consumed one (<paramref name="after"/>), so
    /// a re-raise happens once per launch that ended without the work and never twice for one.
    /// </summary>
    public static string Mandate(string mandateId, long eventId, string? after = null) =>
        after is null ? $"{MissionEventKind.Mandate}:{mandateId}:{eventId}" : $"{MissionEventKind.Mandate}:{mandateId}:{eventId}:after:{after}";

    /// <summary>A sealed delivery's wake to its decider, keyed by the delivery's own id.</summary>
    public static string Delivery(string deliveryId) => $"{MissionEventKind.Delivery}:{deliveryId}";

    /// <summary>An escalation's wake to the decider, keyed by the mandate event that raised it.</summary>
    public static string Escalation(string mandateId, long eventId) => $"{MissionEventKind.Escalation}:{mandateId}:{eventId}";

    /// <summary>
    /// THE TWO WAKES OF A HOLDER THE HOST COULD NOT START (<c>U-org-stalls</c>), each keyed by the mandate event that recorded it and raised once: to the
    /// decider, that it cannot be started, and that it ran again. An <see cref="MissionEventKind.Escalation"/> like any other the app raises on a mandate,
    /// its id saying which, so the line it is read by says what it is.
    /// </summary>
    public static string HolderHeld(string mandateId, long eventId) => Escalation(mandateId, eventId) + HeldMark;

    /// <inheritdoc cref="HolderHeld"/>
    public static string HolderRuns(string mandateId, long eventId) => Escalation(mandateId, eventId) + RunsMark;

    public static bool IsHolderHeld(string id) => id.Contains(HeldMark, StringComparison.Ordinal);
    public static bool IsHolderRuns(string id) => id.Contains(RunsMark, StringComparison.Ordinal);

    const string HeldMark = ":holder-held", RunsMark = ":holder-runs";

    /// <summary>A holder's proposal's ONE wake to its decider, keyed by the <c>proposed</c> event that raised it (<c>U-org-verbs-a</c>).</summary>
    public static string Proposal(string mandateId, long eventId) =>
        $"{MissionEventKind.Proposal}:{mandateId}:{eventId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>A board act's ONE wake to one other active seat (<c>U-board-b2</c>), keyed by the act and the seat, so it is raised once.</summary>
    public static string Board(string actId, string seat) => $"{MissionEventKind.Board}:{actId}:{seat}";

    /// <summary>
    /// A CUT RULE'S ONE WAKE TO ITS REVIEWER (<c>U-org-scorecards-b</c>), keyed by the rule, the subject (a unit or a position) and the
    /// period (the owner's day, or a manager version and its count of scored forecasts), so a rule raises once per period and a restart
    /// raises nothing. Its payload is the <c>review</c> event's id.
    /// </summary>
    public static string CutReview(string rule, string subject, string period) => $"review:{rule}:{subject}:{period}";

    /// <summary>THE OWNER'S ONE WAKE OF <paramref name="chief"/> (<c>U-chief-wake-once</c>), keyed by the instant he pressed: one press, one row.</summary>
    public static string OwnerWake(string chief, DateTimeOffset at) => ForRole($"{MissionEventKind.OwnerWake}:{Instant(at)}", chief);

    /// <summary>
    /// An activation's ONE wake to <paramref name="recipient"/> — the activated position or its hirer — keyed by the <c>activated</c> event
    /// that raised it (<c>U-org-autonomy</c>; Codex review): a position activated again after a veto restored it dormant is woken again.
    /// </summary>
    public static string Activated(string position, string recipient, long eventId) =>
        $"{MissionEventKind.Activated}:{position}:{recipient}:{eventId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>
    /// A HEAD'S ESCALATION'S ONE WAKE TO THE HEAD THE APP CHOSE ABOVE IT (<c>U-org-decisions</c>), keyed by the escalation's own id,
    /// so it is raised once and never twice. Its payload is that id — never a mandate's, which O5a's escalation wakes carry.
    /// </summary>
    public static string EscalationRaised(string escalationId) => $"{MissionEventKind.Escalation}:{escalationId}";

    /// <summary>
    /// A JUDGMENT RE-RAISED BY THE SWEEP (<c>U-org-assignments-a</c> fix pass 1, item 2): the decider's <c>delivery</c> or
    /// <c>escalation</c> wake <paramref name="lostWakeId"/>, which the LOST launch <paramref name="lostAttempt"/> took, owed
    /// again — once per lost launch, never twice for one.
    /// </summary>
    public static string Rejudge(string lostWakeId, string lostAttempt) => $"{lostWakeId}:after:{lostAttempt}";

    /// <summary>
    /// THE VERDICT WAKE, KEYED BY THE PROMOTION AND NOT BY THE NOTE THAT CARRIES IT.
    ///
    /// <para>The promotion is the ENTITY (<c>docs/COUNCIL.md</c>:64): its id is already the hash of the
    /// evidence the verdict rested on, so a second delivery of the same judgement — a retry, a restart,
    /// a later build re-reading the ledger — raises an id the table already holds and costs nobody a
    /// turn. Keying it by the publication would have been one step further from the fact.</para>
    /// </summary>
    public static string Verdict(string promotionId) => $"{MissionEventKind.Verdict}:{promotionId}";

    /// <summary>
    /// THE PAPER-ALLOCATION WAKE, KEYED BY THE ALLOCATION AND NOT BY THE SWEEP THAT WROTE IT.
    ///
    /// <para>The allocation is the ENTITY (<c>docs/COUNCIL.md</c>:64), and its id is already the hash
    /// of the version, the ceiling, the platform, the account and the grant it was written under — so
    /// the app's policy running again on the next tick, after a restart, or straight after a verdict
    /// raises an id the table already holds and costs nobody a turn. Keyed by the sweep, an
    /// installation left running would have bought a paid turn every five seconds to be told the same
    /// thing.</para>
    /// </summary>
    public static string PaperAllocation(string allocationId) =>
        $"{PublicationKind.Note}:paper-allocation:{allocationId}";

    /// <summary>
    /// THE FORWARD-RUN WAKE, KEYED BY THE DEPLOYMENT AND THE OCCASION — a UTC day that closed over it,
    /// or the run's end.
    ///
    /// <para>The deployment is the ENTITY and the occasion is what there is to say about it, so a run
    /// that spans a week buys one turn a day and one at the end, and a pass that re-reads the same
    /// week raises ids the table already holds. Keyed by the deployment alone it would say the same
    /// thing once and never again; keyed by the sweep it would say it every five seconds.</para>
    /// </summary>
    public static string PaperRun(string deploymentId, string occasion) =>
        $"{PublicationKind.Note}:paper-run:{deploymentId}:{occasion}";

    /// <summary>The <paramref name="day"/> a forward run's figures are for, in UTC. See <see cref="PaperRun"/>.</summary>
    public static string DayOf(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>
    /// THE BOUNDARY WAKE, KEYED BY THE BOUNDARY — whose own id is already the entity and the revision
    /// (<see cref="BoundaryIds.Of"/>). Wrapped per role by <see cref="ForRole"/>, so the pair is still a
    /// function of the fact and a repeat of either is still free.
    /// </summary>
    public static string Boundary(string boundaryId) => $"{MissionEventKind.Boundary}:{boundaryId}";

    /// <summary>
    /// THE DEADLINE WAKE, KEYED BY THE BOUNDARY AND THE DIRECTOR — <c>deadline:&lt;boundary&gt;:&lt;role&gt;</c> — so each
    /// director is reminded once per boundary, and a schedule that runs every pass raises an id the table already holds.
    /// </summary>
    public static string Deadline(string boundaryId, string role) => $"{MissionEventKind.Deadline}:{boundaryId}:{role}";

    /// <summary>
    /// THE TAPE WAKE, KEYED BY THE FETCH THAT STORED WHAT IT IS ABOUT (<c>TapeAppend.FetchId</c>). Coalesced on top of
    /// that by the store, so a second fetch while one is untaken raises nothing at all.
    /// </summary>
    public static string Tape(long fetchId) =>
        $"{MissionEventKind.Tape}:{fetchId.ToString(CultureInfo.InvariantCulture)}";
}

/// <summary>
/// THE WAKE QUEUE: why the AI is running, written down before it runs and kept after it has.
///
/// <para><b>What it replaces.</b> <c>MissionLoop.AskedForDelay</c> returned <c>Zero</c> whenever the
/// AI had not written <c>next.json</c>, so the loop started another turn the instant one ended and
/// went on doing that for as long as the machine was on. The only thing that ever stopped it was the
/// day's cost ceiling, which means an agent with nothing to do spent the whole allowance finding
/// that out. <c>docs/COUNCIL.md</c> rule 7: justified idleness launches no inference.</para>
///
/// <para><b>Deduplicated by id, not by content.</b> Every id is a function of the fact — see
/// <see cref="MissionEventIds"/> — so <see cref="Raise"/> is idempotent and a replay of a day's
/// events launches nothing. That is the property the unit is built on, and it is why a raise
/// returns whether it was new rather than throwing on a repeat.</para>
///
/// <para><b>Consumed before the launch, in the launch's own transaction.</b>
/// <see cref="AiAttemptStore.Begin"/> takes the ids it is consuming and writes both in one commit,
/// so a kill between the two cannot hand the same wake to the next launch and be charged twice.</para>
///
/// <para><b>Written by the app only.</b> No verb, no pipe op, no path from the agent — the rule
/// <c>material</c> and <c>ai_attempt</c> already keep. An agent that could insert here could buy
/// itself turns; one that could delete here could erase what it was asked to do.</para>
/// </summary>
public sealed class MissionEventStore(Database db)
{
    const string Cols = EventCols;

    /// <summary>
    /// The row's columns, in order, so the ONE other writer of this table — the relay's transaction
    /// in <see cref="PublicationStore.Commit"/>, which has to insert an event and a publication
    /// together — spells them the same way this class does rather than keeping a second copy that
    /// can drift.
    /// </summary>
    internal const string EventCols =
        "id, kind, created_at, due_at, payload, consumed_at, consumed_by, disposition, role, "
        + "disposition_detail";

    /// <summary>Events handed to one turn. A wake with more behind it leaves the rest for the next one.</summary>
    public const int BatchLimit = 50;

    /// <summary>
    /// Writes one event, or does nothing because that id is already known. Returns true only when
    /// the row is new — the caller that wants to nudge a sleeping loop uses that, so a repeat does
    /// not wake anything.
    /// </summary>
    public bool Raise(MissionEvent e) => db.Write(_ =>
    {
        WakePriority.Require(e.Kind);
        using var c = db.Cmd($"""
            INSERT INTO mission_event({Cols})
            VALUES($id,$kind,$created,$due,$payload,NULL,NULL,NULL,$role,NULL)
            ON CONFLICT(id) DO NOTHING
            """,
            ("$id", e.Id), ("$kind", e.Kind), ("$created", Sql.T(e.CreatedAt)),
            ("$due", Sql.T(e.DueAt)), ("$payload", e.Payload), ("$role", e.Role));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// Raises an event that is due the moment it is written. The ordinary case: something happened.
    /// </summary>
    public bool Raise(string id, string kind, DateTimeOffset at, string? payload = null,
        string? role = null) =>
        Raise(new MissionEvent
        {
            Id = id, Kind = kind, CreatedAt = at, DueAt = at, Payload = payload, Role = role
        });

    /// <summary>
    /// Raises an event that becomes eligible later — a delay the AI asked for, the next review tick,
    /// tomorrow's renewal. <paramref name="at"/> is when it was decided and <paramref name="dueAt"/>
    /// is when it counts.
    /// </summary>
    public bool RaiseDue(string id, string kind, DateTimeOffset at, DateTimeOffset dueAt,
        string? payload = null, string? role = null) =>
        Raise(new MissionEvent
        {
            Id = id, Kind = kind, CreatedAt = at, DueAt = dueAt, Payload = payload, Role = role
        });

    /// <summary>
    /// WRITES WHAT THE OWNER TYPED WHILE THE AI WAS WORKING, with the next sequence number, and
    /// answers whether the row went in.
    ///
    /// One method rather than a raise at the call site, because the payload is the whole of what
    /// makes this worth doing: the ROW is the only copy once it exists — <c>AgentSession.Queue</c>
    /// stops holding the message in memory the moment this answers true — so an event written
    /// without the owner's words in it is a message that has been silently thrown away, with the
    /// receipt already shown.
    /// </summary>
    public bool RecordOwnerMessage(string text, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        // THE CHAIR'S — and, WHILE A CHIEF IS ACTIVE, THE CHIEF'S (U-org-autonomy item 4; R25 D4). docs/COUNCIL.md round 4: "Owner
        // text enters Operations' agenda first, with receipt, disposition and deadline; workers receive scoped briefs." A message
        // routed to whichever role happened to be next would be a person waiting on the research queue — and one routed to the
        // legacy chair while the chief runs the organisation would wait on a role that is not started.
        var id = MissionEventIds.Owner(NextOwnerSequence());
        if (!Raise(id, MissionEventKind.Owner, at, Json.Write(new MissionOwnerMessage(text, at)),
                OwnerRecipient())) return false;

        SupersedeIdentical(text, id);
        return true;
    }

    /// <summary>
    /// WHO THE OWNER'S WORDS AND HIS MATERIAL GO TO NOW (<c>U-org-autonomy</c> item 4; R25 D4; INBOX-001): the chief while the chart holds
    /// one ACTIVE at its root — its queue, as data: a wake whose payload is his words, quoted in its packet and granting nothing — else
    /// the chair, <see cref="CouncilRoles.Operations"/>, as always. A chart that cannot be read answers the chair: the words are kept
    /// either way, and a recipient is never guessed beyond the two.
    /// </summary>
    public string OwnerRecipient() => ActiveChiefOrNull() ?? CouncilRoles.Operations;

    /// <summary>
    /// THE CHAIR'S UNTAKEN OWNER WORDS AND MATERIAL WAKES, HANDED TO THE CHIEF THE MOMENT IT IS ACTIVATED (<c>U-org-cards-3</c> item 3;
    /// R25 D4): every <see cref="MissionEventKind.Owner"/> and <see cref="MissionEventKind.Inbox"/> row not yet consumed and addressed to
    /// the chair (<see cref="CouncilRoles.Operations"/>, or no role) now names <paramref name="chief"/>. The legacy pair stay asleep while
    /// a chief is active, so words left on the chair would never be answered — and would read as overdue for ever. A message a turn
    /// already took is left alone: that turn has it. Inside the caller's write. Answers how many rows moved.
    /// </summary>
    public int HandTheChairsWordsTo(string chief) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET role = $chief
             WHERE kind IN ($owner, $inbox) AND consumed_at IS NULL AND (role IS NULL OR role = $chair)
            """, ("$chief", chief), ("$owner", MissionEventKind.Owner), ("$inbox", MissionEventKind.Inbox), ("$chair", CouncilRoles.Operations));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// MARKS EVERY EARLIER MESSAGE THAT SAID EXACTLY THIS, AND THAT NOBODY HAS TAKEN, SUPERSEDED BY
    /// <paramref name="by"/>.
    ///
    /// <para>The owner pressing send twice is the case, and without this each copy buys its own paid
    /// turn to answer the same question. EXACT text only: "the same subject" is a judgment about
    /// meaning, and a message dropped because it merely resembled another is a question the owner
    /// asked that nobody ever answers. A consumed message is left alone — a turn already has it.</para>
    ///
    /// <para>It never throws. The message itself is safely written by the time this runs, and losing
    /// a de-duplication costs a turn where losing the words costs the owner their question.</para>
    /// </summary>
    void SupersedeIdentical(string text, string by)
    {
        try
        {
            foreach (var e in OfKind(MissionEventKind.Owner))
            {
                if (e.Id == by || e.Consumed || e.Disposition is not null) continue;
                if (Json.Read<MissionOwnerMessage>(e.Payload ?? "")?.Text != text) continue;
                SettleWithoutTurn(e.Id, MissionEventDisposition.Superseded, by);
            }
        }
        catch (Exception) { /* a de-duplication that did not happen costs a turn, not a message */ }
    }

    /// <summary>
    /// EVERY UNCONSUMED EVENT THAT IS DUE, oldest first. An empty answer is the loop's whole reason
    /// not to spend money.
    /// </summary>
    public List<MissionEvent> Due(DateTimeOffset now, int limit = BatchLimit) => db.Read(_ =>
    {
        using var c = db.Cmd(
            $"SELECT {Cols} FROM mission_event WHERE consumed_at IS NULL AND due_at <= $now "
            + "ORDER BY due_at, rowid LIMIT $limit",
            ("$now", Sql.T(now)), ("$limit", limit));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// EVERY DUE UNCONSUMED EVENT FOR ONE ROLE. What the serial scheduler hands to one turn: a turn
    /// runs for exactly one role, so it must never be told about — or charged for — a wake that
    /// belongs to the other.
    ///
    /// A row with no role is the chair's, which is why the filter is written out rather than
    /// expressed as <c>role = $role</c>: every event in an upgraded database has NULL there.
    ///
    /// <para><b>THE OWNER'S WORDS FIRST, then the oldest</b> (pass 3, item 3). A turn is handed at most
    /// <paramref name="limit"/> wakes, and a backlog older than a message — fills recorded over a downtime, or the
    /// retry of words a lost turn took, written at its recovery — would otherwise push the owner's words out of the
    /// very turn that has to answer them first.</para>
    /// </summary>
    public List<MissionEvent> DueFor(string role, DateTimeOffset now, int limit = BatchLimit) =>
        db.Read(_ =>
        {
            using var c = db.Cmd(
                $"SELECT {Cols} FROM mission_event WHERE consumed_at IS NULL AND due_at <= $now "
                + "AND COALESCE(role,$chair) = $role ORDER BY (kind = $owner) DESC, due_at, rowid LIMIT $limit",
                ("$now", Sql.T(now)), ("$role", role), ("$chair", CouncilRoles.Default),
                ("$owner", MissionEventKind.Owner), ("$limit", limit));
            using var r = c.ExecuteReader();
            var list = new List<MissionEvent>();
            while (r.Read()) list.Add(Read(r));
            return list;
        });

    /// <summary>
    /// EVERY ROLE WITH A DUE UNCONSUMED WAKE, THE ONE THAT HAS WAITED LONGEST FIRST. The serial
    /// scheduler's whole decision: one loop, one process at a time, and the oldest reason to work
    /// wins. A tie goes to insertion order — the chair, on any fact that woke both.
    ///
    /// A LIST rather than the single winner, because the winner may not be affordable: a role that
    /// has spent its slice of the day is skipped and the next one runs. Returning only the first
    /// would let one role's exhausted allowance stop the whole council until midnight, which is the
    /// opposite of what a share is for.
    /// </summary>
    public List<string> RolesDue(DateTimeOffset now) => [.. Queue(now).Select(d => d.Role)];

    /// <summary>
    /// EVERY POSITION WITH A DUE UNCONSUMED WAKE, RANKED (<c>U-org-wakes</c>, ORCHESTRATION § 2.5): by the highest
    /// ORGANISATION § 10 class among its due wakes (<see cref="WakePriority"/>), then the oldest due AT that class, then its id.
    /// The loop breaks a tie of class and age by unit depth before the id — the chart is not this table's to read. A row of a
    /// kind the table does not class is never served.
    ///
    /// <para><b>HOUSEKEEPING AGES</b> (<c>U-wake-fairness</c>, R28 W7): a housekeeping wake due longer than
    /// <see cref="WakePriority.HousekeepingAgesAfter"/> ranks as research, keeping its due time. On one lane, strict class order let
    /// self-waking research positions hold a head's 24-hour ceiling back for ever. Aged, it stands in the research queue by age, so a
    /// research wake due after it never passes it: its wait is the ageing plus the research wakes already older than it. The classes
    /// above research keep their order; none of them is a wake a position raises for itself.</para>
    /// </summary>
    public List<DueRole> Queue(DateTimeOffset now) => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            WITH d AS (SELECT COALESCE(role,$chair) AS r,
                              CASE WHEN {WakePriority.Sql("kind")} = $housekeeping AND due_at <= $aged THEN $research
                                   ELSE {WakePriority.Sql("kind")} END AS c, due_at
                         FROM mission_event WHERE consumed_at IS NULL AND due_at <= $now),
                 top AS (SELECT r, MIN(c) AS c FROM d WHERE c IS NOT NULL GROUP BY r)
            SELECT d.r, top.c, MIN(d.due_at) FROM d JOIN top ON top.r = d.r AND top.c = d.c
             GROUP BY d.r, top.c ORDER BY top.c, MIN(d.due_at), d.r
            """, ("$now", Sql.T(now)), ("$chair", CouncilRoles.Default), ("$aged", Sql.T(now - WakePriority.HousekeepingAgesAfter)),
            ("$housekeeping", (int)WakeClass.Housekeeping), ("$research", (int)WakeClass.Research));
        using var r = c.ExecuteReader();
        var list = new List<DueRole>();
        while (r.Read()) list.Add(new DueRole(r.GetString(0), (WakeClass)r.GetInt64(1), Sql.Time(r.GetValue(2))));
        return list;
    });

    /// <summary>
    /// When the next unconsumed event becomes eligible, or null when the queue holds none at all.
    /// What the loop sleeps until, and what the card says it is waiting for.
    /// </summary>
    public DateTimeOffset? NextDueAt() => db.Read(_ =>
    {
        using var c = db.Cmd("SELECT MIN(due_at) FROM mission_event WHERE consumed_at IS NULL");
        return Sql.TimeN(c.ExecuteScalar());
    });

    /// <summary>
    /// The earliest unconsumed wake still to come after <paramref name="now"/>, or null: what a loop whose due roles cannot be afforded
    /// wakes for (<c>U-wake-fairness</c>), where <see cref="NextDueAt"/> would answer the unaffordable wake itself.
    /// </summary>
    public DateTimeOffset? NextDueAfter(DateTimeOffset now) => db.Read(_ =>
    {
        using var c = db.Cmd("SELECT MIN(due_at) FROM mission_event WHERE consumed_at IS NULL AND due_at > $now", ("$now", Sql.T(now)));
        return Sql.TimeN(c.ExecuteScalar());
    });

    /// <summary>
    /// EACH POSITION'S NEXT WAKE (<c>U-ui-glance</c>): the earliest due instant among its unconsumed events — past for a wake already
    /// due, future for one queued — by role (a row with no role is the chair's, as <see cref="Queue"/> reads it). A position with no
    /// unconsumed event is absent: nothing is queued for it. Reads only.
    /// </summary>
    public IReadOnlyDictionary<string, DateTimeOffset> NextDueByRole() => db.Read(_ =>
    {
        using var c = db.Cmd("SELECT COALESCE(role,$chair), MIN(due_at) FROM mission_event WHERE consumed_at IS NULL GROUP BY COALESCE(role,$chair)",
            ("$chair", CouncilRoles.Default));
        using var r = c.ExecuteReader();
        var next = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
        while (r.Read()) next[r.GetString(0)] = Sql.Time(r.GetValue(1));
        return (IReadOnlyDictionary<string, DateTimeOffset>)next;
    });

    /// <summary>
    /// Whether a wake of this kind is already queued and untaken. What keeps the scheduled kinds —
    /// the review tick and the day's renewal — to exactly one pending row each: without it every
    /// early wake would leave another review behind it, and a burst of owner messages would buy a
    /// trickle of paid reviews over the following half hour.
    /// </summary>
    public bool HasUnconsumed(string kind) => db.Read(_ =>
    {
        using var c = db.Cmd(
            "SELECT 1 FROM mission_event WHERE kind=$k AND consumed_at IS NULL LIMIT 1", ("$k", kind));
        return c.ExecuteScalar() is not null;
    });

    /// <summary>
    /// RAISES <paramref name="e"/> ONLY WHEN ITS ROLE HAS NO UNTAKEN WAKE OF ITS KIND, and answers whether it went in
    /// (<c>U-reconcile-packet</c>). One statement, inside the write lock, so two collectors' loops storing at the same
    /// instant cannot both find none and both raise: this is what makes a busy tape one paid turn per turn taken.
    /// </summary>
    public bool RaiseCoalesced(MissionEvent e) => db.Write(_ =>
    {
        WakePriority.Require(e.Kind);
        using var c = db.Cmd($"""
            INSERT INTO mission_event({Cols})
            SELECT $id,$kind,$created,$due,$payload,NULL,NULL,NULL,$role,NULL
             WHERE NOT EXISTS (SELECT 1 FROM mission_event
                                WHERE kind=$kind AND consumed_at IS NULL AND COALESCE(role,$chair) = $for)
            ON CONFLICT(id) DO NOTHING
            """,
            ("$id", e.Id), ("$kind", e.Kind), ("$created", Sql.T(e.CreatedAt)), ("$due", Sql.T(e.DueAt)),
            ("$payload", e.Payload), ("$role", e.Role), ("$chair", CouncilRoles.Default), ("$for", e.For));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// CLOSES ONE UNTAKEN <see cref="MissionEventKind.Deadline"/> WAKE WITHOUT A TURN, consumed by no launch and
    /// <see cref="MissionEventDisposition.Withdrawn"/> with <paramref name="why"/> — the director has assessed the
    /// boundary, or it is settled. The guard is the statement's: only an untaken deadline wake is ever closed here.
    /// </summary>
    public bool WithdrawDeadline(string id, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, disposition=$withdrawn, disposition_detail=$why
             WHERE id=$id AND kind=$deadline AND consumed_at IS NULL
            """,
            ("$at", Sql.T(at)), ("$withdrawn", MissionEventDisposition.Withdrawn), ("$why", why),
            ("$id", id), ("$deadline", MissionEventKind.Deadline));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// CLOSES ONE UNTAKEN <see cref="MissionEventKind.Tape"/> WAKE WITHOUT A TURN, consumed by no launch and
    /// <see cref="MissionEventDisposition.Withdrawn"/> with <paramref name="why"/> — a holdout window now holds every item
    /// it counted, or the windows could not be read (<c>U-reconcile-packet</c>, review 1). The guard is the statement's:
    /// only an untaken tape wake is ever closed here.
    /// </summary>
    public bool WithdrawTape(string id, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, disposition=$withdrawn, disposition_detail=$why
             WHERE id=$id AND kind=$tape AND consumed_at IS NULL
            """,
            ("$at", Sql.T(at)), ("$withdrawn", MissionEventDisposition.Withdrawn), ("$why", why),
            ("$id", id), ("$tape", MissionEventKind.Tape));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>The same question for one role, so the chair's pending review does not stand in for
    /// Research's and leave a role that is never scheduled at all.</summary>
    public bool HasUnconsumed(string kind, string role) => db.Read(_ =>
    {
        using var c = db.Cmd(
            "SELECT 1 FROM mission_event WHERE kind=$k AND consumed_at IS NULL "
            + "AND COALESCE(role,$chair) = $role LIMIT 1",
            ("$k", kind), ("$role", role), ("$chair", CouncilRoles.Default));
        return c.ExecuteScalar() is not null;
    });

    /// <summary>The kind of the earliest unconsumed event, for the line the card shows.</summary>
    public string? NextKind() => db.Read(_ =>
    {
        using var c = db.Cmd(
            "SELECT kind FROM mission_event WHERE consumed_at IS NULL ORDER BY due_at, rowid LIMIT 1");
        return c.ExecuteScalar() as string;
    });

    /// <summary>Whose the earliest unconsumed event is, so a waiting card can name the role.</summary>
    public string? NextRole() => db.Read(_ =>
    {
        using var c = db.Cmd(
            "SELECT COALESCE(role,$chair) FROM mission_event WHERE consumed_at IS NULL "
            + "ORDER BY due_at, rowid LIMIT 1", ("$chair", CouncilRoles.Default));
        return c.ExecuteScalar() as string;
    });

    /// <summary>
    /// BRINGS ONE ROLE'S PENDING SCHEDULED LOOK FORWARD TO <paramref name="dueAt"/>, or does nothing
    /// and answers false (<c>U-quiet-review</c>).
    ///
    /// <para>The loop raises a role's next look further out while only looks wake it, and a real
    /// event brings it back. A look's id is its due minute (<see cref="MissionEventIds.Review"/>), so
    /// it is not re-dated in place: the sooner look is raised under its own <paramref name="id"/>, and
    /// the later one is closed in the SAME transaction — consumed by no launch, and
    /// <see cref="MissionEventDisposition.Superseded"/> by the sooner one — so its row still says what
    /// became of it and nothing can serve it again. Both land or neither does.</para>
    ///
    /// <para><b>The guard is the statement's, not only the caller's.</b> Only an unconsumed
    /// <see cref="MissionEventKind.Review"/> with NO payload, for <paramref name="role"/>, due later
    /// than <paramref name="dueAt"/>, is ever closed. The owner's words, a delivery, a fill, an order,
    /// the renewal, a role's own request, a boundary, the owner's own press — a review WITH a payload
    /// — and the other role's look all keep their timing, whatever a caller asks.</para>
    /// </summary>
    /// <returns>True when a later look was replaced; false when there was none, or when the sooner
    /// look's id is already taken — and then nothing was written.</returns>
    public bool BringLookForward(string role, string id, DateTimeOffset at, DateTimeOffset dueAt) =>
        db.Write(_ =>
        {
            var later = new List<string>();
            using (var c = db.Cmd("""
                SELECT id FROM mission_event
                 WHERE kind=$review AND payload IS NULL AND consumed_at IS NULL
                   AND COALESCE(role,$chair) = $role AND due_at > $due
                """,
                ("$review", MissionEventKind.Review), ("$chair", CouncilRoles.Default), ("$role", role),
                ("$due", Sql.T(dueAt))))
            using (var r = c.ExecuteReader())
                while (r.Read()) later.Add(r.GetString(0));

            if (later.Count == 0) return false;
            if (!Raise(new MissionEvent
                {
                    Id = id, Kind = MissionEventKind.Review, CreatedAt = at, DueAt = dueAt, Role = role
                }))
                return false;

            foreach (var old in later)
            {
                using var u = db.Cmd("""
                    UPDATE mission_event SET consumed_at=$at, disposition=$superseded, disposition_detail=$by
                     WHERE id=$id AND kind=$review AND payload IS NULL AND consumed_at IS NULL
                    """,
                    ("$at", Sql.T(at)), ("$superseded", MissionEventDisposition.Superseded), ("$by", id),
                    ("$id", old), ("$review", MissionEventKind.Review));
                u.ExecuteNonQuery();
            }
            return true;
        });

    /// <summary>
    /// CLOSES <paramref name="role"/>'S PENDING SCHEDULED LOOKS, consumed by no launch and
    /// <see cref="MissionEventDisposition.Withdrawn"/> with <paramref name="why"/>, and answers how many
    /// (<c>U-reconcile-wakes</c>). The loop calls it for a role that holds no open objective, so a look raised while
    /// it had work is not paid for after the work is done.
    ///
    /// <para><b>The guard is the statement's</b>, as <see cref="BringLookForward"/>'s is: only an unconsumed
    /// <see cref="MissionEventKind.Review"/> with NO payload, for this role. The owner's words, a delivery, a fill, an
    /// order, the renewal, a role's own request, a boundary, the owner's own press — a review WITH a payload — and the
    /// other role's look are never touched, whatever a caller asks.</para>
    /// </summary>
    public int WithdrawLooks(string role, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, disposition=$withdrawn, disposition_detail=$why
             WHERE kind=$review AND payload IS NULL AND consumed_at IS NULL
               AND COALESCE(role,$chair) = $role
            """,
            ("$at", Sql.T(at)), ("$withdrawn", MissionEventDisposition.Withdrawn), ("$why", why),
            ("$review", MissionEventKind.Review), ("$chair", CouncilRoles.Default), ("$role", role));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// PUTS <paramref name="position"/>'S ONE CEILING WAKE AT <paramref name="dueAt"/> (<c>U-org-wakes</c>), and answers whether
    /// anything was written. One transaction: the row due then is raised under its own id, and every OTHER pending ceiling of
    /// that position is closed — consumed by no launch and <see cref="MissionEventDisposition.Superseded"/> by it — so a
    /// position holds at most one floor and its row still says what became of the old. The guard is the statement's: only an
    /// unconsumed <see cref="MissionEventKind.Ceiling"/> of exactly this position is ever closed.
    ///
    /// <para><b>A floor that RETURNS to an instant it once left</b> (D1, then D2, then D1 — fix pass 1): the pending floor due
    /// then, under whatever id, is the one kept. With none pending, the instant's own id may already be a CLOSED row — the
    /// superseded D1 — and raising it writes nothing; the floor is then raised under <see cref="MissionEventIds.Ceiling"/>'s
    /// <c>again</c> id, so the old row keeps what became of it and the head keeps a floor. A floor that cannot be written under
    /// either id throws, and the transaction closes nothing: the head is never left with no floor by this call.</para>
    /// </summary>
    public bool MoveCeiling(string position, DateTimeOffset at, DateTimeOffset dueAt, string? payload = null) => db.Write(_ =>
    {
        string? id;
        using (var f = db.Cmd("""
            SELECT id FROM mission_event
             WHERE kind=$ceiling AND role=$position AND consumed_at IS NULL AND due_at=$due
             ORDER BY rowid LIMIT 1
            """, ("$ceiling", MissionEventKind.Ceiling), ("$position", position), ("$due", Sql.T(dueAt))))
            id = f.ExecuteScalar() as string;
        var raised = false;
        if (id is not null)
        {
            // THE SAME INSTANT FOR ANOTHER REASON: the row keeps its id and says the reason in force.
            using var why = db.Cmd("UPDATE mission_event SET payload=$payload WHERE id=$id AND payload IS NOT $payload", ("$payload", payload), ("$id", id));
            raised = why.ExecuteNonQuery() > 0;
        }
        else
        {
            id = MissionEventIds.Ceiling(position, dueAt);
            raised = Raise(new MissionEvent
            {
                Id = id, Kind = MissionEventKind.Ceiling, CreatedAt = at, DueAt = dueAt, Role = position, Payload = payload
            });
            if (!raised)
            {
                id = MissionEventIds.Ceiling(position, dueAt, again: at);
                raised = Raise(new MissionEvent
                {
                    Id = id, Kind = MissionEventKind.Ceiling, CreatedAt = at, DueAt = dueAt, Role = position, Payload = payload
                });
                if (!raised)
                    throw new InvalidOperationException(
                        $"The ceiling of {position} due {Sql.T(dueAt)} could not be written under a new id, so no floor was moved.");
            }
        }
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, disposition=$superseded, disposition_detail=$by
             WHERE kind=$ceiling AND role=$position AND consumed_at IS NULL AND id <> $by
            """,
            ("$at", Sql.T(at)), ("$superseded", MissionEventDisposition.Superseded), ("$by", id),
            ("$ceiling", MissionEventKind.Ceiling), ("$position", position));
        return c.ExecuteNonQuery() > 0 || raised;
    });

    /// <summary>
    /// THE PAYLOAD OF A CEILING MOVED SHORT (R30 D21, <c>U-chief-moves</c>; <see cref="OrgStore.ChiefFloor"/>): not a kind of its own, because it ranks,
    /// is metered and is superseded as the ceiling it is. Written by the loop alone; it names why the wake came sooner, to the chief and the watch.
    /// </summary>
    public const string ChiefFloorWake = "chief-floor";

    /// <summary>
    /// THE PAYLOAD OF AN EXECUTOR'S OWN-IDEA WAKE (<c>U-own-ideas</c>; <see cref="OrgStore.OwnIdeaEvery"/>): the same one pending ceiling, so it ranks, is
    /// metered and is superseded as one, and a mandate that arrives withdraws it. Written by the loop alone.
    /// </summary>
    public const string OwnIdeaWake = "own-idea";

    /// <summary>
    /// Whether <paramref name="e"/> is a wake the clock raised to say only that time has passed with nothing asked — the chief's backstop or an executor's
    /// own idea. Such a wake says nothing that can be lost, so a turn that hung or was refused never gives it back: the next is due an interval after it.
    /// </summary>
    public static bool IsBackstop(MissionEvent e) => e.Kind == MissionEventKind.Ceiling && e.Payload is ChiefFloorWake or OwnIdeaWake;

    /// <summary>
    /// CLOSES <paramref name="position"/>'S PENDING CEILING, consumed by no launch and <see cref="MissionEventDisposition.Withdrawn"/>
    /// with <paramref name="why"/>, and answers how many (<c>U-org-wakes</c> fix pass 1, RULING Q2). The loop calls it for a
    /// position that is no longer a head: a member gets no clock wake, so a floor raised while it headed a unit must not buy it a
    /// turn. The guard is the statement's: only an unconsumed <see cref="MissionEventKind.Ceiling"/> of exactly this position.
    /// </summary>
    public int WithdrawCeilings(string position, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, disposition=$withdrawn, disposition_detail=$why
             WHERE kind=$ceiling AND role=$position AND consumed_at IS NULL
            """,
            ("$at", Sql.T(at)), ("$withdrawn", MissionEventDisposition.Withdrawn), ("$why", why),
            ("$ceiling", MissionEventKind.Ceiling), ("$position", position));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// WHAT <c>consumed_by</c> READS ON A WAKE THE APP SETTLED WITHOUT A LAUNCH (<see cref="SettleRefused"/>). Deliberately no
    /// attempt id — nothing in <c>ai_attempt</c> carries it — so <see cref="AiAttemptStore.LastWoken"/> never reads it as a turn.
    /// </summary>
    public const string NoLaunch = "no-launch";

    /// <summary>
    /// THE UNTAKEN WAKES OF <paramref name="mandateId"/> TO ITS HOLDER, closed by no launch — consumed by
    /// <see cref="NoLaunch"/> with <paramref name="disposition"/> and <paramref name="why"/> — and how many
    /// (<c>U-org-assignments-a</c>): a cancelled or expired mandate has no work left to wake anyone for, and a launch its
    /// allocation refused must not be offered the same wake again. <paramref name="only"/> narrows it to those ids.
    /// </summary>
    /// <param name="kind">The wakes' kind: the holder's <see cref="MissionEventKind.Mandate"/> wakes unless named — a judgment names
    /// <see cref="MissionEventKind.Proposal"/> to close the decider's untaken proposal wake (<c>U-org-verbs-a</c>).</param>
    public int CloseMandateWakes(string mandateId, DateTimeOffset at, string disposition, string why,
        IReadOnlyCollection<string>? only = null, string kind = MissionEventKind.Mandate) => db.Write(_ =>
    {
        var ids = only?.ToArray() ?? [];
        var names = ids.Select((_, i) => $"$only{i.ToString(System.Globalization.CultureInfo.InvariantCulture)}").ToArray();
        var keep = only is null ? "" : ids.Length == 0 ? " AND 0" : $" AND id IN ({string.Join(",", names)})";
        using var c = db.Cmd($"""
            UPDATE mission_event SET consumed_at=$at, consumed_by=$none, disposition=$d, disposition_detail=$why
             WHERE kind = $mandate AND payload = $id AND consumed_at IS NULL{keep}
            """,
            [("$at", (object?)Sql.T(at)), ("$none", NoLaunch), ("$d", disposition), ("$why", why),
             ("$mandate", kind), ("$id", mandateId), .. names.Select((n, i) => (n, (object?)ids[i]))]);
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// THE UNTAKEN BOARD WAKES OF ACT <paramref name="actId"/>, closed by no launch (<c>U-board-b2</c> item 4) — consumed by
    /// <see cref="NoLaunch"/>, <see cref="MissionEventDisposition.Withdrawn"/> with <paramref name="why"/> — to <paramref name="seat"/>
    /// alone where one is named (it decided), to every seat otherwise (the act closed). Answers how many.
    /// </summary>
    public int CloseBoardWakes(string actId, string? seat, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, consumed_by=$none, disposition=$d, disposition_detail=$why
             WHERE kind = $board AND payload = $act AND consumed_at IS NULL AND ($seat IS NULL OR role = $seat)
            """, ("$at", Sql.T(at)), ("$none", NoLaunch), ("$d", MissionEventDisposition.Withdrawn), ("$why", why),
            ("$board", MissionEventKind.Board), ("$act", actId), ("$seat", seat));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// THE UNTAKEN <see cref="MissionEventKind.CutReview"/> WAKES OF ONE REVIEW EVENT, closed by no launch — consumed by
    /// <see cref="NoLaunch"/>, <see cref="MissionEventDisposition.Answered"/> with <paramref name="why"/> — and how many
    /// (<c>U-org-scorecards-b</c> b3): its answer is recorded, so nobody is woken for it again. A wake a launch already took is that
    /// launch's to settle and is left as it is. The guard is the statement's: that kind and that payload, unconsumed.
    /// </summary>
    public int CloseReviewWakes(long eventId, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$at, consumed_by=$none, disposition=$d, disposition_detail=$why
             WHERE kind = $kind AND payload = $id AND consumed_at IS NULL
            """, ("$at", Sql.T(at)), ("$none", NoLaunch), ("$d", MissionEventDisposition.Answered), ("$why", why),
            ("$kind", MissionEventKind.CutReview), ("$id", eventId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// BRINGS THE SWEEP'S PENDING RE-WAKE <paramref name="id"/> FORWARD TO <paramref name="dueAt"/> (<c>U-rewake-floor</c>), the time
    /// its holder asked for its own wake, and answers whether it moved. The guard is the statement's: only an unconsumed
    /// <see cref="MissionEventKind.Mandate"/> row of exactly that id, and only ever SOONER — nothing here delays a wake.
    /// </summary>
    public bool BringMandateWakeForward(string id, DateTimeOffset dueAt) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET due_at=$due
             WHERE id=$id AND kind=$mandate AND consumed_at IS NULL AND due_at > $due
            """, ("$due", Sql.T(dueAt)), ("$id", id), ("$mandate", MissionEventKind.Mandate));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// SETTLES EVERY DUE WAKE OF <paramref name="position"/>, consumed by no launch and <see cref="MissionEventDisposition.Refused"/>
    /// with <paramref name="why"/>, and answers how many (<c>U-org-wakes</c>, RULING Q1). The loop calls it once the activation
    /// gate has refused the position FOR WHAT IT IS (<see cref="RefusalKind.Position"/>).
    ///
    /// <para><b>The guard is the statement's.</b> One UPDATE: the EXACT role — never the chair's role-less rows folded in —
    /// unconsumed, due at <paramref name="now"/>, and never the owner's words, which no refusal of either kind settles. A wake
    /// due later is left for the pass at which it is due.</para>
    /// </summary>
    public int SettleRefused(string position, DateTimeOffset now, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET consumed_at=$now, consumed_by=$none, disposition=$refused, disposition_detail=$why
             WHERE role = $position AND consumed_at IS NULL AND due_at <= $now AND kind <> $owner
            """,
            ("$now", Sql.T(now)), ("$none", NoLaunch), ("$refused", MissionEventDisposition.Refused), ("$why", why),
            ("$position", position), ("$owner", MissionEventKind.Owner));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// THE OWNER'S WORDS TO <paramref name="role"/> THAT ARE DUE AND NO TURN HAS TAKEN, marked
    /// <see cref="MissionEventDisposition.Blocked"/> with <paramref name="why"/> where nothing has settled them yet, and how many
    /// (<c>U-org-wakes</c>, RULING Q1): left UNCONSUMED — still owed a turn — and shown undelivered with the reason the
    /// position cannot take them. The same standing reason the day's ceiling writes; the real outcome replaces it.
    /// </summary>
    public int BlockOwnerWords(string role, DateTimeOffset now, string why) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET disposition=$blocked, disposition_detail=$why
             WHERE kind = $owner AND COALESCE(role,$chair) = $role AND consumed_at IS NULL AND due_at <= $now
               AND disposition IS NULL
            """,
            ("$blocked", MissionEventDisposition.Blocked), ("$why", why), ("$owner", MissionEventKind.Owner),
            ("$chair", CouncilRoles.Default), ("$role", role), ("$now", Sql.T(now)));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// THE OWNER'S MESSAGES TO <paramref name="role"/> THAT A TURN CAN STILL CLOSE, oldest first (review 1, finding
    /// 2): every one no turn has taken — a due row is the next turn's, whatever standing reason it carries — and every
    /// one a launch took that has no outcome yet while that launch is still LAUNCHED (its turn's commit settles it)
    /// or a restart declared it LOST (the loop re-raises its words, <see cref="LostOwnerWords"/>). A message taken by
    /// a launch that ENDED without an outcome, or by none the ledger holds, is not here: no turn can close it, and the
    /// loop settles it <c>failed</c> and re-raises its words once (<see cref="UnansweredOwnerWords"/>), so the retry is.
    /// </summary>
    public List<MissionEvent> OwnerWordsOpen(string role) => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event e
             WHERE e.kind = $owner AND COALESCE(e.role, $chair) = $role
               AND (e.consumed_at IS NULL
                    OR ((e.disposition IS NULL OR e.disposition = $blocked)
                        AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = e.consumed_by
                                     AND a.state IN ('LAUNCHED', 'LOST'))))
             ORDER BY e.created_at, e.rowid
            """,
            ("$owner", MissionEventKind.Owner), ("$chair", CouncilRoles.Default), ("$role", role),
            ("$blocked", MissionEventDisposition.Blocked));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// EVERY ROLE'S OWNER WORDS STILL OWED A TURN (<c>U-org-surface-b</c> item 1; ORCHESTRATION § 2.5: shown "undelivered with the
    /// reason"), oldest first: exactly what <see cref="OwnerWordsOpen"/> answers for each role, across every role at once, each with its
    /// addressee (a row that names none is the chair's), when it was received, its words — null where the payload is not one this
    /// build writes, never a guess — and, while it is <see cref="MissionEventDisposition.Blocked"/>, the reason no turn can take it.
    /// Reads only; the owner's page shows it, and nothing on the pipe reads it.
    /// </summary>
    public IReadOnlyList<OwedOwnerWord> OwnerWordsOwed() => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event e
             WHERE e.kind = $owner
               AND (e.consumed_at IS NULL
                    OR ((e.disposition IS NULL OR e.disposition = $blocked)
                        AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = e.consumed_by
                                     AND a.state IN ('LAUNCHED', 'LOST'))))
             ORDER BY e.created_at, e.rowid
            """,
            ("$owner", MissionEventKind.Owner), ("$blocked", MissionEventDisposition.Blocked));
        using var r = c.ExecuteReader();
        var list = new List<OwedOwnerWord>();
        while (r.Read())
        {
            var e = Read(r);
            MissionOwnerMessage? said;
            try { said = Json.Read<MissionOwnerMessage>(e.Payload ?? ""); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or NotSupportedException) { said = null; }
            list.Add(new OwedOwnerWord(e.Id, e.Role ?? CouncilRoles.Default, said?.ReceivedAt ?? e.CreatedAt, said?.Text,
                e.Disposition == MissionEventDisposition.Blocked ? e.DispositionDetail : null, e.ConsumedBy));
        }
        return (IReadOnlyList<OwedOwnerWord>)list;
    });

    /// <summary>
    /// THE OWNER'S MESSAGES A LOST TURN TOOK: consumed by a launch a restart declared LOST
    /// (<see cref="AiAttemptStore.LoseOpen"/>), with no outcome written. The loop settles each one
    /// <see cref="MissionEventDisposition.Failed"/> — the turn that took it ran and was lost — and re-raises its words
    /// once, as it does a failed turn's (<see cref="SettleLost"/>).
    /// </summary>
    public List<MissionEvent> LostOwnerWords() => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event e
             WHERE e.kind = $owner AND e.consumed_at IS NOT NULL
               AND (e.disposition IS NULL OR e.disposition = $blocked)
               AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = e.consumed_by AND a.state = 'LOST')
             ORDER BY e.created_at, e.rowid
            """, ("$owner", MissionEventKind.Owner), ("$blocked", MissionEventDisposition.Blocked));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// SETTLES ONE MESSAGE A LOST TURN TOOK <see cref="MissionEventDisposition.Failed"/>, with
    /// <paramref name="detail"/>, and answers whether THIS call did it. Only a row <see cref="LostOwnerWords"/> would
    /// still return is written, so two passes racing over it settle it once and only the winner re-raises the words.
    /// It is a turn's outcome, not the app's: the launch ran and was lost, which is what <c>failed</c> says.
    /// </summary>
    public bool SettleLost(string id, string detail) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET disposition = $failed, disposition_detail = $detail
             WHERE id = $id AND kind = $owner AND consumed_at IS NOT NULL
               AND (disposition IS NULL OR disposition = $blocked)
               AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = mission_event.consumed_by AND a.state = 'LOST')
            """,
            ("$failed", MissionEventDisposition.Failed), ("$detail", detail), ("$id", id),
            ("$owner", MissionEventKind.Owner), ("$blocked", MissionEventDisposition.Blocked));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// THE KINDS A POSITION IS TOLD SOMETHING BY (<c>U-loop-e2e</c>; <c>U-wake-fairness</c>, R28 R1): everything a turn that was lost or failed
    /// took and nothing else brings back — a note, a verdict, a hire's first wake, a position's own request, a fill, a report. The rest
    /// have their own road: the owner's words (<see cref="LostOwnerWords"/>), his pressed wake (served once, U-chief-wake-once), a mandate's
    /// wakes (the sweep), and the clock's (the schedule).
    /// </summary>
    public static readonly IReadOnlyList<string> ToldKinds =
    [
        .. WakePriority.Table.Keys.Except(
        [
            MissionEventKind.Owner, MissionEventKind.OwnerWake,
            MissionEventKind.Mandate, MissionEventKind.Delivery, MissionEventKind.Escalation, MissionEventKind.Proposal,
            MissionEventKind.Review, MissionEventKind.Renewal, MissionEventKind.Ceiling, MissionEventKind.Output
        ], StringComparer.Ordinal)
    ];

    /// <summary>
    /// A DECIDER'S JUDGMENT WAKES (<c>U-wake-fairness</c>, the Codex review): the sweep raises these again only for a LOST launch, so what a turn
    /// that FAILED took is told again where it failed. Keeping them out of <see cref="ToldKinds"/> keeps a lost one from being raised twice.
    /// </summary>
    public static readonly IReadOnlyList<string> JudgmentKinds = [MissionEventKind.Delivery, MissionEventKind.Escalation, MissionEventKind.Proposal];

    /// <summary>The SQL list of <see cref="ToldKinds"/>: the table's own constants, so nothing an agent wrote reaches it.</summary>
    static readonly string ToldSql = string.Join(",", ToldKinds.Select(k => $"'{k}'"));

    /// <summary>The wakes of <see cref="ToldKinds"/> a LOST launch consumed and nothing settled, oldest first.</summary>
    public List<MissionEvent> LostTold() => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event e
             WHERE e.kind IN ({ToldSql}) AND e.consumed_at IS NOT NULL AND e.disposition IS NULL
               AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = e.consumed_by AND a.state = 'LOST')
             ORDER BY e.created_at, e.rowid
            """);
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>Settles one wake <see cref="LostTold"/> found <c>failed</c>, saying why — only while it still reads so. Answers whether this call did.</summary>
    public bool SettleLostTold(string id, string detail) => db.Write(_ =>
    {
        using var c = db.Cmd($"""
            UPDATE mission_event SET disposition = $failed, disposition_detail = $detail
             WHERE id = $id AND kind IN ({ToldSql}) AND consumed_at IS NOT NULL AND disposition IS NULL
               AND EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = mission_event.consumed_by AND a.state = 'LOST')
            """,
            ("$failed", MissionEventDisposition.Failed), ("$detail", detail), ("$id", id));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// THE OWNER'S MESSAGES A FINISHED TURN LEFT WITHOUT AN OUTCOME (<c>U-owner-words-delegated</c>): consumed by a
    /// launch the ledger holds as ENDED — whose one committed transition (its close, its relay pass, its dispositions)
    /// has already landed — or by a launch with no row at all, a turn whose record could not be written, and settled
    /// by nothing. No turn can close one any more, so the loop settles it <see cref="MissionEventDisposition.Failed"/>
    /// and re-raises its words once, as it does a lost turn's (<see cref="SettleUnanswered"/>). Read off the app's own
    /// two ledgers; nothing an agent writes puts a message here or takes one out.
    /// </summary>
    public List<MissionEvent> UnansweredOwnerWords() => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event e
             WHERE {Unanswered("e")}
             ORDER BY e.created_at, e.rowid
            """, ("$owner", MissionEventKind.Owner), ("$blocked", MissionEventDisposition.Blocked));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// SETTLES ONE MESSAGE <see cref="UnansweredOwnerWords"/> WOULD STILL RETURN <see cref="MissionEventDisposition.Failed"/>,
    /// with <paramref name="detail"/>, and answers whether THIS call did it — so two passes racing over it settle it
    /// once and only the winner re-raises the words. A turn's outcome, not the app's: the launch took the words and
    /// ended without saying what became of them, which is what <c>failed</c> says.
    /// </summary>
    public bool SettleUnanswered(string id, string detail) => db.Write(_ =>
    {
        using var c = db.Cmd($"""
            UPDATE mission_event SET disposition = $failed, disposition_detail = $detail
             WHERE id = $id AND {Unanswered("mission_event")}
            """,
            ("$failed", MissionEventDisposition.Failed), ("$detail", detail), ("$id", id),
            ("$owner", MissionEventKind.Owner), ("$blocked", MissionEventDisposition.Blocked));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>The one predicate both statements above share, over the row aliased <paramref name="e"/>.</summary>
    static string Unanswered(string e) => $"""
        {e}.kind = $owner AND {e}.consumed_at IS NOT NULL
               AND ({e}.disposition IS NULL OR {e}.disposition = $blocked)
               AND (EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = {e}.consumed_by AND a.state = 'ENDED')
                    OR NOT EXISTS (SELECT 1 FROM ai_attempt a WHERE a.id = {e}.consumed_by))
        """;

    /// <summary>
    /// RUNS <paramref name="body"/> AS ONE COMMIT: every write it makes through this store lands together or not at all,
    /// and an exception out of it rolls them all back (<see cref="Database.Write{T}"/>). The lost owner's words are
    /// settled and their retry raised — its sequence number allocated — inside one of these (pass 3, item 1), so a crash
    /// between the two cannot leave a message settled with no row carrying its words, and no other writer can take the
    /// sequence number between its allocation and its insert.
    /// </summary>
    public T InOneCommit<T>(Func<T> body) => db.Write(_ => body());

    /// <summary>
    /// EVERY WAKE OF ONE KIND FOR ONE ROLE THAT NO TURN HAS TAKEN YET, due or not, oldest first — what that role is
    /// still owed: an owner's message nobody has answered (a blocked one included, which is still owed its turn), a
    /// verdict nobody has read. A row a turn took is that turn's: if the turn was lost, a look would not see the row
    /// either, so it opens nothing here.
    /// </summary>
    public List<MissionEvent> Pending(string kind, string role) => db.Read(_ =>
    {
        using var c = db.Cmd(
            $"SELECT {Cols} FROM mission_event WHERE kind=$k AND COALESCE(role,$chair) = $role "
            + "AND consumed_at IS NULL ORDER BY created_at, rowid",
            ("$k", kind), ("$chair", CouncilRoles.Default), ("$role", role));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// Marks events consumed on their own, for a caller with no attempt to open — a turn the
    /// ceiling refused, a host with no meter behind it. The launch path uses
    /// <see cref="AiAttemptStore.Begin"/> instead, which does both in one commit.
    /// </summary>
    public int Consume(IReadOnlyList<string> ids, string attemptId, DateTimeOffset at) =>
        db.Write(_ => MarkConsumed(db, ids, attemptId, at));

    /// <summary>
    /// The UPDATE itself, with no transaction of its own, so it can be committed together with the
    /// <c>ai_attempt</c> row. Only an unconsumed row is written: a wake already given to one launch
    /// is never re-assigned to another.
    /// </summary>
    internal static int MarkConsumed(Database db, IReadOnlyList<string> ids, string attemptId, DateTimeOffset at)
    {
        var written = 0;
        foreach (var id in ids)
        {
            using var c = db.Cmd("""
                UPDATE mission_event SET consumed_at=$at, consumed_by=$by
                 WHERE id=$id AND consumed_at IS NULL
                """, ("$at", Sql.T(at)), ("$by", attemptId), ("$id", id));
            written += c.ExecuteNonQuery();
        }
        return written;
    }

    /// <summary>
    /// GIVES BACK THE WAKES A LAUNCH TOOK AND THE ACTIVATION GATE THEN REFUSED (review of <c>U-thinking-seats-a</c>, item 1): each
    /// row <paramref name="consumedBy"/> consumed and no turn has settled is due again, as though that launch had been refused at
    /// admission. Called only inside the launch's own committed transition, beside the close that records its row as refused with
    /// the refusal's kind — the record that it took them and why it gave them back. A wake another launch took, or one a turn
    /// settled, is never touched. <b>A delegated one is given back too</b> (fix pass 2, item 6): a refused launch's output is held,
    /// never published, so a link saying its brief carried the owner's words would be false — it is cleared and the words are owed
    /// again. Returns how many rows were given back.
    /// </summary>
    public int Release(IReadOnlyList<string> ids, string consumedBy) => db.Write(_ =>
    {
        var written = 0;
        foreach (var id in ids)
        {
            using var c = db.Cmd("""
                UPDATE mission_event SET consumed_at=NULL, consumed_by=NULL,
                       disposition = CASE WHEN disposition=$delegated THEN NULL ELSE disposition END,
                       disposition_detail = CASE WHEN disposition=$delegated THEN NULL ELSE disposition_detail END
                 WHERE id=$id AND consumed_by=$by AND (disposition IS NULL OR disposition IN ($blocked, $delegated))
                """, ("$id", id), ("$by", consumedBy), ("$blocked", MissionEventDisposition.Blocked),
                ("$delegated", MissionEventDisposition.Delegated));
            written += c.ExecuteNonQuery();
        }
        // WORDS GIVEN BACK TO A SLEEPING CHAIR GO ON TO THE CHIEF (U-org-cards-3 item 3; the opus review): a chair launch that took the
        // owner's words before the chief's activation and was then refused, cut or stopped gives them back addressed to operations,
        // which no longer turns while the chief is active.
        if (written > 0 && ActiveChiefOrNull() is { } chief) HandTheChairsWordsTo(chief);
        return written;
    });

    string? ActiveChiefOrNull()
    {
        try { return new OrgStore(db).ActiveChief(); }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// RECORDS WHAT A TURN MADE OF A WAKE. Only a CONSUMED row is written, because a disposition on
    /// an event nobody has taken would be a verdict on a turn that never happened.
    ///
    /// <para><b>It never overwrites <see cref="MissionEventDisposition.Delegated"/>.</b> The relay
    /// runs BEFORE this — the file a turn wrote is published at the end of that turn — so without the
    /// guard the ordinary <c>answered</c> written a moment later would erase the one fact the owner
    /// most wants from a message they sent: which brief it became. Both are true of such a turn and
    /// the stronger one is kept, which also makes a re-run of the relay a no-op.</para>
    /// </summary>
    public bool Settle(string id, string disposition, string? detail = null) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET disposition=$d, disposition_detail=$x
             WHERE id=$id AND consumed_at IS NOT NULL
               AND (disposition IS NULL OR disposition <> $delegated)
            """,
            ("$d", disposition), ("$x", detail), ("$id", id),
            ("$delegated", MissionEventDisposition.Delegated));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// RECORDS AN OUTCOME THE APP REACHED WITHOUT A TURN — the three dispositions that exist for
    /// exactly that: <see cref="MissionEventDisposition.Delegated"/>,
    /// <see cref="MissionEventDisposition.Blocked"/>, <see cref="MissionEventDisposition.Superseded"/>.
    ///
    /// <para><b>It refuses <c>answered</c> and <c>failed</c>.</b> Those are claims about a turn, and a
    /// claim about a turn that never ran is the one thing this table must never hold: the whole
    /// ledger's value is that a disposition is evidence rather than an assumption.</para>
    ///
    /// <para>It writes only where nothing has settled the row yet, so it is idempotent and cannot
    /// erase a real outcome. The row is left CONSUMED or UNCONSUMED exactly as it was: a blocked
    /// message is still owed a turn, and this is the standing reason it has not had one.</para>
    /// </summary>
    public bool SettleWithoutTurn(string id, string disposition, string? detail = null)
    {
        if (disposition is MissionEventDisposition.Answered or MissionEventDisposition.Failed)
            throw new ArgumentException(
                $"'{disposition}' is what a TURN made of a wake and cannot be recorded without one",
                nameof(disposition));

        return db.Write(_ =>
        {
            using var c = db.Cmd("""
                UPDATE mission_event SET disposition=$d, disposition_detail=$x
                 WHERE id=$id AND disposition IS NULL
                """,
                ("$d", disposition), ("$x", detail), ("$id", id));
            return c.ExecuteNonQuery() == 1;
        });
    }

    /// <summary>
    /// RECORDS THE REASON THE OWNER'S WORDS WAIT NOW, over no outcome or over an earlier
    /// <see cref="MissionEventDisposition.Blocked"/> reason (fix pass 1 of <c>U-vendor-limit-wakes</c>, the review's P2). A launch
    /// that was refused before any work — at the activation gate's last check, or by the vendor's limit — gives back words that may
    /// already have been blocked for something else (the spending ceiling, an earlier refusal); that earlier sentence is no longer
    /// why they wait, and showing it would be false. <see cref="SettleWithoutTurn"/> writes only over no outcome, so it would keep it.
    ///
    /// <para>Only the standing reason is replaced: <c>blocked</c> is not an outcome but the reason a message is still owed, and the
    /// column holds the current one, never a history. Every real outcome — <c>answered</c>, <c>failed</c>, <c>delegated</c>,
    /// <c>superseded</c>, <c>refused</c> — is never touched, and the row stays consumed or unconsumed exactly as it was.</para>
    /// </summary>
    public bool BlockAgain(string id, string detail) => db.Write(_ =>
    {
        using var c = db.Cmd("""
            UPDATE mission_event SET disposition=$blocked, disposition_detail=$x
             WHERE id=$id AND (disposition IS NULL OR disposition=$blocked)
            """,
            ("$blocked", MissionEventDisposition.Blocked), ("$x", detail), ("$id", id));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// RECORDS THAT THE APP TURNED THE OWNER'S WORDS INTO WORK FOR ANOTHER ROLE, for every owner
    /// message the given launch consumed. Returns how many rows were written.
    ///
    /// <para>The link is a MEASUREMENT and nothing more: this attempt consumed those wakes and this
    /// attempt produced that publication. Nothing here reads the message or the brief, because
    /// deciding that a brief is ABOUT a message is a judgment, and a disposition that rests on one is
    /// not evidence. The report prints the pair and lets the owner draw the conclusion.</para>
    ///
    /// <para><b>A MEASUREMENT OF A FINISHED TURN, AND ONLY OVER NO OUTCOME</b>
    /// (<c>U-owner-words-delegated</c>). The attempt is the id an agent-written FILE NAME carries, so
    /// the statement itself refuses everything but the one case the link measures: the launch is in
    /// <c>ai_attempt</c> and ENDED — never LOST (its words are the loop's to re-raise,
    /// <see cref="LostOwnerWords"/>), never a launch the ledger does not hold — and the publication is
    /// a brief by that launch's own role that the ledger ATTRIBUTES to that launch (<c>publication.attempt</c>). A
    /// publication's id is the hash of its role, kind and text, never of its launch, so a finished turn whose agenda has
    /// the same bytes as one another turn published first names a row that is the other turn's; the link is refused,
    /// and the words fall to the once-only hand-on (<see cref="UnansweredOwnerWords"/>) — the fail-safe outcome, never a
    /// measurement that is false. It writes only where the message has no outcome yet (NULL,
    /// or <see cref="MissionEventDisposition.Blocked"/>, the standing reason a message waited before a
    /// turn took it), so <c>answered</c>, <c>failed</c> and a lost turn's settlement are never
    /// overwritten. Whatever a caller names, an agent's file cannot settle, hide or rewrite the
    /// owner's message's outcome.</para>
    ///
    /// <para>The FIRST publication of a turn keeps the link, so re-running the relay over the same
    /// files writes nothing the second time.</para>
    /// </summary>
    public int Delegated(string attemptId, string publicationId) => db.Write(_ =>
    {
        using var c = db.Cmd($"""
            UPDATE mission_event SET disposition=$d, disposition_detail=$pub
             WHERE kind=$owner AND consumed_by=$attempt
               AND (disposition IS NULL OR disposition = $blocked)
               AND EXISTS (SELECT 1 {BriefOfAnEndedLaunch} AND p.id = $pub)
            """,
            ("$d", MissionEventDisposition.Delegated), ("$pub", publicationId),
            ("$owner", MissionEventKind.Owner), ("$attempt", attemptId),
            ("$blocked", MissionEventDisposition.Blocked), ("$brief", MissionEventKind.Brief),
            ("$chair", CouncilRoles.Default));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// THE MEASUREMENT <see cref="Delegated"/> LINKS ON, AND <see cref="Briefed"/> ASKS: a brief by the launch's own role that the ledger attributes to
    /// launch <c>$attempt</c>, a launch it holds ENDED. One clause, so the owner's words held in a row and those held in the loop's own list are finished
    /// on the same record (<c>U-turn-cards-2</c>).
    /// </summary>
    const string BriefOfAnEndedLaunch = """
        FROM ai_attempt a JOIN publication p ON p.attempt = a.id
         WHERE a.id = $attempt AND a.state = 'ENDED'
           AND p.kind = $brief AND p.role = COALESCE(a.role, $chair)
        """;

    /// <summary>
    /// WHETHER LAUNCH <paramref name="attemptId"/> PUBLISHED A BRIEF ON RECORD (<c>U-turn-cards-2</c>): the record <see cref="Delegated"/> links the owner's
    /// words in a row to, asked for the words no row holds — those the owner typed while the AI was working, held in the loop's own list where the queue
    /// could not take them. The same measurement and nothing more: no text is read. A launch the ledger does not hold, or holds as anything but ENDED,
    /// published nothing here.
    /// </summary>
    public bool Briefed(string attemptId) => db.Read(_ =>
    {
        using var c = db.Cmd($"SELECT EXISTS (SELECT 1 {BriefOfAnEndedLaunch})",
            ("$attempt", attemptId), ("$brief", MissionEventKind.Brief), ("$chair", CouncilRoles.Default));
        return Convert.ToInt64(c.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 1;
    });

    /// <summary>One event by id, or null.</summary>
    public MissionEvent? Get(string id) => db.Read(_ =>
    {
        using var c = db.Cmd($"SELECT {Cols} FROM mission_event WHERE id=$id", ("$id", id));
        using var r = c.ExecuteReader();
        return r.Read() ? Read(r) : null;
    });

    /// <summary>
    /// RECORDS THAT THE APP HELD ONE PUBLICATION — published to nobody — as a row born CONSUMED by no launch, with
    /// <see cref="MissionEventDisposition.Held"/> and why (<c>U-org-rights</c>). Never due, never a wake, and never
    /// <c>consumed_by</c> a launch, so <see cref="AiAttemptStore.LastWoken"/> does not mistake the writer's turn for one a
    /// wake bought. Idempotent by <see cref="MissionEventIds.Held"/>; runs inside whatever transaction is open on this
    /// thread, which is how a turn's hold shares the commit that closes its launch.
    /// </summary>
    public bool Hold(string publicationId, string role, DateTimeOffset at, string why) => db.Write(_ =>
    {
        using var c = db.Cmd($"""
            INSERT INTO mission_event({Cols})
            VALUES($id,$kind,$at,$at,$payload,$at,NULL,$held,$role,$why)
            ON CONFLICT(id) DO NOTHING
            """,
            ("$id", MissionEventIds.Held(publicationId)), ("$kind", MissionEventKind.Output), ("$at", Sql.T(at)),
            ("$payload", Json.Write(new MissionTask(publicationId, MissionEventKind.Output, role))),
            ("$held", MissionEventDisposition.Held), ("$role", role), ("$why", why));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// <paramref name="role"/>'S HELD OUTPUTS SINCE <paramref name="since"/> (all of them where null), newest first, at
    /// most <paramref name="limit"/>: what its next Situation says the app did with what it staged.
    /// </summary>
    public List<MissionEvent> HeldSince(string role, DateTimeOffset? since, int limit) => db.Read(_ =>
    {
        using var c = db.Cmd($"""
            SELECT {Cols} FROM mission_event
             WHERE kind=$kind AND role=$role AND disposition=$held AND ($since IS NULL OR created_at > $since)
             ORDER BY created_at DESC, rowid DESC LIMIT $limit
            """,
            ("$kind", MissionEventKind.Output), ("$role", role), ("$held", MissionEventDisposition.Held),
            ("$since", since is { } t ? Sql.T(t) : null), ("$limit", limit));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>Every event of a kind, oldest first. For the screens and for a test reading rows back.</summary>
    public List<MissionEvent> OfKind(string kind) => db.Read(_ =>
    {
        using var c = db.Cmd($"SELECT {Cols} FROM mission_event WHERE kind=$k ORDER BY created_at, rowid",
            ("$k", kind));
        using var r = c.ExecuteReader();
        var list = new List<MissionEvent>();
        while (r.Read()) list.Add(Read(r));
        return list;
    });

    /// <summary>
    /// The next sequence number for an owner's message. Taken from the ids already written rather
    /// than from a counter kept elsewhere, so the table is the only thing that has to survive.
    /// </summary>
    public long NextOwnerSequence() => db.Read(_ =>
    {
        using var c = db.Cmd(
            "SELECT COALESCE(MAX(CAST(substr(id, 7) AS INTEGER)), 0) FROM mission_event WHERE kind=$k",
            ("$k", MissionEventKind.Owner));
        var o = c.ExecuteScalar();
        return (o is null or DBNull ? 0L : Convert.ToInt64(o, CultureInfo.InvariantCulture)) + 1;
    });

    static MissionEvent Read(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Kind = r.GetString(1),
        CreatedAt = Sql.Time(r.GetValue(2)),
        DueAt = Sql.Time(r.GetValue(3)),
        Payload = Sql.S(r.GetValue(4)),
        ConsumedAt = Sql.TimeN(r.GetValue(5)),
        ConsumedBy = Sql.S(r.GetValue(6)),
        Disposition = Sql.S(r.GetValue(7)),
        Role = Sql.S(r.GetValue(8)),
        DispositionDetail = Sql.S(r.GetValue(9))
    };
}
