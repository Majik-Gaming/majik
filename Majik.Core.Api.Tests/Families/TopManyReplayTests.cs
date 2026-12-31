using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A choice of several cards from the top of the library while the game is saved, replayed and copied, and while a
/// player leaves (CR 401.4, 608.2c, 701.20e, 800.4a).</summary>
[OwnCardRows("the open choice of several cards is saved, replayed, copied, and survives a departure")]
public sealed class TopManyReplayTests
{
    private const int Seed = 7572;

    [Theory]
    [InlineData("Gift of the Gargantuan", true)]
    [InlineData("Gift of the Gargantuan", false)]
    [InlineData("Lead the Stampede", true)]
    [InlineData("Lead the Stampede", false)]
    [InlineData("Winding Way", true)]
    [InlineData("Winding Way", false)]
    public async Task EitherAnswerReplaysFromTheOpenChoice(string name, bool takes)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(name).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.CardsView.Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        for (var step = 0; !IsChoice(offer) && step < 60; step++)
        {
            var command = spell.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            await Submit(live, offer, command);
            offer = await Next(prompts);
        }

        IsChoice(offer).Should().BeTrue();
        var before = Fingerprint(live);
        var top = live.Alice.Zones.Library.CardsView.Take(5).Select(card => card.InstanceId).ToArray();

        // A copy of the position plays on without touching the game or its open question.
        var fork = GameStateCloner.Clone(live.Seats, live.LiveStack);
        ((Zone)fork.Players[0].Zones.Library).ReorderLibraryTop([.. fork.Players[0].Zones.Library.CardsView.Reverse()]);
        Fingerprint(live).Should().Be(before);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(name).Facade,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); } while (!IsChoice(restored));
        restored.LibraryView?.Select(card => card.InstanceId).Should().Equal(offer.LibraryView?.Select(card => card.InstanceId));
        restored.ChoiceOptions!.Select(option => option.Label).Should().Equal(offer.ChoiceOptions!.Select(option => option.Label));
        restored.ChoiceView.Should().BeEquivalentTo(offer.ChoiceView);
        Fingerprint(replay).Should().Be(before);

        await Finish(live, prompts, offer);
        Fingerprint(replay).Should().Be(before);
        await Finish(replay, replayPrompts, restored);
        Fingerprint(replay).Should().Be(Fingerprint(live));

        async Task Finish(GameFacade facade, Channel<PromptDto> flow, PromptDto prompt)
        {
            var moves = new List<CardMovedEvent>();
            facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
            var kind = prompt.LibraryView is null;
            var options = prompt.ChoiceOptions!;
            Guid[] answer = kind ? [options[takes ? 0 : 1].Id] : takes ? TwoRoles(facade, prompt) : [];
            await Submit(facade, prompt, new ChoiceCommand(prompt.ChoiceView!.Kind, answer));
            var next = await Next(flow);
            if (next.ChoiceView?.Kind == "Order")
            {
                await Submit(facade, next, new ChoiceCommand("Order", next.ChoiceOptions!.Select(option => option.Id).Reverse().ToArray()));
                next = await Next(flow);
            }

            next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            var taken = moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
                .Select(move => move.ArrivedCard).ToArray();
            if (kind) taken.Should().OnlyContain(card => takes ? card is Creature : card is Land);
            else taken.Select(card => card.InstanceId).Should().BeEquivalentTo(answer);
            facade.Alice.Zones.Library.CardsView.Should().OnlyContain(card => !HiddenZoneReveals.HasLiveGrant(card));
        }
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task ADepartureAsksAPlayerWhoStaysAgain(int question, bool chooserLeaves)
    {
        var table = Position("Gift of the Gargantuan");
        using var facade = table.Facade;
        Task? concession = null;
        var asked = new List<int>();
        ICard[] top = [];
        var taken = new List<ICard>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand && top.Contains(move.ArrivedCard)) taken.Add(move.ArrivedCard);
        });
        table.CancelPrompt = prompt =>
        {
            if (prompt.ChoiceView is not { Kind: "PickN" or "Order" } view || prompt.PlayerId != table.Alice.Id) return false;
            if (top.Length == 0) top = table.Alice.Zones.Library.CardsView.Take(4).ToArray();
            asked.Add(view.Kind == "Order" ? 2 : 1);
            // "Put the rest" is the next sentence: the taken cards are in hand when the rest is ordered.
            if (asked[^1] == 2) taken.Should().NotBeEmpty().And.OnlyContain(card => card.Zone == ZoneType.Hand);
            if (asked[^1] == 1) prompt.LibraryView!.Select(card => card.InstanceId).Should().Equal(top.Select(card => card.InstanceId));
            if (concession is not null || asked[^1] != question) return false;
            concession = facade.ConcedeAsync(chooserLeaves ? table.Alice.Id : table.Carol.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Gift of the Gargantuan"))));
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        int[] expected = (question, chooserLeaves) switch
        {
            (1, true) => [1],
            (2, true) => [1, 2],
            (1, false) => [1, 1, 2],
            _ => [1, 2, 2],
        };
        asked.Should().Equal(expected);
        if (chooserLeaves && question == 1) taken.Should().BeEmpty();
        if (!chooserLeaves) top.Count(card => card.Zone == ZoneType.Library).Should().Be(4 - taken.Count);
        top.Should().OnlyContain(card => !HiddenZoneReveals.HasLiveGrant(card));
    }

    private static Guid[] TwoRoles(GameFacade facade, PromptDto prompt)
    {
        var cards = prompt.Candidates!.Select(view => facade.Alice.Zones.Library.CardsView.Single(card => card.InstanceId == view.InstanceId)).ToArray();
        return prompt.ChoiceView!.Max < 2 ? [cards[0].InstanceId]
            : [cards.First(card => card is Creature).InstanceId, cards.Last(card => card != cards.First(first => first is Creature)
                && (prompt.Label!.Contains("any number of", StringComparison.Ordinal) || card is Land)).InstanceId];
    }

    private static LiveTable Position(string name) => LiveTable.Create(
        new Seat(Hand: [name], Battlefield: ["Forest", "Forest", "Forest"],
            Library: [.. Enumerable.Repeat(new[] { "Grizzly Bears", "Shock", "Forest", "Hill Giant", "Serra Angel" }, 5).SelectMany(cards => cards)]),
        new Seat(), new Seat(), new Seat());

    private static bool IsChoice(PromptDto prompt) => prompt.ChoiceView is { Kind: "PickN" } && prompt.LibraryView is not null
        || prompt.ChoiceView is { Kind: "PickOne" } && prompt.ChoiceOptions?.Any(option => option.Label == "creature") == true;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
