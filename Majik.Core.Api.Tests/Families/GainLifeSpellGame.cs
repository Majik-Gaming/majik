using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The games of the gain-life row: whoever controls the spell gains the life and nobody else (CR 109.5, 119.3).</summary>
internal sealed class GainLifeSpellGame : BoardSpellGame
{
    internal override string Row => "gain-life";
    internal override string Words => "you gain 5 life";
    internal override IEnumerable<string> OtherWords => ["you gain 0 life", "you gain X life", "target player gains 5 life"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var life = int.Parse(words.Split(' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        var expected = game.Players.ToDictionary(p => p, p => p.LifeTotal + casters.Count(caster => caster == p) * life);
        return new(() => string.Join(",", game.Players.Select(p => p.LifeTotal)), string.Join(",", game.Players.Select(p => expected[p])));
    }
}
