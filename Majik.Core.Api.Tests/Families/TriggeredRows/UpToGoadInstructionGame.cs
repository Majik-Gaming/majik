using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class UpToGoadInstructionGame : TriggerInstructionGame
{
    internal const string Fixed = "goad up to two target creatures";
    private const string TargetName = "Fixture Goad Target";

    internal override string Id => "up-to-goad";
    internal override IReadOnlyList<string> Words => ["goad up to one target creature", Fixed, "goad up to one target creature you don't control",
        "goad up to two target creatures an opponent controls"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var foe = Opponents(game, you)[0];
        var targets = Enumerable.Range(0, 3)
            .Select(_ => game.Place(foe, new Creature(TargetName, "", 1, 4))).ToArray();
        var maximum = Number(words);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, maximum), (request.MinTargets, request.MaxTargets));
            return targets.Take(maximum).Cast<object>().ToArray();
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words) => times =>
    {
        var targets = Opponents(game, you)[0].Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(creature => creature.Name == TargetName).ToArray();
        Assert.Equal(3, targets.Length);
        var maximum = Number(words);
        Assert.All(targets.Take(maximum), target => Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target)));
        Assert.All(targets.Skip(maximum), target => Assert.False(game.Game.IsGoadedBy(you, target)));
    };
}
