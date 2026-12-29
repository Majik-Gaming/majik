using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class CreatureGrowthCardsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PeltCollectorChecksBothEventsAndContinuallyChecksForTrample(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var source = (Permanent)game.Place(game.Alice, "Pelt Collector");
        game.Enter(game.Alice, "Memnite");
        game.Enter(game.Alice, "Wall of Wood");
        game.Enter(game.Bob, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(0, Count(source));

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, Count(source));
        game.Leave(game.Place(game.Alice, "Hill Giant"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(2, Count(source));
        Assert.False(source.HasEffectiveKeyword("Trample"));

        game.Leave(game.Place(game.Alice, "Colossal Dreadmaw"), ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(3, Count(source));
        Assert.True(source.HasEffectiveKeyword("Trample"));
        CountersService.Remove(source, CounterType.PlusOnePlusOne);
        Assert.False(source.HasEffectiveKeyword("Trample"));
    }

    [Fact]
    public async Task PeltCollectorSeesALargerCreatureDieAtTheSameTime()
    {
        using var game = new TestGame();
        var source = (Permanent)game.Place(game.Alice, "Pelt Collector");
        var other = game.Place(game.Alice, "Grizzly Bears");
        game.Services.Zones.MoveCardsTo([new ZoneMove(source, ZoneType.Graveyard, game.Alice),
            new ZoneMove(other, ZoneType.Graveyard, game.Alice)]);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());
        await game.ResolveAsync();
        Assert.Equal(0, Count(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ExperimentOneUsesItsEvolveCountersToRegenerate(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var source = (Permanent)game.Place(game.Alice, "Experiment One");
        var regenerate = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var cost = Assert.Single(regenerate.Costs);
        game.SetTurn(game.Alice);
        Assert.False(cost.CanPay(game.Alice));

        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Equal(1, Count(source));
        Assert.False(cost.CanPay(game.Alice));
        game.Enter(game.Alice, "Hill Giant");
        await game.ResolveAsync();
        Assert.Equal(2, Count(source));
        Assert.True(await game.ActivateAsync(game.Alice, regenerate));
        await game.ResolveAsync();
        Assert.Equal(0, Count(source));
        Assert.Equal(1, source.RegenerationShieldCount);
    }

    [Fact]
    public async Task TheRadstagCopyHasNoCountersAndItsEntryCanEvolveAnotherCreature()
    {
        using var game = new TestGame();
        var radstag = (Permanent)game.Place(game.Alice, "Watchful Radstag");
        var raptor = (Permanent)game.Place(game.Alice, "Cloudfin Raptor");
        var hulkling = (Permanent)game.Place(game.Alice, "Hulkling, Burgeoning Bruiser");
        var evolved = game.Record<CreatureEvolvedEvent>();

        game.Enter(game.Alice, "Hill Giant");
        await game.ResolveAsync();

        var copy = Assert.IsAssignableFrom<Permanent>(Assert.Single(game.Alice.Zones.Battlefield.CardsView,
            card => card is Permanent { IsToken: true } && card.Name == radstag.Name));
        Assert.Equal(1, Count(radstag));
        Assert.Equal(0, Count(copy));
        Assert.Equal(2, Count(raptor));
        Assert.Equal(1, Count(hulkling));
        Assert.DoesNotContain(evolved, occurrence => occurrence.Creature == hulkling);
    }

    private static int Count(Permanent source) => source.Counters.Count(CounterType.PlusOnePlusOne);
}
