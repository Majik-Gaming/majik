using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class AssistReplayInAGameTests
{
    private const int Seed = 702132;
    private const string SpellName = "Charging Binox";

    [Fact]
    public async Task TheHelperChoiceReplaysAndCanForkToDeparture()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var card = live.Alice.Zones.Hand.CardsView.Single(card => card.Name == SpellName);
        var prompt = await Next(prompts);
        while (prompt.LegalActions?.CastableCardIds.Contains(card.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(card));
        prompt = await Answer(live, prompts, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, [live.Bob.Id]));
        prompt = await Answer(live, prompts, prompt, new ChooseXCommand(7));
        prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        prompt = await Answer(live, prompts, prompt, new ChooseXCommand(7));
        prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        Assert.StartsWith("Assist: how much generic mana will you pay", prompt.Label);
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Contribute(live, prompts, prompt);
        foreach (var leave in new[] { false, true })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal((prompt.PlayerId, prompt.Label, prompt.MaxX), (restored.PlayerId, restored.Label, restored.MaxX));
            if (!leave)
            {
                Assert.Equal(expected, await Contribute(replay, replayPrompts, restored));
                continue;
            }

            var next = await LiveTable.ConcedeAndReadPromptAsync(replay, replay.Bob.Id, replayPrompts.Reader);
            Assert.NotEqual(replay.Bob.Id, next.PlayerId);
            Assert.True(replay.Bob.HasLost);
            Assert.Empty(replay.LiveStack.BeingCast);
            Assert.Contains(replay.Alice.Zones.Hand.CardsView, card => card.Name == SpellName);
            Assert.DoesNotContain(replay.Alice.Zones.Battlefield.CardsView, card => card is Permanent { IsTapped: true });
        }
    }

    private static async Task<(string Fingerprint, Guid Cast)> Contribute(GameFacade game, Channel<PromptDto> prompts, PromptDto ask)
    {
        var casts = new List<SpellCastEvent>();
        game.EventBus.Subscribe<SpellCastEvent>(casts.Add);
        await Answer(game, prompts, ask, new ChooseXCommand(7));
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(Assert.Single(casts).Spell);
        Assert.Equal(8, spell.TotalManaSpentThisCast);
        return (StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true), spell.Card.InstanceId);
    }

    private static GameFacade Position() => LiveTable.Create(new Seat(Hand: [SpellName], Battlefield: ["Forest"]),
        new Seat(Battlefield: Enumerable.Repeat("Wastes", 7).ToArray()), new Seat(), new Seat()).Facade;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto ask, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = ask.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
