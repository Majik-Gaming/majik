using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class FrontierSiegeInAGameTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task ATargetAnnouncementAndAResolutionChoiceBothReplayForTheFourthSeat(bool saveAtMay, bool fight)
    {
        const int seed = 9217;
        const string flyerName = "Wind Drake";
        const string targetName = "Grizzly Bears";
        static GameFacade Position() => LiveTable.Create(new Seat(), new Seat(), new Seat(Battlefield: [targetName]),
            new Seat(Hand: [Frontier, flyerName],
                Battlefield: ["Forest", "Forest", "Forest", "Forest", "Forest", "Forest", "Island"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(next => prompts.Writer.TryWrite(next));
        var caster = live.Seats[3];
        var siege = (Permanent)caster.Zones.Hand.CardsView.Single(card => card.Name == Frontier);
        var flyer = (Permanent)caster.Zones.Hand.CardsView.Single(card => card.Name == flyerName);
        var victim = live.Seats[2].Zones.Battlefield.CardsView.Single(card => card.Name == targetName);

        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Reach(live, prompts, await Next(prompts), OfferCast(siege));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(siege));
        prompt = await Reach(live, prompts, prompt, next => next.ChoiceOptions?.Any(option => option.Label == "Dragons") == true);
        var dragons = prompt.ChoiceOptions!.Single(option => option.Label == "Dragons").Id;
        prompt = await Answer(live, prompts, prompt, new ChoiceCommand("PickOne", [dragons]));
        Assert.Equal(EntryAnchor.Dragons, siege.ChoicesMade?.AnchorWord?.Word);

        prompt = await Reach(live, prompts, prompt, OfferCast(flyer));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(flyer));
        prompt = await Reach(live, prompts, prompt, next => next.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        Assert.Equal(caster.Id, prompt.PlayerId);
        Assert.Equal(victim.InstanceId, Assert.Single(prompt.Candidates!).InstanceId);
        var entrantAtTrigger = flyer.Ref;
        if (saveAtMay) prompt = await ReachMay(live, prompts, prompt, victim.InstanceId);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(next => repeated.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(prompt.Label, restored.Label);
        Assert.Equal(prompt.YesNoView, restored.YesNoView);
        var replaySiege = (Permanent)replay.Seats[3].Zones.Battlefield.CardsView.Single(card => card.Name == Frontier);
        Assert.Equal(EntryAnchor.Dragons, replaySiege.ChoicesMade?.AnchorWord?.Word);

        await Finish(live, prompts, prompt);
        await Finish(replay, repeated, restored);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        Func<PromptDto, bool> OfferCast(ICard card) => next =>
            next.PlayerId == caster.Id && live.CurrentPhase == StepStateType.PreCombatMain
            && (next.LegalActions?.CastableCardIds.Contains(card.InstanceId) ?? false);

        async Task Finish(GameFacade facade, Channel<PromptDto> channel, PromptDto next)
        {
            var choice = await ReachMay(facade, channel, next, victim.InstanceId);
            Assert.Equal(caster.Id, choice.PlayerId);
            var firing = Assert.IsType<TriggeredAbility>(facade.LiveStack.CurrentlyResolving);
            Assert.Equal(siege.Ref, firing.SourceObject);
            Assert.Equal(entrantAtTrigger, firing.TriggeringObject!.Object);
            Assert.Equal(victim.InstanceId,
                Assert.IsAssignableFrom<ICard>(Assert.Single(Assert.Single(firing.ChosenTargets))).InstanceId);
            Assert.Same(facade.Seats[3], firing.Controller);
            var question = Assert.IsType<YesNoViewDto>(choice.YesNoView).Question;
            Assert.Contains(flyerName, question);
            Assert.Contains(targetName, question);
            await Answer(facade, channel, choice, new ChooseYesNoCommand(fight));
            var zone = fight ? ZoneType.Graveyard : ZoneType.Battlefield;
            Assert.Contains(facade.Seats[2].Zones.GetZone(zone).GetCards(), card => card.InstanceId == victim.InstanceId);
            Assert.Contains(facade.Seats[3].Zones.GetZone(zone).GetCards(), card => card.InstanceId == flyer.InstanceId);
        }
    }

    private static async Task<PromptDto> ReachMay(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, Guid target)
    {
        if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
            prompt = await Answer(game, prompts, prompt, new ChooseTargetsCommand([target]));
        return await Reach(game, prompts, prompt, next => next.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)));
    }

    private static async Task<PromptDto> Reach(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        Func<PromptDto, bool> at)
    {
        while (!at(prompt))
        {
            var answer = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Answer(game, prompts, prompt, answer);
        }
        return prompt;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
