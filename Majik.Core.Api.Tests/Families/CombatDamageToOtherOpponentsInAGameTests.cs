using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageToOtherOpponentsInAGameTests
{
    private const string Hydra = "Hydra Omnivore";
    private const string Ruffians = "Grenzo's Ruffians";

    internal const string Prometheus = "U.S.S. Prometheus, Prototype";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Prometheus, 3)]
    public async Task StationedPrometheusDealsTheActualHitToTheOtherOpponents(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Prometheus, ZoneType.Hand);
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}");
        Assert.True(await game.CastAsync(game.Alice, source));
        await game.ResolveAsync();
        source.Counters.Add(CounterType.Charge, 6);
        var payer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
        await game.ResolveAsync();
        Assert.True(payer.IsTapped);
        Assert.Equal(8, source.Counters.Count(CounterType.Charge));
        Assert.True(source.HasEffectiveKeyword("Flying"));
        source.ClearSummoningSickness();

        game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(3));
        var life = game.Players.Select(player => player.LifeTotal).ToArray();
        var damage = game.Record<DamageDealtEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var ability = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Equal(3, ability.TriggeringAmount);
            source.Counters.Remove(CounterType.Charge, 1);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(life[0], game.Alice.LifeTotal);
        for (var index = 1; index < game.Players.Count; index++)
            Assert.Equal(life[index] - 3, game.Players[index].LifeTotal);
        Assert.Equal(game.Players.Count - 2, damage.Count(hit => hit.DamageType == DamageType.Ability && hit.SourceCard == source));
    }

    [Fact]
    public async Task SevenChargesAndFullyPreventedDamageNeverFire()
    {
        foreach (var charges in new[] { 7, 8 })
        {
            using var game = Table(4);
            var source = (Permanent)game.Place(game.Alice, Prometheus);
            source.Counters.Add(CounterType.Charge, charges);
            if (charges == 8) game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(6));
            var added = game.Record<StackObjectAddedEvent>();
            var damage = game.Record<CombatDamageDealtEvent>();

            await Attack(game, source, game.Bob);

            Assert.DoesNotContain(added, entry => entry.StackObject is TriggeredAbility ability && ability.Source == source);
            Assert.Equal(charges == 7 ? 1 : 0, damage.Count(hit => hit.Source == source));
            Assert.Equal(20, game.Carol.LifeTotal);
            Assert.Equal(20, game.Players[3].LifeTotal);
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [InlineData(Hydra, 2, 8)]
    [InlineData(Hydra, 4, 8)]
    [InlineData(Ruffians, 2, 3)]
    [InlineData(Ruffians, 3, 3)]
    [InlineData(Ruffians, 4, 3)]
    public async Task AStolenCreatureHitsForItsNewController(string name, int seats, int amount)
    {
        using var game = Table(seats);
        var source = (Permanent)ScenarioKit.Steal(game, game.Alice, game.Bob, name);
        var dealt = game.Record<CombatDamageDealtEvent>();
        await Attack(game, source, game.Alice);
        Assert.Equal(amount, Assert.Single(dealt, hit => hit.Source == source).Amount);
        Assert.All(game.Players, seat => Assert.Equal(seat == game.Bob ? 20 : 20 - amount, seat.LifeTotal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartedDealerKeepsLifelinkAndDealsOneBatchAfterTheHitPlayerLeaves(bool phaseOut)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Hydra);
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Lifelink"));
        var life = game.Record<LifeChangedEvent>();
        game.Bob.LifeTotal = 8;
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.True(game.Bob.HasLost);
            var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(game.Bob, trigger.TriggeringPlayer);
            if (phaseOut)
            {
                PhaseGroups.Apply([source], []);
                Assert.False(source.IsPresentOnBattlefield);
            }
            else
            {
                game.Leave(source, ZoneType.Exile);
                game.Services.Zones.MoveCard(source, ZoneType.Exile, ZoneType.Battlefield, game.Carol);
                Assert.False(source.HasEffectiveKeyword("Lifelink"));
            }
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        Assert.Equal(44, game.Alice.LifeTotal);
        Assert.Equal(12, game.Carol.LifeTotal);
        Assert.Equal(12, game.Players[3].LifeTotal);
        Assert.Equal(new[] { (20, 28), (28, 44) }, life.Where(change => change.Player == game.Alice)
            .Select(change => (change.PreviousLife, change.NewLife)));
    }

    [Fact]
    public async Task DoubleStrikeAndTrampleUseEachPlayersShareOfTheTwoHits()
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Hydra);
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Double strike"));
        game.Services.Effects.Register(AbilityEffects.Grant(source, "Trample"));
        var blocker = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Bob).QueueBlockers(new BlockPlan([new BlockerDeclaration(blocker, source)]));
        var combat = game.Record<CombatDamageDealtEvent>();
        var dealt = game.Record<DamageDealtEvent>();

        await Attack(game, source, game.Bob);

        Assert.Equal(new[] { 6, 8 }, combat
            .Where(hit => hit.TargetPlayer == game.Bob).Select(hit => hit.Amount));
        foreach (var opponent in game.Players.Skip(2))
            Assert.Equal(new[] { 6, 8 }, dealt.Where(hit => hit.DamageType == DamageType.Ability && hit.TargetPlayer == opponent)
                .Select(hit => hit.Amount));
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task HittingAPlaneswalkerNeverDamagesItsControllerOrBystanders(int seats)
    {
        using var game = Table(seats);
        var source = (Permanent)game.Place(game.Alice, Ruffians);
        var walker = game.Place(game.Bob, "Jace Beleren");
        var dealt = game.Record<CombatDamageDealtEvent>();

        await Attack(game, source, walker);

        Assert.Same(walker, Assert.Single(dealt).Target);
        Assert.All(game.Players, seat => Assert.Equal(20, seat.LifeTotal));
    }

    [Fact]
    public async Task TheRuffiansDealTheirMeleeHitAmountAfterLeavingTheBattlefield()
    {
        using var game = Table(3);
        var source = (Permanent)game.Place(game.Alice, Ruffians);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            Assert.Same(game.Bob, firing.TriggeringPlayer);
            Assert.Equal(3, firing.TriggeringAmount);
            game.Leave(source, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await Attack(game, source, game.Bob);

        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.Equal(17, game.Bob.LifeTotal);
        Assert.Equal(17, game.Carol.LifeTotal);
        Assert.Equal(20, game.Alice.LifeTotal);
    }

    [Fact]
    public async Task ACopyHitsAndEachRecipientReplacesItsOwnShareOfTheNoncombatBatch()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Alice, Hydra);
        var copy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        game.Leave(original, ZoneType.Exile);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
            game.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(2));
            return PriorityAction.Pass;
        });
        var dealt = game.Record<DamageDealtEvent>();

        await Attack(game, copy, game.Bob);

        Assert.All(dealt, hit => Assert.Same(copy, hit.SourceCard));
        Assert.Equal(new[] { 20, 12, 14, 12 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    public async Task ACopyOfPrometheusUsesItsOwnStationCounters()
    {
        using var game = Table(4);
        var original = (Permanent)game.Place(game.Alice, Prometheus);
        original.Counters.Add(CounterType.Charge, 8);
        var copy = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        CopyEffects.RegisterCopy(game.Services.Effects, copy, original);
        game.Leave(original, ZoneType.Graveyard);
        Assert.False(copy.IsEffectivelyCreature());
        copy.Counters.Add(CounterType.Charge, 4);
        Assert.True(copy.IsEffectivelyCreature());
        Assert.Equal(6, copy.GetEffectivePower());
        Assert.True(copy.HasEffectiveKeyword("Flying"));
        copy.Counters.Add(CounterType.Charge, 4);
        var dealt = game.Record<DamageDealtEvent>();

        await Attack(game, copy, game.Bob);

        Assert.All(dealt, hit => Assert.Same(copy, hit.SourceCard));
        Assert.Equal(new[] { 20, 14, 14, 14 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Fact]
    public async Task TheDamageAmountComposesWithADraw()
    {
        var frame = TriggerProductGame.Frame("Whenever this creature deals combat damage to an opponent",
            "draw that many cards and this creature deals that much damage to each other opponent");
        Assert.True(TriggerProductGame.Allowed(frame));
        using var game = Table(4);
        var definition = CardDefinition.Creature("Fixture Raider", "", 2, 4).WithAbility(frame).Build();
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(definition, game.Alice));

        await Attack(game, source, game.Bob);

        Assert.Equal(3, game.Alice.Zones.Hand.Count);
        Assert.Equal(new[] { 20, 18, 18, 18 }, game.Players.Select(seat => seat.LifeTotal));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheCompleteCardsPassStrictAdmission(int seats) =>
        Assert.Empty(CardPlayability.RefusedIn([Hydra, Prometheus, Ruffians], EmbeddedCardRepository.Shared, seats));

    private static TestGame Table(int seats)
    {
        var seat = new TestSeat(Deck: ScenarioKit.Library);
        return new TestGame(seat, seat, carol: seats >= 3 ? seat : null, dave: seats == 4 ? seat : null);
    }

    private static Task Attack(TestGame game, Permanent source, object target)
    {
        var you = source.Controller!;
        source.ClearSummoningSickness();
        game.Script(you).QueueAttackers(new CombatPlan([new AttackerDeclaration(source, target)]));
        return game.RunTurnAsync(you);
    }
}
