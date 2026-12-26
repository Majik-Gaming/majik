using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Spells;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("the seat-private order and shuffle prompts and their replay")]
public sealed class ReorderLibrarySpellAtTheTableTests
{
    private const string SpellName = "Ponder";
    private const int Seed = 6108;

    [Theory]
    [InlineData("Index", 2, 5, false)]
    [InlineData("Index", 4, 5, false)]
    [InlineData("Omen", 2, 3, true)]
    [InlineData("Omen", 4, 3, true)]
    [InlineData("Ponder", 2, 3, true)]
    [InlineData("Ponder", 4, 3, true)]
    public async Task ThePrivateQuestionsCanBeForkedAndReplayedWithTheSameSeededShuffle(
        string name, int seats, int count, bool draws)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = Table(name, seats);
        using var live = table.Facade;
        var pending = Channel.CreateUnbounded<PromptDto>();
        table.CancelPrompt = prompt => IsQuestion(prompt) && pending.Writer.TryWrite(prompt);
        var liveEvents = RecordResolution(live, name);
        var spell = table.In(table.Alice, ZoneType.Hand, name);
        var play = table.RunAsync(table.InMain(() => LiveTable.Cast(spell)));

        var order = await Next(pending);
        var atOrder = Print(live);
        var saveOrder = Save(live);
        var offered = order.Candidates!.Select(c => c.InstanceId).ToArray();
        order.ChoiceView!.Kind.Should().Be("Order");
        offered.Should().Equal(table.Alice.Zones.Library.CardsView.Take(count).Select(c => c.InstanceId));
        order.Candidates!.Select(c => c.Name)
            .Should().Equal(table.Alice.Zones.Library.CardsView.Take(count).Select(c => c.Name));
        AssertPrivate(live, order);

        // A foreign card and a repeated card are refused while the order prompt stays pending.
        var foreign = table.Alice.Zones.Library.CardsView[count].InstanceId;
        Guid[][] invalidOrders = [[foreign, .. offered.Skip(1)], [offered[1], .. offered.Skip(1)]];
        foreach (var invalid in invalidOrders)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(live, order, new ChoiceCommand("Order", invalid)));
            Print(live).Should().Be(atOrder);
            live.RemoteAgentOf(table.Alice.Id).HasPending.Should().BeTrue();
        }

        // A fork is allowed to finish the order and keep it while the live decision is still open.
        var fork = await Replay(saveOrder, name, seats, acceptShuffle: false);
        var shuffledFork = await Replay(saveOrder, name, seats, acceptShuffle: true, forkAtShuffle: true);
        fork.Events.Select(e => e.Step).Should().Equal(draws ? ["draw"] : []);
        if (draws) fork.Events[0].Card.Should().Be(offered[^1]);
        Print(live).Should().Be(atOrder);
        liveEvents.Should().BeEmpty();
        live.RemoteAgentOf(table.Alice.Id).HasPending.Should().BeTrue();

        string? finished = null;
        table.Observe = prompt =>
        {
            if (prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) finished ??= Print(live);
        };
        var saves = new List<GameSnapshot> { saveOrder };
        await Submit(live, order, Answer(order, acceptShuffle: true));
        if (draws)
        {
            var shuffle = await Next(pending);
            saves.Add(Save(live));
            shuffle.ChoiceView!.Kind.Should().Be("YesNo");
            shuffle.Candidates.Should().ContainSingle().Which.InstanceId.Should().Be(offered[^1]);
            AssertPrivate(live, shuffle);
            liveEvents.Should().BeEmpty("the draw has not started");
            await Submit(live, shuffle, Answer(shuffle, acceptShuffle: true));
        }
        await play.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        finished.Should().NotBeNull();
        liveEvents.Select(e => e.Step).Should().Equal(draws ? ["shuffle", "draw"] : []);
        shuffledFork.Events.Should().Equal(liveEvents);
        shuffledFork.Fingerprint.Should().Be(finished);

        foreach (var save in saves)
        {
            var replay = await Replay(save, name, seats, acceptShuffle: true);
            replay.Fingerprint.Should().Be(finished);
            replay.Events.Should().Equal(liveEvents);
        }
    }

    [Theory]
    [InlineData("Order", 3)]
    [InlineData("Order", 4)]
    [InlineData("YesNo", 3)]
    [InlineData("YesNo", 4)]
    public async Task ConcedingInEitherChoiceSkipsTheRestOfTheSpell(string at, int seats)
    {
        var table = Table(SpellName, seats);
        using var live = table.Facade;
        var events = RecordResolution(live, SpellName);
        var spell = table.In(table.Alice, ZoneType.Hand, SpellName);
        Task? departure = null;
        var questions = new List<PromptDto>();
        table.ChoiceAnswer = prompt => IsQuestion(prompt) ? Answer(prompt, acceptShuffle: true) : null;
        table.CancelPrompt = prompt =>
        {
            if (!IsQuestion(prompt)) return false;
            questions.Add(prompt);
            if (prompt.ChoiceView!.Kind != at) return false;
            departure = live.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(spell))).WaitAsync(HangGuard.Bound);
        departure.Should().NotBeNull();
        await departure!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        table.Alice.HasLost.Should().BeTrue();
        questions.Select(p => p.ChoiceView!.Kind).Should().Equal(at == "Order" ? ["Order"] : ["Order", "YesNo"]);
        questions.Should().OnlyContain(p => p.PlayerId == table.Alice.Id);
        events.Should().BeEmpty();
        live.LiveStack.IsEmpty.Should().BeTrue();
    }

    private static LiveTable Table(string name, int seats)
    {
        var caster = new Seat(Hand: [name], Battlefield: ["Island", "Island"], Library: ScenarioKit.Library);
        var table = seats switch
        {
            2 => LiveTable.Create(caster, new Seat()),
            3 => LiveTable.Create(caster, new Seat(), new Seat()),
            _ => LiveTable.Create(caster, new Seat(), new Seat(), new Seat()),
        };
        table.KeepOpeningHands = true;
        table.Seed = Seed;
        return table;
    }

    private static bool IsQuestion(PromptDto prompt) =>
        prompt.Label is "Put the cards back on top of your library in any order" or "Shuffle your library?";

    private static void AssertPrivate(GameFacade facade, PromptDto prompt)
    {
        prompt.PlayerId.Should().Be(facade.Alice.Id);
        foreach (var player in facade.Seats.Skip(1))
        {
            facade.RemoteAgentOf(player.Id).HasPending.Should().BeFalse();
            CheckLibraryHidden(facade.GetStateFor(player.Id)!);
        }
        CheckLibraryHidden(facade.GetState());

        void CheckLibraryHidden(GameStateDto view)
        {
            var cards = view.Players.Single(p => p.Id == facade.Alice.Id).Library.Cards;
            cards.Select(c => c.InstanceId).Should().NotIntersectWith(prompt.Candidates!.Select(c => c.InstanceId));
        }
    }

    private static ChoiceCommand Answer(PromptDto prompt, bool acceptShuffle) => prompt.ChoiceView!.Kind == "Order"
        ? new ChoiceCommand("Order", prompt.Candidates!.Reverse().Select(c => c.InstanceId).ToArray())
        : new ChoiceCommand("YesNo", [], YesNo: acceptShuffle);

    private static Task Submit(GameFacade facade, PromptDto prompt, ChoiceCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static Task<PromptDto> Next(Channel<PromptDto> pending) =>
        pending.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static GameSnapshot Save(GameFacade facade) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(facade.SaveSnapshot()))!;

    private static string Print(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

    private static List<(string Step, Guid Card, int Count)> RecordResolution(GameFacade facade, string name)
    {
        var events = new List<(string, Guid, int)>();
        bool Resolving() => facade.LiveStack.CurrentlyResolving is ISpell spell && spell.Card.Name == name;
        facade.EventBus.Subscribe<LibraryShuffledEvent>(e =>
        {
            if (Resolving()) events.Add(("shuffle", Guid.Empty, e.Player.Zones.Library.Count));
        });
        facade.EventBus.Subscribe<CardDrawnEvent>(e =>
        {
            if (Resolving()) events.Add(("draw", e.Card.InstanceId, e.Player.Zones.Library.Count));
        });
        return events;
    }

    private static async Task<(string Fingerprint, List<(string Step, Guid Card, int Count)> Events)> Replay(
        GameSnapshot snapshot, string name, int seats, bool acceptShuffle, bool forkAtShuffle = false)
    {
        var pending = Channel.CreateUnbounded<PromptDto>();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Table(name, seats).Facade,
            facade => facade.SubscribePrompts(p => pending.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var events = RecordResolution(replay, name);
        var prompt = await Next(pending);
        while (pending.Reader.TryRead(out var later)) prompt = later;
        IsQuestion(prompt).Should().BeTrue("replay resumes at the saved question");
        (string Fingerprint, List<(string Step, Guid Card, int Count)> Events)? nested = null;
        do
        {
            if (forkAtShuffle && prompt.ChoiceView?.Kind == "YesNo")
            {
                var waiting = Print(replay);
                nested = await Replay(Save(replay), name, seats, acceptShuffle);
                Print(replay).Should().Be(waiting);
                replay.RemoteAgentOf(replay.Alice.Id).HasPending.Should().BeTrue();
            }
            await Submit(replay, prompt, Answer(prompt, acceptShuffle));
            prompt = await Next(pending);
        } while (IsQuestion(prompt));

        prompt.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
        var fingerprint = Print(replay);
        if (nested is { } fork)
        {
            fingerprint.Should().Be(fork.Fingerprint);
            events.Should().Equal(fork.Events);
        }
        return (fingerprint, events);
    }
}
