using FluentAssertions;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    /// <summary>"[who] sacrifices a [kind] of their choice" (CR 701.21a): each named player gives the first of theirs that
    /// is of the kind, chosen from exactly those, and nothing where they have none.</summary>
    private bool FollowSacrifice(string words, IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> offered,
        ref int slot)
    {
        const string suffix = " of their choice";
        const string verb = " sacrifices ";
        var at = words.IndexOf(verb, StringComparison.Ordinal);
        if (at < 0 || !words.EndsWith(suffix, StringComparison.Ordinal)) return false;
        var who = words[..at];
        if (who is not ("Each player" or "Each opponent" or "Target player" or "Target opponent")) return false;
        // "a nontoken creature", "a creature token", "an artifact", "a creature with flying", "a permanent".
        var noun = words[(at + verb.Length)..^suffix.Length];
        noun = noun[(noun.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        var nontoken = noun.StartsWith("nontoken ", StringComparison.Ordinal);
        if (nontoken) noun = noun["nontoken ".Length..];
        var token = noun.EndsWith(" token", StringComparison.Ordinal);
        if (token) noun = noun[..^" token".Length];
        IReadOnlyList<Player> named = who switch
        {
            "Each player" => _game.Players,
            "Each opponent" => [.. _game.Players.Where(player => player != You)],
            _ => [PickPlayer(picks, offered, ref slot, opponentOnly: who == "Target opponent")],
        };
        foreach (var player in named)
        {
            var expected = _rows.Where(row => row.Owner == player && row.Zone == ZoneType.Battlefield
                && (!nontoken || row.Token.Length == 0) && (!token || row.Token.Length > 0) && Names(noun, row)).ToArray();
            var chosen = expected.FirstOrDefault();
            if (chosen is null) continue;
            _game.Script(player).QueueChoice(options =>
            {
                options.Should().BeEquivalentTo(expected.Select(row => row.Live));
                return [chosen.Live!];
            });
            chosen.Zone = ZoneType.Graveyard;
        }
        return true;
    }
}
