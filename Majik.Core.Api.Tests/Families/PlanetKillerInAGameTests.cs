using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PlanetKillerInAGameTests
{
    internal const string Name = "Planet Killer";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task CastsForEightSurvivesDestructionAndMustAttackOverGroundBlockers(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var planet = (Permanent)game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "7");
        Assert.False(await game.CastAsync(game.Alice, planet));
        game.AddMana(game.Alice, "1");
        Assert.True(await game.CastAsync(game.Alice, planet));
        await game.ResolveAsync();
        Assert.Equal((9, 9), (planet.GetEffectivePower(), planet.GetEffectiveToughness()));
        Assert.Equal(8, CurrentCharacteristics.ManaValue(planet));
        Assert.True(CurrentCharacteristics.HasType(planet, CardType.Artifact));
        Assert.True(CurrentCharacteristics.HasType(planet, CardType.Creature));
        Assert.True(CurrentCharacteristics.HasSubtype(planet, CardSubtype.Construct));

        await ScenarioKit.Cast(game, game.Bob, "Murder", "1BB", planet);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, planet.Zone);
        planet.ClearSummoningSickness();

        foreach (var player in game.Players.Skip(1))
        {
            game.Place(player, "Forest");
            var ground = (Permanent)game.Place(player, "Grizzly Bears");
            Assert.False(BlockLegality.CanBlock(ground, planet, null));
        }
        game.Place(game.Alice, "Vorinclex, Monstrous Raider");
        game.Script(game.Alice).QueueAttackers(eligible =>
        {
            var request = new AttackRequest(game.Alice, eligible, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
            Assert.Equal(1, request.RequirementsToObey);
            return new CombatPlan([new(planet, game.Bob)]);
        });
        var attacks = game.Record<CreatureAttacksEvent>();
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Same(planet, Assert.Single(attacks).Attacker);
        Assert.Equal(9, Assert.Single(hits).Amount);
        Assert.Equal(2, planet.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal((11, 11), (planet.GetEffectivePower(), planet.GetEffectiveToughness()));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARequirementNeverMakesTheControllerPayAnAttackTax(int seats)
    {
        using var game = Table(seats);
        var planet = (Permanent)game.Place(game.Alice, Name);
        planet.ClearSummoningSickness();
        foreach (var defender in game.Players.Skip(1))
            game.Place(defender, "Ghostly Prison");
        game.Script(game.Alice).QueueAttackers(_ =>
        {
            game.AddMana(game.Alice, "2");
            return CombatPlan.None;
        });
        var attacks = game.Record<CreatureAttacksEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Empty(attacks);
        Assert.False(planet.IsTapped);
    }

    [Fact, SecondEffectCase]
    public async Task AStackCopySurvivesAControlChangeAndKeepsTheActualRecipient()
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, Name);
        source.ClearSummoningSickness();
        var damaged = game.Players[3];
        game.Place(damaged, "Forest");
        game.Place(damaged, "Forest");
        game.Place(game.Bob, "Mountain");
        game.Place(game.Carol, "Swamp");
        var attempted = false;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added =>
        {
            if (attempted || added.EntryId is not { } id || added.StackObject is not TriggeredAbility firing
                || !ReferenceEquals(firing.Source, source)) return;
            attempted = true;
            var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, new StackEntry(firing, id),
                game.Bob, game.Services.EventBus);
            Assert.Same(damaged, copy.TriggeringPlayer);
        });
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(source, damaged)]));

        await game.RunTurnAsync(game.Alice);

        Assert.True(attempted);
        Assert.Same(game.Carol, source.Controller);
        Assert.Equal(4, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsSendAnOpenHitWhereItEarnsMoreCounters(bool shippedBot)
    {
        using var game = Table(4);
        var planet = (Permanent)game.Place(game.Alice, Name);
        planet.ClearSummoningSickness();
        game.Place(game.Bob, "Mountain");
        for (var i = 0; i < 5; i++) game.Place(game.Carol, "Forest");
        IPlayerAgent bot = shippedBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        var hits = game.Record<CombatDamageDealtEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Same(game.Carol, Assert.Single(hits, hit => ReferenceEquals(hit.SourceCard, planet)).TargetPlayer);
        Assert.Equal(5, planet.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task TwoCombatPhasesCountEachHitsOwnPlayer()
    {
        using var game = Table(4);
        var planet = (Permanent)game.Place(game.Alice, Name);
        planet.ClearSummoningSickness();
        game.Services.Effects.Register(AbilityEffects.GrantUntilEndOfTurn(planet, "Vigilance"));
        game.Place(game.Bob, "Forest");
        game.Place(game.Carol, "Island");
        game.Place(game.Carol, "Island");
        game.Services.Registries.AdditionalCombats.EnqueueAdditional();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(planet, game.Bob)]));
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(planet, game.Carol)]));
        var counters = game.Record<CounterAddedEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(new[] { 1, 2 }, counters.Where(batch => batch.Target == planet).Select(batch => batch.Amount));
        Assert.Equal(11, game.Bob.LifeTotal);
        Assert.Equal(10, game.Carol.LifeTotal);
    }

    [Theory]
    [InlineData("creature")]
    [InlineData("planeswalker")]
    [InlineData("battle")]
    [InlineData("noncombat")]
    [InlineData("prevented")]
    public async Task OnlyCombatDamageActuallyDealtToAPlayerCanPlaceCounters(string recipient)
    {
        using var game = Table(4);
        var planet = (Permanent)game.Place(game.Alice, Name);
        planet.ClearSummoningSickness();
        game.Place(game.Bob, "Forest");
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        if (recipient == "noncombat")
        {
            game.SetTurn(game.Alice);
            using (game.Game.EnterScope()) Fx.DealDamageFrom(planet, game.Bob, 1);
            await game.ResolveAsync();
            Assert.Equal(19, game.Bob.LifeTotal);
        }
        else
        {
            object defender = game.Bob;
            if (recipient == "creature")
            {
                var blocker = (Permanent)game.Place(game.Bob, "Storm Crow");
                game.Script(game.Bob).QueueBlockers(new BlockPlan([new(blocker, planet)]));
            }
            else if (recipient == "planeswalker") defender = game.Place(game.Bob, "Jace Beleren");
            else if (recipient == "battle")
            {
                game.Script(game.Carol).QueueChoice(_ => [game.Bob]);
                defender = await game.EnterAsync(game.Carol, "Invasion of Gobakhan");
                game.Script(game.Carol).QueueYesNo(false);
                await game.ResolveAsync();
            }
            else game.Services.Replacements.Register(new PreventAllCombatDamageShield());

            game.Script(game.Alice).QueueAttackers(new CombatPlan([new(planet, defender)]));
            await game.RunTurnAsync(game.Alice);
            Assert.Equal(20, game.Bob.LifeTotal);
        }
        Assert.DoesNotContain(firings, firing => ReferenceEquals(firing.Ability.Source, planet));
        Assert.Equal(0, planet.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static TestGame Table(int seats) => new(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
        carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null);
}
