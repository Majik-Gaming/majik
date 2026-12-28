using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Api.Tests.Families.AttackerPumpInAGameTests;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots expect of the +1/+1 counters an attack trigger puts on its own attacker (CR 122.1a, 508.3a),
/// compared with what the attack then gives.</summary>
public sealed class AttackerCounterForecastTests
{
    private static readonly EffectDef OnIt = new EffectDef.PutCounters(new Affected.TriggeringPermanent("it"), CounterType.PlusOnePlusOne, 2);

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACreaturesOwnAttackTriggerIsProjectedForItAlone(int seats)
    {
        using var game = Table(seats);
        var officer = (Permanent)game.Place(game.Alice, "Operations Officer");
        officer.ClearSummoningSickness();
        await ProjectionIsWhatTheAttackGives(game, officer, Put(game, game.Alice, CardSubtype.Warrior), 1);
    }

    [Fact]
    public async Task ATriggerGrantedForTheTurnIsProjected()
    {
        using var game = Table(2);
        var ravine = (Permanent)game.Place(game.Alice, "Raging Ravine");
        ravine.ClearSummoningSickness();
        game.SetTurn(game.Alice);
        Assert.Null(AttackerPumpForecast.For(game.Alice));
        game.AddMana(game.Alice, "{2}{R}{G}");
        Assert.True(await game.ActivateAsync(game.Alice, ravine.Abilities.OfType<ActivatedAbility>().Single()));
        await game.ResolveAsync();

        var other = Put(game, game.Alice, CardSubtype.Warrior);
        var stats = AttackerPumpForecast.For(game.Alice)!.Project([ravine, other]);
        Assert.Equal((4, 4), stats[ravine]);
        Assert.Equal((other.GetEffectivePower(), other.GetEffectiveToughness()), stats[other]);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWatchedAttackIsProjectedForEveryCreatureItsWordsName(int seats)
    {
        using var game = Table(seats);
        var source = Banner(game, new TriggerDef.ObjectAttacks(
            ObjectFilter.Is(CardType.Creature) & ObjectFilter.Is(CardSubtype.Warrior)), OnIt);
        await ProjectionIsWhatTheAttackGives(game, Put(game, game.Alice, CardSubtype.Warrior),
            Put(game, game.Alice, CardSubtype.Dinosaur), 2);

        // Without its ability, or under another player's control, it gives these attackers nothing (CR 613.1f, 109.5).
        source.ChangeController(game.Bob);
        Assert.Null(AttackerPumpForecast.For(game.Alice));
        source.ChangeController(game.Alice);
        Assert.NotNull(AttackerPumpForecast.For(game.Alice));
        game.Services.Effects.Register(AbilityEffects.LoseAll(source));
        Assert.Null(AttackerPumpForecast.For(game.Alice));
    }

    [Fact]
    public void AnotherCounterOrAnotherPermanentIsNotProjected()
    {
        using var game = Table(2);
        var attacks = new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardType.Creature));
        Banner(game, attacks, new EffectDef.PutCounters(new Affected.TriggeringPermanent("it"), CounterType.Stun, 1));
        Banner(game, attacks, new EffectDef.PutCounters(new Affected.ThisObject("it"), CounterType.PlusOnePlusOne, 1));
        Assert.Null(AttackerPumpForecast.For(game.Alice));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsAttackWithTheCreatureItsOwnCounterSaves(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var officer = (Permanent)game.Place(game.Alice, "Operations Officer");
        officer.ClearSummoningSickness();
        // Each blocker beats a 2/2 and only trades damage with a 3/3.
        foreach (var foe in game.Players.Skip(1))
            game.Services.Effects.Register(PtEffects.BecomesPt(Put(game, foe, CardSubtype.Dinosaur), 2, 3));

        Assert.Same(officer, Assert.Single((await AskAsync(game, clientBot, officer)).Attackers).Attacker);
        game.Services.Effects.Register(AbilityEffects.LoseAll(officer));
        Assert.Empty((await AskAsync(game, clientBot, officer)).Attackers);
    }

    private static async Task ProjectionIsWhatTheAttackGives(TestGame game, Permanent named, Permanent other, int counters)
    {
        var before = (named.GetEffectivePower(), named.GetEffectiveToughness());
        var stats = AttackerPumpForecast.For(game.Alice)!.Project([named, other]);
        Assert.Equal((before.Item1 + counters, before.Item2 + counters), stats[named]);

        var seen = false;
        var script = game.Script(game.Alice);
        script.QueueAttackers(new CombatPlan([new(named, game.Bob), new(other, game.Players[^1])]));
        script.QueuePriorityAt(StepStateType.DeclareBlockers, _ =>
        {
            seen = true;
            foreach (var attacker in new[] { named, other })
                Assert.Equal(stats[attacker], (attacker.GetEffectivePower(), attacker.GetEffectiveToughness()));
            return PriorityAction.Pass;
        });
        await game.RunTurnAsync(game.Alice);
        Assert.True(seen);
    }

    private static Permanent Banner(TestGame game, TriggerDef when, EffectDef effect) =>
        (Permanent)game.Place(game.Alice, DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Banner", "")
            .WithAbility(new TriggeredAbilityDef(when, effect)).Build(), game.Alice));

    private static Task<CombatPlan> AskAsync(TestGame game, bool clientBot, params Permanent[] eligible)
    {
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 1) : new HeuristicBotAgent();
        game.SetTurn(game.Alice);
        var request = new AttackRequest(game.Alice, eligible, game.Players, game.Services.Effects, game.Services.AttackRestrictions);
        return bot.DeclareAttackersAsync(game.Context(game.Alice).Declaring(request), request.Eligible);
    }
}
