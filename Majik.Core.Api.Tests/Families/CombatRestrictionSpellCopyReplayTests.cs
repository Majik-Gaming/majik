using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatRestrictionSpellCopyReplayTests
{
    [Fact]
    public async Task ASpellOnTheStackForksItsRulesAndExpiryWithoutTouchingTheLiveGame()
    {
        using var live = Table.New(Variant.Plain, ScenarioKit.Library);
        var target = (Permanent)live.Place(live.Alice, "Grizzly Bears");
        await ScenarioKit.Cast(live, live.Alice, "Stealth Mission", "2U", target);

        var fork = Copy(live.Game);
        fork.State.IsComplete.Should().BeTrue();
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var copied = (Permanent)fork.State.CardMap[target.InstanceId];
        copied.GetEffectivePower().Should().Be(4);
        fork.Game.Services.Effects.HasRestriction(copied, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        live.Services.Stack.Count.Should().Be(1);
        target.GetEffectivePower().Should().Be(2);

        var grandchild = Copy(fork.Game);
        var grandchildTarget = (Permanent)grandchild.State.CardMap[copied.InstanceId];
        grandchild.Game.Services.Effects.HasRestriction(grandchildTarget, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        using (grandchild.Driver.Open()) await grandchild.Driver.RunTurnAsync(grandchild.Game.Players[0], 2);
        grandchild.Game.Services.Effects.HasRestriction(grandchildTarget, CombatRestriction.CannotBeBlocked).Should().BeFalse("CR 514.2");
        grandchildTarget.GetEffectivePower().Should().Be(4, "the counters are permanent");
        fork.Game.Services.Effects.HasRestriction(copied, CombatRestriction.CannotBeBlocked).Should().BeTrue();
        live.Services.Effects.HasRestriction(target, CombatRestriction.CannotBeBlocked).Should().BeFalse();

        static SandboxGame Copy(Majik.Core.Game.Game game) => SandboxGame.From(game.Players, new GameRandom(6236),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Theory]
    [InlineData("Off Balance", "Plains", false)]
    [InlineData("Stealth Mission", "Island", true)]
    public async Task SavingWithTheSpellOnTheStackReplaysTheSameRestriction(string name, string land, bool evasion)
    {
        const int seed = 6236;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: [land, land, land, "Grizzly Bears"]),
            new Seat(Battlefield: ["Hill Giant"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var original = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var sub = original.SubscribePrompts(p => queue.Writer.TryWrite(p));
        var spell = original.Alice.Zones.Hand.GetCards().Single();
        var target = (Permanent)(evasion ? original.Alice : original.Bob).Zones.Battlefield.GetCards()
            .Single(c => c.Name == (evasion ? "Grizzly Bears" : "Hill Giant"));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(queue);
        for (var step = 0; original.LiveStack.Count == 0 && step < 40; step++)
        {
            GameCommand command = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? new ChooseTargetsCommand([target.InstanceId])
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(original, prompt);
            await original.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Next(queue);
        }

        original.LiveStack.Count.Should().Be(1, $"{name} is on the stack before saving");
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        Fingerprint(replay).Should().Be(Fingerprint(original));

        var restoredPrompt = await Next(replayQueue);
        while (replayQueue.Reader.TryRead(out var next)) restoredPrompt = next;
        foreach (var (game, prompts, current) in new[] { (original, queue, prompt), (replay, replayQueue, restoredPrompt) })
        {
            var passing = current;
            while (game.LiveStack.Count > 0)
            {
                await game.SubmitAsync(new PassPriorityCommand { PlayerId = passing.PlayerId }).WaitAsync(HangGuard.Bound);
                passing = await Next(prompts);
            }
            var permanent = (Permanent)game.Seats.SelectMany(s => s.Zones.Battlefield.GetCards())
                .Single(c => c.InstanceId == target.InstanceId);
            game.Services.Effects.HasRestriction(permanent, evasion ? CombatRestriction.CannotBeBlocked : CombatRestriction.CannotBlock)
                .Should().BeTrue();
        }
        Fingerprint(replay).Should().Be(Fingerprint(original));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
