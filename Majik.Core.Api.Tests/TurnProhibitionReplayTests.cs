using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class TurnProhibitionReplayTests
{
    private const int Seed = 2468;

    // CR 602.2b, 608.2b, 611.2a. The restored activation asks for the same damaged player.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task HopeSavedAtItsTargetQuestionRestoresTheOfferAndSettlesIdentically(int seats)
    {
        GameFacade Position()
        {
            var alice = new Seat(Battlefield: ["Hope of Ghirapur"]);
            var victim = new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"]);
            var table = seats == 2 ? LiveTable.Create(alice, victim)
                : LiveTable.Create(alice, victim, new Seat(), new Seat());
            return table.Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var hope = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Hope of Ghirapur");
        var bolt = live.Bob.Zones.Hand.GetCards().Single(card => card.Name == "Lightning Bolt");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: seats + 1, rng: new GameRandom(Seed));

        var current = await Next(prompts);
        while (current.TargetsView is null)
        {
            var ability = current.LegalActions?.ActivatableAbilities.SingleOrDefault(offer => offer.PermanentInstanceId == hope.InstanceId);
            GameCommand answer = current.ExpectedKinds.Contains(nameof(DeclareAttackersCommand)) && current.PlayerId == live.Alice.Id
                ? new DeclareAttackersCommand([new AttackerDeclarationDto(hope.InstanceId, live.Bob.Id)])
                : ability is not null
                    ? new ActivateAbilityCommand(hope.InstanceId, ability.AbilityId)
                    : Plain(live, current);
            await Submit(live, current, answer);
            current = await Next(prompts);
        }
        current.PlayerCandidates!.Select(candidate => candidate.Id).Should().Equal([live.Bob.Id]);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayedPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayedPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredCurrent = await Next(replayedPrompts);
        while (restoredCurrent.TargetsView is null) restoredCurrent = await Next(replayedPrompts);
        restoredCurrent.PlayerId.Should().Be(current.PlayerId);
        restoredCurrent.PlayerCandidates!.Select(candidate => candidate.Id)
            .Should().Equal(current.PlayerCandidates!.Select(candidate => candidate.Id));
        Fingerprint(restored).Should().Be(Fingerprint(live));

        var liveMoves = MovesOfHope(live);
        var restoredMoves = MovesOfHope(restored);
        await Submit(live, current, new ChooseTargetsCommand([live.Bob.Id]));
        await Submit(restored, restoredCurrent, new ChooseTargetsCommand([restored.Bob.Id]));
        var liveOffer = await BobsOffer(live, prompts);
        var restoredOffer = await BobsOffer(restored, replayedPrompts);
        liveMoves.Should().Equal([(ZoneType.Battlefield, ZoneType.Graveyard)]);
        restoredMoves.Should().Equal(liveMoves);
        liveOffer.LegalActions!.CastableCardIds.Should().NotContain(bolt.InstanceId);
        restoredOffer.LegalActions!.CastableCardIds.Should().Equal(liveOffer.LegalActions.CastableCardIds);
        Fingerprint(restored).Should().Be(Fingerprint(live));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AResolvedChronatogReplaysItsPendingSkip(int seats)
    {
        GameFacade Position()
        {
            var alice = new Seat(Battlefield: ["Chronatog"]);
            return (seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat())).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2 * seats, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        var offer = prompt.LegalActions?.ActivatableAbilities.FirstOrDefault();
        while (offer is null)
        {
            await Submit(live, prompt, Plain(live, prompt));
            prompt = await Next(prompts);
            offer = prompt.LegalActions?.ActivatableAbilities.FirstOrDefault();
        }
        await Submit(live, prompt, new ActivateAbilityCommand(offer.PermanentInstanceId, offer.AbilityId));
        prompt = await Next(prompts);
        while (!live.LiveStack.IsEmpty)
        {
            await Submit(live, prompt, Plain(live, prompt));
            prompt = await Next(prompts);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var replayed = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) replayed = later;
        await Check(live, prompts, prompt);
        await Check(replay, repeated, replayed);

        static async Task Check(GameFacade game, Channel<PromptDto> from, PromptDto current)
        {
            Assert.Equal(1, game.Game.Services.ExtraTurns.SkipsScheduledFor(game.Alice));
            var starts = new List<Guid>();
            game.EventBus.Subscribe<TurnStartedEvent>(turn => starts.Add(turn.Player.Id));
            while (!starts.Contains(game.Alice.Id))
            {
                await Submit(game, current, Plain(game, current));
                current = await Next(from);
            }
            var others = game.Seats.Skip(1).Select(player => player.Id);
            Assert.Equal(others.Concat(others).Append(game.Alice.Id), starts);
        }
    }

    private static async Task<PromptDto> BobsOffer(GameFacade facade, Channel<PromptDto> prompts)
    {
        while (true)
        {
            var prompt = await Next(prompts);
            if (prompt.PlayerId == facade.Bob.Id && facade.GetState().ActivePlayerId == facade.Bob.Id
                && facade.GetState().Phase == nameof(StepStateType.PreCombatMain) && prompt.LegalActions is not null)
                return prompt;
            await Submit(facade, prompt, Plain(facade, prompt));
        }
    }

    private static List<(ZoneType From, ZoneType To)> MovesOfHope(GameFacade facade)
    {
        var moves = new List<(ZoneType, ZoneType)>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card.Name == "Hope of Ghirapur") moves.Add((move.FromZone, move.ToZone));
        });
        return moves;
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

    private static GameCommand Plain(GameFacade facade, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
            ? new DeclareAttackersCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
