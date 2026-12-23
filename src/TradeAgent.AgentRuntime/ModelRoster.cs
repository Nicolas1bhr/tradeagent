using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using TradeAgent.Core;

namespace TradeAgent.AgentRuntime;

/// <summary>One model as the vendor lists it: its id, the vendor's own words about it, and its place in the vendor's order.</summary>
public sealed record RosterModel(string Slug, string? Description, int Order);

/// <summary>
/// THE MODELS THE SIGNED-IN ACCOUNT OFFERS TODAY (<c>U-model-roster</c>), read from the vendor's own program and never from names in this
/// code. Before it, a broker or cell seat ran on one of two names compiled into <see cref="BrokerSeat"/>, so a model the vendor shipped
/// needed a new build and one it retired stopped the seat.
///
/// <para><b>What keeps a seat safe is unchanged, and it was never the name.</b> A verified seat is safe because its offered tools are read
/// from a dry run and held to its class's exact set before every launch (<see cref="BrokerSeat.VerifySurfaceAsync"/>). The roster feeds that
/// check; it does not replace it. Every entry gets the three edits the shipped catalog carries (<see cref="Edit"/>), a model joins only when
/// its own dry run is offered exactly the set for BOTH verified classes (<see cref="ModelRosterReader"/>), and each launch checks again.</para>
///
/// <para><b>Held in memory only.</b> A file under the app's home could be rewritten by a neighbour that runs outside a sealed workspace, and
/// this one would hold the instructions every seat is started with. So the app reads the list again after each start, and until it has, the
/// shipped catalog stands. Keyed by the seat home, because the list belongs to the sign-in that home holds.</para>
/// </summary>
public sealed class ModelRoster
{
    /// <summary>The most models read off one list: past it the vendor is not listing a menu, and each one costs two dry runs.</summary>
    public const int MaxModels = 24;

    /// <summary>The most bytes read off one list. The pinned codex's own is under 1 MiB.</summary>
    public const int MaxBytes = 8 * 1024 * 1024;

    /// <summary>The models offered, in the vendor's order: the one it puts first comes first.</summary>
    public required IReadOnlyList<RosterModel> Models { get; init; }

    /// <summary>The model catalog the seats' program reads, holding exactly <see cref="Models"/>.</summary>
    public required byte[] Catalog { get; init; }

    /// <summary><see cref="Catalog"/>'s SHA-256, lower-case hex: the pin a verified seat's catalog is held to while this roster is in force.</summary>
    public required string Sha256 { get; init; }

    /// <summary>When the list was read.</summary>
    public required DateTimeOffset ReadAt { get; init; }

    /// <summary>The SHA-256 of the whole edited list this roster was chosen from: the same list again needs no second round of dry runs.</summary>
    public string ListSha256 { get; init; } = "";

    /// <summary>Whether <paramref name="model"/> is one of <see cref="Models"/>, by its exact id.</summary>
    public bool Holds(string? model) => model is { Length: > 0 } && Models.Any(m => string.Equals(m.Slug, model, StringComparison.Ordinal));

    // ---- the one in force, per seat home ---------------------------------------------------------------------------------

    static readonly ConcurrentDictionary<string, ModelRoster> InForce = new(StringComparer.Ordinal);

    /// <summary>The roster in force for <paramref name="seat"/>'s home, or null while none was read: the shipped catalog stands.</summary>
    public static ModelRoster? For(SeatPlan? seat) => seat is not null && InForce.TryGetValue(Key(seat), out var r) ? r : null;

    /// <summary>Puts <paramref name="roster"/> in force for <paramref name="seat"/>'s home, and answers whether its models or their metadata changed.</summary>
    public static bool Use(SeatPlan seat, ModelRoster roster)
    {
        ArgumentNullException.ThrowIfNull(roster);
        var was = For(seat);
        InForce[Key(seat)] = roster;
        return was?.Sha256 != roster.Sha256;
    }

    /// <summary>Takes the roster of <paramref name="seat"/>'s home out of force: another account signed in, so its list is not this one's.</summary>
    public static bool Forget(SeatPlan seat) => InForce.TryRemove(Key(seat), out _);

    static string Key(SeatPlan seat) => Path.GetFullPath(seat.Root);

    // ---- from the vendor's list ------------------------------------------------------------------------------------------

    /// <summary>
    /// THE CANDIDATES IN <paramref name="vendorList"/>, edited, in the vendor's order — or why there are none. Only a model the vendor shows
    /// in its own picker (<c>visibility: list</c>), with an id this app can put on a command line. A list that does not read is refused whole:
    /// never half of it, never a guess.
    /// </summary>
    public static (ModelRoster? Roster, string? Refusal) Read(ReadOnlyMemory<byte> vendorList, DateTimeOffset at)
    {
        if (vendorList.Length > MaxBytes) return (null, $"the list is {vendorList.Length} bytes, more than the {MaxBytes} TradeAgent reads");
        JsonArray? listed;
        try { listed = (JsonNode.Parse(vendorList.Span) as JsonObject)?["models"] as JsonArray; }
        catch (JsonException ex) { return (null, $"the list is not JSON ({ex.Message})"); }
        if (listed is null) return (null, "the list has no 'models'");

        var found = new List<(RosterModel Model, JsonObject Entry)>();
        for (var i = 0; i < listed.Count; i++)
        {
            if (listed[i] is not JsonObject entry || Text(entry, "slug") is not { } slug || !IsModelId(slug)) continue;
            if (Text(entry, "visibility") is { } shown && shown != "list") continue;
            if (found.Any(f => f.Model.Slug == slug)) return (null, $"the list names {slug} twice");
            var order = entry["priority"] is JsonValue p && p.TryGetValue<int>(out var n) ? n : int.MaxValue;
            found.Add((new RosterModel(slug, Text(entry, "description"), order), Edit((JsonObject)entry.DeepClone())));
        }
        if (found.Count == 0) return (null, "the list offers no model TradeAgent can ask for");

        // A STABLE ORDER: the vendor's own, and where two share a place, the order it wrote them in.
        var ordered = found.OrderBy(f => f.Model.Order).Take(MaxModels).ToList();
        var bytes = Write(ordered.Select(o => o.Entry));
        var sha = Sha(bytes);
        return (new ModelRoster { Models = [.. ordered.Select(o => o.Model)], Catalog = bytes, Sha256 = sha, ListSha256 = sha, ReadAt = at }, null);
    }

    /// <summary>This roster with only the models <paramref name="keep"/> accepts, or null where it accepts none.</summary>
    public ModelRoster? Only(Func<string, bool> keep)
    {
        var models = Models.Where(m => keep(m.Slug)).ToList();
        if (models.Count == 0) return null;
        var entries = ((JsonArray)JsonNode.Parse(Catalog)!["models"]!).Select(e => (JsonObject)e!).Where(e => keep(Text(e, "slug")!))
            .Select(e => (JsonObject)e.DeepClone());
        var bytes = Write(entries);
        return new ModelRoster { Models = models, Catalog = bytes, Sha256 = Sha(bytes), ListSha256 = ListSha256, ReadAt = ReadAt };
    }

    /// <summary>
    /// THE THREE EDITS THAT GIVE A SEAT CLASSIC TOOLS, the shipped catalog's own (<c>U-cell-model-catalog</c>, <c>U-broker-seat-fixes</c>), as a rule
    /// instead of by hand: no <c>tool_mode</c> (the vendor's <c>code_mode_only</c>, whose <c>exec</c> runs beside the sign-in),
    /// <c>use_responses_lite</c> false, and of the experimental tools only <c>clock</c>. The last is a list of what stays and not of what goes,
    /// because the vendor renames and adds them: newer models name <c>request_user_input_async</c> and <c>send_message_to_user_async</c>, which no
    /// earlier edit knew. A tool this misses is still caught by the dry run, which refuses anything beyond the class's exact set.
    /// </summary>
    static JsonObject Edit(JsonObject entry)
    {
        entry.Remove("tool_mode");
        entry["use_responses_lite"] = false;
        var clock = entry["experimental_supported_tools"] is JsonArray tools
                    && tools.Any(t => t is JsonValue v && v.TryGetValue<string>(out var s) && s == "clock");
        entry["experimental_supported_tools"] = clock ? new JsonArray("clock") : new JsonArray();
        return entry;
    }

    static readonly JsonSerializerOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    static byte[] Write(IEnumerable<JsonObject> entries) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["models"] = new JsonArray([.. entries]) }.ToJsonString(Plain));

    static string Sha(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    static string? Text(JsonObject entry, string name) =>
        entry[name] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    /// <summary>The ids a seat's column takes (<c>OrgStore.SeatRefusal</c>'s rule), starting with a letter or a digit so none reads as a flag.</summary>
    static bool IsModelId(string slug) =>
        slug.Length <= 128 && char.IsAsciiLetterOrDigit(slug[0]) && slug.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/');
}

/// <summary>What one reading of the account's list came to: the roster, or why there is none; and each listed model left out, with why.</summary>
public sealed record RosterReading(ModelRoster? Roster, IReadOnlyList<(string Model, string Why)> LeftOut, string? Refusal);

/// <summary>
/// READS THE ACCOUNT'S LIST AND TRIES EACH MODEL (<c>U-model-roster</c>): the runtime's own list command under the seat home, then one dry run
/// per model and verified class against the app's loopback mock (<see cref="CodexSurfaceProbe"/>) — no real model is asked anything and nothing is
/// spent. A model whose dry run is offered anything but its class's exact set is left out, with the refusal's own words.
/// </summary>
public sealed class ModelRosterReader(
    Func<RuntimeManifest, string, CancellationToken, Task<string>>? list = null,
    Func<SurfaceAsk, byte[], CancellationToken, Task<IReadOnlyList<string>>>? dryRun = null)
{
    public static readonly ModelRosterReader Instance = new();

    readonly Func<RuntimeManifest, string, CancellationToken, Task<string>> _list = list ?? CliSeatProbe.ListModelsAsync;
    readonly Func<SurfaceAsk, byte[], CancellationToken, Task<IReadOnlyList<string>>> _dryRun =
        dryRun ?? ((ask, catalog, ct) => CodexSurfaceProbe.Instance.OfferedAsync(ask, catalog, ct));

    /// <summary>
    /// ONE READING. The program is the pin or nothing runs: the list command runs beside the sign-in. <paramref name="now"/>'s roster is
    /// answered again, re-dated, where the vendor's list has not changed since it was read.
    /// </summary>
    public async Task<RosterReading> ReadAsync(RuntimeManifest manifest, string exe, DateTimeOffset at, ModelRoster? inForce, CancellationToken ct)
    {
        if (manifest.Seat is not { ModelListArgs.Length: > 0 } seat) return Refused($"{manifest.DisplayName} has no command that lists its models");
        // THE CLASS'S FIELDS ARE THIS BUILD'S, THE LIST COMMAND AMONG THEM: a runtimes.json that moved one is refused here as at a launch.
        foreach (var seatClass in Classes)
            if (BrokerSeat.OverrideRefusal(manifest, seatClass) is { } overridden) return Refused(overridden);
        if (SeatProfile.PinRefusal(manifest, exe) is { } notThePin) return Refused(notThePin);

        string raw;
        try
        {
            SeatProfile.Prepare(seat);
            raw = await _list(manifest, exe, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { return Refused($"the list could not be read ({ex.Message})"); }

        var (candidates, refusal) = ModelRoster.Read(Encoding.UTF8.GetBytes(raw), at);
        if (candidates is null) return Refused(refusal!);
        if (inForce is not null && inForce.ListSha256 == candidates.ListSha256)
            return new RosterReading(new ModelRoster
            {
                Models = inForce.Models, Catalog = inForce.Catalog, Sha256 = inForce.Sha256, ListSha256 = inForce.ListSha256, ReadAt = at
            }, [], null);

        var leftOut = new List<(string, string)>();
        foreach (var model in candidates.Models)
            if (await WhyNotAsync(manifest, exe, model.Slug, candidates.Catalog, ct) is { } why) leftOut.Add((model.Slug, why));

        var roster = candidates.Only(m => leftOut.All(l => l.Item1 != m));
        return roster is null
            ? new RosterReading(null, leftOut, "no model on the list passed the check of its tools")
            : new RosterReading(roster, leftOut, null);
    }

    static readonly string[] Classes = [SeatPlan.BrokerClass, SeatPlan.CellClass];

    /// <summary>Why <paramref name="model"/> may not join, or null where both verified classes were offered exactly their own set.</summary>
    async Task<string?> WhyNotAsync(RuntimeManifest manifest, string exe, string model, byte[] catalog, CancellationToken ct)
    {
        foreach (var seatClass in Classes)
        {
            IReadOnlyList<string> offered;
            try { offered = await _dryRun(new SurfaceAsk(manifest, exe, manifest.Install.ExecutableSha256 ?? "", seatClass, model), catalog, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException) { return $"its tools could not be read ({ex.Message})"; }
            if (BrokerSeat.SurfaceRefusal(model, offered, manifest.DisplayName, seatClass, BrokerSeat.SurfaceOf(seatClass)) is { } refused) return refused;
        }
        return null;
    }

    static RosterReading Refused(string why) => new(null, [], why);
}
