using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MillThenTakeInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task WastefulHarvestFindsOnlyTheNewBatchInItsPublicDestination(int seats, bool exile)
    {
        const string name = "Wasteful Harvest";
        var reading = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(reading.Card is not null, string.Join("; ", reading.Refusals));
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(alice: new(Deck: ["Grizzly Bears", "Lightning Bolt", "Lightning Bolt"]),
            definitions: new Dictionary<string, CardDefinition> { [name] = reading.Card!.Definition });
        var old = game.Place(game.Alice, "Memnite", ZoneType.Graveyard);
        var batch = game.Alice.Zones.Library.CardsView.ToArray();
        if (exile) game.Place(game.Bob, "Leyline of the Void");
        var events = game.Record<KeywordActionEvent>();
        var offered = false;
        game.Script(game.Alice).QueueFromRevealed((revealed, eligible) =>
        {
            offered = true;
            Assert.Equal(batch, revealed);
            Assert.Same(batch[0], Assert.Single(eligible));
            Assert.All(batch, card => Assert.Equal(exile ? ZoneType.Exile : ZoneType.Graveyard, card.Zone));
            return eligible[0];
        });

        await ScenarioKit.Cast(game, game.Alice, name, "2G");
        await game.ResolveAsync();

        Assert.True(offered);
        Assert.Single(events);
        Assert.Equal(ZoneType.Hand, batch[0].Zone);
        Assert.Equal(ZoneType.Graveyard, old.Zone);
        Assert.False(game.Alice.HasLost);
    }
}
