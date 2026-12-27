using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ConditionalGoadPairInstructionGame : TriggerInstructionGame
{
    private const string TargetName = "Fixture Goaded Opponent";

    internal override string Id => "conditional-goad-pair";

    internal override IReadOnlyList<string> Words =>
    [
        ConditionalGoadPairInAGameTests.Words,
        "choose target creature an opponent controls. This creature and that creature are goaded for as long as you control this creature",
    ];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var target = game.Place(Opponents(game, you)[0], new Creature(TargetName, "", 1, 4));
        game.Script(you).QueueTargets([target]);
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => times =>
    {
        var target = Opponents(game, you)[0].Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(creature => creature.Name == TargetName);
        Assert.Equal(times > 0, game.Game.IsGoadedBy(you, source));
        Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target));
    };
}
