using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DealDamageResolutionTests
{
    private const int Seed = 6121;

    private static Card Bolt(Player owner, int amount = 3) =>
        (Card)DefinitionBuild.Build(CardDefinition.Instant("Test Bolt", "{R}")
            .WithSpell(new SpellDef(Seq.Of(TargetSpec.CreaturePermanent),
                new EffectDef.DealDamage(new Affected.Target(0), new QuantityDef.Fixed(amount)))).Build(), owner);

    [Fact]
    public async Task OnlyTheCopyGetsItsControllersDoubler()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, "Angrath's Marauders");
        var wall = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var spell = game.Place(game.Alice, Bolt(game.Alice, 2), ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, spell, wall));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Equal(new[] { 4, 2 }, hits.Select(h => h.Amount));
    }

    [Fact]
    public async Task TheTriggerMakesTheCopyControllerSacrificeForTheCopy()
    {
        using var game = new TestGame(carol: new());
        var land = game.Place(game.Bob, "Mountain");
        var target = game.Place(game.Carol, "Phyrexian Obliterator");
        var spell = game.Place(game.Alice, Bolt(game.Alice, 1), ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, spell, target));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, land.Zone);
    }

    [Fact]
    public async Task TheCopyGetsItsControllersCounterReplacementOnly()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Bob, "Soul-Scar Mage");
        var wall = (Permanent)game.Place(game.Carol, "Wall of Stone");
        var spell = game.Place(game.Alice, Bolt(game.Alice, 2), ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, spell, wall));
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Bob);
        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Equal(2, Assert.Single(hits).Amount);
        Assert.Equal(2, wall.Counters.Count(Majik.Core.Counters.CounterType.MinusOneMinusOne));
    }

    private sealed class Deferred : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource<int> Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);
        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> orders, CancellationToken ct)
        {
            Asked.SetResult(orders.Count);
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Fact]
    public async Task ReturningWhileTheOrderIsPendingDoesNotDamageTheNewObject()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");
        var wall = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var shield = new PreventNextNDamageToCreatureShield(wall, 1);
        game.Services.Replacements.Register(shield);
        var spell = game.Place(game.Alice, Bolt(game.Alice), ZoneType.Hand);
        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, spell, wall));
        var agent = new Deferred();
        game.SetAgent(game.Bob, agent);
        var hits = game.Record<DamageDealtEvent>();
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(agent.Asked.Task, await Task.WhenAny(resolving, agent.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Equal(2, await agent.Asked.Task);
            Assert.False(resolving.IsCompleted);
            Assert.Empty(hits);
            game.Leave(wall, ZoneType.Hand);
            game.Enter(game.Bob, wall);
        }
        finally
        {
            agent.Answer.TrySetResult(1);
            await resolving.WaitAsync(HangGuard.Bound);
        }
        Assert.Empty(hits);
        Assert.Equal(1, shield.RemainingPool);
        Assert.Equal(0, wall.MarkedDamage);
    }

    [Fact]
    public async Task AStackCopyResolvesIndependentlyInTheSandbox()
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Furnace of Rath");
        live.Place(live.Bob, "Gisela, Blade of Goldnight");
        var wall = (Permanent)live.Place(live.Bob, "Wall of Stone");
        var spell = live.Place(live.Alice, Bolt(live.Alice), ZoneType.Hand);
        live.AddMana(live.Alice, "{R}");
        Assert.True(await live.CastAsync(live.Alice, spell, wall));
        SpellCopier.PushCopyOfTopSpell(live.Services.Stack, live.Services.Stack.Top!, live.Bob);
        var fork = SandboxGame.From(live.Players, new GameRandom(Seed), p =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueReplacementOrder(1);
            script.QueueReplacementOrder(0);
            return script;
        }, live.Services.Stack, live.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(5, ((Permanent)fork.State.CardMap[wall.InstanceId]).MarkedDamage);
        Assert.Equal(0, wall.MarkedDamage);
        live.Script(live.Bob).QueueReplacementOrder(1);
        live.Script(live.Bob).QueueReplacementOrder(0);
        await live.ResolveAsync();
        Assert.Equal(5, wall.MarkedDamage);
        Assert.Equal(Fingerprint(live.Game), Fingerprint(fork.Game));
    }

    private static string Fingerprint(Majik.Core.Game.Game game) =>
        StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount, includeStackIdentity: true);

    private static GameFacade Position()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Mountain", "Furnace of Rath"]),
            new Seat(Battlefield: ["Gisela, Blade of Goldnight", "Wall of Stone"]));
        table.StartInHand(table.Alice, Bolt(table.Alice));
        return table.Facade;
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]
    public async Task SavingAtTheReplacementQuestionResumesExactlyOnce(int answer, int damage)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var spell = live.Alice.Zones.Hand.GetCards().Single();
        var wall = Wall(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        PromptDto prompt;
        while (true)
        {
            prompt = await Next(prompts);
            if (prompt.ModeOptions is not null) break;
            GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([wall.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.Equal(2, prompt.ModeOptions.Count);
        Assert.Equal(0, wall.MarkedDamage);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); } while (restored.ModeOptions is null);
        Assert.Equal(prompt.ModeOptions, restored.ModeOptions);
        Assert.Equal(replay.Bob.Id, restored.PlayerId);
        Assert.Equal(Fingerprint(live.Game), Fingerprint(replay.Game));
        foreach (var (game, queue) in new[] { (live, prompts), (replay, replayPrompts) })
        {
            var hits = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(hits.Add);
            await game.SubmitAsync(new ChooseModeCommand(answer) { PlayerId = game.Bob.Id }).WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), (await Next(queue)).ExpectedKinds);
            Assert.Equal(damage, Assert.Single(hits).Amount);
            Assert.Equal(damage, Wall(game).MarkedDamage);
        }
        Assert.Equal(Fingerprint(live.Game), Fingerprint(replay.Game));
        using var finalIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var again = await GameFacade.FromSnapshot(live.SaveSnapshot(), Position).WaitAsync(HangGuard.Bound);
        Assert.Equal(Fingerprint(live.Game), Fingerprint(again.Game));
        Assert.Equal(damage, Wall(again).MarkedDamage);

        static Permanent Wall(GameFacade game) =>
            (Permanent)game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Wall of Stone");
        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }
}
