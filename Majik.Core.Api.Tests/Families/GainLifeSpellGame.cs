using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The gain-life row changes the life of the spell's named players (CR 109.5, 119.3).</summary>
internal sealed class GainLifeSpellGame : BoardSpellGame
{
    internal override string Row => "gain-life";
    internal override bool SharesItsBoardWithMutants => true;
    internal override string Words => "you gain 5 life";
    internal override IEnumerable<string> OtherWords =>
        ["you gain 0 life", "you gain X life", "target player gains 7 life",
            "each player gains 4 life", "target player gains 5 life and draws a card"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        // CR 107.3a: the game announces its own X.
        var instruction = new InstructionGame(words.Replace(" X life", $" {X} life", StringComparison.Ordinal));
        var expected = game.Players.Select(seat => seat.LifeTotal
            + casters.Sum(caster => instruction.LifeDelta(caster, seat, foe)));
        return new(() => string.Join(",", game.Players.Select(seat => seat.LifeTotal)), string.Join(",", expected))
        {
            Chosen = instruction.TargetsPlayer ? [foe] : [],
            Named = instruction.TargetsPlayer ? [.. game.Players.Where(seat => !instruction.TargetsOpponent || seat != casters[0])] : null,
        };
    }
}
