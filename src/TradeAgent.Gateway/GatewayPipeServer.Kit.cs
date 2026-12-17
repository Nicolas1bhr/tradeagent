using System.Globalization;
using TradeAgent.Core;
using TradeAgent.Core.Db;

namespace TradeAgent.Gateway;

/// <summary>
/// THE OWNER'S KIT, FOUND BY WORDS, FOR A SEAT THAT CANNOT OPEN IT (<c>U-kit-reach</c>): <c>kit-index</c>, beside <c>org-show</c> and behind the same
/// caller gate (<see cref="OrgVerbCaller"/>).
/// </summary>
public sealed partial class GatewayPipeServer
{
    /// <summary>The longest 'words' a <c>kit-index</c> takes; longer is refused, never cut.</summary>
    public const int KitWordsMax = 200;

    /// <summary>
    /// WHAT THE INSTALLED KIT'S INDEX HOLDS FOR THESE WORDS (<see cref="Kit.Lookup"/>) — kind, name and the owner's one-line description, and nothing
    /// else of the kit: no path, no file, no word of where he installed it from. Read through <see cref="TradingGateway.InstalledKit"/>, the one
    /// reader every grant of the kit goes through, so a kit changed after its install is searched by nobody, as it is given to nobody.
    ///
    /// <para><b>Bounded twice and never silently</b>, as the other lists are: at most <see cref="OrgListMax"/> entries and
    /// <see cref="ResearchLedger.MaxReadBytes"/> as the wire writes the whole answer; 'total' counts every match, 'cut' says what is left
    /// and 'next_after' continues it. An 'after' that is no entry of this list — another search's, or a kit replaced between two calls — is refused,
    /// never read as the start.</para>
    /// </summary>
    object KitIndex(AgentContext ctx, IpcRequest req)
    {
        OnlyDeclared(req, "kit-index searches the index of the owner's installed kit and nothing else: it opens no file, runs no tool and takes no path. Nothing was read.");
        OrgVerbCaller(ctx, Capability.Reads);
        var words = req.Str("words");
        if (words?.Length > KitWordsMax)
            throw new GatewayDeniedException(ErrorCode.INVALID_REQUEST,
                $"'words' holds {words.Length.ToString(CultureInfo.InvariantCulture)} characters, and a search takes at most "
                + $"{KitWordsMax.ToString(CultureInfo.InvariantCulture)}: name what you need in a few words. Nothing was read.");

        var state = Gateway.InstalledKit();
        if (state.Installed is not { } kit)
            // THE READER'S OWN WORDS NAME A FOLDER, and they are the owner's, on his Settings page: a seat is told the fact and no path.
            return new
            {
                installed = false,
                note = state.Empty
                    ? "No kit is installed: the owner has given the organisation no head-start tools or skills, so there is nothing to find. An executor "
                      + "still writes and runs programs of its own."
                    : "There is a kit and no seat is given it now: TradeAgent does not find it as the owner installed it, so nothing of it is "
                      + "read or run. He is told on his Settings page. An executor still writes and runs programs of its own."
            };

        var found = Kit.Lookup(kit.Index, words);
        var after = req.Str("after") is { Length: > 0 } id ? id : null;
        var from = 0;
        if (after is not null)
        {
            from = found.Entries.ToList().FindIndex(e => e.Id == after) + 1;
            if (from == 0)
                throw new GatewayDeniedException(ErrorCode.INVALID_REQUEST,
                    $"'{after}' is no entry of this list: pass an answer's 'next_after' with the same words it was given for. Nothing was read.");
        }

        var served = new List<object>();
        long spent = ReplyBytes(Answer(served, "bytes", new string('f', 96), found.Entries.Count)) + 64;
        string? cappedBy = null, last = null;
        foreach (var entry in found.Entries.Skip(from))
        {
            if (served.Count == OrgListMax) { cappedBy = "count"; break; }
            var row = new { kind = entry.Kind, name = entry.Entry.Name, description = entry.Entry.Description };
            var cost = ReplyBytes(row) + 1;
            if (served.Count > 0 && spent + cost > ResearchLedger.MaxReadBytes) { cappedBy = "bytes"; break; }
            spent += cost;
            served.Add(row);
            last = entry.Id;
        }
        return Answer(served, cappedBy, cappedBy is null ? null : last, found.Entries.Count - from - served.Count);

        object Answer(List<object> entries, string? capped, string? next, int left) => new
        {
            installed = true,
            kit = kit.Index.Name,
            kit_hash = kit.Hash[..12],
            holds = new { tools = kit.Index.Tools.Count, skills = kit.Index.Skills.Count },
            found = entries,
            total = found.Entries.Count,
            words_in_no_entry = found.Nowhere.Count == 0 ? null : found.Nowhere,
            words_in_most_entries = found.Everywhere.Count == 0 ? null : found.Everywhere,
            more = capped is not null,
            capped_by = capped,
            next_after = next,
            cut = capped is null ? null
                : $"The list is cut after {entries.Count.ToString(CultureInfo.InvariantCulture)} entries and {left.ToString(CultureInfo.InvariantCulture)} are "
                  + $"left: ask again with the same words and 'after' set to '{next}', or with fewer words that tell more.",
            note = (found.Entries.Count == 0
                       ? "No entry holds any of these words. Try others, or none to go through the whole index. "
                       : "")
                   + "Each line is the owner's own description of a tool or a skill, from the kit's index; TradeAgent has not checked what it claims. A "
                   + "tool runs in an executor's sealed workspace and nowhere else, by the name given here."
        };
    }
}
