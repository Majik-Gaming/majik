using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BattlefieldGraveyardReturnInAGameTests
{
    [Theory]
    [InlineData(2, ZoneType.Hand)]
    [InlineData(2, ZoneType.Library)]
    [InlineData(4, ZoneType.Hand)]
    [InlineData(4, ZoneType.Library)]
    public async Task ANewGraveyardArrivalDoesNotInheritAnEarlierDeath(int seats, ZoneType detour)
    {
        using var game = NewGame(seats);
        var stale = game.Place(game.Alice, "Grizzly Bears");
        var eligible = game.Place(game.Alice, "Hill Giant");
        await Move(game, stale, ZoneType.Graveyard);
        await Move(game, eligible, ZoneType.Graveyard);
        await Move(game, stale, detour);
        await Move(game, stale, ZoneType.Graveyard);

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, eligible.Zone);
        Assert.Equal(ZoneType.Graveyard, stale.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheReturningCreaturesSeeEachOtherEnter(int seats)
    {
        using var game = NewGame(seats);
        var first = game.Place(game.Alice, "Soul Warden");
        var second = game.Place(game.Alice, "Soul Warden");
        await Move(game, first, ZoneType.Graveyard);
        await Move(game, second, ZoneType.Graveyard);
        var life = game.Alice.LifeTotal;

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, first.Zone);
        Assert.Equal(ZoneType.Battlefield, second.Zone);
        Assert.Equal(life + 2, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public static async Task ExileReplacement(int seats)
    {
        using var game = NewGame(seats);
        await ScenarioKit.PutReplacement(game, game.Bob, ScenarioKit.GraveyardReplacement);
        var creature = game.Place(game.Alice, "Hill Giant");
        await Move(game, creature, ZoneType.Graveyard);
        Assert.Equal(ZoneType.Exile, creature.Zone);
        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, creature.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenCreatureAndAuraReturnToTheOwner(int seats)
    {
        using var game = NewGame(seats);
        var creature = ScenarioKit.Steal(game, game.Alice, game.Bob, "Hill Giant");
        var host = game.Place(game.Alice, "Grizzly Bears");
        var aura = await ScenarioKit.Cast(game, game.Alice, "Pacifism", "1W", host);
        await game.ResolveAsync();
        await Move(game, creature, ZoneType.Graveyard);
        await Move(game, aura, ZoneType.Graveyard);
        game.Script(game.Alice).QueueChoice(_ => [host]);

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await game.ResolveAsync();

        Assert.Same(game.Alice, creature.Controller);
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Same(host, Assert.IsAssignableFrom<Permanent>(aura).AttachedTo);
    }

    [Theory, SecondEffectCase]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ReclaimAndMillInResponseChangeTheReturningGroup(int seats)
    {
        using var game = NewGame(seats);
        var stale = game.Place(game.Alice, "Grizzly Bears");
        var recent = game.Place(game.Alice, "Hill Giant");
        ScenarioKit.Leave(game, stale);
        ScenarioKit.Leave(game, recent);

        await ScenarioKit.Cast(game, game.Alice, "Faith's Reward", "3W");
        await ScenarioKit.Cast(game, game.Bob, "Thought Scour", "U", game.Alice);
        await ScenarioKit.Cast(game, game.Alice, "Reclaim", "G", stale);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, stale.Zone);
        Assert.Equal(ZoneType.Battlefield, recent.Zone);
    }

    private static ValueTask Move(TestGame game, ICard card, ZoneType to) =>
        game.Services.Zones.MoveCardToAsync(card, to, ResolutionContext.For(game.Alice, null, game.Context(), chosenTargets: null));

    private static TestGame NewGame(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }
}
