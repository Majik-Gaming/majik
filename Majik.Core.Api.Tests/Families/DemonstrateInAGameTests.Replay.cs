using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class DemonstrateInAGameTests
{
    private const int ReplaySeed = 107;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachSagaTokenAsksItsControllerForItsOwnReadAheadChapter(int seats)
    {
        const string sagaName = "The Elder Dragon War";
        var alice = new Seat(Hand: [Technique], Battlefield: [sagaName, .. Enumerable.Repeat("Island", 5)]);
        var bob = new Seat(Battlefield: [sagaName]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var game = table.Facade;
        var card = table.In(table.Alice, ZoneType.Hand, Technique);
        var aliceSaga = table.In(table.Alice, ZoneType.Battlefield, sagaName);
        var bobSaga = table.In(table.Bob, ZoneType.Battlefield, sagaName);
        table.TargetOrder.Enqueue(aliceSaga.InstanceId);
        table.TargetAnswer = prompt => prompt.Label?.Contains("(copy)", StringComparison.Ordinal) == true
            ? new ChooseTargetsCommand(prompt.PlayerId == table.Bob.Id ? [bobSaga.InstanceId] : []) : null;
        table.ChoiceAnswer = prompt => prompt.Label?.StartsWith("Demonstrate", StringComparison.Ordinal) == true
            ? GiveCopy(prompt, table.Bob.Id) : null;
        table.Observe = prompt =>
        {
            if (prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
                table.ModeAnswer = prompt.PlayerId == table.Bob.Id ? 1 : 0;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(card)));

        Assert.Empty(table.Problems);
        Assert.Equal([table.Bob.Id, table.Alice.Id, table.Alice.Id],
            table.Prompts.Where(prompt => prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
                .Select(prompt => prompt.PlayerId));
        Assert.Equal([1, 1], Lore(table.Alice));
        Assert.Equal([2], Lore(table.Bob));

        static IEnumerable<int> Lore(Majik.Core.Players.Player controller) => controller.Zones.Battlefield.GetCards()
            .OfType<Permanent>().Where(permanent => permanent.IsToken).Select(permanent => permanent.SagaState!.LoreCounters);
    }

    [Fact]
    public async Task SaveBeforeAcceptingAndBetweenRetargetsReplaysOffersCopiesAndResolutionOrder()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var events = new List<(string, Guid, Guid)>();
        RecordSpells(live, events);
        var accept = await ToAcceptance(live, prompts);
        var beforeAccept = Save(live);
        var (recipient, second, _) = await ToSecondTarget(live, prompts, accept);
        Assert.Equal(live.Bob.Id, second.PlayerId);
        var firstCopy = Assert.Single(live.LiveStack.GetAll().OfType<Spell>(), spell => spell.IsCopy);
        Assert.Same(live.Alice, firstCopy.Controller);
        var beforeSecondTarget = Save(live);
        await Finish(live, prompts, second, Retarget(live.Bob, "Ornithopter"));

        var expected = StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true);
        var expectedEvents = events.ToArray();
        foreach (var (snapshot, offer) in new[] { (beforeAccept, accept), (beforeSecondTarget, second) })
        {
            var replayEvents = new List<(string, Guid, Guid)>();
            var (branch, inputs, replayPrompt) = await Restore(snapshot, replayEvents);
            using (branch)
            {
                SameOffer(offer, replayPrompt);
                if (offer == accept)
                {
                    var (replayedRecipient, replayedTarget, _) = await ToSecondTarget(branch, inputs, replayPrompt);
                    SameOffer(recipient, replayedRecipient);
                    SameOffer(second, replayedTarget);
                    replayPrompt = replayedTarget;
                }
                await Finish(branch, inputs, replayPrompt, Retarget(branch.Bob, "Ornithopter"));
                Assert.Equal(expectedEvents, replayEvents);
                Assert.Equal(expected, StateFingerprint.Of(branch.Seats, branch.LiveStack, branch.Triggers.PendingCount,
                    includeStackIdentity: true));
            }
        }

        var (diverged, divergentInputs, divergentPrompt) = await Restore(beforeSecondTarget);
        using (diverged)
        {
            await Finish(diverged, divergentInputs, divergentPrompt, Retarget(diverged.Bob, "Mountain"));
            Assert.Equal(["Mountain"], Tokens(diverged.Bob));
            Assert.Equal(["Ornithopter"], Tokens(live.Bob));
            Assert.Equal(Tokens(live.Alice), Tokens(diverged.Alice));
        }
    }

    [Theory]
    [InlineData("controller at acceptance")]
    [InlineData("controller at retarget")]
    [InlineData("opponent in the pool")]
    [InlineData("opponent at retarget")]
    public async Task ADepartureDuringAChoiceUpdatesOnlyTheRemainingInstructions(string where)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var events = new List<(string, Guid, Guid)>();
        RecordSpells(live, events);
        var accept = await ToAcceptance(live, prompts);
        if (where == "controller at acceptance")
        {
            await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);
            Assert.NotEqual(live.Alice.Id, (await Next(prompts)).PlayerId);
            Assert.Empty(live.LiveStack.GetAll());
            Assert.Empty(events);
            return;
        }

        var first = await Submit(live, prompts, accept, new ChooseYesNoCommand(true));
        if (where == "controller at retarget")
        {
            await live.ConcedeAsync(live.Alice.Id).WaitAsync(HangGuard.Bound);
            Assert.NotEqual(live.Alice.Id, (await Next(prompts)).PlayerId);
            Assert.Empty(live.LiveStack.GetAll());
            Assert.Empty(events);
            return;
        }

        var recipient = await Submit(live, prompts, first, Retarget(live.Alice, "Hill Giant"));
        Assert.Contains(live.Bob.Id, recipient.ChoiceOptions!.Select(choice => choice.Id));
        if (where == "opponent in the pool")
        {
            await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
            var refreshed = await Next(prompts);
            Assert.DoesNotContain(live.Bob.Id, refreshed.ChoiceOptions!.Select(choice => choice.Id));
            var second = await Submit(live, prompts, refreshed, GiveCopy(refreshed, live.Seats[2].Id));
            await Finish(live, prompts, second, Retarget(live.Seats[2], "Wind Drake"));
            Assert.Equal(["Wind Drake"], Tokens(live.Seats[2]));
            Assert.Equal(2, events.Count(item => item.Item1 == "copy"));
        }
        else
        {
            var second = await Submit(live, prompts, recipient, GiveCopy(recipient, live.Bob.Id));
            Assert.Equal(live.Bob.Id, second.PlayerId);
            await live.ConcedeAsync(live.Bob.Id).WaitAsync(HangGuard.Bound);
            var next = await Next(prompts);
            await Finish(live, prompts, next, new PassPriorityCommand());
            Assert.Single(events, item => item.Item1 == "copy");
        }
        Assert.Equal(["Grizzly Bears", "Hill Giant"], Tokens(live.Alice).Order(StringComparer.Ordinal));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [Technique], Battlefield: ["Grizzly Bears", "Hill Giant", .. Enumerable.Repeat("Island", 5)]),
        new Seat(Battlefield: ["Ornithopter", "Mountain"]), new Seat(Battlefield: ["Wind Drake"]), new Seat()).Facade;

    private static async Task<PromptDto> ToAcceptance(GameFacade game, Channel<PromptDto> prompts)
    {
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var cast = game.Alice.Zones.Hand.GetCards().Single(card => card.Name == Technique);
        var prompt = await Next(prompts);
        while (prompt.YesNoView is null)
        {
            var command = prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) ? Retarget(game.Alice, "Grizzly Bears")
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.LegalActions?.CastableCardIds.Contains(cast.InstanceId) == true ? LiveTable.Cast(cast)
                : SnapshotReplayTests.NextCommand(game, prompt);
            prompt = await Submit(game, prompts, prompt, command);
        }
        Assert.Equal(game.Alice.Id, prompt.PlayerId);
        Assert.Equal(Technique, prompt.YesNoView.SourceCardName);
        return prompt;
    }

    private static async Task<(PromptDto Recipient, PromptDto Second, PromptDto First)> ToSecondTarget(GameFacade game,
        Channel<PromptDto> prompts, PromptDto accept)
    {
        var first = await Submit(game, prompts, accept, new ChooseYesNoCommand(true));
        Assert.Equal(game.Alice.Id, first.PlayerId);
        Assert.Equal(0, first.TargetsView!.MinTargets);
        var recipient = await Submit(game, prompts, first, Retarget(game.Alice, "Hill Giant"));
        Assert.Equal(game.Alice.Id, recipient.PlayerId);
        Assert.Equal(3, recipient.ChoiceOptions!.Count);
        var second = await Submit(game, prompts, recipient, GiveCopy(recipient, game.Bob.Id));
        Assert.Equal(0, second.TargetsView!.MinTargets);
        return (recipient, second, first);
    }

    private static ChoiceCommand GiveCopy(PromptDto prompt, Guid recipient) => new(prompt.ChoiceView!.Kind, [recipient]);

    private static ChooseTargetsCommand Retarget(Majik.Core.Players.Player seat, string name)
    {
        var target = seat.Zones.Battlefield.GetCards().Single(card => card.Name == name);
        return new([target.InstanceId]);
    }

    private static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        var next = await Submit(game, prompts, prompt, answer);
        while (game.LiveStack.Count != 0 || game.LiveStack.CurrentlyResolving is not null)
        {
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            next = await Submit(game, prompts, next, new PassPriorityCommand());
        }
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static async Task<(GameFacade, Channel<PromptDto>, PromptDto)> Restore(GameSnapshot snapshot,
        List<(string, Guid, Guid)>? events = null)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        var prompts = Channel.CreateUnbounded<PromptDto>();
        var game = await GameFacade.FromSnapshot(snapshot, Position, facade =>
        {
            facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
            if (events is not null) RecordSpells(facade, events);
        }).WaitAsync(HangGuard.Bound);
        var next = await Next(prompts);
        while (prompts.Reader.TryRead(out var later)) next = later;
        return (game, prompts, next);
    }

    private static void RecordSpells(GameFacade game, List<(string, Guid, Guid)> events)
    {
        game.EventBus.Subscribe<SpellCopiedEvent>(item => events.Add(("copy", item.Spell.Id, item.Spell.Controller.Id)));
        game.EventBus.Subscribe<StackObjectResolvedEvent>(item =>
        {
            if (item.StackObject is Spell spell) events.Add(("resolve", spell.Id, spell.Controller.Id));
        });
    }

    private static void SameOffer(PromptDto expected, PromptDto actual)
    {
        Assert.Equal(expected.PlayerId, actual.PlayerId);
        Assert.Equal(expected.ExpectedKinds, actual.ExpectedKinds);
        Assert.Equal(expected.Label, actual.Label);
        Assert.Equal(expected.YesNoView, actual.YesNoView);
        Assert.Equal(expected.Candidates?.Select(card => card.InstanceId), actual.Candidates?.Select(card => card.InstanceId));
        Assert.Equal(expected.ChoiceOptions?.Select(choice => choice.Id), actual.ChoiceOptions?.Select(choice => choice.Id));
    }

    private static async Task<PromptDto> Submit(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
