using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FixedLandAnimationInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellingPaymentOrConcedingAtThePromptDoesNotAnimateTheLand(bool concede)
    {
        var table = ReplayPosition();
        using var facade = table.Facade;
        var source = TarPit(facade);
        var ability = AnimationOf(source);
        var activated = new List<AbilityActivatedEvent>();
        facade.EventBus.Subscribe<AbilityActivatedEvent>(activated.Add);
        Task? departure = null;
        if (concede)
        {
            table.CancelPrompt = prompt =>
            {
                if (!IsManaPrompt(prompt) || departure is not null) return false;
                departure = facade.ConcedeAsync(table.Alice.Id);
                return true;
            };
        }
        else
        {
            table.CancelAt = IsManaPrompt;
        }
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 1);
        if (concede) await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Prompts.Should().Contain(prompt => IsManaPrompt(prompt) && prompt.ExpectedKinds.Contains(nameof(CancelCastCommand)));
        facade.LiveStack.Count.Should().Be(0);
        activated.Should().BeEmpty();
        AnimationState(source).Should().Be((false, 0, 0, false));
    }

    [Fact]
    public async Task CopyingTarPitsActivationWithAnotherControllerStillNamesTheSameLand()
    {
        using var game = new TestGame(carol: new());
        var source = (Permanent)game.Place(game.Alice, "Creeping Tar Pit");
        var originalObject = source.Ref;
        game.Services.Effects.Register(ControlEffects.Gain(source, game.Carol));
        await Activate(game, source, "{1}{U}{B}");
        var stack = game.Services.Stack;
        OntoTheStack.CopyActivation(stack, Assert.IsType<StackActivation>(stack.Top), game.Bob, game.Services.EventBus)
            .Should().NotBeNull();
        var departure = game.Game.ConcedeWhenNextChecked(game.Carol);
        await game.ResolveAsync();
        await departure.WaitAsync(HangGuard.Bound);

        source.Controller.Should().Be(game.Alice);
        source.Zone.Should().Be(ZoneType.Battlefield);
        source.Ref.Should().Be(originalObject);
        stack.Count.Should().Be(0);
        AssertAnimated(game, source, Lands.Single(land => land.Name == source.Name));
        game.Players.Should().OnlyContain(seat => seat.ManaPool.IsEmpty);
    }

    [Fact]
    public async Task NestedForksKeepBothInstructionsUntilTheirOwnCleanup()
    {
        using var game = new TestGame(new(Deck: ScenarioKit.Library));
        var source = (Permanent)game.Place(game.Alice, "Creeping Tar Pit");
        await Activate(game, source, "{1}{U}{B}");
        await game.ResolveAsync();

        var fork = SandboxGame.From(game.Players, new GameRandom(6326), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using var forkScope = fork.Driver.Open();
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(6326), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        using var nestedScope = nested.Driver.Open();
        fork.State.IsComplete.Should().BeTrue();
        nested.State.IsComplete.Should().BeTrue();
        var forkLand = (Permanent)fork.State.CardMap[source.InstanceId];
        var nestedLand = (Permanent)nested.State.CardMap[source.InstanceId];
        AnimationState(nestedLand).Should().Be(AnimationState(source));

        await nested.Driver.RunTurnAsync(nested.State.PlayerFor(fork.State.PlayerFor(game.Alice)), 2);
        AnimationState(nestedLand).Should().Be((false, 0, 0, false));
        AnimationState(forkLand).Should().Be((true, 3, 2, true));
        AnimationState(source).Should().Be(AnimationState(forkLand));
    }

    [Fact]
    public async Task SaveAndReplayPreserveThePendingActivationAndTheResolvedInstructions()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(6326));
        var table = ReplayPosition();
        table.KeepOpeningHands = true;
        using var facade = table.Facade;
        var source = TarPit(facade);
        var ability = AnimationOf(source);
        var saves = new List<(GameSnapshot Save, string Fingerprint)>();
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && ((saves.Count == 0 && table.StackCount == 1) || (saves.Count == 1 && AnimationState(source).Unblockable)))
                saves.Add((facade.SaveSnapshot(), Fingerprint(facade)));
        };
        await table.RunAsync(table.InMain(() => new ActivateAbilityCommand(source.InstanceId, ability.Id)), maxTurns: 1);
        table.Problems.Should().BeEmpty();
        saves.Should().HaveCount(2);
        for (var index = 0; index < saves.Count; index++)
        {
            var (save, fingerprint) = saves[index];
            var restored = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(save))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(6326));
            using var replay = await GameFacade.FromSnapshot(restored, () => ReplayPosition().Facade).WaitAsync(HangGuard.Bound);
            Fingerprint(replay).Should().Be(fingerprint);
            if (index != 0) continue;

            replay.LiveStack.GetAll().Should().ContainSingle().Which.Should().BeOfType<StackActivation>();
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var subscription = replay.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            var seat = replay.Seats.Single(player => replay.RemoteAgentOf(player.Id).HasPending).Id;
            while (replay.LiveStack.Count > 0)
            {
                await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat }).WaitAsync(HangGuard.Bound);
                seat = (await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound)).PlayerId;
            }
            Fingerprint(replay).Should().Be(saves[1].Fingerprint);
        }
    }

    private static LiveTable ReplayPosition() => LiveTable.Create(
        new Seat(Battlefield: ["Creeping Tar Pit", "Island", "Swamp", "Wastes"]),
        new Seat(Battlefield: ["Grizzly Bears"]), new Seat());

    private static bool IsManaPrompt(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand));

    private static Permanent TarPit(GameFacade game) =>
        (Permanent)game.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Creeping Tar Pit");

    private static string Fingerprint(GameFacade game) =>
        $"{StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount)}{AnimationState(TarPit(game))}";

    private static (bool Creature, int Power, int Toughness, bool Unblockable) AnimationState(Permanent land) =>
        (CurrentCharacteristics.HasType(land, CardType.Creature), land.GetEffectivePower(), land.GetEffectiveToughness(),
            land.ActiveEffects!.HasRestriction(land, CombatRestriction.CannotBeBlocked));
}
