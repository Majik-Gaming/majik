using FluentAssertions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class PrintedModeOutcome
{
    private bool FollowOpponentSacrifice(string words)
    {
        const string prefix = "Each opponent sacrifices a nontoken ";
        const string suffix = " of their choice";
        if (!words.StartsWith(prefix, StringComparison.Ordinal) || !words.EndsWith(suffix, StringComparison.Ordinal))
            return false;
        var nouns = words[prefix.Length..^suffix.Length].Split(" or ");
        foreach (var player in _game.Players.Where(player => player != You))
        {
            var expected = _rows.Where(row => row.Owner == player && row.Zone == ZoneType.Battlefield
                && row.Token.Length == 0 && nouns.Any(noun => noun == "permanent" || row.Is(noun))).ToArray();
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
