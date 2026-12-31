using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class UpToGoadInstructionGame : TriggerInstructionGame
{
    internal const string Fixed = "goad up to two target creatures";
    internal const string PlayerGroup = "goad each creature target player controls";
    private const string TargetName = "Fixture Goad Target";

    internal override string Id => "up-to-goad";
    internal override IReadOnlyList<string> Words => ["goad up to one target creature", Fixed, "goad up to one target creature you don't control",
        "goad up to two target creatures an opponent controls"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words)
    {
        var foe = Opponents(game, you)[0];
        if (words == PlayerGroup)
        {
            game.Place(you, new Creature(TargetName, "", 1, 4));
            for (var i = 0; i < 2; i++) game.Place(foe, new Creature(TargetName, "", 1, 4));
            game.Script(you).OtherTargets = request =>
            {
                Assert.Equal((1, 1), (request.MinTargets, request.MaxTargets));
                Assert.Contains(foe, request.LegalCandidates);
                Assert.Contains(you, request.LegalCandidates);
                return [foe];
            };
            return;
        }
        var targets = Enumerable.Range(0, 3)
            .Select(_ => game.Place(foe, new Creature(TargetName, "", 1, 4))).ToArray();
        var maximum = Number(words);
        game.Script(you).OtherTargets = request =>
        {
            Assert.Equal((0, maximum), (request.MinTargets, request.MaxTargets));
            return targets.Take(maximum).Cast<object>().ToArray();
        };
    }

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var before = game.Script(you).TargetRequestsSeen.Count;
        return times =>
        {
            var targets = Opponents(game, you)[0].Zones.Battlefield.CardsView.OfType<Permanent>()
                .Where(creature => creature.Name == TargetName).ToArray();
            if (words == PlayerGroup)
            {
                Assert.Equal(times, game.Script(you).TargetRequestsSeen.Count - before);
                Assert.Equal(2, targets.Length);
                Assert.All(targets, target => Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target)));
                var yours = Assert.Single(you.Zones.Battlefield.CardsView.OfType<Permanent>(), creature => creature.Name == TargetName);
                Assert.False(game.Game.IsGoadedBy(you, yours));
                return;
            }
            Assert.Equal(3, targets.Length);
            var maximum = Number(words);
            Assert.All(targets.Take(maximum), target => Assert.Equal(times > 0, game.Game.IsGoadedBy(you, target)));
            Assert.All(targets.Skip(maximum), target => Assert.False(game.Game.IsGoadedBy(you, target)));
        };
    }
}
