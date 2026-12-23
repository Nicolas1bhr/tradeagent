using System.Text.Json;
using TradeAgent.Core;
using TradeAgent.Core.Db;
using TradeAgent.Gateway;
using Xunit;

namespace TradeAgent.Tests.Unit;

/// <summary>A HEAD CHOOSES THE MODEL OF WHOM IT HIRES, among those the account offers (<c>U-model-roster</c>).</summary>
public partial class OrgAutonomyTests
{
    static IpcRequest HireOn(string unit, string? model)
    {
        var frame = HireFrame(unit);
        if (model is not null) frame.Args!["runs_on"] = JsonSerializer.SerializeToElement(model);
        return frame;
    }

    /// <summary>
    /// A HIRE NAMES ITS MODEL AND THE POSITION IS SEATED ON IT, in the hire's own write, decided by the head: the runtime is the host's, the turn allowance
    /// the board's policy's. A model off the list is refused with the list and nothing is written; a hire that names none is seated on nothing, so the
    /// host's default stands; a host with no list refuses a named one. org-show lists the models to a head and to nobody else. RED at base: 'runs_on' is
    /// not an argument this operation takes.
    /// </summary>
    [Fact]
    public async Task A_head_hires_on_a_model_the_account_offers_and_on_no_other()
    {
        var (gw, db, server) = await Pipe();
        await using var _gw = gw;
        using var _db = db;
        await using var _server = server;
        Host(gw, db, _ => SeatClasses.Broker);
        var org = new OrgStore(db);
        long Positions() => org.Positions().Count;

        var none = await server.CallAsync(HireOn(SubUnit(db, "team-a7a7c0de01", experiment: true), "vendor-large"), Head, Launch(db, Head));
        Assert.Contains("no list of models", none.Error!.Message, StringComparison.Ordinal);

        gw.SeatOffer = () => new SeatOffer("codex", [new("vendor-large", "Most capable."), new("vendor-small", null)]);
        var before = Positions();
        var other = await server.CallAsync(HireOn("team-a7a7c0de01", "vendor-imagined"), Head, Launch(db, Head));
        Assert.Contains("vendor-large, vendor-small", other.Error!.Message, StringComparison.Ordinal);
        Assert.Equal(before, Positions());

        var hired = await server.CallAsync(HireOn("team-a7a7c0de01", "vendor-small"), Head, Launch(db, Head));
        Assert.True(hired.Ok, hired.Error?.Message);
        Assert.Equal("vendor-small", Body(hired).GetProperty("model").GetString());
        var id = Body(hired).GetProperty("position").GetString()!;
        var row = org.Position(id)!;
        Assert.Equal(("codex", "vendor-small", gw.Policy.TurnAllowanceInput.ToString(), gw.Policy.TurnAllowanceOutput.ToString()),
            (row.SeatRuntime, row.SeatModel, row.SeatAllowIn, row.SeatAllowOut));
        Assert.Equal(Head, db.Read(_ =>
        {
            using var c = db.Cmd("SELECT decider FROM org_event WHERE kind=$k AND position_id=$p", ("$k", OrgEventKind.Seated), ("$p", id));
            return (string)c.ExecuteScalar()!;
        }));

        var plain = await server.CallAsync(HireOn(SubUnit(db, "team-a7a7c0de02", experiment: true), null), Head, Launch(db, Head));
        Assert.True(plain.Ok, plain.Error?.Message);
        Assert.Null(org.Position(Body(plain).GetProperty("position").GetString()!)!.SeatModel);

        var shown = Body(await server.CallAsync(Frame(Ops.OrgShow), Head, Launch(db, Head))).GetProperty("seat_models").EnumerateArray().ToList();
        Assert.Equal(["vendor-large", "vendor-small"], shown.Select(m => m.GetProperty("model").GetString()));
        Assert.Equal("Most capable.", shown[0].GetProperty("about").GetString());
        var member = Body(await server.CallAsync(Frame(Ops.OrgShow), Member, Launch(db, Member)));
        Assert.True(!member.TryGetProperty("seat_models", out var seen) || seen.ValueKind == JsonValueKind.Null, "a member, who hires nobody, was shown the models");
    }
}
