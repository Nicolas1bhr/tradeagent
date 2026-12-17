using Microsoft.Data.Sqlite;

namespace TradeAgent.Core.Db;

/// <summary>
/// One small transactional store. Deliberately hand-rolled SQL rather than an ORM: on a low-spec
/// laptop, EF Core costs tens of MB of working set and hundreds of ms of startup for no benefit here.
/// </summary>
public sealed class Database : IDisposable
{
    readonly SqliteConnection _conn;

    // ONE gate for reads as well as writes. SqliteConnection is not thread-safe, and the gateway
    // touches this store from the connector's event stream, the background loop and the UI thread
    // at the same time. Guarding only writes left reads racing a live transaction, which surfaced as
    // a NullReferenceException deep inside the provider while closing the connection.
    readonly Lock _gate = new();

    /// <param name="path">The file. Null is <see cref="Paths.DatabaseFile"/>.</param>
    /// <param name="kind">
    /// THE KIND OF HOME THIS OPEN IS FOR (<c>U-proving-ground-a</c>). Null is this process's
    /// (<see cref="Proving.ProvingGround.ThisKind"/>): a real home's in the product. A new file is marked with it before
    /// anything else is written; a file marked as the other kind — or, for a proving open, carrying no mark, which every
    /// real home before this build is — is refused in words naming both kinds and the file, and nothing is written to it.
    /// </param>
    public Database(string? path = null, Proving.HomeKind? kind = null)
    {
        // CANONICAL AND ABSOLUTE FROM THE OPEN (R1): a relative path is resolved once, here, against the directory the
        // process stands in now — the file this handle opens — so a later move of the working directory never makes it
        // name another home's.
        var file = Path.GetFullPath(path ?? Paths.DatabaseFile);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        FilePath = file;
        Kind = kind ?? Proving.ProvingGround.ThisKind;
        _conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false
        }.ToString());
        try
        {
            _conn.Open();
            Exec("PRAGMA busy_timeout=5000;");
            // THE KIND, BEFORE ANYTHING IS WRITTEN: the journal mode below is written into the file, and a store of
            // the other kind is left exactly as it was found.
            if (KindRefusal(file) is { } refused) throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT, refused);
            // AN OLDER HOME, BEFORE ANYTHING IS WRITTEN (U-windows-release): a home a published v0.1.x release wrote is refused in
            // words naming both versions, untouched — not migrated, not even switched to WAL — and starting fresh is the owner's press.
            if (OlderHome.Refused(ReadMetaInt("schema_version") ?? 0) is { } older)
                throw new OlderHomeException(HomeOf(file), older, Versions.App);
            // A BOARD FOUNDED IN AN OLDER POLICY SHAPE, BEFORE ANYTHING IS WRITTEN (U-founding-carry): a home whose founding policy
            // verifies but names fields this build does not write is refused in words naming both shapes, untouched — never read on a
            // guess, never half-migrated — and starting fresh, which carries the tape, is the owner's press.
            if (OlderHome.RefusedPolicy(_conn) is { } shape)
                throw new OlderHomeException(HomeOf(file), shape, Versions.App);
            Proving.HomeMark.AfterCheck?.Invoke(file);
            Exec("PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA foreign_keys=ON;");
            ClaimKind(file);
            Migrate();
            // AND READ BACK: the mark this handle stands on is the one the file carries.
            if (KindRefusal(file) is { } after) throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT, after);
        }
        catch (Exception)
        {
            _conn.Dispose();
            throw;
        }
    }

    /// <summary>The kind of home this database is (<c>U-proving-ground-a</c>): the kind it was opened for, which its mark agrees with.</summary>
    public Proving.HomeKind Kind { get; }

    /// <summary>The file this database was opened on, as the caller named it.</summary>
    public string FilePath { get; }

    /// <summary>
    /// WHY THIS FILE IS NOT OPENED AS <see cref="Kind"/>, or null. A file with no schema yet is new, and is marked by
    /// <see cref="Migrate"/>; a file with a schema and no mark is a real home's. Reads only.
    /// </summary>
    string? KindRefusal(string file)
    {
        var word = Proving.HomeMark.Read(_conn, "meta");
        if (word is null && (ReadMetaInt("schema_version") ?? 0) == 0) return null;
        return Proving.HomeMark.Refusal("the database", file, word, Kind);
    }

    /// <summary>
    /// THE CHECK AND THE MARK, ONE WRITE TRANSACTION (R2): the check above is read-only, so that a store of the other kind
    /// is left exactly as found, but between it and a write another open of the same file can mark it. Here the kind is
    /// read again under SQLite's write lock (<c>BEGIN IMMEDIATE</c>), and a file with no schema and no mark is marked with
    /// <see cref="Kind"/> in the same transaction — so of two opens of one empty file, the second sees the first's mark.
    /// A refusal rolls back, leaving nothing written.
    /// </summary>
    void ClaimKind(string file)
    {
        using var tx = _conn.BeginTransaction(deferred: false);
        Exec("CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);");
        if (KindRefusal(file) is { } refused) throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT, refused);
        if (Proving.HomeMark.Read(_conn, "meta") is null && (ReadMetaInt("schema_version") ?? 0) == 0)
            Exec($"INSERT INTO meta(key,value) VALUES('{Proving.HomeMark.Key}','{Proving.HomeMark.Word(Kind)}');");
        tx.Commit();
    }

    /// <summary>The home a database file belongs to: the folder above its <c>state\</c>, as <see cref="Paths.DatabaseFile"/> lays it out.</summary>
    static string HomeOf(string file)
    {
        var dir = Path.GetDirectoryName(file)!;
        return string.Equals(Path.GetFileName(dir), "state", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(dir)! : dir;
    }

    int? ReadMetaInt(string key)
    {
        using (var exists = Cmd("SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='meta'"))
            if (Convert.ToInt64(exists.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture) == 0) return null;
        using var c = Cmd("SELECT value FROM meta WHERE key=$k", ("$k", key));
        var o = c.ExecuteScalar();
        return o is null || o is DBNull ? null : int.TryParse(o.ToString(), out var i) ? i : null;
    }

    public SqliteConnection Connection => _conn;

    /// <summary>
    /// WHETHER THIS CONNECTION FOUND NO SCHEMA AND BUILT IT — so everything this database holds was
    /// written by the process holding it, and nothing an earlier process did is recorded here or
    /// owed an account here.
    ///
    /// <para>The material scanner asks it for one decision: a window that opened "before anything
    /// happened" can be attested only where the database's whole life is this process's, because only
    /// then did everything that could have written into the drop folder report to this process's
    /// presence register (<see cref="MaterialScanner"/>, U-inbox-order). A database reopened after a
    /// restart answers false, which costs a weaker word on a row and never makes a claim.</para>
    /// </summary>
    public bool CreatedHere { get; private set; }

    public void Exec(string sql)
    {
        using var c = _conn.CreateCommand();
        c.CommandText = sql;
        c.ExecuteNonQuery();
    }

    /// <summary>
    /// How many <see cref="Write{T}"/> calls are on this thread's stack. Only ever touched with
    /// <see cref="_gate"/> held, and the gate is held for the whole of the outermost call, so no
    /// other thread can ever see it above zero.
    /// </summary>
    int _depth;

    /// <summary>
    /// HOW MANY OUTERMOST WRITES THIS HANDLE HAS COMMITTED (<c>U-perf-scan</c>): each one is a durable commit at <c>synchronous=FULL</c>, an
    /// fsync of the journal, which on a modest disk is the cost a pass pays per write rather than the SQL in it. Counted under the write
    /// lock and read for the tests that hold a pass to a number of them; nothing decides anything by it.
    /// </summary>
    internal long Commits { get { lock (_gate) return _commits; } }
    long _commits;

    /// <summary>
    /// WHETHER A WRITE IS OPEN ON THIS THREAD (<c>U-perf-scorecard</c>). Meaningful only inside a <see cref="Read{T}"/> or
    /// <see cref="Write{T}"/> body, where the gate is held and so the open write, if any, is this thread's own. A read inside a write sees
    /// rows that write may still roll back, so nothing kept past the read may be taken from it (<see cref="BaseRateMemo"/>).
    /// </summary>
    internal bool Writing => _depth > 0;

    /// <summary>
    /// All writes funnel through here, transactionally, so a process never self-collides.
    ///
    /// <para><b>A NESTED CALL JOINS THE TRANSACTION ALREADY OPEN; it does not start a second one.</b>
    /// That is what lets a whole turn's transition — the launch record closed, the artifacts
    /// published, the wakes dispositioned — be ONE commit while each of those stays a store method
    /// that is correct called on its own. Without it the outer call would have to be written in raw
    /// SQL that duplicates three stores, or the turn would land in three commits with two windows in
    /// between: <c>docs/COUNCIL.md</c> rule 6 asks for one committed transition, and a crash in
    /// either window is an attempt that ended with its work unrecorded, or work recorded against an
    /// attempt that never ended.</para>
    ///
    /// <para>An exception out of a nested body still unwinds through the outer one, so the whole
    /// transaction rolls back — which is the point: a partly-applied turn is exactly what this
    /// prevents. A nested body that swallows its own failure has decided that fact is not worth the
    /// commit, and that decision belongs at the call site, not here.</para>
    /// </summary>
    public T Write<T>(Func<SqliteConnection, T> body)
    {
        // THE TIME IT TOOK, for a flow that is counting it (StoreTime) — from before the lock, so a
        // wait behind another thread's commit is counted as the store's, which it is.
        var started = StoreTime.Counting ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        var outermost = false;
        try
        {
            lock (_gate)
            {
                if (_depth > 0) return body(_conn);
                outermost = true;

                using var tx = _conn.BeginTransaction();
                _depth++;
                try
                {
                    var r = body(_conn);
                    tx.Commit();
                    _commits++;
                    return r;
                }
                finally { _depth--; }
            }
        }
        finally { if (outermost && started != 0L) StoreTime.Charge(started); }
    }

    /// <summary>
    /// All reads funnel through here too. Cheap at this workload — a handful of operations a second —
    /// and it is the only way a single shared connection is safe.
    /// </summary>
    public T Read<T>(Func<SqliteConnection, T> body)
    {
        // Counted on the same rule as Write, and not twice: a read inside a Write on this thread is
        // inside that Write's time already.
        var started = StoreTime.Counting ? System.Diagnostics.Stopwatch.GetTimestamp() : 0L;
        var outermost = false;
        try
        {
            lock (_gate)
            {
                outermost = _depth == 0;
                return body(_conn);
            }
        }
        finally { if (outermost && started != 0L) StoreTime.Charge(started); }
    }

    public SqliteCommand Cmd(string sql, params (string, object?)[] ps)
    {
        var c = _conn.CreateCommand();
        c.CommandText = sql;
        foreach (var (k, v) in ps) c.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return c;
    }

    /// <summary>
    /// THE LADDER BUILDS THIS BUILD'S SCHEMA; IT OWES NOTHING TO EARLIER RELEASES. A fresh home climbs
    /// every rung from 1, a dev home stamped lower climbs the rest. The rungs below were written to carry
    /// any older home forward — additive, idempotent, backfilled over rows that predate them — and that was
    /// a choice of the time, not a contract: under the building-phase policy on <see cref="Versions"/>
    /// (<c>CLAUDE.md</c>, "No backward compatibility while we build"), a new rung is written for the schema
    /// the logic wants, may restructure what an earlier rung made, and refuses a home it cannot carry,
    /// untouched, the way the end of this method refuses a home newer than this build. What stays owed is
    /// this build's own recovery: a rung stamps last, and must run again cleanly after a crash before its
    /// stamp — over a fresh home as much as an old one.
    /// </summary>
    void Migrate()
    {
        Exec("CREATE TABLE IF NOT EXISTS meta(key TEXT PRIMARY KEY, value TEXT NOT NULL);");
        var have = ReadInt("SELECT value FROM meta WHERE key='schema_version'") ?? 0;
        CreatedHere = have == 0;

        // THE HOME'S KIND is already written (U-proving-ground-a, R2): ClaimKind marks a new file before its first rung, in
        // the transaction that checked it, and the mark is never rewritten — a crash before the first stamp re-runs against
        // the mark it left, which the open compared. No rung: one key in this table. A home stamped before this build stays
        // unmarked, a real one.

        if (have < 1)
        {
            Exec("""
            CREATE TABLE IF NOT EXISTS execution_request(
              request_id        TEXT PRIMARY KEY,
              agent_session_id  TEXT,
              connector_id      TEXT NOT NULL,
              account_id        TEXT NOT NULL,
              instrument        TEXT NOT NULL,
              intent            TEXT NOT NULL,
              parameters        TEXT NOT NULL,
              client_order_id   TEXT NOT NULL UNIQUE,
              created_at        TEXT NOT NULL,
              dispatched_at     TEXT,
              execution_state   TEXT NOT NULL,
              connector_order_id TEXT,
              filled_quantity   TEXT NOT NULL DEFAULT '0',
              average_price     TEXT,
              needs_reconciliation INTEGER NOT NULL DEFAULT 0,
              last_reconciled_at TEXT,
              last_error        TEXT,
              mode              TEXT NOT NULL,
              updated_at        TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_er_recon ON execution_request(needs_reconciliation);
            CREATE INDEX IF NOT EXISTS ix_er_state ON execution_request(execution_state);

            CREATE TABLE IF NOT EXISTS activity(
              id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, level TEXT NOT NULL, text TEXT NOT NULL);

            CREATE TABLE IF NOT EXISTS engineering_log(
              id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, component TEXT NOT NULL,
              event TEXT NOT NULL, severity TEXT NOT NULL, session TEXT, correlation_id TEXT,
              request_id TEXT, metadata TEXT, exception TEXT);

            CREATE TABLE IF NOT EXISTS health_event(
              id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, component TEXT NOT NULL,
              state TEXT NOT NULL, detail TEXT);

            CREATE TABLE IF NOT EXISTS runtime_install(
              id TEXT PRIMARY KEY, kind TEXT NOT NULL, version TEXT, path TEXT,
              installed_at TEXT, verified INTEGER NOT NULL DEFAULT 0);

            CREATE TABLE IF NOT EXISTS onboarding(
              step TEXT PRIMARY KEY, completed_at TEXT NOT NULL, detail TEXT);

            CREATE TABLE IF NOT EXISTS kv(key TEXT PRIMARY KEY, value TEXT NOT NULL);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','1') ON CONFLICT(key) DO UPDATE SET value='1';");
        }

        if (have < 2)
        {
            // The material ledger. Two tables and they are two different KINDS of knowledge, which is
            // the entire reason this is worth having:
            //
            //   material      — what TradeAgent OBSERVED on disk. Written only by the scanner, from a
            //                   directory listing and a hash. The agent cannot write here at all.
            //   material_note — what somebody CLAIMED about it. The agent says it ran a program or
            //                   derived one file from another; this is where that goes, labelled.
            //
            // Do not merge them, and do not let a note edit a material row. An observation that can be
            // rewritten by the thing it observes is not a record, and the point of the ledger is that
            // in three weeks nobody has to take the agent's word for what is in the workspace.
            //
            // A row is a FILE VERSION, not a file path. Replace inbox/model.onnx with a different build
            // and the old row stays, stamped removed_at, and a new row appears. Provenance that forgets
            // the thing it replaced is not provenance.
            Exec("""
            CREATE TABLE IF NOT EXISTS material(
              id            INTEGER PRIMARY KEY AUTOINCREMENT,
              rel_path      TEXT NOT NULL,
              origin        TEXT NOT NULL,
              sha256        TEXT,
              size_bytes    INTEGER NOT NULL,
              modified_at   TEXT NOT NULL,
              first_seen_at TEXT NOT NULL,
              last_seen_at  TEXT NOT NULL,
              removed_at    TEXT,
              runnable      INTEGER NOT NULL DEFAULT 0
            );
            -- The observation key is the cheap tuple the scanner can read without opening the file.
            -- Hashing every file on every pass is what the low-spec laptop budget forbids, so the
            -- hash is filled in only when this tuple changes. The cost is a blind spot, recorded
            -- rather than hidden: content swapped with size AND mtime both preserved reads as the
            -- same version. Closing that means hashing unconditionally.
            CREATE UNIQUE INDEX IF NOT EXISTS ux_material_seen ON material(rel_path, size_bytes, modified_at);
            CREATE INDEX IF NOT EXISTS ix_material_live ON material(removed_at);
            CREATE INDEX IF NOT EXISTS ix_material_sha ON material(sha256);

            CREATE TABLE IF NOT EXISTS material_note(
              id          INTEGER PRIMARY KEY AUTOINCREMENT,
              at          TEXT NOT NULL,
              author      TEXT NOT NULL,
              session     TEXT,
              kind        TEXT NOT NULL,
              subject_sha TEXT,
              parent_sha  TEXT,
              text        TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_note_subject ON material_note(subject_sha);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','2') ON CONFLICT(key) DO UPDATE SET value='2';");
        }

        if (have < 3)
        {
            // THE COMPOSITE LEDGER — one row per MULTI-TARGET intent, so a replay sends nothing.
            //
            // `execution_request` makes a single mutation idempotent: the caller's request id is the
            // primary key, so a repeated `buy` finds its record and dispatches nothing. A sweep had
            // no such row. `cancel-all` and `close-all` decomposed the request into per-order legs
            // named after a nonce minted FRESH on every call, so an agent that lost the reply and
            // sent the same request id again got a brand-new sweep over whatever was on the book by
            // then — including orders placed after the first one (Codex C2).
            //
            // This is the missing row. `plan` is what the outer id captured and `nonce` is what its
            // legs are named after, both written BEFORE any effect, so a second call with the same
            // request id reuses the SAME leg ids and the per-leg records refuse to dispatch twice.
            // `result` is the answer the first call produced, written after the effects; a replay
            // that finds one hands it back verbatim rather than doing the work again.
            //
            // Deliberately not merged into `execution_request`: that table is one row per thing sent
            // to a broker, and a composite is not one of those. A sweep with three legs has three
            // broker-facing rows and one row here, and conflating them was how "attempted" and
            // "cancelled" came to mean the same number.
            Exec("""
            CREATE TABLE IF NOT EXISTS composite_request(
              request_id        TEXT PRIMARY KEY,
              agent_session_id  TEXT,
              op                TEXT NOT NULL,
              nonce             TEXT NOT NULL,
              plan              TEXT NOT NULL,
              created_at        TEXT NOT NULL,
              result            TEXT,
              completed_at      TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_cr_nonce ON composite_request(nonce);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','3') ON CONFLICT(key) DO UPDATE SET value='3';");
        }

        if (have < 4)
        {
            // A REMOVED ROW IS NEVER UN-REMOVED (REVIEW 2026-09-05b finding 6).
            //
            // The observation key was (rel_path, size_bytes, modified_at), and a sighting that
            // matched it cleared `removed_at`. So a file the ledger had WATCHED GO, replaced by
            // different content of the same length with the mtime restored, brought the old row
            // back — hash and all. `NeedingHash` only picks up rows whose sha256 is null, so it was
            // never re-read: the ledger stated a hash of bytes that were provably not there.
            //
            // The version column is what lets the answer be the one this table's own doc comment
            // already promises — "a file that is replaced leaves its old row behind and gains a new
            // one" — rather than clearing the hash and pretending one row had always been the same
            // file. It does not touch the blind spot the DDL above records (an in-place swap with
            // size AND mtime both preserved); that one is closed only by hashing unconditionally,
            // which the laptop budget forbids. This is the other half, the one the ledger watched.
            Exec("""
            ALTER TABLE material ADD COLUMN version INTEGER NOT NULL DEFAULT 0;
            DROP INDEX IF EXISTS ux_material_seen;
            CREATE UNIQUE INDEX IF NOT EXISTS ux_material_seen ON material(rel_path, size_bytes, modified_at, version);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','4') ON CONFLICT(key) DO UPDATE SET value='4';");
        }

        if (have < 5)
        {
            // THE FILL LEDGER. One row per execution, written by the gateway and by nothing else,
            // never updated and never deleted — the same discipline as `material`, for the same
            // reason: a number computed from rows the observed party can edit is not a measurement.
            //
            // THE KEY IS (account_id, execution_id) BECAUSE THE LEDGER HAS TWO SOURCES ON PURPOSE.
            // The connector raises an execution as it happens, and a pull of GetExecutionsAsync at
            // every (re)connect and every five minutes serves the same executions again. The event
            // is the fast one; the pull is the one that survives a dropped connection, a bridge that
            // raised nothing, and an app that was not running. Both are needed and both report the
            // SAME fill, so without this key the ledger's first act would be to double every figure
            // it exists to produce. `account_id` is in the key because an execution id is the
            // platform's, unique on that platform's account and nowhere else.
            //
            // Decimals as TEXT, exactly as execution_request stores them: a quantity and a price the
            // broker reported must come back out as they went in, not as the nearest double.
            //
            // `fee` NULL is UNKNOWN and 0 is the platform saying zero. `source` records which of the
            // two sources got there first. `agent_session` and `request_id` are resolved when the row
            // is written or never — the request row is what carries the session, and attribution per
            // agent cannot be worked out afterwards from the broker's own ids.
            Exec("""
            CREATE TABLE IF NOT EXISTS fill(
              account_id         TEXT NOT NULL,
              execution_id       TEXT NOT NULL,
              at                 TEXT NOT NULL,
              symbol             TEXT NOT NULL,
              side               TEXT NOT NULL,
              quantity           TEXT NOT NULL,
              price              TEXT NOT NULL,
              connector_order_id TEXT,
              client_order_id    TEXT,
              request_id         TEXT,
              agent_session      TEXT,
              source             TEXT NOT NULL,
              fee                TEXT,
              recorded_at        TEXT NOT NULL,
              PRIMARY KEY(account_id, execution_id)
            );
            CREATE INDEX IF NOT EXISTS ix_fill_at ON fill(at);
            CREATE INDEX IF NOT EXISTS ix_fill_symbol ON fill(symbol, at);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','5') ON CONFLICT(key) DO UPDATE SET value='5';");
        }

        if (have < 6)
        {
            // THE LAUNCH LEDGER. One row per run of the agent CLI, written BEFORE the process starts.
            //
            // What it replaces is a pair of kv counters that were written when a turn FINISHED. That
            // arrangement priced a killed turn at nothing: the child was started, the tokens were
            // consumed and billed by the vendor, and because the app died before it saw the usage
            // event the day's total never moved. An AI that is killed and restarted therefore got its
            // allowance back every time, and the daily ceiling — the only thing bounding an agent
            // that works non-stop — was a check on completed spending rather than a cap. Measured on
            // 2026-09-07: 5.07 USD against a 5 USD ceiling, four turns.
            //
            // So the row is written first and carries `reserved_cost`, an upper bound committed
            // before the launch. `state` is the whole of the mechanism: LAUNCHED means the turn is
            // out there and its reservation is still committed; ENDED means the usage came back and
            // `cost` is what it actually came to; LOST means a meter opened this database while the
            // row was still LAUNCHED — nobody will ever report that turn's usage — and the
            // reservation becomes the cost rather than being released.
            //
            // MEASUREMENT AND CLAIM STAY APART, as they do between `material` and `material_note`:
            // every column here is written by the app, from the CLI's own event stream or from what
            // the app itself put on the command line. The agent has no verb that reaches this table.
            //
            // `input_hash` and `policy_version` are round 4 of docs/COUNCIL.md: which prompt entered
            // a model request, and under which grant policy, cannot be reconstructed afterwards.
            // `effective_model` is NULL when the runtime never named one — which is codex 0.153.4's
            // behaviour even when TradeAgent put -m on the command line — and NULL there is what
            // makes a priced row an estimate rather than a bill.
            Exec("""
            CREATE TABLE IF NOT EXISTS ai_attempt(
              id                     TEXT PRIMARY KEY,
              started_at             TEXT NOT NULL,
              runtime                TEXT,
              requested_model        TEXT,
              pricing_basis          TEXT,
              reserved_cost          TEXT NOT NULL DEFAULT '0',
              state                  TEXT NOT NULL,
              ended_at               TEXT,
              exit_code              INTEGER,
              input_tokens           INTEGER,
              cached_input_tokens    INTEGER,
              cache_write_input_tokens INTEGER,
              output_tokens          INTEGER,
              reasoning_output_tokens INTEGER,
              effective_model        TEXT,
              cost                   TEXT,
              unpriced_reason        TEXT,
              context                TEXT,
              policy_version         TEXT,
              input_hash             TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_attempt_started ON ai_attempt(started_at);
            CREATE INDEX IF NOT EXISTS ix_attempt_state ON ai_attempt(state);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','6') ON CONFLICT(key) DO UPDATE SET value='6';");
        }

        if (have < 7)
        {
            // THE WAKE QUEUE. One row per reason the AI may take a turn, and the loop takes none
            // without one.
            //
            // What it replaces is nothing at all: `AskedForDelay` returned Zero whenever the AI had
            // not written `next.json`, so the loop asked for another turn the instant one ended, for
            // as long as the machine was on. The only thing that ever stopped it was the day's cost
            // ceiling — an agent with nothing to do burned the whole allowance discovering that.
            //
            // `id` IS THE DEDUPLICATION AND IT IS DETERMINISTIC PER SOURCE — `owner:<seq>`,
            // `inbox:<scan-at>`, `fill:<execution_id>`, `order:<request_id>:<state>`,
            // `renewal:<local-day>`, `self:<attempt-id>`, `review:<yyyy-MM-ddTHH:mm>`. A second raise
            // of the same fact is a no-op rather than a second turn, which is what makes a replay of
            // a whole day's events — a reconnect that serves every execution again, a restart that
            // re-reads the same scan — cost nothing. A random id here would have made every retry a
            // paid turn.
            //
            // `consumed_by` IS THE ATTEMPT ID, WRITTEN IN THE SAME TRANSACTION AS THE `ai_attempt`
            // ROW AND BEFORE THE PROCESS STARTS. Consumed after the turn instead, a kill between the
            // launch and the commit would hand the same events to the next launch and charge for
            // both. `disposition` is what became of the wake — see `MissionEventStore`.
            //
            // WRITTEN BY THE APP ONLY, the rule `material` and `ai_attempt` already keep: there is no
            // verb and no pipe op that reaches this table, so an agent cannot manufacture a reason to
            // be paid for another turn, and cannot delete the record of one it was given.
            Exec("""
            CREATE TABLE IF NOT EXISTS mission_event(
              id           TEXT PRIMARY KEY,
              kind         TEXT NOT NULL,
              created_at   TEXT NOT NULL,
              due_at       TEXT NOT NULL,
              payload      TEXT,
              consumed_at  TEXT,
              consumed_by  TEXT,
              disposition  TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_mission_event_due ON mission_event(consumed_at, due_at);
            CREATE INDEX IF NOT EXISTS ix_mission_event_kind ON mission_event(kind);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','7') ON CONFLICT(key) DO UPDATE SET value='7';");
        }

        if (have < 8)
        {
            // THE DATASET LEDGER. What market data this installation collected, where every byte of
            // it came from, and everything it does NOT claim — written by the app and by nothing
            // else, like `material` and `fill` before it.
            //
            // There is no verb and no pipe op that writes here. The AI reads these rows through
            // `data-list` and reads the bars through `data-bars`, and that asymmetry is the point:
            // an agent that could edit the provenance of its own evidence could report a backtest
            // over twelve clean months of data that was three months with the gaps filled in.
            //
            // TWO TABLES BECAUSE A DATASET HAS TWO SCALES. `dataset` is one accepted normalised file
            // — the thing a backtest runs over. `dataset_file` is one row per RAW ARCHIVE FILE the
            // vendor published, carrying the hash Binance printed in its .CHECKSUM sidecar AND the
            // hash TradeAgent computed off the bytes it kept. Both, not one: the published figure is
            // what the bytes were checked against on the day, and the computed figure is what a
            // later read is checked against, which is how a raw file that CHANGED on disk is told
            // from one that was never right. A dataset whose raw file no longer hashes to its row is
            // REJECTED and is never re-normalised from those bytes.
            //
            // `unit` is per raw file because Binance changed this column from milliseconds to
            // microseconds in January 2025 and a twelve-month collection straddles that. It records
            // what the MAGNITUDE said, not what the month implied.
            Exec("""
            CREATE TABLE IF NOT EXISTS dataset(
              id                   INTEGER PRIMARY KEY AUTOINCREMENT,
              source               TEXT NOT NULL,
              pair                 TEXT NOT NULL,
              interval             TEXT NOT NULL,
              version              TEXT NOT NULL,
              months_attempted     INTEGER NOT NULL,
              months_present       INTEGER NOT NULL,
              months_not_published TEXT NOT NULL,
              normalised_path      TEXT NOT NULL,
              normalised_sha256    TEXT NOT NULL,
              bars                 INTEGER NOT NULL,
              first_bar            TEXT,
              last_bar             TEXT,
              gaps                 INTEGER NOT NULL,
              gap_runs             TEXT NOT NULL,
              gap_runs_truncated   INTEGER NOT NULL,
              duplicates           INTEGER NOT NULL,
              incomplete           INTEGER NOT NULL,
              unreadable           INTEGER NOT NULL,
              accepted_at          TEXT NOT NULL,
              state                TEXT NOT NULL,
              rejected_reason      TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_dataset_pair ON dataset(pair, accepted_at);

            CREATE TABLE IF NOT EXISTS dataset_file(
              dataset_id       INTEGER NOT NULL REFERENCES dataset(id),
              month            TEXT NOT NULL,
              url              TEXT NOT NULL,
              published_sha256 TEXT NOT NULL,
              computed_sha256  TEXT NOT NULL,
              bytes            INTEGER NOT NULL,
              downloaded_at    TEXT NOT NULL,
              unit             TEXT NOT NULL,
              path             TEXT NOT NULL,
              PRIMARY KEY(dataset_id, month)
            );
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','8') ON CONFLICT(key) DO UPDATE SET value='8';");
        }

        if (have < 9)
        {
            // THE COUNCIL. Two roles run serially by one app instance, and the app carrying work
            // between them — docs/COUNCIL.md, "The shape" and round 4's access contract.
            //
            // `role` ON THE TWO EXISTING TABLES, additively. Every row written before this migration
            // is NULL and reads as the chair's (CouncilRoles.Or): the single agent this replaces WAS
            // Operations, and reassigning its history to nobody would lose the attribution round 4
            // named as unrecoverable. A column rather than a second table because the fact is about
            // the attempt and the wake themselves — which role was charged, which role was woken —
            // and a fact split across two tables is a fact two queries can disagree about.
            //
            // `publication` IS THE IMMUTABLE ARTIFACT, and its id is the SHA-256 of its content.
            // That is the whole of what makes the relay safe to crash inside: publishing the same
            // text twice is publishing the same row twice, which the primary key refuses, so a
            // restart that re-reads a file already published writes nothing. An id minted from the
            // attempt would make every restart a second publication, a second delivery and a second
            // paid task — the exact defect the unit's property test injects a crash to catch.
            //
            // `content` is stored beside the metadata rather than left in the role's `out/` file,
            // because the file is the AGENT'S and may be overwritten, moved or deleted between the
            // commit and the copy; a delivery that cannot be re-copied from the app's own record is
            // a delivery a crash can lose. It is the recipient-scoped artifact of round 4, and
            // `recipients` and `classification` are what scope it.
            //
            // `delivery` is one row per recipient and carries the two-state life the copy needs:
            // `committed` the moment the transaction lands, `delivered` only once the file is on
            // disk in the recipient's `in/`. Between those two states a restart re-copies; there is
            // no state in which a delivery is claimed and no file exists.
            //
            // WRITTEN BY THE APP ONLY, the rule `material`, `ai_attempt` and `mission_event` already
            // keep. There is no verb and no pipe op that publishes, delivers or creates a task, so
            // neither role can hand itself work, publish in the other's name, or delete the record
            // of what it was asked to do.
            Exec("""
            ALTER TABLE ai_attempt ADD COLUMN role TEXT;
            ALTER TABLE mission_event ADD COLUMN role TEXT;

            CREATE TABLE IF NOT EXISTS publication(
              id             TEXT PRIMARY KEY,
              role           TEXT NOT NULL,
              attempt        TEXT,
              revision       INTEGER NOT NULL,
              kind           TEXT NOT NULL,
              recipients     TEXT NOT NULL,
              classification TEXT NOT NULL,
              created_at     TEXT NOT NULL,
              source         TEXT,
              content        TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_publication_role ON publication(role, revision);

            CREATE TABLE IF NOT EXISTS delivery(
              publication_id TEXT NOT NULL,
              recipient      TEXT NOT NULL,
              state          TEXT NOT NULL,
              created_at     TEXT NOT NULL,
              delivered_at   TEXT,
              PRIMARY KEY(publication_id, recipient)
            );
            CREATE INDEX IF NOT EXISTS ix_delivery_state ON delivery(recipient, state);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','9') ON CONFLICT(key) DO UPDATE SET value='9';");
        }

        if (have < 10)
        {
            // WHAT A DISPOSITION POINTS AT, and the three dispositions that need it.
            //
            // `disposition` said what became of a wake in one closed word, and two of them —
            // `answered`, `failed` — are outcomes of a TURN. The owner's own messages need three the
            // APP reaches without one: `delegated` (the turn that took it published a brief, and the
            // brief's id is here), `blocked` (nothing could take it and this is why) and `superseded`
            // (the same words arrived again before anybody looked, and the later event's id is here).
            // Paying for a turn to record any of those would be spending the owner's money to tell
            // them what the app already knew.
            //
            // A COLUMN RATHER THAN A SUFFIX on the word itself: the disposition is a closed
            // vocabulary a query filters on and the detail is free text a person reads, and one field
            // carrying both makes every later filter a LIKE. Additive and nullable — every row
            // written before this reads as a disposition that points at nothing, which it did.
            Exec("ALTER TABLE mission_event ADD COLUMN disposition_detail TEXT;");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','10') ON CONFLICT(key) DO UPDATE SET value='10';");
        }

        if (have < 11)
        {
            // A ROLE'S OWN MEMORY, VERSIONED. `publication` gains no column: a revision of
            // `trading/PLAN.md` is an artifact like any other — content-addressed id, role, attempt,
            // revision number, recipients, classification — and giving the private half its own
            // table would put two answers to "what did this role publish" in two places.
            //
            // What it gains is the index the restore reads. "An invalid publication is rejected and
            // the last valid plan stands" (docs/COUNCIL.md) is a lookup of the newest revision of
            // ONE kind for ONE role, run at the end of every turn; ix_publication_role orders by
            // revision but does not narrow by kind, so without this the newest plan is found by
            // walking every report and brief the role ever published.
            Exec("CREATE INDEX IF NOT EXISTS ix_publication_kind ON publication(role, kind, revision);");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','11') ON CONFLICT(key) DO UPDATE SET value='11';");
        }

        if (have < 12)
        {
            // THE STRATEGY LEDGER: what a program IS, what running it MEASURED, and every trade that
            // measurement is made of. Written by the app only, like `dataset`, `material` and `fill`,
            // and for the same reason — a record of how a strategy performed is the evidence its
            // author is judged on, and an author who could edit it could report a profitable year
            // that never happened. There is a pipe op that ASKS for a run; there is none that writes,
            // alters or deletes a row here, and the metrics are computed by the app from its own
            // trace rather than taken from anything an agent said.
            //
            // THREE TABLES BECAUSE THERE ARE THREE IDENTITIES. `strategy_version` is a PROGRAM and
            // its id is `StrategyProgram.StrategyId` — SHA-256 over the canonical form, the
            // parameters and the semantic-version manifest — so the same rule set offered twice is
            // one version with one lineage. `strategy_run` is a program over PARTICULAR BYTES UNDER A
            // PARTICULAR EXECUTION MODEL and its id is a hash of exactly that: version id, dataset
            // id, the dataset's normalised sha256, the window, and the declared fees, slippage,
            // quantity increment and initial capital. `strategy_trade` is one closed trade of one
            // run. An id minted from the attempt or the clock anywhere in that chain would make every
            // restart a new version and every accumulated result a result about nothing.
            //
            // `dataset_sha256` IS ON THE RUN as well as on the dataset, deliberately: a dataset row
            // can later be REJECTED because a raw archive changed under it, and this column is what
            // lets every run that fed on those bytes be found afterwards instead of leaving results
            // attached to a dataset id whose contents nobody can identify any more.
            //
            // The money columns are TEXT, as `fill` and `execution_request` store theirs — a decimal
            // must come back out as it went in and not as the nearest double — and NULL in one is an
            // UNKNOWN, never a zero: a run that faulted before its first complete bar has no net
            // result, and a zero there would read as a flat one.
            //
            // Additive: three new tables and one index. An older database gains them empty, which
            // reads correctly as "this installation has measured no strategy yet" — and that is what
            // section 8 of the owner's report then says, rather than nothing.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_version(
              id                TEXT PRIMARY KEY,
              source            TEXT NOT NULL,
              canonical         TEXT NOT NULL,
              manifest          TEXT NOT NULL,
              interpreter_build TEXT NOT NULL,
              parse_verdict     TEXT NOT NULL,
              warm_up_bars      INTEGER NOT NULL,
              created_at        TEXT NOT NULL,
              role              TEXT,
              attempt           TEXT
            );

            CREATE TABLE IF NOT EXISTS strategy_run(
              id              TEXT PRIMARY KEY,
              version_id      TEXT NOT NULL REFERENCES strategy_version(id),
              dataset_id      INTEGER NOT NULL REFERENCES dataset(id),
              dataset_sha256  TEXT NOT NULL,
              window_from     TEXT,
              window_to       TEXT,
              execution_model TEXT NOT NULL,
              outcome         TEXT NOT NULL,
              fault_reason    TEXT,
              bars            INTEGER NOT NULL,
              trades          INTEGER NOT NULL,
              wins            INTEGER NOT NULL,
              intents         INTEGER NOT NULL,
              fills           INTEGER NOT NULL,
              exposure_bars   INTEGER NOT NULL,
              missing_minutes INTEGER NOT NULL,
              faults          INTEGER NOT NULL,
              gross_pnl       TEXT,
              fees            TEXT,
              net_pnl         TEXT,
              max_drawdown    TEXT,
              trace_sha256    TEXT NOT NULL,
              created_at      TEXT NOT NULL,
              role            TEXT,
              attempt         TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_strategy_run_version ON strategy_run(version_id, created_at);

            CREATE TABLE IF NOT EXISTS strategy_trade(
              run_id      TEXT NOT NULL REFERENCES strategy_run(id),
              ordinal     INTEGER NOT NULL,
              entry_bar   TEXT NOT NULL,
              entry_price TEXT NOT NULL,
              exit_bar    TEXT NOT NULL,
              exit_price  TEXT NOT NULL,
              quantity    TEXT NOT NULL,
              exit_reason TEXT NOT NULL,
              fees        TEXT NOT NULL,
              pnl         TEXT NOT NULL,
              PRIMARY KEY(run_id, ordinal)
            );
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','12') ON CONFLICT(key) DO UPDATE SET value='12';");
        }

        if (have < 13)
        {
            // THE OBSERVED DELIVERIES OF THE APP-OWNED HARNESS. Round 4 of `docs/COUNCIL.md` asks for
            // "identities, input hashes, grants, policy versions and observed deliveries" to be
            // recorded, and names the gap in the same breath: "unrestricted CLI reads remain
            // unobserved". This table is the half that stops being true for a worker on the harness —
            // every read, every write and every gateway call a model asked for, whether it was served
            // or refused, with the attempt it belongs to.
            //
            // WRITTEN BY THE APP ONLY, which is the rule `material`, `fill`, `ai_attempt`,
            // `mission_event` and `publication` already keep. There is no verb and no pipe op that
            // inserts, updates or deletes a row here, so a worker cannot edit the record of what it
            // asked for — the same separation `material` keeps from `material_note`.
            //
            // `argument` IS A SUMMARY AND NEVER THE PAYLOAD. A path, an op, a byte count: enough to
            // answer "what did this attempt reach for" without copying the content of a file or the
            // owner's own words into a second place. `bytes` is what the call RETURNED, which is the
            // quantity the app controls outright (rule 4's retrieval), so a turn's reading is a sum
            // over these rows rather than a number the agent reported about itself.
            //
            // 12 is U-runner-3's (the `backtest` pipe op). This unit takes 13 as its brief assigns,
            // so the two can land in either order without either renumbering.
            Exec("""
            CREATE TABLE IF NOT EXISTS tool_call(
              id       INTEGER PRIMARY KEY AUTOINCREMENT,
              at       TEXT NOT NULL,
              attempt  TEXT,
              role     TEXT,
              tool     TEXT NOT NULL,
              argument TEXT,
              bytes    INTEGER NOT NULL DEFAULT 0,
              served   INTEGER NOT NULL,
              refusal  TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_tool_call_attempt ON tool_call(attempt, at);
            CREATE INDEX IF NOT EXISTS ix_tool_call_role ON tool_call(role, at);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','13') ON CONFLICT(key) DO UPDATE SET value='13';");
        }

        // 13 IS THE RUNG ABOVE, AND IT ARRIVED AFTER THIS ONE WAS WRITTEN. `U-api-worker`'s `tool_call`
        // table was in flight beside this unit, so this rung was written as `if (have < 14)` over a 13
        // that did not exist yet and needed no edit when it landed: the two add only their own columns
        // and tables, so the ladder comes out 11-12-13-14 whichever order the units land in.
        if (have < 14)
        {
            // THE HOLDOUT: A TIME CUTOFF ON A DATASET, NOT A SECOND DATASET.
            //
            // `docs/COUNCIL.md`:131 asks for "holdout data the research process cannot reach" and does
            // not say how; :212 says why the shape had to be decided now rather than later — "a leaked
            // holdout cannot become unseen", so this is the one boundary that cannot be added after the
            // fact. Two columns rather than a second `dataset` row: a cutoff cannot be asked for by id,
            // there is one normalised file to keep hashed, and a split would have needed a second set of
            // provenance that could drift from the first. `holdout_from` is UTC and INCLUSIVE — the bar
            // whose open time equals it is already private — and NULL means this dataset holds nothing
            // back, which is what every row written before this did.
            //
            // `evaluation_class` decides whether a run over these bars is CHARGED against a campaign:
            // `research` is real collected history and `fixture` is bars that exist to prove the
            // plumbing works (`docs/COUNCIL.md`:134, "fixture runs establishing plumbing only"). The
            // default is `research` deliberately — a team that could have its bars read as a fixture
            // would have bought itself unlimited free trials, so the free reading is never the default.
            //
            // Both are written by `DatasetStore.SetHoldout` and by nothing else: the owner presses it in
            // TradeAgent's own window, there is no pipe op and no `trade` verb, and moving a cutoff
            // EARLIER is refused in words. Additive — two columns, one nullable and one with a default —
            // so an older database gains them and every existing dataset keeps being served in full.
            Exec("ALTER TABLE dataset ADD COLUMN holdout_from TEXT;");
            Exec($"ALTER TABLE dataset ADD COLUMN evaluation_class TEXT NOT NULL DEFAULT '{Data.EvaluationClass.Research}';");
            // THE CAMPAIGN: A HOLDOUT, A STANDARD FIXED BEFORE THE WORK, AND A FINITE NUMBER OF ATTEMPTS.
            //
            // `docs/COUNCIL.md`:131-134: "registered submissions charged against a campaign-wide trial
            // budget that survives team replacement, with campaign renewal authorised by code so no new
            // campaign resets holdout access ... the scoring policy fixed before a campaign ... final
            // evaluation scarce because every verdict leaks".
            //
            // THE POLICY TEXT IS COPIED ONTO THE ROW, not referenced. A policy read from a constant at
            // judging time could change between the hypothesis and the verdict, and precommitment — that
            // the criteria were fixed before the outcome was known — is one of the four things :212 names
            // as unrecoverable afterwards. The sha beside it is what binds evidence to the standard.
            //
            // THE BUDGETS ARE COPIED TOO, off the owner's settings at open. A campaign's allowance is what
            // it was opened with, so a setting nudged half way through cannot move the standard under
            // evidence already collected.
            //
            // ONE OPEN CAMPAIGN PER HOLDOUT DATASET, and that is a PARTIAL UNIQUE INDEX rather than a
            // check in C#: two presses racing must not be able to make two. Renewal is the only way a
            // second campaign exists over one dataset — it closes the parent and opens a child carrying
            // `renewed_from`, the parent's holdout and the parent's policy — so the index is what makes
            // "renewal is the only route" true rather than merely intended.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_campaign(
              id                    INTEGER PRIMARY KEY AUTOINCREMENT,
              name                  TEXT NOT NULL,
              scoring_policy        TEXT NOT NULL,
              scoring_policy_sha256 TEXT NOT NULL,
              trial_budget          INTEGER NOT NULL,
              verdict_budget        INTEGER NOT NULL,
              holdout_dataset_id    INTEGER NOT NULL REFERENCES dataset(id),
              holdout_from          TEXT NOT NULL,
              opened_at             TEXT NOT NULL,
              renewed_from          INTEGER REFERENCES strategy_campaign(id),
              closed_at             TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_campaign_open_holdout
              ON strategy_campaign(holdout_dataset_id) WHERE closed_at IS NULL;
            """);
            // THE TRIAL: ONE ROW PER REGISTERED RESEARCH RUN, KEYED BY NOTHING AN AGENT CHOOSES.
            //
            // `docs/COUNCIL.md`:131: "registered submissions charged against a campaign-wide trial budget
            // that survives team replacement". The key is (campaign, version, run) and there is
            // DELIBERATELY no role column and no attempt column: a trial keyed by the attempt would make
            // a restart a fresh budget, which is the mutant this table was built against, and a trial
            // keyed by the role would let a replacement team start again. All three parts of the key are
            // content hashes or the app's own id, so the same program over the same bytes under the same
            // execution model is ONE trial however many times it is asked for, and a different window or
            // a different fee is a different trial because it is a different peek at the data.
            //
            // `kind` is the dataset's evaluation class AS IT STOOD when the run was registered, copied
            // rather than joined: a dataset reclassified later must not rewrite what past runs cost.
            // `charged` is the arithmetic that follows from it, written down so that a reader of one row
            // need not know the rule — a `fixture` run establishes plumbing only (:134) and costs nothing.
            //
            // Additive: one table and one index. An older database gains them empty, which reads as "no
            // campaign has been charged anything yet".
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_trial(
              campaign_id   INTEGER NOT NULL REFERENCES strategy_campaign(id),
              version_id    TEXT NOT NULL REFERENCES strategy_version(id),
              run_id        TEXT NOT NULL REFERENCES strategy_run(id),
              kind          TEXT NOT NULL,
              charged       INTEGER NOT NULL,
              registered_at TEXT NOT NULL,
              PRIMARY KEY(campaign_id, version_id, run_id)
            );
            CREATE INDEX IF NOT EXISTS ix_trial_charged ON strategy_trial(campaign_id, charged);
            """);
            // THE VERDICT, WRITTEN WHEN IT IS ASKED FOR AND NOT WHEN IT IS ANSWERED.
            //
            // `docs/COUNCIL.md`:134: "final evaluation scarce because every verdict leaks". A verdict is
            // computed over the holdout bars, and its answer — even one word of it — tells the research
            // process something about months it was never shown. So the charge is the REQUEST: a row here
            // is written before a single holdout bar is read, because a budget checked after the run has
            // already let the leak happen.
            //
            // Keyed (campaign, version): the same version's verdict is ONE verdict however many times it
            // is asked for, which is what lets a crash between the charge and the computation be
            // recovered rather than paid for twice. There is no role and no attempt here for the reason
            // `strategy_trial` has none.
            //
            // `holdout_from` is the cutoff as it stood when the verdict was charged — a record of what was
            // private when the answer was taken. (Since `U-holdout-later` a cutoff no longer moves while
            // its campaign judges from it, in either direction.)
            //
            // The verdict's OUTCOME is not here: the holdout run, the promotion record and the delivery
            // are `U-referee-2` at schema 15. This table is the budget and the precommitment, and it is
            // deliberately a seam rather than a stub that pretends to judge.
            //
            // Additive: one table. An older database gains it empty — no verdict has been asked for.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_verdict(
              campaign_id   INTEGER NOT NULL REFERENCES strategy_campaign(id),
              version_id    TEXT NOT NULL REFERENCES strategy_version(id),
              requested_at  TEXT NOT NULL,
              holdout_from  TEXT NOT NULL,
              PRIMARY KEY(campaign_id, version_id)
            );
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','14') ON CONFLICT(key) DO UPDATE SET value='14';");
        }

        if (have < 15)
        {
            // THE PROMOTION RECORD: ONE IMMUTABLE ROW, ADDRESSED BY EVERYTHING THE VERDICT RESTED ON.
            //
            // `docs/COUNCIL.md` rule 9: "Promotion needs app-computed evidence bound to code, parameters,
            // dependencies, data, evaluator, execution-and-cost model and scoring-policy versions — a
            // changed assumption invalidates the evidence that rested on it". Before this rung
            // `strategy_version` had no state at all: nothing said a version was promoted, refused or
            // invalidated, and the binding material that rule asks for was scattered across one
            // `strategy_run` row where nobody could compare it with anything.
            //
            // `id` IS THE BINDING. It is the SHA-256 of the nine columns between `version_id` and
            // `holdout_run_id`, in the order `PromotionRow.IdOf` spells them, so a second verdict over
            // identical evidence collides with the first rather than becoming a second record of one
            // judgement. An id minted from the clock is the mutant this table was built against.
            //
            // `verdict` and `reason` are NOT in the hash: they are a function of the nine facts that are
            // — the same run under the same policy cannot come out two ways — and ON CONFLICT DO NOTHING
            // makes the first answer stand.
            //
            // THERE IS NO `invalidated` COLUMN, and that is the point of the rule this table implements.
            // Whether a promotion still holds is computed at READ time (`Promotions.Standing`) from these
            // recorded hashes against the current facts. A column would make a version's truth depend on
            // a sweep having run, and the sweep that did not run is exactly the case the money path must
            // not get wrong.
            //
            // Written by the app alone, like `dataset`, `material`, `strategy_run` and `strategy_trial`:
            // one INSERT with ON CONFLICT DO NOTHING, no UPDATE, no DELETE, no pipe op and no `trade`
            // verb anywhere near it. Additive — one table and one index — and an older database gains it
            // empty, which reads correctly as "nothing has been judged here".
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_promotion(
              id                     TEXT PRIMARY KEY,
              version_id             TEXT NOT NULL REFERENCES strategy_version(id),
              campaign_id            INTEGER NOT NULL REFERENCES strategy_campaign(id),
              scoring_policy_sha256  TEXT NOT NULL,
              interpreter_build      TEXT NOT NULL,
              holdout_dataset_id     INTEGER NOT NULL REFERENCES dataset(id),
              holdout_dataset_sha256 TEXT NOT NULL,
              execution_model        TEXT NOT NULL,
              evaluator_version      TEXT NOT NULL,
              holdout_run_id         TEXT NOT NULL REFERENCES strategy_run(id),
              verdict                TEXT NOT NULL,
              reason                 TEXT NOT NULL,
              at                     TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_promotion_version ON strategy_promotion(version_id, at);
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','15') ON CONFLICT(key) DO UPDATE SET value='15';");
        }

        if (have < 16)
        {
            // THE CONSEQUENTIAL BOUNDARY, AND THE TWO SEALED ASSESSMENTS AT IT.
            //
            // `docs/COUNCIL.md`:59-65: the strongest model is spent only at boundaries the app fixes, and
            // there "both directors submit an assessment before either sees the other's; one bounded
            // challenge, one disposition, a deadline with a predetermined default, and code applies the
            // promotion and allocation policy so neither director can veto an eligible deployment
            // forever ... Deduplicate boundary events by entity and revision, so repeated proposals
            // cannot manufacture senior spend". None of that had any product code at all.
            //
            // `id` IS `kind:entity:revision` (`BoundaryIds.Of`), the same shape every id in
            // `MissionEventIds` has: a function of the FACT and of nothing about the attempt, the clock
            // or the process. That is the whole of the deduplication — the second raise of one proposal
            // collides with the row already here, writes nothing and buys nobody a turn. The UNIQUE
            // index says the key out loud beside it, so a later build that changed how the id is spelled
            // would break on the index rather than quietly open a second boundary over one revision.
            //
            // `default_disposition` IS WRITTEN AT OPEN AND NEVER AFTERWARDS. "A deadline with a
            // predetermined default" is precommitment: a default computed when the deadline expires is a
            // default chosen once the outcome is known. `disposed_by` records who applied it and today
            // there is exactly one possible value — `policy` — because no method, no pipe op and no
            // `trade` verb lets a director dispose a boundary at all.
            //
            // `boundary_submission` is what makes the seal the APP'S and not a director's discretion.
            // PRIMARY KEY(boundary_id, role, kind) refuses a second assessment from the same director
            // over the same boundary in SQL; the partial UNIQUE index refuses a second CHALLENGE over
            // the boundary from EITHER of them. The publication itself stays in `publication`, where
            // every other artifact is — this table records only which boundary it answers.
            //
            // Written by the app alone, like `dataset`, `material`, `mission_event` and
            // `strategy_promotion`: one INSERT with ON CONFLICT DO NOTHING per table, no UPDATE that an
            // agent can reach, no DELETE at all. Additive — two tables and three indexes — and an older
            // database gains them empty, which reads correctly as "no boundary has been opened here".
            Exec("""
            CREATE TABLE IF NOT EXISTS boundary_event(
              id                  TEXT PRIMARY KEY,
              kind                TEXT NOT NULL,
              entity              TEXT NOT NULL,
              revision            INTEGER NOT NULL,
              opened_at           TEXT NOT NULL,
              deadline_at         TEXT NOT NULL,
              default_disposition TEXT NOT NULL,
              evidence            TEXT NOT NULL,
              disposition         TEXT,
              disposed_at         TEXT,
              disposed_by         TEXT
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_boundary_key
              ON boundary_event(kind, entity, revision);
            CREATE INDEX IF NOT EXISTS ix_boundary_open
              ON boundary_event(disposition, deadline_at);

            CREATE TABLE IF NOT EXISTS boundary_submission(
              boundary_id    TEXT NOT NULL REFERENCES boundary_event(id),
              role           TEXT NOT NULL,
              kind           TEXT NOT NULL,
              publication_id TEXT NOT NULL REFERENCES publication(id),
              at             TEXT NOT NULL,
              PRIMARY KEY(boundary_id, role, kind)
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_boundary_one_challenge
              ON boundary_submission(boundary_id) WHERE kind='challenge';
            """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','16') ON CONFLICT(key) DO UPDATE SET value='16';");
        }

        // 16 IS `U-council-concurrent-2`, WHICH WAS IN FLIGHT BESIDE THIS UNIT. This rung was written
        // as `if (have < 17)` over a 16 that did not exist yet, exactly as 14 was written over a 13 that
        // did not, and landing 16 first cost it nothing but its position in the file: the two add only
        // their own tables and columns, so the ladder comes out 15-16-17 whichever order they land in.
        if (have < 17)
        {
            // THE VENUE, AND IT IS APP-OWNED DATA RATHER THAN SOMETHING AN AGENT FILLS IN.
            //
            // `docs/COUNCIL.md`:145,152 wants bars "with instrument increments" and a size "rounded
            // down to the increment, then the gateway's limits"; :95 wants calendars per connector AND
            // per instrument; :239 wants venue capabilities recorded before unattended real money.
            // Before this rung the word "venue" was in this build's comments and nowhere else, so the
            // increment a run rounded to was a number that arrived on the request and defaulted to 1 —
            // a whole Bitcoin on a pair whose step is 0.00001.
            //
            // THE ROWS ARE THE CATALOGUE'S AND THE MIGRATION SEEDS NOTHING. `VenueCatalog` ships them
            // and `venues.json` overrides them (`docs/DECISIONS.md`:73-78, the `runtimes.json` pattern);
            // `VenueStore.Sync` writes the table from that. A migration that INSERTed the shipped rows
            // would be a vendor fact frozen into a database nobody can correct with a one-line edit,
            // which is the thing that pattern exists to prevent.
            //
            // `verified` is the honest column: 0 means nothing in this build has confirmed these
            // numbers against the venue's own instrument definition. The row is still served — as
            // unverified — and the caller that would have to turn it into a SIZE is the one that
            // refuses. `source` is who said so and `recorded_at` is when, nullable because a file that
            // did not say must read as an unknown rather than as the epoch.
            //
            // There is no fee column and no minimum-notional column. `docs/COUNCIL.md` is silent on a
            // fee table and :155 keeps fees DECLARED per backtest; a fee read out of a catalogue would
            // put a number nobody measured into a result and let it read as a measurement.
            Exec("""
            CREATE TABLE IF NOT EXISTS venue(
              id            TEXT PRIMARY KEY,
              display_name  TEXT NOT NULL,
              calendar_kind TEXT NOT NULL,
              source        TEXT NOT NULL,
              recorded_at   TEXT,
              verified      INTEGER NOT NULL DEFAULT 0
            );
            CREATE TABLE IF NOT EXISTS venue_instrument(
              venue_id           TEXT NOT NULL REFERENCES venue(id),
              symbol             TEXT NOT NULL,
              tick_size          TEXT NOT NULL,
              quantity_increment TEXT NOT NULL,
              source             TEXT NOT NULL,
              recorded_at        TEXT,
              verified           INTEGER NOT NULL DEFAULT 0,
              PRIMARY KEY(venue_id, symbol)
            );
            """);

            // THE DATASET NAMES ITS VENUE AND ITS INSTRUMENT, and both are COPIED onto the row rather
            // than joined to the catalogue. A dataset's venue is a fact about the bytes that were
            // collected, and a catalogue edited next month must not be able to rewrite what last
            // month's evidence was collected from — the reading `strategy_trial.kind` already takes.
            // No foreign key for the same reason: a venue removed from `venues.json` must not be able
            // to make an existing dataset unwritable or its row a dangling reference.
            //
            // Nullable, because a row can genuinely have neither: a dataset collected by something that
            // did not record one reads as an unknown and is REFUSED an increment rather than given a
            // default. Every row that exists TODAY was written by the Binance collector, which is what
            // the backfill says — it is a statement about rows this build can account for, not a
            // default applied to whatever arrives later.
            Exec("ALTER TABLE dataset ADD COLUMN venue_id TEXT;");
            Exec("ALTER TABLE dataset ADD COLUMN instrument_symbol TEXT;");
            Exec($"UPDATE dataset SET venue_id='{Data.VenueCatalog.BinanceSpot}' WHERE venue_id IS NULL;");
            Exec("UPDATE dataset SET instrument_symbol=pair WHERE instrument_symbol IS NULL;");

            // WHERE A RUN'S INCREMENT CAME FROM, beside the run it decided. The four declared numbers
            // are already on the row in `execution_model` and are what the run id hashes; this says
            // whether the increment in them was the caller's own or was read out of the catalogue, and
            // which row it was read from. It is deliberately NOT in the hash — see
            // `ExecutionModel.Canonical` — because a run's identity is the model it ran under and not
            // the provenance of how that model was assembled, and folding it in would move every run id
            // this installation has already recorded.
            Exec("ALTER TABLE strategy_run ADD COLUMN increment_source TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','17') ON CONFLICT(key) DO UPDATE SET value='17';");
        }

        if (have < 18)
        {
            // WHAT THE SOURCE DECLARED, AND WHAT THE NORMALISER COUNTED. Three columns, and the split
            // between them is the point: the first two are a SOURCE's statements about itself and the
            // third is a measurement of the file this build wrote.
            //
            // `docs/COUNCIL.md`:164-172 names a second source — Revolut X public candles, five
            // minutes, a ninety-day target, actual depth recorded, and "a candle WITHOUT volume is
            // midpoint-derived and is flagged as such, never as trade evidence". Before this rung the
            // interval a dataset could be of and the depth a collection could target were constants in
            // `BinanceArchive`, so a row for such a source would have read `1m` over twelve months: a
            // provenance record of a collection that never happened.
            //
            // THERE IS NO `coverage_actual_days` COLUMN. The actual depth is the span between
            // `first_bar` and `last_bar`, which are already on the row, and two columns that can
            // disagree about one fact are two facts — the one nobody re-measures is the one that drifts.
            //
            // `source_carries_volume` defaults to 1 and `midpoint_bars` to 0, and for every row that
            // exists today that is not a default but the truth: all of them were written by the Binance
            // collector, whose archive publishes a traded volume on every kline. `coverage_target_days`
            // is backfilled with twelve months stated in days for the same reason — it is a statement
            // about rows this build can account for, not a value applied to whatever arrives later.
            Exec("ALTER TABLE dataset ADD COLUMN coverage_target_days INTEGER;");
            Exec("ALTER TABLE dataset ADD COLUMN source_carries_volume INTEGER NOT NULL DEFAULT 1;");
            Exec("ALTER TABLE dataset ADD COLUMN midpoint_bars INTEGER NOT NULL DEFAULT 0;");
            Exec($"UPDATE dataset SET coverage_target_days={Data.BinanceCandleSource.TwelveMonthsInDays} "
                 + "WHERE coverage_target_days IS NULL;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','18') ON CONFLICT(key) DO UPDATE SET value='18';");
        }

        if (have < 19)
        {
            // WHAT THE PROGRAM DECLARED ABOUT TIME AT EXECUTION, ON THE VERSION AND ON THE VERDICT.
            //
            // `docs/COUNCIL.md`:96-97, verbatim: "A promoted strategy declares its timeframe, its
            // required data freshness and its maximum decision age, and the runner checks them again
            // when the intent reaches execution". Before this rung `strategy_version` had no timeframe
            // at all — the only age anything on the money path knew was a QUOTE's, 30 seconds of it
            // (`GatewayOptions.MaxQuoteAge`) — so rule 1's freshness gate and :33's "never a late
            // trade" had nothing to read and no implementation.
            //
            // WHOLE SECONDS IN AN INTEGER COLUMN, which is the spelling `StrategyCanonical` hashes:
            // the number in the row and the number inside `strategy_version.id` are one number, and a
            // bound compared against a wall clock on the money path is never re-parsed from text.
            //
            // NULLABLE, AND NOT BACKFILLED, which is the opposite of what the schema 17 and 18 rungs
            // did with `venue_id` and `coverage_target_days`. Those two backfilled a value this build
            // can account for — every existing row WAS collected by the Binance collector at twelve
            // months. Here there is no such fact: the language could not spell a bound when these rows
            // were written, so every one of them declared none, and writing a default in would invent
            // a gate the submitted program never asked for. Null means "declared none" and the
            // dispatcher has nothing to refuse on, which is the truth about those versions.
            //
            // ON THE PROMOTION AS WELL AS ON THE VERSION, because :35 makes a changed assumption
            // invalidate the evidence that rested on it, and the bound a verdict was taken under is
            // one of those assumptions. They are NOT in `PromotionRow.IdOf`'s nine facts: a changed
            // bound is already a different `version_id`, so the tuple binds them once already.
            //
            // Additive — six columns, no table, no index — and an older database gains them null.
            Exec("ALTER TABLE strategy_version ADD COLUMN timeframe INTEGER;");
            Exec("ALTER TABLE strategy_version ADD COLUMN data_freshness INTEGER;");
            Exec("ALTER TABLE strategy_version ADD COLUMN max_decision_age INTEGER;");
            Exec("ALTER TABLE strategy_promotion ADD COLUMN timeframe INTEGER;");
            Exec("ALTER TABLE strategy_promotion ADD COLUMN data_freshness INTEGER;");
            Exec("ALTER TABLE strategy_promotion ADD COLUMN max_decision_age INTEGER;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','19') ON CONFLICT(key) DO UPDATE SET value='19';");
        }

        if (have < 20)
        {
            // THE CAPITAL ALLOCATION: WHAT A PROMOTED VERSION MAY TRADE, AND WHICH ONE CAUSED AN ORDER.
            //
            // `docs/COUNCIL.md`:56-57 puts the capital allocator among the things that are "code and
            // never a role"; :14-15 makes every order pass a code-enforced CAPITAL gate; :32-33 lets
            // only a promoted version execute. Before this rung no line of `src` allocated capital at
            // all — the only thing called an allocation was the AI budget's split between roles — and
            // nothing on the order path read `Promotions.Standing`. A promoted version and a quantity
            // the gateway would allow had nothing binding them.
            //
            // `id` IS THE BINDING, the same way `strategy_promotion.id` is: the SHA-256 of the seven
            // columns between `version_id` and `effective_from`, in the order `AllocationRow.IdOf`
            // spells them. `effective_to`, `reason` and `at` are NOT in it — they are the account of
            // the decision and not the decision — and ON CONFLICT DO NOTHING makes the first row
            // stand. An id minted from the clock is the mutant this table was built against: one
            // decision, two rows, and no way to say which one the gateway was enforcing.
            //
            // THERE IS NO UPDATE AND NO DELETE. A ceiling is lowered or withdrawn by recording a
            // FRESH allocation from a later instant, and `Allocations.StandingForLive` answers with the
            // newest row in force. A limit its subject could edit is not a limit, and a capital
            // decision that can be moved after the outcome is known is not a record
            // (`docs/COUNCIL.md`:210-212, provenance and precommitment).
            //
            // THE FOREIGN KEYS ARE THE POINT OF THE TABLE. An allocation must name a version that
            // exists and the promotion that made it eligible; an allocation of capital to nothing is
            // the row this design cannot be allowed to hold. Whether that promotion still STANDS is a
            // read-time question and is deliberately not a column here, for the reason
            // `strategy_promotion` has no `invalidated` column.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_allocation(
              id             TEXT PRIMARY KEY,
              version_id     TEXT NOT NULL REFERENCES strategy_version(id),
              promotion_id   TEXT NOT NULL REFERENCES strategy_promotion(id),
              policy_version TEXT NOT NULL,
              max_quantity   TEXT NOT NULL,
              max_notional   TEXT,
              currency       TEXT NOT NULL,
              effective_from TEXT NOT NULL,
              effective_to   TEXT,
              reason         TEXT NOT NULL,
              at             TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_allocation_version
              ON strategy_allocation(version_id, effective_from);
            """);

            // AND WHAT AN ORDER WAS PLACED UNDER, ON THE ORDER'S OWN ROW. Two columns rather than a
            // field inside `parameters`, because `parameters` is a blob: re-deriving the attribution
            // from it would let a rewritten blob re-attribute an order that has already been sent, and
            // :210-211 is exactly about provenance that cannot be reconstructed afterwards.
            //
            // NO FOREIGN KEY, deliberately, and this is the opposite reading from the table above. An
            // execution request is a record of something that may already have reached a broker; a
            // version or an allocation removed from this installation later must not be able to make an
            // existing order row unreadable or its reference dangling. The reading `dataset.venue_id`
            // takes at schema 17, for the same reason.
            //
            // Nullable and NOT backfilled. No order this installation has ever placed named a version —
            // nothing could, until this rung — so every existing row genuinely has none, and a default
            // would attribute a sent order to a decision nobody made.
            Exec("ALTER TABLE execution_request ADD COLUMN strategy_version_id TEXT;");
            Exec("ALTER TABLE execution_request ADD COLUMN allocation_id TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','20') ON CONFLICT(key) DO UPDATE SET value='20';");
        }

        if (have < 21)
        {
            // EVOLUTION: A VERSION'S DECLARED PARENT.
            //
            // `docs/COUNCIL.md`:201, "evolution adds versioned parentage, comparable trials,
            // exploration and bounded replacement". Before this rung the only lineage in the product
            // was `strategy_campaign.renewed_from`: a variant of a promoted program was a fresh hash
            // related to nothing at all, so the trial budget it was charged against was whichever
            // campaign it happened to be run under, untouched.
            //
            // DECLARED BY THE SUBMITTER AND NEVER INFERRED (`StrategyVersionRow.ParentVersionId`), and
            // OUTSIDE the version's own hash. `strategy_version.id` is a hash over what the program
            // MEANS; folding a parent into it would make the same twelve lines two versions depending
            // on what their submitter said about where they came from, and every run, trial and verdict
            // already charged against the first would be evidence about a row nobody can find. So
            // parentage never moves an id, and `RecordVersion`'s ON CONFLICT DO NOTHING means the first
            // declaration is the one that stands.
            //
            // THE SELF REFERENCE IS THE POINT OF THE COLUMN. A parent that this installation does not
            // hold is a parentage claim about nothing, and a count taken over such an ancestry is a
            // count over an invention — so it is unwritable rather than merely unwritten, the reading
            // `strategy_allocation`'s two foreign keys take. ADD COLUMN can carry a REFERENCES clause
            // only with a NULL default, which is exactly what is wanted here: NULL is "declared none",
            // which is what every row written before this rung genuinely did.
            //
            // Additive — one nullable column, NOT backfilled — and an older database gains it null,
            // which reads correctly as "every version this installation holds is its own root".
            Exec("ALTER TABLE strategy_version ADD COLUMN parent_version_id TEXT REFERENCES strategy_version(id);");

            // COMPARABLE TRIALS: WHICH CAMPAIGN A TRIAL WAS CHARGED TO, beside which one it peeked at.
            //
            // `campaign_id` is the PEEK — whose held-back months this run read up to. `charged_to` is
            // the COST — which family of versions paid for it. They are one number for a version that
            // declared no parent, and they differ for a variant: a child is charged to the campaign
            // lineage its ancestry is already being charged to (`CampaignStore.ChargedCampaignFor`), so
            // a family cannot buy itself an untouched trial budget by submitting a new hash against a
            // second dataset. `TrialsCharged` counts a row under either number, which means the run's
            // own campaign is still counted exactly as it was and the second ceiling can only tighten.
            //
            // BACKFILLED to `campaign_id`, which is the opposite reading from `parent_version_id` above
            // and is right for the same reason the schema 17 rung backfilled a venue: there is a
            // knowable fact here. Every trial registered before this rung WAS charged to its own
            // campaign — there was no ancestry in this product to charge one anywhere else — so leaving
            // it null would make a knowable past read as an unknown.
            Exec("ALTER TABLE strategy_trial ADD COLUMN charged_to INTEGER REFERENCES strategy_campaign(id);");
            Exec("UPDATE strategy_trial SET charged_to=campaign_id WHERE charged_to IS NULL;");
            Exec("CREATE INDEX IF NOT EXISTS ix_trial_charged_to ON strategy_trial(charged_to, charged);");

            // THE EXPLORATION RESERVE, AND WHICH POT A TRIAL CAME OUT OF.
            //
            // `docs/COUNCIL.md`:220 asks for "exploration and diversity budgets". A campaign's trial
            // budget becomes two pots that SUM to it: the reserve, for versions with no declared parent
            // or one nothing has promoted, and the rest, for refinements of something already judged
            // worth capital. Two pots rather than one cap on each, so that declaring a parent moves a
            // trial from one pot to the other and creates no allowance — a submitter cannot widen a
            // campaign by claiming an ancestry, whatever it claims.
            //
            // `exploration` IS COPIED ONTO THE TRIAL as the question stood at registration, exactly as
            // `kind` is: a parent promoted next month must not reclassify what a trial made last month
            // cost, because a count that moves under a promotion is a budget the process being measured
            // can move.
            //
            // BOTH BACKFILLED, and to the only values that are true of the rows that exist. Every
            // campaign written before this rung had no reserve declared, which IS its whole trial budget
            // set aside for exploration — no version could declare a parent, so every trial any of them
            // registered was an exploration. Leaving the reserve at 0 would refuse the next research run
            // of every installation that upgrades.
            Exec("ALTER TABLE strategy_campaign ADD COLUMN exploration_budget INTEGER NOT NULL DEFAULT 0;");
            Exec("UPDATE strategy_campaign SET exploration_budget=trial_budget;");
            Exec("ALTER TABLE strategy_trial ADD COLUMN exploration INTEGER NOT NULL DEFAULT 0;");
            Exec("UPDATE strategy_trial SET exploration=1;");

            // THE DIRECTORS ARE EVALUATED TOO.
            //
            // `docs/COUNCIL.md`:225: "the directors' own recommendations, forecasts and timeliness are
            // recorded against declared baselines". Before this rung a `boundary_submission` recorded
            // WHICH boundary a publication answered and nothing about what it said, so none of those
            // three nouns had a column anywhere.
            //
            // `recommendation` and `baseline` are the DIRECTOR'S OWN DECLARATIONS, read off the
            // assessment as whole lines from two closed vocabularies (`BoundaryDeclaration`) and sealed
            // with it. `review_baseline` is the APP'S measurement of the same subject at the registered
            // review time, written by `ApplyDue` in the same UPDATE as the disposition. Two instants,
            // both frozen: a forecast measured against a reading taken at review would be a forecast
            // measured against itself, and every one of them would read correct.
            //
            // All three nullable and NOT backfilled. No assessment written before this rung declared
            // anything, and no boundary settled before it measured anything, so NULL is the truth about
            // those rows — a default would invent a recommendation nobody made.
            Exec("ALTER TABLE boundary_submission ADD COLUMN recommendation TEXT;");
            Exec("ALTER TABLE boundary_submission ADD COLUMN baseline TEXT;");
            Exec("ALTER TABLE boundary_event ADD COLUMN review_baseline TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','21') ON CONFLICT(key) DO UPDATE SET value='21';");
        }

        if (have < 22)
        {
            // WHICH PLATFORM A FILL HAPPENED ON — `U-scope-identity`, REVIEW 2026-09-16 finding 2.
            //
            // The fill ledger is the ruler every money figure in this product is measured with, and
            // until this rung it was scoped to NOTHING: `LedgerPnl` handed `Since()` — every row in
            // the table — to `Pnl.Compute`, which keyed its average-cost book by SYMBOL alone. One
            // database that has seen two accounts, or one account on two platforms, produced ONE
            // figure out of all of them, and that figure is what the daily loss budget closes a day
            // on. Both directions were live: a second account's loss closed an account that had never
            // traded, and a second account's PROFIT netted off a real loss so the budget never fired.
            // `account_id` was always on the row; the platform was nowhere, and an account id is
            // unique only within a platform.
            //
            // NULLABLE AND NOT BACKFILLED, which is the opposite of the 17 and 18 rungs and right for
            // the opposite reason. There is no knowable answer here: a row written before this rung
            // was written by whichever connector that installation was running at the time, and this
            // build cannot tell which — a database that has only ever seen one platform and one that
            // switched look identical from inside. A backfill to the CURRENT connector would attribute
            // another platform's fills to this one, which is the defect with a migration in front of
            // it. Such a row belongs to no pair and is reported as an unattributed fill beside the
            // figure, never netted into it (`Pnl.UnattributedFills`).
            Exec("ALTER TABLE fill ADD COLUMN connector TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','22') ON CONFLICT(key) DO UPDATE SET value='22';");
        }

        if (have < 23)
        {
            // THE SECOND STANDARD A CAMPAIGN FIXES AT OPEN — `U-paper-verdict`.
            //
            // `docs/PRINCIPLES.md` § Evidence asks that acceptance of a program, a favourable
            // HISTORICAL verdict, eligibility for paper observation and eligibility for live capital be
            // four distinct meanings, and that "forward paper evidence cannot be required before the
            // very first paper run that produces it". Before this rung a campaign fixed ONE standard
            // (`scoring_policy`), whose first clause refuses every version frozen after the cutoff on
            // the date — so a favourable historical verdict had no word to be recorded under and the
            // first paper run was unreachable.
            //
            // A SEPARATE TEXT WITH A SEPARATE HASH, not a relaxation of the one beside it. The referee
            // writes the sha of whichever policy produced the answer onto the promotion, and
            // `Promotions.Standing` re-checks it there, so a paper verdict cannot read as having met the
            // standard the campaign precommitted to and a rewrite of either text withdraws only the
            // verdicts taken under that one.
            //
            // BACKFILLED to the build's own `CampaignPolicy.PaperV1`, and this is the ONE backfill this
            // rung makes. It is the 17 and 21 reading rather than the 22 one: there is a knowable fact
            // here. No campaign written before this rung fixed a second standard, because no second
            // standard existed for any of them to fix, so pinning the build's own is the truth about
            // those rows — while leaving the column empty would refuse a paper verdict on every
            // campaign of every installation that upgrades, which is a migration that silently retires
            // the whole reason for the rung.
            Exec("ALTER TABLE strategy_campaign ADD COLUMN paper_policy TEXT NOT NULL DEFAULT '';");
            Exec("ALTER TABLE strategy_campaign ADD COLUMN paper_policy_sha256 TEXT NOT NULL DEFAULT '';");
            Exec($"UPDATE strategy_campaign SET paper_policy='{Lit(CampaignPolicy.PaperV1)}', "
                 + $"paper_policy_sha256='{Lit(CampaignPolicy.Sha256Of(CampaignPolicy.PaperV1))}';");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','23') ON CONFLICT(key) DO UPDATE SET value='23';");
        }

        if (have < 24)
        {
            // FORWARD BARS: THE MINUTES THIS INSTALLATION COLLECTED ITSELF — `U-forward-bars`.
            //
            // `docs/PRINCIPLES.md`:65 requires forward paper observation, and before this rung the
            // only market data in this product was HISTORY: twelve months of a vendor's archive,
            // fetched once by the owner's press and frozen. An advancing market was nowhere. A paper
            // run over the archive is a re-run of last year; the arrow `manager-prompt.md` § 5 asks
            // for needs a bar that did not exist a minute ago.
            //
            // THREE TABLES BECAUSE THERE ARE THREE DIFFERENT FACTS, and merging any two of them
            // would destroy the one thing forward data has instead of a checksum.
            //
            // `forward_fetch` IS THE PROVENANCE AND IT IS WRITTEN WHETHER OR NOT ANYTHING ARRIVED.
            // An archive file carries the vendor's published SHA-256 beside it; a live window
            // carries none and can carry none, because the window did not exist when a sidecar for
            // it would have been signed. What stands in its place is the ATTEMPT: the URL asked for,
            // the instant it was asked, the instant the answer was in hand, the status and the hash
            // of the body THIS BUILD computed. `body_sha256` is never a vendor's hash and is never
            // reported as one — it proves the body has not changed since, which is a different claim
            // from proving it is what the vendor meant to publish, and this database has kept those
            // two apart since schema 17 (`dataset_file.published_sha256`).
            //
            // `forward_bar` IS KEYED (source, symbol, open_time) AND THE FIRST READING STANDS. The
            // store inserts ON CONFLICT DO NOTHING, so a re-fetch of a minute already held cannot
            // overwrite it and a re-fetch that DISAGREES is counted on the fetch's note instead.
            // `INSERT OR REPLACE` is the mutant this key was chosen against: the vendor would then
            // be able to edit evidence a research run had already been served, after the fact and
            // with nothing in the record saying so. `received_at` is on the BAR and not only on the
            // fetch so a reader can check the closure claim itself — every row's close_time precedes
            // its own received_at — without trusting that the collector checked.
            //
            // `forward_gap` RECORDS WHAT IS NOT THERE, keyed on the run's first missing minute so a
            // hole seen twice is one row. Nothing fills a gap: no interpolation, no carried-forward
            // price, no invented volume. `dataset.gaps` counts the same absence for the archive and
            // is likewise a count and never a repair.
            //
            // NO HOLDOUT COLUMN, deliberately. A holdout is a cutoff the owner set on a frozen
            // dataset, and what holds a forward bar back is every dataset's holdout window, read off
            // the dataset ledger at read time (`ForwardBarStore.Window`, U-bar-holdout) — not a
            // column here. (This comment once said every forward bar post-dates every freeze; a
            // Download taken after the collector ran breaks that.) And the reverse is what matters:
            // these bars are NOT evaluation evidence, which is said in words on every surface that
            // serves them rather than enforced by a column that would imply they could be.
            Exec("""
            CREATE TABLE IF NOT EXISTS forward_fetch(
              id            INTEGER PRIMARY KEY AUTOINCREMENT,
              source        TEXT NOT NULL,
              symbol        TEXT NOT NULL,
              url           TEXT NOT NULL,
              requested_at  TEXT NOT NULL,
              received_at   TEXT NOT NULL,
              http_status   INTEGER,
              bars          INTEGER NOT NULL,
              first_open    TEXT,
              last_open     TEXT,
              body_sha256   TEXT,
              note          TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_forward_fetch_series
              ON forward_fetch(source, symbol, received_at);

            CREATE TABLE IF NOT EXISTS forward_bar(
              source      TEXT NOT NULL,
              symbol      TEXT NOT NULL,
              open_time   TEXT NOT NULL,
              open        TEXT NOT NULL,
              high        TEXT NOT NULL,
              low         TEXT NOT NULL,
              close       TEXT NOT NULL,
              volume      TEXT NOT NULL,
              close_time  TEXT NOT NULL,
              received_at TEXT NOT NULL,
              fetch_id    INTEGER NOT NULL REFERENCES forward_fetch(id),
              PRIMARY KEY(source, symbol, open_time)
            );

            CREATE TABLE IF NOT EXISTS forward_gap(
              source       TEXT NOT NULL,
              symbol       TEXT NOT NULL,
              from_open    TEXT NOT NULL,
              to_open      TEXT NOT NULL,
              bars_missing INTEGER NOT NULL,
              seen_at      TEXT NOT NULL,
              PRIMARY KEY(source, symbol, from_open)
            );
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','24') ON CONFLICT(key) DO UPDATE SET value='24';");
        }

        if (have < 25)
        {
            // THE OWNER'S ONE GRANT OF BOUNDED PAPER EXPERIMENTATION — `U-paper-envelope`.
            //
            // `docs/PRINCIPLES.md` § Evidence asks that "eligibility for paper observation" and
            // "eligibility for live capital" be different meanings, and adds that "forward paper
            // evidence cannot be required before the very first paper run that produces it". Rung 23
            // gave a version the word `paper_eligible`; nothing could act on it. A paper allocation had
            // nowhere to come from that was not a press per version, and a press per version is the
            // ceremony `docs/PRINCIPLES.md` § boundary reserves for LIVE capital.
            //
            // `id` IS THE BINDING, the way `strategy_allocation.id` and `strategy_promotion.id` are:
            // the SHA-256 of the nine facts `PaperEnvelopeRow.IdOf` spells, in that order. `reason` is
            // not in it — the account of the decision and not the decision — and neither is
            // `withdrawn_at`, which is a LATER decision about this row and would otherwise make taking
            // a grant back mint a second grant.
            //
            // `withdrawn_at` IS THE ONE UPDATABLE COLUMN IN THIS TABLE and it only ever takes
            // permission away. `Envelopes.Withdraw` writes it under `WHERE withdrawn_at IS NULL`, so it
            // is write-once by the statement rather than by a rule the caller keeps, and the instant
            // the owner took permission back cannot be moved afterwards.
            //
            // NO FOREIGN KEY TO ANYTHING. A connector id and an account id are a PLATFORM's names for
            // itself and this database holds no table of either; `strategy_allocation.envelope_id`
            // below points HERE and not the other way about, so a grant is writable before any version
            // exists to spend it — which is the order the owner actually does this in.
            Exec("""
            CREATE TABLE IF NOT EXISTS paper_envelope(
              id              TEXT PRIMARY KEY,
              connector_id    TEXT NOT NULL,
              account_id      TEXT NOT NULL,
              symbol          TEXT NOT NULL,
              currency        TEXT NOT NULL,
              max_quantity    TEXT NOT NULL,
              max_notional    TEXT,
              max_deployments INTEGER NOT NULL,
              granted_at      TEXT NOT NULL,
              expires_at      TEXT NOT NULL,
              reason          TEXT NOT NULL,
              withdrawn_at    TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_envelope_account
              ON paper_envelope(connector_id, account_id, granted_at);
            """);

            // AND WHAT AN ALLOCATION IS AN ALLOCATION *OF*: FIVE COLUMNS THAT SAY LIVE OR PAPER, AND
            // WHERE.
            //
            // Before this rung `strategy_allocation` was one kind of thing — the owner's own capital,
            // behind a promoted version, applying wherever the gateway happened to be pointed. The
            // paper arrow needs a second kind that the app itself may write, and the two must not be
            // able to be mistaken for one another on the money path: `scope` is what
            // `Allocations.StandingForLive` and `StandingForPaper` split on, and `connector_id`, `mode`
            // and `account_id` are what stop a paper row written for one platform, mode and account
            // authorising anything on another. `envelope_id` is the grant it was written under, which
            // is what makes withdrawing that grant stop every row beneath it at once.
            //
            // ALL FIVE NULLABLE AND NOT BACKFILLED WITH 'paper', obviously — but also not backfilled
            // with anything at all, and NULL is READ as live (`AllocationRow.EffectiveScope`). Every
            // allocation row any installation holds was written by `TradingGateway.Allocate`, which is
            // the owner's own two presses on the Safety page, and an owner's press is never a paper
            // grant. This is the 22 reading rather than the 17/21 one in form and the 17/21 one in
            // substance: there is no column to fill in, because the absence of a scope IS the answer,
            // and a rung that wrote 'live' into them would be a migration restating a fact the reader
            // already knows in a place a later writer could disagree with.
            //
            // NO FOREIGN KEY ON `envelope_id`, for the reason `execution_request` has none on
            // `allocation_id`: an allocation is a record of a decision that may already have been
            // acted on, and a grant removed from this installation later must not make an existing
            // allocation row unreadable. Whether the envelope still STANDS is a read-time question
            // (`Envelopes.Standing`) and is deliberately not a column here.
            Exec("ALTER TABLE strategy_allocation ADD COLUMN scope TEXT;");
            Exec("ALTER TABLE strategy_allocation ADD COLUMN connector_id TEXT;");
            Exec("ALTER TABLE strategy_allocation ADD COLUMN mode TEXT;");
            Exec("ALTER TABLE strategy_allocation ADD COLUMN account_id TEXT;");
            Exec("ALTER TABLE strategy_allocation ADD COLUMN envelope_id TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','25') ON CONFLICT(key) DO UPDATE SET value='25';");
        }

        if (have < 26)
        {
            // THE PAPER DEPLOYMENT: WHAT IS ACTUALLY BEING RUN FORWARD — `U-deployment`.
            //
            // `manager-prompt.md` § 5 asks for "an explicit app-owned execution identity with lineage
            // back to the deployment and the research", and for "persisted progress and unresolved
            // operations so restart, replay, replacement or cancellation cannot duplicate exposure".
            // Before this rung an allocation said what a version MAY do and nothing at all said that
            // it is doing it: a restart had no progress to resume, a replacement had nothing to wait
            // for, and an operation that was sent and never answered belonged to no run.
            //
            // TWO TABLES BECAUSE THERE ARE TWO DIFFERENT FACTS. `strategy_deployment` is the RUN —
            // seven identity facts, a state and a cursor. `deployment_op` is one INTENDED operation,
            // written before it is dispatched and settled only on a definite answer. Merging them
            // would put the progress of a run in the same row as the run, which is the shape that
            // makes "an order this app cannot account for" unwritable.
            //
            // `strategy_deployment.id` IS THE BINDING, the way `strategy_allocation.id` and
            // `paper_envelope.id` are: the SHA-256 of the seven facts `StrategyDeploymentRow.IdOf`
            // spells, in that order. The state, the cursor, the reasons and the two later instants are
            // OUTSIDE it — they are what happened to the deployment and not what it is, exactly as
            // `effective_to` is outside an allocation's id and `withdrawn_at` outside an envelope's.
            //
            // THE SEVEN IDENTITY COLUMNS ARE IMMUTABLE AND NO STATEMENT IN `DeploymentStore` UPDATES
            // ONE. A platform, mode or account that moves SUSPENDS the deployment; it never retargets
            // it. A deployment whose account could be rewritten is a deployment whose fills are
            // attributable to nothing, which is `docs/COUNCIL.md`:210-211 arriving from the other side.
            //
            // `cursor_open_time` IS NULLABLE AND NULL AT THE START, and it is the last bar whose
            // operations ALL resolved rather than the last bar seen. A bar carrying an operation this
            // app cannot account for is a bar the deployment has not finished, and a cursor past it
            // would be the software deciding that an unresolved order did not happen.
            //
            // NO FOREIGN KEY TO `strategy_allocation` OR TO `paper_envelope`, for the reason
            // `strategy_allocation.envelope_id` has none: a deployment is a record of something that
            // may already have been acted on, and a ledger row removed from this installation later
            // must not make it unreadable. Whether the allocation and the grant still STAND is a
            // read-time question and deliberately not a column here.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_deployment(
              id               TEXT PRIMARY KEY,
              version_id       TEXT NOT NULL,
              allocation_id    TEXT NOT NULL,
              envelope_id      TEXT NOT NULL,
              connector_id     TEXT NOT NULL,
              account_id       TEXT NOT NULL,
              symbol           TEXT NOT NULL,
              mode             TEXT NOT NULL,
              state            TEXT NOT NULL,
              cursor_open_time TEXT,
              started_at       TEXT NOT NULL,
              suspended_reason TEXT,
              ended_at         TEXT,
              end_reason       TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_deployment_allocation
              ON strategy_deployment(allocation_id, started_at);
            CREATE INDEX IF NOT EXISTS ix_deployment_envelope
              ON strategy_deployment(envelope_id, state);
            """);

            // AND THE WRITE-AHEAD OPERATION LEDGER. `request_id` is the PRIMARY KEY and it is the
            // gateway's own request id — the same string `execution_request.request_id` holds and the
            // same string that goes onto the broker order as `TA-<id>`. One key for the two tables is
            // what makes "this operation became that order" a join rather than a guess, and it is what
            // makes a re-plan after a restart collapse onto the row that is already there instead of
            // sending a second order: `Deployments.Plan` and `ExecutionRequestStore.TryCreate` both
            // insert ON CONFLICT DO NOTHING under it.
            //
            // THE REFERENCE TO `strategy_deployment` IS REAL, unlike the two the table above does not
            // have, and the direction is the reason: an operation with no deployment is not a record
            // this app could act on at all, whereas a deployment whose grant was later removed is
            // still the account of orders that were sent.
            //
            // `intent` IS THE `PlaceIntent` AS JSON and it is what would be dispatched, written down
            // BEFORE anything is. It is the same blob `execution_request.parameters` carries, in the
            // same shape, so a planned operation and the order it becomes are comparable.
            Exec("""
            CREATE TABLE IF NOT EXISTS deployment_op(
              request_id    TEXT PRIMARY KEY,
              deployment_id TEXT NOT NULL REFERENCES strategy_deployment(id),
              bar_open_time TEXT NOT NULL,
              kind          TEXT NOT NULL,
              intent        TEXT NOT NULL,
              state         TEXT NOT NULL,
              answer        TEXT,
              created_at    TEXT NOT NULL,
              resolved_at   TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_deployment_op_bar
              ON deployment_op(deployment_id, bar_open_time, state);
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','26') ON CONFLICT(key) DO UPDATE SET value='26';");
        }

        if (have < 27)
        {
            // THE JUDGE'S COST MODEL, PINNED BY EACH CAMPAIGN — `U-cost-model`.
            //
            // `docs/EDGE-FACTORY.md` § 4.5 asks for one app-owned venue cost model, pinned at campaign
            // open. Before this rung `trade verdict` passed no model and the referee fell back to the
            // frictionless one — a step of a whole unit — so on a pair priced in tens of thousands every
            // verdict was `no-trade` and still spent a judgement.
            //
            // TWO COLUMNS, THE TEXT AND ITS HASH, the shape `scoring_policy` and `paper_policy` already
            // have and for the same reason: what a campaign is judged under is copied onto its row when
            // it opens and never updated, so nothing edited later — the fee table, the venue catalogue,
            // the owner's judge capital — can move the standard under evidence already collected.
            // `CampaignStore.Renew` carries both.
            //
            // NULLABLE AND NOT BACKFILLED, and that is the rule rather than a gap. A campaign opened
            // before this rung pinned nothing, and which judge it keeps depends on facts read at the
            // moment it is next asked for a verdict: a lineage that already charged one was judged
            // frictionless and keeps that judge ("legacy frictionless judge"), and one that never charged
            // one is pinned from its dataset's venue at its first verdict, inside the transaction that
            // charges it — refused before charging when the step is unconfirmed. `Referee.RequestVerdict`
            // applies both, once, where nothing can race them; a backfill here would have to guess the
            // second half a day early.
            Exec("ALTER TABLE strategy_campaign ADD COLUMN cost_model_canonical TEXT;");
            Exec("ALTER TABLE strategy_campaign ADD COLUMN cost_model_sha TEXT;");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','27') ON CONFLICT(key) DO UPDATE SET value='27';");
        }

        if (have < 28)
        {
            // THE ORGANISATION AS APP-MINTED DATA — `U-org-ledger`.
            //
            // `docs/ORGANISATION.md` § 3 asks for the chart as "one table with `parent` and `head`, no role
            // enum". Before this rung "role" was unconstrained TEXT on eight columns and on every launch
            // grant, the two roles were two constants (`CouncilRoles`), and nothing modelled a unit, a
            // parent, a head, a seat or an envelope. NOTHING READS THESE TABLES YET AND NO OP WRITES THEM:
            // this rung changes no behaviour.
            //
            // THREE TABLES BECAUSE THERE ARE THREE FACTS. `org_unit` is the chart — a tree by `parent_id`,
            // its head by `head_position_id`, which is NULL on the root because the root's head is the
            // OWNER, in-process, whom no row names and no agent can become. `org_position` is a place an
            // agent fills — the role that survives the agents (`Council.cs`) — with its home folder and the
            // seat it runs on. `org_event` is the append-only record of every act on either, and of who
            // decided it.
            //
            // THE TWO LEGACY POSITIONS' IDS ARE THE LEGACY ROLE STRINGS, so no historical row changes
            // meaning: every `role` a store has written is `operations`, `research` or an app principal
            // that is code and never a position (`referee`, `allocator`), and the first two now name rows.
            // Their homes are the folders they already have (`CouncilRoles.HomeDir`).
            //
            // THE VOCABULARY IS TEXT VALIDATED BY THE STORE — never an enum and never a CHECK, so a kind or
            // a status from a newer build reads as itself (the reason `MissionEventKind` gives). THE SHAPE OF
            // THE TREE IS SQL'S: only the root has no parent, only the root has kind `root`, and there is one
            // root; a unit hangs from a unit that exists, and a position and an event belong to rows that
            // exist. The head has no foreign key, because a division and its head's position each name the
            // other and these rungs run in autocommit, so neither could be inserted first.
            //
            // `envelope_share` IS THE AI-SPEND ENVELOPE — a decimal string, a share of the parent's, NULL
            // being today's split — and NOT `paper_envelope`, the owner's grant at rung 25. The four seat
            // columns NULL are today's behaviour: the owner's runtime and model settings.
            Exec("""
            CREATE TABLE IF NOT EXISTS org_unit(
              id                     TEXT PRIMARY KEY,
              parent_id              TEXT REFERENCES org_unit(id),
              kind                   TEXT NOT NULL,
              head_position_id       TEXT,
              status                 TEXT NOT NULL,
              envelope_share         TEXT,
              charter_publication_id TEXT,
              created_at             TEXT NOT NULL,
              closed_at              TEXT,
              CHECK ((parent_id IS NULL) = (kind = 'root'))
            );
            CREATE UNIQUE INDEX IF NOT EXISTS ux_org_unit_one_root ON org_unit(kind) WHERE kind = 'root';
            CREATE INDEX IF NOT EXISTS ix_org_unit_parent ON org_unit(parent_id);

            CREATE TABLE IF NOT EXISTS org_position(
              id             TEXT PRIMARY KEY,
              unit_id        TEXT NOT NULL REFERENCES org_unit(id),
              home_dir       TEXT NOT NULL,
              status         TEXT NOT NULL,
              seat_runtime   TEXT,
              seat_model     TEXT,
              seat_allow_in  TEXT,
              seat_allow_out TEXT,
              created_at     TEXT NOT NULL,
              ended_at       TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_org_position_unit ON org_position(unit_id);

            CREATE TABLE IF NOT EXISTS org_event(
              id          INTEGER PRIMARY KEY AUTOINCREMENT,
              at          TEXT NOT NULL,
              unit_id     TEXT NOT NULL REFERENCES org_unit(id),
              position_id TEXT REFERENCES org_position(id),
              kind        TEXT NOT NULL,
              decider     TEXT NOT NULL,
              detail      TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_org_event_unit ON org_event(unit_id, id);
            """);

            SeedOrganisation(Sql.T(DateTimeOffset.UtcNow));

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','28') ON CONFLICT(key) DO UPDATE SET value='28';");
        }

        if (have < 29)
        {
            // THE INSTRUMENT CHECK — `U-venue-verify`.
            //
            // Until this rung the only route to a VERIFIED instrument was a hand-edited `venues.json`
            // that no screen writes — a terminal-shaped instruction — and the shipped BTCUSDT row is
            // unverified, so the paper connector offered nothing, the runner sized nothing and the
            // cost model refused the campaign press. This table is where the app records reading the
            // venue's OWN published definition of an instrument, so the step a size is rounded down to
            // comes from the venue and the record says from where and when.
            //
            // A ROW PER ATTEMPT, APPEND-ONLY, WRITTEN ONLY BY THE APP. `InstrumentCheckStore.Append` is
            // the one writer and there is no update and no delete; no pipe op and no `trade` verb
            // reaches it. Succeeded, failed or refused, every attempt is a row, for the reason
            // `forward_fetch` is one: a check that left no trace is indistinguishable from a check that
            // never ran.
            //
            // MEASUREMENT, NOT CLAIM. The URL asked, the ORIGIN the store reads off it (never one the
            // caller hands in), the two instants, the status, THIS BUILD's hash of the body — never a
            // vendor's — and the four numbers as the venue published them. `outcome` is `verified`,
            // `failed` or `refused-origin`: TEXT validated by the store and never a CHECK, the reading
            // rung 28 gives. A `refused-origin` row is a definition address whose origin was not the
            // built-in one, and nothing was sent to it.
            //
            // NOT JOINED TO THE CATALOGUE AND NOT WRITTEN INTO IT. `venue_instrument` stays what
            // `VenueCatalog` ships and `venues.json` overrides; the served read (`VenueStore`) overlays
            // the latest `verified` row of seven days or less onto it and keeps a catalogue value that
            // disagrees beside the venue's. Additive — one table, one index — and an older database
            // gains it empty, which reads correctly as "TradeAgent has checked nothing here".
            Exec("""
            CREATE TABLE IF NOT EXISTS instrument_check(
              id                 INTEGER PRIMARY KEY AUTOINCREMENT,
              venue_id           TEXT NOT NULL,
              symbol             TEXT NOT NULL,
              url                TEXT NOT NULL,
              origin             TEXT,
              requested_at       TEXT NOT NULL,
              received_at        TEXT NOT NULL,
              http_status        INTEGER,
              body_sha256        TEXT,
              tick_size          TEXT,
              quantity_increment TEXT,
              min_quantity       TEXT,
              min_notional       TEXT,
              outcome            TEXT NOT NULL,
              note               TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_instrument_check_pair
              ON instrument_check(venue_id, symbol, outcome);
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','29') ON CONFLICT(key) DO UPDATE SET value='29';");
        }

        if (have < 30)
        {
            // THE TERMS EVERY DATASET'S BARS CAME UNDER — `U-data-licence`.
            //
            // Binance's public archive is now under the Binance Vision Dataset Terms v1.0 (CC BY-NC-SA 4.0):
            // § 4.1 allows backtesting for personal non-production research and § 4.2 forbids live
            // proprietary trading execution. The orchestrator's COMPLY decision of 2026-10-04 and R19
            // (`docs/research/2026-10-04/R19-historical-data-licences.md`) follow from it: archive datasets
            // serve research — backtests, paper, M0 — and nothing that confers LIVE eligibility rests on
            // them. Before this rung a dataset row said where its bars came from and nothing about the
            // terms they came under, so the live gate had nothing to read.
            //
            // `data_licence` IS A ROW PER READING, APPEND-ONLY, NEWEST IN FORCE, WRITTEN BY RUNGS ONLY.
            // Reclassifying a source is a new row in a later rung — never gate code, never an op, never a
            // verb — and `DataLicences` exposes reads and nothing else. The class is TEXT validated by the
            // reader and never a CHECK, the reading rung 28 gives: only `commercial-ok` and `first-party`
            // confer, and every other value, NULL included, reads research-only (`DataLicence.Confers`).
            //
            // THE FOUR `dataset` COLUMNS ARE WHAT THE BARS CAME UNDER, copied onto the row when they were
            // collected (`MarketDataService.Recorded`) and never joined at read time: a reading appended next
            // month must not be able to restate what last month's evidence was collected under — the gate
            // asks for both the row's class AND its source's newest reading to confer, so a narrower reading
            // refuses and a wider one never re-opens. Each is added only where `pragma_table_info` lacks it,
            // because these rungs run in autocommit and a crash between an ALTER and the stamp runs the rung
            // again, and a second ALTER of the same column is an error that would leave the database unable
            // to open.
            //
            // THE TWO SEEDS, each `WHERE NOT EXISTS` for the same reason: the archive `research-only` (R19
            // S1), and the forward ledger `unverified` (R19 S2) — on the orchestrator's order of 2026-10-04,
            // because whether the archive terms' "associated endpoints" reach the forward host is R19 § 6 Q2
            // and it is open. `unverified` confers nothing. The tape is NOT seeded here: a reading decides only
            // live eligibility and an absent one confers nothing, so each tape source's reading is seeded per
            // venue, on that venue's terms read the same day, by the unit that opens a conferring path for tape
            // evidence — the conferring-dataset unit — never by one that only computes (`U-features` seeds none).
            //
            // THE ONE BACKFILL: every archive dataset takes the archive reading. It is the 17 and 21 reading,
            // not the 22 one: there is a knowable fact here — every such row's bars are Binance archive bars,
            // and research-only is the narrowest class there is, so it can only refuse. A row of any other
            // source stays NULL, which reads research-only too. `licence_class IS NULL` keeps a rerun from
            // restating a row.
            Exec("""
            CREATE TABLE IF NOT EXISTS data_licence(
              id            INTEGER PRIMARY KEY AUTOINCREMENT,
              source        TEXT NOT NULL,
              licence_class TEXT NOT NULL,
              terms_url     TEXT,
              terms_version TEXT,
              terms_read_on TEXT,
              note          TEXT,
              recorded_at   TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_data_licence_source ON data_licence(source, id);
            """);

            AddColumnIfMissing("dataset", "licence_class", "TEXT");
            AddColumnIfMissing("dataset", "terms_url", "TEXT");
            AddColumnIfMissing("dataset", "terms_version", "TEXT");
            AddColumnIfMissing("dataset", "terms_read_on", "TEXT");

            SeedDataLicences(Sql.T(DateTimeOffset.UtcNow));

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','30') ON CONFLICT(key) DO UPDATE SET value='30';");
        }

        if (have < 31)
        {
            // THE RESEARCH LEDGER — `U-research-ledger` (VISION § 6.7, the believed world).
            //
            // Before this rung what a role believed about its work was prose: `PLAN.md` and `JOURNAL.md`, snapshotted as
            // publications, restating the app's ids and figures as words. These three tables hold each role's beliefs as
            // its OWN versioned claims and keep them apart from what the app measured, the rule `material` and
            // `material_note` keep (rung 2): an entry is a claim, and the measurement stays the app's record.
            //
            // `ledger_entry` IS WHAT AN ENTRY IS ABOUT AND WHO WROTE IT, fixed when it is added. `author` is the council
            // role the launch grant proved — a position's id, the legacy role strings being positions since rung 28, so it
            // references `org_position` and no app principal (the referee, the allocator, perception) can be one. `about`
            // is another entry, claim to claim.
            //
            // `ledger_revision` IS WHAT THE AUTHOR SAID, ONE ROW PER REVISION, keyed (entry, revision) — the first is 1 and
            // each is the last + 1. `mark` is the author's claim, assumption or hypothesis and a CHECK holds it to the three,
            // so no row on this connection can say an entry was measured. `confidence` is the author's own number from 0 to
            // 1, as stated, or NULL — an unknown, never refused, never defaulted and never carried forward — and a CHECK
            // holds a stated one to digits and one point, between 0 and 1. `kind` and `status` are TEXT the store
            // validates, never a CHECK (the reading rung 28 gives), so a later unit adds a kind without rebuilding a table.
            //
            // `ledger_link` IS THE APP'S ALONE, as `material` is the scanner's: that the app answered a request asked
            // under an entry, at its revision then, by the attempt that asked, with one record — a research run or a
            // promotion — named by its kind and id and never by a copy of any of its fields. Unique on (entry, kind,
            // record), so a run asked for again is one link. No column is added to any app table.
            //
            // APPEND-ONLY: nothing in `src` updates or deletes a `ledger_` row. `IF NOT EXISTS` and the stamp last, so a
            // crash between the statements and the stamp runs the rung again cleanly.
            Exec("""
            CREATE TABLE IF NOT EXISTS ledger_entry(
              id         INTEGER PRIMARY KEY AUTOINCREMENT,
              kind       TEXT NOT NULL,
              author     TEXT NOT NULL REFERENCES org_position(id),
              about      INTEGER REFERENCES ledger_entry(id),
              source     TEXT,
              created_at TEXT NOT NULL,
              attempt    TEXT
            );
            CREATE INDEX IF NOT EXISTS ix_ledger_entry_author ON ledger_entry(author, id);
            CREATE INDEX IF NOT EXISTS ix_ledger_entry_about ON ledger_entry(about, id);

            CREATE TABLE IF NOT EXISTS ledger_revision(
              entry_id   INTEGER NOT NULL REFERENCES ledger_entry(id),
              revision   INTEGER NOT NULL CHECK (revision >= 1),
              at         TEXT NOT NULL,
              attempt    TEXT,
              text       TEXT NOT NULL,
              mark       TEXT NOT NULL CHECK (mark IN ('claim', 'assumption', 'hypothesis')),
              confidence TEXT CHECK (confidence IS NULL OR (
                           confidence GLOB '[0-9]*' AND confidence NOT GLOB '*[^0-9.]*' AND confidence NOT GLOB '*.*.*'
                           AND CAST(confidence AS REAL) BETWEEN 0 AND 1)),
              status     TEXT NOT NULL,
              why        TEXT,
              PRIMARY KEY (entry_id, revision)
            );

            CREATE TABLE IF NOT EXISTS ledger_link(
              id          INTEGER PRIMARY KEY AUTOINCREMENT,
              entry_id    INTEGER NOT NULL REFERENCES ledger_entry(id),
              revision    INTEGER NOT NULL,
              record_kind TEXT NOT NULL,
              record_id   TEXT NOT NULL,
              attempt     TEXT,
              at          TEXT NOT NULL,
              FOREIGN KEY (entry_id, revision) REFERENCES ledger_revision(entry_id, revision),
              UNIQUE (entry_id, record_kind, record_id)
            );
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','31') ON CONFLICT(key) DO UPDATE SET value='31';");
        }

        if (have < 32)
        {
            // A RUN'S DAILY NET RETURN STREAMS — `U-trial-returns` (docs/EDGE-FACTORY.md § 4.5, E1: "daily net returns
            // stored"). It runs after 31, `U-research-ledger`'s rung, on the orchestrator's numbering of 2026-10-10: rungs land
            // in ladder order, and the two share no table.
            //
            // A RUN ROW HOLDS NO SERIES, and E3 clusters every trial's stream across runs in SQL, so the days are rows of
            // their own: `strategy_stream`, one per run and cost multiple (1x and 2x TradeAgent's venue cost model), naming
            // the execution model it was evaluated under, the venue friction's sha, the evaluation's trace sha, its outcome
            // and the rule's version (`DailyReturns.Version`) — or, with no day, why there is none (`missing`); and
            // `strategy_stream_day`, one per stream and UTC day. Every decimal is TEXT, as a run's money is: a return
            // that made a round trip through a double is a different return. An unknown day's mark, return and `since`
            // are NULL, never 0.
            //
            // APPEND-ONLY, WRITTEN ONLY BY THE APP: `StrategyStore.RecordRun` inserts them in the run's own insert,
            // behind its first-writer return, and nothing updates or deletes a row; no op and no verb reaches either. A run
            // recorded before this rung has no stream and gains none — no backfill, the evaluations it would need are not
            // the ones that ran. `IF NOT EXISTS` throughout and the stamp last, because the rungs run in autocommit and a
            // crash before the stamp runs this again over what it already made.
            Exec("""
            CREATE TABLE IF NOT EXISTS strategy_stream(
              id              INTEGER PRIMARY KEY AUTOINCREMENT,
              run_id          TEXT NOT NULL REFERENCES strategy_run(id),
              multiple        INTEGER NOT NULL,
              execution_model TEXT,
              friction_sha256 TEXT,
              trace_sha256    TEXT,
              outcome         TEXT,
              method          INTEGER NOT NULL,
              missing         TEXT,
              UNIQUE(run_id, multiple)
            );
            CREATE TABLE IF NOT EXISTS strategy_stream_day(
              stream_id  INTEGER NOT NULL REFERENCES strategy_stream(id),
              day        TEXT NOT NULL,
              bars       INTEGER NOT NULL,
              mark       TEXT,
              net_return TEXT,
              since      TEXT,
              PRIMARY KEY(stream_id, day)
            );
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','32') ON CONFLICT(key) DO UPDATE SET value='32';");
        }

        if (have < 33)
        {
            // THE REFEREE'S RESEARCH EVIDENCE — `U-referee-v2a` (docs/EDGE-FACTORY.md § 4.5, E2 and E3: "computed and SHOWN").
            // It runs after 32, `U-trial-returns`' rung, whose streams it reads; the two share no table.
            //
            // ONE ROW PER (campaign, version, method): what a verdict measured of the version's RESEARCH evidence before its
            // holdout run — the candidate stream it read (its run, friction and trace shas), E2's eight blocks, and E3's M,
            // N_eff, the candidate's moments, SR0, the deflated Sharpe ratio and the noise ceiling, each gate's power and its
            // status — and `referee_research_trial`, one row per trial it read, with its cluster and how it was read. Every
            // decimal is TEXT and an unknown one NULL, never 0. Nothing here is a clause: no verdict reads it.
            //
            // APPEND-ONLY, WRITTEN ONLY BY THE APP: `ResearchEvidence.Record` inserts them inside the verdict's own write,
            // first writer wins, and nothing updates or deletes a row; no op and no verb reaches either. A verdict recorded
            // before this rung has no row and gains none — no backfill. `IF NOT EXISTS` throughout and the stamp last, because
            // the rungs run in autocommit and a crash before the stamp runs this again over what it already made.
            Exec("""
            CREATE TABLE IF NOT EXISTS referee_research(
              campaign_id       INTEGER NOT NULL REFERENCES strategy_campaign(id),
              version_id        TEXT NOT NULL REFERENCES strategy_version(id),
              method            INTEGER NOT NULL,
              candidate_run_id  TEXT REFERENCES strategy_run(id),
              friction_sha256   TEXT,
              trace_sha256      TEXT,
              days              INTEGER NOT NULL,
              blocks_known      INTEGER NOT NULL,
              blocks_positive   INTEGER NOT NULL,
              trials_m          INTEGER NOT NULL,
              trials_unstreamed INTEGER NOT NULL,
              n_eff             INTEGER NOT NULL,
              sr                TEXT,
              skew              TEXT,
              kurtosis          TEXT,
              sr0               TEXT,
              dsr               TEXT,
              ceiling           TEXT,
              blocks_power      TEXT NOT NULL,
              dsr_power         TEXT NOT NULL,
              blocks_status     TEXT NOT NULL,
              dsr_status        TEXT NOT NULL,
              at                TEXT NOT NULL,
              PRIMARY KEY(campaign_id, version_id, method)
            );
            CREATE TABLE IF NOT EXISTS referee_research_trial(
              campaign_id INTEGER NOT NULL,
              version_id  TEXT NOT NULL,
              method      INTEGER NOT NULL,
              ordinal     INTEGER NOT NULL,
              run_id      TEXT NOT NULL,
              cluster     INTEGER NOT NULL,
              reading     TEXT NOT NULL CHECK(reading IN ('streamed','no-stream','held-back')),
              PRIMARY KEY(campaign_id, version_id, method, run_id),
              FOREIGN KEY(campaign_id, version_id, method) REFERENCES referee_research(campaign_id, version_id, method)
            );
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','33') ON CONFLICT(key) DO UPDATE SET value='33';");
        }

        if (have < 34)
        {
            // THE REPLAY SEMANTICS A PAPER RUN IS RECORDED UNDER — `U-runner-maxhold-replay`, the orchestrator's rung 34, after
            // 33's. Every pass of the runner rebuilds a run from its first minute, and what it reads off a replayed minute is
            // this build's rule; a run whose minutes an earlier build decided under another rule replays into a state it never
            // had — an entry it never sent, and the stop of the one it did send sized from it. Nothing on the run said which
            // rule it was written under, so the runner could only guess.
            //
            // ONE COLUMN, OUTSIDE THE RUN'S ID like its state and cursor: `Versions.ForwardReplay` of the build that started
            // it, written by `Deployments.Start` in the run's own insert and by no other statement. NO BACKFILL: a run recorded
            // before this rung has NULL, and the runner ends it in words naming both versions — the refusal this build owes an
            // earlier one's run (CLAUDE.md "No backward compatibility while we build"), never a migration; its rows stay as
            // they are. Added only where the table lacks it and the stamp last, because the rungs run in autocommit and a crash
            // before the stamp runs this again.
            AddColumnIfMissing("strategy_deployment", "replay_version", "INTEGER");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','34') ON CONFLICT(key) DO UPDATE SET value='34';");
        }

        if (have < 35)
        {
            // THE REFEREE'S SEALED HOLDOUT RECORD — `U-referee-v2c`, the orchestrator's rung 35, after 34's (docs/EDGE-FACTORY.md
            // § 4.5 E4; R04 :290's E4 record).
            //
            // ONE ROW PER (campaign, version, method): what a verdict computed of its HOLDOUT run and sealed — the research
            // row it read (`research_row`, the method of `referee_research` under the same campaign and version), the
            // holdout's known days and their moments, the fidelity z and its status, the betting e-value E_h, p_h, the
            // α-wealth step (α_j, the wealth before and after, ADDIS's status), the author's attempt and model, that model's
            // published cutoff and where it was read, and the remembered-holdout flag. Every decimal is TEXT and an unknown
            // one NULL, never 0.
            //
            // SEALED: no surface reads a figure here — `RefereeHoldout.Flag` reads the flag, its dates and its model and
            // nothing else — and no clause of any policy reads it. APPEND-ONLY, WRITTEN ONLY BY THE APP:
            // `RefereeHoldout.Record` inserts it inside the verdict's own write, first writer wins, and nothing updates or
            // deletes a row; no op and no verb reaches it. A verdict before this rung has no row and gains none. `IF NOT
            // EXISTS` and the stamp last, because the rungs run in autocommit and a crash before the stamp runs this again.
            Exec("""
            CREATE TABLE IF NOT EXISTS referee_holdout(
              campaign_id    INTEGER NOT NULL REFERENCES strategy_campaign(id),
              version_id     TEXT NOT NULL REFERENCES strategy_version(id),
              method         INTEGER NOT NULL,
              research_row   INTEGER NOT NULL,
              holdout_days   INTEGER NOT NULL,
              sr_h           TEXT,
              skew_h         TEXT,
              kurtosis_h     TEXT,
              z              TEXT,
              z_status       TEXT NOT NULL,
              e_h            TEXT,
              p_h            TEXT,
              alpha_j        TEXT NOT NULL,
              wealth_before  TEXT NOT NULL,
              wealth_after   TEXT NOT NULL,
              addis_status   TEXT NOT NULL
                             CHECK(addis_status IN ('rejected','candidate','tested','discarded','inconclusive')),
              author_attempt TEXT,
              author_model   TEXT,
              model_cutoff   TEXT,
              cutoff_source  TEXT,
              remembered     INTEGER NOT NULL CHECK(remembered IN (0,1)),
              at             TEXT NOT NULL,
              PRIMARY KEY(campaign_id, version_id, method)
            );
            """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','35') ON CONFLICT(key) DO UPDATE SET value='35';");
        }

        if (have < 36)
        {
            // THE EVALUATOR A RUN WAS MEASURED UNDER — `U-evidence-evaluator-label`, the orchestrator's rung 36, after v2c's 35.
            // A run's figures and its streams are what `Referee.EvaluatorVersion`'s backtest, metrics and scoring made of its
            // bars, and nothing on the row said which: a verdict under a later evaluator could have deflated its own figures
            // over streams an earlier one measured, as if one semantics had produced both.
            //
            // ONE COLUMN ON THE RUN, written by `StrategyStore.RecordRun` in the run's own insert from this build's constant
            // and never from a caller's value; the run's id hashes the same constant, so the same request under another
            // evaluator is another run and never this row answering for it. NO BACKFILL: a run recorded before this rung has
            // NULL, which is unknown, and research evidence counts it as a trial whose returns it does not use — never a
            // guess that it was this build's.
            //
            // AND THE EVALUATOR JOINS THE MEASUREMENT'S IDENTITY (the review's P1): `referee_research`, its trials and the
            // sealed `referee_holdout` were one row per (campaign, version, method), first writer wins — so a verdict asked
            // again under another evaluator had its measurement discarded by the key, was served the earlier evaluator's,
            // and was never sealed. They are REBUILT keyed (campaign, version, method, evaluator_version): the label is
            // written only by `ResearchEvidence.Record` and `RefereeHoldout.Record`, from this build's constant, and every
            // reader reads only this build's. EVERY ROW IS KEPT, copied as it was: a row from before this rung gets NULL —
            // unknown, read as another evaluator's and never as this build's — and none is dropped or re-measured. With it,
            // `referee_research.trials_other_semantics`, how many of a measurement's trials it read as measured under other
            // semantics: NULL on a measurement from before the rung, which applied no such check and is never re-read as
            // having applied one (counting its trials' labels now would call every unstreamed trial of it "other
            // semantics", since every run before the rung is NULL).
            //
            // ONE TRANSACTION, the stamp after it: the old tables are renamed aside, the new ones made under the old names,
            // every row copied, the old ones dropped, then COMMIT — so a crash before the commit leaves the rung-35 tables
            // as they were, and a crash between the commit and the stamp finds `evaluator_version` already on
            // `referee_research` and runs none of it again. Foreign keys are off only for the rebuild (SQLite's own
            // procedure for changing a table's key), because the rename moves the trials' reference with it. The run's column
            // is added only where the table lacks it, for the same crash.
            AddColumnIfMissing("strategy_run", "evaluator_version", "TEXT");

            if (ReadInt("SELECT COUNT(*) FROM pragma_table_info('referee_research') WHERE name='evaluator_version'") is not > 0)
            {
                Exec("PRAGMA foreign_keys=OFF;");
                try
                {
                    Exec("BEGIN IMMEDIATE;");
                    try
                    {
                        Exec("""
                        ALTER TABLE referee_research_trial RENAME TO referee_research_trial_35;
                        ALTER TABLE referee_research RENAME TO referee_research_35;
                        ALTER TABLE referee_holdout RENAME TO referee_holdout_35;

                        CREATE TABLE referee_research(
                          campaign_id            INTEGER NOT NULL REFERENCES strategy_campaign(id),
                          version_id             TEXT NOT NULL REFERENCES strategy_version(id),
                          method                 INTEGER NOT NULL,
                          evaluator_version      TEXT,
                          candidate_run_id       TEXT REFERENCES strategy_run(id),
                          friction_sha256        TEXT,
                          trace_sha256           TEXT,
                          days                   INTEGER NOT NULL,
                          blocks_known           INTEGER NOT NULL,
                          blocks_positive        INTEGER NOT NULL,
                          trials_m               INTEGER NOT NULL,
                          trials_unstreamed      INTEGER NOT NULL,
                          n_eff                  INTEGER NOT NULL,
                          sr                     TEXT,
                          skew                   TEXT,
                          kurtosis               TEXT,
                          sr0                    TEXT,
                          dsr                    TEXT,
                          ceiling                TEXT,
                          blocks_power           TEXT NOT NULL,
                          dsr_power              TEXT NOT NULL,
                          blocks_status          TEXT NOT NULL,
                          dsr_status             TEXT NOT NULL,
                          at                     TEXT NOT NULL,
                          trials_other_semantics INTEGER,
                          PRIMARY KEY(campaign_id, version_id, method, evaluator_version)
                        );
                        CREATE TABLE referee_research_trial(
                          campaign_id       INTEGER NOT NULL,
                          version_id        TEXT NOT NULL,
                          method            INTEGER NOT NULL,
                          evaluator_version TEXT,
                          ordinal           INTEGER NOT NULL,
                          run_id            TEXT NOT NULL,
                          cluster           INTEGER NOT NULL,
                          reading           TEXT NOT NULL CHECK(reading IN ('streamed','no-stream','held-back')),
                          PRIMARY KEY(campaign_id, version_id, method, evaluator_version, run_id),
                          FOREIGN KEY(campaign_id, version_id, method, evaluator_version)
                            REFERENCES referee_research(campaign_id, version_id, method, evaluator_version)
                        );
                        CREATE TABLE referee_holdout(
                          campaign_id       INTEGER NOT NULL REFERENCES strategy_campaign(id),
                          version_id        TEXT NOT NULL REFERENCES strategy_version(id),
                          method            INTEGER NOT NULL,
                          evaluator_version TEXT,
                          research_row      INTEGER NOT NULL,
                          holdout_days      INTEGER NOT NULL,
                          sr_h              TEXT,
                          skew_h            TEXT,
                          kurtosis_h        TEXT,
                          z                 TEXT,
                          z_status          TEXT NOT NULL,
                          e_h               TEXT,
                          p_h               TEXT,
                          alpha_j           TEXT NOT NULL,
                          wealth_before     TEXT NOT NULL,
                          wealth_after      TEXT NOT NULL,
                          addis_status      TEXT NOT NULL
                                            CHECK(addis_status IN ('rejected','candidate','tested','discarded','inconclusive')),
                          author_attempt    TEXT,
                          author_model      TEXT,
                          model_cutoff      TEXT,
                          cutoff_source     TEXT,
                          remembered        INTEGER NOT NULL CHECK(remembered IN (0,1)),
                          at                TEXT NOT NULL,
                          PRIMARY KEY(campaign_id, version_id, method, evaluator_version)
                        );

                        INSERT INTO referee_research(campaign_id, version_id, method, evaluator_version, candidate_run_id,
                          friction_sha256, trace_sha256, days, blocks_known, blocks_positive, trials_m, trials_unstreamed, n_eff,
                          sr, skew, kurtosis, sr0, dsr, ceiling, blocks_power, dsr_power, blocks_status, dsr_status, at,
                          trials_other_semantics)
                        SELECT campaign_id, version_id, method, NULL, candidate_run_id, friction_sha256, trace_sha256, days,
                          blocks_known, blocks_positive, trials_m, trials_unstreamed, n_eff, sr, skew, kurtosis, sr0, dsr,
                          ceiling, blocks_power, dsr_power, blocks_status, dsr_status, at, NULL
                          FROM referee_research_35;
                        INSERT INTO referee_research_trial(campaign_id, version_id, method, evaluator_version, ordinal, run_id,
                          cluster, reading)
                        SELECT campaign_id, version_id, method, NULL, ordinal, run_id, cluster, reading
                          FROM referee_research_trial_35;
                        INSERT INTO referee_holdout(campaign_id, version_id, method, evaluator_version, research_row,
                          holdout_days, sr_h, skew_h, kurtosis_h, z, z_status, e_h, p_h, alpha_j, wealth_before, wealth_after,
                          addis_status, author_attempt, author_model, model_cutoff, cutoff_source, remembered, at)
                        SELECT campaign_id, version_id, method, NULL, research_row, holdout_days, sr_h, skew_h, kurtosis_h, z,
                          z_status, e_h, p_h, alpha_j, wealth_before, wealth_after, addis_status, author_attempt, author_model,
                          model_cutoff, cutoff_source, remembered, at
                          FROM referee_holdout_35;

                        DROP TABLE referee_research_trial_35;
                        DROP TABLE referee_research_35;
                        DROP TABLE referee_holdout_35;
                        """);
                        Exec("COMMIT;");
                    }
                    catch
                    {
                        Exec("ROLLBACK;");
                        throw;
                    }
                }
                finally
                {
                    Exec("PRAGMA foreign_keys=ON;");
                }
            }

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','36') ON CONFLICT(key) DO UPDATE SET value='36';");
        }

        if (have < 37)
        {
            // THE RUNTIME PROFILE A LAUNCH RAN UNDER — `U-seat-home`, the orchestrator's rung 37, after 36. Every codex seat now runs in
            // the app's own seat home under a default-deny profile verified before the launch is admitted, and the launch ledger did not
            // say which profile: a turn under the owner's own ~/.codex and one under the deny set read the same.
            //
            // ONE COLUMN, written by `AiAttemptStore.Begin` in the row's own insert from the verdict the admission computed, and never
            // updated. NO BACKFILL: a launch recorded before this rung has NULL — unknown, never a guess that it ran under a profile it
            // may not have. Added only where the table lacks it, so a crash between the ALTER and the stamp reopens cleanly.
            AddColumnIfMissing("ai_attempt", "runtime_profile", "TEXT");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','37') ON CONFLICT(key) DO UPDATE SET value='37';");
        }

        if (have < 38)
        {
            // THE FUNDING CHAIN A LAUNCH WAS ADMITTED UNDER — `U-org-envelopes`, the orchestrator's rung 38, after 37. A position's
            // launch is admitted against every unit from its own to the root (`docs/ORCHESTRATION.md` § 2.4), and "funding lineage
            // is immutable": an attempt is charged to the chain recorded at its admission, and a later move, merge or close of a
            // unit never re-parents a past charge. So the chain is a row per unit, written by `AiAttemptStore.Begin` in the same
            // transaction as the attempt's own insert, never updated or deleted — and a unit's spend is read through these rows,
            // never through today's chart.
            //
            // `depth` is the unit's place in the chain: 0 for the position's own unit, rising to the root.
            //
            // THE BACKFILL reads each existing row's role as the ledger always has: a NULL role is the chair's (`operations`), a role
            // that is a position is charged to that position's unit and every unit above it, as the chart stands now; an app
            // principal (perception, the referee, the allocator) and a name that is no position are funded by no unit — their spend
            // stays in the day's total and in no subtree. The CREATE is IF NOT EXISTS and the fill is one statement over the rows
            // that have no chain yet, ON CONFLICT DO NOTHING, so a crash between these statements and the stamp reruns the rung
            // over what is there and writes nothing twice.
            //
            // A CHAIN IS NEVER CUT SHORT. The walk up the chart stops at the root or at a guard that exists ONLY to stop a loop:
            // the chart's own number of units, past which a line of parents must have revisited one — the chart keeps no depth
            // limit (VISION § 3), so a deep chain is recorded whole. A line that reaches the guard loops, and the rung REFUSES in a
            // sentence naming the unit and the depth rather than charging the attempt to part of its chain: the table, the check
            // and the fill are one transaction, rolled back on the refusal, so the home is left at 37 exactly as it was, and the
            // same home climbs the rung once its chart is repaired.
            Exec("BEGIN IMMEDIATE;");
            try
            {
                Exec("""
                CREATE TABLE IF NOT EXISTS ai_attempt_funding(
                  attempt_id TEXT NOT NULL REFERENCES ai_attempt(id),
                  unit_id    TEXT NOT NULL REFERENCES org_unit(id),
                  depth      INTEGER NOT NULL CHECK(depth >= 0),
                  PRIMARY KEY(attempt_id, unit_id),
                  UNIQUE(attempt_id, depth)
                );
                CREATE INDEX IF NOT EXISTS ix_attempt_funding_unit ON ai_attempt_funding(unit_id, attempt_id);
                """);

                var guard = ReadInt("SELECT COUNT(*) FROM org_unit") ?? 0;
                using (var walk = Cmd("""
                    WITH RECURSIVE walk(position_id, start_unit, unit_id, depth) AS (
                      SELECT DISTINCT p.id, p.unit_id, p.unit_id, 0
                        FROM ai_attempt a JOIN org_position p ON p.id = COALESCE(a.role, $chair)
                       WHERE NOT EXISTS (SELECT 1 FROM ai_attempt_funding f WHERE f.attempt_id = a.id)
                      UNION ALL
                      SELECT w.position_id, w.start_unit, u.parent_id, w.depth + 1
                        FROM walk w JOIN org_unit u ON u.id = w.unit_id
                       WHERE u.parent_id IS NOT NULL AND w.depth < $guard
                    )
                    SELECT position_id, start_unit, depth FROM walk WHERE depth >= $guard ORDER BY start_unit, position_id LIMIT 1
                    """, ("$chair", CouncilRoles.Default), ("$guard", guard)))
                using (var looped = walk.ExecuteReader())
                    if (looped.Read())
                        throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT,
                            $"schema 38 cannot record the funding chain of position '{looped.GetString(0)}': the line of parents above " +
                            $"unit '{looped.GetString(1)}' reaches depth {looped.GetInt64(2)}, past the {guard} units on the chart, so it " +
                            "loops. The depth guard is the chart's own size and exists only to stop a loop; a chain is never cut short. " +
                            "This home is left at schema 37, untouched; repair the loop in org_unit and reopen it with this build " +
                            $"(schema {Versions.DatabaseSchemaVersion}).");

                using (var fill = Cmd("""
                    WITH RECURSIVE line(attempt_id, unit_id, depth) AS (
                      SELECT a.id, p.unit_id, 0
                        FROM ai_attempt a JOIN org_position p ON p.id = COALESCE(a.role, $chair)
                       WHERE NOT EXISTS (SELECT 1 FROM ai_attempt_funding f WHERE f.attempt_id = a.id)
                      UNION ALL
                      SELECT l.attempt_id, u.parent_id, l.depth + 1
                        FROM line l JOIN org_unit u ON u.id = l.unit_id
                       WHERE u.parent_id IS NOT NULL AND l.depth < $guard
                    )
                    INSERT INTO ai_attempt_funding(attempt_id, unit_id, depth)
                    SELECT attempt_id, unit_id, depth FROM line WHERE true
                    ON CONFLICT DO NOTHING
                    """, ("$chair", CouncilRoles.Default), ("$guard", guard)))
                    fill.ExecuteNonQuery();

                Exec("COMMIT;");
            }
            catch
            {
                Exec("ROLLBACK;");
                throw;
            }

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','38') ON CONFLICT(key) DO UPDATE SET value='38';");
        }

        if (have < 39)
        {
            // THE ACTIVATION GATE'S RECORD — `U-thinking-seats-a`, rung 39, after `U-org-envelopes`' 38.
            // Two things the gate needs written down and had nowhere to go:
            //
            // WHAT SEAT EACH LAUNCH RAN ON: `ai_attempt.seat_class` (cli, broker, harness, cell; a test host's puppet) and `ai_attempt.assurance`
            // (unconfined, mediated, brokered, confined), written by `AiAttemptStore.Begin` in the row's own insert from the seat the
            // admission verified, and never updated. NO BACKFILL: a launch recorded before this rung has NULL — unknown.
            //
            // THE HOST'S PROVEN EXECUTOR-CELL CLASSES: `cell_proof`, one row per provider whose benchmark passed on this host, written
            // only by the app when that benchmark passes (`U-cell-linux-c`/`-e`; nothing in this build writes it). A row names the
            // HOST it was proven on — `machine`, a SHA-256 over the machine id the app reads (never the id itself), and `os_release`,
            // the kernel or OS release — beside the platform and build, and counts only where all four match (`CellProofStore`; review
            // item 3: a home copied to another machine holds no proof there). Until it holds such a row, no position beyond the
            // legacy pair activates on a real-model seat (ORCHESTRATION § 2.3, the owner's answer). Created only where missing and
            // columns added only where missing, so a crash between any statement here and the stamp reopens cleanly.
            AddColumnIfMissing("ai_attempt", "seat_class", "TEXT");
            AddColumnIfMissing("ai_attempt", "assurance", "TEXT");
            Exec("""
                CREATE TABLE IF NOT EXISTS cell_proof(
                  id            INTEGER PRIMARY KEY AUTOINCREMENT,
                  provider      TEXT NOT NULL,
                  platform      TEXT NOT NULL,
                  machine       TEXT NOT NULL,
                  os_release    TEXT NOT NULL,
                  build         TEXT NOT NULL,
                  profile_hash  TEXT NOT NULL,
                  proven_at     TEXT NOT NULL
                );
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','39') ON CONFLICT(key) DO UPDATE SET value='39';");
        }

        if (have < 40)
        {
            // THE MANDATE'S LIFE — `U-org-assignments-a` (O5a), rung 40, after `U-thinking-seats-a`'s 39 (docs/ORCHESTRATION.md
            // §§ 2.2, 2.4, 2.9, 2.10; ORGANISATION §§ 2, 4). A head assigns a task or an exploration into its own subtree; the
            // holder's launches are charged to it; its delivery is sealed and checked by the app; code triages; the head accepts or
            // rejects. FOUR TABLES AND ONE COLUMN, written only by `OrgStore` (§ 2.1: "only OrgStore writes org_*"):
            //
            // `org_mandate` — the mandate as issued, never updated: who decides it, who holds it, its kind and latitude, its
            // objective and scope (the ISSUER'S CLAIMS, stored verbatim and bounded), the output shape and the checks from closed
            // lists, the deadline, the lifetime AI allocation as a decimal string and the retry limit. Its STATUS IS ITS LATEST
            // EVENT: there is no status column to edit.
            //
            // `org_mandate_event` — append-only: what happened to a mandate, when, by whom, under which attempt, why, and the ids
            // it rests on (a delivery, a check).
            //
            // `org_delivery` — a sealed delivery, never updated: its id is the SHA-256 of its manifest; the report, the named
            // deviations and the refs are the HOLDER'S CLAIMS, stored verbatim. `org_check` — the APP'S result of each check it ran
            // on a delivery, in the delivery's own write. Measurement and claim stay in different tables (CLAUDE.md).
            //
            // `ai_attempt.mandate_id` — the mandate a launch was admitted under, written by `AiAttemptStore.Begin` in the row's own
            // insert after the mandate's allocation gate and never updated. NO BACKFILL: no launch before this rung served one.
            //
            // APPEND-ONLY IS THE SCHEMA'S, not a convention: every one of the four refuses UPDATE and DELETE by trigger. Vocabularies
            // are validated TEXT (the reading rung 28 gives), so a later unit adds a word without rebuilding a table. Created only
            // where missing and the column added only where missing, so a crash between any statement here and the stamp reopens
            // cleanly; the stamp last.
            Exec("""
                CREATE TABLE IF NOT EXISTS org_mandate(
                  id            TEXT PRIMARY KEY CHECK (id GLOB 'man-*'),
                  unit_id       TEXT NOT NULL REFERENCES org_unit(id),
                  decider       TEXT NOT NULL REFERENCES org_position(id),
                  holder        TEXT NOT NULL REFERENCES org_position(id),
                  kind          TEXT NOT NULL,
                  objective     TEXT NOT NULL,
                  scope         TEXT,
                  output_shape  TEXT,
                  checks        TEXT NOT NULL,
                  latitude      TEXT NOT NULL,
                  deadline      TEXT NOT NULL,
                  allocation_ai TEXT NOT NULL,
                  retry_limit   INTEGER NOT NULL CHECK (retry_limit >= 1),
                  attempt_id    TEXT,
                  created_at    TEXT NOT NULL,
                  CHECK (decider <> holder)
                );
                CREATE INDEX IF NOT EXISTS ix_mandate_holder ON org_mandate(holder, created_at);
                CREATE INDEX IF NOT EXISTS ix_mandate_decider ON org_mandate(decider, created_at);

                CREATE TABLE IF NOT EXISTS org_mandate_event(
                  id          INTEGER PRIMARY KEY AUTOINCREMENT,
                  mandate_id  TEXT NOT NULL REFERENCES org_mandate(id),
                  at          TEXT NOT NULL,
                  kind        TEXT NOT NULL,
                  actor       TEXT NOT NULL,
                  attempt_id  TEXT,
                  reason      TEXT,
                  evidence    TEXT NOT NULL DEFAULT '[]'
                );
                CREATE INDEX IF NOT EXISTS ix_mandate_event ON org_mandate_event(mandate_id, id);

                CREATE TABLE IF NOT EXISTS org_delivery(
                  id          TEXT PRIMARY KEY,
                  mandate_id  TEXT NOT NULL REFERENCES org_mandate(id),
                  attempt_id  TEXT,
                  report      TEXT NOT NULL,
                  deviations  TEXT NOT NULL,
                  refs        TEXT NOT NULL,
                  manifest    TEXT NOT NULL,
                  at          TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_delivery_mandate ON org_delivery(mandate_id, at);

                CREATE TABLE IF NOT EXISTS org_check(
                  delivery_id TEXT NOT NULL REFERENCES org_delivery(id),
                  check_name  TEXT NOT NULL,
                  passed      INTEGER NOT NULL CHECK (passed IN (0, 1)),
                  reason      TEXT NOT NULL,
                  PRIMARY KEY (delivery_id, check_name)
                );

                CREATE TRIGGER IF NOT EXISTS org_mandate_sealed_u BEFORE UPDATE ON org_mandate
                BEGIN SELECT RAISE(ABORT, 'a mandate is never updated: its status is its latest event'); END;
                CREATE TRIGGER IF NOT EXISTS org_mandate_sealed_d BEFORE DELETE ON org_mandate
                BEGIN SELECT RAISE(ABORT, 'a mandate is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_mandate_event_sealed_u BEFORE UPDATE ON org_mandate_event
                BEGIN SELECT RAISE(ABORT, 'a mandate event is append-only'); END;
                CREATE TRIGGER IF NOT EXISTS org_mandate_event_sealed_d BEFORE DELETE ON org_mandate_event
                BEGIN SELECT RAISE(ABORT, 'a mandate event is append-only'); END;
                CREATE TRIGGER IF NOT EXISTS org_delivery_sealed_u BEFORE UPDATE ON org_delivery
                BEGIN SELECT RAISE(ABORT, 'a delivery is sealed and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_delivery_sealed_d BEFORE DELETE ON org_delivery
                BEGIN SELECT RAISE(ABORT, 'a delivery is sealed and never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_check_sealed_u BEFORE UPDATE ON org_check
                BEGIN SELECT RAISE(ABORT, 'a check result is the app''s record and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_check_sealed_d BEFORE DELETE ON org_check
                BEGIN SELECT RAISE(ABORT, 'a check result is the app''s record and never deleted'); END;
                """);
            AddColumnIfMissing("ai_attempt", "mandate_id", "TEXT");
            Exec("CREATE INDEX IF NOT EXISTS ix_attempt_mandate ON ai_attempt(mandate_id);");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','40') ON CONFLICT(key) DO UPDATE SET value='40';");
        }

        if (have < 41)
        {
            // DECISIONS, FORECASTS, ESCALATIONS AND LATERAL NOTES — `U-org-decisions` (O5b), rung 41, after O5a's 40
            // (docs/ORCHESTRATION.md §§ 2.3, 2.9–2.11, 8; ORGANISATION §§ 4, 5). FIVE TABLES, written only by `OrgStore`:
            //
            // `org_decision` — a position's decision record: its kind, the options it considered and its choice (CLAIMS, stored
            // verbatim), the refs it cites (app records, checked to exist at the write), and the research-ledger entry that holds its
            // rationale as the position's own `decision` entry, written in the same write.
            //
            // `org_forecast` — a forecast on exactly one decision or one mandate (CHECKed): a predicate from a closed, versioned
            // vocabulary, its subject and target, its resolution date, and the probability (the forecaster's CLAIM, a decimal text
            // from 0 to 1, CHECKed); `scored` and `unscored_why` are the APP'S, computed at the write.
            //
            // `org_forecast_resolution` — the APP'S resolution of one forecast from its own measurements (a verdict, a mandate
            // event): yes, no or void, the kind and id of the record it rests on, and why — one row per forecast, in its own table,
            // never merged with the claim it resolves.
            //
            // `org_escalation` — a head's escalation: its reason (a claim), the mandate it is about if any, and the position the
            // APP chose (`to_position`) by walking up the chain (NULL = the owner — a record, never a wake and never a pipe request) beside the
            // heads it skipped and why. `org_lateral` — a note from one position to another: the sender the app stamped, the text
            // (a claim) and its refs. A note wakes nobody, assigns nothing and publishes nothing.
            //
            // APPEND-ONLY IS THE SCHEMA'S: every one of the five refuses UPDATE and DELETE by trigger. Created only where missing, so
            // a crash between any statement here and the stamp reopens cleanly; the stamp last.
            Exec("""
                CREATE TABLE IF NOT EXISTS org_decision(
                  id              TEXT PRIMARY KEY CHECK (id GLOB 'dec-*'),
                  position        TEXT NOT NULL REFERENCES org_position(id),
                  attempt_id      TEXT,
                  kind            TEXT NOT NULL,
                  options         TEXT NOT NULL,
                  choice          TEXT NOT NULL,
                  refs            TEXT NOT NULL,
                  ledger_entry_id INTEGER NOT NULL UNIQUE REFERENCES ledger_entry(id),
                  at              TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_decision_position ON org_decision(position, at);

                CREATE TABLE IF NOT EXISTS org_forecast(
                  id            TEXT PRIMARY KEY CHECK (id GLOB 'fc-*'),
                  decision_id   TEXT REFERENCES org_decision(id),
                  mandate_id    TEXT REFERENCES org_mandate(id),
                  forecaster    TEXT NOT NULL REFERENCES org_position(id),
                  attempt_id    TEXT,
                  vocabulary    INTEGER NOT NULL,
                  predicate     TEXT NOT NULL,
                  subject       TEXT NOT NULL,
                  target        TEXT NOT NULL,
                  resolve_by    TEXT NOT NULL,
                  probability   TEXT NOT NULL CHECK (typeof(probability) = 'text' AND length(probability) <= 30
                                                     AND (probability IN ('0', '1')
                                                          OR (probability GLOB '0.?*' AND substr(probability, 3) NOT GLOB '*[^0-9]*')
                                                          OR (probability GLOB '1.?*' AND substr(probability, 3) NOT GLOB '*[^0]*'))),
                  scored        INTEGER NOT NULL CHECK (scored IN (0, 1)),
                  unscored_why  TEXT,
                  at            TEXT NOT NULL,
                  CHECK ((decision_id IS NULL) <> (mandate_id IS NULL)),
                  CHECK ((scored = 1) = (unscored_why IS NULL))
                );
                CREATE INDEX IF NOT EXISTS ix_forecast_decision ON org_forecast(decision_id);
                CREATE INDEX IF NOT EXISTS ix_forecast_mandate ON org_forecast(mandate_id);

                CREATE TABLE IF NOT EXISTS org_forecast_resolution(
                  forecast_id  TEXT PRIMARY KEY REFERENCES org_forecast(id),
                  outcome      TEXT NOT NULL CHECK (outcome IN ('yes', 'no', 'void')),
                  record_kind  TEXT NOT NULL,
                  record_id    TEXT NOT NULL,
                  why          TEXT NOT NULL,
                  at           TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS org_escalation(
                  id          TEXT PRIMARY KEY CHECK (id GLOB 'esc-*'),
                  sender      TEXT NOT NULL REFERENCES org_position(id),
                  attempt_id  TEXT,
                  unit_id     TEXT NOT NULL REFERENCES org_unit(id),
                  mandate_id  TEXT REFERENCES org_mandate(id),
                  to_position TEXT REFERENCES org_position(id),
                  reason      TEXT NOT NULL,
                  skipped     TEXT NOT NULL,
                  wake_id     TEXT,
                  day         TEXT NOT NULL,
                  at          TEXT NOT NULL,
                  CHECK ((to_position IS NULL) = (wake_id IS NULL))
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_escalation_mandate ON org_escalation(sender, mandate_id) WHERE mandate_id IS NOT NULL;
                CREATE INDEX IF NOT EXISTS ix_escalation_sender ON org_escalation(sender, day);
                CREATE INDEX IF NOT EXISTS ix_escalation_recipient ON org_escalation(to_position, at);

                CREATE TABLE IF NOT EXISTS org_lateral(
                  id          TEXT PRIMARY KEY CHECK (id GLOB 'lat-*'),
                  sender      TEXT NOT NULL REFERENCES org_position(id),
                  attempt_id  TEXT,
                  to_position TEXT NOT NULL REFERENCES org_position(id),
                  text        TEXT NOT NULL,
                  refs        TEXT NOT NULL,
                  at          TEXT NOT NULL,
                  CHECK (sender <> to_position)
                );
                CREATE INDEX IF NOT EXISTS ix_lateral_recipient ON org_lateral(to_position, at);
                CREATE INDEX IF NOT EXISTS ix_lateral_sender ON org_lateral(sender, at);

                CREATE TRIGGER IF NOT EXISTS org_decision_sealed_u BEFORE UPDATE ON org_decision
                BEGIN SELECT RAISE(ABORT, 'a decision is never updated: an edit is a new record'); END;
                CREATE TRIGGER IF NOT EXISTS org_decision_sealed_d BEFORE DELETE ON org_decision
                BEGIN SELECT RAISE(ABORT, 'a decision is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_forecast_sealed_u BEFORE UPDATE ON org_forecast
                BEGIN SELECT RAISE(ABORT, 'a forecast is precommitted and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_forecast_sealed_d BEFORE DELETE ON org_forecast
                BEGIN SELECT RAISE(ABORT, 'a forecast is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_forecast_resolution_sealed_u BEFORE UPDATE ON org_forecast_resolution
                BEGIN SELECT RAISE(ABORT, 'a resolution is the app''s record and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_forecast_resolution_sealed_d BEFORE DELETE ON org_forecast_resolution
                BEGIN SELECT RAISE(ABORT, 'a resolution is the app''s record and never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_escalation_sealed_u BEFORE UPDATE ON org_escalation
                BEGIN SELECT RAISE(ABORT, 'an escalation is never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_escalation_sealed_d BEFORE DELETE ON org_escalation
                BEGIN SELECT RAISE(ABORT, 'an escalation is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS org_lateral_sealed_u BEFORE UPDATE ON org_lateral
                BEGIN SELECT RAISE(ABORT, 'a lateral note is never updated'); END;
                CREATE TRIGGER IF NOT EXISTS org_lateral_sealed_d BEFORE DELETE ON org_lateral
                BEGIN SELECT RAISE(ABORT, 'a lateral note is never deleted'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','41') ON CONFLICT(key) DO UPDATE SET value='41';");
        }

        if (have < 42)
        {
            // A FORECAST'S PROBABILITY IS ITS TEXT, BYTE FOR BYTE — `U-forecast-nul`, rung 42, after O5b's 41 (docs/ORCHESTRATION.md
            // §§ 2.11, 8). SQLite's `length`, `GLOB` and `substr` stop at the first NUL, so rung 41's CHECK reads
            // '0.5' || char(0) || 'garbage' as 0.5 and stores it, though the writer (`ForecastVocabulary.IsProbabilityText`) refuses
            // it — and the resolver could not read the row back. The one shape the CHECK states is ASCII, so a probability whose
            // byte length differs from its character length is no probability: refused before it is stored. A trigger, not a
            // rebuilt table: the CHECK and the append-only triggers stand as rung 41 wrote them. `IF NOT EXISTS` and the stamp
            // last, because the rungs run in autocommit and a crash before the stamp runs this again over what it made.
            Exec("""
                CREATE TRIGGER IF NOT EXISTS org_forecast_probability_bytes BEFORE INSERT ON org_forecast
                WHEN length(CAST(NEW.probability AS BLOB)) <> length(NEW.probability)
                BEGIN SELECT RAISE(ABORT, 'a forecast''s probability is refused: its bytes and its characters differ (a NUL or a character beyond ASCII inside it), so it is not the decimal text it reads as.'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','42') ON CONFLICT(key) DO UPDATE SET value='42';");
        }

        if (have < 43)
        {
            // THE PROVEN CELL AND THE ASSURANCE EACH CELL LAUNCH RAN UNDER — `U-cell-linux-c`, rung 43, after `U-forecast-nul`'s 42. ORCHESTRATION
            // §§ 2.5, 2.8; ORGANISATION § 15.
            //
            // `cell_proof.boot` — a SHA-256 over this boot's id (never the id itself): a proof counts only on the boot that measured it, so a
            // reboot that changed the kernel's command line or its security modules holds no proof until the start bench runs again. NULL
            // on a row no build wrote (nothing wrote one before this rung) and such a row never counts.
            //
            // `cell_proof.egress` — the egress classes the proof's rows measured (comma-separated, e.g. `none,web`): a launch whose cell names
            // a class its proof did not measure is refused (L4). NULL on a row no build wrote, which admits no class. `cell_proof_row` — every
            // row of the benchmark that wrote the proof, PASS or GAP, with what it saw: the reach the owner accepted with `web` (loopback and
            // his LAN on 443) is recorded here as GAP rows, stated, never as passes (fix pass 1, R4).
            //
            // `cell_proof_revocation` — one row per proof a launch's canary found no longer true (its profile recomputed to another hash):
            // the proof stops counting, and is never edited or deleted.
            //
            // `cell_assurance` — one row per attempt that ran in a cell, written once by the app at launch: the provider, the policy and the
            // profile it ran under, the proof that admitted it (NOT NULL — no proof, no cell launch), the kernel, ABI and security modules,
            // its egress, its cgroup, its harness, and the attempt's class (the weaker side). `cell_assurance_row` — per property × side
            // (cell, harness, attempt) the enforcement class: HARD_PLATFORM, HARD_APP, MEDIATED, ADVISORY or GAP (a gap asserted, never
            // hidden), with the evidence it rests on. Lanes and presence read these (§ 2.5); no backfill: nothing ran in a cell before.
            // Every table refuses UPDATE and DELETE by trigger; created only where missing and the stamp last, so a crash between any
            // statement and the stamp reopens cleanly.
            AddColumnIfMissing("cell_proof", "boot", "TEXT");
            AddColumnIfMissing("cell_proof", "egress", "TEXT");
            Exec("""
                CREATE TABLE IF NOT EXISTS cell_proof_row(
                  id        INTEGER PRIMARY KEY AUTOINCREMENT,
                  proof_id  INTEGER NOT NULL REFERENCES cell_proof(id),
                  name      TEXT NOT NULL,
                  kind      TEXT NOT NULL CHECK (kind IN ('PASS','GAP')),
                  seen      TEXT NOT NULL,
                  UNIQUE(proof_id, name)
                );
                CREATE TRIGGER IF NOT EXISTS cell_proof_row_sealed_u BEFORE UPDATE ON cell_proof_row
                BEGIN SELECT RAISE(ABORT, 'a proof''s row is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS cell_proof_row_sealed_d BEFORE DELETE ON cell_proof_row
                BEGIN SELECT RAISE(ABORT, 'a proof''s row is never deleted'); END;
                CREATE TABLE IF NOT EXISTS cell_proof_revocation(
                  id          INTEGER PRIMARY KEY AUTOINCREMENT,
                  proof_id    INTEGER NOT NULL REFERENCES cell_proof(id),
                  reason      TEXT NOT NULL,
                  revoked_at  TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS cell_assurance(
                  attempt_id     TEXT PRIMARY KEY,
                  provider       TEXT NOT NULL,
                  policy_hash    TEXT NOT NULL,
                  profile_hash   TEXT NOT NULL,
                  proof_id       INTEGER NOT NULL REFERENCES cell_proof(id),
                  kernel         TEXT NOT NULL,
                  landlock_abi   INTEGER NOT NULL,
                  lsm            TEXT NOT NULL,
                  egress         TEXT NOT NULL,
                  cgroup         TEXT NOT NULL,
                  harness        TEXT NOT NULL,
                  attempt_class  TEXT NOT NULL CHECK (attempt_class IN ('HARD_PLATFORM','HARD_APP','MEDIATED','ADVISORY','GAP')),
                  recorded_at    TEXT NOT NULL
                );
                CREATE TABLE IF NOT EXISTS cell_assurance_row(
                  id          INTEGER PRIMARY KEY AUTOINCREMENT,
                  attempt_id  TEXT NOT NULL REFERENCES cell_assurance(attempt_id),
                  property    TEXT NOT NULL,
                  side        TEXT NOT NULL CHECK (side IN ('cell','harness','attempt')),
                  class       TEXT NOT NULL CHECK (class IN ('HARD_PLATFORM','HARD_APP','MEDIATED','ADVISORY','GAP')),
                  evidence    TEXT NOT NULL,
                  UNIQUE(attempt_id, property, side)
                );
                CREATE TRIGGER IF NOT EXISTS cell_proof_sealed_u BEFORE UPDATE ON cell_proof
                BEGIN SELECT RAISE(ABORT, 'a cell proof is never updated: a revocation is a new row'); END;
                CREATE TRIGGER IF NOT EXISTS cell_proof_sealed_d BEFORE DELETE ON cell_proof
                BEGIN SELECT RAISE(ABORT, 'a cell proof is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS cell_proof_revocation_sealed_u BEFORE UPDATE ON cell_proof_revocation
                BEGIN SELECT RAISE(ABORT, 'a revocation is never updated'); END;
                CREATE TRIGGER IF NOT EXISTS cell_proof_revocation_sealed_d BEFORE DELETE ON cell_proof_revocation
                BEGIN SELECT RAISE(ABORT, 'a revocation is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS cell_assurance_sealed_u BEFORE UPDATE ON cell_assurance
                BEGIN SELECT RAISE(ABORT, 'a cell launch''s assurance is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS cell_assurance_sealed_d BEFORE DELETE ON cell_assurance
                BEGIN SELECT RAISE(ABORT, 'a cell launch''s assurance is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS cell_assurance_row_sealed_u BEFORE UPDATE ON cell_assurance_row
                BEGIN SELECT RAISE(ABORT, 'an assurance row is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS cell_assurance_row_sealed_d BEFORE DELETE ON cell_assurance_row
                BEGIN SELECT RAISE(ABORT, 'an assurance row is never deleted'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','43') ON CONFLICT(key) DO UPDATE SET value='43';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: rungs land in landing order, and a unit overtaken renumbers here and in Versions.
        const int seatsRung = 44;
        if (have < seatsRung)
        {
            // THE ALLOWANCE A LAUNCH WAS RESERVED AT, AND WHETHER ITS TURN IS HELD TO IT — `U-org-seats` (docs/ORCHESTRATION.md
            // §§ 2.1, 2.4; R15 § 3c; R18 #1). `ai_attempt.allow_in` and `allow_out`, the input and output tokens its reservation priced,
            // and `turn_bound`, `enforced` (the app's harness withholds any request that could pass them) or `reservation` (a vendor's
            // program: the reservation is the only bound, an overrun recorded and charged). Composed by the app from the seat it resolved
            // before the row, written by `AiAttemptStore.Begin` in the row's own insert, and NEVER UPDATED: a trigger refuses an UPDATE
            // that changes any of the three, so a past launch's bound cannot be re-described after its bill. NO BACKFILL: a launch before
            // this rung has NULL — unknown, never a guess. Columns added only where missing and the trigger `IF NOT EXISTS`, the stamp
            // last: the rungs run in autocommit, and a crash between any statement here and the stamp runs this again over what it made.
            AddColumnIfMissing("ai_attempt", "allow_in", "INTEGER CHECK (allow_in IS NULL OR allow_in > 0)");
            AddColumnIfMissing("ai_attempt", "allow_out", "INTEGER CHECK (allow_out IS NULL OR allow_out > 0)");
            AddColumnIfMissing("ai_attempt", "turn_bound", "TEXT CHECK (turn_bound IS NULL OR turn_bound IN ('enforced','reservation'))");
            Exec("""
                CREATE TRIGGER IF NOT EXISTS ai_attempt_bound_fixed BEFORE UPDATE OF allow_in, allow_out, turn_bound ON ai_attempt
                WHEN OLD.allow_in IS NOT NEW.allow_in OR OLD.allow_out IS NOT NEW.allow_out OR OLD.turn_bound IS NOT NEW.turn_bound
                BEGIN SELECT RAISE(ABORT, 'a launch''s allowance and bound are refused an update: they are what it was reserved at, written once.'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{seatsRung}') ON CONFLICT(key) DO UPDATE SET value='{seatsRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: rungs land in landing order, and a unit overtaken renumbers here and in Versions.
        const int lineageRung = Versions.InputLineageRung;
        if (have < lineageRung)
        {
            // WHAT EACH ATTEMPT'S PACKET GAVE IT — `U-org-packets-b` (docs/ORCHESTRATION.md § 2.6: "Input lineage: each attempt records
            // what it was given"; "a position's cursor advances only with the attempt's committed outcome"). `ai_attempt_input` — one row
            // per record the packet SHOWED: a lateral note, a forecast due, a resolution, an escalation, a delivery to judge, a
            // decision, a ledger entry, a mandate event — by its kind and id, a reference and never a copy (§ 8). Written by the app
            // only, in the turn's own committed transition (`CouncilRelay.CommitTurn`), never for a launch the gate refused at its last
            // check or one that crashed before its commit — so a note such a launch was shown rides the next packet again
            // (at-least-once, stated). Append-only: UPDATE and DELETE refused by trigger, so "since the last packet" cannot be
            // rewound or advanced past the record of what ran. No backfill: no attempt before this rung was given a position packet.
            // `IF NOT EXISTS` throughout and the stamp last, because the rungs run in autocommit and a crash before the stamp runs
            // this again over what it made.
            Exec("""
                CREATE TABLE IF NOT EXISTS ai_attempt_input(
                  attempt_id TEXT NOT NULL REFERENCES ai_attempt(id),
                  kind       TEXT NOT NULL CHECK (kind IN ('lateral','forecast','resolution','escalation','delivery','decision','ledger','mandate-event')),
                  ref_id     TEXT NOT NULL CHECK (length(ref_id) BETWEEN 1 AND 200),
                  PRIMARY KEY(attempt_id, kind, ref_id)
                );
                CREATE INDEX IF NOT EXISTS ix_attempt_input_ref ON ai_attempt_input(kind, ref_id);
                CREATE TRIGGER IF NOT EXISTS ai_attempt_input_sealed_u BEFORE UPDATE ON ai_attempt_input
                BEGIN SELECT RAISE(ABORT, 'what an attempt was given is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS ai_attempt_input_sealed_d BEFORE DELETE ON ai_attempt_input
                BEGIN SELECT RAISE(ABORT, 'what an attempt was given is never deleted'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{lineageRung}') ON CONFLICT(key) DO UPDATE SET value='{lineageRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-billing-classes): a unit overtaken renumbers here and in Versions, nothing else.
        const int billingRung = 46;
        if (have < billingRung)
        {
            // WHO PAYS FOR A LAUNCH — `U-billing-classes` (docs/ORCHESTRATION.md § 2.4; ORGANISATION § 10; COUNCIL rule 4).
            // `ai_attempt.billing_class`, `plan` (the owner's AI plan, counted at list price against the plan's capacity — not money),
            // `key` (an API key: real money, against the money cap) or `unknown` (counted against both). Composed by the app from the
            // seat verdict its admission read, written by `AiAttemptStore.Begin` in the row's own insert, and NEVER UPDATED: a trigger
            // refuses an UPDATE that changes it, so a past launch cannot be moved to the other ceiling after its bill. A row from before
            // the rung is `unknown` — true: nobody recorded it — and so counts in both. The column added only where missing and the
            // trigger `IF NOT EXISTS`, the stamp last: the rungs run in autocommit, and a crash between any statement here and the stamp
            // runs this again over what it made.
            AddColumnIfMissing("ai_attempt", "billing_class",
                "TEXT NOT NULL DEFAULT 'unknown' CHECK (billing_class IN ('plan','key','unknown'))");
            Exec("""
                CREATE TRIGGER IF NOT EXISTS ai_attempt_billing_fixed BEFORE UPDATE OF billing_class ON ai_attempt
                WHEN OLD.billing_class IS NOT NEW.billing_class
                BEGIN SELECT RAISE(ABORT, 'a launch''s billing class is refused an update: it is who paid for it, written once.'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{billingRung}') ON CONFLICT(key) DO UPDATE SET value='{billingRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-org-verbs-c): 48 is the board's assignment (47 is U-board-a1's); a unit overtaken
        // renumbers here and in Versions, nothing else.
        const int charterRung = 48;
        if (have < charterRung)
        {
            // A UNIT'S CHARTER IS ITS DECISION RECORD — `U-org-verbs-c` (docs/ORCHESTRATION.md § 2.9; ORGANISATION §§ 3, 5).
            // `org_unit.charter_decision_id` names the `charter` decision (`org_decision`, rung 41) the verb that chartered the unit
            // wrote in the same write: the rationale is that decision's ledger entry, a CLAIM, and the forecasts hang from it.
            // It REPLACES `charter_publication_id`, which nothing ever wrote (no backward compatibility is owed, CLAUDE.md): the old
            // column is dropped where present and the new one added where missing — NULL on every unit the rung seeded, which no
            // verb chartered. The stamp last: the rungs run in autocommit, and a crash between either statement and the stamp runs
            // this again over what it made, each statement a no-op the second time.
            if (ReadInt("SELECT COUNT(*) FROM pragma_table_info('org_unit') WHERE name='charter_publication_id'") is > 0)
                Exec("ALTER TABLE org_unit DROP COLUMN charter_publication_id;");
            AddColumnIfMissing("org_unit", "charter_decision_id", "TEXT REFERENCES org_decision(id)");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{charterRung}') ON CONFLICT(key) DO UPDATE SET value='{charterRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-board-a1): a unit overtaken renumbers here and in Versions, nothing else.
        // 47: unused (overtaken by U-org-verbs-c, 2026-10-23)
        const int boardRung = Versions.BoardRung;
        if (have < boardRung)
        {
            // THE SECURITY BOARD AS DATA — `U-board-a1` (R24 §§ 4.1, 4.5). Three tables, in this file because the gateway reads the policy
            // on every order and a later board act must write its effect in the same transaction (never `org_*`: the board is outside
            // the chart). `board_seat` — the board's seats, minted by the app: seat class broker, cell or harness, never `cli`; dormant
            // only, because nothing launches one before the activation gate. `board_policy` — the policy, one row per version, the
            // highest in force: decided by `app` on the founding basis only at this rung (`U-board-b` widens both in its own rung), its
            // mode OBSERVE or PAPER and real money off — a live mode or an activation is UNSTORABLE (`U-board-live` relaxes it in its
            // own rung) — its body canonical JSON with its SHA-256. `board_event` — what happened to the board: its founding, an earlier
            // live setting set aside. EVERY TABLE REFUSES UPDATE AND DELETE BY TRIGGER: a version is superseded by a new one, never
            // rewritten — AND AN INSERT OVER A KEY IT ALREADY HOLDS (fix pass 1): `INSERT OR REPLACE` deletes the row it collides with
            // without firing a DELETE trigger while recursive triggers are off, every connection's default, so the update and delete
            // seals alone let a replace rewrite a seat, a version or an event. And no row is reachable under a second key: `board_seat`
            // is WITHOUT ROWID (a replace over board-1's rowid under the id `board-4` deleted board-1), and the policy's version and
            // the event's id ARE their rowids, so each table's one key is the whole of what an insert can collide with. One writer, `BoardStore`. NO BACKFILL FROM THE SETTINGS ROW: an owner-set value of a field the board now holds
            // simply goes (CLAUDE.md, no backward compatibility). `IF NOT EXISTS` throughout and the stamp last, because the rungs run in
            // autocommit and a crash before the stamp runs this again over what it made.
            Exec("""
                CREATE TABLE IF NOT EXISTS board_seat(
                  id            TEXT PRIMARY KEY CHECK (substr(id, 1, 6) = 'board-' AND length(id) BETWEEN 7 AND 40),
                  seat_class    TEXT NOT NULL CHECK (seat_class IN ('broker','cell','harness')),
                  model_class   TEXT NOT NULL CHECK (model_class IN ('strong','standard')),
                  vendor_family TEXT NOT NULL CHECK (length(vendor_family) BETWEEN 1 AND 40),
                  status        TEXT NOT NULL CHECK (status = 'dormant'),
                  founded_at    TEXT NOT NULL
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS board_policy(
                  version        INTEGER PRIMARY KEY CHECK (version >= 1),
                  decider        TEXT NOT NULL CHECK (decider = 'app'),
                  basis          TEXT NOT NULL CHECK (basis = 'founding'),
                  written_at     TEXT NOT NULL,
                  mode           TEXT NOT NULL CHECK (mode IN ('OBSERVE','PAPER')),
                  live_activated INTEGER NOT NULL CHECK (live_activated = 0),
                  body           TEXT NOT NULL CHECK (length(body) BETWEEN 2 AND 65536),
                  body_sha256    TEXT NOT NULL CHECK (length(body_sha256) = 64),
                  supersedes     INTEGER REFERENCES board_policy(version),
                  CHECK ((version = 1 AND supersedes IS NULL) OR supersedes = version - 1)
                );
                CREATE TABLE IF NOT EXISTS board_event(
                  id             INTEGER PRIMARY KEY AUTOINCREMENT,
                  at             TEXT NOT NULL,
                  kind           TEXT NOT NULL CHECK (kind IN ('founded','earlier-live-set-aside')),
                  policy_version INTEGER REFERENCES board_policy(version),
                  home_schema    INTEGER CHECK (home_schema IS NULL OR home_schema >= 0),
                  budget_share   TEXT,
                  detail         TEXT NOT NULL CHECK (length(detail) BETWEEN 1 AND 2000),
                  CHECK (kind <> 'founded' OR (policy_version = 1 AND home_schema IS NOT NULL AND budget_share IS NOT NULL))
                );
                CREATE TRIGGER IF NOT EXISTS board_seat_sealed_u BEFORE UPDATE ON board_seat
                BEGIN SELECT RAISE(ABORT, 'a board seat''s row is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS board_seat_sealed_d BEFORE DELETE ON board_seat
                BEGIN SELECT RAISE(ABORT, 'a board seat''s row is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS board_policy_sealed_u BEFORE UPDATE ON board_policy
                BEGIN SELECT RAISE(ABORT, 'a policy version is written once and never updated: a new version supersedes it'); END;
                CREATE TRIGGER IF NOT EXISTS board_policy_sealed_d BEFORE DELETE ON board_policy
                BEGIN SELECT RAISE(ABORT, 'a policy version is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS board_event_sealed_u BEFORE UPDATE ON board_event
                BEGIN SELECT RAISE(ABORT, 'a board event is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS board_event_sealed_d BEFORE DELETE ON board_event
                BEGIN SELECT RAISE(ABORT, 'a board event is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS board_seat_sealed_i BEFORE INSERT ON board_seat
                WHEN EXISTS (SELECT 1 FROM board_seat WHERE id = NEW.id)
                BEGIN SELECT RAISE(ABORT, 'a board seat''s row is written once: an insert over it, a replace included, is refused'); END;
                CREATE TRIGGER IF NOT EXISTS board_policy_sealed_i BEFORE INSERT ON board_policy
                WHEN EXISTS (SELECT 1 FROM board_policy WHERE version = NEW.version)
                BEGIN SELECT RAISE(ABORT, 'a policy version is written once: an insert over it, a replace included, is refused'); END;
                CREATE TRIGGER IF NOT EXISTS board_event_sealed_i BEFORE INSERT ON board_event
                WHEN NEW.id IS NOT NULL AND EXISTS (SELECT 1 FROM board_event WHERE id = NEW.id)
                BEGIN SELECT RAISE(ABORT, 'a board event is written once: an insert over it, a replace included, is refused'); END;
                """);

            // THE FOUNDING RECORD, ONCE, in one transaction of its own and only while no policy row exists — so a re-run after a
            // crash before the stamp writes nothing twice. The home's own stamp is recorded with it: a refusal of an earlier armed
            // home names the version it was at.
            Board.BoardStore.Found(this, have, DateTimeOffset.UtcNow);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{boardRung}') ON CONFLICT(key) DO UPDATE SET value='{boardRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-org-verbs-e): a unit overtaken renumbers it in Versions, nothing else.
        const int sharesRung = Versions.EvidenceSharesRung;
        if (have < sharesRung)
        {
            // EVERY UNIT'S ENVELOPE HAS THREE DIMENSIONS — `U-org-verbs-e` (docs/ORCHESTRATION.md § 2.4; ORGANISATION § 3). Beside
            // `envelope_share` (AI spend), `org_unit.trial_share` and `org_unit.verdict_share`: decimal TEXT, each a FRACTION of the
            // campaign's own trial or verdict budget the unit's launches may spend — NULL is no own cap (every seeded unit, the legacy
            // divisions included, so the legacy pair admits exactly as before). `strategy_verdict.attempt_id`: the launch that asked
            // the verdict, so its chain (`ai_attempt_funding`) is the unit it is charged to — NULL on a row before the rung and on an
            // in-process ask: funded by no unit, as rung 38 read the app's principals. Plain TEXT, as every attempt column is. The
            // campaigns' budgets are untouched: this rung writes no budget and no verdict. Each column added only where missing and
            // the stamp last: the rungs run in autocommit, and a crash between any statement here and the stamp runs this again
            // over what it made, each statement a no-op the second time.
            AddColumnIfMissing("org_unit", "trial_share", "TEXT");
            AddColumnIfMissing("org_unit", "verdict_share", "TEXT");
            AddColumnIfMissing("strategy_verdict", "attempt_id", "TEXT");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{sharesRung}') ON CONFLICT(key) DO UPDATE SET value='{sharesRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-board-b1): a unit overtaken renumbers it in Versions, nothing else.
        const int actsRung = Versions.BoardActsRung;
        if (have < actsRung)
        {
            // THE BOARD'S ACTS — `U-board-b1` (R24 §§ 4.2–4.4). `board_policy` and `board_event` are REBUILT (no backward compatibility
            // is owed, CLAUDE.md): the policy's decider widens to `board` (an act of active seats) and `owner` (his veto, which only
            // narrows) on the bases `act` and `veto`, `act_id` naming the act behind every version but the founding one — its mode and
            // activation CHECKs UNCHANGED, so a live mode or an activation stays unstorable until `U-board-live`'s own rung — and the
            // event's kinds widen by the owner's in-process presses over the board's own power: its budget share and a seat founded or
            // retired (CHANGE-001). EVERY ROW IS COPIED BYTE FOR BYTE, the body and its hash unchanged, so the record of the founding
            // stays true about what was founded.
            //
            // ONE TRANSACTION for the rebuild, the stamp after everything: the two tables are renamed aside together (a rename moves a
            // child's reference with it, so the child moves too), made again under their names, every row copied, the old ones dropped
            // — which drops their seals — and the seals made again, then COMMIT. A crash before the commit leaves rung 49's tables as
            // they were; one after it finds `act_id` on `board_policy` and rebuilds nothing again. Foreign keys are off only for the
            // rebuild (SQLite's own procedure for changing a table), and checked over the board's tables before the commit.
            if (ReadInt("SELECT COUNT(*) FROM pragma_table_info('board_policy') WHERE name='act_id'") is not > 0)
            {
                Exec("PRAGMA foreign_keys=OFF;");
                try
                {
                    Exec("BEGIN IMMEDIATE;");
                    try
                    {
                        Exec("""
                            ALTER TABLE board_event RENAME TO board_event_49;
                            ALTER TABLE board_policy RENAME TO board_policy_49;
                            CREATE TABLE board_policy(
                              version        INTEGER PRIMARY KEY CHECK (version >= 1),
                              decider        TEXT NOT NULL CHECK (decider IN ('app','board','owner')),
                              basis          TEXT NOT NULL CHECK (basis IN ('founding','act','veto')),
                              act_id         TEXT REFERENCES board_act(id),
                              written_at     TEXT NOT NULL,
                              mode           TEXT NOT NULL CHECK (mode IN ('OBSERVE','PAPER')),
                              live_activated INTEGER NOT NULL CHECK (live_activated = 0),
                              body           TEXT NOT NULL CHECK (length(body) BETWEEN 2 AND 65536),
                              body_sha256    TEXT NOT NULL CHECK (length(body_sha256) = 64),
                              supersedes     INTEGER REFERENCES board_policy(version),
                              CHECK ((version = 1 AND supersedes IS NULL) OR supersedes = version - 1),
                              CHECK ((decider = 'app' AND basis = 'founding') OR (decider = 'board' AND basis = 'act')
                                     OR (decider = 'owner' AND basis = 'veto')),
                              CHECK ((basis = 'founding') = (act_id IS NULL)),
                              CHECK ((basis = 'founding') = (version = 1))
                            );
                            CREATE TABLE board_event(
                              id             INTEGER PRIMARY KEY AUTOINCREMENT,
                              at             TEXT NOT NULL,
                              kind           TEXT NOT NULL CHECK (kind IN ('founded','earlier-live-set-aside','budget-share','seat-founded','seat-retired')),
                              policy_version INTEGER REFERENCES board_policy(version),
                              home_schema    INTEGER CHECK (home_schema IS NULL OR home_schema >= 0),
                              budget_share   TEXT,
                              seat_id        TEXT REFERENCES board_seat(id),
                              detail         TEXT NOT NULL CHECK (length(detail) BETWEEN 1 AND 2000),
                              CHECK (kind <> 'founded' OR (policy_version = 1 AND home_schema IS NOT NULL AND budget_share IS NOT NULL)),
                              CHECK (kind <> 'budget-share' OR budget_share IS NOT NULL),
                              CHECK ((kind IN ('seat-founded','seat-retired')) = (seat_id IS NOT NULL))
                            );
                            """);
                        // THE ROWS ARE COPIED BY THE BOARD'S ONE WRITER (a guard holds that no other file writes a board row), inside
                        // this transaction, byte for byte.
                        Board.BoardStore.CopyForActsRung(this);
                        Exec("""
                            DROP TABLE board_event_49;
                            DROP TABLE board_policy_49;
                            CREATE TRIGGER board_policy_sealed_u BEFORE UPDATE ON board_policy
                            BEGIN SELECT RAISE(ABORT, 'a policy version is written once and never updated: a new version supersedes it'); END;
                            CREATE TRIGGER board_policy_sealed_d BEFORE DELETE ON board_policy
                            BEGIN SELECT RAISE(ABORT, 'a policy version is never deleted'); END;
                            CREATE TRIGGER board_policy_sealed_i BEFORE INSERT ON board_policy
                            WHEN EXISTS (SELECT 1 FROM board_policy WHERE version = NEW.version)
                            BEGIN SELECT RAISE(ABORT, 'a policy version is written once: an insert over it, a replace included, is refused'); END;
                            CREATE TRIGGER board_event_sealed_u BEFORE UPDATE ON board_event
                            BEGIN SELECT RAISE(ABORT, 'a board event is written once and never updated'); END;
                            CREATE TRIGGER board_event_sealed_d BEFORE DELETE ON board_event
                            BEGIN SELECT RAISE(ABORT, 'a board event is never deleted'); END;
                            CREATE TRIGGER board_event_sealed_i BEFORE INSERT ON board_event
                            WHEN NEW.id IS NOT NULL AND EXISTS (SELECT 1 FROM board_event WHERE id = NEW.id)
                            BEGIN SELECT RAISE(ABORT, 'a board event is written once: an insert over it, a replace included, is refused'); END;
                            """);
                        if (ReadInt("SELECT COUNT(*) FROM pragma_foreign_key_check('board_event')") is > 0
                            || ReadInt("SELECT COUNT(*) FROM pragma_foreign_key_check('board_policy')") is > 0)
                            throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT,
                                $"the board's records name a policy version or a seat that is not there, so rung {actsRung} was not applied");
                        Exec("COMMIT;");
                    }
                    catch
                    {
                        Exec("ROLLBACK;");
                        throw;
                    }
                }
                finally
                {
                    Exec("PRAGMA foreign_keys=ON;");
                }
            }

            // THE ACTS AND WHAT HANGS FROM THEM — each made where missing, so a crash before the stamp runs this again over what it made.
            // `board_act`: one act of one seat — `narrow` (applied at once) or `propose` (applied only on another seat's confirmation, so it
            // carries its expiry) — its exact intent and that text's hash, the version it was made against, the rationale (a CLAIM,
            // verbatim, never in the research ledger every role reads), the refs the app checked, and `evidence_class` held NULL by CHECK:
            // no act of this rung allocates to a version (`U-board-live` adds the allocation kind and writes it). `board_act_event`: what
            // happened to an act, each with the seat or principal that did it and its own sealed rationale; ONE DECISION PER SEAT PER ACT
            // and ONE CLOSE PER ACT by unique index, and at most one veto. `board_forecast` and its resolution: `org_forecast`'s shape, the
            // forecaster a board seat. `board_power_proposal`: a proposal of the board's own power (CHANGE-001), shown to the owner and
            // applied by nothing. `board_seat_state`: a seat's state, since its row is sealed — `active` written by the app alone and
            // nothing after `retired`. Every table refuses UPDATE, DELETE and an insert over its key; the text-keyed ones are WITHOUT
            // ROWID, so that key is the only one an insert can collide with.
            Exec("""
                CREATE TABLE IF NOT EXISTS board_act(
                  id             TEXT PRIMARY KEY CHECK (substr(id, 1, 5) = 'bact-' AND length(id) BETWEEN 6 AND 40),
                  kind           TEXT NOT NULL CHECK (kind IN ('narrow','propose')),
                  seat           TEXT NOT NULL REFERENCES board_seat(id),
                  attempt_id     TEXT,
                  intent         TEXT NOT NULL CHECK (length(intent) BETWEEN 2 AND 65536),
                  intent_sha256  TEXT NOT NULL CHECK (length(intent_sha256) = 64),
                  policy_version INTEGER NOT NULL REFERENCES board_policy(version),
                  rationale      TEXT NOT NULL CHECK (length(rationale) BETWEEN 1 AND 4000),
                  refs           TEXT NOT NULL,
                  evidence_class TEXT CHECK (evidence_class IS NULL),
                  expires_at     TEXT,
                  at             TEXT NOT NULL,
                  CHECK ((kind = 'propose') = (expires_at IS NOT NULL))
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS board_act_event(
                  id              INTEGER PRIMARY KEY AUTOINCREMENT,
                  act_id          TEXT NOT NULL REFERENCES board_act(id),
                  kind            TEXT NOT NULL CHECK (kind IN ('proposed','applied','confirmed','refused','expired','stale','vetoed')),
                  seat            TEXT NOT NULL CHECK (seat IN ('app','owner') OR (substr(seat, 1, 6) = 'board-' AND length(seat) BETWEEN 7 AND 40)),
                  attempt_id      TEXT,
                  rationale       TEXT CHECK (rationale IS NULL OR length(rationale) BETWEEN 1 AND 4000),
                  proposer_family TEXT,
                  decider_family  TEXT,
                  same_family     INTEGER CHECK (same_family IS NULL OR same_family IN (0, 1)),
                  policy_version  INTEGER REFERENCES board_policy(version),
                  detail          TEXT,
                  at              TEXT NOT NULL,
                  CHECK ((kind IN ('confirmed','refused')) = (same_family IS NOT NULL)),
                  CHECK (kind NOT IN ('confirmed','refused') OR (rationale IS NOT NULL AND substr(seat, 1, 6) = 'board-')),
                  CHECK (kind NOT IN ('applied','confirmed') OR policy_version IS NOT NULL),
                  CHECK (kind IN ('applied','confirmed','vetoed') OR policy_version IS NULL),
                  CHECK (kind <> 'vetoed' OR seat = 'owner')
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_board_act_decision ON board_act_event(act_id, seat) WHERE kind IN ('confirmed','refused');
                CREATE UNIQUE INDEX IF NOT EXISTS ux_board_act_close ON board_act_event(act_id) WHERE kind IN ('applied','confirmed','expired','stale');
                CREATE UNIQUE INDEX IF NOT EXISTS ux_board_act_veto ON board_act_event(act_id) WHERE kind = 'vetoed';
                CREATE TABLE IF NOT EXISTS board_forecast(
                  id            TEXT PRIMARY KEY CHECK (substr(id, 1, 4) = 'bfc-' AND length(id) BETWEEN 5 AND 40),
                  act_id        TEXT NOT NULL REFERENCES board_act(id),
                  forecaster    TEXT NOT NULL REFERENCES board_seat(id),
                  attempt_id    TEXT,
                  vocabulary    INTEGER NOT NULL,
                  predicate     TEXT NOT NULL,
                  subject       TEXT NOT NULL,
                  target        TEXT NOT NULL,
                  resolve_by    TEXT NOT NULL,
                  probability   TEXT NOT NULL CHECK (typeof(probability) = 'text' AND length(probability) <= 30
                                                     AND (probability IN ('0', '1')
                                                          OR (probability GLOB '0.?*' AND substr(probability, 3) NOT GLOB '*[^0-9]*')
                                                          OR (probability GLOB '1.?*' AND substr(probability, 3) NOT GLOB '*[^0]*'))),
                  scored        INTEGER NOT NULL CHECK (scored IN (0, 1)),
                  unscored_why  TEXT,
                  at            TEXT NOT NULL,
                  CHECK ((scored = 1) = (unscored_why IS NULL))
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS board_forecast_resolution(
                  forecast_id  TEXT PRIMARY KEY REFERENCES board_forecast(id),
                  outcome      TEXT NOT NULL CHECK (outcome IN ('yes', 'no', 'void')),
                  record_kind  TEXT NOT NULL,
                  record_id    TEXT NOT NULL,
                  why          TEXT NOT NULL,
                  at           TEXT NOT NULL
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS board_power_proposal(
                  id         TEXT PRIMARY KEY CHECK (substr(id, 1, 5) = 'bpow-' AND length(id) BETWEEN 6 AND 40),
                  seat       TEXT NOT NULL REFERENCES board_seat(id),
                  attempt_id TEXT,
                  target     TEXT NOT NULL CHECK (target IN ('composition','board-budget','audit-budget','connection','founding-policy-shape','kernel')),
                  text       TEXT NOT NULL CHECK (length(text) BETWEEN 1 AND 4000),
                  at         TEXT NOT NULL
                ) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS board_seat_state(
                  id    INTEGER PRIMARY KEY AUTOINCREMENT,
                  seat  TEXT NOT NULL REFERENCES board_seat(id),
                  state TEXT NOT NULL CHECK (state IN ('dormant','active','retired')),
                  by    TEXT NOT NULL CHECK (by IN ('app','owner')),
                  at    TEXT NOT NULL,
                  CHECK (state <> 'active' OR by = 'app')
                );
                CREATE INDEX IF NOT EXISTS ix_board_seat_state ON board_seat_state(seat, id);
                CREATE TRIGGER IF NOT EXISTS board_seat_state_after_retired BEFORE INSERT ON board_seat_state
                WHEN (SELECT state FROM board_seat_state WHERE seat = NEW.seat ORDER BY id DESC LIMIT 1) = 'retired'
                BEGIN SELECT RAISE(ABORT, 'a retired board seat stays retired: nothing changes its state again'); END;
                """);
            foreach (var (table, key) in new[]
                     {
                         ("board_act", "id"), ("board_act_event", "id"), ("board_forecast", "id"), ("board_forecast_resolution", "forecast_id"),
                         ("board_power_proposal", "id"), ("board_seat_state", "id")
                     })
                Exec($"""
                    CREATE TRIGGER IF NOT EXISTS {table}_sealed_u BEFORE UPDATE ON {table}
                    BEGIN SELECT RAISE(ABORT, 'a row of {table} is written once and never updated'); END;
                    CREATE TRIGGER IF NOT EXISTS {table}_sealed_d BEFORE DELETE ON {table}
                    BEGIN SELECT RAISE(ABORT, 'a row of {table} is never deleted'); END;
                    CREATE TRIGGER IF NOT EXISTS {table}_sealed_i BEFORE INSERT ON {table}
                    WHEN NEW.{key} IS NOT NULL AND EXISTS (SELECT 1 FROM {table} WHERE {key} = NEW.{key})
                    BEGIN SELECT RAISE(ABORT, 'a row of {table} is written once: an insert over it, a replace included, is refused'); END;
                    """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{actsRung}') ON CONFLICT(key) DO UPDATE SET value='{actsRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-chief-wake-once): a unit overtaken renumbers it in Versions, nothing else.
        const int launchEvidenceRung = Versions.LaunchEvidenceRung;
        if (have < launchEvidenceRung)
        {
            // WHAT A LAUNCH WAS OFFERED AND WHAT ITS VENDOR SAID — `U-chief-wake-once` (the M-org1 sitting needs both to diagnose a
            // refused model). MEASUREMENTS, written by the app only, on the launch's own row:
            //
            // `ai_attempt.offered_tools` — the NAMES of the tools the seat's verified surface offered this launch, sorted, one per line,
            // beside the profile hash that already covered them (SeatProfile.ProfileHash): the hash proves which set, the names say it.
            // Written in the row's own insert from the seat verdict its admission read; NULL where the seat has no verified surface (a
            // CLI seat, a puppet) or before the rung. An UPDATE that changes it is refused by trigger.
            //
            // `ai_attempt.vendor_said` — the runtime's own error lines of the turn, as its stream reported them (a vendor's 4xx or a
            // refusal of the model), bounded and with anything shaped like a credential withheld (VendorSaid). Written once, by the
            // turn's close, where the turn reported any; NULL otherwise. Never a claim of the agent: the stream's error events only. An
            // UPDATE that changes a value already written is refused by trigger.
            //
            // The columns added only where missing and the triggers IF NOT EXISTS, the stamp last: a crash between any statement here and
            // the stamp runs this again over what it made. No backfill: a launch before the rung has NULL — unknown.
            AddColumnIfMissing("ai_attempt", "offered_tools", "TEXT");
            AddColumnIfMissing("ai_attempt", "vendor_said", "TEXT");
            Exec("""
                CREATE TRIGGER IF NOT EXISTS ai_attempt_offered_fixed BEFORE UPDATE OF offered_tools ON ai_attempt
                WHEN OLD.offered_tools IS NOT NEW.offered_tools
                BEGIN SELECT RAISE(ABORT, 'a launch''s offered tools are refused an update: they are what its seat was verified as, written once.'); END;
                CREATE TRIGGER IF NOT EXISTS ai_attempt_vendor_said_once BEFORE UPDATE OF vendor_said ON ai_attempt
                WHEN OLD.vendor_said IS NOT NULL AND OLD.vendor_said IS NOT NEW.vendor_said
                BEGIN SELECT RAISE(ABORT, 'what a launch''s vendor said is refused an update: it is written once, by the turn''s close.'); END;
                """);

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{launchEvidenceRung}') ON CONFLICT(key) DO UPDATE SET value='{launchEvidenceRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-lineage-check): a unit overtaken renumbers it in Versions, nothing else.
        const int artifactLineageRung = Versions.ArtifactLineageRung;
        if (have < artifactLineageRung)
        {
            // EVERY ARTIFACT NAMES ITS AUTHOR POSITION AND THE ATTEMPT WHOSE READS PRODUCED IT — `U-lineage-check` (VISION § 7.2: lineage
            // not recorded when an artifact is made cannot be rebuilt; R26 stage 2 unit 1). `org_delivery.author` is the position that
            // delivered — the mandate's holder, the one caller `Deliver` admits — written in the delivery's own insert and sealed into its
            // manifest, so the id it is the hash of covers it. Then one BEFORE INSERT trigger per artifact table, composed from
            // `ArtifactLineage.Kinds` (this assembly's constants only): an insert with no author, an author that is neither a position nor
            // the kind's app principal, or no attempt while a position wrote it, is refused — whichever writer tried. Triggers on INSERT
            // only: a row written before this rung stays exactly as it was and reads "not recorded" (`ArtifactLineage.Of`), never
            // backfilled. The column added only where missing and the triggers IF NOT EXISTS, the stamp last: a crash between any
            // statement and the stamp runs this again over what it made.
            AddColumnIfMissing("org_delivery", "author", "TEXT REFERENCES org_position(id)");
            foreach (var kind in ArtifactLineage.Kinds) Exec(ArtifactLineage.TriggerSql(kind));
            Exec(ArtifactLineage.RevisionTriggerSql());

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{artifactLineageRung}') ON CONFLICT(key) DO UPDATE SET value='{artifactLineageRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-backtest-dedupe-role): a unit overtaken renumbers it in Versions, nothing else.
        const int runReuseRung = Versions.RunReuseRung;
        if (have < runReuseRung)
        {
            // A DEDUPLICATED BACKTEST BELONGS TO WHOEVER ASKED — `U-backtest-dedupe-role`. A run's id hashes what decided its result
            // and never who asked, so a position whose request is identical to a run another position recorded first is given its
            // OWN row (its role, its attempt, its own figures) beside that one, and `strategy_run.reuses_run` names the run whose
            // computation it is: the lineage, and the run whose trial covers it — trial keys still carry no role (EVID-001). Written
            // by the app in the row's own insert; NULL on a run that is its own computation and on every run before the rung. The
            // column added only where missing and the stamp last, so a crash between them runs this again as a no-op.
            AddColumnIfMissing("strategy_run", "reuses_run", "TEXT REFERENCES strategy_run(id)");

            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{runReuseRung}') ON CONFLICT(key) DO UPDATE SET value='{runReuseRung}';");
        }

        const int boardForecastLineageRung = Versions.BoardForecastLineageRung;
        if (have < boardForecastLineageRung)
        {
            // A BOARD FORECAST NAMES THE ATTEMPT THAT MADE IT — `U-cards-2` (U-lineage-check's card: `board_forecast` accepted a null
            // attempt). One BEFORE INSERT trigger, INSERT only: a row written before this rung keeps its NULL, never backfilled. The
            // trigger IF NOT EXISTS and the stamp last, so a crash between them runs this again over what it made.
            Exec(ArtifactLineage.BoardForecastTriggerSql());
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{boardForecastLineageRung}') ON CONFLICT(key) DO UPDATE SET value='{boardForecastLineageRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: a unit overtaken renumbers it in Versions, nothing else.
        const int fillScopeIndexRung = Versions.FillScopeIndexRung;
        if (have < fillScopeIndexRung)
        {
            // A PAPER RUN'S FILLS ARE READ BY ACCOUNT, PLATFORM AND TIME (`U-paper-closure`, R28 G1): every note an author reads about a run, and every
            // scoped figure, walks `FillStore.Scoped`'s `WHERE account_id=… AND connector=… ORDER BY at`. An index and nothing else, IF NOT EXISTS, the
            // stamp last: a crash between them runs this again over what it made.
            Exec("CREATE INDEX IF NOT EXISTS ix_fill_scope ON fill(account_id, connector, at);");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{fillScopeIndexRung}') ON CONFLICT(key) DO UPDATE SET value='{fillScopeIndexRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: a unit overtaken renumbers it in Versions, nothing else.
        const int scorecardIndexRung = Versions.ScorecardIndexRung;
        if (have < scorecardIndexRung)
        {
            // THE SCORECARDS' TWO READS, INDEXED (`U-perf-scan`, R28 G3): every refresh of a page with a scorecard reads a position's
            // forecasts by `org_forecast.forecaster`, oldest first, and the base rates and a unit's mandates read `org_mandate_event` by
            // `kind` and time — both walked every row of their table. Indexes and nothing else, IF NOT EXISTS, the stamp last: a crash
            // between them runs this again over what it made.
            Exec("CREATE INDEX IF NOT EXISTS ix_forecast_forecaster ON org_forecast(forecaster, at);");
            Exec("CREATE INDEX IF NOT EXISTS ix_mandate_event_kind ON org_mandate_event(kind, at);");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{scorecardIndexRung}') ON CONFLICT(key) DO UPDATE SET value='{scorecardIndexRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE (U-board-alive): a unit overtaken renumbers it in Versions, nothing else.
        const int petitionRung = Versions.BoardPetitionRung;
        if (have < petitionRung)
        {
            // A POSITION'S PETITION TO THE SECURITY BOARD — `U-board-alive` (R24 § 4.1: an agent that wants more permission can only
            // propose it to the board). A RECORD THAT APPLIES NOTHING: the position's typed intent and its hash, read strictly against the
            // version in force when it was filed (`policy_version`), its direction, the position's own words (a claim), and the ONE active
            // seat the app woke for it (`routed_to`, the app's choice). Only a board act changes the policy. A board id is never a
            // petitioner. Sealed like every board table: UPDATE, DELETE and an insert over its key refused; WITHOUT ROWID so the key is the
            // only one an insert can collide with. CREATE IF NOT EXISTS and the stamp last: a crash before the stamp re-runs it over what it
            // made, writing nothing twice.
            Exec("""
                CREATE TABLE IF NOT EXISTS board_petition(
                  id             TEXT PRIMARY KEY CHECK (substr(id, 1, 5) = 'bpet-' AND length(id) BETWEEN 6 AND 40),
                  position       TEXT NOT NULL CHECK (length(position) BETWEEN 1 AND 64 AND substr(position, 1, 6) <> 'board-'),
                  attempt_id     TEXT,
                  intent         TEXT NOT NULL CHECK (length(intent) BETWEEN 2 AND 65536),
                  intent_sha256  TEXT NOT NULL CHECK (length(intent_sha256) = 64),
                  direction      TEXT NOT NULL CHECK (direction IN ('widens','narrows')),
                  policy_version INTEGER NOT NULL REFERENCES board_policy(version),
                  rationale      TEXT NOT NULL CHECK (length(rationale) BETWEEN 1 AND 4000),
                  routed_to      TEXT NOT NULL REFERENCES board_seat(id),
                  at             TEXT NOT NULL
                ) WITHOUT ROWID;
                CREATE INDEX IF NOT EXISTS ix_board_petition_position ON board_petition(position, at);
                CREATE TRIGGER IF NOT EXISTS board_petition_sealed_u BEFORE UPDATE ON board_petition
                BEGIN SELECT RAISE(ABORT, 'a row of board_petition is written once and never updated'); END;
                CREATE TRIGGER IF NOT EXISTS board_petition_sealed_d BEFORE DELETE ON board_petition
                BEGIN SELECT RAISE(ABORT, 'a row of board_petition is never deleted'); END;
                CREATE TRIGGER IF NOT EXISTS board_petition_sealed_i BEFORE INSERT ON board_petition
                WHEN NEW.id IS NOT NULL AND EXISTS (SELECT 1 FROM board_petition WHERE id = NEW.id)
                BEGIN SELECT RAISE(ABORT, 'a row of board_petition is written once: an insert over it, a replace included, is refused'); END;
                """);
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{petitionRung}') ON CONFLICT(key) DO UPDATE SET value='{petitionRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: a unit overtaken renumbers it in Versions, nothing else.
        const int toolCallDurationRung = Versions.ToolCallDurationRung;
        if (have < toolCallDurationRung)
        {
            // A TOOL CALL'S DURATION (`U-door-bounds`): the app's own wall time for each call, from its arrival at the harness's surface or the
            // door's verb to its answer, in milliseconds — what the vendor's per-call limit is measured against, and what the Work page names
            // when a call ran long. Written in the row's own insert; NULL on every row before the rung, never backfilled. The column added only
            // where missing and the stamp last, so a crash between them runs this again as a no-op.
            AddColumnIfMissing("tool_call", "duration_ms", "INTEGER");
            // AND THE WORK PAGE'S READ OF THE LAST DAY, INDEXED (the opus review): every refresh asks for the day's slow calls by time.
            Exec("CREATE INDEX IF NOT EXISTS ix_tool_call_at ON tool_call(at);");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{toolCallDurationRung}') ON CONFLICT(key) DO UPDATE SET value='{toolCallDurationRung}';");
        }

        // THE RUNG'S NUMBER, SPELLED ONCE: a unit overtaken renumbers it in Versions, nothing else.
        const int mandateLineRung = Versions.MandateLineRung;
        if (have < mandateLineRung)
        {
            // THE MANDATE A MANDATE WAS ISSUED UNDER (`U-org-stalls`): one its decider held, open, at the issue. Written in the row's own insert by
            // `OrgStore` and never updated (the table's own trigger). NULL on every mandate issued before the rung: nothing recorded it then, and
            // it is not guessed. The column added only where missing and the stamp last, so a crash between them runs this again as a no-op.
            AddColumnIfMissing("org_mandate", "under_id", "TEXT REFERENCES org_mandate(id)");
            Exec($"INSERT INTO meta(key,value) VALUES('schema_version','{mandateLineRung}') ON CONFLICT(key) DO UPDATE SET value='{mandateLineRung}';");
        }

        var found = ReadInt("SELECT value FROM meta WHERE key='schema_version'") ?? 0;
        if (found > Versions.DatabaseSchemaVersion)
            throw new TradeAgentException(ErrorCode.STATE_DATABASE_CORRUPT,
                $"database schema {found} is newer than this build supports ({Versions.DatabaseSchemaVersion})");
    }

    /// <summary>
    /// THE SCHEMA-28 SEED: the root, the two divisions and the two legacy positions, each with one
    /// <c>org_event</c> saying the app wrote it.
    ///
    /// <para><b>Idempotent, because one kind of crash runs it twice.</b> The rungs run in autocommit and the
    /// stamp is a rung's last statement, so a crash anywhere between the first insert here and the stamp
    /// reopens at 27 with part or all of this already written. The five rows have fixed ids and
    /// <c>ON CONFLICT DO NOTHING</c>. An event's key is a counter, which no conflict clause can refuse, so each
    /// event is inserted only <c>WHERE NOT EXISTS</c> a seed event for that id. Units before positions and
    /// every row before its event, because the foreign keys are checked as each statement commits.</para>
    ///
    /// <para><b><c>detail</c> is composed here, from ids and fixed words</b>, and from nothing an agent wrote, so
    /// the record cannot carry an instruction. Every value is this assembly's own constant, bound as a
    /// parameter.</para>
    /// </summary>
    void SeedOrganisation(string at)
    {
        Unit(OrgIds.Root, parent: null, OrgUnitKind.Root, head: null);
        Unit(OrgIds.Operations, OrgIds.Root, OrgUnitKind.Division, CouncilRoles.Operations);
        Unit(OrgIds.Research, OrgIds.Root, OrgUnitKind.Division, CouncilRoles.Research);
        Position(CouncilRoles.Operations, OrgIds.Operations);
        Position(CouncilRoles.Research, OrgIds.Research);

        void Unit(string id, string? parent, string kind, string? head)
        {
            using (var u = Cmd("""
                INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, envelope_share, created_at, closed_at)
                VALUES($id, $parent, $kind, $head, $status, NULL, $at, NULL)
                ON CONFLICT DO NOTHING
                """, ("$id", id), ("$parent", parent), ("$kind", kind), ("$head", head),
                ("$status", OrgUnitStatus.Active), ("$at", at)))
                u.ExecuteNonQuery();

            using var e = Cmd("""
                INSERT INTO org_event(at, unit_id, position_id, kind, decider, detail)
                SELECT $at, $id, NULL, $kind, $decider, $detail
                 WHERE NOT EXISTS (SELECT 1 FROM org_event
                                    WHERE kind = $kind AND unit_id = $id AND position_id IS NULL)
                """, ("$at", at), ("$id", id), ("$kind", OrgEventKind.Seeded), ("$decider", OrgDecider.App),
                ("$detail", $"unit={id} kind={kind} parent={parent ?? "none"} head={head ?? "owner"}"));
            e.ExecuteNonQuery();
        }

        void Position(string id, string unit)
        {
            var home = CouncilRoles.HomeDir(id);
            using (var p = Cmd("""
                INSERT INTO org_position(id, unit_id, home_dir, status, seat_runtime, seat_model, seat_allow_in,
                                         seat_allow_out, created_at, ended_at)
                VALUES($id, $unit, $home, $status, NULL, NULL, NULL, NULL, $at, NULL)
                ON CONFLICT DO NOTHING
                """, ("$id", id), ("$unit", unit), ("$home", home), ("$status", OrgPositionStatus.Active),
                ("$at", at)))
                p.ExecuteNonQuery();

            using var e = Cmd("""
                INSERT INTO org_event(at, unit_id, position_id, kind, decider, detail)
                SELECT $at, $unit, $id, $kind, $decider, $detail
                 WHERE NOT EXISTS (SELECT 1 FROM org_event WHERE kind = $kind AND position_id = $id)
                """, ("$at", at), ("$unit", unit), ("$id", id), ("$kind", OrgEventKind.Seeded),
                ("$decider", OrgDecider.App), ("$detail", $"position={id} unit={unit} home={home}"));
            e.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// THE SCHEMA-30 SEED: the two readings rung 30 records, and the one backfill.
    ///
    /// <para><b>Idempotent, for the reason <see cref="SeedOrganisation"/> is.</b> A reading's key is a counter,
    /// which no conflict clause can refuse, so each is inserted only <c>WHERE NOT EXISTS</c> a row with the same
    /// source, class, terms, version and read date; and the backfill touches only a row whose class is still
    /// NULL, so a rerun restates nothing. Every value is this assembly's own constant, bound as a parameter.</para>
    /// </summary>
    void SeedDataLicences(string at)
    {
        Reading(Data.BinanceArchive.Source, Data.DataLicence.ResearchOnly, Data.DataLicence.ArchiveTermsUrl,
            Data.DataLicence.ArchiveTermsVersion, Data.DataLicence.ArchiveTermsReadOn, Data.DataLicence.ArchiveNote);
        Reading(Data.ForwardBars.Source, Data.DataLicence.Unverified, Data.DataLicence.ForwardTermsUrl,
            Data.DataLicence.ForwardTermsVersion, Data.DataLicence.ForwardTermsReadOn, Data.DataLicence.ForwardNote);

        using var backfill = Cmd("""
            UPDATE dataset SET licence_class=$class, terms_url=$url, terms_version=$version, terms_read_on=$read
             WHERE source=$src AND licence_class IS NULL
            """, ("$class", Data.DataLicence.ResearchOnly), ("$url", Data.DataLicence.ArchiveTermsUrl),
            ("$version", Data.DataLicence.ArchiveTermsVersion), ("$read", Data.DataLicence.ArchiveTermsReadOn),
            ("$src", Data.BinanceArchive.Source));
        backfill.ExecuteNonQuery();

        void Reading(string source, string licenceClass, string url, string version, string readOn, string note)
        {
            using var c = Cmd("""
                INSERT INTO data_licence(source, licence_class, terms_url, terms_version, terms_read_on, note,
                                         recorded_at)
                SELECT $src, $class, $url, $version, $read, $note, $at
                 WHERE NOT EXISTS (SELECT 1 FROM data_licence
                                    WHERE source=$src AND licence_class=$class AND terms_url=$url
                                      AND terms_version=$version AND terms_read_on=$read)
                """, ("$src", source), ("$class", licenceClass), ("$url", url), ("$version", version),
                ("$read", readOn), ("$note", note), ("$at", at));
            c.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// ADDS A COLUMN ONLY WHERE THE TABLE LACKS IT. The rungs run in autocommit and the stamp is a rung's last
    /// statement, so a crash between an <c>ALTER</c> and the stamp runs the rung again — and a second
    /// <c>ADD COLUMN</c> of the same name is an error, which would leave the database unable to open at all.
    /// Both names are this assembly's own constants.
    /// </summary>
    void AddColumnIfMissing(string table, string column, string type)
    {
        if (ReadInt($"SELECT COUNT(*) FROM pragma_table_info('{Lit(table)}') WHERE name='{Lit(column)}'") is > 0)
            return;
        Exec($"ALTER TABLE {table} ADD COLUMN {column} {type};");
    }

    /// <summary>
    /// One of this build's own constants, as a SQL string literal. <see cref="Exec"/> takes no
    /// parameters — every rung above is a fixed statement — and a migration that needs a long text
    /// gets it from a <c>const</c> in this assembly and from nowhere else, so this doubles the quote
    /// against a future edit to one of those constants rather than against any input.
    /// </summary>
    static string Lit(string constant) => constant.Replace("'", "''", StringComparison.Ordinal);

    int? ReadInt(string sql)
    {
        using var c = _conn.CreateCommand();
        c.CommandText = sql;
        var o = c.ExecuteScalar();
        return o is null || o is DBNull ? null : int.TryParse(o.ToString(), out var i) ? i : null;
    }

    public string? GetKv(string key) => Read(_ =>
    {
        using var c = Cmd("SELECT value FROM kv WHERE key=$k", ("$k", key));
        return c.ExecuteScalar() as string;
    });

    public void SetKv(string key, string value) => Write(_ =>
    {
        using var c = Cmd("INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=$v", ("$k", key), ("$v", value));
        return c.ExecuteNonQuery();
    });

    /// <summary>
    /// WRITE-ONCE, ENFORCED BY SQLITE AND NOT BY THE CALLER — <c>INSERT … ON CONFLICT DO NOTHING</c>,
    /// answering whether this call is the one that inserted.
    ///
    /// <para><see cref="SetKv"/> is an UPSERT, so every "written once and never updated" record in
    /// this database is a rule kept by the code that reads before it writes. That is enough where
    /// one writer holds one lock. It is not enough for a row whose existence ENDS a refusal
    /// (<c>LossReopen</c>): there the second writer would not just overwrite a value, it would move
    /// the instant a reopen claims to have happened at and replace the evidence underneath it, and
    /// a check-then-write cannot state that it did not — only the insert can.</para>
    ///
    /// <para>False means the key was already there and NOTHING was written. It is not an error: it
    /// is the answer a caller races for and loses, and the row that is already there is the one that
    /// counts.</para>
    /// </summary>
    public bool AddKvOnce(string key, string value) => Write(_ =>
    {
        using var c = Cmd("INSERT INTO kv(key,value) VALUES($k,$v) ON CONFLICT(key) DO NOTHING", ("$k", key), ("$v", value));
        return c.ExecuteNonQuery() == 1;
    });

    /// <summary>
    /// EVERY KV ROW UNDER ONE KEY PREFIX, in key order — the read a family of keys needs when the
    /// members are not known in advance (the day's closed symbols, which are whichever symbols
    /// breached).
    ///
    /// <para><c>substr</c> rather than <c>LIKE</c>, because a prefix holding <c>%</c> or <c>_</c>
    /// would match rows it does not own under <c>LIKE</c> and the escaping is one more thing to get
    /// wrong; and rather than a range comparison, because that decides the answer by collation.
    /// This table holds tens of rows, so the scan costs nothing worth the ambiguity.</para>
    /// </summary>
    public IReadOnlyList<(string Key, string Value)> KvStartingWith(string prefix) => Read(_ =>
    {
        ArgumentNullException.ThrowIfNull(prefix);
        using var c = Cmd("SELECT key,value FROM kv WHERE substr(key,1,$n)=$p ORDER BY key",
            ("$n", prefix.Length), ("$p", prefix));

        var rows = new List<(string, string)>();
        using var r = c.ExecuteReader();
        while (r.Read()) rows.Add((r.GetString(0), r.GetString(1)));
        return (IReadOnlyList<(string, string)>)rows;
    });

    public void Dispose()
    {
        lock (_gate) _conn.Dispose();
    }
}
