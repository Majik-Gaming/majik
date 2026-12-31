using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
[OwnCardRows("checks the three earlier flying-sweep cards still have one reader")]
public sealed partial class FixedGroupDamageInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MagmaGiantHitsTheEntireTableBeforeCreaturesDie(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var giant = (Permanent)PutGenerated(game, "Magma Giant");
        var bear = game.Place(game.Bob, "Grizzly Bears");
        var secondBear = game.Place(game.Alice, "Grizzly Bears");
        var survivor = (Permanent)game.Place(game.Bob, "Hill Giant");
        var receipts = game.Record<DamageDealtEvent>();
        var deaths = new List<(CardMovedEvent Move, int Hits)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if ((move.DepartedCard == bear || move.DepartedCard == secondBear) && move.ToZone == ZoneType.Graveyard)
                deaths.Add((move, receipts.Count));
        });

        game.AddMana(game.Alice, "RRRRRRR");
        Assert.True(await game.CastAsync(game.Alice, giant));
        await game.ResolveAsync();

        Assert.All(game.Players, player => Assert.Equal(18, player.LifeTotal));
        Assert.Equal((2, 2), (giant.MarkedDamage, survivor.MarkedDamage));
        Assert.Equal(ZoneType.Graveyard, bear.Zone);
        Assert.Equal(ZoneType.Graveyard, secondBear.Zone);
        Assert.Equal(2, deaths.Count);
        Assert.NotNull(deaths[0].Move.Simultaneous);
        Assert.Same(deaths[0].Move.Simultaneous, deaths[1].Move.Simultaneous);
        Assert.All(deaths, death => Assert.Equal(seats + 4, death.Hits));
        Assert.Equal(seats + 4, receipts.Count);
        Assert.All(receipts, hit => Assert.Equal(2, hit.Amount));
    }

    private static Card PutGenerated(TestGame game, string name)
    {
        var result = DefinitionGenerator.GenerateReplacing(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.Empty(result.Refusals);
        var card = Assert.IsType<GeneratedCard>(result.Card);
        return game.Place(game.Alice,
            Assert.IsAssignableFrom<Card>(DefinitionBuild.Build(card.Definition, game.Alice)), ZoneType.Hand);
    }
}
