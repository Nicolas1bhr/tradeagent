using System.Reflection;

namespace TradeAgent.Core;

/// <summary>
/// Versions we compare explicitly. An ATAS update that moves the bridge protocol must pause
/// trading and ask for a repair, not produce unpredictable execution.
///
/// <para><b>NO BACKWARD COMPATIBILITY WHILE WE BUILD — the owner's rule, 2026-10-05 (<c>CLAUDE.md</c>,
/// "No backward compatibility while we build").</b> TradeAgent is in its building phase, and a new
/// build owes NOTHING to an earlier release: not its schema or the homes it wrote, not its files,
/// settings, wire protocols, bridge DLL or CLI verbs — and nothing is designed so that an older build
/// can read what this one writes. No migration, shim, fallback, dual reader, legacy branch, tolerant
/// parser or kept-for-old-rows column is written for an earlier release, and none that already exists is
/// a reason to bend new logic around it. When the right design breaks an earlier release, break it:
/// change the number here, and let the check refuse what no longer matches.</para>
///
/// <para><b>What survives is the refusal, because it is a protection and not compatibility.</b> A
/// version this build does not speak is refused with a message naming both versions and the repair —
/// never read, half-migrated or trusted; <see cref="BridgeCompatible"/>'s exact match is the model. An
/// older home this build will not open is left untouched, and starting fresh is the owner's choice, in
/// the app. The money, credential, accounting, evidence and recovery protections hold for this build's
/// own data whatever a version change does.</para>
/// </summary>
public static class Versions
{
    public const int ProtocolVersion = 1;      // agent <-> gateway IPC

    /// <summary>
    /// gateway &lt;-&gt; ATAS bridge.
    ///
    /// 1 -> 2: the bridge pipe authenticates. Both ends now exchange a challenge and a proof before
    /// either says hello, and a hello that arrives without one is refused rather than served. That
    /// is a change to the WIRE, not only to a policy: a bridge built before it cannot complete a
    /// connection to this build at all, so it must not be allowed to present as a bridge that
    /// merely holds the wrong secret. Bumping the number is what routes it to
    /// <c>IncompatibleBridge</c> instead — "bridge 0.0.9 speaks protocol 1, this build speaks 2 —
    /// reinstall the add-on" — which is the true diagnosis and the actual repair. Left at 1, the
    /// same bridge would have surfaced as an authentication failure and sent whoever reads it
    /// hunting a secret problem that does not exist.
    /// 2 -> 3: the write-ahead record is a precondition for placing, not a diagnostic beside it. A
    /// version-2 bridge writes the witness, ignores whether the rewrite reached the disk, and sends
    /// the order anyway; it also omits <c>witness_failure</c> from its hello, so this build cannot
    /// see that it is doing so. Both halves are wire-visible changes to what the bridge PROMISES,
    /// and the older DLL is exactly the case the number exists to catch: it presents as healthy,
    /// reports SupportsClientOrderId on a witness it may have failed to write, and nothing in the
    /// data says which. Bumping routes it to <c>IncompatibleBridge</c> — "bridge 0.1.x speaks
    /// protocol 2, this build speaks 3 — reinstall the add-on" — which is the true diagnosis and the
    /// actual repair. Left at 2, a current app would accept it and trust it.
    /// </summary>
    public const int BridgeProtocolVersion = 3;

    /// <summary>
    /// <para><b>A RUNG OWES NOTHING TO A HOME AN EARLIER RELEASE WROTE</b> (the policy on
    /// <see cref="Versions"/>). The rungs recorded below were written additive — "an older database gains
    /// it empty", backfilled, re-runnable over rows that predate them — because the ladder then promised
    /// to carry any home forward. That promise is withdrawn, and the history below is a record of what
    /// each rung did, not a template for the next. A new rung is written for the schema the logic wants:
    /// it may drop, rename and restructure what an earlier rung made, and where it cannot carry an older
    /// home it refuses it, untouched, the way <c>Database.Migrate</c> already refuses a home newer than
    /// this build. What it still owes is this build's own recovery: a crash between its statements and
    /// its stamp reopens cleanly.</para>
    ///
    /// 1 -&gt; 2: the material ledger. Everything the account owner hands the agent, and everything
    /// the agent produces, is recorded with a hash and a timestamp. Purely additive — two new
    /// tables, nothing existing altered — so an older database opens and is migrated in place.
    ///
    /// 3 -&gt; 4: <c>material.version</c>, so a sighting at a tuple the ledger has already watched
    /// disappear becomes a new row instead of un-removing the old one and inheriting its hash
    /// (REVIEW 2026-09-05b finding 6). Additive too — one column with a default, and the
    /// observation index widened to carry it — and every existing row reads as version 0.
    ///
    /// 4 -&gt; 5: the <c>fill</c> table. One row per execution, keyed <c>(account_id, execution_id)</c>,
    /// written by the gateway and never updated or deleted, so the money the AI made or lost is a
    /// number somebody can read rather than a line in an activity log. Additive — one new table —
    /// and an older database gains it empty, which is the honest starting point: the ledger covers
    /// what it saw, and <c>trade pnl</c> says from when.
    ///
    /// 5 -&gt; 6: the <c>ai_attempt</c> table. One row per launch of the agent CLI, written BEFORE the
    /// process starts and completed when it ends, so a turn that was killed before its usage came
    /// back is a charge somebody can see rather than a turn that cost nothing. It replaces the
    /// <c>ai_meter_*</c> kv totals as what the daily ceiling is measured against. Additive — one new
    /// table — and an older database gains it empty, so the first day after an upgrade starts at
    /// zero rather than inheriting a total whose detail nobody kept.
    ///
    /// 6 -&gt; 7: the <c>mission_event</c> table. One row per reason the AI is allowed to be woken —
    /// the owner's message, new material, a fill, an order reaching a terminal state, the day's
    /// renewal, a delay the AI asked for, a scheduled review — each with a deterministic id, so a
    /// second raise of the same fact is a no-op and a replay of a whole day's events wakes nothing.
    /// It is what replaces the immediate re-turn: before it the loop asked for another turn the
    /// instant one ended, and the only thing that ever stopped it was the day's cost ceiling.
    /// Additive — one new table — and an older database gains it empty, which is the honest
    /// starting point: nothing that happened before the upgrade is a reason to wake now.
    ///
    /// 7 -&gt; 8: the <c>dataset</c> and <c>dataset_file</c> tables. What market data this installation
    /// collected, the URL and both hashes of every raw archive file it was built from, and the
    /// counts that say what the normalised file does not claim — gaps, duplicates, bars that had not
    /// closed. Written by the app only; there is no verb and no pipe op that reaches them. Additive
    /// — two new tables — and an older database gains them empty, which reads correctly as "this
    /// installation has collected no data yet".
    ///
    /// 8 -&gt; 9: the council. A <c>role</c> column on <c>ai_attempt</c> and on <c>mission_event</c>,
    /// and the <c>publication</c> and <c>delivery</c> tables the relay between the two roles commits
    /// into. Additive — two nullable columns and two new tables — and every row written before it
    /// reads as the chair's, because the single agent this replaces was Operations and attributing
    /// its history to nobody would lose the one thing round 4 called unrecoverable. A publication's
    /// id is the SHA-256 of its content, which is what makes a crash inside the relay recover to
    /// exactly one committed task rather than to none or to two.
    ///
    /// 9 -&gt; 10: <c>mission_event.disposition_detail</c>. The wake queue could say WHAT became of a
    /// wake and not what that pointed at, which is the whole of the answer for the three outcomes the
    /// app reaches without a turn — the publication an owner's message was delegated into, the later
    /// message that superseded it, the reason nothing could take it. Additive: one nullable column,
    /// and every row written before it reads as a disposition that points at nothing, which it did.
    ///
    /// 10 -&gt; 11: <c>ix_publication_kind</c>. A role's <c>trading/PLAN.md</c> and
    /// <c>trading/JOURNAL.md</c> become revisions in <c>publication</c> — no new column, because a
    /// revision IS an artifact and a second table would put two answers to "what did this role
    /// publish" in two places — and the restore that puts the last valid plan back reads the newest
    /// revision of ONE kind for ONE role at the end of every turn. Index only: an older database
    /// gains it and loses nothing.
    ///
    /// 11 -&gt; 12: the strategy ledger — <c>strategy_version</c>, <c>strategy_run</c> and
    /// <c>strategy_trade</c>. Nothing measured a strategy before this and the owner's report said so;
    /// a program was a file in <c>strategies/</c> with no identity, and a run had no trace, no
    /// declared execution model and no lineage. Each of the three is keyed by WHAT IT IS rather than
    /// by when it was seen: a version by <c>StrategyProgram.StrategyId</c>, a run by a hash over the
    /// version id, the dataset id, the dataset's normalised sha256, the window and the declared fees,
    /// slippage, quantity increment and initial capital. That is the whole of why accumulated evidence
    /// means anything — an id minted from the attempt would make every restart a new version, and
    /// every result recorded against it a result about nothing. Written by the app only, like
    /// <c>dataset</c>, <c>material</c> and <c>fill</c>: there is a pipe op that ASKS for a run and
    /// none that writes, alters or deletes a row, because a strategy's record is the evidence its
    /// author is judged on. Additive — three new tables and one index — and an older database gains
    /// them empty, which reads correctly as "this installation has measured no strategy yet".
    ///
    /// 11/12 -&gt; 13: the <c>tool_call</c> table — one row per tool the app-owned harness was asked
    /// for, served or refused, with the attempt it belongs to. It is round 4's "observed deliveries"
    /// for a worker, and the one thing that sentence said could not be had from an unrestricted CLI.
    /// Written by the app only, like every other ledger here. Additive — one new table — and an older
    /// database gains it empty, which reads correctly as "no worker has run on the harness yet".
    /// (12 is <c>U-runner-3</c>'s <c>backtest</c> op; the two numbers were assigned at dispatch so the
    /// units can land in either order.)
    ///
    /// 13 -&gt; 14: THE REFEREE'S PROTOCOL. <c>dataset.holdout_from</c> and
    /// <c>dataset.evaluation_class</c>, so a dataset can hold its last months back as private
    /// evaluation evidence; <c>strategy_campaign</c>, whose scoring policy text and SHA-256 are fixed
    /// at open and whose trial and verdict budgets are finite; <c>strategy_trial</c>, one row per
    /// registered research run, keyed by campaign, version and run and by NOTHING an agent chooses, so
    /// that replacing a team inherits the count instead of resetting it; and <c>strategy_verdict</c>,
    /// one row per verdict REQUESTED, written before any holdout bar is read because every verdict
    /// leaks (<c>docs/COUNCIL.md</c>:134). Nothing measured a holdout before this: <c>dataset</c> had
    /// two states and no class, and a thousand backtests of one program cost nothing at all. This rung
    /// was written as <c>if (have &lt; 14)</c> while 13 was still in flight beside it, and it needed no
    /// edit when 13 landed: the two are independent and additive, which is what let the ladder come out
    /// 11-12-13-14 whatever order the units landed in. Additive — two columns and three tables, the app
    /// the only writer, no pipe op that touches any of them — and an older database gains them empty,
    /// which reads correctly as "this installation holds nothing back and has run no campaign".
    ///
    /// 14 -&gt; 15: THE VERDICT ITSELF. <c>strategy_promotion</c>, one immutable row per judgement, whose
    /// id is the SHA-256 of the nine facts it binds — version, campaign, scoring-policy hash,
    /// interpreter build, holdout dataset and its hash at run time, declared execution model, evaluator
    /// version and the holdout run. That is rule 9's list of what promotion must be bound to, written
    /// down once and addressable: before it, <c>strategy_version</c> carried no state at all and nothing
    /// compared a version's freeze with the window it was judged over. There is no <c>invalidated</c>
    /// column, deliberately — "a changed assumption invalidates the evidence that rested on it" is
    /// computed at READ time from those hashes against the current facts (<c>Promotions.Standing</c>),
    /// because a column would make a version's truth depend on a sweep having run. Written by the app
    /// alone with ON CONFLICT DO NOTHING, never updated and never deleted, and no pipe op or
    /// <c>trade</c> verb reaches it. Additive — one table and one index — and an older database gains it
    /// empty, which reads correctly as "nothing has been judged here".
    ///
    /// 15 -&gt; 16: THE CONSEQUENTIAL BOUNDARY. <c>boundary_event</c>, one row per boundary the app fixes
    /// — a promotion today, a retirement under the same shape later (<c>docs/COUNCIL.md</c>:222) — keyed
    /// by <c>kind:entity:revision</c> and by nothing about the attempt, the clock or the process, so a
    /// repeated proposal collides with the row already there and buys no senior turn (:64, "deduplicate
    /// boundary events by entity and revision, so repeated proposals cannot manufacture senior spend");
    /// and <c>boundary_submission</c>, which records which boundary each <c>assessment</c> or
    /// <c>challenge</c> publication answers and whose keys are the two refusals — a second assessment
    /// from one director over one boundary, and a second challenge over it from either. The deadline's
    /// default is on the row AT OPEN (<c>default_disposition</c>) because "a deadline with a
    /// predetermined default" is precommitment, and <c>disposed_by</c> can only ever read <c>policy</c>:
    /// there is no method by which a director disposes a boundary. Before this rung
    /// <c>grep -rn "assessment\|challenge" src</c> found nothing at all, so the one paragraph of the
    /// doctrine that spends the strongest model had no code under it. Additive — two tables and three
    /// indexes, the app the only writer, no pipe op and no <c>trade</c> verb near either — and an older
    /// database gains them empty, which reads correctly as "no boundary has been opened here".
    ///
    /// 15/16 -&gt; 17: THE VENUE CATALOGUE. <c>venue</c> (id, display name, calendar kind) and
    /// <c>venue_instrument</c> (symbol, tick size, quantity increment), every row carrying
    /// <c>source</c>, <c>recorded_at</c> and <c>verified</c> — the <c>runtimes.json</c> honesty flag
    /// (<c>docs/DECISIONS.md</c>:73-78) applied to an instrument definition. Before it the word "venue"
    /// was in this build's comments and nowhere else, so the increment a backtest rounded a size down
    /// to was whatever number arrived on the request and defaulted to 1, a whole Bitcoin on a pair
    /// whose step is 0.00001 (<c>docs/COUNCIL.md</c>:145,152). The rows are NOT seeded here:
    /// <c>VenueCatalog</c> ships them, <c>venues.json</c> overrides them and <c>VenueStore.Sync</c>
    /// writes the table, because a vendor fact frozen into a migration is one nobody can correct with a
    /// one-line edit. Beside them <c>dataset.venue_id</c> and <c>dataset.instrument_symbol</c>, copied
    /// onto the row rather than joined and with no foreign key — a catalogue edited next month must not
    /// rewrite what last month's evidence was collected from — backfilled to <c>binance-spot</c> and the
    /// pair, which is what every row that exists today was; and <c>strategy_run.increment_source</c>,
    /// which says whether a run's increment was the caller's own or was read out of the catalogue.
    /// That column is deliberately NOT in the run id's hash (<c>ExecutionModel.Canonical</c>): a run's
    /// identity is the model it ran under, not the provenance of how that model was assembled, and
    /// folding it in would move every run id already recorded. This rung was written as
    /// <c>if (have &lt; 17)</c> while 16 was in flight beside it, and landing 16 first cost it nothing
    /// but its place in the ladder, for the reason 14 cost 13 nothing. Additive — two tables, three
    /// columns, no fee field and no minimum notional, because <c>docs/COUNCIL.md</c> is silent on a fee
    /// table and :155 keeps fees declared per backtest — and an older database gains them, the datasets
    /// backfilled and the catalogue empty until the app syncs it.
    ///
    /// <para><b>18 is <c>U-data-2</c>:</b> three columns on <c>dataset</c> — the coverage TARGET in
    /// UTC days and whether the SOURCE said its candles always carry a traded volume, both of them the
    /// source's own declarations, and the count of bars that arrived with none, which is the
    /// normaliser's own measurement (<c>docs/COUNCIL.md</c>:164-172). No <c>coverage_actual_days</c>:
    /// the actual depth is the span between <c>first_bar</c> and <c>last_bar</c>, which are already on
    /// the row. Additive — an older database gains all three, backfilled with what every row that
    /// exists today IS: twelve months stated in days, a source that carries volume, and no
    /// midpoint-derived bars.</para>
    ///
    /// <para><b>19 — what the program declared about time at execution.</b> <c>timeframe</c>,
    /// <c>data_freshness</c> and <c>max_decision_age</c>, in whole seconds, on <c>strategy_version</c>
    /// and on <c>strategy_promotion</c>. <c>docs/COUNCIL.md</c>:96-97 has the runner check all three
    /// again when an intent reaches execution, and until this rung a version had no timeframe at all
    /// — the only age the money path knew was a quote's. Nullable and NOT backfilled: the language
    /// could not spell a bound when the existing rows were written, so every one of them declared
    /// none, and a default would invent a gate nobody submitted.</para>
    ///
    /// <para><b>20 — the capital allocation, and which one caused an order.</b> One table,
    /// <c>strategy_allocation</c>, whose id is the SHA-256 of the seven facts an allocation IS
    /// (<c>AllocationRow.IdOf</c>), written once with <c>ON CONFLICT DO NOTHING</c> and never updated
    /// or deleted; plus <c>strategy_version_id</c> and <c>allocation_id</c> on
    /// <c>execution_request</c>, so what an order was placed UNDER is a column rather than something
    /// re-derived from the parameters blob (<c>docs/COUNCIL.md</c>:210-211, "which strategy or
    /// allocation caused an operation" cannot be recovered later). Both request columns are nullable
    /// and NOT backfilled: no order this installation has already placed named a version, and a
    /// default would attribute a sent order to a decision nobody made.</para>
    ///
    /// <para><b>21 — evolution: a version's declared parent.</b> One nullable self-referencing column,
    /// <c>strategy_version.parent_version_id</c>, DECLARED by the submitter and never inferred, and
    /// deliberately OUTSIDE the version's own hash so that parentage never moves an id
    /// (<c>docs/COUNCIL.md</c>:201). Before it the only lineage in the product was the campaign's
    /// <c>renewed_from</c>, so a variant of a promoted program was a fresh hash related to nothing at
    /// all. Not backfilled: every row written before this rung declared no parent, which is exactly
    /// what NULL says about it.</para>
    ///
    /// <para>Beside it <c>strategy_trial.charged_to</c>, the campaign a trial was CHARGED to as against
    /// the one it PEEKED at, so a variant run against a second holdout is charged back to the campaign
    /// lineage its ancestry is already being charged to. Backfilled to <c>campaign_id</c> — unlike the
    /// column above, because there IS a knowable fact: every trial registered before this rung was
    /// charged to its own campaign, there being no ancestry in the product to charge one anywhere
    /// else.</para>
    ///
    /// <para>And the EXPLORATION RESERVE: <c>strategy_campaign.exploration_budget</c> with
    /// <c>strategy_trial.exploration</c> beside it, two pots that sum to the trial budget — one for
    /// versions with no promoted parent, one for refinements — so that declaring a parent moves a trial
    /// between pots and creates no allowance (<c>docs/COUNCIL.md</c>:220). Both backfilled, and to the
    /// only values true of the rows that exist: every campaign written before this rung had its whole
    /// budget open to exploration, because no version could declare a parent at all.</para>
    ///
    /// <para>And THE DIRECTORS' OWN RECORD: <c>boundary_submission.recommendation</c> and
    /// <c>.baseline</c>, both declared by the director and sealed with its assessment, against
    /// <c>boundary_event.review_baseline</c>, the app's measurement of the same subject written by
    /// <c>ApplyDue</c> in the same UPDATE as the disposition (<c>docs/COUNCIL.md</c>:225). Two instants,
    /// both frozen; a forecast measured against a reading taken at review would be measured against
    /// itself. Nullable and NOT backfilled — no assessment written before this rung declared anything
    /// and no boundary settled before it measured anything.</para>
    ///
    /// <para><b>23 — the second standard a campaign fixes at open.</b>
    /// <c>strategy_campaign.paper_policy</c> and <c>.paper_policy_sha256</c>, copied at
    /// <c>CampaignStore.Open</c> and carried by <c>Renew</c> exactly as the scoring policy is.
    /// <c>docs/PRINCIPLES.md</c> § Evidence asks that a favourable HISTORICAL verdict and eligibility
    /// for live capital be different meanings, and that "forward paper evidence cannot be required
    /// before the very first paper run that produces it"; a campaign with one standard could only
    /// refuse a version frozen after its cutoff, on the date. BACKFILLED to this build's own
    /// <c>CampaignPolicy.PaperV1</c> — the one backfill this rung makes, and the 17 and 21 reading:
    /// no campaign written before it fixed a second standard because none existed, so the build's own
    /// is the truth about those rows, and an empty column would refuse a paper verdict on every
    /// campaign of every installation that upgrades.</para>
    ///
    /// <para>AND THE FORWARD LEDGER at 24 (<c>U-forward-bars</c>): <c>forward_bar</c>,
    /// <c>forward_fetch</c> and <c>forward_gap</c> — the closed one-minute bars this installation
    /// collected itself, every attempt that fetched them, and the minutes that are not there. Keyed
    /// (source, symbol, open_time) with the FIRST READING STANDING, because these bars have no
    /// vendor checksum and the attempt is what stands in its place.</para>
    ///
    /// <para><b>25 adds <c>paper_envelope</c> and the scope of an allocation</b> — the owner's ONE
    /// grant of bounded paper experimentation, and the five columns that let a
    /// <c>strategy_allocation</c> row say it is PAPER, on which platform, in which mode and on which
    /// account. Existing allocation rows carry none of them and are read as LIVE, because every one of
    /// them is an owner's own press and a press is never a paper grant
    /// (<c>Allocations.StandingForLive</c>).</para>
    ///
    /// <para><b>26 adds <c>strategy_deployment</c> and <c>deployment_op</c></b> — what is actually
    /// being run forward, and every operation it wrote down BEFORE dispatching it. The seven identity
    /// facts are immutable and hashed into the id; a platform, mode or account that moves suspends the
    /// deployment and never retargets it; and the cursor is the last bar whose operations ALL
    /// resolved, so an answer nobody has blocks it rather than being read as a no.</para>
    ///
    /// <para><b>27 — the judge's cost model, pinned by each campaign</b> (<c>U-cost-model</c>):
    /// <c>strategy_campaign.cost_model_canonical</c> and <c>.cost_model_sha</c>, the
    /// <c>VenueCostModel</c> text and its hash, copied at the owner's press from the DATASET's venue and
    /// carried by <c>Renew</c>, exactly as the two policies are. Nullable and NOT backfilled: a campaign
    /// that predates the rung keeps the frictionless judge if its lineage ever charged a verdict, and is
    /// pinned at its first verdict otherwise — a rule <c>Referee.RequestVerdict</c> applies inside the
    /// charge, because the second half depends on whether the instrument's step is confirmed THEN.</para>
    ///
    /// <para><b>28 — the organisation as app-minted data</b> (<c>U-org-ledger</c>): the unit, position and
    /// event tables, seeded in the same rung with the root <c>org</c> (its head NULL: the owner, in-process),
    /// the divisions <c>div-operations</c> and <c>div-research</c>, and two positions whose ids ARE the legacy
    /// role strings, homed where they already are — so no historical row changes meaning. The seed is
    /// idempotent, because a crash between it and the stamp runs the rung again. Nothing reads the tables yet
    /// and no op writes them (<c>OrgStore</c>).</para>
    ///
    /// <para><b>29 — the instrument check</b> (<c>U-venue-verify</c>): <c>instrument_check</c>, one row per
    /// attempt to read a venue's OWN published definition of an instrument — the URL asked, its origin as the
    /// store reads it, both instants, the status, this build's hash of the body, the tick size, quantity
    /// increment, minimum quantity and minimum notional as the venue published them, and the outcome
    /// (<c>verified</c>, <c>failed</c>, <c>refused-origin</c>). Append-only and written only by the app
    /// (<c>InstrumentCheckStore</c>); not joined to <c>venue_instrument</c> and never written into it — the
    /// served read overlays the latest verified row of seven days or less (<c>VenueStore</c>). Additive, and
    /// an older database gains it empty.</para>
    ///
    /// <para><b>30 — the terms a dataset's bars came under</b> (<c>U-data-licence</c>): <c>data_licence</c>, a row
    /// per READING of a source's terms (source, class, terms URL, version, read date, note, recorded at),
    /// append-only, newest in force, written by rungs only — and <c>dataset.licence_class</c>,
    /// <c>.terms_url</c>, <c>.terms_version</c> and <c>.terms_read_on</c>, each added only where
    /// <c>pragma_table_info</c> lacks it. Seeded with the archive's <c>research-only</c> reading (the Binance
    /// Vision Dataset Terms v1.0) and the forward ledger's <c>unverified</c> one (R19 § 6 Q2 open); the one
    /// backfill gives every archive dataset the archive reading. Only <c>commercial-ok</c> and
    /// <c>first-party</c> confer live eligibility, and the live gate reads both the row's class and its
    /// source's newest reading (<c>DataLicence.LiveRefusal</c>).</para>
    ///
    /// <para><b>31 — the research ledger</b> (<c>U-research-ledger</c>): <c>ledger_entry</c>, <c>ledger_revision</c> and
    /// <c>ledger_link</c> — each role's hypotheses, experiments, findings, kills and lessons as its own versioned claims,
    /// marked claim, assumption or hypothesis (a CHECK), with the author's stated confidence or NULL for unknown (a
    /// CHECK), under the role and attempt the launch grant proved; and the app's links from an entry to the research run
    /// or promotion it answered a request asked under it with, by kind and id, never a copy of a field. Append-only:
    /// <c>ResearchLedger</c> writes entries and revisions, <c>LedgerLinks</c> writes links, and nothing updates or deletes
    /// a <c>ledger_</c> row. No app table gains a column.</para>
    ///
    /// <para><b>32 — a run's daily net return streams</b> (<c>U-trial-returns</c>, after 31 on the orchestrator's numbering of
    /// 2026-10-10): <c>strategy_stream</c>, one row per run and cost multiple — the model it was
    /// evaluated under, the venue friction's sha, the evaluation's trace sha, its outcome, the rule's version, or why there
    /// is none — and <c>strategy_stream_day</c>, one row per stream and UTC day: the bars that closed in it, its mark, its net
    /// return and the day that return runs from, an unknown day NULL and never 0. Written only by
    /// <c>StrategyStore.RecordRun</c> in the run's own insert, never updated or deleted; a run before the rung has none and
    /// gains none (no backfill).</para>
    ///
    /// <para><b>33 — the referee's research evidence</b> (<c>U-referee-v2a</c>, after 32): <c>referee_research</c>, one row per
    /// campaign, version and method — what a verdict measured of the version's research streams before its holdout run: the
    /// candidate stream, E2's eight blocks, E3's M, N_eff, moments, SR0, deflated Sharpe and noise ceiling, each gate's power
    /// and status — and <c>referee_research_trial</c>, each trial it read with its cluster. Shown, never a clause; written
    /// only by <c>ResearchEvidence.Record</c> in the verdict's own write, first writer wins, never updated or deleted; a
    /// verdict before the rung has none and gains none.</para>
    ///
    /// <para><b>34 — the replay semantics a paper run is recorded under</b> (<c>U-runner-maxhold-replay</c>, after 33):
    /// <c>strategy_deployment.replay_version</c>, the <see cref="ForwardReplay"/> of the build that started the run, written
    /// by <c>Deployments.Start</c> in the run's own insert and by nothing else. No backfill: a run recorded before the rung
    /// has none, and the runner ends it in words naming both versions rather than replay it under rules it was not decided
    /// under — the refusal, not a migration.</para>
    ///
    /// <para><b>35 — the referee's sealed holdout record</b> (<c>U-referee-v2c</c>, after 34): <c>referee_holdout</c>, one
    /// row per campaign, version and method — what a verdict computed of its holdout run and SEALED: the research row it read, the holdout's moments, E4's fidelity z, betting
    /// e-value and p_h, the α-wealth step, the author's model and published cutoff, and the remembered-holdout flag. No
    /// surface reads a figure of it; written only by <c>RefereeHoldout.Record</c> in the verdict's own write, first writer
    /// wins, never updated or deleted; a verdict before the rung has none and gains none.</para>
    ///
    /// <para><b>36 — the evaluator a run was measured under</b> (<c>U-evidence-evaluator-label</c>, the orchestrator's rung 36,
    /// after <c>U-referee-v2c</c>'s 35): <c>strategy_run.evaluator_version</c>, the <c>Referee.EvaluatorVersion</c> of the
    /// build that recorded the run, written by <c>StrategyStore.RecordRun</c> in the run's own insert from that constant and
    /// never from a caller's value. No backfill: a run recorded before the rung has NULL — unknown — and research evidence
    /// counts it as a trial without using its returns, the refusal a build owes another evaluator's figures; and
    /// <c>referee_research.trials_other_semantics</c>, how many trials a measurement read so, NULL on one recorded before
    /// the rung, which applied no such check. And the evaluator joins the measurement's identity: <c>referee_research</c>,
    /// <c>referee_research_trial</c> and <c>referee_holdout</c> are rebuilt keyed (campaign, version, method,
    /// <c>evaluator_version</c>) in one transaction before the stamp, every row kept with NULL — unknown, read as another
    /// evaluator's — and every reader reads this build's evaluator only.</para>
    ///
    /// <para><b>37 — the runtime profile a launch ran under</b> (<c>U-seat-home</c>, the orchestrator's rung 37, after 36):
    /// <c>ai_attempt.runtime_profile</c>, one SHA-256 over the pinned program, the seat's deny set, its config file and the CLI's
    /// own feature and MCP report, verified before the launch was admitted; written by <c>AiAttemptStore.Begin</c> in the row's own
    /// insert and never updated. No backfill: a launch recorded before the rung has NULL — unknown.</para>
    ///
    /// <para><b>38 — the funding chain a launch was admitted under</b> (<c>U-org-envelopes</c>, the orchestrator's rung 38, after 37):
    /// <c>ai_attempt_funding</c>, one row per unit from the position's own to the root, with its depth — written by
    /// <c>AiAttemptStore.Begin</c> in the attempt's own transaction and never updated or deleted, so a past charge never moves when the
    /// chart does (<c>docs/ORCHESTRATION.md</c> § 2.4). A unit's spend is read through these rows. Backfilled from each existing row's
    /// role as the ledger read it — NULL the chair's, a position its unit's chain as the chart stood at the rung, an app principal
    /// none — in one statement over the rows with no chain yet, so a crash before the stamp reruns it and writes nothing twice.</para>
    ///
    /// <para><b>39 — the activation gate's record</b> (<c>U-thinking-seats-a</c>, rung 39, after
    /// <c>U-org-envelopes</c>' 38): <c>ai_attempt.seat_class</c> and <c>ai_attempt.assurance</c>,
    /// the seat a launch was verified on, written by <c>AiAttemptStore.Begin</c> in the row's own insert and never updated (no backfill: a
    /// launch before the rung has NULL — unknown); and <c>cell_proof</c>, the host's PROVEN executor-cell classes (provider, platform,
    /// machine — a SHA-256 over the machine id the app reads, never the id — OS release, build, profile hash, when), written only by the
    /// app when a cell provider's benchmark passes here — nothing in this build writes it — and read by the activation gate, which
    /// activates no position beyond the legacy pair on a real-model seat while it holds no row for this host, platform, release and
    /// build.</para>
    ///
    /// <para><b>40 — the mandate's life</b> (<c>U-org-assignments-a</c>, rung 40, after <c>U-thinking-seats-a</c>'s 39):
    /// <c>org_mandate</c> (issued, never updated — its status is its latest event), <c>org_mandate_event</c> (append-only),
    /// <c>org_delivery</c> (sealed: its id is the SHA-256 of its manifest; the report, deviations and refs are the holder's
    /// claims) and <c>org_check</c> (the app's result of each check, in the delivery's own write) — each refusing UPDATE and
    /// DELETE by trigger, written only by <c>OrgStore</c> — and <c>ai_attempt.mandate_id</c>, the mandate a launch was
    /// admitted under, written by <c>AiAttemptStore.Begin</c> after the mandate's allocation gate. No backfill: no launch before
    /// the rung served a mandate.</para>
    ///
    /// <para><b>41 — decisions, forecasts, escalations and lateral notes</b> (<c>U-org-decisions</c>, O5b, rung 41, after O5a's 40):
    /// <c>org_decision</c> (a position's record: options, choice and refs, its rationale the position's own <c>decision</c> entry in
    /// the research ledger), <c>org_forecast</c> (on exactly one decision or mandate; a closed, versioned predicate; the probability a
    /// claim; <c>scored</c> the app's), <c>org_forecast_resolution</c> (the app's yes, no or void from a verdict or a mandate event,
    /// naming the record it rests on), <c>org_escalation</c> (the recipient the app chose up the chain, NULL the owner — a record,
    /// no wake) and <c>org_lateral</c> (a sender-stamped note that wakes nobody) — each refusing UPDATE and DELETE by trigger,
    /// written only by <c>OrgStore</c>. No backfill: nothing before the rung wrote any of them.</para>
    ///
    /// <para><b>42 — a forecast's probability is its text, byte for byte</b> (<c>U-forecast-nul</c>, rung 42, after O5b's 41):
    /// the trigger <c>org_forecast_probability_bytes</c> refuses an <c>org_forecast</c> INSERT whose probability's byte length
    /// differs from its character length — a NUL inside it, which 41's CHECK reads past (SQLite's <c>length</c>, <c>GLOB</c> and
    /// <c>substr</c> stop at the first NUL), or a character beyond ASCII. No table rebuilt, no row rewritten: a row stored before
    /// the rung stands, and the resolver lists one it cannot read as refused, never guessed.</para>
    ///
    /// <para><b>43 — the proven cell and each cell launch's assurance</b> (<c>U-cell-linux-c</c>, rung 43, after
    /// <c>U-forecast-nul</c>'s 42): <c>cell_proof.boot</c> (a hash of the boot a proof was measured on — it counts on that boot
    /// alone), <c>cell_proof.egress</c> (the egress classes its rows measured) and <c>cell_proof_row</c> (every row of the benchmark that
    /// wrote it, PASS or GAP, with what it saw), <c>cell_proof_revocation</c> (a launch's canary that found its proof no longer true), <c>cell_assurance</c> (one row per cell
    /// launch: provider, policy, profile, the proof that admitted it, kernel, ABI, modules, egress, cgroup, harness, the attempt's class)
    /// and <c>cell_assurance_row</c> (per property and side, its enforcement class and evidence) — each refusing UPDATE and DELETE by
    /// trigger, <c>cell_proof</c> now too. No backfill: nothing ran in a cell, or wrote a proof, before the rung.</para>
    ///
    /// <para><b>44 — the allowance a launch was reserved at, and whether its turn is held to it</b> (<c>U-org-seats</c>, rung 44, after
    /// <c>U-cell-linux-c</c>'s 43): <c>ai_attempt.allow_in</c>, <c>allow_out</c> and <c>turn_bound</c>
    /// (<c>enforced</c> on the app's harness, <c>reservation</c> on a vendor's program), composed by the app from the seat it resolved,
    /// written by <c>AiAttemptStore.Begin</c> in the row's own insert, an UPDATE that changes any of them refused by trigger. No backfill:
    /// a launch before the rung has NULL — unknown.</para>
    ///
    /// <para><b>45 — what each attempt's packet gave it</b> (<c>U-org-packets-b</c>, rung <see cref="InputLineageRung"/>, after
    /// <c>U-org-seats</c>'s 44): <c>ai_attempt_input</c> (attempt, kind, ref) — one row per record a position's packet showed: a
    /// lateral note, a forecast due, a resolution, an escalation, a delivery to judge, a decision, a ledger entry or a mandate event,
    /// by reference. Written by the app only, in the turn's committed transition — never for a launch the gate refused at its last
    /// check, or one lost before its commit, so what such a launch was shown is shown again. UPDATE and DELETE refused by trigger. No
    /// backfill: no attempt before the rung was given a position packet.</para>
    ///
    /// <para><b>46 — who pays for a launch</b> (<c>U-billing-classes</c>, rung 46, after <c>U-org-packets-b</c>'s 45):
    /// <c>ai_attempt.billing_class</c>, <c>plan</c>, <c>key</c> or <c>unknown</c>, composed by the app from the seat verdict its
    /// admission read, written in the row's own insert, an UPDATE that changes it refused by trigger. A row before the rung reads
    /// <c>unknown</c> — nobody recorded it — and counts against both ceilings.</para>
    /// <para><b>48 — a unit's charter is its decision record</b> (<c>U-org-verbs-c</c>, rung 48 — the board's assignment; 47 is
    /// <c>U-board-a1</c>'s): <c>org_unit.charter_decision_id</c> (REFERENCES <c>org_decision</c>) replaces the never-written
    /// <c>charter_publication_id</c>, dropped. NULL on every seeded unit; written by <c>OrgStore.Charter</c> in the charter's own write.</para>
    ///
    /// 47: unused (overtaken by U-org-verbs-c, 2026-10-23)
    /// <para><b>49 — the security board as data</b> (<c>U-board-a1</c>, rung <see cref="BoardRung"/>, after <c>U-org-verbs-c</c>'s 48 —
    /// 47 stays unused; R24 §§ 4.1, 4.5): <c>board_seat</c> (the board's seats, minted by the app — broker, cell or harness, never <c>cli</c>; dormant
    /// only), <c>board_policy</c> (one row per version, the highest in force: decider <c>app</c> and basis <c>founding</c> only, mode
    /// OBSERVE or PAPER and <c>live_activated</c> 0 only — a live mode or an activation cannot be stored — its body canonical JSON with
    /// its SHA-256) and <c>board_event</c> (the founding, an earlier live setting set aside) — each refusing UPDATE and DELETE by trigger,
    /// one writer, <c>BoardStore</c>. The rung writes the founding record once — version 1, three seats and the founding event, in one
    /// transaction — and nothing from the settings row: the owner-set values of the fields the board now holds simply go.</para>
    ///
    /// <para><b>50 — every unit's envelope in three dimensions</b> (<c>U-org-verbs-e</c>, rung <see cref="EvidenceSharesRung"/>, after
    /// <c>U-board-a1</c>'s 49): <c>org_unit.trial_share</c> and <c>verdict_share</c> (decimal TEXT, a fraction of the campaign's own
    /// trial or verdict budget; NULL is no own cap, on every seeded unit) and <c>strategy_verdict.attempt_id</c> (the launch that asked
    /// it; NULL before the rung and on an in-process ask, funded by no unit). No backfill; no budget is written.</para>
    ///
    /// <para><b>51 — the board's acts</b> (<c>U-board-b1</c>, rung <see cref="BoardActsRung"/>, after <c>U-org-verbs-e</c>'s 50 — renumbered from 50 at its
    /// rebase, verbs-e having landed first; R24 §§ 4.2–4.4):
    /// <c>board_act</c> (one act: <c>narrow</c> by one seat or <c>propose</c> for two, its exact intent and the intent's SHA-256, the
    /// version it was made against, the rationale — a CLAIM — the refs the app checked, an <c>evidence_class</c> held NULL by CHECK
    /// until <c>U-board-live</c>, the expiry of a proposal), <c>board_act_event</c> (proposed, applied, confirmed, refused, expired,
    /// stale, vetoed — the seat, its own sealed rationale, the vendor families and <c>same_family</c>, the version written; one
    /// decision per seat per act and one close per act by unique index), <c>board_forecast</c> and <c>board_forecast_resolution</c>
    /// (<c>org_forecast</c>'s shape, the forecaster a board seat), <c>board_power_proposal</c> (CHANGE-001: a proposal of the board's
    /// own power, applied by nothing) and <c>board_seat_state</c> (a seat's state — dormant, active, retired — by <c>app</c> or
    /// <c>owner</c>, since a seat's row is sealed). <c>board_policy</c> and <c>board_event</c> are REBUILT in one transaction, every
    /// row copied byte for byte: the policy's decider <c>app</c>, <c>board</c> or <c>owner</c> on the basis <c>founding</c>,
    /// <c>act</c> or <c>veto</c>, <c>act_id</c> NULL iff founding — its mode and activation CHECKs UNCHANGED, so a live mode or an
    /// activation is still unstorable — and the event kinds widened by the owner's budget share and his seat founding and retiring.
    /// Every table refuses UPDATE, DELETE and an insert over its key by trigger. One writer, <c>BoardStore</c>.</para>
    ///
    /// <para><b>52 — what a launch was offered and what its vendor said</b> (<c>U-chief-wake-once</c>, rung <see cref="LaunchEvidenceRung"/>,
    /// after <c>U-board-b1</c>'s 51): <c>ai_attempt.offered_tools</c> (the names of the tools the seat's verified surface offered, beside
    /// the profile hash that covered them; written in the row's insert, an update that changes it refused by trigger) and
    /// <c>ai_attempt.vendor_said</c> (the turn's own error lines from the runtime's stream — a vendor's 4xx, a refused model — bounded, a
    /// credential-shaped run withheld; written once by the turn's close). Measurements only. No backfill: NULL before the rung.</para>
    ///
    /// <para><b>53 — every artifact names its author and its attempt</b> (<c>U-lineage-check</c>, rung <see cref="ArtifactLineageRung"/>,
    /// after <c>U-chief-wake-once</c>'s 52): <c>org_delivery.author</c> (the delivering position, sealed into the manifest) and one BEFORE
    /// INSERT trigger per artifact table in <c>ArtifactLineage.Kinds</c> — version, run, delivery, ledger entry, decision, forecast —
    /// refusing a row with no author position, or no attempt while a position wrote it. No backfill: a row before the rung reads
    /// "not recorded".</para>
    ///
    /// <para><b>54 — a run's reused computation</b> (<c>U-backtest-dedupe-role</c>, rung <see cref="RunReuseRung"/>, after
    /// <c>U-lineage-check</c>'s 53): <c>strategy_run.reuses_run</c>, the id of the run whose identical computation another position
    /// recorded first — set on the caller's OWN row, written in its insert; NULL on a run that is its own computation, and on every run
    /// before the rung.</para>
    ///
    /// <para><b>55 — a board forecast names the attempt that made it</b> (<c>U-cards-2</c>, rung <see cref="BoardForecastLineageRung"/>,
    /// after 54): one BEFORE INSERT trigger on <c>board_forecast</c> refusing a row with no attempt (NULL or blank). The board's
    /// forecasts stay the board's own ledger, outside the chart (their author is a board seat, not a position); only the attempt is
    /// required. No backfill: a row before the rung keeps its NULL.</para>
    ///
    /// <para><b>56 — a paper run's fills, read by account, platform and time</b> (<c>U-paper-closure</c>, rung <see cref="FillScopeIndexRung"/>,
    /// after 55; R28 G1): the index <c>ix_fill_scope</c> on <c>fill(account_id, connector, at)</c>, the shape
    /// <c>FillStore.Scoped</c> reads. An index and nothing else: no row moves.</para>
    ///
    /// <para><b>57 — the scorecards' two reads, indexed</b> (<c>U-perf-scan</c>, rung <see cref="ScorecardIndexRung"/>, after 56; R28 G3):
    /// <c>ix_forecast_forecaster</c> on <c>org_forecast(forecaster, at)</c> and <c>ix_mandate_event_kind</c> on
    /// <c>org_mandate_event(kind, at)</c>, the shapes a scorecard reads on every refresh. Indexes and nothing else: no row moves.</para>
    ///
    /// <para><b>58 — a position's petition to the security board</b> (<c>U-board-alive</c>, rung <see cref="BoardPetitionRung"/>, after
    /// <c>U-perf-scan</c>'s 57): <c>board_petition</c> — an active position's request that the board change the policy (the chief's
    /// included): its typed intent and hash, read strictly against the version in force, its direction, its words as a claim, and the one
    /// active seat the app woke for it (<c>routed_to</c>). A RECORD THAT APPLIES NOTHING: only a board act changes the policy. Sealed: an
    /// UPDATE, a DELETE and an insert over its key are refused by trigger. One writer, <c>BoardStore</c>.</para>
    ///
    /// <para><b>59 — a tool call's duration</b> (<c>U-door-bounds</c>, rung <see cref="ToolCallDurationRung"/>, after <c>U-board-alive</c>'s 58): the column
    /// <c>tool_call.duration_ms</c>, the app's own wall time from the call's arrival to its answer, written in each row's insert by the
    /// harness's surface and the door's verbs, and the index <c>ix_tool_call_at</c> the Work page reads the day by. NULL on every row before
    /// the rung, never backfilled; no row moves. A home that climbed it cannot be opened by a build of 58 or below without the install's backup.</para>
    ///
    /// <para><b>60 — the mandate a mandate was issued under</b> (<c>U-org-stalls</c>, rung <see cref="MandateLineRung"/>, after <c>U-door-bounds</c>'s
    /// 59): the column <c>org_mandate.under_id</c>, one its decider held when it issued it, written in the row's own insert — what lets a head's
    /// delivery cite the records its own subtree produced for that mandate and no others. NULL where nothing says, and on every mandate issued
    /// before the rung, never backfilled: a mandate is never updated.</para>
    /// </summary>
    public const int DatabaseSchemaVersion = MandateLineRung;

    /// <summary>The rung of a mandate's line, spelled once (<c>U-org-stalls</c>); a unit overtaken renumbers it here.</summary>
    public const int MandateLineRung = 60;

    /// <summary>The tool-call duration rung, spelled once (<c>U-door-bounds</c>); a unit overtaken renumbers it here.</summary>
    public const int ToolCallDurationRung = 59;

    /// <summary>The scorecard indexes' rung, spelled once (<c>U-perf-scan</c>); a unit overtaken renumbers it here.</summary>
    public const int ScorecardIndexRung = 57;

    /// <summary>The fill-scope index's rung, spelled once (<c>U-paper-closure</c>); a unit overtaken renumbers it here.</summary>
    public const int FillScopeIndexRung = 56;

    /// <summary>The board-forecast lineage rung, spelled once (<c>U-cards-2</c>); a unit overtaken renumbers it here.</summary>
    public const int BoardForecastLineageRung = 55;

    /// <summary>The artifact-lineage rung, spelled once (<c>U-lineage-check</c>); a unit overtaken renumbers it here.</summary>
    public const int ArtifactLineageRung = 53;

    /// <summary>A position's petition to the board, spelled once (<c>U-board-alive</c>); a unit overtaken renumbers it here and nowhere else.</summary>
    public const int BoardPetitionRung = 58;

    /// <summary>
    /// THE OLDEST HOME THIS BUILD OPENS (<c>U-windows-release</c>): a home stamped below this schema is REFUSED, untouched, in words
    /// naming both versions, with the owner's in-app "start fresh" beside the refusal (<see cref="OlderHome"/>). Not a rung: no row moves.
    ///
    /// <para>5 is the first schema no published release ever wrote. v0.1.0 and v0.1.1 wrote 2 and v0.1.2 wrote 4 (their tags'
    /// <c>Versioning.cs</c>), so every home a published release left on a computer is below it, and the release this build becomes
    /// does not migrate one on a guess. Homes written by unreleased builds of the building phase still climb the rungs; raising this
    /// number — to refuse those too — is a later release's decision, made here and nowhere else.</para>
    /// </summary>
    public const int OldestHomeSchema = 5;

    /// <summary>The published release that wrote a home at <paramref name="schema"/>, for the refusal's words; null at or above the floor.</summary>
    public static string? ReleaseThatWrote(int schema) => schema switch
    {
        >= OldestHomeSchema => null,
        <= 2 => "0.1.0 or 0.1.1",
        _ => "0.1.2"
    };

    /// <summary>What a launch was offered and what its vendor said, spelled once (<c>U-chief-wake-once</c>); a unit overtaken renumbers it here.</summary>
    public const int LaunchEvidenceRung = 52;

    /// <summary>A run's reused computation, spelled once (<c>U-backtest-dedupe-role</c>); a unit overtaken renumbers it here.</summary>
    public const int RunReuseRung = 54;

    /// <summary>The three-dimension envelopes' rung, spelled once (<c>U-org-verbs-e</c>); a unit overtaken renumbers it here.</summary>
    public const int EvidenceSharesRung = 50;

    /// <summary>The security board's rung, spelled once (<c>U-board-a1</c>); a unit overtaken renumbers it here.</summary>
    public const int BoardRung = 49;

    /// <summary>The board's acts' rung, spelled once (<c>U-board-b1</c>); a unit overtaken renumbers it here and nowhere else.</summary>
    public const int BoardActsRung = 51;

    /// <summary>The input-lineage rung's number, spelled once (<c>U-org-packets-b</c>); a unit overtaken renumbers it here.</summary>
    public const int InputLineageRung = 45;

    /// <summary>
    /// THE PAPER RUNNER'S REPLAY SEMANTICS (<c>U-runner-maxhold-replay</c>): what a pass that rebuilds a run from its
    /// first minute reads off each minute it replays — which readings the evaluator is handed, and so which signals it
    /// re-emits. Every pass replays a run's whole history (<c>ForwardRuns</c>), and a later pass's replay must arrive at the
    /// state the live passes had; a run whose minutes were decided under other rules does not — its replay can emit an
    /// entry the run never sent, and the stop of the entry it did send is then sized from that one.
    ///
    /// <para><b>Stamped on each run when it starts</b> (<c>strategy_deployment.replay_version</c>, rung 34), and a run
    /// whose stamp is not this number — or that has none, because a build before the rung started it — is ENDED, in words
    /// naming both, before anything is settled, replayed or sent (<c>ForwardRuns.AdvanceOneAsync</c>); nothing it recorded
    /// is rewritten. Raise it with any change to what a replayed minute hands the evaluator, the way
    /// <see cref="BridgeProtocolVersion"/> is raised with any change to what the bridge promises.</para>
    ///
    /// 1: the first stamped semantics — the maximum hold's FLAT reading on every minute whose books read long at or past
    /// the limit, live or replayed (<c>U-runner-maxhold-replay</c>). Every run from before it is unstamped.
    /// </summary>
    public const int ForwardReplay = 1;

    /// <summary>
    /// THE GRANT-POLICY REVISION EVERY LAUNCH RECORD CARRIES (<c>docs/COUNCIL.md</c>, round 4).
    ///
    /// 0 is the honest number for this build: there are no grants yet — no roles, no artifact
    /// revisions, no recipients — so every attempt runs under the same absent policy. The column
    /// exists now rather than later because a revision cannot be retrofitted onto attempts that ran
    /// before it: which policy was in force when a model request was made is one of the four things
    /// round 4 named as unrecoverable if it is not recorded at the time.
    /// </summary>
    public const int GrantPolicyVersion = 0;

    public static string App =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3)
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.0.0";

    public static bool BridgeCompatible(int bridgeReported) => bridgeReported == BridgeProtocolVersion;
}
