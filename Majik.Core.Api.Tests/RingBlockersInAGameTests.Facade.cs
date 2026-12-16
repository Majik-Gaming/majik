using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed partial class RingBlockersInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACopyReportsBothUnsupportedRingOccurrencesAndLeavesTheLiveGameAlone(bool stacked)
    {
        using var game = NewGame();
        var bearer = Body(game, game.Alice, "Bearer", 4, 9);
        var first = Body(game, game.Bob, "First blocker", 1, 6);
        var second = Body(game, game.Bob, "Second blocker", 2, 7);
        Tempt(game, bearer, 3);
        Fight(game, game.Alice, bearer, first, second);
        var observed = false;
        Exception? waitingVerificationError = null;

        void Verify()
        {
            if (observed) return;
            observed = true;
            var waiting = game.Services.Triggers.WaitingOrDelayed.Where(t => t.Source == game.Alice).ToArray();
            var ids = game.Services.Stack.GetEntryIds();
            var expected = LivePosition();
            foreach (var stack in new[] { game.Services.Stack, null })
            {
                var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent(), stack);
                fork.State.IsComplete.Should().BeFalse();
                if (stacked)
                {
                    ids.Should().HaveCount(2).And.OnlyHaveUniqueItems();
                    fork.State.StackCopyIssues.Should().Equal(ids.Select((id, ordinal) => new StackCopyIssue(
                        ordinal, id, StackCopyKind.Trigger, StackCopyReason.UnsupportedTrigger)));
                    fork.State.OccurrenceIssues.Should().BeEmpty();
                }
                else
                {
                    waiting.Should().HaveCount(2);
                    waiting.Select(t => t.Id).Should().OnlyHaveUniqueItems();
                    fork.State.OccurrenceIssues.Should().Equal(waiting.Select((t, ordinal) =>
                        new TriggerOccurrenceIssue(TriggerOccurrenceLocation.Waiting, ordinal, t.Id, null,
                            StackCopyReason.UnsupportedTrigger)));
                    fork.State.StackCopyIssues.Should().BeEmpty();
                }
                LivePosition().Should().Be(expected);
            }
        }

        string LivePosition() => StateFingerprint.Of(game.Players, game.Services.Stack,
            game.Services.Triggers.PendingCount, includeStackIdentity: true);

        if (stacked) AtPriority(game, game.Alice, Blocks, Verify);
        else game.Services.EventBus.Subscribe<BlockersDeclaredEvent>(_ =>
        {
            try { Verify(); }
            catch (Exception error) { waitingVerificationError = error; }
        });
        var sacrifices = game.Record<PermanentSacrificedEvent>();

        await game.RunTurnAsync(game.Alice);

        observed.Should().BeTrue();
        waitingVerificationError.Should().BeNull();
        sacrifices.Select(e => e.SacrificedCard).Should().BeEquivalentTo(new[] { first, second });
    }

    [Theory]
    [InlineData("Alice waiting")]
    [InlineData("Alice stacked")]
    [InlineData("Bob stacked")]
    public async Task DeparturesHandleBothRingFirings(string when)
    {
        var table = FacadeTable();
        using var facade = table.Facade;
        var player = when == "Bob stacked" ? table.Bob : table.Alice;
        var count = -1;
        var resolved = 0;
        Task? departure = null;
        var sacrifices = new List<PermanentSacrificedEvent>();
        facade.EventBus.Subscribe<PermanentSacrificedEvent>(sacrifices.Add);
        facade.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (facade.CurrentPhase == Blocks && e.StackObject is TriggeredAbility { Source: var source }
                && source == table.Alice) resolved++;
        });

        if (when == "Alice waiting")
            facade.EventBus.Subscribe<BlockersDeclaredEvent>(_ =>
            {
                if (departure != null) return;
                count = facade.Triggers.WaitingOrDelayed.Count(t => t.Source == table.Alice);
                departure = facade.ConcedeAsync(player.Id);
            });
        else
            table.Observe = p =>
            {
                if (departure != null || facade.CurrentPhase != Blocks
                    || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
                count = facade.LiveStack.GetAll().OfType<TriggeredAbility>().Count(t => t.Source == table.Alice);
                departure = facade.ConcedeAsync(player.Id);
            };

        await table.RunAsync(_ => null, maxTurns: 1);

        count.Should().Be(2);
        departure.Should().NotBeNull();
        await departure!.WaitAsync(HangGuard.Bound);
        facade.Seats.Count(p => !p.HasLost).Should().Be(2);
        resolved.Should().Be(when == "Bob stacked" ? 2 : 0);
        sacrifices.Should().BeEmpty();
    }

    [Fact]
    public async Task OrderAndStackNameEachBlockerWithoutRevealingTheFaceDownCardAndReplayContinues()
    {
        using var original = FacadeTable().Facade;
        using var play = new FacadePlay(original);
        play.Subscribe();
        await original.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(58));
        var order = await play.Until(p => p.TriggerOptions != null
            || original.CurrentPhase == Blocks && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        var entries = order.TriggerOptions;
        entries.Should().NotBeNull("two Ring firings require an order");
        var options = entries!;
        options.Should().HaveCount(2);
        options.Select(o => o.TriggerId).Should().OnlyHaveUniqueItems();
        options.Should().ContainSingle(o => o.Text.Contains("Visible blocker"));
        options.Should().ContainSingle(o => o.Text.Contains("face-down") && !o.Text.Contains("Hidden blocker"));

        await play.Answer(order, new OrderTriggersCommand(options.Reverse().Select(o => o.TriggerId).ToArray()));
        var stacked = await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        var descriptions = original.GetState().Stack.Select(o => o.Description).ToArray();
        descriptions.Should().BeEquivalentTo(options.Select(o => o.Text));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        using var copy = await GameFacade.FromSnapshot(saved, () => FacadeTable().Facade).WaitAsync(HangGuard.Bound);
        copy.GetState().Stack.Select(o => o.Description).Should().Equal(descriptions);

        using var replay = new FacadePlay(copy);
        replay.Subscribe();
        await play.Answer(stacked, new PassPriorityCommand());
        var pending = copy.RemoteAgentOf(copy.Alice.Id).PendingPayload;
        pending.Should().NotBeNull();
        await copy.SubmitAsync(new PassPriorityCommand { PlayerId = copy.Alice.Id }).WaitAsync(HangGuard.Bound);
        await play.Until(_ => original.CurrentPhase == StepStateType.PostCombatMain);
        await replay.Until(_ => copy.CurrentPhase == StepStateType.PostCombatMain);

        Position(copy).Should().Be(Position(original));
        original.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();
        copy.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    private static LiveTable FacadeTable()
    {
        var table = LiveTable.Create(new Seat(), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        var bearer = new Creature("Bearer", "{1}", 2, 9) { Owner = table.Alice };
        var first = new Creature("Visible blocker", "{1}", 1, 9) { Owner = table.Bob };
        var second = new Creature("Hidden blocker", "{1}", 1, 9) { Owner = table.Bob };
        table.Facade.Place(table.Alice, bearer, ZoneType.Battlefield);
        table.Facade.Place(table.Bob, first, ZoneType.Battlefield);
        table.Facade.Place(table.Bob, second, ZoneType.Battlefield);
        second.MarkFaceDown();
        // Both the public characteristics of the face-down blocker and the actual
        // power of the other are weak enough to block the bearer.
        table.Attack.Add(bearer.InstanceId);
        table.Blocks.Add((first.InstanceId, bearer.InstanceId));
        table.Blocks.Add((second.InstanceId, bearer.InstanceId));
        for (var i = 0; i < 3; i++)
            table.Alice.TheRingTemptsYou(bearer, table.Facade.EventBus, table.Facade.Triggers, () => table.Facade.Seats);
        return table;
    }

    private static string Position(GameFacade game) => Regex.Replace(
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "");

    private sealed class FacadePlay(GameFacade game) : IDisposable
    {
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private IDisposable? _subscription;

        public void Subscribe() => _subscription ??= game.SubscribePrompts(p => _prompts.Writer.TryWrite(p));

        public async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            Subscribe();
            while (true)
            {
                var prompt = await _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (stop(prompt)) return prompt;
                await Answer(prompt, DefaultAnswer(prompt));
            }
        }

        private GameCommand DefaultAnswer(PromptDto prompt)
        {
            var bearer = game.Alice.Zones.Battlefield.GetCards().Single();
            return prompt.ExpectedKinds[0] switch
            {
                nameof(MulliganCommand) => new MulliganCommand(true),
                nameof(DeclareAttackersCommand) => new DeclareAttackersCommand(
                    [new AttackerDeclarationDto(bearer.InstanceId, game.Bob.Id)]),
                nameof(DeclareBlockersCommand) => new DeclareBlockersCommand(game.Bob.Zones.Battlefield.GetCards()
                    .Select(c => new BlockerDeclarationDto(c.InstanceId, bearer.InstanceId)).ToArray()),
                nameof(ChooseDamageDivisionCommand) => new ChooseDamageDivisionCommand(prompt.DamageDivisionView!.Targets
                    .Select(t => new DamageDivisionAllocationDto(t.TargetId,
                        t.TargetId == game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Visible blocker").InstanceId
                            ? prompt.DamageDivisionView.TotalDamage : 0)).ToArray()),
                nameof(ChoiceCommand) => new ChoiceCommand(prompt.ChoiceView!.Kind, [prompt.ChoiceOptions![0].Id]),
                nameof(OrderTriggersCommand) => new OrderTriggersCommand(prompt.TriggerOptions!.Select(o => o.TriggerId).ToArray()),
                _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
            };
        }

        public Task Answer(PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        public void Dispose() => _subscription?.Dispose();
    }
}
