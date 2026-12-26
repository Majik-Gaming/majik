using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedArtifactAnimationInAGameTests
{
    [Fact]
    public async Task CancellingManaPaymentMakesNoActivationAndSpendsNothing()
    {
        var table = ReplayPosition();
        using var facade = table.Facade;
        var source = Keyrune(facade);
        var activation = AnimationOf(source);
        var events = new List<AbilityActivatedEvent>();
        facade.EventBus.Subscribe<AbilityActivatedEvent>(events.Add);
        table.CancelAt = prompt => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand));

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, activation.Id)), maxTurns: 1);

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().Contain(prompt => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Should().OnlyContain(card => !card.IsTapped);
        events.Should().BeEmpty();
        facade.LiveStack.Count.Should().Be(0);
        LayerState(source).Should().Be((false, 0, 0, "", false));
    }

    [Fact]
    public async Task ADepartingActivatorLeavesNoRestrictionOnTheOwnersArtifact()
    {
        using var game = new TestGame(carol: new());
        var source = ScenarioKit.Steal(game, game.Alice, game.Carol, "Dimir Keyrune");
        await Animate(game, source, "{U}{B}");
        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        game.Services.Stack.GetAll().Should().BeEmpty();
        source.Controller.Should().Be(game.Alice);
        AssertReverted(game, source, []);
    }

    [Fact]
    public async Task AnActivationCopiedByAThirdSeatStillAnimatesTheSameSourceWithoutPayingAgain()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Dimir Keyrune");
        await Animate(game, source, "{U}{B}");
        var stack = game.Services.Stack;
        var original = Assert.IsType<StackActivation>(stack.Top);
        var copy = OntoTheStack.CopyActivation(stack, original, game.Carol, game.Services.EventBus);
        copy.Should().NotBeNull();
        stack.Count.Should().Be(2);

        game.Services.Effects.Register(ControlEffects.Gain(source, game.Bob));
        source.Controller.Should().Be(game.Bob);
        await game.ResolveAsync();

        AssertAnimated(game, source, Expected(source.Name));
        game.Players.Should().OnlyContain(player => player.ManaPool.IsEmpty);
        source.Controller.Should().Be(game.Bob);
    }

    [Fact]
    public async Task NestedForksKeepTheResolvedAnimationUntilTheirOwnCleanup()
    {
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, "Dimir Keyrune");
        await Animate(game, source, "{U}{B}");
        await game.ResolveAsync();

        var fork = SandboxGame.From(game.Players, new GameRandom(6240), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var forkScope = fork.Driver.Open();
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(6240), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, game.Services.Cards);
        using var nestedScope = nested.Driver.Open();
        fork.State.IsComplete.Should().BeTrue();
        nested.State.IsComplete.Should().BeTrue();
        var forkSource = (Permanent)fork.State.CardMap[source.InstanceId];
        var nestedSource = (Permanent)nested.State.CardMap[source.InstanceId];
        LayerState(forkSource).Should().Be(LayerState(source));
        LayerState(nestedSource).Should().Be(LayerState(source));

        await nested.Driver.RunTurnAsync(nested.State.PlayerFor(fork.State.PlayerFor(game.Alice)), 2);

        LayerState(nestedSource).Should().Be((false, 0, 0, "", false));
        LayerState(forkSource).Should().Be((true, 2, 2, "Blue,Black", true));
        LayerState(source).Should().Be(LayerState(forkSource));
    }

    [Fact]
    public async Task ReplayRestoresTheAnnouncedActivationAndTheResolvedLayers()
    {
        const int seed = 6240;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = ReplayPosition();
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var source = Keyrune(facade);
        var activation = AnimationOf(source);
        var snapshots = new List<(GameSnapshot Save, string Fingerprint)>();
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if ((snapshots.Count == 0 && table.StackCount == 1)
                || (snapshots.Count == 1 && LayerState(source).Unblockable))
                snapshots.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };

        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, activation.Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        snapshots.Should().HaveCount(2);

        for (var i = 0; i < snapshots.Count; i++)
        {
            var (save, fingerprint) = snapshots[i];
            var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(roundTrip, () => ReplayPosition().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(fingerprint);

            if (i == 1) continue;
            replay.LiveStack.GetAll().Should().ContainSingle().Which.Should().BeOfType<StackActivation>();
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Fingerprint(replay).Should().Be(snapshots[1].Fingerprint);
        }
    }

    private static LiveTable ReplayPosition() => LiveTable.Create(
        new Seat(Battlefield: ["Dimir Keyrune", "Island", "Swamp"]),
        new Seat(Battlefield: ["Grizzly Bears"]), new Seat());

    private static Permanent Keyrune(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Dimir Keyrune");

    private static string Fingerprint(GameFacade game) =>
        $"{StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount)}{LayerState(Keyrune(game))}";

    private static (bool Creature, int Power, int Toughness, string Colors, bool Unblockable) LayerState(Permanent source) =>
        (CurrentCharacteristics.HasType(source, CardType.Creature), source.GetEffectivePower(), source.GetEffectiveToughness(),
            string.Join(',', source.GetEffectiveColors().Order()),
            source.ActiveEffects!.HasRestriction(source, CombatRestriction.CannotBeBlocked));
}
