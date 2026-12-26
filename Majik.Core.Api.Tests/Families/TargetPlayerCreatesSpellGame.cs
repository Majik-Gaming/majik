using Majik.Core.Players;
using Majik.Core.Cards;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TargetPlayerCreatesSpellGame : BoardSpellGame
{
    internal const string Partition = "target-player-creates";
    internal override string Row => Partition;
    internal override string Words => "target player creates a Treasure token";
    internal override IEnumerable<string> OtherWords =>
        ["target player creates a tapped Treasure token", "target player creates a 2/2 black Zombie creature token",
            "target player creates a Treasure tokens", "target player creates X Treasure tokens",
            "target player creates a token that's a copy of target creature", "target player investigates",
            "each player creates a Treasure token", "target player creates a Wicked Role token"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var parts = words.Split(' ');
        var count = Array.IndexOf(new[] { "a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten" },
            parts[3]) + 1;
        if (parts[3] == "an") count = 1;
        var name = string.Join(' ', parts[4..^1]) + " Token";
        var one = $"{name}:{foe.Name}:{foe.Name}";
        return new(() => string.Join(' ', game.Players.SelectMany(p => p.Zones.Battlefield.GetCards())
            .OfType<Permanent>().Where(c => c.IsToken).Select(c => $"{c.Name}:{c.Owner?.Name}:{c.Controller?.Name}")),
            string.Join(' ', Enumerable.Repeat(one, count * casters.Count)))
        {
            Chosen = [foe],
            Named = [.. game.Players],
        };
    }
}
