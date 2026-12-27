using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardData;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class AttackedPlayerRewardThreeSeatTests
{
    [Theory]
    [ThreeSeatCase("Curse of Opulence", 2, OpponentWordings.EachOpponent, CardSubtype.Gold)]
    [ThreeSeatCase("Curse of Disturbance", 2, OpponentWordings.EachOpponent, CardSubtype.Zombie)]
    public async Task AnAttackingThirdSeatGetsItsOwnToken(string name, CardSubtype tokenType)
    {
        using var game = new TestGame(carol: new());
        var curse = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        game.AddMana(game.Alice, curse.ManaCost);
        Assert.True(await game.CastAsync(game.Alice, curse, game.Bob));
        await game.ResolveAsync();
        Assert.Same(game.Bob, curse.Enchanted);

        game.Place(game.Carol, "Island", ZoneType.Library);
        var attacker = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        attacker.ClearSummoningSickness();
        game.Script(game.Carol).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        await game.RunTurnAsync(game.Carol);

        foreach (var creator in new[] { game.Alice, game.Carol })
        {
            var token = Assert.Single(creator.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
            Assert.Contains(tokenType, token.Subtypes);
            Assert.Same(creator, token.Owner);
            Assert.Same(creator, token.Controller);
        }

        Assert.DoesNotContain(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken);
    }
}
