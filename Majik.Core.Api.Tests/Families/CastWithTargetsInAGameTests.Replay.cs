using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CastWithTargetsInAGameTests
{
    private const string Dredger = "Fixture Dredger";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task AStackedDrawSurvivesSavingAndReplaying(int seats, bool heroic)
    {
        const int seed = 350947752;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, heroic ? "Giant Growth" : "Shock");
        var target = heroic ? table.In(table.Alice, ZoneType.Battlefield, "Gnarlback Rhino").InstanceId : table.Bob.Id;
        GameSnapshot? saved = null;
        string? after = null;
        table.Observe = _ =>
        {
            if (saved is not null && after is null && facade.LiveStack.IsEmpty)
                after = StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);
        };
        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (saved is null && facade.LiveStack.Top is TriggeredAbility fired)
            {
                Assert.Equal(1, fired.TriggeringAmount);
                saved = facade.SaveSnapshot();
            }
            if (cast || prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) != true) return null;
            cast = true;
            table.TargetOrder.Enqueue(target);
            return LiveTable.Cast(spell);
        });

        table.Problems.Should().BeEmpty();
        Assert.NotNull(saved);
        Assert.NotNull(after);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!,
            () => Position().Facade, game => game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var firing = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Same(replay.Alice, firing.Controller);
        Assert.Equal(1, firing.TriggeringAmount);
        var hand = replay.Alice.Zones.Hand.Count;
        var prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (prompts.Reader.TryRead(out var newer)) prompt = newer;
        while (replay.LiveStack.Count > 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        }

        Assert.Equal(hand + 1, replay.Alice.Zones.Hand.Count);
        Assert.Equal(after, StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        LiveTable Position()
        {
            var alice = heroic
                ? new Seat(Hand: ["Giant Growth"], Battlefield: ["Gnarlback Rhino", "Forest"])
                : new Seat(Hand: ["Shock"], Battlefield: [Bibliophile, "Mountain"]);
            var position = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            position.KeepOpeningHands = true;
            return position;
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheSecondDrawWaitsForItsReplacement(int seats)
    {
        using var game = Table(seats);
        game.SetTurn(game.Alice);
        var source = game.Place(game.Alice, Bibliophile);
        var target = game.Players[^1];
        await CastTwoOccurrences(game, game.Alice, target);
        var draws = game.Record<CardDrawnEvent>();
        var decision = new WaitingDredge();
        game.SetAgent(game.Alice, decision);
        ICard? dredger = null;
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ =>
        {
            if (dredger is not null) return;
            var definition = CardDefinition.Creature(Dredger, "{G}", 1, 1).Build();
            dredger = game.Place(game.Alice, DefinitionBuild.Build(definition, game.Alice), ZoneType.Graveyard);
            DredgeFactory.Build(dredger, 5, game.Services.Replacements);
        });

        var resolving = game.ResolveAsync();
        try
        {
            var first = await Task.WhenAny(resolving, decision.Asked.Task).WaitAsync(HangGuard.Bound);
            if (first == resolving) await resolving;
            Assert.Same(decision.Asked.Task, first);
            Assert.Single(draws);
            Assert.Equal(ZoneType.Graveyard, dredger!.Zone);
            if (seats == 4) game.Game.Leave(target, LeaveReason.Conceded);
            else game.Services.Effects.Register(ControlEffects.Gain((Permanent)source, target));
        }
        finally
        {
            decision.Answer.TrySetResult(true);
        }

        await resolving.WaitAsync(HangGuard.Bound);
        Assert.Single(draws);
        Assert.Equal(ZoneType.Hand, dredger!.Zone);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
    }

    private sealed class WaitingDredge : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal(Dredger, sourceCardName);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
