using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEntryOrAttackInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderEntryOnTheStackSavesAndReplaysTheSameCounterAndReveals(int seats)
    {
        const int seed = 509;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var cancel = new CancellationTokenSource();
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var actualEvents = Observe(live);
        try
        {
            await live.StartFullGameAsync(maxTurns: 3, rng: new GameRandom(seed), firstPlayerSlot: 0, ct: cancel.Token);
            var prompt = await Next(prompts.Reader);
            while (live.LiveStack.Top is not TriggeredAbility { Definition.When: TriggerDef.WatchedEntersOrAttacks })
            {
                var commander = live.Alice.Zones.Command.CardsView.SingleOrDefault();
                GameCommand answer = prompt.ExpectedKinds.Contains(nameof(MulliganCommand)) ? new MulliganCommand(true)
                    : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : prompt.PlayerId == live.Alice.Id && commander is not null
                        && prompt.LegalActions?.CastableCardIds.Contains(commander.InstanceId) == true ? LiveTable.Cast(commander)
                    : new PassPriorityCommand();
                await Answer(live, prompt, answer);
                prompt = await Next(prompts.Reader);
            }

            var original = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
            var pending = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var final = await Finish(live, prompts.Reader, prompt);
            Assert.StartsWith("counter ", actualEvents[0], StringComparison.Ordinal);
            Assert.StartsWith("revealed ", actualEvents[1], StringComparison.Ordinal);
            Assert.StartsWith("land ", actualEvents[^1], StringComparison.Ordinal);

            List<string> replayEvents = [];
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(pending, Position, facade =>
            {
                replayEvents = Observe(facade);
                facade.SubscribePrompts(offer => replayPrompts.Writer.TryWrite(offer));
            }, cancel.Token).WaitAsync(HangGuard.Bound);
            var copied = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
            Assert.Equal(original.TriggeringObject?.Object, copied.TriggeringObject?.Object);

            var replayPrompt = await Next(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var queued)) replayPrompt = queued;
            Assert.Equal(prompt.ExpectedKinds, replayPrompt.ExpectedKinds);
            Assert.Equal(final, await Finish(replay, replayPrompts.Reader, replayPrompt));
            Assert.Equal(actualEvents, replayEvents);
        }
        finally
        {
            await cancel.CancelAsync();
        }

        GameFacade Position()
        {
            var repository = EmbeddedCardRepository.Shared;
            ICard Shell(string name) => DeckCardShellBuilder.Build(repository.GetByName(name)!);
            var setup = Enumerable.Range(0, seats).Select(index =>
            {
                var commander = Shell(index == 0 ? Janice : Isamaru);
                return new SeatSetup($"Seat {index}", [commander, .. Enumerable.Repeat("Forest", 24).Select(Shell),
                    .. Enumerable.Repeat("Grizzly Bears", 36).Select(Shell)]) { Commanders = [commander] };
            }).ToArray();
            var facade = GameFacade.Create(new GameSetup(setup, repository, new GameOptions { Format = GameFormat.Commander }));
            foreach (var land in facade.Alice.Zones.Library.CardsView.Take(4).ToArray())
            {
                facade.Alice.Zones.Library.RemoveCard(land);
                StartingPosition.Put(facade, facade.Alice, land, ZoneType.Battlefield);
            }
            return facade;
        }

        static List<string> Observe(GameFacade facade)
        {
            var events = new List<string>();
            facade.EventBus.Subscribe<CounterAddedEvent>(add => events.Add($"counter {add.Target.Ref} {add.Amount}"));
            facade.EventBus.Subscribe<CardRevealedEvent>(reveal => events.Add($"revealed {reveal.Card.InstanceId}"));
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { FromZone: ZoneType.Library, ToZone: ZoneType.Battlefield, ArrivedCard: Permanent land })
                    events.Add($"land {land.Ref} {land.IsTapped}");
            });
            return events;
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        static Task Answer(GameFacade game, PromptDto prompt, GameCommand answer) =>
            game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade game, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (game.LiveStack.Count > 0)
            {
                await Answer(game, prompt, new PassPriorityCommand());
                prompt = await Next(reader);
            }
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayForkAtTriggerOrderingCanChooseTheOppositeOrder(int seats)
    {
        const int seed = 661;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = OrderedPosition();
        using var live = table.Facade;
        var attackers = live.Alice.Zones.Battlefield.CardsView.Where(live.Game.Commanders.IsCommander).ToArray();
        Assert.Equal(2, attackers.Length);
        table.AttackAnswer = _ => new DeclareAttackersCommand([.. attackers.Select(card => new AttackerDeclarationDto(card.InstanceId, live.Bob.Id))]);
        var liveOrder = new List<Guid>();
        live.EventBus.Subscribe<CounterAddedEvent>(counter => liveOrder.Add(counter.Target.InstanceId));
        GameSnapshot? saved = null;
        table.OrderAnswer = prompt =>
        {
            Assert.NotNull(prompt.TriggerOptions);
            var offered = prompt.TriggerOptions;
            Assert.Equal(2, offered.Count);
            saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
            return new OrderTriggersCommand([.. offered.Select(trigger => trigger.TriggerId)]);
        };

        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal(2, liveOrder.Count);
        var fingerprint = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount);

        var channel = Channel.CreateUnbounded<PromptDto>();
        var replayOrder = new List<Guid>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var fork = await GameFacade.FromSnapshot(saved, () => OrderedPosition().Facade, facade =>
        {
            facade.SubscribePrompts(prompt => channel.Writer.TryWrite(prompt));
            facade.EventBus.Subscribe<CounterAddedEvent>(counter => replayOrder.Add(counter.Target.InstanceId));
        }).WaitAsync(HangGuard.Bound);
        var offer = await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (channel.Reader.TryRead(out var newer)) offer = newer;
        Assert.NotNull(offer.TriggerOptions);
        await fork.SubmitAsync(new OrderTriggersCommand([.. offer.TriggerOptions.Select(trigger => trigger.TriggerId).Reverse()])
            { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        while (fork.LiveStack.Count > 0)
        {
            var next = await channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            await fork.SubmitAsync(new PassPriorityCommand { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        Assert.Equal(liveOrder.AsEnumerable().Reverse(), replayOrder);
        Assert.Equal(fingerprint, StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));

        LiveTable OrderedPosition()
        {
            var first = new Seat(Battlefield: [Janice, Isamaru, Yargle], Library: ["Forest", "Island"]);
            var position = seats == 2 ? LiveTable.Create(first, new Seat())
                : LiveTable.Create(first, new Seat(), new Seat(), new Seat());
            position.Seed = seed;
            position.KeepOpeningHands = true;
            foreach (var permanent in position.Alice.Zones.Battlefield.CardsView.OfType<Permanent>())
                if (permanent.Name is Isamaru or Yargle)
                    position.Facade.Game.Commanders.Designate(permanent, position.Alice, null);
            return position;
        }
    }
}
