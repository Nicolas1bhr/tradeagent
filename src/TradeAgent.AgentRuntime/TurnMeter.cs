using System.Globalization;
using System.Text;
using System.Text.Json;
using TradeAgent.Core;
using TradeAgent.Core.Board;
using TradeAgent.Core.Db;

namespace TradeAgent.AgentRuntime;

/// <summary>
/// WHAT ONE TURN USED, AS THE RUNTIME ITSELF REPORTED IT. Never a number this software worked out.
///
/// Measured, not assumed. Codex CLI 0.153.4 on macOS, 2026-09-06,
/// <c>codex exec -s read-only --skip-git-repo-check --json "say hi"</c> — the fourth and last line
/// of stdout, verbatim:
///
/// <code>
/// {"type":"turn.completed","usage":{"input_tokens":17232,"cached_input_tokens":12928,"cache_write_input_tokens":0,"output_tokens":6,"reasoning_output_tokens":0}}
/// </code>
///
/// Two things that event does NOT carry, and both matter downstream:
///
/// <list type="bullet">
/// <item><b>No model name.</b> Nothing in that run's four events named a model — not
/// <c>thread.started</c>, not <c>turn.started</c>, not the message item. So <see cref="Model"/> is
/// null for this runtime, and no model is guessed here: a model guessed at this layer would become
/// a price indistinguishable from a measured one. What happens instead is one layer up and says so
/// out loud — <see cref="CostCatalog.Price"/> charges the DEAREST model in that runtime's catalogue
/// and labels the figure an estimate on every screen it reaches (<c>U-prices</c>). An owner who
/// knows better names the model in <c>costs.json</c>, or their own two numbers on the Safety
/// page.</item>
/// <item><b>Cached input is a SUBSET of <see cref="InputTokens"/></b>, not a number beside it —
/// 12,928 of the 17,232 were served from cache. Adding the two would bill the cached half twice, so
/// <see cref="UncachedInputTokens"/> is what carries the full input rate.</item>
/// </list>
///
/// <see cref="ReasoningOutputTokens"/> is likewise a subset of <see cref="OutputTokens"/> and is
/// recorded for the owner to read, never added to the bill a second time.
/// </summary>
public sealed record TurnUsage(
    long InputTokens,
    long CachedInputTokens,
    long CacheWriteInputTokens,
    long OutputTokens,
    long ReasoningOutputTokens,
    string? Model)
{
    /// <summary>Input tokens that were NOT served from cache — the ones at the full input rate.</summary>
    public long UncachedInputTokens => Math.Max(0, InputTokens - CachedInputTokens);

    /// <summary>Nothing was reported. Distinct from "not reported at all", which is a null usage.</summary>
    public bool IsEmpty =>
        InputTokens == 0 && CachedInputTokens == 0 && CacheWriteInputTokens == 0 &&
        OutputTokens == 0 && ReasoningOutputTokens == 0;

    /// <summary>
    /// Two usage events from ONE run, added. A run that reports its tokens more than once is
    /// summed rather than last-wins, because the direction of a wrong bill matters: summing a
    /// cumulative report over-states what the turn cost and can only stop the AI early, while
    /// keeping the last of several per-turn reports under-states it and lets the cap be walked past.
    /// Codex 0.153.4 emits exactly one, so on the measured runtime the two are the same number.
    /// </summary>
    public TurnUsage Plus(TurnUsage other) => new(
        InputTokens + other.InputTokens,
        CachedInputTokens + other.CachedInputTokens,
        CacheWriteInputTokens + other.CacheWriteInputTokens,
        OutputTokens + other.OutputTokens,
        ReasoningOutputTokens + other.ReasoningOutputTokens,
        Model ?? other.Model);

    /// <summary>
    /// The usage one stream event carries, or null when it carries none.
    ///
    /// The field names are the measured ones first and the other spellings these tools use after,
    /// because this parser has to keep working when a vendor renames a field — which is the whole
    /// reason the manifests beside it are data. What it will NOT do is invent: an event with no
    /// recognisable token count answers null, and a null usage becomes "cost unknown" on the card
    /// rather than a zero, because a turn that cost something unmeasured is not a free turn.
    /// </summary>
    public static TurnUsage? Read(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return null;

        foreach (var container in Containers(e))
        {
            var input = Num(container, "input_tokens", "prompt_tokens", "input");
            var output = Num(container, "output_tokens", "completion_tokens", "output");
            var cached = Nested(container, "cached_input_tokens", "cache_read_input_tokens", "cached_tokens");
            var write = Nested(container, "cache_write_input_tokens", "cache_creation_input_tokens");
            var reasoning = Nested(container, "reasoning_output_tokens", "reasoning_tokens");

            if (input is null && output is null && cached is null && write is null) continue;

            return new TurnUsage(input ?? 0, cached ?? 0, write ?? 0, output ?? 0, reasoning ?? 0,
                Str(container, "model") ?? Str(e, "model"));
        }

        return null;
    }

    /// <summary>
    /// Where a usage object is looked for: the event's own <c>usage</c>, the same one level down
    /// under the wrappers these CLIs use, and the event itself for a runtime that puts the counts
    /// flat on the line.
    /// </summary>
    static IEnumerable<JsonElement> Containers(JsonElement e)
    {
        foreach (var name in new[] { "usage", "token_usage" })
            if (e.TryGetProperty(name, out var u) && u.ValueKind == JsonValueKind.Object)
                yield return u;

        foreach (var wrapper in new[] { "info", "item", "data" })
        {
            if (!e.TryGetProperty(wrapper, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            foreach (var name in new[] { "usage", "token_usage" })
                if (w.TryGetProperty(name, out var u) && u.ValueKind == JsonValueKind.Object)
                    yield return u;
        }

        yield return e;
    }

    static long? Num(JsonElement e, params string[] names)
    {
        foreach (var name in names)
        {
            if (!e.TryGetProperty(name, out var v)) continue;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) return n;
            if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out var s)) return s;
        }
        return null;
    }

    /// <summary>
    /// THE SAME LOOKUP, THEN ONE LEVEL DOWN INTO THE VENDOR'S BREAKDOWN OBJECTS.
    ///
    /// The three SUBSET figures — cached input, cache writes, reasoning output — are the ones a
    /// provider tends to nest: the OpenAI-compatible chat-completions body puts cached input at
    /// <c>usage.prompt_tokens_details.cached_tokens</c> and reasoning at
    /// <c>usage.completion_tokens_details.reasoning_tokens</c>, one level below the totals beside them.
    /// The flat name still wins, so nothing measured on codex 0.153.4 changes; this is only consulted
    /// when the flat name is absent.
    ///
    /// It is only worth doing for the subsets. A missing TOTAL is "the runtime said nothing", which is
    /// already handled honestly; a missing cached figure charges every cached token at the full input
    /// rate, which over-states the bill for a discount the vendor DID publish and the app CAN see.
    /// </summary>
    static long? Nested(JsonElement e, params string[] names)
    {
        if (Num(e, names) is { } flat) return flat;

        foreach (var details in new[]
                 {
                     "prompt_tokens_details", "input_tokens_details",
                     "completion_tokens_details", "output_tokens_details"
                 })
        {
            if (!e.TryGetProperty(details, out var d) || d.ValueKind != JsonValueKind.Object) continue;
            if (Num(d, names) is { } nested) return nested;
        }
        return null;
    }

    static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) &&
        v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()
            : null;
}

/// <summary>
/// WHAT THE APP COULD SEE OF ONE TURN'S CONTEXT, COMPONENT BY COMPONENT, AND HOW MUCH OF IT IT
/// COULD NOT SEE AT ALL.
///
/// <para><b>The units are the units the stream gives.</b> Characters are not tokens and bytes are not
/// tokens, and converting one to the other would be exactly the estimate this record exists to
/// avoid — a number that looks measured, is not, and would end up beside real ones on a screen. So
/// the prompt is counted in characters, tool output in bytes, and the token figures are the
/// runtime's own.</para>
///
/// <para><b>Therefore <see cref="UnattributedInputTokens"/> is large, and that is the finding.</b>
/// The only part of the input the stream accounts for in tokens is the part it says came from cache.
/// Everything else — the CLI's system prompt, the tool schemas, the instruction files, the
/// conversation so far — arrives as one number with no breakdown, so it is labelled unattributed
/// rather than divided up by guesswork. <c>docs/COUNCIL.md</c> rule 4 asks for the observable
/// components measured and the remainder named; naming the remainder honestly is most of the value.</para>
///
/// <para>Measured against a real turn: codex-cli 0.153.4 on this Mac, 2026-09-07, asked to run
/// <c>ls</c>. The command item arrives twice with one id — once <c>item.started</c> with
/// <c>"aggregated_output":""</c>, once <c>item.completed</c> with the output on it — so items are
/// counted by id and the largest output seen for an id is the one that counts.</para>
/// </summary>
public sealed record TurnContext
{
    /// <summary>Characters of the prompt THE APP WROTE, or null where the app did not write it.</summary>
    public int? PromptChars { get; init; }

    /// <summary>Distinct command or tool items the stream showed, counted by item id.</summary>
    public int CommandItems { get; init; }

    /// <summary>Bytes of tool output the stream carried, where an item carried any.</summary>
    public int ToolOutputBytes { get; init; }

    /// <summary>Bytes of stream the app kept for this turn. The whole of what it had to look at.</summary>
    public int StreamBytes { get; init; }

    public long InputTokens { get; init; }
    public long CachedInputTokens { get; init; }
    public long UncachedInputTokens { get; init; }

    /// <summary>
    /// Input tokens no component of this record accounts for. The cached ones are accounted for
    /// because the runtime said so; nothing else in the stream is reported in tokens at all.
    /// </summary>
    public long UnattributedInputTokens { get; init; }

    public long OutputTokens { get; init; }
    public long ReasoningOutputTokens { get; init; }

    /// <summary>
    /// HOW THE TURN ENDED, where the app chose the ending itself. See
    /// <see cref="AgentTurnEnded.Outcome"/>: null for a vendor CLI, which ends with an exit code and
    /// no word, and a coded word for the app-owned harness, which stopped the turn on its own bound.
    /// </summary>
    public string? Ended { get; init; }

    /// <summary>
    /// THE VENDOR'S OWN WORDS, where it refused the turn for its usage limit, or null. On the row because
    /// the row is the record: a turn charged nothing has to say why, and a turn the limit cut after it
    /// had worked says what stopped it. See <see cref="VendorLimit"/>. A turn the APP refused before any
    /// request — the key withheld from an origin it was not pasted for, or no key held at all — carries
    /// the app's sentence here instead, for the same reason (<see cref="AgentTurnEnded.KeyWithheld"/>,
    /// <see cref="AgentTurnEnded.KeyNotHeld"/>).
    /// </summary>
    public string? Refused { get; init; }

    /// <summary>
    /// THE KIND OF THE ACTIVATION GATE'S REFUSAL, where it refused this turn at its last check after admission
    /// (<see cref="AgentTurnEnded.GateRefused"/>; review of <c>U-thinking-seats-a</c>, item 1): <c>Position</c> or
    /// <c>HostOrLaunch</c>, as data, with the gate's own sentence in <see cref="Refused"/>. O3 routes the wakes such a turn gave
    /// back by this, never by the words. Null on every other turn.
    /// </summary>
    public string? GateKind { get; init; }

    /// <summary>
    /// THE CANON THE TURN RAN UNDER (<c>U-canon</c>): its version, when it was this build's own canon and nothing stood
    /// in for it; the SHA-256 of the text the turn received; whether that text is the app's own; and, on a CLI, whether an
    /// <c>AGENTS.override.md</c> lay beside it. Absent on a turn that launched nothing. No rung and no setting: the old
    /// canon against the new is two builds, and this is how each attempt says which one it was.
    /// </summary>
    public int? CanonVersion { get; init; }

    /// <inheritdoc cref="CanonVersion"/>
    public string? CanonSha256 { get; init; }

    /// <inheritdoc cref="CanonVersion"/>
    public bool? CanonAppOwn { get; init; }

    /// <inheritdoc cref="CanonVersion"/>
    public bool? CanonOverride { get; init; }

    /// <summary>
    /// THE OBJECTIVES THE TURN WAS SCHEDULED UNDER (<see cref="RoleObjectives.Version"/>, <c>U-reconcile-wakes</c>): what
    /// each role was taken to own when the app decided whether its look was worth paying for. No rung: two builds'
    /// meanings are told apart by what their attempts say here, as the canon's are.
    /// </summary>
    public int? ObjectivesVersion { get; init; }

    /// <summary>
    /// HOW THE TURN'S PROMPT REACHED THE RUNTIME (<c>U-prompt-stdin</c>): <c>stdin</c>, or the sentence naming a runtime that cannot
    /// read it and was given the prompt on its command line. Absent on a turn that launched no process. No rung.
    /// </summary>
    public string? PromptIn { get; init; }

    /// <summary>
    /// THE SESSION THE TURN RAN IN (<c>U-org-packets-a</c>; <see cref="AgentTurnEnded.Session"/>): <c>fresh</c> or <c>resumed</c>, with
    /// <see cref="SessionWhy"/> beside a fresh one. Absent on a turn that launched nothing. No rung.
    /// </summary>
    public string? Session { get; init; }

    /// <inheritdoc cref="Session"/>
    public string? SessionWhy { get; init; }

    /// <summary>
    /// THE PACKET'S UTF-8 BYTES PER BLOCK (<c>U-org-packets-a</c>; <see cref="MissionSituation.Text(out PacketBytes)"/>), in the order
    /// the blocks were written, or absent where the prompt was not a Situation. Bytes, never tokens: the target of about 2 k tokens
    /// for an executor's packet (ORGANISATION § 6) is read against the runtime's own token figures beside them, never converted.
    /// </summary>
    public PacketBytes? Packet { get; init; }

    /// <summary>
    /// THE REQUEST NOTHING MEASURED (<see cref="AgentTurnEnded.UsageUnreported"/>, <c>U-org-seats</c> fix pass 1): which response of
    /// the turn reported no usage, so its cost was never counted as zero and the reservation stands. Absent where every response
    /// reported its own. No rung.
    /// </summary>
    public string? UsageUnreported { get; init; }

    /// <summary>The sentence that stops the numbers above being read as a full breakdown.</summary>
    public string Note { get; init; } = Unmeasured;

    public const string Unmeasured =
        "characters and bytes are not tokens and are never converted to them; the only input this "
        + "stream accounts for in tokens is the cached part, so the rest is unattributed";

    /// <summary>
    /// Reads one turn's stream. Never throws and never invents: a line that is not JSON, or an event
    /// shape nobody here recognises, contributes nothing rather than a guess.
    /// </summary>
    public static TurnContext Read(string raw, int? promptChars, TurnUsage? usage, string? ended = null)
    {
        // Counted by ITEM ID, largest output per id. A command arrives as `item.started` with an
        // empty output and again as `item.completed` with the output on it; counting the lines would
        // report two commands and, worse, would report the output twice the day a runtime streams it
        // in pieces.
        var outputs = new Dictionary<string, int>(StringComparer.Ordinal);
        var anonymous = 0;

        foreach (var line in (raw ?? "").Replace("\r\n", "\n").Split('\n'))
        {
            var text = line.Trim();
            if (text.Length == 0 || text[0] != '{') continue;

            JsonElement item;
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (!doc.RootElement.TryGetProperty("item", out var e) || e.ValueKind != JsonValueKind.Object)
                    continue;
                item = e.Clone();
            }
            catch (JsonException) { continue; }

            if (!IsToolItem(item)) continue;

            var id = Text(item, "id") ?? $"#{anonymous++}";
            var bytes = OutputBytes(item);
            outputs[id] = Math.Max(outputs.TryGetValue(id, out var had) ? had : 0, bytes);
        }

        var input = usage?.InputTokens ?? 0;
        var cached = usage?.CachedInputTokens ?? 0;

        return new TurnContext
        {
            PromptChars = promptChars,
            CommandItems = outputs.Count,
            ToolOutputBytes = outputs.Values.Sum(),
            StreamBytes = Encoding.UTF8.GetByteCount(raw ?? ""),
            InputTokens = input,
            CachedInputTokens = cached,
            UncachedInputTokens = usage?.UncachedInputTokens ?? 0,
            UnattributedInputTokens = Math.Max(0, input - cached),
            OutputTokens = usage?.OutputTokens ?? 0,
            ReasoningOutputTokens = usage?.ReasoningOutputTokens ?? 0,
            Ended = ended
        };
    }

    /// <summary>
    /// An item the AI RAN rather than wrote. By exclusion on purpose: the measured runtime calls its
    /// one <c>command_execution</c>, and a vendor that renames it should make this count MORE, not
    /// silently nothing — an uncounted tool item makes the context look smaller than it was, which
    /// is the direction that misleads.
    /// </summary>
    static bool IsToolItem(JsonElement item) =>
        Text(item, "type") is { } type
        && !type.Equals("agent_message", StringComparison.OrdinalIgnoreCase)
        && !type.Equals("reasoning", StringComparison.OrdinalIgnoreCase)
        // NOR THE VENDOR'S OWN WARNING (U-cli-code-mode): codex prints a warning as an `error` item (exec/src/
        // event_processor_with_jsonl_output.rs:409-419 at rust-v0.160.1), and attempt 4's every turn read one command and no output —
        // the warning that its tools could not run, counted as the work they did not do. It goes to the logs (AgentTurnEnded.VendorWarnings).
        && !type.Equals("error", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Bytes of output an item carries, where it carries any. <c>aggregated_output</c> is the
    /// measured field on codex 0.153.4; the others are the spellings the neighbouring CLIs use, in
    /// the same spirit as <see cref="TurnUsage.Read"/>.
    /// </summary>
    static int OutputBytes(JsonElement item)
    {
        foreach (var name in new[] { "aggregated_output", "output", "stdout", "result" })
            if (Text(item, name) is { } s) return Encoding.UTF8.GetByteCount(s);
        return 0;
    }

    static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}

/// <summary>One line of <c>state/agent-turns.jsonl</c>. Written by the app; nothing reads it back.</summary>
public sealed record TurnRecord
{
    public DateTimeOffset Started { get; init; }
    public DateTimeOffset Ended { get; init; }
    public double Seconds { get; init; }

    /// <summary>The runtime's own session id, when it has told us one. Diagnostics only.</summary>
    public string? Session { get; init; }

    public string? Runtime { get; init; }
    public int ExitCode { get; init; }

    public long? InputTokens { get; init; }
    public long? CachedInputTokens { get; init; }
    public long? CacheWriteInputTokens { get; init; }
    public long? OutputTokens { get; init; }
    public long? ReasoningOutputTokens { get; init; }
    public string? Model { get; init; }

    public decimal? Cost { get; init; }
    public string? Currency { get; init; }

    /// <summary>Why <see cref="Cost"/> is absent. Present exactly when it is.</summary>
    public string? Unpriced { get; init; }

    /// <summary>
    /// Present when <see cref="Cost"/> is an upper bound rather than a bill — the runtime named no
    /// model and the dearest entry in its catalogue was charged. On the line as well as on the
    /// screens, because this file is the evidence behind a day's total and a reader adding it up
    /// has to be able to see which turns were estimates.
    /// </summary>
    public string? Estimated { get; init; }

    /// <summary>The rate was the owner's own two numbers rather than any list price.</summary>
    public bool PricedByOwner { get; init; }

    /// <summary>What the app could see of this turn's context. See <see cref="TurnContext"/>.</summary>
    public TurnContext? Context { get; init; }
}

/// <summary>HOW A TURN'S RESERVATION WAS SIZED (<c>U-turn-reservation</c>; R25 D13).</summary>
public enum ReservationRule
{
    /// <summary>The whole turn bound: an API key's turn, a turn nobody established the payer of, an unknown price, or a bound below the estimate.</summary>
    Bound,

    /// <summary>A plan turn on a seat with too few measured turns: <see cref="TurnMeter.PlanFactor"/> typical turns.</summary>
    Default,

    /// <summary>A plan turn: <see cref="TurnMeter.PlanFactor"/> × the 99th percentile of its seat's last measured turns.</summary>
    Measured,

    /// <summary>A plan turn whose measured turns are so cheap that one typical turn is more.</summary>
    Floor
}

/// <summary>
/// ONE TURN'S RESERVATION AND WHY (<c>U-turn-reservation</c>): <see cref="Price"/> is what admission holds, priced at the seat's rate;
/// <see cref="Rule"/> and <see cref="Why"/> say how it was sized, in the owner's words for the Costs page; <see cref="Bound"/> is the
/// whole turn bound where the reservation is smaller than it, and null where it IS the bound.
/// </summary>
public sealed record TurnReservation(TurnPrice Price, ReservationRule Rule, string Why)
{
    /// <summary>The whole turn bound where <see cref="Price"/> is below it (a plan turn's estimate); null where the price is the bound.</summary>
    public decimal? Bound { get; init; }

    /// <summary>A reservation nobody could price: unknown, never zero.</summary>
    public static TurnReservation Unpriced(string why) => new(TurnPrice.Unknown(why), ReservationRule.Bound, why);
}

/// <summary>
/// THE LAUNCHES THIS PROCESS IS STILL FLYING — the one kind of open <c>ai_attempt</c> row that is
/// not a turn nobody will ever hear from again.
///
/// <para><b>Why it exists.</b> A meter opening the database turns every LAUNCHED row LOST and keeps
/// its reservation as its cost, because such a row belongs to a process that is gone. That reading
/// was exactly right while one turn ran at a time. Two roles' turns may now overlap, so a second
/// meter built over the same file — a test's restart, an app that rebuilt one — would declare a
/// turn that is running right now LOST, and the usage that turn then reported would be refused by
/// its own row: <see cref="AiAttemptStore.End"/> writes only a row still LAUNCHED. The day would be
/// short by a reservation for work that was really done.</para>
///
/// <para><b>Skipping a row releases nothing.</b> A LAUNCHED row's reservation counts against the
/// day's ceiling exactly as a LOST row's cost does, so the conservative direction is kept whichever
/// way this answers — which is what makes it safe to answer "leave that one alone".</para>
///
/// <para><b>In memory, and process-wide.</b> A claim that outlived the process holding it could
/// never be released, so a restart holds none and loses them all, which is right: nothing it finds
/// open can still be flying. <see cref="Shared"/> is the app's; tests pass their own for the reason
/// <see cref="AgentPresence"/> is passed one, and a fresh instance is what a restart is.</para>
/// </summary>
public sealed class LiveAttempts
{
    readonly Lock _gate = new();
    readonly HashSet<string> _ids = new(StringComparer.Ordinal);

    /// <summary>The process-wide register every meter in the app reports its launches to.</summary>
    public static LiveAttempts Shared { get; } = new();

    /// <summary>Records that this launch is in flight. Called the moment its row goes in.</summary>
    public void Enter(string id)
    {
        lock (_gate) _ids.Add(id);
    }

    /// <summary>
    /// Records that it is not any more — its close has been written, or the role that owned it has
    /// started another turn, which is the same fact arriving late.
    /// </summary>
    public void Leave(string? id)
    {
        if (id is not { Length: > 0 }) return;
        lock (_gate) _ids.Remove(id);
    }

    /// <summary>Whether this launch is one of the flying ones. Read by the relay's fence.</summary>
    public bool Holds(string? id)
    {
        if (id is not { Length: > 0 }) return false;
        lock (_gate) return _ids.Contains(id);
    }

    /// <summary>A snapshot, so a caller can hold it across a query without holding the lock.</summary>
    public IReadOnlyCollection<string> Ids
    {
        get { lock (_gate) return [.. _ids]; }
    }
}

/// <summary>
/// WHAT THE AI HAS COST TODAY, AND THE CEILING IT STOPS AT.
///
/// One line per turn goes to <c>state/agent-turns.jsonl</c> — in the APP's state directory, never
/// the agent's own home. The agent can write anywhere in its workspace, so a bill kept there would
/// be a bill the party being billed can edit; it is the same rule the material ledger keeps between
/// what the scanner measured and what the agent says about it.
///
/// Today's two totals live in <c>kv</c>, so there is no schema change and no new table: the file is
/// the detail and the row is the running sum. The day is stored beside them as a LOCAL date, so the
/// reset is at the owner's midnight rather than UTC's — an owner in Ljubljana whose cap reset at
/// 01:00 or 02:00 would be reading a "today" that is not theirs.
/// </summary>
public sealed class TurnMeter
{
    /// <summary>The per-turn detail, in the app's state directory. Appended to, never rewritten.</summary>
    public static string RecordPath => Path.Combine(Paths.State, "agent-turns.jsonl");

    readonly Database _db;
    readonly AiAttemptStore _attempts;
    readonly Func<string?> _session;
    readonly Func<OwnerPrice?> _owner;
    readonly Func<decimal> _cap;

    /// <summary>
    /// THE OWNER'S PLAN-CAPACITY CEILING (<c>U-billing-classes</c>): what the day's <c>plan</c> and <c>unknown</c> launches are admitted
    /// against — a list-price equivalent, never money. A meter handed none holds plan capacity to the money cap's own reading in the
    /// same admission: one cap counting both, which is what every launch was held to before the classes existed.
    /// </summary>
    readonly Func<decimal>? _planCap;

    /// <summary>
    /// WHO THE SEAT HOME'S SIGN-IN BILLS NOW, by the app's own latest reading of it (<c>U-billing-classes</c>, fix pass 2): the class the
    /// runtime's status command, under the seat home, said on the app's cadence (<see cref="SeatSignInReading.SignedInClass"/>) — the one
    /// sign-in every CLI and broker seat launches on. Null where nothing has read a signed-in seat yet. Never an agent's word, never a
    /// model call: a process the app starts and reads. What the loop's first look holds a role to (<see cref="ClassOf"/>).
    /// </summary>
    readonly Func<string?>? _signIn;

    /// <summary>One role's slice of the daily ceiling, as a fraction. An equal share by default.</summary>
    readonly Func<string, decimal> _share;

    /// <summary>
    /// ONE SEAT PER LAUNCH (<c>U-org-seats</c>): the runtime, model, allowance and bound a role's next turn runs on — null the chair's
    /// launch nobody named. Asked ONCE in <see cref="Begin"/>; the reservation is priced at it, the row records it, and the
    /// conversation and the harness read the admitted one back (<see cref="OpenSeatFor"/>), so nothing resolves the same question
    /// twice. A price is looked up by (runtime, model), so both halves are the seat's or neither is. Throws
    /// <see cref="SeatRefusedException"/> for a seat that cannot be read, which refuses the launch.
    /// </summary>
    readonly Func<string?, SeatSpec> _seat;

    readonly Func<DateTimeOffset> _now;
    readonly string _path;
    readonly Lock _gate = new();

    /// <summary>The launches this process is flying, so a second meter does not lose them.</summary>
    readonly LiveAttempts _live;

    /// <summary>
    /// THE ATTEMPT EACH CONVERSATION HAS OPEN, AND THE LENGTH OF THE PROMPT IT WAS LAUNCHED WITH.
    ///
    /// One per role, because one conversation per role is what the app runs and the owner can type
    /// into the chair's while another role's mission turn is in flight. A single slot handed that
    /// chat turn the OTHER role's row to close — the mission turn's reservation resolved by the
    /// chat's usage — and then left the mission turn to open a fresh row with nothing reserved on
    /// it. Two turns, one reservation, and the day's ceiling short by a whole turn.
    ///
    /// A role with no entry is a turn nothing opened, and the context record says so rather than
    /// reporting a zero-length prompt that nobody wrote.
    ///
    /// <c>HeldForTheLoop</c> is whether this launch's CLOSE belongs in the mission loop's committed
    /// transition (<see cref="CommitStaged"/>) or is written the moment the turn ends. The owner's
    /// typed turn is admitted and reserved like any other but publishes nothing and consumes no
    /// wake, so it has no transition to be part of.
    /// </summary>
    readonly Dictionary<string, (string Id, int PromptChars, bool HeldForTheLoop, string? SeatClass, PacketBytes? Packet, SeatSpec Spec)> _open = [];

    /// <summary>
    /// THE ATTEMPT ONE ROLE'S LAUNCH BELONGS TO, or the id ITS next launch will carry — that role's, and never another's.
    ///
    /// Read by the launch-grant mint (<c>U-containment</c>): the token handed to one agent process
    /// names the attempt that process's work is charged to, so "which attempt placed this order" is
    /// answered by the app's own record rather than by an agent describing itself. PER ROLE, because
    /// that is what the meter now holds — a single slot would hand the chair's grant another role's
    /// attempt id, which is the same confusion `U-budget-reserve` removed from the reservations.
    ///
    /// The role's own minted id is the fallback for the same reason <see cref="Mint"/> exists: a message that
    /// names its own attempt is built before <see cref="Begin"/> writes the row. ANOTHER role's minted id is never the
    /// answer (<c>U-mint-per-launch</c>): it fell back to one shared slot, whoever had minted into it.
    /// </summary>
    public string? OpenAttemptIdFor(string? role)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(Key(role), out var held)) return held.Id;
            var key = Key(role);
            for (var i = _minted.Count - 1; i >= 0; i--)
                if (_minted[i].Role == key) return _minted[i].Id;
            return null;
        }
    }

    /// <summary>
    /// THE IDS MINTED AND NOT YET LAUNCHED UNDER, each with the role it was minted for (<c>U-mint-per-launch</c>).
    /// <see cref="Mint"/> adds one so the turn's message can name it; <see cref="Begin"/> takes exactly the one its
    /// caller hands back, and <see cref="Forget"/> drops one whose turn gave up. Nothing is committed while one sits
    /// here — a minted id nobody launched under names no row, which is why the relay's fence refuses a file naming one.
    ///
    /// <para>A LIST, NOT A SLOT. One slot (<c>_minted ??= NewId()</c>, taken by every <c>Begin</c>) handed two callers
    /// the same id, and let the owner's chat — admitted through this meter — launch under the id the loop had already
    /// written into its prompt.</para>
    /// </summary>
    readonly List<(string Id, string Role)> _minted = [];

    /// <summary>
    /// THE ROLES WHOSE LAUNCH IS BEING WRITTEN, between <see cref="Begin"/>'s look at <see cref="_open"/> and its row
    /// going in (<c>U-mint-per-launch</c>): a second launch of the same role in that window is refused as one would be
    /// while the first is open.
    /// </summary>
    readonly HashSet<string> _launching = new(StringComparer.Ordinal);

    /// <summary>
    /// THE CLOSE OF A TURN THE MISSION LOOP OWNS, METERED AND NOT YET COMMITTED.
    ///
    /// <para>A turn's END belongs in the same transaction as what that turn published and what
    /// became of the wakes it consumed (<c>docs/COUNCIL.md</c> rule 6, "one committed transition").
    /// The runtime reports its usage part-way through <see cref="Record"/>, which is before the
    /// relay has even looked at what the turn wrote — so the close is measured here and held until
    /// <see cref="CommitStaged"/> runs it inside the turn's own commit.</para>
    ///
    /// <para><b>Nothing is lost if it is never committed.</b> The row stays LAUNCHED, and the next
    /// meter to open this database turns it LOST with its reservation as its cost. That is the
    /// conservative reading and it is the one this whole table exists to keep.</para>
    ///
    /// <para><b>ONE PER ROLE, CARRYING THE ATTEMPT IT CLOSES.</b> It was a single slot while one
    /// turn ran at a time. With two roles turning, the second to end overwrote the first one's held
    /// close, so the first role's committed transition wrote the OTHER role's close — inside the
    /// first role's transaction, against the first role's published work — and the first role's row
    /// stayed LAUNCHED until a restart declared it LOST. The attempt id is kept beside the write so
    /// a commit can say which launch it is closing rather than trusting the slot it came out of.</para>
    /// </summary>
    readonly Dictionary<string, (string? Attempt, Action Write)> _staged = [];

    /// <summary>
    /// PROCESSES OF AN ENDED TURN THAT ITS TEARDOWN COULD NOT END (<c>U-agent-tree</c>). The row of that turn
    /// is closed — its usage, or its reservation, is what the ledger measured — and anything of it still
    /// running past that is spending the owner's AI account where no ceiling sees it. So every launch is
    /// refused while one of these is the same process and still running, in a sentence naming them; each is
    /// re-read at every launch by pid and start time, and the hold lifts by itself once they are gone.
    /// </summary>
    readonly List<ProcessEntry> _survivors = [];

    /// <summary>
    /// THE PRESENCE THE SURVIVORS OF A LAUNCH THE APP COULD NOT HOLD STILL HOLD (<c>U-unjobbed-presence</c>): closed when the
    /// register above is cleared, and not before — the material scanner attests no inbox sighting while any of them runs.
    /// </summary>
    readonly List<IDisposable> _survivorPresence = [];

    public TurnMeter(Database db, Func<decimal> cap, Func<string?>? session = null,
        Func<string?>? runtimeId = null, Func<DateTimeOffset>? now = null, string? recordPath = null,
        Func<OwnerPrice?>? owner = null, Func<string?>? model = null,
        Func<string, decimal>? share = null, Func<string?, SeatSpec>? seat = null, LiveAttempts? live = null,
        Func<string, string?>? declaredSeat = null, Func<decimal>? planCap = null, Func<string?>? signIn = null)
    {
        _db = db;
        _planCap = planCap;
        _signIn = signIn;
        _declaredSeat = declaredSeat;
        _live = live ?? LiveAttempts.Shared;
        _attempts = new AiAttemptStore(db);
        _cap = cap;
        _session = session ?? (() => null);
        _owner = owner ?? (() => null);
        // An equal share, so a meter built with no council behind it still answers a role's question
        // with something honest rather than with zero — a zero share is a role that can never work.
        _share = share ?? (_ => 1m / CouncilRoles.All.Length);
        // A METER BUILT WITH NO SEATS BEHIND IT seats every role on the app's one runtime and model at the shipped allowance.
        _seat = seat ?? (role => SeatResolver.Of(role, Safe(runtimeId ?? (() => null)), Safe(model ?? (() => null)),
            TurnAllowance.Default));
        _now = now ?? (() => DateTimeOffset.Now);
        _path = recordPath ?? RecordPath;

        // EVERY ATTEMPT LEFT OPEN IS LOST HERE, AND KEEPS ITS RESERVATION AS ITS COST.
        //
        // This is the line that makes the ceiling a cap. A meter opening this database is either the
        // app starting or a second meter being built over the same file; in both cases a row still
        // LAUNCHED belongs to a process that is gone, and nobody will ever report what that turn
        // used. The vendor has already done the work and billed for it. Releasing the reservation
        // here would mean the allowance came back every time the AI was killed mid-turn — which is
        // exactly what happened before this table existed, and what nothing after it may do.
        //
        // EXCEPT WHAT THIS PROCESS IS STILL FLYING. That is the one open row whose usage IS still
        // coming, and losing it would refuse the report of a turn that really ran — see
        // <see cref="LiveAttempts"/>. A restart holds none of them, so a restart still loses
        // everything; skipping one releases no money either way.
        try { _attempts.LoseOpen(_now(), _live.Ids); }
        catch (Exception) { /* a database that cannot be written must not stop the app starting */ }
    }

    /// <summary>
    /// A turn with nothing in it, used only to ask the price list "could you price this runtime at
    /// all?". Zero tokens at any rate is zero, so the ANSWER is never a number worth having — what
    /// is worth having is whether an answer came back at all.
    /// </summary>
    static readonly TurnUsage Probe = new(0, 0, 0, 0, 0, null);

    /// <summary>Raised after a turn has been recorded, so the card can redraw on the new total.</summary>
    public event Action? Changed;

    /// <summary>
    /// Meters one finished turn: the line in the file, then the running totals.
    ///
    /// It never throws. This is called from the end of a turn and a meter that could break a turn
    /// would be a bill that stops the work — so a file that cannot be appended to costs the DETAIL
    /// of one turn, and the totals the cap reads are written separately and still move.
    /// </summary>
    /// <param name="role">
    /// WHOSE CONVERSATION THIS TURN RAN ON, so the row it closes is that conversation's own open
    /// attempt. <see cref="Attach"/> supplies it; a caller that names none is the chair's, which is
    /// what a launch with no role has always meant.
    /// </param>
    public void Record(AgentTurnEnded ended, string? role = null)
    {
        Warned(ended, role);

        if (ended.Survivors is { Count: > 0 } left)
            lock (_gate)
            {
                _survivors.AddRange(left);
                if (ended.SurvivorPresence is { } present) _survivorPresence.Add(present);
            }
        else ended.SurvivorPresence?.Dispose();

        var price = Charge(ended, role);
        var record = new TurnRecord
        {
            Started = ended.At - ended.Duration,
            Ended = ended.At,
            Seconds = Math.Round(ended.Duration.TotalSeconds, 3),
            Session = Safe(_session),
            Runtime = RuntimeOf(role),
            ExitCode = ended.ExitCode,
            InputTokens = ended.Usage?.InputTokens,
            CachedInputTokens = ended.Usage?.CachedInputTokens,
            CacheWriteInputTokens = ended.Usage?.CacheWriteInputTokens,
            OutputTokens = ended.Usage?.OutputTokens,
            ReasoningOutputTokens = ended.Usage?.ReasoningOutputTokens,
            Model = ended.Usage?.Model,
            Cost = price.Cost,
            Currency = price.Cost is null ? null : price.Currency,
            Unpriced = price.Unpriced,
            Estimated = price.Estimated,
            PricedByOwner = price.ByOwner,
            Context = ContextOf(ended, PromptCharsOfOpenAttempt(role), PacketOfOpenAttempt(role))
        };

        try { File.AppendAllText(_path, Json.Write(record) + Environment.NewLine); }
        catch (Exception) { /* the row below is what the cap reads */ }

        // WHOSE TURN THIS WAS, TAKEN NOW, AND OUT OF THE MAP. The id has to be captured at this
        // instant rather than read again at commit time: a close held for the loop's transaction
        // that later read `_open` would close whichever attempt happened to be open by then. Taken
        // out so a second end for the same conversation cannot resolve one row twice, and matched by
        // id from here on — End writes only the row it names, and only while it is still LAUNCHED.
        string? id = null;
        int? promptChars = null;
        PacketBytes? packet = null;
        var held = false;
        lock (_gate)
            if (_open.Remove(Key(role), out var open))
                (id, promptChars, held, packet) = (open.Id, open.PromptChars, open.HeldForTheLoop, open.Packet);

        void Write() => Close(id, promptChars, packet, ended, price, role);

        // A TURN THE MISSION LOOP OPENED IS CLOSED BY THE MISSION LOOP'S COMMIT, not here. A turn
        // the loop does not own is written at once: the owner typing in the chat window is admitted
        // and reserved like any other now, but it publishes nothing and consumes no wake, so there
        // is no transition for its close to be part of — and holding it in a slot the next mission
        // turn also writes to is how one of the two closes gets lost. So is a turn nothing opened.
        if (!held)
        {
            try { Write(); }
            catch (Exception) { /* a database that cannot be written must not end the turn */ }
        }
        else lock (_gate) _staged[Key(role)] = (id, Write);

        Changed?.Invoke();
    }

    /// <summary>
    /// WHAT ONE TURN IS CHARGED, and the one place a turn the vendor refused is told apart from a turn
    /// that went silent. Four branches, each reading only what the session parsed out of the turn's own
    /// stream (<see cref="AgentTurnEnded.Usage"/>, <see cref="AgentTurnEnded.Limit"/>) or what the app
    /// itself did before any request (<see cref="AgentTurnEnded.KeyWithheld"/>,
    /// <see cref="AgentTurnEnded.KeyNotHeld"/>):
    ///
    /// <list type="number">
    /// <item><b>Usage reported</b> — priced as it always was. A refusal beside it changes nothing: what
    /// the vendor said it used is what it billed.</item>
    /// <item><b>No usage, and the vendor refused before any work</b> — ZERO, with the vendor's sentence on
    /// the row. It reads three things: <c>Limit</c> (the manifest's own pattern matched the stream's error
    /// event), <c>Limit.BeforeAnyWork</c> (no item of any kind, no text and no usage had arrived when the
    /// refusal did) and <c>Usage</c> null. Codex 0.153.4 refused the observed turn at its first request; a
    /// turn the vendor did not run is not one it billed, and charging it the reservation was charging the
    /// owner for the vendor's refusal.</item>
    /// <item><b>No usage, and the app sent nothing</b> — ZERO, with the app's sentence on the row.
    /// <see cref="ApiConversation"/> sets one of two markers, each on one path that returns before a
    /// request is built: <c>KeyWithheld</c> when the key it holds was pasted for another origin and the
    /// holder refused and forgot it (<c>U-key-host-pin</c>), <c>KeyNotHeld</c> when it held no key at all
    /// (<c>U-meter-batch-1</c>). Each is the app's own record of its own act rather than a vendor's report,
    /// and a request never built is a request nobody billed. So is the activation gate's refusal at its last check before any
    /// work (<see cref="AgentTurnEnded.GateRefused"/> with <c>BeforeAnyWork</c>, <c>U-thinking-seats-a</c> review item 1): no
    /// process started and no request was sent, and the row says so with the refusal's kind. And so is the harness's first request
    /// withheld for its size (<see cref="AgentTurnEnded.FirstRequestWithheld"/>, <c>U-org-seats</c> fix pass 1): nothing of the turn was
    /// posted. And so is a launch the conversation refused because its seat's billing class moved between admission and exec
    /// (<see cref="AgentTurnEnded.BillingMoved"/>, <c>U-billing-followups</c> fix pass 1): no process started. And so is a turn whose model the
    /// vendor refused before any work (<see cref="AgentTurnEnded.ModelRefused"/>, <c>U-turn-bounds</c>, D17): read as the usage limit is, by the
    /// manifest's own pattern over the stream's error event, with nothing of the turn shown before it.</item>
    /// <item><b>No usage otherwise</b> — unknown, and <see cref="AiAttemptStore.End"/> charges the
    /// reservation, as before: a turn that showed work, or whose stream said nothing recognisable, may
    /// have been billed for requests nothing measured, and unknown is never zero. That includes a turn
    /// that ended with the not-started exit code or outcome but neither marker — a cancelled turn ends
    /// -1 too, after its request may have gone — so the zero reads the markers and nothing else.</item>
    /// </list>
    /// </summary>
    TurnPrice Charge(AgentTurnEnded ended, string? role) =>
        ended.Usage is null
        && (ended.Limit is { BeforeAnyWork: true } || ended.KeyWithheld is not null || ended.KeyNotHeld is not null
            || ended.GateRefused is { BeforeAnyWork: true } || ended.FirstRequestWithheld is not null
            || ended.BillingMoved is not null || ended.ModelRefused is { BeforeAnyWork: true })
            ? new TurnPrice(0m, Currency(), null)
            : CostCatalog.Price(ended.Usage, RuntimeOf(role), owner: Owner(), requestedModel: ModelOf(role));

    /// <summary>
    /// THE VENDOR'S WARNINGS, WHERE THE OWNER AND THE ENGINEER LOOK (<c>U-cli-code-mode</c>): each one to the engineering log, and one
    /// activity line — the app's sentence for a seat whose tools could not run where there is one, else the warning itself. A log that
    /// cannot be written costs the turn nothing: the conversation already showed the words.
    /// </summary>
    void Warned(AgentTurnEnded ended, string? role)
    {
        var warnings = ended.VendorWarnings ?? [];
        if (warnings.Count == 0 && ended.ToolsUnavailable is null) return;
        try
        {
            var log = new LogStore(_db);
            foreach (var warning in warnings)
                log.Engineering("AgentRuntime", "vendor_warning", "warn",
                    metadataJson: System.Text.Json.JsonSerializer.Serialize(new { role, runtime = RuntimeOf(role), message = warning }));
            var who = role is { Length: > 0 } r ? CouncilRoles.Title(r) + ": " : "";
            if (ended.ToolsUnavailable is { } dead) log.Activity(who + dead, "warn");
            else foreach (var warning in warnings) log.Activity($"{who}the AI's program warned: {warning}", "warn");
        }
        catch (Exception) { /* a record, not a gate */ }
    }

    /// <summary>The currency a zero is written in: the price list's, or none where it cannot be read.</summary>
    static string Currency()
    {
        try { return CostCatalog.Read().Costs?.Currency ?? ""; }
        catch (Exception) { return ""; }
    }

    /// <summary>
    /// WHAT THE APP COULD SEE OF THE TURN, from the stream it kept — and, for a turn the vendor refused,
    /// how it ended and the vendor's own words, on both cost branches; for a turn the app withheld the
    /// key from, its own sentence naming both origins; for a turn it held no key for, its own sentence
    /// saying so.
    /// </summary>
    static TurnContext ContextOf(AgentTurnEnded ended, int? promptChars, PacketBytes? packet) =>
        TurnContext.Read(ended.Raw, promptChars, ended.Usage,
            ended.Outcome ?? (ended.Limit is not null ? VendorLimit.Ended
                : ended.ModelRefused is not null ? ModelRefusal.Ended
                : ended.TimedOut is not null ? AgentTurnEnded.EndedTimedOut : null))
        with
        {
            Refused = ended.Limit?.Message ?? ended.KeyWithheld ?? ended.KeyNotHeld ?? ended.GateRefused?.Refusal.Words
                ?? ended.FirstRequestWithheld ?? ended.BillingMoved ?? ended.ToolsUnavailable ?? ended.ModelRefused?.Message ?? ended.TimedOut,
            GateKind = ended.GateRefused?.Refusal.Kind.ToString(),
            CanonVersion = ended.Canon?.Version,
            CanonSha256 = ended.Canon?.Sha256,
            CanonAppOwn = ended.Canon?.AppOwn,
            CanonOverride = ended.Canon?.OverrideBeside,
            ObjectivesVersion = RoleObjectives.Version,
            PromptIn = ended.PromptIn,
            Session = ended.Session?.State,
            SessionWhy = ended.Session?.Why,
            Packet = packet,
            UsageUnreported = ended.UsageUnreported
        };

    /// <summary>
    /// COMMITS THE HELD CLOSE, inside whatever transaction is open on this thread. Returns whether
    /// there was one.
    ///
    /// The mission loop calls this as the first step of the turn's committed transition, so
    /// <c>ai_attempt.state</c> moving to ENDED and the artifacts that turn produced land together.
    /// Called with nothing held it does nothing, which is the right answer for a turn that was
    /// never metered at all.
    /// </summary>
    /// <param name="role">
    /// WHOSE TRANSITION THIS IS. Only that role's held close is written: another role's turn may be
    /// in flight, or ended and waiting for its own commit, and writing it here would put its close
    /// inside this role's transaction. A caller that names none is the chair's, which is what a
    /// launch with no role has always meant.
    /// </param>
    public bool CommitStaged(string? role = null)
    {
        Action? write;
        lock (_gate)
        {
            if (!_staged.Remove(Key(role), out var staged)) return false;
            write = staged.Write;
        }
        if (write is null) return false;

        write();
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// OPENS THE DURABLE RECORD OF THE TURN ABOUT TO RUN, AND COMMITS ITS COST — before the process
    /// starts, which is the only moment at which committing it means anything.
    ///
    /// <paramref name="prompt"/> is hashed, never stored: it is the Situation the app wrote, and
    /// which prompt entered a model request is one of the things round 4 of <c>docs/COUNCIL.md</c>
    /// named as unrecoverable afterwards — while the prompt itself carries the owner's own words and
    /// belongs in no table.
    ///
    /// <b>IT IS ALSO THE ADMISSION GATE.</b> The ceiling is compared inside the transaction that
    /// writes the reservation (<see cref="AiAttemptStore.Begin"/>), so two launches cannot both take
    /// the last turn of the day by both reading the total before either commits. The loop's own look
    /// at <see cref="Today"/> stays where it is as a cheap first filter; this is the gate.
    ///
    /// Returns the admission: an id when the row went in, a refusal when some ceiling had no room,
    /// and a refusal on <see cref="AiAdmission.Ledger"/> when the row could not be written at all
    /// (<c>U-admission-fail-closed</c>). That last one used to be an admission — "the turn still
    /// runs" — and it was spend no ceiling saw: a database that would not take the row started a
    /// paid process the day's cap never counted. A cap is a cap and unknown is never zero, so a
    /// launch nobody could reserve is not started, consumes no wake, and is tried again at the next
    /// look, as the decision port's call already was (<c>TypeSafeWire</c>).
    /// </summary>
    /// <param name="consuming">
    /// The <c>mission_event</c> ids this launch is answering, marked consumed in the same commit as
    /// the row below. One transaction rather than two: a kill in between would hand the same wake to
    /// the next launch and charge the owner for both.
    /// </param>
    /// <param name="heldForTheLoop">
    /// Whether the CLOSE of this launch waits for the mission loop's committed transition. True for
    /// the loop's own turns, whose end belongs in the same <c>Database.Write</c> as what they
    /// published; false for the owner's typed turn, which has no such transition — and which must
    /// not be held in a slot the next mission turn writes to, because one of the two closes would
    /// then be lost.
    /// </param>
    /// <param name="packet">
    /// THE PACKET'S BYTES PER BLOCK (<c>U-org-packets-a</c>), as the Situation that rendered <paramref name="prompt"/> measured them,
    /// or null where the prompt is not one: carried to this launch's <c>context</c>, never converted to tokens.
    /// </param>
    public AiAdmission Begin(string prompt, IReadOnlyList<string>? consuming = null, string? role = null,
        bool heldForTheLoop = true, string? attemptId = null, PacketBytes? packet = null)
    {
        // NOTHING IS LAUNCHED WHILE A PROCESS OF AN ENDED TURN STILL RUNS. Before the row, before the
        // reservation, before the wakes: a refused launch writes nothing and consumes nothing.
        if (StillRunning() is { } held) return held;

        // A NAME THAT IS NOT AN ACTIVE POSITION IS REFUSED HERE, never keyed into the chair's slot.
        if (NotAnActivePosition(role) is { } refused) return refused;

        // THE SEAT THIS LAUNCH RUNS ON, RESOLVED ONCE (U-org-seats): one that cannot be read refuses it in words — no row, no
        // reservation, no wake — and is never half-filled from elsewhere.
        SeatSpec spec;
        try { spec = _seat(role); }
        catch (SeatRefusedException ex) { return new AiAdmission { Refusal = ex.Message, Kind = RefusalKind.HostOrLaunch }; }
        catch (Exception ex)
        {
            return new AiAdmission
            {
                Refusal = Labels.SeatUnreadable(Key(role), "seat", $"could not be read ({ex.Message})"),
                Kind = RefusalKind.HostOrLaunch
            };
        }

        // NOR FROM A SEAT WHOSE PROFILE IS NOT THE APP'S (U-seat-home), refused the same way: no row, no reservation, no wake.
        var seat = SeatOf(role);
        if (seat.Refused) return new AiAdmission { Refusal = seat.Refusal, Kind = RefusalKind.HostOrLaunch };

        // NOR ON A SEAT WEAKER THAN ITS CAPABILITIES NEED (U-thinking-seats-a; ORCHESTRATION § 2.3), with the seat just verified:
        // the activation gate, fail closed, refused the same way — no row, no reservation, no wake, its kind carried as data.
        if (Gate(role, seat.SeatClass) is { } gate) return new AiAdmission { Refusal = gate.Words, Kind = gate.Kind, Passing = gate.Passing };

        // THE RESERVATION, FOR THE CLASS THE VERIFIED SEAT BILLS (U-turn-reservation; R25 D13): a plan turn what its seat's measured turns
        // say it can plausibly cost, a key turn — and one nobody established the payer of — the whole turn bound. The same verdict's class
        // is the row's below, and the start re-reads it (AgentSession): a plan reservation never runs on a key.
        var reservation = ReservationOf(spec, BillingClasses.Of(seat.BillingClass), seat.SeatClass).Price;

        // THE UNITS THAT FUND THIS LAUNCH, read from the chart before the transaction and recorded with the row inside it
        // (U-org-envelopes). A chain nobody can read refuses the launch: admitted on the day's limit alone it would be spend
        // no unit's envelope sees. No row, no reservation, no wake.
        //
        // THE DAY'S CEILINGS ARE READ ONCE FOR THIS ADMISSION, here — the money cap and the plan's capacity — and both the envelopes
        // and the rule's own ceilings are sized from those values: read twice, a cap the owner lowers between the reads leaves every
        // envelope sized to the old, larger cap inside a rule enforcing the new one — a child envelope outside its parent's (BUDGET-001).
        var cap = Cap();
        var planCap = PlanCap(cap);
        IReadOnlyList<FundedUnit> funding, planFunding;
        try { (funding, planFunding) = FundingOf(role, cap, planCap); }
        catch (Exception ex)
        {
            return new AiAdmission { Refusal = Labels.FundingChainUnreadable(Key(role), ex.Message), Ceiling = AiAdmission.Chart };
        }

        // A CLOSE NOBODY COMMITTED BELONGS TO A TURN THAT IS OVER. It can only be here because the
        // transition that should have carried it never ran — a cancelled turn, a host with no
        // commit behind it — and writing it now is late rather than wrong. Leaving it would hold a
        // whole reservation against the day's ceiling for a turn that has already ended.
        //
        // THIS ROLE'S OWN, and no further. The other role may be mid-turn, or ended and waiting for
        // its own transition, and draining its close here would write it outside the transaction it
        // belongs in — which is the defect this slot was split to remove, reintroduced by the drain.
        try { CommitStaged(role); }
        catch (Exception) { /* the row stays LAUNCHED and the next restart loses it, which is safe */ }

        // THE ID THIS LAUNCH MINTED, AND ONLY THAT (U-mint-per-launch). Taken out of the minted list here, so no second
        // launch can carry it; an id this meter never minted, or already launched under, is refused in words — no row,
        // no reservation, no wake. No id at all is a launch that minted nothing ahead (the owner's chat): it mints its
        // own, here, and can take no one else's.
        //
        // ONE OPEN LAUNCH PER ROLE (U-mint-per-launch, review P1). The owner's chat and the loop share the role's
        // conversation, and the role's usage closes the role's open launch: a second launch admitted while the first ran
        // overwrote its entry, so the first one's usage closed the second one's row and the second's wakes were spent on a
        // turn the busy conversation never ran. Refused here, before any row, reservation or wake, and held in
        // `_launching` until the row is in, so two launches of one role cannot both pass this look.
        var key = Key(role);
        string id;
        lock (_gate)
        {
            if (_open.TryGetValue(key, out var running)) return AiAdmission.LaunchRefused(Labels.LaunchRoleOpen(running.Id));
            if (_launching.Contains(key)) return AiAdmission.LaunchRefused(Labels.LaunchRoleOpen(null));

            if (attemptId is null) id = NewId();
            // FOR THIS ROLE (review P2): an id minted for another role is that role's launch, not this one's — refused
            // here like an id never minted, and left in the list for the role it was minted for.
            else if (_minted.FindIndex(m => m.Id == attemptId && m.Role == key) is var at and >= 0)
            {
                id = attemptId;
                _minted.RemoveAt(at);
            }
            else return AiAdmission.LaunchRefused(Labels.LaunchIdNotMinted(attemptId));

            _launching.Add(key);
        }

        var attempt = new AiAttempt
        {
            Id = id,
            StartedAt = _now(),
            Runtime = spec.Runtime,
            RequestedModel = spec.Model,
            PricingBasis = reservation.Basis,
            ReservedCost = reservation.Cost ?? 0m,
            State = AiAttemptState.LAUNCHED,
            PolicyVersion = Versions.GrantPolicyVersion.ToString(CultureInfo.InvariantCulture),
            InputHash = HashOf(prompt),
            Role = role,
            // THE PROFILE THE SEAT WAS VERIFIED UNDER, above, before this row existed (U-seat-home). Written here and nowhere else.
            RuntimeProfile = seat.Profile,
            // AND THE NAMES OF THE TOOLS THAT PROFILE'S SURFACE OFFERED (U-chief-wake-once), from the same verdict: the hash, said in words.
            OfferedTools = LaunchEvidence.OfferedNames(seat.Offered?.Select(BrokerSeat.ToolName)),
            Funding = [.. funding.Select(u => u.UnitId)],
            // AND THE SEAT IT WAS VERIFIED ON (U-thinking-seats-a, rung 39), beside it and from the same verdict.
            SeatClass = seat.SeatClass,
            Assurance = seat.Assurance is { } assurance ? SeatClasses.Name(assurance) : null,
            // THE ALLOWANCE IT WAS RESERVED AT AND WHETHER ITS TURN IS HELD TO IT (U-org-seats, the rung), from the seat resolved above:
            // an overrun on an enforced row is then a query, not a guess.
            AllowIn = spec.Reserved.InputTokens,
            AllowOut = spec.Reserved.OutputTokens,
            TurnBound = SeatSpec.Name(spec.Bound),
            // AND WHO PAYS FOR IT (U-billing-classes, the rung), from the same verdict as its seat class: the app's reading of the seat's
            // sign-in, never an agent's word — and unknown, counted against both ceilings, where nobody established it.
            BillingClass = BillingClasses.Of(seat.BillingClass)
        };

        AiAdmission admission;
        try
        {
            admission = _attempts.Begin(attempt, consuming, RuleFor(role, reservation, funding, planFunding, cap, planCap, attempt.BillingClass));
            // NO ENTRY TO REPLACE: one open is refused above. A launch whose turn ended with no end seen here leaves by
            // Release or by its conversation's Detach, not by being overwritten.
            if (admission.Id is { } written)
                lock (_gate)
                {
                    _open[key] = (written, prompt.Length, heldForTheLoop, seat.SeatClass, packet, spec);
                    _live.Enter(written);
                }
        }
        // WHATEVER STOPPED THE ROW FROM GOING IN REFUSES THE LAUNCH. Never an admission: the row is
        // the reservation, and a turn with no reservation is spending the day's cap cannot see.
        catch (Exception ex) { return AiAdmission.LedgerRefused(ex.Message); }
        finally { lock (_gate) _launching.Remove(key); }

        Changed?.Invoke();
        return admission;
    }

    /// <summary>
    /// HOLDS EVERY LAUNCH ON <paramref name="survivors"/> until each has ended: what a turn's teardown could not end
    /// (<see cref="Record"/>), and what the restart's sweep could not (<c>U-cell-linux-b</c> fix pass 1).
    /// </summary>
    /// <param name="presence">
    /// The register the material pass asks (<see cref="AgentPresence"/>): given, the survivors count as an agent present — a window
    /// opened here and closed with the last of them, as a turn's survivors' is (<c>U-unjobbed-presence</c>) — so no inbox sighting is
    /// attested beside them: what a restart's leftover is, since it ran before this register existed and runs on after it.
    /// </param>
    public void Hold(IReadOnlyList<ProcessEntry> survivors, AgentPresence? presence = null)
    {
        if (survivors.Count == 0) return;
        var present = presence?.Enter();
        lock (_gate)
        {
            _survivors.AddRange(survivors);
            if (present is not null) _survivorPresence.Add(present);
        }
    }

    /// <summary>
    /// The refusal while any process an earlier teardown could not end is still that process and still
    /// running, or null. The ones that have ended are forgotten here, which is how the hold lifts.
    /// </summary>
    AiAdmission? StillRunning()
    {
        List<ProcessEntry> left;
        List<IDisposable> gone;
        lock (_gate)
        {
            if (_survivors.Count > 0) _survivors.RemoveAll(p => !ProcessContainment.StillRunning(p));
            left = [.. _survivors];
            // THEIR PRESENCE CLOSES WITH THE LAST OF THEM (U-unjobbed-presence), and only then.
            gone = left.Count == 0 ? [.. _survivorPresence] : [];
            if (left.Count == 0) _survivorPresence.Clear();
        }
        foreach (var presence in gone) presence.Dispose();
        return left.Count == 0 ? null : new AiAdmission { Refusal = TreeEnd.Held(left) };
    }

    /// <summary>
    /// THE CEILING THIS LAUNCH IS ADMITTED AGAINST, as the owner has it set at this instant. Every
    /// number is read through the functions the composition root handed over rather than captured,
    /// because the owner changes the limit and the split on the Safety page while the AI is working
    /// and the turn about to start is the one that has to obey.
    ///
    /// It carries no totals. Those are read inside the transaction, which is the whole of the fix.
    ///
    /// <para><paramref name="cap"/> is the ONE reading of the day's cap this admission made, the same one its envelopes in
    /// <paramref name="funding"/> were sized from; this method never reads the cap again.</para>
    ///
    /// <para><b>The chain replaces the role's share</b> (<c>U-org-envelopes</c>): <paramref name="funding"/> carries the units and
    /// their envelopes, and the store reads each unit's totals inside its transaction. The legacy split is still what a legacy
    /// division's envelope reads (<see cref="OrgEnvelopes"/>), so the legacy pair admits as before; a new position no longer
    /// gets half the day by default.</para>
    /// </summary>
    AiAdmissionRule RuleFor(string? role, TurnPrice reservation, IReadOnlyList<FundedUnit> funding,
        IReadOnlyList<FundedUnit> planFunding, decimal cap, decimal planCap, string billingClass)
    {
        var now = _now();
        var (from, to) = OwnerDay.Window(now);
        return new AiAdmissionRule
        {
            From = from,
            To = to,
            Role = role,
            BillingClass = BillingClasses.Of(billingClass),
            Cap = cap,
            PlanCap = planCap,
            RoleCap = cap,
            Funding = funding,
            PlanFunding = planFunding,
            Reservation = reservation.Cost ?? 0m,
            ResumesAt = OwnerDay.Midnight(now),
            // A SEAT OF THE SECURITY BOARD IS ADMITTED ON THE BOARD'S OWN SHARE (U-board-b2 item 2), read here for this admission.
            BoardShare = BoardSeats.IsBoardId(role) ? BoardShare() : null
        };
    }

    /// <summary>
    /// THE SECURITY BOARD'S SHARE OF THE DAY (<c>U-board-b2</c> item 2): the owner's latest press, else the founding share, as the board's
    /// own events record it (<see cref="BoardStore.BudgetShare"/>) — never a value a board act writes (CHANGE-001). A share nobody can
    /// read is none: zero, which admits no board turn.
    /// </summary>
    decimal BoardShare()
    {
        try { return new BoardStore(_db).BudgetShare() ?? 0m; }
        catch (Exception) { return 0m; }
    }

    /// <summary>
    /// THE RULE A LAUNCH BY <paramref name="role"/> WOULD BE ADMITTED AGAINST NOW — its reservation and funding chains resolved,
    /// no totals in it, for a launch billed to <paramref name="billingClass"/>. For a test that builds two rules before either is
    /// admitted. Throws where the chain cannot be read.
    /// </summary>
    internal AiAdmissionRule AdmissionRuleFor(string? role, string billingClass = BillingClasses.Unknown)
    {
        var cap = Cap();
        var planCap = PlanCap(cap);
        var (funding, planFunding) = FundingOf(role, cap, planCap);
        return RuleFor(role, ReservationFor(role, billingClass).Price, funding, planFunding, cap, planCap, billingClass);
    }

    /// <summary>
    /// THE FUNDING CHAIN OF A LAUNCH BY <paramref name="role"/>, TWICE: the position's own unit, then every unit above it to the root,
    /// read off the chart ONCE, and each unit's envelope sized from <paramref name="cap"/> (the money cap) and again from
    /// <paramref name="planCap"/> (the plan's capacity) — this admission's one reading of each — with the split as set at this instant,
    /// read once for both (<see cref="OrgEnvelopes.Resolve"/>). The envelopes nest in each class (<c>U-billing-classes</c>).
    /// A launch with NO role is the chair's, as its ledger row is, so its spend stays in the chair's units where the role-share
    /// rule always counted it — and it has no envelope to fit, because a launch nobody was named for was never held to a share
    /// (it keeps its rule, the day's). Throws where the chart cannot answer.
    /// </summary>
    (IReadOnlyList<FundedUnit> Money, IReadOnlyList<FundedUnit> Plan) FundingOf(string? role, decimal cap, decimal planCap)
    {
        // A SEAT OF THE SECURITY BOARD IS FUNDED BY NO UNIT OF THE CHART (U-board-b2): it is outside it, so no chain is read for it.
        if (BoardSeats.IsBoardId(role)) return ([], []);
        var line = new OrgStore(_db).FundingLine(Key(role));
        if (role is null)
        {
            IReadOnlyList<FundedUnit> none = [.. line.Select(u => new FundedUnit(u.Id, null))];
            return (none, none);
        }
        var shares = new Dictionary<string, decimal>(StringComparer.Ordinal);
        decimal Once(string r) => shares.TryGetValue(r, out var v) ? v : shares[r] = Share(r);
        return (OrgEnvelopes.Resolve(line, cap, Once), OrgEnvelopes.Resolve(line, planCap, Once));
    }

    IReadOnlyList<string>? FundingOrNone(string? role)
    {
        try { return [.. new OrgStore(_db).FundingLine(Key(role)).Select(u => u.Id)]; }
        catch (Exception) { return null; }
    }

    /// <summary>The owner's ceiling, or zero where the settings could not be read. Never a throw into a launch.</summary>
    decimal Cap()
    {
        try { return _cap(); }
        catch (Exception) { return 0m; }
    }

    /// <summary>
    /// The owner's plan-capacity ceiling, or zero where the settings could not be read — no plan turn on a guess. A meter handed no
    /// plan ceiling answers <paramref name="cap"/>, this admission's one reading of the money cap, and reads nothing twice.
    /// </summary>
    decimal PlanCap(decimal cap)
    {
        if (_planCap is null) return cap;
        try { return _planCap(); }
        catch (Exception) { return 0m; }
    }

    /// <summary>One role's fraction of the ceiling, or an equal share where the settings would not read.</summary>
    decimal Share(string role)
    {
        try { return _share(role); }
        catch (Exception) { return 1m / CouncilRoles.All.Length; }
    }

    /// <summary>
    /// THE ID ONE LAUNCH WILL USE, minted now so the turn's message can name it.
    ///
    /// The message has to carry the id — staged output is bound to its launch by the file name — and
    /// <see cref="Begin"/> hashes that message, so the id cannot be something that call hands back
    /// afterwards. Nothing is written here: a minted id that never reaches <see cref="Begin"/> is an
    /// id no row carries, and the relay's fence refuses a file naming one, which is the correct
    /// reading of "a turn the app could not record".
    ///
    /// <para><b>A FRESH ID ON EVERY CALL</b> (<c>U-mint-per-launch</c>), remembered as minted-not-launched for
    /// <paramref name="role"/>: two callers that mint before either launches hold two ids, and the caller hands its own
    /// back to <see cref="Begin"/> — or to <see cref="Forget"/> when its turn gives up.</para>
    /// </summary>
    public string Mint(string? role = null)
    {
        lock (_gate)
        {
            var id = NewId();
            _minted.Add((id, Key(role)));
            return id;
        }
    }

    /// <summary>
    /// A LAUNCH WHOSE TURN IS OVER WITH NO END THIS METER SAW, no longer open (<c>U-mint-per-launch</c>): its send threw
    /// before the conversation raised an end. Only while <paramref name="attemptId"/> is still the role's open launch —
    /// a turn whose end was recorded has already left, and another launch's entry is not this one's to drop. Its row
    /// stays LAUNCHED and leaves the live register, so a restart-shaped pass reconciles it; without this the role, which
    /// may hold one open launch, would be refused every launch until the app restarts.
    /// </summary>
    public void Release(string? role, string attemptId)
    {
        lock (_gate)
            if (_open.TryGetValue(Key(role), out var open) && open.Id == attemptId)
            {
                _open.Remove(Key(role));
                _live.Leave(attemptId);
            }
    }

    /// <summary>
    /// A MINTED ID ITS TURN WILL NOT LAUNCH UNDER, forgotten — so it outlives nothing and no later launch can carry it.
    /// An id already launched, or never minted here, is not in the list and this does nothing.
    /// </summary>
    public void Forget(string attemptId)
    {
        lock (_gate) _minted.RemoveAll(m => m.Id == attemptId);
    }

    /// <summary>44 characters: the minute it started, so a person can read the table, and a guid.</summary>
    string NewId() => IdMintedAt(_now());

    /// <summary>The prefix and the instant's spelling of every launch id this meter mints.</summary>
    const string IdPrefix = "turn-", IdInstant = "yyyyMMddHHmmssfff";

    /// <summary>
    /// A LAUNCH ID MINTED AT <paramref name="at"/>: the instant to the millisecond, UTC, so a person can read the table,
    /// and a guid. 44 characters.
    /// </summary>
    public static string IdMintedAt(DateTimeOffset at) =>
        $"{IdPrefix}{at.UtcDateTime.ToString(IdInstant, CultureInfo.InvariantCulture)}-{Guid.NewGuid():n}"[..44];

    /// <summary>
    /// THE INSTANT A LAUNCH ID WAS MINTED, read back from the id this meter wrote — or null for an id it did not mint.
    /// The loop mints a turn's id BEFORE it composes the turn's Situation (<c>MissionLoop.TurnAsync</c>), so this is an
    /// instant at or before everything that Situation was shown.
    /// </summary>
    public static DateTimeOffset? MintedAt(string attemptId) =>
        attemptId.StartsWith(IdPrefix, StringComparison.Ordinal)
        && attemptId.Length >= IdPrefix.Length + IdInstant.Length
        && DateTime.TryParseExact(attemptId.AsSpan(IdPrefix.Length, IdInstant.Length), IdInstant,
            CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? new DateTimeOffset(at, TimeSpan.Zero)
            : null;

    /// <summary>
    /// WHAT THE NEXT TURN OF <paramref name="role"/> WOULD COMMIT, for the class its seat bills now (<see cref="ClassOf"/>; the chair's launch
    /// nobody named is <c>unknown</c>): the rule in <see cref="ReservationFor"/>. A rate nobody can supply reserves nothing, and then the
    /// ceiling holds nothing back, which the card and the Situation both say rather than hide.
    /// </summary>
    public TurnPrice Reservation(string? role = null) =>
        ReservationFor(role, role is null ? BillingClasses.Unknown : ClassOf(role)).Price;

    /// <summary>
    /// WHAT THE NEXT TURN OF <paramref name="role"/> WOULD COMMIT IF BILLED TO <paramref name="billingClass"/>, and why that figure
    /// (<c>U-turn-reservation</c>; R25 D13): the seat as it resolves now, the history of the seat class it is declared on. Never a throw
    /// into a reading: a seat that cannot be read reserves an unknown, never zero.
    /// </summary>
    public TurnReservation ReservationFor(string? role, string billingClass)
    {
        // A LAUNCH NOBODY NAMED IS THE CHAIR'S: its history is the chair's seat class, read through its Operations role. With no class at
        // all it would read no measured turn and say what no launch is held to.
        try { return ReservationOf(_seat(role), billingClass, Declared(role ?? CouncilRoles.Operations)); }
        catch (Exception) { return TurnReservation.Unpriced("the reservation could not be priced"); }
    }

    /// <summary>
    /// WHAT ONE TURN OF <paramref name="role"/> WOULD RESERVE ON <paramref name="spec"/> instead of on the seat it has (<c>U-model-roster</c>): the same
    /// rule, asked before a default is picked, so the model picked is one admission will let through. Null where nobody can price it.
    /// </summary>
    public decimal? ReservationIf(string role, SeatSpec spec)
    {
        try { return ReservationOf(spec, ClassOf(role), Declared(role)).Price.Cost; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// THE SMALLEST WHOLE-DAY ENVELOPE OF <paramref name="role"/>'S FUNDING CHAIN, in every ceiling its seat is held to (<c>U-model-roster</c>): what
    /// one of its days may spend at most, whatever has been spent of it. Null where none binds or the chain cannot be read.
    /// </summary>
    public decimal? SmallestEnvelopeOf(string role)
    {
        try
        {
            var cap = Cap();
            var (money, plan) = FundingOf(role, cap, PlanCap(cap));
            return BillingClasses.CeilingsOf(ClassOf(role)).SelectMany(c => c == BillingClasses.Plan ? plan : money).Min(u => u.Envelope);
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// THE TURN A PLAN RESERVATION STARTS FROM BEFORE ANY TURN OF ITS SEAT IS MEASURED, AND NEVER GOES BELOW (<c>U-turn-reservation</c>;
    /// R25 D13): 200,000 input and 4,000 output tokens — the first measured gpt-6-luna chief turn (133,513 in, 1,290 out; the fleet's
    /// <c>records/M-org1-luna-turn.md</c>) rounded up — priced like the bound, its input at the dearer of the plain and cache-write rates.
    /// The floor is one such turn; a seat with no history reserves <see cref="PlanFactor"/> of them.
    /// </summary>
    public static readonly TurnAllowance TypicalTurn = new(200_000, 4_000);

    /// <summary>How many of a seat's latest measured turns a plan reservation reads (<see cref="AiAttemptStore.MeasuredTurns"/>).</summary>
    public const int PlanHistory = 20;

    /// <summary>Fewer measured turns than this is no history yet: the seat reserves <see cref="PlanFactor"/> typical turns.</summary>
    public const int PlanHistoryMinimum = 5;

    /// <summary>The multiple of the measured 99th percentile — and of the typical turn, with no history — a plan turn reserves.</summary>
    public const decimal PlanFactor = 2m;

    /// <summary>
    /// ONE SEAT'S RESERVATION FOR ONE BILLING CLASS (<c>U-turn-reservation</c>; R25 D13, decided by the orchestrator on the owner's behalf).
    ///
    /// <para><b>The bound</b> (<c>U-org-seats</c>): the seat's allowance where its turn is held to it, never below the shipped bound where it
    /// is not (<see cref="SeatSpec.Reserved"/>), priced at its own runtime and model by <see cref="CostCatalog.Reserve"/> — the input at the
    /// dearer of the plain and cache-write rates. A turn billed to an API KEY (real money) reserves exactly this, and so does a turn whose
    /// payer nobody established: it may be real money, so it is counted as real money. Unchanged.</para>
    ///
    /// <para><b>A PLAN TURN</b> (notional list-price dollars against the plan's capacity — no money moves) reserves what it can plausibly
    /// cost: <see cref="PlanFactor"/> × the 99th percentile of its seat class + runtime + model's last <see cref="PlanHistory"/> measured
    /// turns — their tokens priced at today's rate, so a changed price or the owner's own two numbers apply to the history too; with 20
    /// turns the 99th percentile is the dearest of them — never below one <see cref="TypicalTurn"/>, never above the bound. With fewer than
    /// <see cref="PlanHistoryMinimum"/> measured turns, <see cref="PlanFactor"/> typical turns. After the turn its measured cost is charged
    /// and the rest released, as for every turn; a turn that cost MORE is charged in full, so its units sit past their envelopes and refuse
    /// every launch until they are back inside (midnight, or a widened envelope) — a plan envelope is exceeded by at most the overrun of
    /// the turns already running in it, one per position. A plan turn nobody measured (LOST, or no usage reported) is charged this
    /// reservation, as every turn is: an estimate from measured turns, never zero.</para>
    /// </summary>
    TurnReservation ReservationOf(SeatSpec spec, string billingClass, string? seatClass)
    {
        TurnPrice bound;
        try { bound = CostCatalog.Reserve(spec.Reserved, spec.Runtime, owner: Owner(), requestedModel: spec.Model); }
        catch (Exception) { return TurnReservation.Unpriced("the reservation could not be priced"); }

        var billed = BillingClasses.Of(billingClass);
        if (billed != BillingClasses.Plan)
            return new TurnReservation(bound, ReservationRule.Bound,
                billed == BillingClasses.Key ? Labels.ReservationKeyBound : Labels.ReservationUnknownBound);
        // AN UNKNOWN BOUND STAYS UNKNOWN: nothing below may turn a price nobody could supply into a number.
        if (bound.Cost is not { } ceiling) return new TurnReservation(bound, ReservationRule.Bound, bound.Unpriced ?? "");

        try
        {
            var catalogue = CostCatalog.Read();
            var owner = Owner();
            if (CostCatalog.Reserve(TypicalTurn, spec.Runtime, catalogue, owner, spec.Model).Cost is not { } floor || floor <= 0m)
                return new TurnReservation(bound, ReservationRule.Bound, Labels.ReservationUnknownBound);

            var measured = _attempts.MeasuredTurns(seatClass, spec.Runtime, spec.Model, PlanHistory)
                .Select(a => CostCatalog.Price(new TurnUsage(a.InputTokens ?? 0, a.CachedInputTokens ?? 0, a.CacheWriteInputTokens ?? 0,
                    a.OutputTokens ?? 0, a.ReasoningOutputTokens ?? 0, null), spec.Runtime, catalogue, owner, spec.Model).Cost)
                .ToList();

            // NO HISTORY YET — or a measured turn today's prices cannot read, which is no history either: never a guess below it.
            if (measured.Count < PlanHistoryMinimum || measured.Any(c => c is null))
                return Capped(PlanFactor * floor, ReservationRule.Default, Labels.ReservationNoHistory(measured.Count(c => c is not null)));

            var p99 = Percentile(measured.Select(c => c!.Value), 0.99m);
            return PlanFactor * p99 >= floor
                ? Capped(PlanFactor * p99, ReservationRule.Measured, Labels.ReservationMeasured(measured.Count))
                : Capped(floor, ReservationRule.Floor, Labels.ReservationFloor(measured.Count));
        }
        // A HISTORY NOBODY CAN READ IS NOT A SMALL ONE: the bound, as a key turn reserves.
        catch (Exception) { return new TurnReservation(bound, ReservationRule.Bound, Labels.ReservationUnknownBound); }

        TurnReservation Capped(decimal estimate, ReservationRule rule, string why) =>
            estimate >= ceiling
                ? new TurnReservation(bound, ReservationRule.Bound, Labels.ReservationBoundIsLower)
                : new TurnReservation(bound with { Cost = estimate }, rule, why) { Bound = ceiling };
    }

    /// <summary>The nearest-rank <paramref name="p"/> percentile of a non-empty set: the value at rank ⌈p × n⌉ in ascending order.</summary>
    static decimal Percentile(IEnumerable<decimal> values, decimal p)
    {
        var sorted = values.Order().ToList();
        var rank = (int)Math.Ceiling(p * sorted.Count);
        return sorted[Math.Clamp(rank, 1, sorted.Count) - 1];
    }

    /// <summary>
    /// THE SEAT A ROLE'S OPEN LAUNCH WAS ADMITTED ON (<c>U-org-seats</c>), or null where none is open: what its conversation names as its
    /// model and its harness holds its turn to, so the launch runs on exactly what the row records and the reservation was priced at.
    /// </summary>
    public SeatSpec? OpenSeatFor(string? role)
    {
        lock (_gate) return _open.TryGetValue(Key(role), out var open) ? open.Spec : null;
    }

    /// <summary>The open launch's seat, else the seat as it resolves now, else null — never a throw into a reading or a bill.</summary>
    SeatSpec? SpecOf(string? role)
    {
        if (OpenSeatFor(role) is { } open) return open;
        try { return _seat(role); }
        catch (Exception) { return null; }
    }

    /// <summary>The model a role will be asked for: its seat's.</summary>
    string? ModelOf(string? role) => SpecOf(role)?.Model;

    /// <summary>The runtime a role's turn runs on: its seat's — both halves of a price's key from one seat, or neither.</summary>
    string? RuntimeOf(string? role) => SpecOf(role)?.Runtime;

    /// <summary>
    /// Completes this meter's open attempt, or writes a finished row where nothing opened one — the
    /// owner's own typed turn, which runs through no admission gate and therefore reserves nothing.
    /// A row a restart already declared LOST is left exactly as it is.
    /// </summary>
    void Close(string? id, int? promptChars, PacketBytes? packet, AgentTurnEnded ended, TurnPrice price, string? role)
    {
        // COMPONENT BY COMPONENT, FROM THE STREAM THE APP KEPT, and never from anything else. See
        // TurnContext: what the stream does not show is named rather than divided up.
        var context = Json.Write(ContextOf(ended, promptChars, packet));

        if (id is null)
        {
            var opened = new AiAttempt
            {
                Id = NewId(),
                StartedAt = ended.At - ended.Duration,
                Runtime = RuntimeOf(role),
                RequestedModel = ModelOf(role),
                PricingBasis = price.Basis,
                ReservedCost = 0m,
                PolicyVersion = Versions.GrantPolicyVersion.ToString(CultureInfo.InvariantCulture),
                Role = role,
                // ITS UNITS, where the chart can say: the bill counts in them as an admitted turn's does. A chart that cannot
                // answer records the bill without them — the turn has run, and the day's total still holds it.
                Funding = FundingOrNone(role)
            };
            // Ungated: nothing admitted this turn, so nothing may refuse it after the vendor has
            // already done the work. The row exists so the bill is recorded, not to decide anything —
            // A RECORD, NOT AN ADMISSION: the turn has already run, so this write fails no launch
            // closed, and Begin above is the only place a launch is admitted (U-admission-fail-closed).
            _attempts.Begin(opened);
            id = opened.Id;
        }

        _attempts.End(id, ended.ExitCode, ended.At,
            ended.Usage?.InputTokens, ended.Usage?.CachedInputTokens, ended.Usage?.CacheWriteInputTokens,
            ended.Usage?.OutputTokens, ended.Usage?.ReasoningOutputTokens,
            ended.Usage?.Model, price.Cost, price.Unpriced, context, price.Basis,
            // WHAT THE VENDOR SAID (U-chief-wake-once): its error events, then its warning items — bounded, credentials withheld.
            LaunchEvidence.VendorSaid([.. ended.VendorErrors ?? [], .. ended.VendorWarnings ?? []]));

        // CLOSED, SO NOT FLYING. After the write rather than before it: a close that threw leaves
        // the row LAUNCHED, and a row this process still claims is one nothing here will lose —
        // which is the conservative direction, and the next restart reconciles it anyway.
        _live.Leave(id);
    }

    /// <summary>
    /// Subscribes to a conversation's turns, AND MAKES THE OWNER'S OWN TURNS PASS THE SAME GATE the
    /// mission's do. Returns the unsubscribe, so a meter attached to a conversation that is replaced
    /// does not go on metering the old one — or admitting for it.
    ///
    /// <para><b>Why the owner's chat is admitted at all.</b> It was metered and never reserved:
    /// their typed question started the CLI with no row written first, so it could run beside a
    /// mission turn, take the last of the day's allowance, and be recorded only once the vendor had
    /// already been paid. Rule 3 of <c>docs/COUNCIL.md</c> is "every inference launch" — the owner's
    /// included, because the bill does not care who typed.</para>
    ///
    /// <para>It refuses rather than queues nothing: <see cref="AgentSession.Admit"/> keeps the words
    /// and says why, so a chat that goes quiet at the ceiling still answers the person typing.</para>
    /// </summary>
    /// <param name="role">
    /// The council role this conversation belongs to. The chair's IS the Chat page's, so the owner's
    /// turns are charged to Operations, which is where their agenda lives.
    /// </param>
    public IDisposable Attach(IAgentConversation conversation, string? role = null)
    {
        void OnEnded(AgentTurnEnded e) => Record(e, role);
        conversation.TurnEnded += OnEnded;

        // THE OWNER'S TURN IS NOT HELD FOR A TRANSITION IT IS NOT PART OF. It is admitted and
        // reserved exactly as the loop's is; it is closed the moment it ends, because nothing
        // publishes for it and no wake is waiting on it.
        //
        // MATCHED ON THE INTERFACE RATHER THAN ON AgentSession, which is the whole of what made this
        // safe once there were two implementations: a harness conversation that failed this type test
        // would be metered after the fact and never admitted, so a role on the app-owned harness could
        // take the last of the day's allowance and be recorded once the provider had already been paid.
        //
        // NO ID IS HANDED IN, SO THE OWNER'S TURN MINTS ITS OWN inside Begin (U-mint-per-launch): it can never take an id
        // the loop minted and already wrote into its prompt.
        if (conversation is IAdmittedConversation admitted)
            admitted.Admit = prompt => Begin(prompt, role: role, heldForTheLoop: false);

        // THE SEAT THIS ROLE LAUNCHES FROM, verified inside every admission of it — the loop's and the owner's alike.
        if (conversation is ISeatLaunch launches) lock (_gate) _seats[Key(role)] = launches;

        // THE SEAT ITS OPEN LAUNCH WAS ADMITTED ON (U-org-seats), read by a harness turn for its bound and its model.
        if (conversation is ISeatedConversation seated) seated.AdmittedSeat = () => OpenSeatFor(role);

        return new Detach(() =>
        {
            conversation.TurnEnded -= OnEnded;
            // NO END OF THIS CONVERSATION WILL BE RECORDED NOW, so its role's open launch is not open any more
            // (U-mint-per-launch): one role, one conversation, one open launch — left here, the role would be refused
            // every launch until the app restarts. The row stays LAUNCHED for the restart-shaped pass, as Release.
            lock (_gate)
                if (_open.Remove(Key(role), out var open)) _live.Leave(open.Id);
            // CLEARED, AND THEREFORE REFUSING: a detached conversation's next typed turn has no meter to
            // reserve it, and a null Admit is a refusal (U-admission-fail-closed), never a pass.
            if (conversation is IAdmittedConversation a) a.Admit = null;
            if (conversation is ISeatedConversation sc) sc.AdmittedSeat = null;
            if (conversation is ISeatLaunch l)
                lock (_gate)
                    if (_seats.TryGetValue(Key(role), out var held) && ReferenceEquals(held, l)) _seats.Remove(Key(role));
        });
    }

    /// <summary>
    /// THE ACTIVATION GATE AT ADMISSION (<c>U-thinking-seats-a</c>): <see cref="PositionActivation.Decide"/> with the seat just verified
    /// (<paramref name="verifiedClass"/>, null where the conversation declared none) and facts this meter reads itself — the chart's
    /// standing, the proven-cell record, the active positions beyond the legacy pair, its own open set — and the declared class from
    /// the app. Anything that cannot be read refuses, as the chart that cannot be read already does.
    /// </summary>
    TurnRefusal? Gate(string? role, string? verifiedClass)
    {
        var id = Key(role);
        SeatFacts facts;
        PositionStanding? standing;
        try
        {
            var chart = new OrgStore(_db);
            standing = chart.Standing(id);
            facts = new SeatFacts
            {
                Standing = standing,
                DeclaredClass = Declared(id),
                ProvenCell = new CellProofStore(_db).HoldsProof(),
                ActiveBeyondLegacy = chart.ActivePositionsBeyondLegacy(),
                OpenUnconfined = OpenUnconfined(id),
                // A BOARD SEAT'S OWN FACTS (U-board-b2 item 1): its recorded class and its state now, and whether this launch runs on a
                // test host's puppet — the seat's runtime as resolved for this admission, never a file's word.
                Board = BoardSeats.IsBoardId(id) ? new BoardStore(_db).Seat(id) : null,
                Puppet = PuppetRuntime(role)
            };
        }
        catch (Exception ex)
        {
            return new TurnRefusal(RefusalKind.HostOrLaunch,
                $"TradeAgent could not read what the activation gate needs for '{id}' ({ex.Message}), so nothing was started. Its "
                + "wakes are kept.");
        }

        // A POSITION BEYOND THE LEGACY PAIR LAUNCHES ONLY FROM A SEAT THIS METER VERIFIED: a conversation that declared none is not
        // one whose boundary anybody established.
        if (verifiedClass is null && (standing is { IsLegacy: false } || BoardSeats.IsBoardId(id)))
            return new TurnRefusal(RefusalKind.HostOrLaunch,
                $"'{id}' has no seat this meter verified, so nothing is started for it. Its wakes are kept.");

        return PositionActivation.Decide(id, standing, facts, verifiedClass);
    }

    /// <summary>
    /// Whether <paramref name="role"/>'s seat runs on a PUPPET — the reserved puppet runtime, in a test host, which runs no model
    /// (<see cref="PuppetSeats"/>). False wherever the seat cannot be read, and always false in the product.
    /// </summary>
    bool PuppetRuntime(string? role)
    {
        try { return PuppetSeats.TestHost && _seat(role).Runtime == RuntimeManifest.PuppetId; }
        catch (Exception) { return false; }
    }

    /// <summary>The DECLARED class of the seat <paramref name="role"/> would launch on, as the app answers it; null for none or a throw.</summary>
    string? Declared(string role)
    {
        try { return _declaredSeat?.Invoke(role); }
        catch (Exception) { return null; }
    }

    readonly Func<string, string?>? _declaredSeat;

    /// <summary>
    /// THE POSITIONS WITH AN OPEN LAUNCH ON AN UNCONFINED SEAT, other than <paramref name="except"/> — the no-unconfined-neighbour
    /// half the meter alone can answer (ORCHESTRATION § 2.3). A launch whose seat was not declared counts as unconfined: the rule
    /// is never passed on a guess.
    /// </summary>
    public IReadOnlyList<string> OpenUnconfined(string? except = null)
    {
        lock (_gate)
            return [.. _open.Where(o => o.Key != Key(except)
                                        && (SeatClasses.AssuranceOf(o.Value.SeatClass) ?? SeatAssurance.Unconfined) == SeatAssurance.Unconfined)
                            .Select(o => o.Key).Order(StringComparer.Ordinal)];
    }

    /// <summary>The seat each attached role launches from, by role.</summary>
    readonly Dictionary<string, ISeatLaunch> _seats = new(StringComparer.Ordinal);

    /// <summary>The verdict on the seat <paramref name="role"/> would launch from now, or none for a role with no seat attached.</summary>
    SeatVerdict SeatOf(string? role)
    {
        ISeatLaunch? seat;
        lock (_gate) _seats.TryGetValue(Key(role), out seat);
        if (seat is null) return SeatVerdict.None;
        try { return seat.CheckSeat(); }
        catch (Exception ex) { return SeatVerdict.Refuse(ErrorCode.AI_SEAT_REFUSED, $"TradeAgent could not check the AI's own settings: {ex.Message}"); }
    }

    sealed class Detach(Action off) : IDisposable
    {
        public void Dispose() => off();
    }

    /// <summary>
    /// Today's bill, the cap it is measured against, and the local midnight a capped loop restarts
    /// at. Read on every card repaint, so it does its own day-rollover check rather than relying on
    /// anything having run at midnight.
    /// <para><b>BOTH CEILINGS</b> (<c>U-billing-classes</c>): the money cap's reading, with the plan's capacity's as its
    /// <see cref="AiSpendToday.PlanReading"/> — what the card and the Safety page show, each figure in its own words.</para>
    /// </summary>
    public AiSpendToday Today => TodayIn(BillingClasses.Unknown);

    /// <summary>
    /// EVERY TURN OF THE AI'S SINCE MIDNIGHT, WHICHEVER CLASS PAID FOR IT (<c>U-billing-followups</c> item 3): plan, key and unknown, the
    /// finished ones, as <see cref="AiAttemptTotals.Turns"/> counts them — never the app's own principals. <see cref="Today"/> is the money
    /// cap's reading, whose turns are the key and unknown rows only, so a day of plan turns read there as none. Zero where the ledger
    /// cannot be read, as every reading here answers.
    /// </summary>
    public int TurnsToday => ReadTotals(_now()).Turns;

    /// <summary>
    /// TODAY AGAINST ONE CLASS'S CEILING (<c>U-billing-classes</c>): <c>key</c> the money cap over the day's key and unknown rows,
    /// <c>plan</c> the plan's capacity over its plan and unknown rows, <c>unknown</c> both — the money reading carrying the plan's.
    /// </summary>
    public AiSpendToday TodayIn(string billingClass) => Reading(null, billingClass);

    /// <summary>
    /// THE SAME READING, NARROWED TO ONE POSITION: what its BINDING UNIT spent and committed today, and that unit's envelope
    /// (<c>U-org-wakes</c>, ORCHESTRATION § 2.4; <c>docs/COUNCIL.md</c>, "Budgets are reserved, not checked"). The whole-day
    /// figures stay on it — a position is bounded by its funding chain and the owner's ceiling, and the loop admits a turn
    /// only when both have room.
    ///
    /// <para><b>The envelopes admission enforces, read the way it reads them.</b> The chain is resolved from ONE reading of
    /// the day's cap, as <see cref="Begin"/> resolves it, and each unit's spend is read off the funding chains recorded with
    /// the rows (<see cref="AiAttemptStore.UnitTotalsBetween"/>). The binding unit is the one with the least room left: the
    /// reservation fits it exactly when it fits every unit of the chain, so this reading admits exactly what the gate admits
    /// — a widened envelope buys the turn its gate would take, and an exhausted subtree is never chosen over a funded
    /// sibling. The legacy pair, with no envelope set, read their division's — the Safety page's split of the day, as before.
    /// A chain nobody can read admits nothing here, as the gate admits nothing.</para>
    /// <para><b>AGAINST THE CEILING OF THE CLASS THE ROLE'S SEAT BILLS NOW</b> (<c>U-billing-classes</c>, fix passes 1 and 2): never from
    /// what only an admission can teach — a plan seat held to the money cap from the loop's first look (or a key seat to the plan's) is
    /// never picked, so a class learned that way is never learned again. See <see cref="ClassOf"/>.</para>
    /// </summary>
    public AiSpendToday TodayFor(string role) => Reading(role, ClassOf(role));

    /// <summary>
    /// EACH UNIT OF <paramref name="role"/>'S FUNDING CHAIN, its envelope and TODAY'S spent and reserved, PER CEILING (<c>U-org-verbs-a</c>,
    /// <c>org-show</c>; <c>U-billing-classes</c>): one reading for each ceiling the class <paramref name="role"/>'s seat bills now holds it
    /// to (<see cref="ClassOf"/>, <see cref="BillingClasses.CeilingsOf"/>) — <c>key</c> the money cap's envelopes over the key and unknown
    /// rows, <c>plan</c> the plan capacity's over the plan and unknown rows, an unknown class both — so a plan-capacity row is never
    /// folded into a money figure. The chain is resolved from one reading of each ceiling as <see cref="Begin"/> resolves it, and each
    /// unit's totals are read off the funding chains recorded with the rows (<see cref="AiAttemptStore.UnitTotalsBetween"/>) — the
    /// figures the gate compares, never a second computation — its spend split into the priced part and the reservations charged
    /// because nothing was measured (<see cref="DayOf"/>), which add up to the gate's figure. Nearest unit first within each ceiling.
    /// Null where the chain or a total cannot be read: unknown, never zero.
    /// </summary>
    public IReadOnlyList<UnitDay>? EnvelopesFor(string role)
    {
        try
        {
            var (from, to) = OwnerDay.Window(_now());
            var cap = Cap();
            var (money, plan) = FundingOf(role, cap, PlanCap(cap));
            return [.. BillingClasses.CeilingsOf(ClassOf(role)).SelectMany(ceiling =>
                (ceiling == BillingClasses.Plan ? plan : money).Select(u =>
                    DayOf(u, ceiling, _attempts.UnitTotalsBetween(from, to, u.UnitId, ceiling))))];
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// EACH UNIT OF <paramref name="role"/>'S FUNDING CHAIN IN ONE NAMED <paramref name="ceiling"/> — <c>key</c> (the money cap's) or
    /// <c>plan</c> (the plan capacity's) — whatever class the role's own seat bills (<c>U-org-verbs-e</c> item 7): resolved and totalled
    /// exactly as <see cref="EnvelopesFor"/> resolves each ceiling, from one reading of the caps and the split. For a reading ABOUT
    /// another seat's spending — a charter sizing a legacy sibling's share in the ceiling the charter draws on — never for admitting a
    /// launch. Null for any other ceiling, or where the chain or a total cannot be read: unknown, never zero.
    /// </summary>
    public IReadOnlyList<UnitDay>? EnvelopesIn(string role, string ceiling)
    {
        if (ceiling is not (BillingClasses.Key or BillingClasses.Plan)) return null;
        try
        {
            var (from, to) = OwnerDay.Window(_now());
            var cap = Cap();
            var (money, plan) = FundingOf(role, cap, PlanCap(cap));
            return [.. (ceiling == BillingClasses.Plan ? plan : money).Select(u =>
                DayOf(u, ceiling, _attempts.UnitTotalsBetween(from, to, u.UnitId, ceiling)))];
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// ONE UNIT'S DAY IN ONE CEILING, MEASUREMENT AND CHARGE APART (<c>U-verbs-a-followups</c>; BUDGET-001): the priced spend is the day's
    /// spend less what was charged a reservation because nothing measured it, and that charge and its turns are carried beside it —
    /// so no reader shows a LOST or no-usage turn's reservation as priced spend.
    /// </summary>
    static UnitDay DayOf(FundedUnit unit, string ceiling, AiAttemptTotals day) =>
        new(unit.UnitId, ceiling, unit.Envelope, day.Spent - day.UnreportedCharge, day.Reserved, day.Unpriced, day.Unreported,
            day.UnreportedCharge);

    /// <summary>
    /// THE CLASS <paramref name="role"/>'S READING IS ABOUT (<c>U-billing-classes</c>, fix passes 1 and 2), never from an admission: a role
    /// the app declares on its harness is <c>key</c> — code, the harness's own verdict; otherwise the class the app's latest reading of the
    /// seat home's sign-in found (<see cref="_signIn"/>) — the sign-in the seat holds now, read on the app's cadence whether or not the role
    /// was ever picked; and only before any such reading (the app's first seconds) the class the ledger recorded on the role's last
    /// admitted launch on the seat class it is declared on now (<see cref="AiAttemptStore.LastBillingClass"/>), which the first reading
    /// replaces. <c>unknown</c> — both ceilings, the gate's own answer for a seat nobody has read — where the sign-in text matched neither
    /// pattern, or with no reading the role has no such row, its row was <c>unknown</c>, or the ledger cannot be read. The gate in <see cref="Begin"/> still decides from the
    /// verdict it reads at admission; this is the reading the loop and the screens look at before it.
    /// </summary>
    public string ClassOf(string role)
    {
        var declared = Declared(role);
        if (declared == SeatClasses.Harness) return BillingClasses.Key;
        // THE SIGN-IN THE SEAT HOLDS NOW, FIRST (fix pass 2): a ledger row says who paid for a launch already taken, and the owner may
        // have signed the seat in another way since — from ChatGPT to a pasted key or back — so a row read first held a key seat to
        // the plan's capacity (or a plan seat to the money cap) and the role, never picked, never wrote the row that would correct it.
        // And a home with no row at all needs no admission to learn its class: the app's reading arrives on its own cadence.
        if (SignedInClass() is { } now) return now;
        try { return BillingClasses.Of(_attempts.LastBillingClass(Key(role), declared)); }
        catch (Exception) { return BillingClasses.Unknown; }
    }

    /// <summary>The app's latest reading of the seat home's sign-in class (<see cref="_signIn"/>), or null for none or a throw.</summary>
    string? SignedInClass()
    {
        try { return _signIn?.Invoke() is { } read ? BillingClasses.Of(read) : null; }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// ONE READING FOR <paramref name="billingClass"/>, each ceiling read once: a single ceiling's for <c>plan</c> or <c>key</c>, and for
    /// <c>unknown</c> the money cap's carrying the plan's as <see cref="AiSpendToday.PlanReading"/>.
    /// </summary>
    AiSpendToday Reading(string? role, string billingClass)
    {
        var cap = Cap();
        var planCap = PlanCap(cap);
        // THE NEXT TURN'S RESERVATION FOR THE CLASS THIS READING IS ABOUT (U-turn-reservation): the reading admits what the gate would, and a
        // POSITION nobody established the payer of reserves the whole bound in each ceiling. THE DAY'S OWN READING names no position and
        // no payer: it is about both ceilings, not one launch, so its plan half reads what a plan turn sets aside. Held to the bound it
        // would say no turn fits a plan limit that one does.
        var billed = BillingClasses.Of(billingClass);
        var next = ReservationFor(role, billed).Price.Cost ?? 0m;
        return billed switch
        {
            BillingClasses.Plan => Reading(role, BillingClasses.Plan, cap, planCap, next),
            BillingClasses.Key => Reading(role, BillingClasses.Key, cap, planCap, next),
            _ => Reading(role, BillingClasses.Key, cap, planCap, next) with
            {
                PlanReading = Reading(role, BillingClasses.Plan, cap, planCap, role is null ? ReservationFor(null, BillingClasses.Plan).Price.Cost ?? 0m : next)
            }
        };
    }

    AiSpendToday Reading(string? role, string ceiling, decimal moneyCap, decimal planCap, decimal nextTurn)
    {
        {
            var now = _now();
            var totals = ReadTotals(now, null, ceiling);
            var catalogue = CostCatalog.Read();

            // ASKED OF THE PRICE LIST, not inferred from the day's history — which on the first turn
            // of the day is empty and would make an unpriceable installation look priced.
            //
            // A turn that HAS priced today settles it the other way: a runtime whose stream names its
            // own model prices without an entry in RuntimeModels, and the probe below cannot know
            // that in advance because it has no model to offer.
            var probe = CostCatalog.Price(Probe, RuntimeOf(role), catalogue, Owner(), ModelOf(role));
            var canPrice = probe.Cost is not null || (totals.Turns > 0 && totals.Unpriced < totals.Turns);

            // The role's own rows, and its slice of the ceiling. Read separately from the day's
            // totals rather than derived from them: the two are different queries over the same
            // ledger, and a share worked out by subtracting one role from the day would be wrong the
            // moment a third role exists.
            var cap = ceiling == BillingClasses.Plan ? planCap : moneyCap;
            var (mine, share) = role is null ? (totals, cap) : Binding(role, now, moneyCap, planCap, ceiling);

            return new AiSpendToday
            {
                Metered = true,
                Role = role,
                Class = ceiling,
                RoleSpent = mine.Spent,
                RoleReserved = mine.Reserved,
                RoleTurns = mine.Turns,
                RoleCap = share,
                Spent = totals.Spent,
                Reserved = totals.Reserved,
                NextTurnReservation = nextTurn,
                Cap = cap,
                Model = ModelOf(role),
                Currency = catalogue.Costs?.Currency ?? "",
                Turns = totals.Turns,
                UnpricedTurns = totals.Unpriced,
                UnreportedTurns = totals.Unreported,
                EstimatedTurns = totals.Estimated,
                // The label describes how THIS INSTALLATION is being priced, so it is the probe's
                // answer first — true before the day's first turn, which is the moment the card is
                // most likely to be read — and the day's own history second, for the runtime whose
                // stream names its model and whose probe therefore cannot know in advance.
                Estimated = probe.Estimated ?? (totals.Estimated > 0 ? Labels.PricedAtHighestListPrice : null),
                PricedByOwner = probe.ByOwner,
                CanPrice = canPrice,
                WhyNoPrice = canPrice ? null : probe.Unpriced,
                ResumesAt = OwnerDay.Midnight(now)
            };
        }
    }

    /// <summary>
    /// THE UNIT OF <paramref name="role"/>'S FUNDING CHAIN WITH THE LEAST ROOM, as its day's totals and its envelope: the chain
    /// resolved from <paramref name="cap"/>, this reading's one value of the day's cap. A unit with no envelope of its own binds
    /// nothing — its spend is inside the units above it. A chain or a total that cannot be read answers an envelope of nothing,
    /// so the reading admits no turn the gate would refuse for the same unreadable chart.
    /// </summary>
    (AiAttemptTotals Totals, decimal Envelope) Binding(string role, DateTimeOffset now, decimal cap, decimal planCap, string ceiling)
    {
        var none = new AiAttemptTotals(0m, 0m, 0, 0, 0, 0);
        try
        {
            var (from, to) = OwnerDay.Window(now);
            // A SEAT OF THE SECURITY BOARD READS THE BOARD'S OWN BUDGET (U-board-b2 item 2): every board seat's rows of every billing class
            // (one budget, the fix pass's P1-1), against its share — the same rows the gate reads, whichever ceiling this reading is for.
            if (BoardSeats.IsBoardId(role))
                return (_attempts.BoardTotalsBetween(from, to), BoardShare() * planCap);
            (AiAttemptTotals Totals, decimal Envelope)? binding = null;
            var (money, plan) = FundingOf(role, cap, planCap);
            // THE ENVELOPES OF THIS CEILING, over this ceiling's rows (U-billing-classes), as the gate reads them.
            foreach (var unit in ceiling == BillingClasses.Plan ? plan : money)
            {
                if (unit.Envelope is not { } envelope) continue;
                var funded = _attempts.UnitTotalsBetween(from, to, unit.UnitId, ceiling);
                var room = envelope - funded.Spent - funded.Reserved;
                if (binding is not { } b || room < b.Envelope - b.Totals.Spent - b.Totals.Reserved) binding = (funded, envelope);
            }
            return binding ?? (none, 0m);
        }
        catch (Exception) { return (none, 0m); }
    }

    // ---- the day, summed over the launch ledger ---------------------------------------------------
    //
    // The two kv counters this replaces were written when a turn FINISHED, which made a killed turn
    // free: the vendor had been asked to do the work and had billed for it, and the day's total
    // never moved. Summing rows that were written BEFORE the launch is what makes the ceiling a cap
    // rather than a report — and it needs no day-string, because a row carries the instant it
    // started and the window below is the owner's own local day.

    /// <summary>
    /// Today's rows, or zeroes when none of them can be read. A read that throws answers zero rather
    /// than throwing into a card repaint, and a zero here is visibly the same as a day with no turns
    /// — which is why the card keys its wording on <see cref="AiSpendToday.CanPrice"/> instead.
    /// </summary>
    AiAttemptTotals ReadTotals(DateTimeOffset now, string? role = null, string? ceiling = null)
    {
        try
        {
            var (from, to) = OwnerDay.Window(now);
            return _attempts.TotalsBetween(from, to, role, ceiling);
        }
        catch (Exception) { return new AiAttemptTotals(0m, 0m, 0, 0, 0, 0); }
    }

    /// <summary>
    /// SHA-256 of the prompt, lower-case hex. The prompt itself is never written down: it carries
    /// the owner's own words, and what the record needs is the ability to say afterwards that THIS
    /// text was the one that entered the model request.
    /// </summary>
    static string HashOf(string text) => Sha256Hex.Of(text);

    /// <summary>The open attempt's prompt length, read WITHOUT closing it — the row is closed later.</summary>
    int? PromptCharsOfOpenAttempt(string? role)
    {
        lock (_gate) return _open.TryGetValue(Key(role), out var held) ? held.PromptChars : null;
    }

    /// <summary>The open attempt's packet bytes per block, read WITHOUT closing it (<c>U-org-packets-a</c>).</summary>
    PacketBytes? PacketOfOpenAttempt(string? role)
    {
        lock (_gate) return _open.TryGetValue(Key(role), out var held) ? held.Packet : null;
    }

    /// <summary>
    /// WHICH OPEN ATTEMPT A TURN BELONGS TO: the position's EXACT id (<c>U-org-principals</c>). A launch with no role
    /// named is the chair's, for the same reason a ledger row with no role is: the single agent the council replaced
    /// was Operations, and a turn attributed to nobody is a bill nobody can allocate. A NAME is never folded into the
    /// chair — <see cref="Begin"/> refuses one that is not an active position, so no slot is ever opened under it.
    /// </summary>
    static string Key(string? role) => role ?? CouncilRoles.Default;

    /// <summary>
    /// THE REFUSAL OF A LAUNCH UNDER A NAME THAT IS NOT AN ACTIVE POSITION, or null. An app principal is code and never
    /// a position; an unknown, dormant or ended one is refused in words rather than charged to the chair — a refusal about
    /// the position. A chart that could not be read refuses too, as a refusal about the HOST (review of
    /// <c>U-thinking-seats-a</c>, item 4): a read failure says nothing about the position, and its wakes are kept under
    /// backoff. Nothing is written and nothing is consumed.
    /// </summary>
    AiAdmission? NotAnActivePosition(string? role)
    {
        if (role is null) return null;

        // A SEAT OF THE SECURITY BOARD IS ADMITTED ONLY WHILE ITS STATE NOW IS ACTIVE (U-board-b2 item 1): dormant, retired or no such
        // seat is a refusal about the seat — nothing written, nothing consumed — and a state nobody could read refuses about the host.
        if (BoardSeats.IsBoardId(role))
        {
            TurnRefusal? standing;
            try { standing = BoardSeatGate.Standing(role, new BoardStore(_db).Seat(role)); }
            catch (Exception ex)
            {
                var unread = PositionActivation.ChartUnreadable(role, $"the board's seats could not be read: {ex.Message}");
                return new AiAdmission { Refusal = unread.Words, Kind = unread.Kind };
            }
            return standing is null ? null : new AiAdmission { Refusal = standing.Words, Kind = standing.Kind };
        }

        try
        {
            if (!OrgStore.IsAppPrincipal(role) && new OrgStore(_db).Position(role) is { Status: OrgPositionStatus.Active })
                return null;
        }
        catch (Exception ex)
        {
            var unread = PositionActivation.ChartUnreadable(role, ex.Message);
            return new AiAdmission { Refusal = unread.Words, Kind = unread.Kind };
        }
        return new AiAdmission
        {
            Refusal = $"'{role}' is not an active position, so no turn is launched under it and none is charged to "
                      + "another position. Nothing was written.",
            Kind = RefusalKind.Position
        };
    }

    static string? Safe(Func<string?> f)
    {
        try { return f(); }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// The owner's rate, or none. Swallowing a throw here is the same rule as <see cref="Safe"/>:
    /// this is called from the end of a turn, and a settings read that failed must cost the RATE,
    /// which falls back to the dearer list price, rather than the turn.
    /// </summary>
    OwnerPrice? Owner()
    {
        try { return _owner(); }
        catch (Exception) { return null; }
    }
}
