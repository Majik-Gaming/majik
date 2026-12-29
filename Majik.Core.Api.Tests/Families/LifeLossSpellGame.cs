using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class LifeLossSpellGame : BoardSpellGame
{
    internal override string Row => "lose-life";
    internal override string Words => "target player loses 2 life";
    internal override IEnumerable<string> OtherWords =>
        ["target player loses 3 life", "target opponent loses 2 life", "you lose 2 life", "target player loses life"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        OpponentDamageSpellGame.LifeBoard(game, casters, foe, words);

    internal override bool SharesItsBoardWithMutants => true;
}

internal sealed class OpponentDamageSpellGame : BoardSpellGame
{
    internal override string Row => "opponent-damage";
    internal const string Source = "Shared spell fixture";
    internal override string Words => Source + " deals 3 damage to each opponent";
    internal override IEnumerable<string> OtherWords =>
        [Source + " deals 5 damage to each opponent", Source + " deals 3 damage to each player"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words) =>
        LifeBoard(game, casters, foe, words);

    internal override bool SharesItsBoardWithMutants => true;

    internal static Board LifeBoard(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var instruction = new InstructionGame(words);
        string Life(Func<Player, int> total) => string.Join(" ", game.Players.Select(total));
        return new(() => Life(seat => seat.LifeTotal),
            Life(seat => seat.LifeTotal + casters.Where(caster => !instruction.TargetsOpponent || caster != foe)
                .Sum(caster => instruction.LifeDelta(caster, seat, foe))))
        {
            Chosen = instruction.TargetsPlayer ? [foe] : [],
            Named = !instruction.TargetsPlayer ? null
                : [.. game.Players.Where(seat => !instruction.TargetsOpponent || seat != casters[0])],
        };
    }
}
