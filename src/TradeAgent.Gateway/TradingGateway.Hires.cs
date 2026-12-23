using System.Globalization;
using TradeAgent.Core;
using TradeAgent.Core.Db;

namespace TradeAgent.Gateway;

/// <summary>One model on offer: its id and the vendor's own words about it, or null where it gave none.</summary>
public sealed record OfferedModel(string Id, string? About);

/// <summary>The runtime the organisation's seats start on and the models it is offered now, the vendor's own first (<see cref="TradingGateway.SeatOffer"/>).</summary>
public sealed record SeatOffer(string Runtime, IReadOnlyList<OfferedModel> Models);

/// <summary>
/// WHETHER A HIRE MAY ACTIVATE ITSELF, ASKED IN ONE PLACE (<c>U-org-autonomy</c> item 2; R25 D3): by <c>org-hire</c> in the hire's own write, and —
/// where that answer was no — again on every pass of the app's sweep (<see cref="ActivateWaitingHires"/>), so a refusal that has passed is not
/// final. The question is the same each time: the activation gate over the host's facts, then the price of the two turns an activation
/// wakes against the day.
/// </summary>
public sealed partial class TradingGateway
{
    /// <summary>
    /// EVERY HIRE STILL WAITING FOR THE GATE IS ASKED AGAIN (<c>U-kit-reach</c>; <see cref="OrgStore.WaitingHires"/>), and one that may run now is
    /// activated by the decision its head already made, waking both as a hire does. It buys no turn and starts nothing: every launch is still
    /// asked by the gate and the meter. Answers the positions it activated; each is one Activity line, because the owner pressed nothing.
    /// </summary>
    public IReadOnlyList<string> ActivateWaitingHires(DateTimeOffset now)
    {
        var activated = new List<string>();
        foreach (var hire in Org.WaitingHires())
            if (Org.ActivateWaiting(hire, id => SelfActivationRefusal(id, hire.Hirer, hire.HirerLaunch), RewakeFloors.Of(Policy), now))
            {
                activated.Add(hire.Position);
                _log.Activity($"{hire.Position}, hired by {hire.Hirer} and dormant until now, is active: the activation gate admits it and its turn fits the day.");
            }
        return activated;
    }

    /// <summary>
    /// WHY A HIRE MAY NOT ACTIVATE ITSELF NOW, or null where it may (<c>U-org-autonomy</c> item 2; R25 D3): the activation gate over the
    /// host's facts for it (<see cref="PositionActivation.SelfActivation"/> — a broker or cell seat, the proven cell, the seat's assurance,
    /// the unconfined seats), then one turn of its seat (<see cref="AiReservation"/>) against its funding chain today — its
    /// unit's envelopes up to the plan's day-total (<see cref="NoRoomFor"/>). A host that reads none of it keeps the hire dormant.
    /// <para><b>AN ACTIVATION WAKES TWO, SO IT IS PRICED AT TWO TURNS</b> (<c>U-org-cards-3</c> item 2; R29 F-A1): the hire's and its
    /// <paramref name="hirer"/>'s — one more turn of the hirer's own recorded launch <paramref name="hirerLaunch"/> — summed on every unit the
    /// two funding chains share, so a day with room for one turn no longer commits two.</para>
    /// </summary>
    internal string? SelfActivationRefusal(string position, string hirer, string? hirerLaunch)
    {
        SeatFacts? facts;
        try { facts = SeatFactsOf?.Invoke(position); }
        catch (Exception) { facts = null; }
        if (PositionActivation.SelfActivation(position, facts) is { } gate) return gate;
        decimal? turn;
        try { turn = AiReservation?.Invoke(position); }
        catch (Exception) { turn = null; }
        // NONE, OR NOTHING (Codex review): a seat that runs a model always reserves something, and the host reads an unpriced seat as zero —
        // either is a turn nobody can show fits, so the hire stays dormant.
        if (turn is not { } reserves || reserves <= 0m)
            return $"TradeAgent could not price one turn of {position}'s seat, so it does not activate a seat nobody can show fits its day.";
        if ((hirerLaunch is { } launch ? Attempt(launch) : null) is not { ReservedCost: > 0m } hiring)
            return $"TradeAgent could not price the turn the activation wakes {hirer} for, so it does not commit two turns nobody can show fit the day.";
        return NoRoomFor([(position, reserves), (hirer, hiring.ReservedCost)],
            $"the two turns this activation wakes ({position}'s and {hirer}'s)");
    }

    /// <summary>
    /// WHY ONE TURN RESERVING <paramref name="reserves"/> DOES NOT FIT <paramref name="position"/>'S FUNDING CHAIN TODAY, or null where it fits:
    /// every unit the host's meter reads for it (<see cref="AiEnvelopes"/>, nearest first, ending at the root — the plan's
    /// day-total), today's spend, reservations and unmeasured charge plus that turn, against its envelope. No reading is a reason.
    /// </summary>
    internal string? NoRoomFor(string position, decimal reserves, string seat) => NoRoomFor([(position, reserves)], $"one turn of {seat}");

    /// <summary>
    /// THE SAME QUESTION FOR SEVERAL TURNS AT ONCE: each position's funding chain read as above, and on every unit (and ceiling) the
    /// chains share the turns that reach it summed — <paramref name="what"/> names them in the words.
    /// </summary>
    string? NoRoomFor(IReadOnlyList<(string Position, decimal Reserves)> turns, string what)
    {
        var reach = new Dictionary<(string Unit, string Ceiling), (UnitDay Day, decimal Reserves)>();
        foreach (var (position, reserves) in turns)
        {
            IReadOnlyList<UnitDay>? days;
            try { days = AiEnvelopes?.Invoke(position); }
            catch (Exception) { days = null; }
            if (days is null || days.Count == 0)
                return $"TradeAgent could not read the AI envelope of {position}'s unit today, so it does not commit a turn nobody can show fits.";
            foreach (var d in days)
                reach[(d.UnitId, d.Ceiling)] = reach.TryGetValue((d.UnitId, d.Ceiling), out var seen)
                    ? (seen.Day, seen.Reserves + reserves)
                    : (d, reserves);
        }
        foreach (var (d, reserves) in reach.Values)
        {
            if (d.Envelope is not { } envelope) continue;
            var committed = d.Spent + d.Reserved + d.UnmeasuredCharge;
            if (committed + reserves > envelope)
                return $"{OrgEnvelopes.NameOf(d.UnitId)} has {committed.ToString(CultureInfo.InvariantCulture)} of its "
                       + $"{envelope.ToString(CultureInfo.InvariantCulture)} ({d.Ceiling}) committed today, and {what} "
                       + $"{(turns.Count == 1 ? "reserves" : "reserve")} {reserves.ToString(CultureInfo.InvariantCulture)}.";
        }
        return null;
    }
}
