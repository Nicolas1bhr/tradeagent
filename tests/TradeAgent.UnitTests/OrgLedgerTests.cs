using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using TradeAgent.AgentRuntime;
using TradeAgent.Core;
using TradeAgent.Core.Data;
using TradeAgent.Core.Db;
using TradeAgent.Core.Strategy;
using TradeAgent.Gateway;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// THE ORGANISATION BECOMES APP-MINTED DATA — `U-org-ledger`.
///
/// <para><c>docs/ORGANISATION.md</c> § 3 asks for the chart as "one table with <c>parent</c> and <c>head</c>, no
/// role enum". Before this rung "role" was unconstrained TEXT on eight columns and on every launch grant, the two
/// roles were two constants in <c>CouncilRoles</c>, and nothing modelled a unit, a parent, a head, a seat or an
/// envelope. After it the database holds the root <c>org</c> (its head NULL: the owner, in-process), the divisions
/// <c>div-operations</c> and <c>div-research</c>, and two positions whose ids ARE the legacy role strings — so no
/// historical row changes meaning. Nothing reads it yet and no behaviour changes.</para>
///
/// <para><b>The assertions about the seed are raw SQL on purpose.</b> They are what a database holds after an
/// upgrade, whatever reads it later, and they compile against a build that has no store at all — which is how
/// they were watched failing before the rung existed ("no such table").</para>
/// </summary>
public class OrgLedgerTests
{
    /// <summary>
    /// THE LEDGER'S RUNG. Renumbered with the rung if <c>main</c> gains this number first: the ladder stays
    /// contiguous, and the tests below write the rung BEFORE it into <c>meta</c>.
    /// </summary>
    const int LedgerRung = 28;

    // ---- (a) the seed ------------------------------------------------------------------------------

    /// <summary>
    /// (a) AN UPGRADE SEEDS ONE ROOT, TWO DIVISIONS AND THE TWO LEGACY POSITIONS — on a fresh database, and on a
    /// file that predates the rung.
    ///
    /// <para>The second half is the one that matters to an installation: a database built at the rung below,
    /// with the ledger's tables absent and the stamp one lower, reopened by this build. It is made the way
    /// <c>PaperEligibleVerdictTests</c> makes its 22 — by raw SQL, undoing every rung above the target — because
    /// a reopen runs all of them, and a half-rolled-back database is one no installation has ever had.</para>
    /// </summary>
    [Fact]
    public void An_upgrade_seeds_one_root_two_divisions_and_the_two_legacy_positions()
    {
        using (var fresh = TestEnv.NewDb())
            AssertSeeded(fresh);

        var file = NewFile("predates");
        using (new Database(file)) { }
        StampBack(file, dropLedger: true);

        using var upgraded = new Database(file);
        AssertSeeded(upgraded);
    }

    /// <summary>
    /// WHAT THE SEED IS, row by row and column by column. Every NULL here is deliberate: a NULL envelope share,
    /// charter and seat are TODAY'S behaviour, and a NULL head on the root is the owner, whom no row names.
    /// </summary>
    static void AssertSeeded(Database db)
    {
        Assert.Equal(
            [
                "div-operations|org|division|operations|active|NULL|NULL|NULL",
                "div-research|org|division|research|active|NULL|NULL|NULL",
                "org|NULL|root|NULL|active|NULL|NULL|NULL",
            ],
            Rows(db, """
                SELECT id, parent_id, kind, head_position_id, status, envelope_share, charter_decision_id,
                       closed_at
                  FROM org_unit ORDER BY id
                """));

        // ONLY THE ROOT HAS KIND `root`, and it is the one unit with no parent.
        Assert.Equal(["org"], Rows(db, "SELECT id FROM org_unit WHERE kind='root' OR parent_id IS NULL"));

        Assert.Equal(
            [
                "operations|div-operations|agent|active|NULL|NULL|NULL|NULL|NULL",
                "research|div-research|research|active|NULL|NULL|NULL|NULL|NULL",
            ],
            Rows(db, """
                SELECT id, unit_id, home_dir, status, seat_runtime, seat_model, seat_allow_in, seat_allow_out,
                       ended_at
                  FROM org_position ORDER BY id
                """));

        // THE IDS ARE THE LEGACY ROLE STRINGS AND THE HOMES ARE THE FOLDERS THEY ALREADY HAVE — the constants
        // every store has been writing, so a row written before this rung names a position after it.
        foreach (var role in CouncilRoles.All)
            Assert.Equal([CouncilRoles.HomeDir(role)],
                Rows(db, "SELECT home_dir FROM org_position WHERE id=$id", ("$id", role)));

        // EACH DIVISION'S HEAD IS A POSITION OF THAT DIVISION.
        Assert.Equal(["div-operations|operations", "div-research|research"], Rows(db, """
            SELECT u.id, p.id FROM org_unit u JOIN org_position p ON p.id = u.head_position_id AND p.unit_id = u.id
             ORDER BY u.id
            """));

        // ONE EVENT PER SEED, decided by the app, its detail composed by the app from ids and fixed words.
        Assert.Equal(
            [
                "org|NULL|seeded|app|unit=org kind=root parent=none head=owner",
                "div-operations|NULL|seeded|app|unit=div-operations kind=division parent=org head=operations",
                "div-research|NULL|seeded|app|unit=div-research kind=division parent=org head=research",
                "div-operations|operations|seeded|app|position=operations unit=div-operations home=agent",
                "div-research|research|seeded|app|position=research unit=div-research home=research",
            ],
            Rows(db, "SELECT unit_id, position_id, kind, decider, detail FROM org_event ORDER BY id"));

        // AND EVERY ROW SAYS WHEN — the instant of the upgrade, in the spelling every other ledger here uses.
        foreach (var at in Rows(db, """
                     SELECT created_at FROM org_unit UNION ALL SELECT created_at FROM org_position
                     UNION ALL SELECT at FROM org_event
                     """))
            Assert.True(DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out _),
                $"'{at}' is not a time");
    }

    // ---- (b) every role value is a position or an app principal ------------------------------------------

    /// <summary>
    /// (b) EVERY ROLE VALUE TODAY'S STORES WRITE IS A POSITION OR AN APP PRINCIPAL — which is what lets the seed
    /// change the meaning of no historical row.
    ///
    /// <para><b>The columns</b> are the eight that hold a role — <c>ai_attempt</c>, <c>mission_event</c>,
    /// <c>publication</c>, <c>delivery.recipient</c>, <c>strategy_version</c>, <c>strategy_run</c>,
    /// <c>tool_call</c>, <c>boundary_submission</c> — and the recipient list a publication carries, which spells the
    /// same roles joined by commas. The schema is asked for every column so named, so one more cannot arrive
    /// without being classified here.</para>
    ///
    /// <para><b>The values</b> are what the product hands those stores, written through the stores themselves: the
    /// roles the app launches and grants (<c>CouncilRoles.All</c> — no launch grant is issued for anything else)
    /// through every one of them, the referee's holdout run and verdict note (<c>Referee.RunRole</c>), and the
    /// paper allocator's note (<c>TradingGateway.PaperAllocatorRole</c>). Each distinct non-NULL value must be a
    /// seeded position or an app principal, and never both.</para>
    /// </summary>
    [Fact]
    public void Every_role_value_today_s_stores_write_is_a_position_or_an_app_principal()
    {
        using var db = TestEnv.NewDb();
        var at = new DateTimeOffset(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);
        var publications = new PublicationStore(db);
        var strategies = new StrategyStore(db);
        var (datasetId, datasetSha) = Dataset(db, at);
        var boundaries = new CouncilBoundaries(db);
        Assert.True(boundaries.Open(BoundaryKind.Promotion, "v-org", 1, BoundaryDisposition.Hold, "{}", at).Fresh);

        foreach (var role in CouncilRoles.All)
        {
            var recipients = string.Join(",", CouncilRelay.RecipientsOf(role));
            new AiAttemptStore(db).Begin(new AiAttempt { Id = $"attempt-{role}", StartedAt = at, Role = role });
            new MissionEventStore(db).Raise($"{MissionEventKind.Self}:{role}", MissionEventKind.Self, at, role: role);
            new ToolCallStore(db).Record(new ToolCallRow
            {
                At = at, Attempt = $"attempt-{role}", Role = role, Tool = "read", Served = true
            });
            strategies.RecordVersion(new StrategyVersionRow(
                $"version-{role}", "source", "canonical", "manifest", StrategyStore.InterpreterBuild,
                ParseVerdict.Accepted, 0, at, role, $"attempt-{role}"));
            Run(strategies, $"run-{role}", $"version-{role}", datasetId, datasetSha, role, at);

            // A report or a brief to the other director: the publication, its delivery and the wake it buys.
            Publish(publications, role, role == CouncilRoles.Research ? PublicationKind.Report : PublicationKind.Brief,
                recipients, at);

            // And a sealed assessment at the open boundary.
            var assessment = $"{BoundaryDeclaration.RecommendationPrefix} {BoundaryDisposition.Hold}\n"
                             + $"{BoundaryDeclaration.BaselinePrefix} {PromotionState.Unjudged}\n{role} assesses";
            var sealedOne = boundaries.Assess(new Publication
            {
                Id = Publication.IdOf(role, PublicationKind.Assessment, assessment), Role = role,
                Kind = PublicationKind.Assessment, Recipients = recipients, CreatedAt = at, Content = assessment
            }, at);
            Assert.True(sealedOne.Ok, sealedOne.Why);
        }

        // THE APP'S OWN PRINCIPALS, where the product writes them.
        Run(strategies, "run-holdout", $"version-{CouncilRoles.Research}", datasetId, datasetSha, Referee.RunRole, at);
        Publish(publications, Referee.RunRole, PublicationKind.Verdict, CouncilRoles.Research, at);
        Publish(publications, TradingGateway.PaperAllocatorRole, PublicationKind.Note, CouncilRoles.Research, at);

        var columns = Rows(db, """
            SELECT m.name || '.' || p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p
             WHERE m.type = 'table' AND p.name IN ('role', 'recipient', 'recipients') ORDER BY 1
            """);
        Assert.Equal(
            [
                "ai_attempt.role", "boundary_submission.role", "delivery.recipient", "mission_event.role",
                "publication.recipients", "publication.role", "strategy_run.role", "strategy_version.role",
                "tool_call.role",
            ],
            columns);

        var values = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var column in columns)
        {
            var (table, name) = (column[..column.IndexOf('.')], column[(column.IndexOf('.') + 1)..]);
            var held = Rows(db, $"SELECT DISTINCT {name} FROM {table} WHERE {name} IS NOT NULL");
            Assert.True(held.Count > 0, $"{column} holds no role here, so this test would say nothing about it");
            foreach (var value in held)
                values.UnionWith(name == "recipients" ? value.Split(',') : [value]);
        }
        Assert.Equal(["allocator", "operations", "referee", "research"], values.ToArray());

        var org = new OrgStore(db);
        foreach (var value in values)
        {
            var position = org.Position(value);
            Assert.True((position is not null) ^ OrgStore.IsAppPrincipal(value),
                $"'{value}' must be exactly one of a seeded position and an app principal");
            if (position is null) continue;
            Assert.Equal(OrgPositionStatus.Active, position.Status);
            Assert.Equal(value, org.UnitOf(value)?.HeadPositionId);
        }

        // ONE SPELLING PER PRINCIPAL: the referee's and the gateway's own constants are the names the store knows,
        // and the reserved one is no position either.
        Assert.Equal(Referee.RunRole, AppPrincipals.Referee);
        Assert.Equal(TradingGateway.PaperAllocatorRole, AppPrincipals.Allocator);
        Assert.True(OrgStore.IsAppPrincipal(AppPrincipals.Perception));
        Assert.Null(org.Position(AppPrincipals.Perception));
    }

    // ---- (c) a rung that runs twice --------------------------------------------------------------------

    /// <summary>
    /// (c) RERUNNING THE LEDGER RUNG SEEDS NOTHING TWICE.
    ///
    /// <para><b>Why the rung can run twice at all.</b> <c>Migrate</c> reads the stamp once and every rung is
    /// <c>if (have &lt; N)</c>, so a second open never re-runs a rung that finished. But the rungs run in
    /// autocommit and the stamp is each rung's LAST statement, so a crash between the seed and the stamp opens
    /// next time at the rung below with the seed already written — and runs it again. That is the state made
    /// here, twice: once with the whole seed in place, once with the crash part-way through it (the last
    /// position and its event never written).</para>
    ///
    /// <para><b>The mutant this exists to catch</b> is the seed events inserted without their
    /// <c>WHERE NOT EXISTS</c>: <c>org_event</c>'s key is a counter, so no conflict clause can refuse a second
    /// copy, and every crash would add five more.</para>
    /// </summary>
    [Fact]
    public void Rerunning_the_ledger_rung_seeds_nothing_twice()
    {
        var file = NewFile("rerun");
        using (new Database(file)) { }

        // THE WHOLE SEED IN PLACE, THE STAMP ONE LOWER.
        StampBack(file, dropLedger: false);
        using (var db = new Database(file))
        {
            AssertOneOfEach(db);
            Assert.Equal(Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture), Stamp(db));
        }

        // AND A CRASH PART-WAY THROUGH IT: the last position and its seed event were never written.
        using (var raw = Raw(file))
        {
            using var c = raw.CreateCommand();
            c.CommandText = $"""
                DELETE FROM org_event WHERE position_id='research';
                DELETE FROM org_position WHERE id='research';
                DROP TABLE instrument_check;
                ALTER TABLE dataset DROP COLUMN licence_class;
                ALTER TABLE dataset DROP COLUMN terms_url;
                ALTER TABLE dataset DROP COLUMN terms_version;
                ALTER TABLE dataset DROP COLUMN terms_read_on;
                DROP TABLE data_licence;
                UPDATE meta SET value='{LedgerRung - 1}' WHERE key='schema_version';
                """;
            c.ExecuteNonQuery();
        }

        using var reopened = new Database(file);
        AssertOneOfEach(reopened);
        Assert.Equal(Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture), Stamp(reopened));
    }

    /// <summary>Three units, two positions, and exactly one seed event for each of the five.</summary>
    static void AssertOneOfEach(Database db)
    {
        Assert.Equal(["div-operations", "div-research", "org"], Rows(db, "SELECT id FROM org_unit ORDER BY id"));
        Assert.Equal(["operations", "research"], Rows(db, "SELECT id FROM org_position ORDER BY id"));

        Assert.Equal(["div-operations|1", "div-research|1", "org|1"], Rows(db, """
            SELECT unit_id, COUNT(*) FROM org_event
             WHERE kind='seeded' AND position_id IS NULL GROUP BY unit_id ORDER BY unit_id
            """));
        Assert.Equal(["operations|1", "research|1"], Rows(db, """
            SELECT position_id, COUNT(*) FROM org_event
             WHERE kind='seeded' AND position_id IS NOT NULL GROUP BY position_id ORDER BY position_id
            """));
        Assert.Equal(["5"], Rows(db, "SELECT COUNT(*) FROM org_event"));
    }

    // ---- (d) no op writes it -------------------------------------------------------------------------

    /// <summary>
    /// (d) NO PIPE OP WRITES AN ORG TABLE — a GUARD, green before this unit as after it, in the shape of
    /// <c>RefereeVerdictTests.No_pipe_op_asks_for_a_verdict_or_writes_a_promotion</c>: the whole agent-facing
    /// vocabulary is asked by name, so an op added later has to be justified here rather than pass quietly.
    ///
    /// <para><b>Three layers, because a name is the weakest of them.</b> No op and no <c>trade</c> verb names the
    /// organisation, and no op takes an argument that would address a unit, a head or a seat. <c>OrgStore</c>'s
    /// public surface is its reads: no writer, yet — <c>FundingLine</c> and <c>FundingChain</c> (<c>U-org-envelopes</c>) are two more, the chain a
    /// launch is charged to and its envelopes, and <c>Unfundable</c> is a pure check, the split that cannot fund its seat; <c>Roster</c> (<c>U-org-wakes</c>) is the scheduler's read of every active position. And no source file but the rung writes an org table at
    /// all, so no handler can do it with raw SQL either. <c>U-org-verbs</c>, which adds the writers and a READ op,
    /// is where each layer is revisited, out loud.</para>
    /// </summary>
    [Fact]
    public void No_pipe_op_writes_an_org_table()
    {
        string[] chart = ["org", "unit", "chart", "hire", "seat", "division", "team", "headship", "envelope"];
        // REVISITED, OUT LOUD, BY U-org-verbs-a (declared): ONE op names the organisation — `org-show`, `trade org show`, the READ
        // of the caller's own place on the chart. It takes no argument (so none can address a unit, a head or a seat), is not
        // mutating, and writes nothing (it is a reader of OrgStore's reads only, below). Every other op keeps the whole check.
        // REVISITED, OUT LOUD, BY U-verbs-a-followups (declared): org-show takes ONE argument, 'before' — the continuation an answer
        // handed back, a mandate id of the caller's own (any other is refused) — so it still addresses no unit, head, seat or position.
        var show = Assert.Single(GatewaySchema.Ops(), o => o.Op == Ops.OrgShow);
        Assert.Equal(["before"], show.Args.Select(a => a.Name));
        Assert.False(show.Mutating);
        Assert.Equal("trade org show [--before M]", show.Cli);
        // REVISITED, OUT LOUD, BY U-org-verbs-c (declared): TWO ops WRITE the chart — `org-charter` and `org-hire`, `trade org charter`
        // and `trade org hire`, behind OrgVerbCaller and OrgStore's own checks (the rights matrix, the bounds, the throttle, the earning
        // test). Neither is mutating, and each takes EXACTLY the arguments pinned here: none names a seat, a head's id, a parent, a
        // share of anything but the new unit's own AI share, or a position — the parent is the caller's own unit, the head is vacant or
        // the new position, the id is minted, and the position is dormant. Every other op keeps the whole check below.
        var structural = new Dictionary<string, (string Cli, string[] Args)>
        {
            // REVISITED, OUT LOUD, BY U-org-verbs-e (declared): a charter also takes the new unit's own trial and verdict shares, and
            // `org-tilt` (`trade org tilt`) re-splits ONE currency of a child unit's share — a unit whose parent the caller heads — behind
            // OrgVerbCaller and OrgStore.Tilt's checks. Neither names a seat, a head, a parent or a position.
            [Ops.OrgCharter] = ("trade org charter", ["kind", "ai_share", "rationale", "forecasts", "refs", "options", "collapse_by", "trial_share", "verdict_share"]),
            [Ops.OrgHire] = ("trade org hire", ["unit", "rationale", "forecasts", "head", "runs_on", "refs", "options"]),
            // REVISITED, OUT LOUD, BY U-org-verbs-d (declared): THREE more ops write the chart — `org-retire`, `org-close`, `org-merge`,
            // behind OrgVerbCaller and OrgStore's own checks (the rights matrix, the fourteen-day life, the weekly throttle). None is
            // mutating; each names only its target — a position to retire, a unit to close, a unit and its sibling — never a seat, a
            // head's id, a parent or a share; none reaches the owner's veto or activation.
            [Ops.OrgRetire] = ("trade org retire", ["position", "rationale", "forecasts", "refs", "options"]),
            [Ops.OrgClose] = ("trade org close", ["unit", "rationale", "forecasts", "refs", "options"]),
            [Ops.OrgMerge] = ("trade org merge", ["unit", "into", "rationale", "forecasts", "refs", "options"]),
            [Ops.OrgTilt] = ("trade org tilt", ["unit", "currency", "share", "rationale", "forecasts", "refs", "options"]),
            // REVISITED, OUT LOUD, BY U-org-scorecards-b (declared): `org-review-answer` (`trade org review-answer`) writes a reviewer's
            // `review-answer` record — a decision, its forecasts and its ledger entry — and closes the review's wake, behind OrgVerbCaller
            // and OrgStore.AnswerReview's checks. It writes nothing of the chart, and names only the review event.
            [Ops.OrgReviewAnswer] = ("trade org review-answer", ["event", "choice", "rationale", "forecasts", "refs", "options"]),
            // REVISITED, OUT LOUD, BY U-org-autonomy item 1 (R25 D5, declared): `org-wake` (`trade org wake`) writes ONE `self` wake for the
            // caller itself — never the chart — behind OrgVerbCaller and OrgStore.RequestWake's checks (the board's floor and ceiling for
            // its level, one pending, the AI day). It names only the delay: never a unit, a head, a seat, a position or another role.
            [Ops.OrgWake] = ("trade org wake", ["after_minutes"])
        };
        foreach (var (name, (cli, args)) in structural)
        {
            var op = Assert.Single(GatewaySchema.Ops(), o => o.Op == name);
            Assert.False(op.Mutating);
            Assert.StartsWith(cli + " ", op.Cli, StringComparison.Ordinal);
            Assert.Equal(args, op.Args.Select(a => a.Name));
            Assert.DoesNotContain(name, Ops.Mutating);
        }
        foreach (var op in GatewaySchema.Ops().Where(o => o.Op != Ops.OrgShow && !structural.ContainsKey(o.Op)))
        {
            foreach (var word in chart)
            {
                Assert.DoesNotContain(word, op.Op, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(word, op.Cli, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var arg in op.Args)
                foreach (var word in chart.Concat(["head", "parent", "charter", "position", "share"]))
                    Assert.DoesNotContain(word, arg.Name, StringComparison.OrdinalIgnoreCase);
        }

        // REVISITED, OUT LOUD, BY U-org-assignments-a (declared): OrgStore gains the MANDATE's writers and readers — Assign, Cancel,
        // Decline, Deliver, Accept, Reject, LaunchRefused and Sweep write org_mandate, org_mandate_event, org_delivery and org_check
        // (rung 40), each behind the broker's caller gate (OrgVerbCaller) and the store's own chart checks. NONE writes the chart:
        // org_unit, org_position and org_event stay the rung's alone (the source scan below is unchanged), and no op name or
        // argument names a unit, a head, a seat or an envelope (the vocabulary check above is unchanged).
        string[] mandate = ["Accept", "Assign", "AssignRefusal", "Cancel", "Checks", "Decline", "Deliver", "Deliveries", "DeliveriesToJudge",
            "Delivery", "EscalationsFor", "ExpiredUnread", "IsOpen", "LaunchRefused", "Mandate", "MandateEvents", "MandateStatus", "MandatesOf",
            "MandatesOwedBy", "Manifest", "MintMandate", "Reject", "SpendOf", "SubtreeOf", "Sweep"];
        // REVISITED, OUT LOUD, BY U-org-decisions (O5b, rung 41): the decision records' writers and readers — Decide writes
        // org_decision (and its rationale through the ledger's internal writer), each behind OrgVerbCaller and the store's own checks.
        // None writes the chart.
        mandate = [.. mandate, "Decide", "Decision", "DecisionsOf", "Escalation", "EscalationsOf", "Forecast", "ForecastsOn", "LateralsOf",
            "OpenForecasts", "RaiseEscalation", "Resolution", "SendLateral"];
        // REVISITED, OUT LOUD, BY U-org-seats: SetSeat, the owner's IN-PROCESS seat writer (ORCHESTRATION § 2.1 "a seat moves only by an
        // app rule or the owner") — it writes a position's four seat columns and one org_event `seated` decided by the owner, so
        // OrgStore.Seats.cs joins the rung as a writer of org_position and org_event below. No op, verb or argument names a seat (the
        // vocabulary check above is unchanged), and OrgSeatsTests.No_pipe_op_door_verb_or_trade_verb_writes_a_seat holds that nothing
        // but this method writes a seat column and nothing calls it from the pipe or the door.
        mandate = [.. mandate, "SetSeat"];
        // REVISITED, OUT LOUD, BY U-org-packets-b (rung 45): five READS a position's packet is built from — the notes to it no
        // committed launch of it was shown, its own forecasts due and resolutions unshown, its open escalations by direction, a
        // decider's deliveries to judge. None writes anything; what a packet showed is written by AiAttemptStore, never OrgStore.
        mandate = [.. mandate, "DeliveriesToJudgeOf", "EscalationsOpen", "ForecastsDue", "LateralsUnshown", "ResolutionsUnshown"];
        // REVISITED, OUT LOUD, BY U-org-verbs-a: Rescope writes org_mandate and org_mandate_event (a successor and two events, the
        // decider's, behind OrgVerbCaller and the store's own decider check), Propose writes org_mandate_event (the holder's claim);
        // PredecessorOf, SuccessorOf and ProposalsUnread are reads. None writes the chart.
        mandate = [.. mandate, "PredecessorOf", "ProposalsUnread", "Propose", "Rescope", "SuccessorOf"];
        // REVISITED, OUT LOUD, BY U-org-stalls: OpenMandatesHeld — a READ: the open mandates a position holds, by id, where OpenMandatesHeldBy
        // (U-kit-reach) counts them. An assignment's answer names them when nothing says which one it is part of. It writes nothing.
        mandate = [.. mandate, "OpenMandatesHeld"];
        // AND, BY U-org-stalls: HolderHeld and HolderRuns write org_mandate_event (an annotation, never a status: the host could not start a mandate's
        // holder, and it ran again) and the decider's wake; the app's loop alone calls them, through the host. HolderNewsUnshown is the packet's read of
        // them. None writes the chart, and no op, door verb or argument reaches any.
        mandate = [.. mandate, "HolderHeld", "HolderNewsUnshown", "HolderRuns"];
        // REVISITED, OUT LOUD, BY U-org-surface-a: five READS the organisation-first pages are built from (OrgStore.Surface.cs) — a position's
        // recorded seat assurance, every open mandate, every delivery waiting, the decisions since a time and the escalations addressed to the
        // owner. Each is one SELECT across the chart; none writes anything, and no op, verb or argument reaches them (the pages only read).
        mandate = [.. mandate, "DecisionsSince", "DeliveriesAwaiting", "EscalationsToOwner", "MandatesOpen", "SeatAssuranceOf"];
        // REVISITED, OUT LOUD, BY U-org-verbs-b: three READS of the fence — FencedSince (whether a launch is fenced, and by what),
        // FencedBy (the launches a mandate's cancellation or re-scope fenced, for mandate-show) and NeverFenced (the legacy pair's
        // exemption, a pure check). None writes anything: a mandate-level fence IS its cancelled or rescoped event, which Cancel and
        // Rescope already write, and the position-wide `fenced` org_event has no writer until O6 parts c–d (the source scan below
        // is unchanged).
        mandate = [.. mandate, "FencedBy", "FencedSince", "NeverFenced"];

        // REVISITED, OUT LOUD, BY U-org-verbs-c: Charter — the FIRST verb that writes the chart. It writes org_unit (one row: a unit
        // under the caller's own, head vacant) and org_event (one `chartered` event), with its mandatory `charter` decision, forecasts
        // and ledger entry, in one write — behind OrgVerbCaller and the store's own checks: the rights matrix (OrgRights), the
        // bounds, the weekly throttle and the earning test. OrgStore.Verbs.cs joins the writers of org_unit and org_event below. It
        // writes no seat, activates nothing, and reaches neither `operations` nor its division (the matrix answers a board act).
        mandate = [.. mandate, "Charter"];
        // REVISITED, OUT LOUD, BY U-org-verbs-c: Hire — writes org_position (one row, DORMANT, no seat column named), and for an
        // appointment org_unit's head_position_id where it is vacant, and org_event (one `hired` event), with its mandatory `hire`
        // decision, forecasts and ledger entry, in one write, behind OrgVerbCaller and the same checks as Charter. It activates
        // nothing (dormant), seats nothing, and reaches neither `operations` nor its division (a board act).
        mandate = [.. mandate, "Hire"];
        // REVISITED, OUT LOUD, BY U-board-a1: IsOffChart — a pure check, an app principal or a seat of the security board, which the
        // chart's refusal sites ask (R24 § 4.1: the board is outside the chart). It reads nothing and writes nothing.
        mandate = [.. mandate, "IsOffChart"];
        // REVISITED, OUT LOUD, BY U-org-verbs-d: Retire, Close and Merge — the restructuring verbs. Each writes org_position (a
        // position ended; a merged unit's positions moved to its sibling), org_unit (a head left vacant, a unit closed, a merged unit's
        // open children re-parented) and org_event (its own event and a `fenced` event per position it touches), with its mandatory
        // decision, forecasts and ledger entry, and cancels every open mandate inside what ends (OrgStore.Restructure, internal) — in
        // one write, behind OrgVerbCaller and the store's own checks: the rights matrix (nothing about `operations`, `research`, a
        // division head or the chief), the fourteen-day life, the weekly throttle. OrgStore.Restructure.cs joins the writers below. None
        // writes ai_attempt or ai_attempt_funding: a past charge never moves.
        mandate = [.. mandate, "Close", "Merge", "Retire"];
        // REVISITED, OUT LOUD, BY U-org-verbs-d: Veto and Activate — the OWNER's in-process writers (AUTH-001). Veto undoes one
        // structural event (org_unit, org_position, org_event; decider of record `owner`), Activate turns a dormant position active
        // while no board seat is (org_position, org_event). No op, door verb or trade verb reaches either:
        // OrgStructureTests.No_pipe_op_or_door_verb_reaches_veto_or_activation holds that.
        mandate = [.. mandate, "Activate", "Veto"];
        // REVISITED, OUT LOUD, BY U-org-verbs-d item 5: UnconfinedSeatsActive — the owner's unconfined-seat ceiling's one read of the
        // chart (the active positions on counted seats). A read; it writes nothing.
        mandate = [.. mandate, "UnconfinedSeatsActive"];
        // REVISITED, OUT LOUD, BY U-org-verbs-e: Tilt — writes ONE column of one org_unit row (its envelope_share, trial_share or
        // verdict_share: the currency's, an app constant) and org_event (one `tilted` event), with its mandatory `envelope-tilt` decision,
        // forecasts and ledger entry, in one write, behind OrgVerbCaller and the store's own checks: the rights matrix (only the parent's
        // head; the root and `operations`' division a board act), twenty points a week, the siblings' whole, the seat's turn, a campaign's
        // one trial or verdict. OrgStore.Tilt.cs joins the writers of org_unit and org_event below. It raises no parent's envelope and
        // re-splits nothing under the organisation itself (the board's split, R24 § 4.1).
        mandate = [.. mandate, "Tilt"];
        // REVISITED, OUT LOUD, BY U-org-chief: Chief — the root's head now, a READ. The chart writer of the chief (SeatChief) is internal:
        // it writes org_position (the sitting chief ended, a new one minted DORMANT under the root with its seat columns), org_unit (the
        // root's head) and org_event (one chief-appointed, -replaced or -vacated event decided by the owner or the board, and the fences of
        // the restructuring it runs), called only by the owner's in-process route and the board's confirmed act
        // (OrgChiefTests.No_op_or_verb_reaches_the_chiefs_appointment). OrgStore.Chief.cs joins the writers below.
        // AppointChief, ReplaceChief and VacateChief are the OWNER's in-process route to it (AUTH-001): the first two only while no board
        // seat is active, the removal at any time.
        mandate = [.. mandate, "AppointChief", "Chief", "ReplaceChief", "VacateChief"];
        // REVISITED, OUT LOUD, BY U-org-scorecards-b: ReviewSweep — the app's cut-rule sweep, on the organisation's tick after the
        // resolver. It writes org_event (one `review` event, decided by the app, its detail the app's) through the verbs' own Event
        // helper and one `cut-review` wake per rule, subject and period, in one write — and nothing else: no org_unit, no org_position,
        // no share, status or seat (OrgReviewTests.A_review_event_changes_no_share_status_or_seat holds that). No op or verb reaches it.
        mandate = [.. mandate, "ReviewSweep"];
        // REVISITED, OUT LOUD, BY U-org-scorecards-b: AnswerReview — the reviewer's answer to a review: its mandatory `review-answer`
        // decision (the review event its first ref), forecasts and ledger entry, and its untaken `cut-review` wakes closed answered, in one
        // write. It writes no org_unit, org_position or org_event: the answer is a record, and moves no share, status or seat.
        mandate = [.. mandate, "AnswerReview"];
        // REVISITED, OUT LOUD, BY U-org-surface-b: Vetoable — a READ for the owner's "For you" page: the structural events his veto
        // would accept now, asked of the same one check Veto throws on (OrgStore.Vetoable.cs, which writes nothing). No op, door verb
        // or trade verb names it (OwnerInboxTests.No_op_or_verb_reaches_the_owners_inbox_presses).
        mandate = [.. mandate, "Vetoable"];
        // REVISITED, OUT LOUD, BY U-org-autonomy item 1: RequestWake — a position's request for its own next wake (R25 D5). It writes one
        // `self` mission_event for the caller and nothing of the chart (OrgStore.Autonomy.cs writes no org table: the source scan below is
        // unchanged), behind OrgVerbCaller and the board's floor and ceiling, one pending, the AI day (OrgAutonomyTests).
        mandate = [.. mandate, "RequestWake"];
        // REVISITED, OUT LOUD, BY U-chief-wake-once: WakeChiefOnce — the owner's in-process wake of an active chief (AUTH-001), press two of
        // two: one org_event (`woken-once`, decided by the owner) through the verbs' own Event helper and one `owner-wake` for the chief,
        // in one write, and nothing else — no org_unit, no org_position, no ceiling, no board value. PreviewChiefWake is its press one,
        // a READ, and ChiefWakeAfter a pure sentence. No op, verb or board act reaches any of them
        // (OrgChiefTests.No_op_or_verb_reaches_the_wake_once_press); OrgStore.ChiefWake.cs holds no SQL of its own.
        mandate = [.. mandate, "ChiefWakeAfter", "PreviewChiefWake", "WakeChiefOnce"];
        // REVISITED, OUT LOUD, BY U-org-autonomy item 4: ActiveChief — a READ, the root's head while its position is active, which the owner's
        // words and his material are routed by (MissionEventStore.OwnerRecipient). It writes nothing.
        mandate = [.. mandate, "ActiveChief"];
        // REVISITED, OUT LOUD, BY U-seat-models (R25 D8): ChooseSeatModel — the OWNER's in-process switch of a position's model among the
        // verified catalog's (AUTH-001), only while no board seat is active. It writes the four seat columns of one org_position row and one
        // `seated` org_event decided by the owner, through OrgStore.Seats.cs's own WriteSeat — no new writer file, no org_unit — refusing a
        // model outside the catalog, the legacy pair, an ended position and a seat written in part. No op, door verb or trade verb reaches
        // it (OrgSeatsTests.The_owner_switches_a_positions_model_among_the_catalogs_only_while_no_board_seat_is_active).
        mandate = [.. mandate, "ChooseSeatModel"];
        // REVISITED, OUT LOUD, BY U-wake-fairness (R28 W4): OwnWakeDue — when a position's own wake file may wake it. A read, called by the app's
        // loop after a turn; it writes nothing, and no op, door verb or trade verb reaches it.
        mandate = [.. mandate, "OwnWakeDue"];
        // REVISITED, OUT LOUD, BY U-turn-bounds-2: WakeFinished — whether a launch recorded the act a wake asked for. A read of append-only rows, called by the
        // app's loop inside a turn's commit; it writes nothing, and no op, door verb or trade verb reaches it.
        mandate = [.. mandate, "WakeFinished"];
        // REVISITED, OUT LOUD, BY U-chief-moves (R30 D21): ChiefFloor and ChiefFloorEvery — the interval the loop wakes the chief at while nothing moves. Reads,
        // called by the app's host alone, the one write being the loop's own ceiling; no op, verb or board act reaches them.
        mandate = [.. mandate, "ChiefFloor", "ChiefFloorEvery"];
        // REVISITED, OUT LOUD, BY U-door-bounds: SlowCallsSince — the Work page's read of the last day's slow tool calls, the app's own measure
        // (ToolCallStore.SlowSince's one query). A read of tool_call, no org table; no op, door verb or trade verb reaches it.
        mandate = [.. mandate, "SlowCallsSince"];
        // REVISITED, OUT LOUD, BY U-own-ideas: OwnIdeaEvery and WorksOnItsOwn — whether an executor holds no open mandate, and how often the loop then wakes it for an
        // idea of its own. Reads (OrgStore.OwnIdeas.cs holds no INSERT, UPDATE or DELETE), called by the app's host and the objectives; no op reaches them.
        // AND BY U-model-roster: org-hire may now name the model of the position it hires, among those the host offers (`runs_on`). The writer is Hire, already
        // here, through OrgStore.Seats.cs's own WriteSeat; a standing position's seat still has no op, door verb or trade verb (SetSeat, ChooseSeatModel).
        mandate = [.. mandate, "OwnIdeaEvery", "WorksOnItsOwn"];
        // REVISITED, OUT LOUD, BY U-head-staffs (D13-hire): UnstaffedUnder and UnmandatedUnder — a head's units under its own that stand empty, and
        // their active heads holding no mandate from it (RoleObjectives v5) — and Children, PositionsNotEnded and CollapseBy, org-show's `below`.
        // Reads of the chart and the mandate ledger (OrgStore.Staffing.cs holds no INSERT, UPDATE or DELETE); no op, door verb or trade verb
        // writes through them.
        mandate = [.. mandate, "Children", "CollapseBy", "PositionsNotEnded", "UnmandatedUnder", "UnstaffedUnder"];
        // REVISITED, OUT LOUD, BY U-kit-reach: IdleExecutors — the executors a head answers for that hold no open mandate (RoleObjectives v6) —
        // PositionsIn, org-show's `who`, and OpenMandatesHeldBy, the count both read. Reads of the chart and the mandate ledger, in the same file.
        mandate = [.. mandate, "IdleExecutors", "OpenMandatesHeldBy", "PositionsIn"];
        // REVISITED, OUT LOUD, BY U-kit-reach: ActivateWaiting — the app's second question to the activation gate, about a hire it did not admit when
        // the hire was written. It writes what Hire's own activation writes: one org_position's status, dormant to active, and one `activated` org_event
        // decided by the head that hired it, with the same two wakes, in one write — and only where the gate, asked through the same one method
        // `org-hire` asks (TradingGateway.SelfActivationRefusal), now answers yes. WaitingHires is its read. Called by the app's once-a-tick sweep alone
        // (TradingGateway.ActivateWaitingHires); no op, door verb or trade verb reaches either, which the scan below holds, and nothing the owner's
        // veto left dormant is ever listed (OrgAutonomyTests). OrgStore.WaitingHires.cs joins the writers of org_position below.
        mandate = [.. mandate, "ActivateWaiting", "WaitingHires"];
        Assert.Equal(
            // ActivePositionsBeyondLegacy: the activation gate's one read (U-thinking-seats-a) — a read, not a writer.
            [.. new[] { "ActivePositionsBeyondLegacy", "Ancestors", "FundingChain", "FundingLine", "IsAppPrincipal", "Position", "Positions", "Roster", "Standing", "Subtree", "Unfundable", "UnitOf", "Units" }
                .Concat(mandate).Order(StringComparer.Ordinal)],
            typeof(OrgStore)
                .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(m => m.Name).Order(StringComparer.Ordinal).ToArray());

        var root = RepoRoot();
        var writes = new Regex(
            @"\b(INSERT\s+(OR\s+\w+\s+)?INTO|REPLACE\s+INTO|UPDATE|DELETE\s+FROM|DROP\s+TABLE|ALTER\s+TABLE)\s+org_(unit|position|event)\b",
            RegexOptions.IgnoreCase);
        Assert.Equal(
            ["src/TradeAgent.Core/Db/Database.cs", "src/TradeAgent.Core/Db/OrgStore.Chief.cs", "src/TradeAgent.Core/Db/OrgStore.Restructure.cs", "src/TradeAgent.Core/Db/OrgStore.Seats.cs",
             "src/TradeAgent.Core/Db/OrgStore.Tilt.cs", "src/TradeAgent.Core/Db/OrgStore.Verbs.cs", "src/TradeAgent.Core/Db/OrgStore.WaitingHires.cs"],
            Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => writes.IsMatch(File.ReadAllText(f)))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal).ToArray());

        // THE SECOND QUESTION IS THE APP'S ALONE (U-kit-reach): asked by the host's sweep, answered in the gateway, written by the store — and named in no
        // file that serves a pipe op, a door verb or a trade verb.
        Assert.Equal(
            ["src/TradeAgent.App/AppHost.cs", "src/TradeAgent.Core/Db/OrgStore.Verbs.cs", "src/TradeAgent.Core/Db/OrgStore.WaitingHires.cs",
             "src/TradeAgent.Core/Db/PositionActivation.cs", "src/TradeAgent.Gateway/TradingGateway.Hires.cs"],
            Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => Regex.IsMatch(File.ReadAllText(f), @"\b(ActivateWaiting|ActivateWaitingHires|WaitingHires)\b"))
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Order(StringComparer.Ordinal).ToArray());
    }

    // ---- (e) the rung ------------------------------------------------------------------------------

    /// <summary>
    /// (e) THE ORGANISATION LEDGER ARRIVES AT ITS RUNG. A FLOOR and not the build's number, for the reason
    /// <c>BacktestLedgerTests</c> gives: pinning the exact figure makes every later additive rung fail here for
    /// no reason of its own. The stamp on disk is still required to equal what this build writes, so an upgrade
    /// that did not run is still caught.
    /// </summary>
    [Fact]
    public void The_organisation_ledger_arrives_at_its_rung()
    {
        using var db = TestEnv.NewDb();

        Assert.True(Versions.DatabaseSchemaVersion >= LedgerRung,
            $"the organisation ledger needs schema {LedgerRung} or later; this build says "
            + Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture));
        Assert.Equal(Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture), Stamp(db));

        foreach (var table in new[] { "org_unit", "org_position", "org_event" })
            Assert.Equal(["1"], Rows(db, "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$n",
                ("$n", table)));
    }

    /// <summary>The charter rung's number (<c>U-org-verbs-c</c>), spelled once here as in the schema.</summary>
    const int CharterRung = 48;

    /// <summary>
    /// THE CHARTER RUNG (<c>U-org-verbs-c</c>): a fresh home's <c>org_unit</c> carries <c>charter_decision_id</c>, a foreign key to
    /// <c>org_decision</c>, and no <c>charter_publication_id</c> — and the rung re-runs cleanly after a crash before its stamp: with the
    /// old column dropped and the new one not yet added, and with everything made but the stamp, the next open arrives at the same
    /// columns, a unit's charter as it was. A home stamped before the rung, the old column still there, loses it and gains the new one.
    /// </summary>
    [Fact]
    public void The_charter_rung_replaces_the_publication_column_and_reruns_after_a_crash_before_its_stamp()
    {
        Assert.True(Versions.DatabaseSchemaVersion >= CharterRung, $"the column arrives at rung {CharterRung}; this build says {Versions.DatabaseSchemaVersion}");
        var file = NewFile("charter-rung");
        using (var db = new Database(file)) Assert.Equal(["charter_decision_id"], CharterColumns(db));

        // A UNIT WHOSE CHARTER IS A DECISION, AS ONLY A TEST WRITES IT HERE: the foreign key holds, an id that is no decision is refused.
        using (var raw = Raw(file))
        {
            Run(raw, "PRAGMA foreign_keys=ON");
            Run(raw, """
                INSERT INTO ledger_entry(id, kind, author, created_at, attempt) VALUES(990001, 'decision', 'research', '2026-10-23T00:00:00Z', 'turn-test');
                INSERT INTO org_decision(id, position, attempt_id, kind, options, choice, refs, ledger_entry_id, at)
                VALUES('dec-000000000048', 'research', 'turn-test', 'charter', '["a"]', 'a', '[]', 990001, '2026-10-23T00:00:00Z');
                INSERT INTO org_unit(id, parent_id, kind, status, charter_decision_id, created_at)
                VALUES('team-rung48', 'div-research', 'team', 'active', 'dec-000000000048', '2026-10-23T00:00:00Z');
                """);
            Assert.Throws<SqliteException>(() => Run(raw, """
                INSERT INTO org_unit(id, parent_id, kind, status, charter_decision_id, created_at)
                VALUES('team-nothing', 'div-research', 'team', 'active', 'dec-nothere00000', '2026-10-23T00:00:00Z')
                """));
        }

        foreach (var crash in new[]
                 {
                     "ALTER TABLE org_unit DROP COLUMN charter_decision_id; ",                              // dropped the old, not yet added the new
                     "",                                                                                   // everything but the stamp
                     "ALTER TABLE org_unit ADD COLUMN charter_publication_id TEXT; "                       // a home from before the rung
                 })
        {
            using (var raw = Raw(file))
                Run(raw, crash + $"UPDATE meta SET value='{CharterRung - 1}' WHERE key='schema_version';");
            using var rerun = new Database(file);
            Assert.Equal(Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture), Stamp(rerun));
            Assert.Equal(["charter_decision_id"], CharterColumns(rerun));
            Assert.Equal(crash.Contains("DROP", StringComparison.Ordinal) ? ["NULL"] : ["dec-000000000048"],
                Rows(rerun, "SELECT charter_decision_id FROM org_unit WHERE id='team-rung48'"));
            // A crash that dropped the column lost what it held; put it back for the next case, as the verb would have written it.
            Exec(rerun, "UPDATE org_unit SET charter_decision_id='dec-000000000048' WHERE id='team-rung48'");
        }

        static List<string> CharterColumns(Database db) =>
            Rows(db, "SELECT name FROM pragma_table_info('org_unit') WHERE name LIKE 'charter%' ORDER BY name");

        static void Run(SqliteConnection raw, string sql)
        {
            using var c = raw.CreateCommand();
            c.CommandText = sql;
            c.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// THE THREE-DIMENSION RUNG (<c>U-org-verbs-e</c>): a fresh home's <c>org_unit</c> carries <c>trial_share</c> and
    /// <c>verdict_share</c>, NULL on every seeded unit (no own cap — the legacy divisions admit as before), and <c>strategy_verdict</c>
    /// carries <c>attempt_id</c> — and the rung re-runs cleanly after a crash before its stamp: with one column added and the others
    /// not, and with everything made but the stamp, the next open arrives at the same columns and a share written before the crash
    /// stands.
    /// </summary>
    [Fact]
    public void The_shares_rung_adds_trial_and_verdict_shares_and_the_verdicts_attempt_and_reruns_after_a_crash_before_its_stamp()
    {
        Assert.True(Versions.DatabaseSchemaVersion >= Versions.EvidenceSharesRung,
            $"the columns arrive at rung {Versions.EvidenceSharesRung}; this build says {Versions.DatabaseSchemaVersion}");
        var file = NewFile("shares-rung");
        using (var db = new Database(file))
        {
            Assert.Equal(["trial_share", "verdict_share"], ShareColumns(db));
            Assert.Equal(["attempt_id"], Rows(db, "SELECT name FROM pragma_table_info('strategy_verdict') WHERE name='attempt_id'"));
            Assert.Equal(["0"], Rows(db, "SELECT COUNT(*) FROM org_unit WHERE trial_share IS NOT NULL OR verdict_share IS NOT NULL"));
            Exec(db, "UPDATE org_unit SET trial_share='0.25', verdict_share='0.5' WHERE id='div-research'");
        }

        foreach (var crash in new[]
                 {
                     "ALTER TABLE org_unit DROP COLUMN verdict_share; ALTER TABLE strategy_verdict DROP COLUMN attempt_id; ", // one added
                     ""                                                                                                   // all but the stamp
                 })
        {
            using (var raw = Raw(file))
            {
                using var c = raw.CreateCommand();
                c.CommandText = crash + $"UPDATE meta SET value='{Versions.EvidenceSharesRung - 1}' WHERE key='schema_version';";
                c.ExecuteNonQuery();
            }
            using var rerun = new Database(file);
            Assert.Equal(Versions.DatabaseSchemaVersion.ToString(CultureInfo.InvariantCulture), Stamp(rerun));
            Assert.Equal(["trial_share", "verdict_share"], ShareColumns(rerun));
            Assert.Equal(["attempt_id"], Rows(rerun, "SELECT name FROM pragma_table_info('strategy_verdict') WHERE name='attempt_id'"));
            Assert.Equal(["0.25"], Rows(rerun, "SELECT trial_share FROM org_unit WHERE id='div-research'"));
            Exec(rerun, "UPDATE org_unit SET verdict_share='0.5' WHERE id='div-research'");
        }

        static List<string> ShareColumns(Database db) =>
            Rows(db, "SELECT name FROM pragma_table_info('org_unit') WHERE name LIKE '%\\_share' ESCAPE '\\' AND name <> 'envelope_share' ORDER BY name");
    }

    // ---- the shape is SQL's, the vocabulary the store's ----------------------------------------------

    /// <summary>
    /// THE CHART'S SHAPE IS SQL'S AND ITS VOCABULARY IS THE STORE'S.
    ///
    /// <para><b>The shape</b> — one root, only the root without a parent, every unit under a unit that exists,
    /// every position and every event about rows that exist — holds for any writer on the app's connection,
    /// so a later verb cannot get it wrong by accident. <b>The vocabulary</b> is TEXT that the store validates
    /// when it writes, never an enum and never a CHECK: a kind or a status from a newer build is written and
    /// read as itself, for the reason <c>MissionEventKind</c> gives.</para>
    /// </summary>
    [Fact]
    public void The_chart_s_shape_is_sql_s_and_its_vocabulary_is_the_store_s()
    {
        Assert.Equal(["root", "division", "subdivision", "team", "staff"], OrgUnitKind.All);
        Assert.Equal(["chartered", "active", "dormant", "closed"], OrgUnitStatus.All);
        Assert.Equal(["active", "dormant", "ended"], OrgPositionStatus.All);
        Assert.True(OrgUnitKind.IsKnown(OrgUnitKind.Team));
        Assert.False(OrgUnitKind.IsKnown("guild"));
        Assert.False(OrgUnitStatus.IsKnown(null));
        Assert.False(OrgPositionStatus.IsKnown("retired"));

        using var db = TestEnv.NewDb();
        const string at = "2026-10-02T12:00:00.0000000Z";

        foreach (var refused in new[]
                 {
                     // a second root
                     $"INSERT INTO org_unit(id, parent_id, kind, status, created_at) VALUES('org-2', NULL, 'root', 'active', '{at}')",
                     // a unit with no parent that is not the root
                     $"INSERT INTO org_unit(id, parent_id, kind, status, created_at) VALUES('loose', NULL, 'division', 'active', '{at}')",
                     // a root that hangs from something
                     $"INSERT INTO org_unit(id, parent_id, kind, status, created_at) VALUES('sub-root', 'org', 'root', 'active', '{at}')",
                     // a unit under nothing
                     $"INSERT INTO org_unit(id, parent_id, kind, status, created_at) VALUES('orphan', 'nowhere', 'team', 'active', '{at}')",
                     // a position in no unit
                     $"INSERT INTO org_position(id, unit_id, home_dir, status, created_at) VALUES('drifter', 'nowhere', 'org/drifter', 'active', '{at}')",
                     // an event about no unit, and one about no position
                     $"INSERT INTO org_event(at, unit_id, kind, decider, detail) VALUES('{at}', 'nowhere', 'seeded', 'app', 'x')",
                     $"INSERT INTO org_event(at, unit_id, position_id, kind, decider, detail) VALUES('{at}', 'org', 'nobody', 'seeded', 'app', 'x')",
                 })
            Assert.Throws<SqliteException>(() => Exec(db, refused));

        Assert.Equal(["5"], Rows(db, """
            SELECT (SELECT COUNT(*) FROM org_unit) + (SELECT COUNT(*) FROM org_position)
            """));

        // AND THE VOCABULARY IS NOT SQL'S: written and read back as itself.
        Exec(db, $"INSERT INTO org_unit(id, parent_id, kind, status, created_at) VALUES('guild-1', 'org', 'guild', 'proposed', '{at}')");
        Assert.Equal(["guild|proposed"], Rows(db, "SELECT kind, status FROM org_unit WHERE id='guild-1'"));
    }

    // ---- the store's reads -------------------------------------------------------------------------

    /// <summary>
    /// THE STORE READS THE CHART THE RUNG SEEDED AND WALKS IT BOTH WAYS — up a unit's line of parents and down the
    /// units below it — and refuses to answer over a chart that is not a tree.
    ///
    /// <para>The team below <c>div-research</c> is written with raw SQL because the store has no writer: it is the
    /// depth the seed does not have, and the shape <c>U-org-principals</c> seeds its third position into. The loop
    /// and the missing parent are what a writer outside the app could leave behind — the second only with foreign
    /// keys off, which is how an ordinary <c>sqlite3</c> opens the file.</para>
    /// </summary>
    [Fact]
    public void The_store_reads_the_seeded_chart_and_walks_it_both_ways()
    {
        var file = NewFile("reads");
        using var db = new Database(file);
        var org = new OrgStore(db);

        var units = org.Units();
        Assert.Equal([OrgIds.Root, OrgIds.Operations, OrgIds.Research], units.Select(u => u.Id).ToArray());
        Assert.True(units[0].IsRoot);
        Assert.Equal(OrgUnitKind.Root, units[0].Kind);
        Assert.Null(units[0].HeadPositionId);
        Assert.All(units.Skip(1), u =>
        {
            Assert.False(u.IsRoot);
            Assert.Equal(OrgIds.Root, u.ParentId);
            Assert.Equal(OrgUnitKind.Division, u.Kind);
            Assert.Equal(OrgUnitStatus.Active, u.Status);
            Assert.Null(u.EnvelopeShare);
            Assert.Null(u.CharterDecisionId);
            Assert.Null(u.ClosedAt);
        });
        Assert.Equal(new string?[] { CouncilRoles.Operations, CouncilRoles.Research },
            units.Skip(1).Select(u => u.HeadPositionId));

        Assert.Equal(CouncilRoles.All, org.Positions().Select(p => p.Id).ToArray());
        var research = org.Position(CouncilRoles.Research);
        Assert.NotNull(research);
        Assert.Equal(OrgIds.Research, research.UnitId);
        Assert.Equal(CouncilRoles.HomeDir(CouncilRoles.Research), research.HomeDir);
        Assert.Equal(OrgPositionStatus.Active, research.Status);
        Assert.All(new[] { research.SeatRuntime, research.SeatModel, research.SeatAllowIn, research.SeatAllowOut },
            Assert.Null);
        Assert.Null(research.EndedAt);
        Assert.Null(org.Position(Referee.RunRole));
        Assert.Null(org.Position("nobody"));

        Assert.Equal(OrgIds.Operations, org.UnitOf(CouncilRoles.Operations)?.Id);
        Assert.Null(org.UnitOf("nobody"));

        // EXACT, as every role comparison here is: a principal's name in another case is nobody.
        Assert.True(OrgStore.IsAppPrincipal(Referee.RunRole));
        Assert.False(OrgStore.IsAppPrincipal("Referee"));
        Assert.False(OrgStore.IsAppPrincipal(CouncilRoles.Operations));
        Assert.False(OrgStore.IsAppPrincipal(null));

        Assert.Equal([OrgIds.Root], org.Ancestors(OrgIds.Research).Select(u => u.Id).ToArray());
        Assert.Empty(org.Ancestors(OrgIds.Root));
        Assert.Empty(org.Ancestors("nobody"));
        Assert.Equal([OrgIds.Root, OrgIds.Operations, OrgIds.Research],
            org.Subtree(OrgIds.Root).Select(u => u.Id).ToArray());
        Assert.Equal([OrgIds.Research], org.Subtree(OrgIds.Research).Select(u => u.Id).ToArray());
        Assert.Empty(org.Subtree("nobody"));

        // A TEAM BELOW A DIVISION.
        AddTeam(db, "team-p1", OrgIds.Research);
        Assert.Equal([OrgIds.Research, OrgIds.Root], org.Ancestors("team-p1").Select(u => u.Id).ToArray());
        Assert.Equal([OrgIds.Research, "team-p1"], org.Subtree(OrgIds.Research).Select(u => u.Id).ToArray());
        Assert.Equal([OrgIds.Root, OrgIds.Operations, OrgIds.Research, "team-p1"],
            org.Subtree(OrgIds.Root).Select(u => u.Id).ToArray());

        // A LOOP IS DAMAGE, NOT AN ANSWER — up the line and down it — and the rest of the chart still reads.
        AddTeam(db, "team-a", OrgIds.Research);
        AddTeam(db, "team-b", "team-a");
        Exec(db, "UPDATE org_unit SET parent_id='team-b' WHERE id='team-a'");
        Assert.Equal(ErrorCode.STATE_DATABASE_CORRUPT,
            Assert.Throws<TradeAgentException>(() => org.Ancestors("team-a")).Code);
        Assert.Equal(ErrorCode.STATE_DATABASE_CORRUPT,
            Assert.Throws<TradeAgentException>(() => org.Subtree("team-b")).Code);
        Assert.Equal([OrgIds.Research, OrgIds.Root], org.Ancestors("team-p1").Select(u => u.Id).ToArray());

        // AND SO IS A PARENT THAT IS NOT THERE.
        using (var raw = new SqliteConnection($"Data Source={file};Pooling=False;Foreign Keys=False"))
        {
            raw.Open();
            using var c = raw.CreateCommand();
            c.CommandText = "INSERT INTO org_unit(id, parent_id, kind, status, created_at) "
                            + $"VALUES('stray', 'gone', 'team', 'active', '{Now()}')";
            c.ExecuteNonQuery();
        }
        Assert.Equal(ErrorCode.STATE_DATABASE_CORRUPT,
            Assert.Throws<TradeAgentException>(() => org.Ancestors("stray")).Code);
    }

    // ---- helpers -----------------------------------------------------------------------------------

    /// <summary>A team under <paramref name="parent"/>, by raw SQL: the store has no writer.</summary>
    static void AddTeam(Database db, string id, string parent) =>
        Exec(db, "INSERT INTO org_unit(id, parent_id, kind, status, created_at) "
                 + $"VALUES('{id}', '{parent}', 'team', 'active', '{Now()}')");

    static string Now() => DateTimeOffset.UtcNow.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>One accepted dataset for the runs to reference, the way <c>PromotionLedgerTests</c> records one.</summary>
    static (long Id, string Sha) Dataset(Database db, DateTimeOffset at)
    {
        var datasets = new DatasetStore(db);
        var file = Path.Combine(Paths.Data, $"org-{Guid.NewGuid():n}.csv");
        Directory.CreateDirectory(Paths.Data);
        File.WriteAllText(file, KlineNormaliser.Header + "\n");

        var id = datasets.Record(new DatasetRecord(
            0, BinanceArchive.Source, "BTCUSDT", BinanceArchive.Interval, "v1", 12, 12, [],
            file, DatasetStore.Sha256(file)!, 1000, at.AddDays(-300), at.AddDays(-1), 0, [],
            false, 0, 0, 0, at, DatasetState.ACCEPTED, null, []));
        return (id, datasets.ById(id)!.NormalisedSha256);
    }

    static void Run(StrategyStore store, string id, string versionId, long datasetId, string datasetSha,
        string role, DateTimeOffset at) =>
        store.RecordRun(new StrategyRunRow(
            id, versionId, datasetId, datasetSha, null, null, "model", BacktestOutcome.COMPLETED.ToString(), null,
            0, 0, 0, 0, 0, 0, 0, 0, null, null, null, null, "trace", at, role, "turn-test"), []);

    static void Publish(PublicationStore store, string role, string kind, string recipients, DateTimeOffset at)
    {
        var content = $"{role} writes this {kind}";
        store.Commit(new Publication
        {
            Id = Publication.IdOf(role, kind, content), Role = role, Kind = kind, Recipients = recipients,
            CreatedAt = at, Content = content
        }, at);
    }

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "src"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("could not find the repository root");
    }

    static void Exec(Database db, string sql) => db.Write(_ =>
    {
        using var c = db.Cmd(sql);
        return c.ExecuteNonQuery();
    });

    static string NewFile(string what) => Path.Combine(TestEnv.Home, $"org-{what}-{Guid.NewGuid():n}.db");

    /// <summary>A connection that runs no migration — the way a test reaches a file underneath this build.</summary>
    static SqliteConnection Raw(string file)
    {
        var raw = new SqliteConnection($"Data Source={file};Pooling=False");
        raw.Open();
        return raw;
    }

    /// <summary>
    /// BACK TO THE RUNG BELOW THE LEDGER'S, by raw SQL. With <paramref name="dropLedger"/> the three tables go
    /// too — an installation that predates the rung; without it they stay — a crash between the seed and the
    /// stamp. EVERY RUNG ABOVE THE LEDGER'S HAS TO BE UNDONE HERE AS WELL, in landing order, for the reason
    /// <c>VenueCatalogTests</c> states against 16: a reopen runs all of them.
    /// </summary>
    static void StampBack(string file, bool dropLedger)
    {
        using var raw = Raw(file);
        using var c = raw.CreateCommand();
        c.CommandText = "DROP TRIGGER IF EXISTS lineage_strategy_version; DROP TRIGGER IF EXISTS lineage_strategy_run; DROP TRIGGER IF EXISTS lineage_org_delivery; DROP TRIGGER IF EXISTS lineage_ledger_entry; DROP TRIGGER IF EXISTS lineage_org_decision; DROP TRIGGER IF EXISTS lineage_org_forecast; "
                        + (dropLedger ? "DROP TABLE org_event; DROP TABLE org_position; DROP TABLE org_unit; " : "")
                        + "DROP TABLE instrument_check; "
                        + "ALTER TABLE dataset DROP COLUMN licence_class; ALTER TABLE dataset DROP COLUMN terms_url; "
                        + "ALTER TABLE dataset DROP COLUMN terms_version; ALTER TABLE dataset DROP COLUMN terms_read_on; "
                        + "DROP TABLE data_licence; "
                        + $"UPDATE meta SET value='{LedgerRung - 1}' WHERE key='schema_version';";
        c.ExecuteNonQuery();
    }

    static string? Stamp(Database db) =>
        Rows(db, "SELECT value FROM meta WHERE key='schema_version'").SingleOrDefault();

    /// <summary>Every row of a query, its columns joined by <c>|</c> and a NULL spelled <c>NULL</c>.</summary>
    static List<string> Rows(Database db, string sql, params (string, object?)[] ps) => db.Read(_ =>
    {
        using var c = db.Cmd(sql, ps);
        using var r = c.ExecuteReader();
        var rows = new List<string>();
        while (r.Read())
            rows.Add(string.Join("|", Enumerable.Range(0, r.FieldCount).Select(i =>
                r.IsDBNull(i) ? "NULL" : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture))));
        return rows;
    });
}
