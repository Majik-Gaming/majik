using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Layers;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class BushidoInAGameTests
{
    private const string Retainer = "Devoted Retainer";
    private const string Bear = "Grizzly Bears";

    [Fact]
    [ProvesKeywordMechanism(KeywordEnforcement.BinderTrigger, Retainer, "Bushido")]
    public Task BlockingATwoTwoTriggersOnce() => DeclareBlocks(bearerAttacks: false);

    [Fact]
    public Task TwoBlockersTriggerTheAttackerOnce() => DeclareBlocks(bearerAttacks: true);

    private static async Task DeclareBlocks(bool bearerAttacks)
    {
        var table = bearerAttacks
            ? LiveTable.Create(new Seat(Battlefield: [Retainer]), new Seat(Battlefield: [Bear, Bear]))
            : LiveTable.Create(new Seat(Battlefield: [Bear]), new Seat(Battlefield: [Retainer]));
        using var facade = table.Facade;
        var bearer = (Permanent)table.In(bearerAttacks ? table.Alice : table.Bob, ZoneType.Battlefield, Retainer);
        var attacker = Assert.Single(table.Alice.Zones.Battlefield.GetCards());
        table.Attack.Add(attacker.InstanceId);
        foreach (var blocker in table.Bob.Zones.Battlefield.GetCards())
            table.Blocks.Add((blocker.InstanceId, attacker.InstanceId));
        var bonuses = new List<(int, int)>();
        var sawPending = false;
        table.Observe = prompt =>
        {
            var firings = Firings(facade).ToArray();
            if (sawPending || firings.Length == 0 || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            Assert.Single(firings);
            Assert.Equal((1, 1), Pt(bearer));
            sawPending = true;
        };
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Bushido" }) bonuses.Add(Pt(bearer));
        });

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.Equal([(2, 2)], bonuses);
        Assert.True(sawPending);
    }

    private static IEnumerable<TriggeredAbility> Firings(GameFacade facade) =>
        facade.LiveStack.GetAll().OfType<TriggeredAbility>().Where(t => t.KeywordName == "Bushido");

    private static (int, int) Pt(Permanent p) => (p.GetEffectivePower(), p.GetEffectiveToughness());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLeaversFiringIsRemovedAndABystandersConcessionLeavesItAlone(bool controllerLeaves)
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Retainer]), new Seat(Battlefield: ["Ornithopter"]), new Seat());
        using var game = table.Facade;
        var bearer = (Permanent)table.In(table.Alice, ZoneType.Battlefield, Retainer);
        var blocker = table.In(table.Bob, ZoneType.Battlefield, "Ornithopter");
        table.Attack.Add(bearer.InstanceId);
        table.Blocks.Add((blocker.InstanceId, bearer.InstanceId));
        var leaver = controllerLeaves ? table.Alice : table.Carol;
        Task? concession = null;
        table.CancelPrompt = _ =>
        {
            if (concession is not null || !Firings(game).Any()) return false;
            concession = game.ConcedeAsync(leaver.Id);
            return true;
        };
        var bonuses = RecordBonuses(game, bearer);

        await table.RunAsync(_ => null);

        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        Assert.Empty(table.Problems);
        Assert.True(leaver.HasLost);
        Assert.Equal(controllerLeaves ? [] : new[] { (2, 2) }, bonuses);
    }

    [Fact]
    public async Task ASerializedPendingPairReplaysInOrderThroughCleanup()
    {
        const string name = "Replay bearer";
        static GameFacade Position()
        {
            var table = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Wall of Runes"]), new Seat());
            var definition = CardDefinition.Creature(name, "", 0, 20)
                .WithAbility(new AbilityDef.Keyword("Bushido") { Value = 2 })
                .WithAbility(new AbilityDef.Keyword("Bushido") { Value = 5 });
            table.PlaceBuilt(table.Alice, DefinitionBuild.Build(definition, table.Alice));
            return table.Facade;
        }
        static Permanent Bearer(GameFacade game) => Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(),
            p => p.Name == name);

        using var live = Position();
        var bearer = Bearer(live);
        var blocker = Assert.Single(live.Bob.Zones.Battlefield.GetCards());
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscribed = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(1)).WaitAsync(HangGuard.Bound);
        var pending = await Read(prompts.Reader);
        while (!pending.ExpectedKinds.Contains(nameof(PassPriorityCommand)) || Firings(live).Count() != 2)
        {
            GameCommand command =
                pending.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                    ? new DeclareAttackersCommand([new(bearer.InstanceId, live.Bob.Id)])
                : pending.ExpectedKinds.Contains(nameof(DeclareBlockersCommand)) && pending.PlayerId == live.Bob.Id
                    ? new DeclareBlockersCommand([new(blocker.InstanceId, bearer.InstanceId)])
                : SnapshotReplayTests.NextCommand(live, pending);
            await live.SubmitAsync(command with { PlayerId = pending.PlayerId }).WaitAsync(HangGuard.Bound);
            pending = await Read(prompts.Reader);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replay = await GameFacade.FromSnapshot(saved, Position).WaitAsync(HangGuard.Bound);
        var rebuilt = Bearer(replay);
        Assert.Equal((0, 20), Pt(rebuilt));
        Assert.Equal(Firings(live).Select(t => (t.KeywordValue, t.Controller.Name)),
            Firings(replay).Select(t => (t.KeywordValue, t.Controller.Name)));
        Assert.All(Firings(replay), firing =>
        {
            Assert.Same(replay.Alice, firing.Controller);
            Assert.Same(rebuilt, firing.TriggeringObject?.Card);
        });
        var liveBonuses = RecordBonuses(live, bearer);
        var replayBonuses = RecordBonuses(replay, rebuilt);
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replaySubscription = replay.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));

        var liveCommands = await ToCleanup(live, prompts.Reader, pending.PlayerId);
        var replayCommands = await ToCleanup(replay, replayPrompts.Reader,
            replay.Seats.Single(s => replay.RemoteAgentOf(s.Id).HasPending).Id);

        Assert.Equal(2, liveBonuses.Count);
        Assert.Equal((7, 27), liveBonuses[^1]);
        Assert.Equal(liveBonuses, replayBonuses);
        Assert.Equal((0, 20), Pt(bearer));
        Assert.Equal(Pt(bearer), Pt(rebuilt));
        Assert.Equal(liveCommands, replayCommands);
    }

    private static List<(int, int)> RecordBonuses(GameFacade game, Permanent bearer)
    {
        var bonuses = new List<(int, int)>();
        game.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Bushido" }) bonuses.Add(Pt(bearer));
        });
        return bonuses;
    }

    private static Task<PromptDto> Read(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<string> ToCleanup(GameFacade game, ChannelReader<PromptDto> prompts, Guid seat)
    {
        GameCommand command = new PassPriorityCommand();
        int? throughCleanup = null;
        game.EventBus.Subscribe<TurnStartedEvent>(e =>
        {
            if (e.TurnNumber == 2) throughCleanup = game.Log.Count;
        });
        while (throughCleanup is null)
        {
            await game.SubmitAsync(command with { PlayerId = seat }).WaitAsync(HangGuard.Bound);
            var prompt = await Read(prompts);
            if (throughCleanup is not null) break;
            seat = prompt.PlayerId;
            command = SnapshotReplayTests.NextCommand(game, prompt);
        }
        var seats = game.Seats.Select(p => p.Id).ToArray();
        return JsonSerializer.Serialize(game.Log.Through(throughCleanup.Value).Select(e => new
        {
            Kind = e.Command.GetType().Name,
            Seat = Array.IndexOf(seats, e.Command.PlayerId),
            e.Operands,
        }));
    }
}
