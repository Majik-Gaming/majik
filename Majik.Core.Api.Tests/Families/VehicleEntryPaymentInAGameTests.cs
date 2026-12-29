using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class VehicleEntryPaymentInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task SubwayTrainAsksForGreenAsItsEntryTriggerResolves(int seats, bool pay)
    {
        using var game = Table.New(atLeast: seats);
        var you = game.Alice;
        var train = game.Place(you, "Subway Train", ZoneType.Hand);
        var land = game.Place(you, "Forest", ZoneType.Library);
        var unrelated = game.Place(you, "Shock", ZoneType.Library);
        game.AddMana(you, "CC");
        var log = new DecisionLog();
        log.Attach(game.Game);
        game.Script(you).QueueYesNo(pay);
        game.Script(you).QueueLibraryPick(cards =>
        {
            Assert.Contains(land, cards);
            Assert.DoesNotContain(unrelated, cards);
            return land;
        });
        var revealed = game.Record<CardRevealedEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();

        Assert.True(await game.CastAsync(you, train));
        Assert.Empty(log.Entries.Select(entry => entry.Decision).OfType<YesNo>());
        Assert.True(you.ManaPool.IsEmpty);
        // CR 603.3, 608.2d: the price belongs to the resolving trigger, so the mana can come after the cast.
        game.AddMana(you, "G");
        await game.ResolveAsync();

        var asked = Assert.Single(log.Entries.Select(entry => entry.Decision).OfType<YesNo>());
        Assert.Same(you, asked.Offer!.Payer);
        Assert.Equal("{G}", asked.Offer.Mana.ToBraceString());
        Assert.Equal(pay ? ZoneType.Hand : ZoneType.Library, land.Zone);
        Assert.Equal(ZoneType.Library, unrelated.Zone);
        Assert.Equal(pay ? 0 : 1, you.ManaPool.Total);
        if (pay)
        {
            Assert.Same(land, Assert.Single(revealed, entry => entry.Viewers is null).Card);
            Assert.Same(you, Assert.Single(shuffled).Player);
        }
        else
        {
            Assert.DoesNotContain(revealed, entry => entry.Viewers is null);
            Assert.Empty(shuffled);
        }
    }
}
