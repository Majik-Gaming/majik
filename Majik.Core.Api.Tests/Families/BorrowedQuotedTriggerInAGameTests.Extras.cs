using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BorrowedQuotedTriggerInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task BothBotsTakeAndAttackWithTheCreatureThatProducesMoreDamageAndTreasure(int seats, bool client)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var ordinary = (Permanent)game.Place(game.Bob, "Hill Giant");
        var twice = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Services.Effects.Register(AbilityEffects.Grant(twice, "Double strike"));
        Fx.Tap(ordinary, game.Bob);
        Fx.Tap(twice, game.Bob);
        IPlayerAgent bot = client
            ? new BotPlayerAgent(game.Alice, new BotConfig("Midrange", Strategy: "heuristic", RandomSeed: 17))
            : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        await game.EnterAsync(game.Alice, Grilka);
        await game.ResolveAsync();

        AssertBorrowed(twice, game.Alice);
        AssertRestored(ordinary, game.Bob);
        await game.PlayOnAsync(game.Alice, 1, 1);
        AssertTreasures(game.Alice, 4);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfGrilkaAndACopyOfHerEntryCanBorrowDifferentCreatures(int seats)
    {
        using var game = Table(seats);
        var first = (Permanent)game.Place(game.Bob, "Hill Giant");
        var second = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = await AnnounceEntry(game, first);
        using var scope = game.Game.EnterScope();
        var stack = game.Services.Stack;
        var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
        Assert.NotNull(OntoTheStack.TryCopyTrigger(stack, original, game.Alice, game.Services.EventBus));
        await game.ResolveAsync();
        AssertBorrowed(first, game.Alice);

        game.Script(game.Alice).QueueTargets([second]);
        var copy = Assert.Single(TokenFactory.CreateCopies(source, game.Alice, zones: game.Services.Zones));
        game.Leave(source, ZoneType.Graveyard);
        Assert.True(copy.IsToken);
        await game.ResolveAsync();
        AssertBorrowed(second, game.Alice);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EndingTheTurnCleansUpTheBorrowAndTheQuote(int seats)
    {
        using var game = Table(seats);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        await CastGrilka(game, target);
        var spell = game.Place(game.Alice, "Time Stop", ZoneType.Hand);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.AddMana(game.Alice, "4UU");
            return new PriorityAction.CastSpell(spell, []);
        });
        var steps = game.Record<StepStartedEvent>();
        await game.PlayOnAsync(game.Alice, 1, 1);
        Assert.Equal(ZoneType.Exile, spell.Zone);
        Assert.DoesNotContain(steps, e => e.StepType == StepStateType.DeclareAttackers);
        AssertRestored(target, game.Bob);
    }

    [Fact]
    public async Task ATargetThatLeavesWithItsOwnerBeforeResolutionReceivesNothing()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        await AnnounceEntry(game, target);
        using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.NotEqual(ZoneType.Battlefield, target.Zone);
        Assert.All(game.Players.SelectMany(player => player.Zones.Battlefield.CardsView).OfType<Permanent>(),
            card => Assert.False(card.HasEffectiveKeyword("Trample")));
        Assert.Empty(game.Players.SelectMany(Treasures));
    }

    [Fact]
    public async Task TheGrantOutlastsAnEarlyControlChangeAndTheBorrowerLeaving()
    {
        using var game = Table(4);
        var target = (Permanent)game.Place(game.Bob, "Hill Giant");
        await AnnounceEntry(game, target, active: game.Bob);
        await game.ResolveAsync();
        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);

        AssertBorrowed(target, game.Bob);
        await Attack(game, target, game.Carol);
        AssertTreasures(game.Bob, 3);
        AssertRestored(target, game.Bob);
    }
}
