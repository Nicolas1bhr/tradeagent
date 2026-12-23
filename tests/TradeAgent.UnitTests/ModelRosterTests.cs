using System.Text;
using System.Text.Json;
using TradeAgent.AgentRuntime;
using TradeAgent.App;
using TradeAgent.Connectors.Fake;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>
/// THE SEATS' MODELS COME FROM THE ACCOUNT'S OWN LIST (<c>U-model-roster</c>), and what keeps a seat safe does not move with them: every model is held to
/// its class's exact tools before it joins and before every launch. No vendor program runs here: the list and the dry runs are canned.
/// </summary>
public class ModelRosterTests
{
    static readonly DateTimeOffset At = new(2026, 12, 23, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A vendor's list in the shape codex prints: a strong model first, a cheap one last, a hidden one between them.</summary>
    static string List(params object[] more) => JsonSerializer.Serialize(new
    {
        models = new object[]
        {
            Entry("vendor-small", 9, "Fast and affordable."), Entry("vendor-hidden", 2, "Not for the picker.", "hide"), Entry("vendor-large", 1, "Most capable.")
        }.Concat(more)
    });

    static object Entry(string slug, int priority, string about, string visibility = "list") => new
    {
        slug, priority, visibility, description = about, tool_mode = "code_mode_only", use_responses_lite = true, shell_type = "unified_exec",
        experimental_supported_tools = new[] { "request_user_input_async", "send_message_to_user_async", "clock", "literature_search_query" }
    };

    /// <summary>Dry runs that offer each class exactly its own tools, except for the models <paramref name="other"/> answers for.</summary>
    static Func<SurfaceAsk, byte[], CancellationToken, Task<IReadOnlyList<string>>> Dry(List<(string Model, string Class)>? asked = null,
        Func<SurfaceAsk, IReadOnlyList<string>?>? other = null) => (ask, _, _) =>
    {
        lock (Gate) asked?.Add((ask.Model, ask.SeatClass));
        return Task.FromResult(other?.Invoke(ask) ?? BrokerSeat.SurfaceOf(ask.SeatClass)!);
    };

    static readonly object Gate = new();

    static ModelRoster Read(string list) => ModelRoster.Read(Encoding.UTF8.GetBytes(list), At).Roster!;

    /// <summary>
    /// (1) THE LIST IS READ IN THE VENDOR'S ORDER, WITHOUT WHAT IT HIDES, AND EVERY ENTRY GETS THE THREE EDITS: no <c>tool_mode</c>, no lite responses, and of
    /// the experimental tools only the clock — newer models name question tools no earlier edit knew. Mutant watched red: the edit that removes one
    /// name instead of keeping one leaves <c>request_user_input_async</c>.
    /// </summary>
    [Fact]
    public void The_accounts_list_is_read_in_the_vendors_order_and_every_entry_is_edited()
    {
        var roster = Read(List());
        Assert.Equal(["vendor-large", "vendor-small"], roster.Models.Select(m => m.Slug));
        Assert.Equal("Most capable.", roster.Models[0].Description);

        using var doc = JsonDocument.Parse(roster.Catalog);
        var entries = doc.RootElement.GetProperty("models").EnumerateArray().ToList();
        Assert.Equal(["vendor-large", "vendor-small"], entries.Select(e => e.GetProperty("slug").GetString()));
        foreach (var e in entries)
        {
            Assert.False(e.TryGetProperty("tool_mode", out _));
            Assert.False(e.GetProperty("use_responses_lite").GetBoolean());
            Assert.Equal(["clock"], e.GetProperty("experimental_supported_tools").EnumerateArray().Select(t => t.GetString()));
            Assert.Equal("unified_exec", e.GetProperty("shell_type").GetString());      // everything else is the vendor's own
        }
        Assert.Equal(Sha(roster.Catalog), roster.Sha256);
    }

    static string Sha(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>(1b) A LIST THAT DOES NOT READ IS REFUSED WHOLE, never half of it: not JSON, no models, one model twice, none on offer, an id that is a flag.</summary>
    [Theory]
    [InlineData("not json", "not JSON")]
    [InlineData("{}", "no 'models'")]
    [InlineData("""{"models":[{"slug":"a","priority":1},{"slug":"a","priority":2}]}""", "names a twice")]
    [InlineData("""{"models":[{"slug":"a","visibility":"hide"}]}""", "offers no model")]
    [InlineData("""{"models":[{"slug":"--yolo"},{"slug":"a b"}]}""", "offers no model")]
    public void A_list_that_does_not_read_is_refused_whole(string list, string why)
    {
        var (roster, refusal) = ModelRoster.Read(Encoding.UTF8.GetBytes(list), At);
        Assert.Null(roster);
        Assert.Contains(why, refusal, StringComparison.Ordinal);
    }

    /// <summary>
    /// (2) A MODEL JOINS ONLY WHEN BOTH CLASSES WERE OFFERED EXACTLY THEIR OWN TOOLS (the containment property): one that would be given code mode's
    /// <c>exec</c>, one offered a tool this build has not seen in the cell alone, and one whose dry run fails are each left out in words, and the
    /// catalog the seats read does not hold them. Mutant watched red: only the broker class asked — the model offered <c>web_search</c> in the cell joins.
    /// </summary>
    [Fact]
    public async Task A_model_joins_only_when_both_classes_are_offered_exactly_their_own_tools()
    {
        var (codex, exe, _) = SeatHomeTests.Seat(nameof(A_model_joins_only_when_both_classes_are_offered_exactly_their_own_tools));
        var asked = new List<(string, string)>();
        var reader = new ModelRosterReader((_, _, _) => Task.FromResult(List(Entry("vendor-exec", 3, ""), Entry("vendor-web", 4, ""), Entry("vendor-dead", 5, ""))),
            Dry(asked, ask => ask.Model switch
            {
                "vendor-exec" => [.. BrokerSeat.SurfaceOf(ask.SeatClass)!, "functions.exec[custom]"],
                "vendor-web" when ask.SeatClass == SeatPlan.CellClass => [.. BrokerSeat.SurfaceOf(ask.SeatClass)!, "web_search"],
                "vendor-dead" => throw new InvalidOperationException("fallback metadata"),
                _ => null
            }));

        var reading = await reader.ReadAsync(codex, exe, At, null, default);

        Assert.Null(reading.Refusal);
        Assert.Equal(["vendor-large", "vendor-small"], reading.Roster!.Models.Select(m => m.Slug));
        Assert.Equal(["vendor-dead", "vendor-exec", "vendor-web"], reading.LeftOut.Select(l => l.Model).Order());
        Assert.Contains("'exec'", reading.LeftOut.Single(l => l.Model == "vendor-exec").Why, StringComparison.Ordinal);
        Assert.Contains("web_search", reading.LeftOut.Single(l => l.Model == "vendor-web").Why, StringComparison.Ordinal);
        Assert.DoesNotContain("vendor-exec", Encoding.UTF8.GetString(reading.Roster.Catalog), StringComparison.Ordinal);
        Assert.Contains(("vendor-large", SeatPlan.BrokerClass), asked);
        Assert.Contains(("vendor-large", SeatPlan.CellClass), asked);

        // THE SAME LIST AGAIN COSTS NO DRY RUN, and stands as it was.
        asked.Clear();
        var again = await reader.ReadAsync(codex, exe, At.AddHours(6), reading.Roster, default);
        Assert.Empty(asked);
        Assert.Equal((reading.Roster.Sha256, At.AddHours(6)), (again.Roster!.Sha256, again.Roster.ReadAt));
    }

    /// <summary>
    /// (2b) THE LIST COMMAND RUNS ONLY ON THE PINNED PROGRAM AND THE BUILD'S OWN COMMAND, because it runs beside the sign-in: another program at that path, and a
    /// <c>runtimes.json</c> that names another command, are refused with nothing run.
    /// </summary>
    [Fact]
    public async Task The_list_is_asked_only_of_the_pinned_program_with_the_builds_own_command()
    {
        var (codex, exe, _) = SeatHomeTests.Seat(nameof(The_list_is_asked_only_of_the_pinned_program_with_the_builds_own_command));
        var ran = 0;
        var reader = new ModelRosterReader((_, _, _) => { ran++; return Task.FromResult(List()); }, Dry());

        codex.Seat!.ModelListArgs = ["debug", "something-else"];
        var moved = await reader.ReadAsync(codex, exe, At, null, default);
        Assert.Contains("model list command", moved.Refusal, StringComparison.Ordinal);
        codex.Seat.ModelListArgs = ["debug", "models"];

        File.AppendAllText(exe, "\n# another program\n");
        var swapped = await reader.ReadAsync(codex, exe, At, null, default);
        Assert.NotNull(swapped.Refusal);
        Assert.Equal(0, ran);
    }

    /// <summary>
    /// (3) IN FORCE, THE LIST IS WHAT A SEAT IS HELD TO, END TO END: the seat home gets its catalog and an edited copy is refused; a seat with no choice
    /// launches on the vendor's first; one that chose a listed model launches on it; one that chose a model off the list is refused in words that
    /// list what is offered; and the tools are still checked at the launch — the same model offered one tool more is refused there. RED at base:
    /// <c>vendor-large</c> is "no model of this build's verified catalog".
    /// </summary>
    [Fact]
    public async Task A_verified_seat_launches_on_the_accounts_models_and_its_tools_are_still_checked()
    {
        var (codex, exe, _) = SeatHomeTests.Seat(nameof(A_verified_seat_launches_on_the_accounts_models_and_its_tools_are_still_checked));
        var seat = codex.Seat!;
        var door = new Uri("http://127.0.0.1:1/mcp");
        var roster = Read(List());
        Assert.Equal(BrokerSeat.Models, BrokerSeat.Offered(seat));                            // until a list is read, the shipped pair
        Assert.True(ModelRoster.Use(seat, roster));
        Assert.False(ModelRoster.Use(seat, roster));                                          // the same again changes nothing

        async Task<SeatVerdict> Verify(string? chosen, params string[] offered)
        {
            var argv = AgentArgs.For(codex, "", resuming: false, BrokerSeat.ModelOf(SeatPlan.BrokerClass, chosen, seat) ?? "none", SeatPlan.BrokerClass, door, out _);
            return await SeatProfile.VerifyAsync(codex, exe, argv, Path.GetDirectoryName(exe)!, BrokerSeatTests.BrokerProbe(),
                new SeatLaunch(SeatPlan.BrokerClass, door, chosen, new BrokerSeatTests.FakeSurface(offered)), default);
        }
        var classic = BrokerSeat.SurfaceOf(SeatPlan.BrokerClass)!;

        Assert.Equal("vendor-large", BrokerSeat.ModelOf(SeatPlan.BrokerClass, null, seat));
        var first = await Verify(null, classic);
        Assert.False(first.Refused, first.Refusal);
        Assert.Equal(roster.Catalog, File.ReadAllBytes(seat.CatalogPath!));
        Assert.Equal(roster.Sha256, SeatProfile.CatalogPin(seat, SeatPlan.BrokerClass));
        Assert.False((await Verify("vendor-small", classic)).Refused);

        var off = await Verify(BrokerSeat.Model, classic);
        Assert.True(off.Refused, "a model the account does not offer was launched");
        Assert.Contains("your account offers now — vendor-large or vendor-small", off.Refusal, StringComparison.Ordinal);

        BrokerSeat.ForgetSurfaces();
        var widened = await Verify(null, [.. classic, "exec_command"]);
        Assert.True(widened.Refused, "a listed model offered a host tool was launched");
        Assert.Contains("'exec_command'", widened.Refusal, StringComparison.Ordinal);
        BrokerSeat.ForgetSurfaces();

        File.AppendAllText(seat.CatalogPath!, " ");
        Assert.Contains(roster.Sha256, SeatProfile.CatalogRefusal(seat, SeatPlan.BrokerClass), StringComparison.Ordinal);
        Assert.True(ModelRoster.Forget(seat));
        Assert.Equal(BrokerSeat.Models, BrokerSeat.Offered(seat));
    }

    /// <summary>
    /// (4) A SIGN-IN THAT MAY BILL REAL MONEY RUNS ONLY ON MODELS WITH A PRICE (BUDGET-001): on a plan every model is offered; on a key, and where nobody
    /// established who pays, only the priced ones — and with none, no list at all. Mutant watched red: unknown read as a plan.
    /// </summary>
    [Fact]
    public void A_key_or_an_unknown_payer_is_offered_only_priced_models()
    {
        var roster = Read(List());
        Assert.Same(roster, AppHost.Payable(roster, BillingClasses.Plan, _ => false));
        foreach (var billing in new[] { BillingClasses.Key, BillingClasses.Unknown })
        {
            Assert.Equal(["vendor-small"], AppHost.Payable(roster, billing, m => m == "vendor-small")!.Models.Select(m => m.Slug));
            Assert.Null(AppHost.Payable(roster, billing, _ => false));
        }
    }

    /// <summary>
    /// (5) THE DEFAULT IS THE STRONGEST THE UNIT'S DAY CAN USE MORE THAN ONCE, never a limit raised: a day that holds four turns of the first takes it; one that
    /// holds four of the second takes that; one that holds four of none takes the cheapest; an unread day takes the first, and the meter decides.
    /// </summary>
    [Theory]
    [InlineData(40.0, "large")]
    [InlineData(20.0, "large")]
    [InlineData(19.99, "middle")]
    [InlineData(4.0, "middle")]
    [InlineData(1.0, "small")]
    [InlineData(0.001, "small")]
    [InlineData(null, "large")]
    public void The_default_is_the_first_the_units_day_can_carry_four_turns_of(double? day, string expected)
    {
        decimal? Turn(string m) => m switch { "large" => 5m, "middle" => 1m, _ => 0.05m };
        Assert.Equal(expected, AppHost.BestThatFits(["large", "middle", "small"], (decimal?)day, Turn));
        // A PRICE NOBODY KNOWS IS NEVER CHOSEN WHERE A DAY IS KNOWN.
        Assert.Equal("small", AppHost.BestThatFits(["large", "small"], 4m, m => m == "large" ? null : 0.05m));
    }

    /// <summary>
    /// (6) A CHOICE STANDS WHILE THE ACCOUNT OFFERS IT, AND GIVES WAY TO THE DEFAULT WHEN IT DOES NOT: with a list in force a retired model no longer stops its
    /// seat; with none, the choice is kept and the session's own check refuses it, as before.
    /// </summary>
    [Fact]
    public void A_chosen_model_the_account_no_longer_offers_gives_way_to_the_default()
    {
        Func<string, bool> offered = Read(List()).Holds;
        foreach (var verified in new[] { SeatPlan.BrokerClass, SeatPlan.CellClass })
        {
            Assert.Equal("vendor-small", AppHost.SeatModelOn(verified, "vendor-small", "x", offered, _ => "vendor-large"));
            Assert.Equal("vendor-large", AppHost.SeatModelOn(verified, "retired-model", "x", offered, _ => "vendor-large"));
            Assert.Equal("vendor-large", AppHost.SeatModelOn(verified, null, "x", offered, _ => "vendor-large"));
            Assert.Equal("retired-model", AppHost.SeatModelOn(verified, "retired-model", "x"));
        }
        Assert.Equal("x", AppHost.SeatModelOn(SeatClasses.Cli, "vendor-small", "x", offered, _ => "vendor-large"));   // no other class is touched
    }

    /// <summary>(7) A MODEL THE VENDOR IS REFUSING NOW is passed over by the default until its mark ends, on that runtime alone.</summary>
    [Fact]
    public void A_model_the_vendor_refuses_is_known_until_its_mark_ends()
    {
        var codex = RuntimeCatalog.BuiltIn().Single(m => m.Id == "codex");
        var model = "vendor-" + Guid.NewGuid().ToString("n")[..8];
        Assert.False(SeatMarks.ModelRefused("codex", model, At));
        SeatMarks.Set(codex, "profile-a", model, SeatTrouble.ModelRefused, "model not available", At);
        Assert.True(SeatMarks.ModelRefused("codex", model, At.AddMinutes(1)));
        Assert.False(SeatMarks.ModelRefused("opencode", model, At.AddMinutes(1)));
        Assert.False(SeatMarks.ModelRefused("codex", model, At + SeatMarks.FirstHold + TimeSpan.FromSeconds(1)));
    }

    /// <summary>
    /// (8) THE DEFAULT IS PRICED BY THE METER THAT ADMITS THE TURN, against the envelopes it admits by (BUDGET-001): on the founding plan day of 40, the chief —
    /// whose envelope is the day — runs on the strongest, a team holding a tenth of it on the middle one, and a team holding a thousandth on the
    /// cheapest; and what the default was weighed at is what a launch on it reserves. A model with no price is weighed at the dearest one's.
    /// </summary>
    [Fact]
    public void The_default_is_weighed_by_the_meters_own_reservation_and_envelopes()
    {
        using var db = TestEnv.NewDb();
        var at = At.UtcDateTime.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
        void Exec(string sql, params (string, object?)[] ps) => db.Write(_ => { using var c = db.Cmd(sql, ps); return c.ExecuteNonQuery(); });
        string Team(string n, string share)
        {
            Exec("INSERT INTO org_unit(id, parent_id, kind, head_position_id, status, envelope_share, created_at) VALUES($t,$p,'division',NULL,'active',$s,$at)",
                ("$t", "unit-" + n), ("$p", OrgIds.Root), ("$s", share), ("$at", at));
            Exec("INSERT INTO org_position(id, unit_id, home_dir, status, created_at) VALUES($id,$u,$h,'active',$at)",
                ("$id", "pos-" + n), ("$u", "unit-" + n), ("$h", "org/pos-" + n), ("$at", at));
            Exec("UPDATE org_unit SET head_position_id=$id WHERE id=$t", ("$id", "pos-" + n), ("$t", "unit-" + n));
            return "pos-" + n;
        }
        var chief = new OrgStore(db).AppointChief(new ChiefSeat("codex", "gpt-6-luna"), _ => true, At).Chief!;
        var (tenth, sliver) = (Team("a00000000001", "0.1"), Team("a00000000002", "0.001"));
        var meter = new TurnMeter(db, () => 0m, runtimeId: () => "codex", planCap: () => 40m, signIn: () => BillingClasses.Plan,
            declaredSeat: _ => SeatClasses.Broker, recordPath: Path.Combine(TestEnv.Home, $"roster-{Guid.NewGuid():n}.jsonl"));

        Assert.Equal((40m, 4m, 0.04m), (meter.SmallestEnvelopeOf(chief), meter.SmallestEnvelopeOf(tenth), meter.SmallestEnvelopeOf(sliver)));
        SeatSpec On(string position, string model) => SeatResolver.Of(position, "codex", model, TurnAllowance.Default);
        string[] offered = ["gpt-6-astra", "gpt-6.1-sol", "gpt-6-luna"];
        string Best(string position) => AppHost.BestThatFits(offered, meter.SmallestEnvelopeOf(position), m => meter.ReservationIf(position, On(position, m)));
        Assert.Equal("gpt-6-astra", Best(chief));
        Assert.Equal("gpt-6-luna", Best(sliver));
        Assert.Equal(AppHost.TurnsADay * meter.ReservationIf(tenth, On(tenth, "gpt-6.1-sol")) <= 4m ? "gpt-6.1-sol" : "gpt-6-luna", Best(tenth));
        Assert.NotEqual("gpt-6-astra", Best(tenth));
        Assert.Equal(meter.ReservationIf(chief, On(chief, "gpt-6-astra")), meter.ReservationIf(chief, On(chief, "a-model-with-no-price")));
    }

    /// <summary>
    /// (9) A READING PUT IN FORCE SAYS SO ONCE, AND NAMES EVERY POSITION WHOSE MODEL IS GONE: the owner reads which models are offered, and that the position set to
    /// run on a retired one runs on the default from its next turn; the same reading again writes nothing. One that came to nothing changes nothing in force
    /// and is said once; and on a sign-in that may bill real money a list with no priced model is not taken.
    /// </summary>
    [Fact]
    public async Task A_reading_put_in_force_says_what_changed_and_a_failed_one_changes_nothing()
    {
        using var db = TestEnv.NewDb();
        var host = AppHost.Composed(db, new FakeConnector(new FakeBroker()), new AgentPresence());
        try
        {
            var codex = RuntimeCatalog.BuiltIn().Single(m => m.Id == "codex");
            codex.Seat!.Home = Path.Combine(TestEnv.Home, "roster-adopt-" + Guid.NewGuid().ToString("n")[..8], "seat-home");
            var chief = new OrgStore(db).AppointChief(new ChiefSeat("codex", "retired-model"), _ => true, At).Chief!;
            List<string> Said() => [.. host.Gateway.Log.RecentActivity(200).Select(l => l.Text)];

            host.Adopt(codex, new RosterReading(null, [], "the list is not JSON"), BillingClasses.Plan, At);
            host.Adopt(codex, new RosterReading(null, [], "the list is not JSON"), BillingClasses.Plan, At);
            Assert.Null(ModelRoster.For(codex.Seat));
            Assert.Single(Said(), l => l.Contains("the list is not JSON", StringComparison.Ordinal));

            host.Adopt(codex, new RosterReading(Read(List()), [], null), BillingClasses.Key, At);
            Assert.Null(ModelRoster.For(codex.Seat));                                          // no price for either, and a key bills real money

            host.Adopt(codex, new RosterReading(Read(List()), [], null), BillingClasses.Plan, At);
            host.Adopt(codex, new RosterReading(Read(List()), [], null), BillingClasses.Plan, At);
            Assert.True(ModelRoster.For(codex.Seat)!.Holds("vendor-large"));
            Assert.Single(Said(), l => l.Contains("vendor-large, vendor-small", StringComparison.Ordinal));
            Assert.Single(Said(), l => l.StartsWith($"{chief} was set to run on retired-model", StringComparison.Ordinal));

            host.Adopt(codex, new RosterReading(null, [], "the program did not answer"), BillingClasses.Plan, At);
            Assert.True(ModelRoster.For(codex.Seat)!.Holds("vendor-large"), "a failed reading took the list out of force");
        }
        finally
        {
            await host.Mission.PauseAsync();
            await host.Gateway.DisposeAsync();
        }
    }
}
