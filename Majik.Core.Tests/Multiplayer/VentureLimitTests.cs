using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.Multiplayer.DungeonTestKit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>"Each opponent can't venture into the dungeon more than once each turn" (CR 101.2,
/// 701.49, 701.49d) in real games of three seats.</summary>
public sealed class VentureLimitTests
{
    private static readonly string[] Library = ["Mountain", "Island", "Plains", "Swamp", "Forest"];

    [Fact]
    public async Task AnOpponentOfTheControllerVenturesOnceATurn()
    {
        using var table = Table();
        Sentry(table, table.Alice);

        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 0), Where(table.Bob));
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 0), Where(table.Bob));

        // CR 701.49d — venturing into Undercity is venturing into the dungeon.
        await VentureAsync(table, table.Bob, VentureQuality.Undercity);
        Assert.Equal((Halls, 0), Where(table.Bob));

        // Each opponent, counted for each; the controller is not limited.
        await VentureAsync(table, table.Carol, times: 2);
        Assert.Equal((Halls, 0), Where(table.Carol));
        await VentureAsync(table, table.Alice, times: 2);
        Assert.Equal((Halls, 1), Where(table.Alice));
    }

    /// <summary>A venture made before the limit arrived counts.</summary>
    [Fact]
    public async Task TheFirstVentureOfTheTurnCountsFromBeforeTheLimit()
    {
        using var table = Table();
        await VentureAsync(table, table.Bob);
        Sentry(table, table.Alice);

        await VentureAsync(table, table.Bob);

        Assert.Equal((Halls, 0), Where(table.Bob));
    }

    /// <summary>A refused venture completes nothing and enters nothing (CR 701.49c): the check still
    /// completes the dungeon.</summary>
    [Fact]
    public async Task ARefusedVentureOnTheBottommostRoomLeavesCompletionToTheCheck()
    {
        using var table = Table();
        table.Bob.Venture.SetOutsideTheGame([DeepDungeon()]);
        await VentureAsync(table, table.Bob, VentureQuality.Undercity);
        Sentry(table, table.Alice);
        await table.RunTurnAsync(table.Bob);
        var lifeBefore = table.Bob.LifeTotal;

        // Two in one resolution: one reaches the bottommost room, the other is refused.
        await VentureAsync(table, table.Bob, VentureQuality.Undercity, times: 2);

        Assert.Equal([Deep], table.Bob.Venture.Completed);
        Assert.Null(table.Bob.Venture.Current);
        Assert.Equal(lifeBefore + 17, table.Bob.LifeTotal);
    }

    /// <summary>CR 727.2 — the initiative's ventures are ventures.</summary>
    [Fact]
    public async Task TakingTheInitiativeDoesNotVentureASecondTime()
    {
        using var table = Table();
        await VentureAsync(table, table.Bob);
        Sentry(table, table.Alice);

        table.PushSpell(table.Bob, new Instant("Explore", "{4}{R}"), TakeInitiativeEffect.ForController);
        await table.ResolveAsync();

        Assert.Same(table.Bob, table.Game.Initiative);
        Assert.Equal((Halls, 0), Where(table.Bob));
    }

    [Fact]
    public async Task EachLimitLiftsOnlyItself()
    {
        using var table = Table();
        var first = Sentry(table, table.Alice);
        var second = Sentry(table, table.Alice);
        await VentureAsync(table, table.Bob);

        table.Leave(first, ZoneType.Graveyard);
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 0), Where(table.Bob));

        table.Leave(second, ZoneType.Exile);
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 1), Where(table.Bob));
    }

    /// <summary>CR 109.5 — "each opponent" is of the current controller.</summary>
    [Fact]
    public async Task TheLimitFollowsAControlChange()
    {
        using var table = Table();
        var sentry = Sentry(table, table.Alice);
        sentry.ChangeController(table.Bob);

        await VentureAsync(table, table.Bob, times: 2);
        await VentureAsync(table, table.Alice, times: 2);

        Assert.Equal((Halls, 1), Where(table.Bob));
        Assert.Equal((Halls, 0), Where(table.Alice));
    }

    /// <summary>CR 613.1f — the line is an ability of the source: with its abilities gone it limits
    /// nobody, and it limits again when they return.</summary>
    [Fact]
    public async Task ASourceThatLosesItsAbilitiesLimitsNobody()
    {
        using var table = Table();
        var sentry = Sentry(table, table.Alice);
        await VentureAsync(table, table.Bob);
        var loss = AbilityEffects.LoseAll(sentry);
        table.Services.Effects.Register(loss);

        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 1), Where(table.Bob));

        table.Services.Effects.Unregister(loss);
        table.Script(table.Bob).QueueMode(0);
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 1), Where(table.Bob));
    }

    /// <summary>CR 707.2 — a permanent that becomes a copy of the source has the line too, for its own
    /// controller's opponents.</summary>
    [Fact]
    public async Task ACopyOfTheSourceLimitsItsOwnControllersOpponents()
    {
        using var table = Table();
        var sentry = Sentry(table, table.Alice);
        var clone = table.Place(table.Carol, new Creature("Clone", "{3}{U}", 0, 0));
        CopyEffects.RegisterCopy(table.Services.Effects, clone, sentry);

        // Alice is Carol's opponent: the copy limits her.
        await VentureAsync(table, table.Alice, times: 2);
        Assert.Equal((Halls, 0), Where(table.Alice));

        table.Leave(clone, ZoneType.Graveyard);
        await VentureAsync(table, table.Alice);
        Assert.Equal((Halls, 1), Where(table.Alice));
    }

    /// <summary>CR 800.4a — the controller's permanents leave with them.</summary>
    [Fact]
    public async Task TheLimitLeavesWithItsController()
    {
        using var table = Table();
        Sentry(table, table.Alice);
        table.SetTurn(table.Bob);
        await VentureAsync(table, table.Bob);

        table.Game.Leave(table.Alice, LeaveReason.Conceded);
        await VentureAsync(table, table.Bob);

        Assert.Equal((Halls, 1), Where(table.Bob));
    }

    /// <summary>The count is of the turn (CR 500.1). A venture in a cleanup step's priority (CR 514.3a)
    /// belongs to that turn, and the next turn starts again.</summary>
    [Fact]
    public async Task TheVentureCountResetsAtTheStartOfEachTurn()
    {
        using var table = Table();
        Sentry(table, table.Alice);
        var venturedAtCleanup = false;
        var source = table.Place(table.Bob, new Enchantment("Cleanup venture", "{2}"));
        table.Services.Triggers.RegisterTriggeredAbility(new TriggeredAbility(source, table.Bob,
            new EventTriggerCondition<Majik.Core.Events.StepStartedEvent>((e, _) =>
                e.StepType == StepStateType.Cleanup && !venturedAtCleanup),
            effects: [new Effect("Venture twice", async context =>
            {
                venturedAtCleanup = true;
                await context.Controller.Game!.VentureAsync(context.Controller, VentureQuality.AnyDungeon, context.Ct);
                await context.Controller.Game!.VentureAsync(context.Controller, VentureQuality.AnyDungeon, context.Ct);
            })]));

        // Alice's turn: Bob ventures in its cleanup step, once.
        await table.RunTurnAsync(table.Alice);
        Assert.True(venturedAtCleanup);
        Assert.Equal((Halls, 0), Where(table.Bob));
        Assert.Equal(1, table.Bob.Venture.VenturesThisTurn);
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 0), Where(table.Bob));

        // Each turn that starts, whoever's it is, starts the count again.
        await table.RunTurnAsync(table.Carol, turn: 3);
        Assert.Equal(0, table.Bob.Venture.VenturesThisTurn);
        table.SetTurn(table.Carol, turn: 3);
        await VentureAsync(table, table.Bob, times: 2);
        Assert.Equal((Halls, 1), Where(table.Bob));
        await table.RunTurnAsync(table.Bob, turn: 4);
        table.Script(table.Bob).QueueMode(0);
        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 2), Where(table.Bob));
    }

    [Fact]
    public async Task ACopyOfTheGameKeepsTheLimitAndItsSourcesLeavingLiftsItThereOnly()
    {
        using var table = Table();
        var sentry = Sentry(table, table.Alice);
        await VentureAsync(table, table.Bob);

        var fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true });
        var bob = fork.State.PlayerFor(table.Bob);
        using (fork.Game.EnterScope())
        {
            await fork.Game.VentureAsync(bob, VentureQuality.AnyDungeon, default);
            Assert.Equal((Halls, 0), Where(bob));

            fork.Game.Services.Zones.MoveCardTo((Permanent)fork.State.CardMap[sentry.InstanceId], ZoneType.Graveyard);
            await fork.Game.VentureAsync(bob, VentureQuality.AnyDungeon, default);
            Assert.Equal((Halls, 1), Where(bob));
        }

        await VentureAsync(table, table.Bob);
        Assert.Equal((Halls, 0), Where(table.Bob));
    }

    // ── Helpers ─────────────────────────────────────────────────────────

    // Halls (entrance → gallery → …) for "venture into the dungeon", with its branch taken by the
    // first exit, and the Undercity-quality dungeon.
    private static TestGame Table()
    {
        var table = new TestGame(alice: new(Deck: Library), bob: new(Deck: Library), carol: new(Deck: Library));
        foreach (var player in table.Players) player.Venture.SetOutsideTheGame([HallsDungeon(), DeepDungeon()]);
        table.SetTurn(table.Alice);
        return table;
    }

    private static (string, int) Where(Player player) =>
        player.Venture.Current is { } dungeon ? (dungeon.Definition.Name, dungeon.Room) : ("", -1);

    // A card whose one line is the venture limit, as a card definition states it.
    private static Creature Sentry(TestGame table, Player controller)
    {
        var definition = CardDefinition.Creature("Sentry", "{2}{W}", 1, 4)
            .WithAbility(RuleEffects.StaticVentureLimit()).Build();
        return table.Place(controller, (Creature)DefinitionBuild.Build(definition, controller));
    }
}
