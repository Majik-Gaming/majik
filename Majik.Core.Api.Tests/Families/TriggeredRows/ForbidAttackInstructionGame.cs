using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ForbidAttackInstructionGame : TriggerInstructionGame
{
    private const string Attacker = "Fixture Shield Attacker";

    internal override string Id => "forbid-attack";

    internal override IReadOnlyList<string> Words => ["until your next turn, creatures can't attack you"];

    internal override void Arrange(TestGame game, Player you, Permanent source, string head, string words) =>
        game.Place(Opponents(game, you)[0], new Creature(Attacker, "", 2, 2));

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var attacker = Opponents(game, you)[0].Zones.Battlefield.CardsView.OfType<Permanent>().Single(p => p.Name == Attacker);
        return times =>
        {
            Assert.Equal(times > 0, game.Services.Effects.ForbiddenAttack(attacker, you) is not null);
            foreach (var other in Opponents(game, you))
                Assert.Null(game.Services.Effects.ForbiddenAttack(attacker, other));
        };
    }
}
