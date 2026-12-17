using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TradeAgent.Core;

/// <summary>
/// Agent-facing IPC. One JSON object per line over a named pipe (Unix domain socket on macOS/Linux).
/// The first frame must be <c>hello</c> carrying the shared token; anything else is refused.
/// Operator authority (mode changes, kill switch, approvals) is deliberately NOT on this channel.
/// </summary>
public static class Ops
{
    public const string Hello = "hello";
    public const string Status = "status", Connectors = "connectors", Accounts = "accounts", Account = "account";
    public const string Instruments = "instruments", Quote = "quote";
    public const string Positions = "positions", Position = "position";
    public const string Orders = "orders", Order = "order", Executions = "executions";

    /// <summary>
    /// What the trading actually made or lost, out of the fill ledger. A READ — it changes nothing —
    /// and the only op that answers in money rather than in orders.
    /// </summary>
    public const string Pnl = "pnl";
    public const string Buy = "buy", Sell = "sell", Modify = "modify", Cancel = "cancel", CancelAll = "cancel-all";
    public const string Close = "close", CloseAll = "close-all";
    public const string Schema = "schema";

    /// <summary>
    /// The material ledger. <c>MaterialList</c> reads what TradeAgent observed on disk;
    /// <c>MaterialNote</c> lets the agent record what it did with a file. A note is a CLAIM and is
    /// stored as one — it can never alter an observation, so nothing an agent writes here can make
    /// the record say a file was something it was not.
    /// </summary>
    public const string MaterialList = "material-list", MaterialNote = "material-note";

    /// <summary>
    /// THE OWNER'S DROP FOLDER, READ BY A POSITION THAT HAS NO FOLDER OF ITS OWN TO READ IT FROM (<c>U-chief-inbox-read</c>; INBOX-001): one page
    /// of one file the scanner recorded in the inbox, named by its hash, returned as DATA beside the hash the scanner measured. It writes nothing,
    /// changes no ledger row and records no note; it is served only to an active organisation position on a seat the app mediates (never a cell,
    /// which the wall keeps out of the inbox, and never a seat of the security board). The legacy research seat reads the same folder directly.
    /// </summary>
    public const string MaterialRead = "material-read";

    /// <summary>
    /// THE MARKET DATA LEDGER, AND IT IS READ-ONLY ON THIS CHANNEL. <c>DataList</c> serves what this
    /// installation collected and where every byte of it came from; <c>DataBars</c> serves the bars
    /// themselves. Neither writes anything, and there is no op on this pipe that collects, normalises,
    /// rejects or deletes a dataset — the account owner presses that in TradeAgent's own window.
    ///
    /// The asymmetry is deliberate and is the same one <c>material</c> makes: an agent that could
    /// edit the provenance of the data its strategies are judged on could report a clean twelve
    /// months over three with the holes filled in.
    /// </summary>
    public const string DataList = "data-list", DataBars = "data-bars";

    /// <summary>
    /// THE MARKET-CONTEXT TAPE, AND IT IS A READ (<c>U-tape-read</c>). One series of one source, newest arrival first,
    /// each row with its source time, its arrival instant, its revision, its evidence class and its payload as recorded
    /// — at most <c>TapeReader.MaxRows</c> rows and a byte cap, and an answer either bound stopped says so. For every
    /// role, and for a caller that proved none: the tape is research context and holds nothing held back.
    ///
    /// <para>There is no op that writes the tape, and deliberately none, for the reason <see cref="DataList"/> has
    /// none: an agent that could edit what was known when could make any idea look as though it had been knowable. The
    /// gateway reads it through a connection SQLite itself opens read-only; the app's collectors are its only writers,
    /// on the account owner's two switches, in-process. A quarantined item is served without its payload, to everyone.</para>
    ///
    /// <para>It is NOT in <see cref="Mutating"/>: it sends nothing to a broker and writes nothing at all.</para>
    /// </summary>
    public const string DataTape = "data-tape";

    /// <summary>
    /// THE RESEARCH MONTHS OF ONE DATASET, WRITTEN AS A FILE INTO THE CALLER'S OWN FOLDER (<c>U-evidence-campaign</c> item 3): so an
    /// executor's own code can read bars at a scale no answer into a model's context can carry. Read by the same holdout refusal
    /// <see cref="DataBars"/> and the evaluator take — a window reaching any held window, or the fresh holdout being collected, is refused
    /// with nothing written — bounded by <c>DataExports.MaxBars</c> and <c>DataExports.MaxFiles</c>, and recorded in the observed-deliveries
    /// ledger (<c>tool_call</c>) under the caller's attempt and position. It writes into the caller's home and nowhere else; it reaches no
    /// ledger, no order and no other folder.
    /// </summary>
    public const string DataExport = "data-export";

    /// <summary>
    /// THE VENUE CATALOGUE, AND IT IS A READ. What instruments this installation knows of, on which
    /// venue, with what price grid and what quantity step — and, on every row, who said so and whether
    /// anything has CONFIRMED it against the venue's own instrument definition.
    ///
    /// There is no op that writes one, and there is deliberately none. An increment is what a size is
    /// rounded down to, so an agent that could write its own would be choosing how much it trades and
    /// having the record agree with it. The rows are shipped with TradeAgent, and the app itself verifies
    /// an instrument by reading the venue's own published definition — an instrument check, recorded and
    /// served with the venue's numbers for seven days (<c>U-venue-verify</c>). No op asks for a check.
    ///
    /// It is NOT in <see cref="Mutating"/>: that word on this channel means "sends something to a
    /// broker", and this reads a table. It is also why it is not on that list — every part of the AI
    /// needs to know an instrument's increment before it sizes anything, and the mutating list is the
    /// role gate.
    /// </summary>
    public const string VenueList = "venue-list";

    /// <summary>
    /// THE OWNER'S DAILY REPORT, AND IT IS A READ. The app composes it from what it measured; this op
    /// hands the AI the same document the owner reads, so the two are never working from different
    /// accounts of the same day.
    ///
    /// There is no op that writes one, and there is deliberately none: the report is the record the
    /// AI is judged by, and an agent that could edit it could report a day it did not have. The
    /// account owner presses "Write it now" in TradeAgent's own window.
    /// </summary>
    public const string Report = "report";

    /// <summary>
    /// THE BACKTEST. The agent asks; the APP parses the program, runs it over its own hashed bars,
    /// computes the metrics from its own trace and records the version and the run.
    ///
    /// It places no order, reads no mode, touches no connector and grants nothing — <c>CLAUDE.md</c>:
    /// a backtest places no order and grants no authority. It is not in <see cref="Mutating"/>,
    /// because that word on this channel means "sends something to a broker" and nothing here does;
    /// it does WRITE, and what it writes is the app's own measurement of a run the agent asked for.
    /// There is no op that writes, edits or deletes a strategy version, a run or a trade, for the
    /// reason the dataset ledger has none: a record of how a strategy performed is the evidence its
    /// author is judged on.
    ///
    /// What it cannot prove is part of the op. Bars support explicitly limited fill simulations and
    /// establish no actual fill, no queue position and no intrabar ordering, so a run is a reason to
    /// test something and never a record of a trade.
    /// </summary>
    public const string Backtest = "backtest";

    /// <summary>
    /// EVERY CLOSED TRADE OF A RUN THE APP RECORDED, IN BOUNDED PAGES, AND IT IS A READ (<c>U-run-trace</c>). The run's row
    /// as recorded and its trades in ordinal order, at most <c>StrategyStore.MaxTradeRows</c> and a byte cap a call, an
    /// answer either bound stopped saying so — for every role and for a caller that proved none, of any research run, the
    /// other director's included: reviewing another's run is what it is for, and reading one grants nothing.
    ///
    /// <para><b>Nothing is run again</b>, so nothing is charged: no trial and no verdict. <b>And nothing held back
    /// crosses</b>: the referee's holdout run is refused with nothing of it, and so is a run whose bars or feature reads a
    /// holdout window reaches now — a cutoff set after the run included — inside the reader
    /// (<c>StrategyStore.ReadTrades</c>), never cut short.</para>
    ///
    /// <para>It is NOT in <see cref="Mutating"/>: it sends nothing to a broker and writes nothing at all. There is no op that
    /// writes, edits or deletes a run or a trade, for the reason <see cref="Backtest"/> gives.</para>
    /// </summary>
    public const string RunTrades = "run-trades";

    /// <summary>
    /// THE VERDICT REQUEST — the agent ASKS, and the APP judges. It asks TradeAgent's own referee for
    /// one of the small number of final judgements a campaign budgets, over the months the account
    /// owner held back, and what comes back is the verdict and its reason class IN WORDS.
    ///
    /// It is a READ as far as trading is concerned and it is not in <see cref="Mutating"/>: no order,
    /// no connector, no mode, nothing granted. What it WRITES is the app's own record of a judgement
    /// the caller asked for — a charge against the campaign's verdict budget and, where the referee
    /// could judge at all, one immutable promotion row.
    ///
    /// <b>What it deliberately does NOT reach.</b> It reads no bar and returns none. It does not set,
    /// clear or move a holdout cutoff. It opens no campaign and renews none — a caller that could open
    /// one would have given itself an unlimited supply of attempts. It registers no trial and writes no
    /// disposition. The execution model is the JUDGE'S default and is not a parameter of the frame: a
    /// submitter that could choose the friction its own evidence was scored under would be choosing the
    /// standard. And no figure from the held-back months crosses — the reply carries the verdict, the
    /// reason class and the referee's own sanitised note, which reads the promotion row alone.
    ///
    /// Args: <c>version</c>, the program's own hash, required — a verdict is about a program this
    /// installation has parsed and measured. <c>dataset</c> is optional: with none, the app uses the
    /// ONE dataset this role has a completed research run of that version over, and refuses in words
    /// asking for a dataset when that is zero or several rather than guessing which holdout to spend.
    /// </summary>
    public const string Verdict = "verdict";

    /// <summary>
    /// WHAT IS BEING RUN FORWARD ON PAPER RIGHT NOW — a READ, for every role, and it names no request
    /// id. A deployment is written by the app's own policy inside the grant the account owner pressed
    /// once; there is no operation here that starts one, widens one, points it somewhere else or moves
    /// its cursor, and asking for one is not a thing this channel can do.
    /// </summary>
    public const string DeploymentList = "deployment-list";

    /// <summary>
    /// ENDS ONE PAPER DEPLOYMENT: its working orders are cancelled, what is open is closed through the
    /// gateway's own close, and the reason is recorded.
    ///
    /// It IS in <see cref="Mutating"/>, because it sends orders to a platform — so it needs a role
    /// that may place them. What makes it reachable from this channel at all, when starting one is
    /// not, is that it only ever REMOVES exposure: the same reduction-only exception this product
    /// already makes for <c>close</c> and <c>cancel</c>. It cannot restart a run, and the allocation
    /// and the grant underneath it are untouched.
    /// </summary>
    public const string DeploymentStop = "deployment-stop";

    /// <summary>
    /// THE RESEARCH LEDGER — each role's own beliefs, as its own versioned claims (<c>U-research-ledger</c>; VISION § 6.7).
    /// <c>LedgerAdd</c> writes an entry — a hypothesis, an experiment, a finding, a kill or a lesson — marked claim,
    /// assumption or hypothesis, with how sure its author is or an unknown; <c>LedgerRevise</c> writes the next revision of
    /// an entry the caller's own role wrote; <c>LedgerList</c> and <c>LedgerShow</c> read every role's.
    ///
    /// <para><b>What it writes is a CLAIM and is stored as one</b>, beside what the app measured and never over it — the rule
    /// <see cref="MaterialNote"/> keeps. No op writes, edits or deletes a link between an entry and an app record: the app
    /// writes one when it answers a <see cref="Backtest"/> or a <see cref="Verdict"/> asked under an entry, and an argument
    /// these ops do not declare is refused rather than ignored, so none can carry one.</para>
    ///
    /// <para>NOT in <see cref="Mutating"/>: nothing here reaches a broker, the mode, the kill switch, an approval or an
    /// update. The two writes need a launch grant, because an entry is recorded under the role that proved it is
    /// one.</para>
    /// </summary>
    public const string LedgerAdd = "ledger-add", LedgerRevise = "ledger-revise", LedgerList = "ledger-list",
        LedgerShow = "ledger-show";

    /// <summary>
    /// THE LENSES — question schemas over the tape's own text (<c>U-lenses</c>; <c>docs/EDGE-FACTORY.md</c> § 4.2: "agents
    /// propose lenses; the app validates"). <c>LensPropose</c> hands one definition to the app, which validates it, numbers
    /// its version and hashes it ITSELF and registers it under the role the launch grant proved — or refuses it in words;
    /// <c>LensList</c> and <c>LensShow</c> read every role's, bounded.
    ///
    /// <para><b>A proposal is a definition and nothing else.</b> No op here runs, schedules, prices, pins or chooses a model
    /// for a lens, and none edits or deletes one: which lenses are asked, and at whose expense, is the account owner's and
    /// the app's. Why a lens is worth asking is its proposer's CLAIM, and goes in the research ledger
    /// (<see cref="LedgerAdd"/> with <c>source</c> <c>lens:&lt;id&gt;@&lt;version&gt;</c>), never in the registry.</para>
    ///
    /// <para>NOT in <see cref="Mutating"/>: nothing here reaches a broker, the mode, the kill switch, an approval or an
    /// update. The proposal needs a launch grant, because a lens is registered under the role that proved it is one.</para>
    /// </summary>
    public const string LensPropose = "lens-propose", LensList = "lens-list", LensShow = "lens-show";

    /// <summary>
    /// THE ORGANISATION'S VERBS (<c>U-org-assignments-a</c>; ORCHESTRATION § 2.9 at <c>bdf66e1b</c>): a mandate's life, through
    /// the broker. EVERY ONE IS NAMED APART FROM THE PIPE'S OTHER OPS — <c>mandate-*</c>, never a bare <c>cancel</c>, which is an
    /// order op that moves money — and a conformance test holds the two sets disjoint.
    ///
    /// <para><b>Inside authority, by code at the broker.</b> The caller is the active position its launch grant proved, and its
    /// launch's RECORDED seat assurance must be at least <c>CapabilityPolicy.Minimum(Capability.DecisionVerbs)</c> — never
    /// headship, so <c>research</c>, which heads <c>div-research</c> from an unconfined seat, holds none of them (§ 2.3). A
    /// decider-only or holder-only verb reads the mandate row, never a claim in the frame.</para>
    ///
    /// <para>NOT in <see cref="Mutating"/>: no mandate verb reaches a broker, and none touches the mode, the kill switch, an
    /// approval, live activation, an update or a credential (AUTH-001) — those stay in-process only. No mandate is ever held by
    /// <c>operations</c> (ORDER-001, RULING Q4).</para>
    /// </summary>
    public const string MandateAssign = "mandate-assign", MandateCancel = "mandate-cancel", MandateDeliver = "mandate-deliver",
        MandateDecline = "mandate-decline", MandateAccept = "mandate-accept", MandateReject = "mandate-reject",
        MandateList = "mandate-list", MandateShow = "mandate-show";

    /// <summary>
    /// A HEAD RE-SCOPES A MANDATE IT DECIDES INTO A LINKED SUCCESSOR, AND A HOLDER PROPOSES A FINDING BEYOND ITS MANDATE TO ITS
    /// DECIDER (<c>U-org-verbs-a</c>; ORCHESTRATION § 2.9, ORGANISATION § 4). A re-scope never edits the mandate — rows are never
    /// updated (§ 2.2): the old one closes <c>rescoped</c> and a new one is issued, each naming the other, the old one's spend and
    /// failures staying its own. A proposal is a CLAIM and carries no authority: it changes no mandate, admits no launch, and
    /// wakes the decider once. Named apart from the pipe's ops, joined to <see cref="Organisation"/>; NOT in <see cref="Mutating"/>.
    /// </summary>
    public const string MandateRescope = "mandate-rescope", MandatePropose = "mandate-propose";

    /// <summary>
    /// A POSITION READS ITS OWN PLACE ON THE CHART (<c>U-org-verbs-a</c>; ORCHESTRATION § 2.9): its unit, the chain above it to the
    /// owner, its open mandates held and decided, and each unit's AI envelope with today's spend — a READ of the caller's own view,
    /// never another position's. NOT in <see cref="Mutating"/>; it writes nothing.
    /// </summary>
    public const string OrgShow = "org-show";

    /// <summary>
    /// A HEAD CHARTERS A UNIT UNDER ITS OWN, AND HIRES A POSITION INTO ITS SUBTREE (<c>U-org-verbs-c</c>; ORCHESTRATION § 2.9): each a
    /// mandatory decision record with a forecast, inside the rights matrix, the chart's bounds, the weekly throttle and the earning
    /// test. A hire is DORMANT — it activates nothing — and neither reaches <c>operations</c> or its division, a two-seat board act.
    /// NOT in <see cref="Mutating"/>: neither places an order nor reaches operator authority.
    /// </summary>
    public const string OrgCharter = "org-charter", OrgHire = "org-hire";

    /// <summary>
    /// THE RESTRUCTURING VERBS (<c>U-org-verbs-d</c>): a position retired, a unit closed, a unit merged into its sibling — each by the
    /// head of the target's parent, one write that disposes every open mandate inside what ends and fences what it touches. NOT in
    /// <see cref="Mutating"/>; nothing here reaches <c>operations</c> (a board act) or the owner's veto and activation (in-process only).
    /// </summary>
    public const string OrgRetire = "org-retire", OrgClose = "org-close", OrgMerge = "org-merge";

    /// <summary>
    /// A PARENT'S HEAD RE-SPLITS ONE CURRENCY OF A CHILD UNIT'S SHARE (<c>U-org-verbs-e</c>; ORCHESTRATION § 2.9; ORGANISATION § 8): its
    /// AI, trial or verdict share, an <c>envelope-tilt</c> decision with a forecast, at most twenty points a week, inside the parent's
    /// own. NOT in <see cref="Mutating"/>: it places no order, moves no money and raises no parent's envelope.
    /// </summary>
    public const string OrgTilt = "org-tilt";

    /// <summary>
    /// THE REVIEWER ANSWERS A CUT RULE'S REVIEW WITH A RECORD (<c>U-org-scorecards-b</c>; ORGANISATION § 8): a <c>review-answer</c>
    /// decision whose first ref is the review event, with a forecast, its wake closed. NOT in <see cref="Mutating"/>: it places no order,
    /// moves no money and changes no share, status or seat.
    /// </summary>
    public const string OrgReviewAnswer = "org-review-answer";

    /// <summary>
    /// A POSITION ASKS FOR ITS NEXT WAKE (<c>U-org-autonomy</c> item 1; R25 D5): the broker-seat equivalent of a cell's <c>next.json</c> —
    /// one <c>self</c> wake, between the security board's floor and its ceiling for the caller's level, one pending at a time, inside
    /// the AI day. NOT in <see cref="Mutating"/>: it places no order, moves no money and reaches no operator authority.
    /// </summary>
    public const string OrgWake = "org-wake";

    /// <summary>
    /// THE ORGANISATION'S DECISION RECORDS (<c>U-org-decisions</c>, O5b; ORGANISATION § 5): a position records a ROUTINE decision —
    /// its options, its choice, its rationale (written as its own <c>decision</c> entry in the research ledger) and the app records
    /// it cites — and reads its own. Named apart from the pipe's ops and joined to <see cref="Organisation"/>, so the same caller
    /// gate (the RECORDED seat assurance, never headship) and the same disjointness test hold them. NOT in <see cref="Mutating"/>:
    /// a decision record places no order and reaches no operator authority.
    /// </summary>
    public const string DecisionRecord = "decision-record", DecisionList = "decision-list", DecisionShow = "decision-show";

    /// <summary>
    /// A FORECAST ATTACHED TO THE CALLER'S OWN DECISION, OR TO A MANDATE IT DECIDES (<c>U-org-decisions</c>; ORGANISATION § 5): a
    /// predicate from the app's closed, versioned vocabulary, resolved by the app from its own records. NOT in <see cref="Mutating"/>.
    /// </summary>
    public const string ForecastAdd = "forecast-add";

    /// <summary>
    /// A HEAD'S ESCALATION UP ITS CHAIN, AND ITS OWN READ (<c>U-org-decisions</c>; ORGANISATION § 4): the APP chooses the recipient —
    /// the nearest head above whose recorded seat carries the organisation's verbs — and wakes it once; at the root the owner gets a
    /// RECORD, never a wake and never a pipe request. NOT in <see cref="Mutating"/>; nothing here reaches operator authority.
    /// </summary>
    public const string EscalationRaise = "escalation-raise", EscalationList = "escalation-list";

    /// <summary>
    /// A LATERAL NOTE BETWEEN POSITIONS, AND ITS READ (<c>U-org-decisions</c>; ORGANISATION § 4: information moves, authority does
    /// not): the row, sender-stamped by the app, and nothing else — no wake, no mandate, no publication. NOT in <see cref="Mutating"/>,
    /// and no note reaches <c>operations</c> (ORDER-001).
    /// </summary>
    public const string LateralSend = "lateral-send", LateralList = "lateral-list";

    /// <summary>
    /// THE SECURITY BOARD'S VERBS (<c>U-board-b1</c>; R24 § 4.2, ORCHESTRATION § 2.9): held by ACTIVE BOARD SEATS alone, through the
    /// broker, each proved by its launch — never by a position, the chief included, and never by text. Named apart from every pipe op and
    /// every organisation verb, NONE in <see cref="Mutating"/>: no board verb places, alters, times or sizes an order (ORDER-001,
    /// SIGNAL-001) — the board allocates, the frozen runner trades. No verb, the board's included, reaches the owner's authority
    /// (AUTH-001) or the board's own power (CHANGE-001).
    /// </summary>
    public const string BoardNarrow = "board-narrow", BoardPropose = "board-propose", BoardDecide = "board-decide", BoardList = "board-list",
        BoardShow = "board-show";

    /// <summary>
    /// A SEAT'S PROPOSAL OF THE BOARD'S OWN POWER (CHANGE-001; R24 § 4.4): a record shown to the owner, applied by nothing. The board
    /// proposes its composition, its budget, a connection or a kernel change; only the owner, in process, makes one.
    /// </summary>
    public const string BoardPowerPropose = "board-power-propose";

    /// <summary>
    /// A POSITION'S PETITION TO THE SECURITY BOARD (<c>U-board-alive</c>; R24 § 4.1: "an agent that wants more permission can only propose
    /// it to the board"): an ORGANISATION verb, held by an active position — the chief included — whose launch carries decision verbs, and by
    /// no board seat. It files a typed intent and the position's words as a record and wakes ONE active board seat; it APPLIES NOTHING, and
    /// no position can act on it. Named apart from the board's own verbs (never <c>board-*</c>). NOT in <see cref="Mutating"/>.
    /// </summary>
    public const string PetitionFile = "petition-file";

    /// <summary>
    /// A POSITION FINDS, BY WORDS, WHAT THE OWNER'S INSTALLED KIT HOLDS (<c>U-kit-reach</c>): each tool's and skill's name, kind and one-line
    /// description, from the kit's checked index and nothing else. The seats that decide the work have no shell and open no file, and a canon
    /// cannot name hundreds of tools; this is where they read which one answers their question before they ask an executor. On the authority
    /// path of <see cref="OrgShow"/>: an active position, on a seat whose recorded assurance carries the organisation's verbs. A READ: it runs
    /// nothing, names no path and writes nothing. NOT in <see cref="Mutating"/>.
    /// </summary>
    public const string KitIndex = "kit-index";

    /// <summary>Every board verb this build serves.</summary>
    public static readonly string[] Board = [BoardNarrow, BoardPropose, BoardDecide, BoardList, BoardShow, BoardPowerPropose];

    public static bool IsBoard(string op) => Board.Contains(op);

    /// <summary>
    /// Every organisation verb this build serves (<see cref="MandateAssign"/>, <see cref="DecisionRecord"/>; <c>U-org-verbs-a</c>:
    /// <see cref="MandateRescope"/>, <see cref="MandatePropose"/>, <see cref="OrgShow"/>; <c>U-org-verbs-c</c>: <see cref="OrgCharter"/>,
    /// <see cref="OrgHire"/>; <c>U-kit-reach</c>: <see cref="KitIndex"/>).
    /// </summary>
    public static readonly string[] Organisation = [MandateAssign, MandateCancel, MandateDeliver, MandateDecline, MandateAccept, MandateReject,
        MandateList, MandateShow, DecisionRecord, DecisionList, DecisionShow, ForecastAdd, EscalationRaise, EscalationList, LateralSend,
        LateralList, MandateRescope, MandatePropose, OrgShow, OrgCharter, OrgHire, OrgRetire, OrgClose, OrgMerge, OrgTilt,
        OrgReviewAnswer, OrgWake, PetitionFile, KitIndex];

    public static bool IsOrganisation(string op) => Organisation.Contains(op);

    public static readonly string[] Mutating =
        [Buy, Sell, Modify, Cancel, CancelAll, Close, CloseAll, DeploymentStop];
    public static bool IsMutating(string op) => Mutating.Contains(op);
}

public sealed class IpcRequest
{
    /// <summary>
    /// THE VERSION IS A THING THE PEER SAYS, NOT A THING THIS BUILD ASSUMES ON ITS BEHALF (Codex F13).
    ///
    /// The initializer is the OUTGOING default — everything this product constructs and sends stamps
    /// the version it was built against, which is why no client needed changing. <see cref="JsonRequired"/>
    /// is the INCOMING rule, and it is the whole fix: without it a frame that omitted <c>v</c>
    /// deserialized straight onto this default, so the gateway's <c>req.V != ProtocolVersion</c> check
    /// compared the current version against itself and a versionless peer walked through the one
    /// check that must never be optional. Measured over the real pipe before this changed: a hello
    /// carrying no <c>v</c> at all was answered
    /// <c>{"ok":true,"data":{"protocol_version":1,...,"compatible":true}}</c>.
    ///
    /// It is enforced on the TYPE rather than in the hello handler, deliberately. Every other field
    /// on this frame is read on the strength of both ends agreeing what the frame IS, so a frame that
    /// never said is unreadable wherever it arrives — not merely at the handshake.
    /// </summary>
    [JsonRequired]
    [JsonPropertyName("v")] public int V { get; set; } = Versions.ProtocolVersion;
    [JsonPropertyName("id")] public string Id { get; set; } = Guid.NewGuid().ToString("n");
    [JsonPropertyName("op")] public string Op { get; set; } = "";
    [JsonPropertyName("token")] public string? Token { get; set; }

    /// <summary>
    /// THE LAUNCH GRANT, AND IT IS A DIFFERENT KIND OF THING FROM <see cref="Token"/>.
    ///
    /// <c>token</c> says "I am allowed to speak to this machine's gateway" and every agent process
    /// can read it, because it is a file under the user's own account. This says "I am the launch
    /// TradeAgent started for the Operations Director, under attempt X, and my turn is not over" —
    /// it is minted per launch, handed to exactly one process in its environment, and expires with
    /// the turn. Optional on the wire: a frame without one is authenticated and roleless, which is a
    /// caller that may read and may not trade.
    /// </summary>
    [JsonPropertyName("grant")] public string? Grant { get; set; }
    [JsonPropertyName("session")] public string? Session { get; set; }
    [JsonPropertyName("request_id")] public string? RequestId { get; set; }
    [JsonPropertyName("args")] public Dictionary<string, JsonElement>? Args { get; set; }

    public string? Str(string k) =>
        Args is not null && Args.TryGetValue(k, out var v)
            ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString()
            : null;

    /// <summary>
    /// A NUMBER THIS FRAME CARRIES. Absent is null; PRESENT AND UNREADABLE IS A REFUSAL, never a
    /// null that the caller's default then fills in (Codex F6).
    ///
    /// It was <c>decimal.TryParse(...) ? d : null</c>, which cannot tell "no price was sent" from
    /// "a price was sent and this build could not read it" — and those are two different orders.
    /// <c>limit: "bad"</c> became null, the order type is derived from which prices are PRESENT, so
    /// the frame that asked to rest at a price bought at the market instead. Measured over the real
    /// pipe before this changed: <c>limit='bad' -> ok=True · connector saw: Market limit=none</c>.
    ///
    /// STRICT, AND INVARIANT, which is the second half of the same defect. The framework default is
    /// <see cref="NumberStyles.Number"/> — thousands separators and surrounding whitespace included —
    /// so <c>limit: "1,5"</c> was accepted as <b>15</b>, measured over the pipe on this machine.
    ///
    /// The culture is named rather than inherited, and that is a smaller claim than it looks:
    /// <c>Directory.Build.props</c> sets <c>InvariantGlobalization=true</c> for every project, so the
    /// ambient culture already IS the invariant one wherever this ships — a line written for startup
    /// cost, holding up the reading of a price. Naming it here moves that guarantee to the call site,
    /// where the next person to change a build property cannot silently take it away, and
    /// <c>A_price_is_read_the_same_way_whatever_the_threads_culture_says</c> is the run that holds it
    /// to it under a culture whose decimal separator is a comma.
    ///
    /// Names of the styles rather than a bare TryParse, for the same reason <c>NamedValue</c> matches
    /// names rather than parsing: a value with a stray character in it and a value the caller meant
    /// are not distinguishable from here.
    ///
    /// JSON <c>null</c> is a refusal too, not an absence. The frame named the field; a field named
    /// with no value in it is the caller saying something this end cannot act on, and the whole rule
    /// is that such a frame is answered rather than half-read.
    /// </summary>
    public decimal? Dec(string k)
    {
        if (Args is null || !Args.TryGetValue(k, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number)
            return v.TryGetDecimal(out var n) ? n : throw Unreadable(k, v.GetRawText());
        if (v.ValueKind == JsonValueKind.String && v.GetString() is { } s
            && decimal.TryParse(s, Numeric, CultureInfo.InvariantCulture, out var d)) return d;
        throw Unreadable(k, v.GetRawText());
    }

    /// <summary>A sign, digits and at most one <c>.</c> — no separators, no exponent, no whitespace.</summary>
    const NumberStyles Numeric = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    static TradeAgentException Unreadable(string k, string raw) => new(ErrorCode.INVALID_REQUEST,
        $"'{k}' is not a number this build can read: {raw}. Send digits with an optional leading sign " +
        "and at most one '.' — no thousands separators, no exponent and no surrounding spaces. TradeAgent " +
        "does not read an unreadable price as an absent one: that would place a different order from the " +
        "one you asked for.");
}

public sealed class IpcError
{
    [JsonPropertyName("code")] public string Code { get; set; } = "";
    [JsonPropertyName("message")] public string Message { get; set; } = "";
    [JsonPropertyName("user_message")] public string UserMessage { get; set; } = "";
    [JsonPropertyName("repair")] public string Repair { get; set; } = "";
    [JsonPropertyName("auto_repairable")] public bool AutoRepairable { get; set; }

    public static IpcError From(ErrorInfo i) => new()
    {
        Code = i.Code.ToString(), Message = i.Technical, UserMessage = i.UserMessage,
        Repair = i.Repair, AutoRepairable = i.AutoRepairable
    };
}

public sealed class IpcResponse
{
    [JsonPropertyName("v")] public int V { get; set; } = Versions.ProtocolVersion;
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("data")] public object? Data { get; set; }
    [JsonPropertyName("error")] public IpcError? Error { get; set; }

    public static IpcResponse Success(string id, object? data) => new() { Id = id, Ok = true, Data = data };
    public static IpcResponse Fail(string id, ErrorInfo i) => new() { Id = id, Ok = false, Error = IpcError.From(i) };
    public static IpcResponse Fail(string id, ErrorCode c, string? tech = null) => Fail(id, Errors.Get(c, tech));
}

/// <summary>
/// THE TRADING SURFACE, SEEN FROM THE APP-OWNED HARNESS — one op, under an identity the APP assigns.
///
/// <para><b>Why this exists rather than a second dispatcher.</b> A worker on the harness runs inside
/// this process: there is no child, so there is no pipe, no machine token and no launch grant to
/// present. What there must NOT be is a second way into the gateway. Every rule a request passes on
/// the pipe — the role check that decides whether money may move, the request-id shape, the modes, the
/// limits, the approvals, the kill switch, the logging of a refusal into the owner's own history — is
/// one implementation, and this interface is how the harness reaches THAT one instead of growing its
/// own. A Research worker's <c>trade buy</c> is refused by the same line that refuses a Research
/// launch on the pipe.</para>
///
/// <para><paramref name="role"/> and <paramref name="attemptId"/> are the app's own answer to "who is
/// this", exactly as a verified launch grant is on the pipe: the caller does not supply them, the
/// composition root does, from the role whose conversation is running and the attempt the meter opened
/// for it. Null role is nobody in particular — may read, may not trade — which is the same reading a
/// grantless pipe connection gets.</para>
/// </summary>
public interface IGatewayCalls
{
    /// <summary>
    /// Runs one operation and answers as the pipe would, including its refusals. Never throws for a
    /// refusal: the answer carries <see cref="IpcResponse.Error"/>, so a worker learns why in words.
    /// </summary>
    Task<IpcResponse> CallAsync(IpcRequest req, string? role, string? attemptId, CancellationToken ct = default);
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() }
    };

    public static readonly JsonSerializerOptions Pretty = new(Options) { WriteIndented = true };

    public static string Write(object? o, bool pretty = false) => JsonSerializer.Serialize(o, pretty ? Pretty : Options);
    public static T? Read<T>(string s) => JsonSerializer.Deserialize<T>(s, Options);
}
