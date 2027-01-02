using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TapOrUntapSpellGame : BoardSpellGame
{
    internal override string Row => "tap-or-untap";
    internal override string Words => "you may tap or untap target permanent";
    internal override bool SharesItsBoardWithMutants => true;
    internal override IEnumerable<string> OtherWords =>
        ["tap target permanent", "untap target permanent", "you may tap or untap up to one target permanent"];

    private protected override Board Arrange(TestGame game, IReadOnlyList<Player> casters, Player foe, string words)
    {
        var board = TapSpellBoard.Of(game, casters, foe, "tap " + words["you may tap or untap ".Length..]);
        var questions = 0;
        foreach (var caster in casters)
            game.Script(caster).QueueChoice(options =>
            {
                questions++;
                return [options.FirstOrDefault(option => Equals(option, "Tap")) ?? "Do nothing"];
            });
        return board with
        {
            Observe = () => $"{board.Observe()}; choices:{questions}",
            Expected = $"{board.Expected}; choices:{casters.Count}",
        };
    }
}
