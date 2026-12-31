using Majik.Bot;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("NotAGuard", "Plays the printed cards over skipped and extra turns.")]
public sealed class SkippedTurnsInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EaterOfDaysSkipsOneExtraTurnAndOneRegularTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var eater = Assert.IsAssignableFrom<Permanent>(game.Enter(game.Alice, "Eater of Days"));
        await game.ResolveAsync();
        Assert.Equal(2, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
        Assert.Equal((9, 8), (eater.GetEffectivePower(), eater.GetEffectiveToughness()));

        game.Services.ExtraTurns.EnqueueExtraTurn(game.Alice);
        var starts = game.Record<TurnStartedEvent>();
        var upkeepAfter = new List<int>();
        game.Services.Triggers.RegisterDelayed(new DelayedTriggeredAbility(eater, game.Alice,
            Triggers.OnStepBegin(game.Alice, StepStateType.Upkeep), About.NoObject,
            effects: [new Effect("Next upkeep", () => upkeepAfter.Add(starts.Count))]));
        await game.PlayOnAsync(game.Alice, turn: 2, lastTurn: seats * 2 + 1);
        Assert.Equal(game.Players.Skip(1).Concat(game.Players.Skip(1)).Append(game.Alice), starts.Select(start => start.Player));
        Assert.Equal(0, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
        Assert.Equal(2 * seats - 1, Assert.Single(upkeepAfter));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ChronatogPumpsAndSkipsAndItsActivationIsOncePerTurn(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var chronatog = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Chronatog"));
        var ability = Assert.Single(chronatog.Abilities.OfType<ActivatedAbility>());
        game.SetTurn(game.Bob);
        Assert.True(await game.ActivateAsync(game.Alice, ability));
        Assert.False(await game.ActivateAsync(game.Alice, ability));
        await game.ResolveAsync();
        Assert.Equal((4, 5), (chronatog.GetEffectivePower(), chronatog.GetEffectiveToughness()));
        Assert.Equal(1, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task WaterspoutElementalSkipsEvenIfThereIsNothingToReturn(int seats, bool creature)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var other = creature ? game.Place(game.Bob, "Grizzly Bears") : null;
        var elemental = game.Place(game.Alice, "Waterspout Elemental", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3UUU");
        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(elemental, [],
            AdditionalCosts: [PrintedCastCosts.Kicker(elemental)!])));
        await game.ResolveAsync();
        Assert.Equal(1, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
        Assert.True(elemental.IsPresentOnBattlefield);
        if (other is not null) Assert.Equal(ZoneType.Hand, other.Zone);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public async Task TwoSourcesInTheirControllersOwnTurnSkipTwoLaterTurnsAndALeavingPlayersSkipsStopNoOne(int seats)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var chronatog = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Chronatog"));
        var meditate = game.Place(game.Alice, "Meditate", ZoneType.Hand);
        var bobs = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Chronatog"));
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, meditate));
        await game.ResolveAsync();
        foreach (var (player, source) in new[] { (game.Alice, chronatog), (game.Bob, bobs) })
        {
            Assert.True(await game.ActivateAsync(player, Assert.Single(source.Abilities.OfType<ActivatedAbility>())));
            await game.ResolveAsync();
        }
        Assert.Equal(2, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
        Assert.Equal(1, game.Services.ExtraTurns.SkipsScheduledFor(game.Bob));
        game.Game.Leave(game.Bob, LeaveReason.Conceded);

        // CR 614.10a: the turn that has begun goes on, and each effect replaces a turn of its own.
        var starts = game.Record<TurnStartedEvent>();
        var others = game.Players.Skip(2).ToArray();
        await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 2 + 3 * others.Length);
        Assert.Equal(others.Concat(others).Concat(others).Append(game.Alice), starts.Select(start => start.Player));
        Assert.Equal(0, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
    }

    [Fact]
    public async Task AnUnkickedWaterspoutElementalReturnsNothingAndSkipsNothing()
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 2);
        var other = game.Place(game.Bob, "Grizzly Bears");
        var elemental = game.Place(game.Alice, "Waterspout Elemental", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "3UU");
        Assert.True(await game.CastAsync(game.Alice, elemental));
        await game.ResolveAsync();
        Assert.True(elemental.IsPresentOnBattlefield);
        Assert.True(other.IsPresentOnBattlefield);
        Assert.Equal(0, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public Task MeditateDrawsFourBeforeSkippingTheCastersTurn(int seats) => PlayDrawAndSkip("Meditate", seats, 4, 1);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsMeditateOnAQuietBoardAndHoldItAgainstAttackers(bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: 4);
        IPlayerAgent bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false))
            : new HeuristicBotAgent();
        var meditate = game.Place(game.Alice, "Meditate", ZoneType.Hand);
        game.AddMana(game.Alice, "2U");
        game.SetTurn(game.Alice);

        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context()));
        Assert.Same(meditate, action.Card);
        foreach (var opponent in game.Players.Skip(1))
            game.Place(opponent, "Colossal Dreadmaw");

        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context()));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsSkipWithChronatogOnlyWhenItsDamageIsLethal(int seats, bool client)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        using var scope = game.Game.EnterScope();
        var creature = Assert.IsAssignableFrom<Permanent>(game.Place(game.Alice, "Chronatog"));
        creature.ClearSummoningSickness();
        IPlayerAgent bot = client ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 27))
            : new HeuristicBotAgent();
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        var combat = game.Game.BeginCombat(game.Alice);
        combat.DeclareAttackers([new(creature, game.Bob)]);
        combat.DeclareBlockers([]);
        Assert.True(combat.IsAttacking(creature));
        Assert.Equal(PriorityAction.Pass, await bot.ChoosePriorityActionAsync(game.Context()));
        game.Bob.LoseLife(game.Bob.LifeTotal - 4);
        var context = game.Context();
        var use = Assert.Single(creature.Abilities.OfType<ActivatedAbility>());
        Assert.Equal(4, game.Bob.LifeTotal);
        Assert.Same(game.Bob, context.Combat?.DefendingPlayerOf(creature));
        Assert.True(ActivationLegality.Check(use, game.Alice, context).IsValid);
        Assert.True(SkipTurnWorth.WorthPumping(use, context));
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context()));
        Assert.Same(creature, action.Ability.Source);
        Assert.True(await game.ActAsync(game.Alice, action));
        await game.ResolveAsync();
        Assert.Equal(1, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
    }

    internal static async Task PlayDrawAndSkip(string name, int seats, int draw, int skips)
    {
        using var game = Table.New(deck: ScenarioKit.Library, atLeast: seats);
        var spell = game.Place(game.Alice, name, ZoneType.Hand);
        game.SetTurn(game.Bob);
        game.AddMana(game.Alice, "2U");
        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();
        Assert.Equal(draw, game.Alice.Zones.Hand.Count);
        Assert.Equal(skips, game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
    }
}
