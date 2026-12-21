using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SunbirdInvocationInAGameTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AStackedOrResolvingFiringReplaysThePublicPrefixAndItsRandomBottom(bool atChoice, bool accept)
    {
        const int seed = 512;
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: ["Grizzly Bears"], Battlefield: [Invocation, "Forest", "Forest"],
                Library: [.. Enumerable.Repeat("Runeclaw Bear", 16)], Wastes: 0)).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var you = live.Seats[3];
        var original = you.Zones.Hand.CardsView.Single(card => card.Name == "Grizzly Bears");
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        for (var answer = 0; live.LiveStack.Top is not TriggeredAbility && answer < 32; answer++)
        {
            var play = prompt.PlayerId == you.Id && live.CurrentPhase == StepStateType.PreCombatMain
                && original.Zone == ZoneType.Hand && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            prompt = await Answer(live, prompts, prompt, play ? LiveTable.Cast(original) : Default(live, prompt));
        }

        var top = you.Zones.Library.CardsView.Take(3).ToArray();
        var stackTrigger = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(2, stackTrigger.TriggeringAmount);
        if (atChoice) prompt = await ReachRevealChoice(live, prompts, prompt);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;

        var restoredTrigger = Assert.IsType<TriggeredAbility>(atChoice
            ? replay.LiveStack.CurrentlyResolving : replay.LiveStack.Top);
        Assert.Equal(stackTrigger.SourceObject, restoredTrigger.SourceObject);
        Assert.Equal(2, restoredTrigger.TriggeringAmount);

        var expected = await Finish(live, prompts, prompt);
        Assert.Equal(expected, await Finish(replay, replayPrompts, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> flow, PromptDto start)
        {
            var choice = await ReachRevealChoice(game, flow, start);
            var shown = Assert.IsType<RevealView>(choice.RevealView);
            var actor = game.Seats[3];
            Assert.Equal(actor.Id, choice.PlayerId);
            Assert.True(shown.Optional);
            Assert.Equal(top.Take(2).Select(card => card.InstanceId), shown.Revealed.Select(card => card.InstanceId));
            var library = actor.Zones.Library.CardsView.Take(3).ToArray();
            var before = library.Cast<Card>().Select(card => card.Ref).ToArray();
            Assert.All(game.Seats, viewer =>
            {
                Assert.True(HiddenZoneReveals.GrantsSight(library[0], viewer));
                Assert.True(HiddenZoneReveals.GrantsSight(library[1], viewer));
                Assert.False(HiddenZoneReveals.GrantsSight(library[2], viewer));
            });

            Assert.Contains(library[0].InstanceId, shown.EligibleInstanceIds);
            var current = await Answer(game, flow, choice, new ChooseFromRevealedCommand(accept ? library[0].InstanceId : null));
            for (var answer = 0; !game.LiveStack.IsEmpty && answer < 32; answer++)
                current = await Answer(game, flow, current, Default(game, current));

            Assert.True(game.LiveStack.IsEmpty);
            Assert.Equal(accept ? ZoneType.Battlefield : ZoneType.Library, library[0].Zone);
            Assert.False(HiddenZoneReveals.GrantsSight(library[1], game.Bob));
            Assert.Equal(before[1].Incarnation + 1, ((Card)library[1]).Ref.Incarnation);
            Assert.Equal(before[2], ((Card)library[2]).Ref);
            if (!accept) Assert.Equal(before[0].Incarnation + 1, ((Card)library[0]).Ref.Incarnation);
            Assert.Equal(top[2].InstanceId, actor.Zones.Library.CardsView[0].InstanceId);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static async Task<PromptDto> ReachRevealChoice(GameFacade game, Channel<PromptDto> flow, PromptDto prompt)
    {
        for (var answer = 0; prompt.RevealView is null && answer < 32; answer++)
            prompt = await Answer(game, flow, prompt, Default(game, prompt));

        Assert.NotNull(prompt.RevealView);
        return prompt;
    }

    private static GameCommand Default(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);

    private static Task<PromptDto> Next(Channel<PromptDto> flow) =>
        flow.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> flow, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(flow);
    }
}
