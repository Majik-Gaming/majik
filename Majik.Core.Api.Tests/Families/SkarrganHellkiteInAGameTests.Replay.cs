using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SkarrganHellkiteInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ARealCastAndActivationReplayFromTheRiotAndDivisionPrompts(int seats)
    {
        const int seed = 3144;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var card = (Permanent)live.Alice.Zones.Hand.CardsView.Single(card => card.Name == Hellkite);
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(card));
        Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
        prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        while (!IsRiot(prompt))
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var entry = Save(live);
        var riotView = prompt.YesNoView;

        prompt = await SelectTargets(live, prompts, prompt, card);
        var announced = Save(live);
        var expected = await Finish(live, prompts, prompt);

        foreach (var (snapshot, savedAtRiot) in new[] { (entry, true), (announced, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, Position,
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            if (savedAtRiot)
            {
                Assert.Equal(riotView, restored.YesNoView);
                var sameCard = (Permanent)replay.Alice.Zones.Stack.CardsView.Single(c => c.InstanceId == card.InstanceId);
                restored = await SelectTargets(replay, replayPrompts, restored, sameCard);
            }
            Assert.Equal(expected, await Finish(replay, replayPrompts, restored));
        }

        GameFacade Position()
        {
            var caster = new Seat(Hand: [Hellkite], Battlefield: [.. Enumerable.Repeat("Mountain", 9)]);
            var opponent = new Seat(Battlefield: ["Grizzly Bears"]);
            return (seats == 2 ? LiveTable.Create(caster, opponent) : LiveTable.Create(caster, opponent, new Seat(), new Seat())).Facade;
        }
    }

    private static bool IsRiot(PromptDto prompt) =>
        prompt.YesNoView?.Question.StartsWith("Riot:", StringComparison.Ordinal) == true;

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task<PromptDto> SelectTargets(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Permanent card)
    {
        Assert.True(IsRiot(prompt));
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        prompt = await Answer(game, prompts, prompt, new ChooseYesNoCommand(true));
        while (prompt.LegalActions?.ActivatableAbilities.Any(a => a.PermanentInstanceId == card.InstanceId) != true)
            prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(1, card.Counters.Count(CounterType.PlusOnePlusOne));
        prompt = await Answer(game, prompts, prompt, new ActivateAbilityCommand(card.InstanceId, Ability(card).Id));
        var targets = Assert.IsType<TargetsViewDto>(prompt.TargetsView);
        Assert.Equal(1, targets.MinTargets);
        Assert.Equal(2, targets.MaxTargets);
        var creature = RecipientCreature(game);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => game.SubmitAsync(
            new ChooseTargetsCommand([creature.InstanceId, creature.InstanceId]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound));
        return await Answer(game, prompts, prompt, new ChooseTargetsCommand([creature.InstanceId, game.Seats[^1].Id]));
    }

    private static Permanent RecipientCreature(GameFacade game) =>
        (Permanent)game.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var division = Assert.IsType<DamageDivisionViewDto>(prompt.DamageDivisionView);
        var creature = RecipientCreature(game);
        var opponent = game.Seats[^1];
        Assert.Equal(2, division.TotalDamage);
        Assert.Equal(new[] { creature.InstanceId, opponent.Id }, division.Targets.Select(target => target.TargetId));
        prompt = await Answer(game, prompts, prompt,
            new ChooseDamageDivisionCommand([new(creature.InstanceId, 1), new(opponent.Id, 1)]));
        Assert.Contains(nameof(ChooseManaCommand), prompt.ExpectedKinds);
        prompt = await Answer(game, prompts, prompt, new ChooseManaCommand([]));
        Assert.Equal(new[] { 1, 1 }, Assert.IsType<StackActivation>(game.LiveStack.Top).ChosenDamageDivision!.Select(share => share.Amount));
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        Assert.Equal(1, creature.MarkedDamage);
        Assert.Equal(19, opponent.LifeTotal);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }
}
