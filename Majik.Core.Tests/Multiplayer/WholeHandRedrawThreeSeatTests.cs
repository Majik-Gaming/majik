using Majik.Core.CardData;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class WholeHandRedrawThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Borrowed Knowledge", 1, OpponentWordings.TargetOpponent, 1)]
    public async Task EitherOpponentCanSupplyTheCountAndNeitherDiscards()
    {
        foreach (var chooseThird in new[] { false, true })
        {
            using var game = new TestGame(carol: new());
            var chosen = chooseThird ? game.Carol! : game.Bob;
            var expected = chooseThird ? 3 : 1;
            game.Place(game.Alice, "Mountain", ZoneType.Hand);
            game.Place(game.Bob, "Island", ZoneType.Hand);
            for (var i = 0; i < 3; i++)
            {
                game.Place(game.Carol!, "Mountain", ZoneType.Hand);
                game.Place(game.Alice, "Forest", ZoneType.Library);
            }
            var spell = game.Place(game.Alice, "Borrowed Knowledge", ZoneType.Hand);
            game.AddMana(game.Alice, "CCRW");
            game.Script(game.Alice).QueueMode(0);
            game.Script(game.Alice).QueueTargets([chosen]);
            var drawn = game.Record<CardDrawnEvent>();
            var discarded = game.Record<DiscardedEvent>();

            Assert.True(await game.CastAsync(game.Alice, spell));
            await game.ResolveAsync();

            var offered = Assert.Single(game.Script(game.Alice).TargetRequestsSeen).LegalCandidates;
            Assert.Equal(new object[] { game.Bob, game.Carol! }, offered);
            Assert.Same(game.Alice, Assert.Single(discarded).Player);
            Assert.Equal(1, game.Bob.Zones.Hand.Count);
            Assert.Equal(3, game.Carol!.Zones.Hand.Count);
            Assert.Equal(expected, drawn.Count);
            Assert.All(drawn, draw => Assert.Same(game.Alice, draw.Player));
        }
    }
}
