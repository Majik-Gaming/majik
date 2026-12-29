using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("Cycling payments and stack entries persist across save, replay, and fork")]
public sealed partial class SelfCyclingInAGameTests
{
    [Theory]
    [InlineData("Dismantling Wave", false, true)]
    [InlineData("Choking Tethers", true, false)]
    [InlineData("Unearth", false, false)]
    public async Task AStoredGameReplaysThePaidCostAndItsStackEntries(string name, bool waiting, bool triggered)
    {
        const int seed = 20261226;
        LiveTable Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: ["Plains", "Plains", "Island",
                "Wastes", "Wastes", "Wastes", "Wastes", "Wastes", "Wastes"]),
            new Seat(Battlefield: ["Short Sword", "Ornithopter"]), new Seat(), new Seat());

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        table.Seed = seed;
        table.KeepOpeningHands = true;
        using var live = table.Facade;
        var wave = (Card)table.In(table.Alice, ZoneType.Hand, name);
        GameSnapshot? saved = null;
        string? expected = null;
        Guid[]? entries = null;
        table.Observe = prompt =>
        {
            var boundary = waiting
                ? live.LiveStack.Count == 1 && live.LiveStack.Top is StackActivation && prompt.TargetsView is not null
                : prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && (triggered
                    ? live.LiveStack.Count == 2 && live.LiveStack.Top is TriggeredAbility
                    : live.LiveStack.Count == 1 && live.LiveStack.Top is StackActivation);
            if (saved is not null || !boundary) return;
            Assert.Equal(ZoneType.Graveyard, wave.Zone);
            entries = [.. live.LiveStack.GetEntryIds()];
            expected = Fingerprint(live);
            saved = live.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(wave.InstanceId, Cycling(wave).Id)));
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Position().Facade,
            facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        Assert.Equal(expected, Fingerprint(replay));
        Assert.Equal(entries!, replay.LiveStack.GetEntryIds());
        var source = triggered ? Assert.IsType<TriggeredAbility>(replay.LiveStack.Top).Source
            : Assert.IsType<StackActivation>(replay.LiveStack.Top).Source;
        Assert.Equal(wave.InstanceId, Assert.IsAssignableFrom<ICard>(source).InstanceId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForksKeepThePaidCostAndCanResolveDifferentBoards(bool stacked)
    {
        using var game = CyclingGame();
        var wave = game.Place(game.Alice, "Dismantling Wave", ZoneType.Hand);
        var victim = DestroyTargetInstructionGame.Trinket(game, game.Bob);
        game.AddMana(game.Alice, "6WW");
        Assert.True(await game.ActivateAsync(game.Alice, Cycling(wave)));
        if (stacked) await DefendingPlayerDamageInAGameTests.Announce(game, game.Alice);
        var original = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);

        var fork = SandboxGame.From(game.Game.Players, new GameRandom(59),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState,
            EmbeddedCardRepository.Shared);
        Assert.Equal(original, StateFingerprint.Of(fork.Game.Players, fork.Game.Services.Stack, fork.Game.Services.Triggers.PendingCount));
        var bob = fork.State.PlayerFor(game.Bob);
        var moved = Assert.Single(bob.Zones.Battlefield.GetCards(), card => card.InstanceId == victim.InstanceId);
        using (fork.Driver.Open())
        {
            fork.Game.Services.Zones.MoveCard(moved, ZoneType.Battlefield, ZoneType.Exile, bob);
            await fork.Driver.PriorityRoundAsync();
        }

        Assert.Equal(ZoneType.Exile, moved.Zone);
        Assert.Equal(original, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Theory]
    [InlineData("heuristic", false)]
    [InlineData("heuristic", true)]
    [InlineData("mcts", false)]
    [InlineData("mcts", true)]
    public async Task BotsCycleForTheVisibleTrade(string strategy, bool favourable)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 16)]);
        using var game = new TestGame(deck, deck);
        var you = game.Alice;
        var wave = game.Place(you, "Dismantling Wave", ZoneType.Hand);
        var losingSeat = favourable ? game.Bob : you;
        for (var i = 0; i < 4; i++)
            game.Place(losingSeat, "Juggernaut");
        game.AddMana(you, "6WW");
        game.SetTurn(game.Bob, Majik.Core.StateMachine.StepStateType.End);
        var bot = new BotPlayerAgent(you, new BotConfig("Default", Strategy: strategy, RandomSeed: 19, MaxMctsIterations: 24));
        using var scope = game.Game.EnterScope();
        var choice = await bot.ChoosePriorityActionAsync(game.Context(you));
        if (favourable)
            Assert.Same(Cycling(wave), Assert.IsType<PriorityAction.ActivateAbility>(choice).Ability);
        else
            Assert.Equal(PriorityAction.Pass, choice);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotsDoNotCycleToReturnOnlyTheirOwnPermanents(string strategy)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 16)]);
        using var game = new TestGame(deck, deck);
        var you = game.Alice;
        var wave = game.Place(you, "Resounding Wave", ZoneType.Hand);
        foreach (var name in new[] { "Llanowar Elves", "Grizzly Bears", "Short Sword", "Island" })
            game.Place(you, name);
        game.AddMana(you, "8WUB");
        var bot = new BotPlayerAgent(you, new BotConfig("Default", Strategy: strategy, RandomSeed: 19, MaxMctsIterations: 24));
        using var scope = game.Game.EnterScope();

        var choice = await bot.ChoosePriorityActionAsync(game.Context(you));

        Assert.NotSame(Cycling(wave), (choice as PriorityAction.ActivateAbility)?.Ability);
    }

    [Theory]
    [InlineData("heuristic")]
    [InlineData("mcts")]
    public async Task BotsDeclineDamageThatCouldOnlyHitTheirOwnCreature(string strategy)
    {
        var deck = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", 16)]);
        using var game = new TestGame(deck, deck);
        var you = game.Alice;
        var worthy = game.Place(you, "Deem Worthy", ZoneType.Hand);
        var elves = game.Place(you, "Llanowar Elves");
        game.SetAgent(you, new BotPlayerAgent(you, new BotConfig("Default", Strategy: strategy, RandomSeed: 19, MaxMctsIterations: 24)));
        game.AddMana(you, "3R");
        Assert.True(await game.ActivateAsync(you, Cycling(worthy)));
        await DefendingPlayerDamageInAGameTests.Announce(game, you);
        var firing = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(elves, Assert.Single(Assert.Single(firing.ChosenTargets)));

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Battlefield, elves.Zone);
    }
}
