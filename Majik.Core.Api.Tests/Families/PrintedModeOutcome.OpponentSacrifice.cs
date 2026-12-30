using FluentAssertions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private bool FollowOpponentSacrifice(string words)
    {
        const string prefix = "Each opponent sacrifices ";
        const string suffix = " of their choice";
        if (!words.StartsWith(prefix, StringComparison.Ordinal) || !words.EndsWith(suffix, StringComparison.Ordinal))
            return false;
        // "a nontoken creature", "a creature token", "an artifact", "a creature with flying", "a permanent".
        var noun = words[prefix.Length..^suffix.Length];
        noun = noun[(noun.IndexOf(' ', StringComparison.Ordinal) + 1)..];
        var nontoken = noun.StartsWith("nontoken ", StringComparison.Ordinal);
        if (nontoken) noun = noun["nontoken ".Length..];
        var token = noun.EndsWith(" token", StringComparison.Ordinal);
        if (token) noun = noun[..^" token".Length];
        foreach (var player in _game.Players.Where(player => player != You))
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
