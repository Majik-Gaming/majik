using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.RingTemptationGames;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What a designation survives, and what ends it (CR 701.54a, b, e).</summary>
public sealed class RingBearerChangesInAGameTests
{
    [Fact]
    public async Task Rule701_54b_ACopyOfTheBearerIsNeitherTheBearerNorLegendary()
    {
        using var game = new TestGame();
        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        await Tempt(game, game.Alice);

        var copy = await Copy(game, bear);
        game.CheckStateBasedActions();

        Assert.True(Legendary(bear));
        Assert.False(Legendary(copy));
        Assert.Same(bear, game.Alice.Ring?.RingBearer);
        Assert.Equal(ZoneType.Battlefield, bear.Zone);
        Assert.Equal(ZoneType.Battlefield, copy.Zone);
    }

    [Fact]
    public async Task Rule704_5j_ABearerMeetsTheLegendRuleWithItsNamesake()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.Place(you, "Boromir, Warden of the Tower");
        var twin = game.Place(you, new Creature("Boromir, Warden of the Tower", "", 1, 1));
        game.CheckStateBasedActions();
        Assert.Equal(2, you.Zones.Battlefield.Count);

        game.Script(you).QueueFromBattlefield(twin);
        await Tempt(game, you);
        await game.ResolveAsync();
        game.CheckStateBasedActions();

        Assert.Equal(1, you.Zones.Battlefield.Count);
    }

    [Fact]
    public async Task Rule702_26_APhasedOutBearerIsTheBearerAgainUnlessAnotherWasChosen()
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var bear = (Permanent)game.Place(you, "Grizzly Bears");
        await Tempt(game, you);

        await PhaseOut();
        Assert.Null(you.Ring?.RingBearer);
        await Tempt(game, you);
        PhaseIn();
        Assert.Same(bear, you.Ring?.RingBearer);
        Assert.True(Legendary(bear));
        await Tempt(game, you);
        Assert.True(Legendary(bear));

        await PhaseOut();
        var other = (Permanent)game.Place(you, "Runeclaw Bear");
        await Tempt(game, you);
        PhaseIn();
        Assert.Same(other, you.Ring?.RingBearer);
        Assert.True(Legendary(other));
        Assert.False(Legendary(bear));

        async Task PhaseOut()
        {
            await ScenarioKit.Cast(game, you, "Slip Out the Back", "U", bear);
            await game.ResolveAsync();
            Assert.False(bear.IsPresentOnBattlefield);
        }

        void PhaseIn()
        {
            UntapPhasing.Apply(you, game.Players, null, game.Services.Effects);
            Assert.True(bear.IsPresentOnBattlefield);
        }
    }

    [Fact]
    public async Task Rule701_54a_ABearerThatStopsBeingACreatureStaysWhenNothingCanBeChosen()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: [.. Enumerable.Repeat("Wastes", 3)]));
        var you = game.Alice;
        game.SetTurn(you);
        var land = (Permanent)game.Place(you, "Mutavault");
        game.AddMana(you, "1");
        Assert.True(await game.ActivateAsync(you, land.EffectiveAbilities.OfType<IActivatedAbility>().First(ability => ability is not ManaAbility)));
        await game.ResolveAsync();
        await Tempt(game, you);
        await game.RunTurnAsync(game.Bob);
        Assert.False(land.IsEffectivelyCreature());

        var completed = game.Record<RingTemptedEvent>();
        await Tempt(game, you);

        Assert.Null(Assert.Single(completed).Chosen);
        Assert.Same(land, you.Ring?.RingBearer);
        Assert.True(Legendary(land));
    }

    [Theory]
    [InlineData("bearer")]
    [InlineData("lent")]
    [InlineData("token")]
    public async Task SlipOnTheRingReturnsANewObjectThatCanBeChosen(string kind)
    {
        using var game = new TestGame();
        var you = game.Alice;
        game.SetTurn(you);
        var target = (Permanent)game.Place(you, "Grizzly Bears");
        await Tempt(game, you);
        if (kind == "lent") target.ChangeController(game.Bob);
        if (kind == "token")
        {
            var original = target;
            target = await Copy(game, original);
            game.Leave(original, ZoneType.Exile);
        }

        var before = target.Ref;
        await ScenarioKit.Cast(game, you, "Slip On the Ring", "1W", target);
        await game.ResolveAsync();

        Assert.Equal(2, you.Ring?.TemptCount);
        if (kind == "token")
        {
            // CR 111.7: a token in exile doesn't return, and the Ring has tempted its owner all the same.
            Assert.Empty(you.Zones.Battlefield.GetCards());
            Assert.Null(you.Ring?.RingBearer);
            return;
        }

        Assert.Same(you, target.Controller);
        Assert.NotEqual(before, target.Ref);
        Assert.Same(target, you.Ring?.RingBearer);
        Assert.True(Legendary(target));
    }

    [Fact]
    public async Task OtherThanGandalfNamesTheObjectAndNotItsName()
    {
        using var game = new TestGame();
        var you = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(you, "Island", ZoneType.Library);
        game.Place(you, "Gandalf, Friend of the Shire");
        game.Script(you).QueueFromBattlefield(game.Place(you, "Gandalf, Friend of the Shire"));
        var draws = game.Record<CardDrawnEvent>();

        // CR 201.5: the chosen Gandalf is another creature for the first one only.
        await Tempt(game, you);
        await game.ResolveAsync();

        Assert.Single(draws);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DoubleStrikeCostsEachOpponentThreeLifeTwiceWhileAnotherRingIsInPlay(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var (you, other) = (game.Alice, game.Bob);
        var bearer = game.Place(you, new Creature("Duelist", "", 1, 1));
        bearer.AddAbility(new KeywordAbility("Double strike", bearer, you));
        bearer.ClearSummoningSickness();
        game.Place(other, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(you, "Forest", ZoneType.Library);
        for (var i = 0; i < 4; i++)
        {
            await Tempt(game, you);
            await Tempt(game, other);
        }

        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(bearer, other)]));
        await game.RunTurnAsync(you);

        Assert.Equal(20, you.LifeTotal);
        foreach (var opponent in game.Players.Skip(1))
            Assert.Equal(opponent == other ? 12 : 14, opponent.LifeTotal);
    }

    private static bool Legendary(Permanent permanent) => permanent.GetEffectiveSupertypes().Contains(CardSupertype.Legendary);

    private static async Task<Permanent> Copy(TestGame game, Permanent original)
    {
        Permanent? token = null;
        game.PushSpell(game.Alice, game.Game.CreateCard(game.Alice, "Opt"), new Effect("Copy", async ctx =>
            token = (Permanent)(await TokenFactory.CreateCopiesAsync(original, ctx.Controller!, ctx)).Single()));
        await game.ResolveAsync();
        return token!;
    }
}
