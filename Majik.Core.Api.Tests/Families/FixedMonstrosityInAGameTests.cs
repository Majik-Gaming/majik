using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class FixedMonstrosityInAGameTests
{
    private const string Stormbreath = "Stormbreath Dragon";
    private const string Cost = "5RR";

    [Fact]
    [Validates(Stormbreath, 2)]
    [Validates(Stormbreath, 3)]
    public async Task TwoActivationsCauseOneTransition_AndPlayersCanRespondBeforeHandSizesAreRead()
    {
        using var game = new TestGame(bob: new TestSeat(Deck: ["Forest", "Island", "Plains"]),
            carol: new TestSeat(), dave: new TestSeat());
        var dragon = (Permanent)game.Place(game.Alice, Stormbreath);
        var study = game.Place(game.Bob, "Quick Study", ZoneType.Hand);
        game.Place(game.Bob, "Island", ZoneType.Hand);
        for (var i = 0; i < 4; i++) game.Place(game.Carol, "Forest", ZoneType.Hand);
        var ability = Assert.Single(dragon.EffectiveAbilities.OfType<ActivatedAbility>());
        var transitions = game.Record<BecameMonstrousEvent>();
        game.AddMana(game.Alice, "10RRRR");

        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.Equal(2, game.Services.Stack.GetAll().Count());
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
            Assert.Equal(1, game.Services.Triggers.PendingCount);
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }
        Assert.Equal(3, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(dragon.IsMonstrous);
        Assert.Equal(dragon.Ref, Assert.Single(transitions).Object);

        game.AddMana(game.Bob, "2U");
        Assert.True(await game.CastAsync(game.Bob, study));
        var visibleAtDamage = new List<(int Bob, int Carol)>();
        game.Services.EventBus.Subscribe<DamageDealtEvent>(hit =>
        {
            if (hit.SourceCard == dragon) visibleAtDamage.Add((game.Bob.LifeTotal, game.Carol.LifeTotal));
        });
        await game.ResolveAsync();

        Assert.Equal(3, game.Bob.Zones.Hand.CardsView.Count);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(16, game.Carol.LifeTotal);
        Assert.Equal(new[] { (17, 16), (17, 16) }, visibleAtDamage);
        Assert.Equal(20, game.Players[3].LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
        Assert.Equal(3, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(transitions);
    }

    [Fact]
    [ExpectsContainedFault]
    [ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    [Validates(Stormbreath, 1)]
    public async Task FlyingAndHasteWorkInCombatAndWhiteCannotTargetTheDragon()
    {
        await CombatKeywordLinesInAGameTests.Plays(Stormbreath, "flying");
        await CombatKeywordLinesInAGameTests.Plays(Stormbreath, "haste");

        using var game = new TestGame();
        var dragon = game.Place(game.Alice, Stormbreath);
        var bear = game.Place(game.Alice, "Grizzly Bears");
        var removal = game.Place(game.Bob, "Swords to Plowshares", ZoneType.Hand);
        game.AddMana(game.Bob, "W");
        Assert.False(await game.CastAsync(game.Bob, removal, dragon));
        Assert.Equal(ZoneType.Hand, removal.Zone);
        Assert.True(await game.CastAsync(game.Bob, removal, bear));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
        Assert.Equal(ZoneType.Exile, bear.Zone);
    }

    [Theory]
    [InlineData("Doubling Season", 6)]
    [InlineData("Solemnity", 0)]
    public async Task CounterReplacementDoesNotChangeTheNumberOfTransitions(string replacement, int counters)
    {
        using var game = new TestGame();
        var dragon = (Permanent)game.Place(game.Alice, Stormbreath);
        game.Place(game.Alice, replacement);
        game.Place(game.Bob, "Island", ZoneType.Hand);
        var marked = game.Record<BecameMonstrousEvent>();
        await Activate(game, dragon);
        await game.ResolveAsync();

        Assert.True(dragon.IsMonstrous);
        Assert.Equal(counters, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(marked);
        Assert.Equal(19, game.Bob.LifeTotal);

        await Activate(game, dragon);
        await game.ResolveAsync();
        Assert.Equal(counters, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Single(marked);
        Assert.Equal(19, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task TheDesignationChangesTheBlockLimitEvenWhenCountersArePrevented()
    {
        using var game = new TestGame();
        var definition = CardDefinition.Creature("Monstrosity Blocking Fixture", "{1}", 3, 5)
            .WithAbility(new FixedMonstrosityDef("{3}{W}{W}", 3))
            .WithAbility(RuleEffects.AdditionalBlocks(Selector.SourceMatching(ObjectFilter.Monstrous), 99)).Build();
        var guard = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        game.Place(game.Alice, "Solemnity");
        Assert.Equal(1L, game.Services.Effects.BlockingCapacity(guard));

        await Activate(game, guard, "3WW");
        await game.ResolveAsync();

        Assert.True(guard.IsMonstrous);
        Assert.Equal(0, guard.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(100L, game.Services.Effects.BlockingCapacity(guard));
    }

    [Fact]
    public async Task ADepartedSourceCannotBecomeMonstrousAndItsReturnedObjectCanActivate()
    {
        using var game = new TestGame();
        var dragon = (Permanent)game.Place(game.Alice, Stormbreath);
        var old = dragon.Ref;
        var marked = game.Record<BecameMonstrousEvent>();
        await Activate(game, dragon);
        game.Leave(dragon, ZoneType.Exile);
        game.Enter(game.Alice, dragon);

        await game.ResolveAsync();
        Assert.NotEqual(old, dragon.Ref);
        Assert.False(dragon.IsMonstrous);
        Assert.Equal(0, dragon.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(marked);

        await Activate(game, dragon);
        await game.ResolveAsync();
        Assert.Equal(dragon.Ref, Assert.Single(marked).Object);
        Assert.True(dragon.IsMonstrous);
    }

    [Fact]
    public async Task TheDamageTriggerSurvivesTheDepartureOfItsSource()
    {
        using var game = new TestGame();
        var dragon = (Permanent)game.Place(game.Alice, Stormbreath);
        var old = dragon.Ref;
        game.Place(game.Bob, "Island", ZoneType.Hand);
        await Activate(game, dragon);
        using (game.Game.EnterScope())
        {
            await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, game.Script, game.Context());
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        }
        Assert.Equal(20, game.Bob.LifeTotal);
        game.Leave(dragon, ZoneType.Exile);
        game.Enter(game.Alice, dragon);
        Assert.NotEqual(old, dragon.Ref);
        Assert.False(dragon.IsMonstrous);

        await game.ResolveAsync();

        Assert.Equal(19, game.Bob.LifeTotal);
        Assert.False(dragon.IsMonstrous);
        Assert.Equal(0, dragon.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PendingAndStackedTriggersKeepTheirControllerAcrossNestedForks(bool onStack)
    {
        using var live = new TestGame(carol: new TestSeat());
        var dragon = (Permanent)live.Place(live.Alice, Stormbreath);
        live.Place(live.Alice, "Forest", ZoneType.Hand);
        live.Place(live.Bob, "Island", ZoneType.Hand);
        live.Place(live.Carol, "Plains", ZoneType.Hand);
        await Activate(live, dragon);
        dragon.ChangeController(live.Bob);
        using (live.Game.EnterScope())
        {
            await live.Services.Resolver.ResolveTopAsync(live.Services.Stack, live.Script, live.Context());
            if (onStack) live.Services.Triggers.PutPendingTriggersOnStack(live.Alice);
        }
        dragon.ChangeController(live.Carol);

        var first = SandboxGame.From(live.Players, new GameRandom(317), Agent,
            live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(first.State.IsComplete);
        var nested = SandboxGame.From(first.Game.Players, new GameRandom(318), Agent,
            first.Game.Services.Stack, first.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(nested.State.IsComplete);

        using (nested.Driver.Open()) await nested.Driver.PriorityRoundAsync();

        Assert.Equal(new[] { 19, 20, 19 }, nested.Game.Players.Select(player => player.LifeTotal));
        Assert.True(((Permanent)nested.State.CardMap[dragon.InstanceId]).IsMonstrous);
        Assert.All(first.Game.Players, player => Assert.Equal(20, player.LifeTotal));
        Assert.All(live.Players, player => Assert.Equal(20, player.LifeTotal));

        static ScriptedAgent Agent(Player _) => new() { PlainAnswers = true };
    }

    [Fact]
    public async Task ATokenCopyHasItsOwnTransitionAndCopiesTheProtection()
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Alice, Stormbreath);
        var marked = game.Record<BecameMonstrousEvent>();
        await Activate(game, original);
        await game.ResolveAsync();

        game.SetTurn(game.Bob);
        await ScenarioKit.Cast(game, game.Bob, "Rite of Replication", "2UU", original);
        await game.ResolveAsync();
        var copy = Assert.Single(game.Bob.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.IsToken && card.Name == Stormbreath);
        Assert.False(copy.IsMonstrous);
        Assert.Equal(0, copy.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.True(Protection.HasProtectionFromColor(copy, ManaColor.White));

        game.Place(game.Alice, "Forest", ZoneType.Hand);
        await Activate(game, copy);
        await game.ResolveAsync();

        Assert.Equal(new[] { original.Ref, copy.Ref }, marked.Select(transition => transition.Object));
        Assert.True(original.IsMonstrous);
        Assert.True(copy.IsMonstrous);
        Assert.Equal(19, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
    }

    [Fact]
    public async Task CancelledManaPaymentLeavesTheActivationAvailableForRetry()
    {
        using var game = new TestGame();
        var dragon = (Permanent)game.Place(game.Alice, Stormbreath);
        var lands = Enumerable.Range(0, 7).Select(_ => (Permanent)game.Place(game.Alice, "Mountain")).ToArray();
        var marked = game.Record<BecameMonstrousEvent>();
        game.Script(game.Alice).QueueMana(PaymentAnswer.Cancelled);

        await Assert.ThrowsAsync<CastCancelledException>(() => game.ActivateAsync(game.Alice, Monstrosity(dragon)));
        Assert.All(lands, land => Assert.False(land.IsTapped));
        Assert.False(dragon.IsMonstrous);
        Assert.Equal(0, game.Services.Stack.Count);
        Assert.Empty(marked);

        await Activate(game, dragon);
        await game.ResolveAsync();
        Assert.True(dragon.IsMonstrous);
        Assert.Single(marked);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StormbreathCanBeCastInStrictPlayersGames(int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([Stormbreath], EmbeddedCardRepository.Shared, seats));
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null,
            playersGame: true);
        var dragon = game.Place(game.Alice, Stormbreath, ZoneType.Hand);
        game.AddMana(game.Alice, "3RR");
        Assert.True(await game.CastAsync(game.Alice, dragon));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, dragon.Zone);
    }

    private static ActivatedAbility Monstrosity(Permanent source) => Assert.Single(source.EffectiveAbilities.OfType<ActivatedAbility>());

    private static async Task Activate(TestGame game, Permanent source, string mana = Cost)
    {
        var controller = source.Controller!;
        game.AddMana(controller, mana);
        Assert.True(await game.ActivateAsync(controller, Monstrosity(source)));
        Assert.True(controller.ManaPool.IsEmpty);
    }
}
