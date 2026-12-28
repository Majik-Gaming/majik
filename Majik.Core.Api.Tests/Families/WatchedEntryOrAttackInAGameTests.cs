using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEntryOrAttackInAGameTests
{
    private const string Janice = "Janice Rand, Essential Aide";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Janice, 0)]
    [Validates(Janice, 1)]
    public async Task ItsOwnCommanderEntryPutsTheCounterBeforeRevealingAndPuttingTheFirstLand(int seats)
    {
        var opponent = new TestSeat(Commanders: ["Isamaru, Hound of Konda"]);
        using var game = new TestGame(new TestSeat(Deck: ["Grizzly Bears", "Forest", "Island"], Commanders: [Janice]),
            opponent, seats == 4 ? opponent : null, format: GameFormat.Commander, dave: seats == 4 ? opponent : null);
        var janice = (Permanent)game.CommandersOf(game.Alice).Single();
        var library = game.Alice.Zones.Library.CardsView.ToArray();
        var reveals = game.Record<CardRevealedEvent>();
        var countersAtReveal = new List<int>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ => countersAtReveal.Add(janice.Counters.Count(CounterType.PlusOnePlusOne)));

        Assert.Equal((3, 3), janice.PrintedPowerToughness);
        game.AddMana(game.Alice, "{3}{G}");
        Assert.True(await game.CastAsync(game.Alice, janice));
        await game.ResolveAsync();

        Assert.Equal(1, janice.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(library[..2], reveals.Select(reveal => reveal.Card));
        Assert.Equal(new[] { 1, 1 }, countersAtReveal);
        var land = Assert.IsAssignableFrom<Permanent>(library[1]);
        Assert.True(land.IsPresentOnBattlefield);
        Assert.True(land.IsTapped);
        Assert.Equal(new[] { library[2], library[0] }, game.Alice.Zones.Library.CardsView);
    }
}
