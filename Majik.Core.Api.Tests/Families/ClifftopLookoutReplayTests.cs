using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class ClifftopLookoutReplayTests
{
    private const int Seed = 9017;
    private const string Source = ClifftopLookoutInAGameTests.Lookout;
    private const string Land = ClifftopLookoutInAGameTests.ChoiceLand;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourthSeatReplaysTheRevealedLandAndItsActualEntryChoice(bool atColorChoice)
    {
        static GameFacade Table() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Source], Battlefield: ["Forest", "Forest", "Forest"],
                Library: [.. Enumerable.Repeat("Hill Giant", 10), .. Enumerable.Repeat(Land, 10)], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(next => prompts.Writer.TryWrite(next));
        var caster = live.Seats[3];
        var source = caster.Zones.Hand.CardsView.Single(card => card.Name == Source);
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var cast = prompt.PlayerId == caster.Id && source.Zone == ZoneType.Hand
                && live.CurrentPhase == StepStateType.PreCombatMain && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            prompt = await Answer(live, prompts, prompt, cast ? new CastSpellCommand(source.InstanceId, [], null, null)
                : Reply(live, prompt));
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var library = caster.Zones.Library.CardsView.ToArray();
        var landIndex = Array.FindIndex(library, card => CurrentCharacteristics.HasType(card, CardType.Land));
        Assert.InRange(landIndex, 0, library.Length - 2);
        var entered = library[landIndex];
        var revealed = library[..(landIndex + 1)].Select(card => card.InstanceId).ToArray();
        var hidden = library[(landIndex + 1)..].Select(card => card.InstanceId).ToArray();
        if (atColorChoice)
        {
            prompt = await ReachColorChoice(live, prompts, prompt);
            CheckVisibility(live, revealed, hidden);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeat = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(next => repeat.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restoredPrompt = await Next(repeat);
        while (repeat.Reader.TryRead(out var newer)) restoredPrompt = newer;
        Assert.Equal(prompt.ExpectedKinds, restoredPrompt.ExpectedKinds);
        Assert.Equal(prompt.PlayerId, restoredPrompt.PlayerId);
        var restored = Assert.IsType<TriggeredAbility>(atColorChoice ? replay.LiveStack.CurrentlyResolving : replay.LiveStack.Top);
        Assert.Equal(firing.SourceObject, restored.SourceObject);
        Assert.Same(replay.Seats[3], restored.Controller);
        if (atColorChoice) CheckVisibility(replay, revealed, hidden);

        await Finish(live, prompts, prompt, entered.InstanceId);
        await Finish(replay, repeat, restoredPrompt, entered.InstanceId);
        Assert.Equal(live.Seats[3].Zones.Library.CardsView.Select(card => card.InstanceId),
            replay.Seats[3].Zones.Library.CardsView.Select(card => card.InstanceId));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static void CheckVisibility(GameFacade game, Guid[] revealed, Guid[] hidden)
    {
        var library = game.Seats[3].Zones.Library.CardsView;
        foreach (var card in library)
            Assert.Equal(revealed.Contains(card.InstanceId), HiddenZoneReveals.GrantsSight(card, game.Bob));
        Assert.NotEmpty(hidden);
        Assert.All(library.Where(card => hidden.Contains(card.InstanceId)),
            card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Bob)));
    }

    private static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Guid landId)
    {
        var choice = await ReachColorChoice(game, prompts, prompt);
        var blue = choice.ChoiceOptions!.Single(option => option.Label == "Blue").Id;
        await Answer(game, prompts, choice, new ChoiceCommand("PickOne", [blue]));
        var land = (Permanent)game.Seats[3].Zones.Battlefield.CardsView.Single(card => card.InstanceId == landId);
        Assert.True(land.IsTapped);
        Assert.Equal(ManaColor.Blue, ColorChoice.Of(land)!.Chosen);
        Assert.All(game.Seats[3].Zones.Library.CardsView, card => Assert.False(HiddenZoneReveals.GrantsSight(card, game.Bob)));
    }

    private static async Task<PromptDto> ReachColorChoice(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (prompt.ChoiceOptions?.Any(option => option.Label == "Blue") != true)
            prompt = await Answer(game, prompts, prompt, Reply(game, prompt));
        return prompt;
    }

    private static GameCommand Reply(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
        : prompt.ExpectedKinds.Contains(nameof(ChooseModeCommand)) ? new ChooseModeCommand(0)
        : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
