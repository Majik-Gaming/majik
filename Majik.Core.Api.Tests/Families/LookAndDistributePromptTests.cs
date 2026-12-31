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

[OwnCardRows("the private bottom order replays from the open library prompt")]
public sealed class LookAndDistributePromptTests
{
    private const string Name = "Moment of Truth";
    private const int Seed = 7229;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ThePrivateQuestionCanBeSavedReplayedAndForked(int question)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position().Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = live.Alice.Zones.Hand.CardsView.Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        for (var step = 0; !IsPick(offer) && step < 60; step++)
        {
            var command = spell.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            await Submit(live, offer, command);
            offer = await Next(prompts);
        }
        Assert.True(IsPick(offer));
        var top = live.Alice.Zones.Library.CardsView.Take(3).ToArray();
        CheckOffer(0, offer, top);
        var firstPick = offer.Candidates![2].InstanceId;
        if (question == 1)
        {
            await Submit(live, offer, new ChooseLibraryPickCommand(firstPick));
            offer = await Next(prompts);
        }
        CheckOffer(question, offer, top);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(live, offer,
            new ChooseLibraryPickCommand(question == 0 ? null : firstPick)));
        var before = Fingerprint(live);
        foreach (var card in top)
            foreach (var opponent in live.Seats.Skip(1))
                HiddenZoneReveals.GrantsSight(card, opponent).Should().BeFalse();

        var fork = GameStateCloner.Clone(live.Seats, live.LiveStack);
        var nested = GameStateCloner.Clone(fork.Players);
        var forkGame = nested.Players[0].Game!;
        var departure = forkGame.ConcedeWhenNextChecked(nested.Players[2]);
        await forkGame.SettleConcessionsAsync();
        await departure.WaitAsync(HangGuard.Bound);
        nested.Players[2].HasLost.Should().BeTrue();
        fork.Players[2].HasLost.Should().BeFalse();
        Fingerprint(live).Should().Be(before);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position().Facade,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (!IsPick(restored) || restored.Candidates?.Count != 3 - question);
        CheckOffer(question, restored, top);
        Fingerprint(replay).Should().Be(before);

        foreach (var (game, flow, choice) in new[] { (live, prompts, offer), (replay, replayPrompts, restored) })
        {
            var final = choice;
            if (question == 0)
            {
                await Submit(game, final, new ChooseLibraryPickCommand(firstPick));
                final = await Next(flow);
                CheckOffer(1, final, top);
            }
            var moves = new List<CardMovedEvent>();
            game.EventBus.Subscribe<CardMovedEvent>(moves.Add);
            await Submit(game, final, new ChooseLibraryPickCommand(final.Candidates![0].InstanceId));
            IsPick(await Next(flow)).Should().BeFalse("the sole remaining card is automatically bottomed");

            var fromLibrary = moves.Where(move => move.FromZone == ZoneType.Library).ToArray();
            fromLibrary.Select(move => move.ToZone).Should().Equal(ZoneType.Hand, ZoneType.Graveyard);
            foreach (var viewer in game.Seats.Skip(1).Append(game.Game.Spectator!))
            {
                var hidden = EventPayloadBuilder.Build(fromLibrary[0], viewer, null);
                hidden.GetProperty("hidden").GetBoolean().Should().BeTrue();
                hidden.TryGetProperty("cardName", out _).Should().BeFalse();
                var publicMove = EventPayloadBuilder.Build(fromLibrary[1], viewer, null);
                publicMove.GetProperty("cardName").GetString().Should().Be(top[0].Name);
            }
        }
        Fingerprint(replay).Should().Be(Fingerprint(live));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task ConcedingLeavesNoPendingQuestionOrPlacement(int question)
    {
        var table = Position(seats: 3);
        using var facade = table.Facade;
        Task? concession = null;
        var seen = 0;
        var looked = new HashSet<Guid>();
        var moves = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        table.CancelPrompt = prompt =>
        {
            if (!IsPick(prompt)) return false;
            looked.UnionWith(prompt.LibraryView!.Select(card => card.InstanceId));
            if (++seen != question) return false;
            concession = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, Name))));
        Assert.NotNull(concession);
        await concession.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        seen.Should().Be(question);
        moves.Should().NotContain(move => move.FromZone == ZoneType.Library
            && (move.ToZone == ZoneType.Hand || move.ToZone == ZoneType.Graveyard) && looked.Contains(move.ArrivedCard.InstanceId));
        facade.AliceAgent().HasPending.Should().BeFalse();
        facade.LiveStack.GetAll().Should().BeEmpty();
    }

    // CR 104.3a, 800.4a. Question 1 is the pick, question 2 the order at the bottom.
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(1, false)]
    [InlineData(2, false)]
    public async Task ADepartureDuringALookAsksAPlayerWhoStaysAgain(int question, bool chooserLeaves)
    {
        var table = Position(name: "Seek the Wilds");
        using var facade = table.Facade;
        Task? concession = null;
        var asked = new List<int>();
        ICard[] top = [];
        var taken = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand && top.Contains(move.ArrivedCard)) taken.Add(move);
        });
        table.CancelPrompt = prompt =>
        {
            var orders = top.Length != 0 && prompt.PlayerId == table.Alice.Id && prompt.ChoiceOptions is not null
                && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand));
            if (!IsPick(prompt) && !orders) return false;
            if (top.Length == 0) top = table.Alice.Zones.Library.CardsView.Take(4).ToArray();
            asked.Add(orders ? 2 : 1);
            if (concession is not null || asked[^1] != question) return false;
            concession = facade.ConcedeAsync(chooserLeaves ? table.Alice.Id : table.Carol.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Seek the Wilds"))));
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
        taken.Should().HaveCount(chooserLeaves && question == 1 ? 0 : 1);
        if (!chooserLeaves) top.Count(card => card.Zone == ZoneType.Library).Should().Be(3);
        top.Should().OnlyContain(card => !HiddenZoneReveals.HasLiveGrant(card));
    }

    [Theory]
    [InlineData("Impulse", false)]
    [InlineData("Shimmer of Possibility", true)]
    [InlineData("Seek the Wilds", false)]
    public async Task BottomOrderIsPrivateAndReplaysFromThePendingLook(string name, bool random)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(name: name).Facade;
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var card = live.Alice.Zones.Hand.CardsView.Single();
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(livePrompts);
        for (var step = 0; !IsPick(offer) && step < 60; step++)
        {
            var command = card.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true
                ? LiveTable.Cast(card)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            await Submit(live, offer, command);
            offer = await Next(livePrompts);
        }
        Assert.True(IsPick(offer));
        var top = live.Alice.Zones.Library.CardsView.Take(4).ToArray();
        var rest = live.Alice.Zones.Library.CardsView.Skip(4).Select(c => c.InstanceId).ToArray();
        var eligible = name == "Seek the Wilds" ? top.Where(c => c is Creature or Land).ToArray() : top;
        offer.LibraryView!.Select(card => card.InstanceId).Should().Equal(top.Select(c => c.InstanceId));
        offer.Candidates!.Select(candidate => candidate.InstanceId).Should().Equal(eligible.Select(c => c.InstanceId));
        var picked = eligible[^1].InstanceId;
        var before = Fingerprint(live);
        var forkPrompts = Channel.CreateUnbounded<PromptDto>();
        using var fork = await Restore(live, forkPrompts);
        var forkOffer = await FindPick(forkPrompts);
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await Restore(fork, replayPrompts);
        var replayOffer = await FindPick(replayPrompts);

        var forkOrder = await Finish(fork, forkPrompts, forkOffer);
        Fingerprint(live).Should().Be(before);
        Fingerprint(replay).Should().Be(before);
        (await Finish(replay, replayPrompts, replayOffer)).Should().Equal(forkOrder);
        (await Finish(live, livePrompts, offer)).Should().Equal(forkOrder);

        async Task<GameFacade> Restore(GameFacade source, Channel<PromptDto> prompts)
        {
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(source.SaveSnapshot()))!;
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return await GameFacade.FromSnapshot(saved, () => Position(name: name).Facade,
                onFacadeCreated: facade => facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt)))
                .WaitAsync(HangGuard.Bound);
        }

        async Task<Guid[]> Finish(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var shuffles = new List<LibraryShuffledEvent>();
            facade.EventBus.Subscribe<LibraryShuffledEvent>(shuffles.Add);
            await Submit(facade, prompt, new ChooseLibraryPickCommand(picked));
            var next = await Next(prompts);
            if (!random)
            {
                next.PlayerId.Should().Be(facade.Alice.Id);
                next.ExpectedKinds.Should().Contain(nameof(ChoiceCommand));
                next.ChoiceOptions.Should().HaveCount(3);
                foreach (var hidden in facade.Alice.Zones.Library.CardsView.Take(4))
                    foreach (var viewer in facade.Seats.Skip(1))
                        HiddenZoneReveals.GrantsSight(hidden, viewer).Should().BeFalse();
                await Submit(facade, next, new ChoiceCommand(next.ChoiceView!.Kind,
                    next.ChoiceOptions!.Select(option => option.Id).Reverse().ToArray()));
                next = await Next(prompts);
            }
            next.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            shuffles.Should().BeEmpty();
            var library = facade.Alice.Zones.Library.CardsView.Select(c => c.InstanceId).ToArray();
            library.Take(rest.Length).Should().Equal(rest);
            var bottom = library.Skip(rest.Length).ToArray();
            var others = top.Select(c => c.InstanceId).Where(id => id != picked).ToArray();
            if (random) bottom.Should().BeEquivalentTo(others);
            else bottom.Should().Equal(others.Reverse());
            return bottom;
        }

        static async Task<PromptDto> FindPick(Channel<PromptDto> prompts)
        {
            PromptDto prompt;
            do { prompt = await Next(prompts); } while (!IsPick(prompt));
            return prompt;
        }
    }

    [Fact]
    public async Task TheTwoCardChoiceIsPrivateAndUsesTheExistingChoiceCommand()
    {
        const string name = "Scattered Thoughts";
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var facade = Position(name: name).Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = facade.Alice.Zones.Hand.CardsView.Single();
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        for (var step = 0; offer.ChoiceView?.Kind != "PickN" && step < 60; step++)
        {
            var command = spell.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(facade, offer);
            await Submit(facade, offer, command);
            offer = await Next(prompts);
        }

        offer.PlayerId.Should().Be(facade.Alice.Id);
        offer.ChoiceView!.Kind.Should().Be("PickN");
        var top = facade.Alice.Zones.Library.CardsView.Take(4).ToArray();
        var picks = top.Skip(2).Select(card => card.InstanceId).ToArray();
        offer.ChoiceOptions!.Select(option => option.Id).Should().Equal(top.Select(card => card.InstanceId));
        foreach (var opponent in facade.Seats.Skip(1).Append(facade.Game.Spectator!))
            top.Should().OnlyContain(card => !HiddenZoneReveals.GrantsSight(card, opponent));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(facade, offer,
            new ChoiceCommand("PickN", [picks[0]])));

        var moves = new List<CardMovedEvent>();
        facade.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        await Submit(facade, offer, new ChoiceCommand("PickN", picks));
        (await Next(prompts)).ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand)
            .Select(move => move.ArrivedCard.InstanceId).Should().BeEquivalentTo(picks);
        foreach (var move in moves.Where(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Hand))
            foreach (var opponent in facade.Seats.Skip(1).Append(facade.Game.Spectator!))
                EventPayloadBuilder.Build(move, opponent, null).TryGetProperty("cardName", out _).Should().BeFalse();
    }

    [Fact]
    public async Task SeveralTypedPicksShowPrivateMissesAndRejectForgedOrIncompatibleIds()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        string[] namesInOrder = ["Dryad Arbor", "Forest", "Forest", "Shock"];
        var table = LiveTable.Create(new Seat(Hand: ["Gift of the Gargantuan"],
            Battlefield: ["Forest", "Forest", "Forest"], Library: namesInOrder), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var spell = facade.Alice.Zones.Hand.CardsView.Single();
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));
        var offer = await Next(prompts);
        for (var step = 0; (offer.ChoiceView?.Kind != "PickN" || offer.LibraryView is null) && step < 60; step++)
        {
            var canCast = spell.Zone == ZoneType.Hand && offer.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true;
            if (canCast)
            {
                table.Tidy(facade.Alice);
                var library = (Zone)facade.Alice.Zones.Library;
                var remaining = library.CardsView.ToList();
                var prefix = namesInOrder.Select(name =>
                {
                    var card = remaining.First(card => card.Name == name);
                    remaining.Remove(card);
                    return card;
                }).ToArray();
                library.ReorderLibraryTop([.. prefix, .. remaining]);
            }
            var command = canCast ? LiveTable.Cast(spell)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(facade, offer);
            await Submit(facade, offer, command);
            offer = await Next(prompts);
        }

        offer.PlayerId.Should().Be(facade.Alice.Id);
        offer.ChoiceView!.Kind.Should().Be("PickN");
        offer.ChoiceView.Min.Should().Be(0);
        var top = facade.Alice.Zones.Library.CardsView.Take(4).ToArray();
        offer.ChoiceView.Max.Should().Be(2, $"the caster sees {string.Join(", ", top.Select(card => card.Name))}");
        var names = top.Select(card => card.InstanceId).ToArray();
        offer.LibraryView!.Select(card => card.InstanceId).Should().Equal(names);
        offer.Candidates!.Select(card => card.InstanceId).Should().Equal(names.Take(3));
        offer.Label.Should().Contain("a creature card and/or a land card");
        foreach (var opponent in facade.Seats.Skip(1).Append(facade.Game.Spectator!))
            top.Should().OnlyContain(card => !HiddenZoneReveals.GrantsSight(card, opponent));

        foreach (var illegal in new[] { new[] { names[3] }, new[] { names[0], names[0] }, new[] { names[1], names[2] } })
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(facade, offer, new ChoiceCommand("PickN", illegal)));

        var reveals = new List<CardRevealedEvent>();
        facade.EventBus.Subscribe<CardRevealedEvent>(reveals.Add);
        await Submit(facade, offer, new ChoiceCommand("PickN", [names[0], names[1]]));
        var order = await Next(prompts);
        order.ChoiceView!.Kind.Should().Be("Order");
        await Submit(facade, order, new ChoiceCommand("Order", [names[3], names[2]]));
        (await Next(prompts)).ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        reveals.Where(reveal => reveal.From == ZoneType.Library && reveal.Viewers is null)
            .Select(reveal => reveal.Card.InstanceId).Should().Equal(names.Take(2));
    }

    private static LiveTable Position(int seats = 4, string name = Name)
    {
        var caster = new Seat(Hand: [name], Battlefield: name == "Scattered Thoughts" ? ["Island", "Island", "Island", "Island"]
            : [name == "Seek the Wilds" ? "Forest" : "Island", "Island"],
            Library: ScenarioKit.Library);
        return seats == 3 ? LiveTable.Create(caster, new Seat(), new Seat())
            : LiveTable.Create(caster, new Seat(), new Seat(), new Seat());
    }

    private static bool IsPick(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand));

    private static void CheckOffer(int question, PromptDto prompt, ICard[] top)
    {
        IsPick(prompt).Should().BeTrue();
        prompt.ChoiceView!.Min.Should().Be(1);
        prompt.Label.Should().Contain(question == 0 ? "into your hand" : "into your graveyard");
        prompt.SearchedLibraryOf.Should().BeNull();
        var expected = top.Take(3 - question).Select(card => card.InstanceId);
        prompt.LibraryView!.Select(card => card.InstanceId).Should().Equal(expected);
        prompt.Candidates!.Select(card => card.InstanceId).Should().Equal(expected);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
