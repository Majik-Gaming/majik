using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Each spell's controller loses half of the life they have as it resolves, rounded up (CR 107.1a, 119.3); nobody
/// else loses any.</summary>
internal sealed class LoseHalfYourLifeSpellGame : BoardSpellGame
{
    private const int Odd = 13;

    internal override string Row => "lose-half-your-life";
    internal override string Words => "you lose half your life, rounded up";
    internal override IEnumerable<string> OtherWords =>
        ["you lose half your life, rounded down", "each opponent loses half their life, rounded up"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        foreach (var seat in game.Players) seat.LoseLife(seat.LifeTotal - Odd);
        var expected = game.Players.ToDictionary(seat => seat, _ => Odd);
        foreach (var caster in casters) expected[caster] -= (expected[caster] + 1) / 2;
        return new(
            () => string.Join(",", game.Players.Select(seat => seat.LifeTotal)),
            string.Join(",", game.Players.Select(seat => expected[seat])));
    }
}
