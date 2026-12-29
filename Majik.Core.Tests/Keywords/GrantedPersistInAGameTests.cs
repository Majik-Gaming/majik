using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Targeting;
using Majik.Core.Tests.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Keywords;

public sealed class GrantedPersistInAGameTests
{
    [Fact]
    public async Task StaticGrantReturnsABorrowedCreatureToItsOwner()
    {
        using var game = new TestGame(carol: new());
        var granter = CardDefinition.Creature("Fixture persist granter", "{3}", 3, 3)
            .WithAbility(new StaticKeywordGrant(
                ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl & ObjectFilter.Other, "Persist"));
        game.Place(game.Alice, (Creature)DefinitionBuild.Build(granter, game.Alice));
        var bearer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        bearer.ChangeController(game.Alice);

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bearer.Zone);
        Assert.Same(game.Bob, bearer.Controller);
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TimedGrantAndUndyingEachTriggerButReturnOnlyTheOriginalObject(bool stacked)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var bearer = (Permanent)game.Place(game.Alice, "Young Wolf");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(bearer, "Persist"));

        game.Leave(bearer, ZoneType.Graveyard);
        if (stacked) game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);

        var occurrences = stacked
            ? game.Services.Stack.GetAll().OfType<TriggeredAbility>()
            : game.Services.Triggers.WaitingOrDelayed.OfType<TriggeredAbility>();
        Assert.Equal(new[] { "Persist", "Undying" }, occurrences.Select(t => t.KeywordName).Order());

        using var copy = new GameCopy(game, withStack: stacked);
        Assert.True(copy.Sandbox.State.IsComplete);
        await copy.ResolveAsync();
        var result = copy.Of(bearer);
        Assert.Equal(ZoneType.Battlefield, result.Zone);
        Assert.Equal(1, result.Counters.Total);
        Assert.Equal(ZoneType.Graveyard, bearer.Zone);
    }

    [Fact]
    public async Task ATokenWithPersistTriggersAndCannotReturn()
    {
        using var game = new TestGame();
        var spec = new TokenFactory.TokenSpec(2, 2, [CardSubtype.Beast], Keywords: ["Persist"]);
        var token = TokenFactory.CreateOnBattlefield(spec, game.Alice, game.Services.Zones);
        game.Leave(token, ZoneType.Graveyard);

        Assert.Equal("Persist", Assert.IsType<TriggeredAbility>(
            Assert.Single(game.Services.Triggers.WaitingOrDelayed)).KeywordName);
        await game.ResolveAsync();

        Assert.False(token.IsPresentOnBattlefield);
        Assert.Empty(game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task KitchenFinksGainsLifeOnFirstEntryAndOnItsSinglePersistReturn()
    {
        using var game = new TestGame();
        var you = game.Alice;
        var life = you.LifeTotal;
        var finks = (Permanent)await game.EnterAsync(you, "Kitchen Finks");
        await game.ResolveAsync();
        Assert.Equal(life + 2, you.LifeTotal);

        game.Leave(finks, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(life + 4, you.LifeTotal);
        Assert.Equal(ZoneType.Battlefield, finks.Zone);
        Assert.Equal(1, finks.Counters.Count(CounterType.MinusOneMinusOne));

        game.Leave(finks, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(life + 4, you.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, finks.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenApparitionsPumpDoesNotFollowItsPersistReturn(int seats)
    {
        var fourth = seats == 4 ? new TestSeat() : null;
        using var game = new TestGame(carol: fourth, dave: fourth);
        var bearer = (Permanent)game.Place(game.Alice, "Restless Apparition");
        var old = bearer.Ref;
        bearer.ChangeController(game.Bob);
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "WWW");
        var pump = Assert.Single(bearer.Abilities.OfType<ActivatedAbility>());
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.ActivateAbility(pump, [])));

        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.NotEqual(old, bearer.Ref);
        Assert.Same(game.Alice, bearer.Controller);
        Assert.Equal(ZoneType.Battlefield, bearer.Zone);
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(1, bearer.GetEffectivePower());
    }

    [Fact]
    public async Task APlusCounterCancelsThePersistCounterBeforeTheNextDeath()
    {
        using var game = new TestGame();
        var bearer = (Permanent)game.Place(game.Alice, "Safehold Elite");
        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));

        CountersService.Add(bearer, CounterType.PlusOnePlusOne);
        await game.ResolveAsync();
        Assert.Equal(0, bearer.Counters.Total);
        game.Leave(bearer, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, bearer.Zone);
        Assert.Equal(1, bearer.Counters.Count(CounterType.MinusOneMinusOne));
    }
}
