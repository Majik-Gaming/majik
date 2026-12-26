using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class FaceDownDepartureInAGameTests
{
    private const string Secret = "Air Elemental";
    private const string Commander = "Isamaru, Hound of Konda";

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task CancelledProposalKeepsItsPrintPrivate(bool observeMoves, bool ownerLeaves)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [Secret], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = (Permanent)table.Facade.Seats[0].Zones.Hand.GetCards().Single();
        if (!observeMoves) table.Facade.Game.ObserveCard = null;
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        List<CardMovedEvent> moves = [];
        table.Facade.Services.EventBus.Subscribe<CardMovedEvent>(moves.Add);
        var proposed = false;
        var cancelled = false;
        table.Act = (seat, _) =>
        {
            if (seat != 0 || proposed || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            proposed = true;
            card.MarkFaceDown();
            return new CastSpellCommand(card.InstanceId, [], null, null);
        };
        table.Pay = (seat, _) =>
        {
            card.Zone.Should().Be(ZoneType.Stack);
            foreach (var viewer in new[] { 1, 2 })
                AssertPrivate(JsonSerializer.Serialize(table.State(viewer)), card);
            var restore = JsonSerializer.Serialize(table.Facade.SaveSnapshot());
            restore.Should().Contain(card.InstanceId.ToString()).And.Contain(card.PrintedName);
            cancelled = true;
            if (ownerLeaves) table.Facade.Game.Leave(table.Facade.Seats[0], LeaveReason.Conceded);
            return new CancelCastCommand();
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        cancelled.Should().BeTrue();
        if (ownerLeaves) card.HasLeftTheGame.Should().BeTrue();
        else card.Zone.Should().Be(ZoneType.Hand);
        foreach (var viewer in new[] { 1, 2 })
        {
            var events = history.Select(e => For(e, table.Ids[viewer])).ToArray();
            foreach (var e in events) AssertPrivate(e.Payload.GetRawText(), card);
            var returnMoves = events.Where(e => e.Type == nameof(CardMovedEvent)
                && e.Payload.GetProperty("from").GetString() == "Stack"
                && e.Payload.GetProperty("to").GetString() == "Hand");
            if (ownerLeaves) returnMoves.Should().BeEmpty();
            else returnMoves.Should().ContainSingle().Subject.Payload.GetProperty("hidden").GetBoolean().Should().BeTrue();
            AssertPrivate(JsonSerializer.Serialize(table.State(viewer)), card);
            var proposedMove = moves.Single(e => e.ToZone == ZoneType.Stack && e.DepartedCard == card);
            var observer = table.Facade.Seats[viewer];
            AssertPrivate(EventPayloadBuilder.Build(proposedMove, observer).GetRawText(), card);
            proposedMove.OccurrenceLabel(observer).Should().NotContain(card.PrintedName);
        }
    }

    [Fact]
    public async Task AFaceDownSpellIsRevealedWhenItsOwnerLeaves()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [Secret], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var owner = table.Facade.Seats[0];
        var card = (Permanent)owner.Zones.Hand.GetCards().Single();
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        Guid? alias = null;
        table.Act = (seat, _) =>
        {
            if (seat == 0 && alias is null && table.Facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                card.MarkFaceDown();
                alias = card.FaceDownId;
                return new CastSpellCommand(card.InstanceId, [], null, null);
            }
            if (seat == 1 && card.Zone == ZoneType.Stack)
                table.Facade.Game.Leave(owner, LeaveReason.Conceded);
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        card.HasLeftTheGame.Should().BeTrue();
        foreach (var viewer in new[] { 1, 2 })
        {
            var reveal = AssertReveal(history.Select(e => For(e, table.Ids[viewer])), card, alias!.Value);
            reveal.Payload.GetProperty("from").GetString().Should().Be("Stack");
            reveal.Payload.GetProperty("to").GetString().Should().Be("None");
        }
    }

    [Theory]
    [InlineData("Remand", "Island")]
    [InlineData("Reprieve", "Plains")]
    public async Task ADepartureToHandIsRevealedAndEarlierHistoryStaysMasked(string answer, string land)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [Secret], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new WireSeat(Commander, Hand: [answer], Battlefield: [land, land]),
            new WireSeat(Commander));
        var card = (Permanent)table.Facade.Seats[0].Zones.Hand.GetCards().Single();
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        Guid? alias = null;
        var cast = false;
        table.Act = (seat, _) =>
        {
            if (seat == 0 && !cast && table.Facade.CurrentPhase == StepStateType.PreCombatMain)
            {
                cast = true;
                card.MarkFaceDown();
                alias = card.FaceDownId;
                return new CastSpellCommand(card.InstanceId, [], null, null);
            }
            if (seat != 1 || card.Zone != ZoneType.Stack || table.PreferTargets.Count != 0) return null;
            table.PreferTargets.Add(table.State(seat).Stack.Single().Id);
            return new CastSpellCommand(table.State(seat).Players[seat].Hand.Cards.Single(c => c.Name == answer).InstanceId, [], null, null);
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Hand);
        foreach (var viewer in new[] { 1, 2 })
        {
            var events = history.Select(e => For(e, table.Ids[viewer])).ToArray();
            var reveal = AssertReveal(events, card, alias!.Value);
            reveal.Payload.TryGetProperty("arrival", out _).Should().BeFalse();
            foreach (var earlier in events.TakeWhile(e => e != reveal)) AssertPrivate(earlier.Payload.GetRawText(), card);
        }
    }

    [Fact]
    public async Task BounceDeathsAndOwnerDepartureEachRevealTheirOwnOccurrence()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Battlefield: [Secret, "Wind Drake", "Cloud Sprite", "Grizzly Bears"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var owner = table.Facade.Seats[0];
        var cards = owner.Zones.Battlefield.GetCards().OfType<Permanent>().ToArray();
        foreach (var card in cards) card.MarkFaceDown();
        var aliases = cards.Select(c => c.FaceDownId!.Value).ToArray();
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var didMove = false;
        table.Act = (seat, _) =>
        {
            if (seat != 0 || didMove) return null;
            didMove = true;
            var hidden = table.State(2).Players[0].Battlefield.Cards.Single(c => c.InstanceId == aliases[0]);
            hidden.Keywords.Should().BeEmpty();
            hidden.KeywordDetails.Should().BeEmpty();
            hidden.UnprovenKeywords.Should().BeEmpty();
            hidden.Colors.Should().BeEmpty();
            hidden.Subtypes.Should().BeEmpty();
            hidden.Power.Should().Be(2);
            hidden.Toughness.Should().Be(2);
            hidden.Types.Should().Equal("Creature");
            hidden.ManaCost.Should().BeEmpty();
            hidden.FaceDownCard.Should().BeNull();

            var zones = table.Facade.Services.Zones;
            zones.MoveCard(cards[0], ZoneType.Battlefield, ZoneType.Hand);
            using (zones.Simultaneously())
                foreach (var card in cards[1..3]) zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard);
            cards[3].ChangeController(table.Facade.Seats[1]);
            table.Facade.Game.Leave(owner, LeaveReason.Conceded);
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        foreach (var viewer in new[] { 1, 2 })
        {
            var events = history.Select(e => For(e, table.Ids[viewer])).ToArray();
            foreach (var (card, alias) in cards.Zip(aliases))
                AssertReveal(events, card, card == cards[3] && viewer == 1 ? card.InstanceId : alias);
        }
    }

    [Fact]
    public async Task ResolutionKeepsTheAliasUntilTheGameEndReveal()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [Secret], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = (Permanent)table.Facade.Seats[0].Zones.Hand.GetCards().Single();
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        Guid? alias = null;
        table.Act = (seat, _) =>
        {
            if (seat != 0 || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            if (alias is null)
            {
                card.MarkFaceDown();
                alias = card.FaceDownId;
                return new CastSpellCommand(card.InstanceId, [], null, null);
            }
            if (card.Zone == ZoneType.Battlefield)
                table.Facade.Game.Leave(table.Facade.Seats.Skip(1).ToArray(), LeaveReason.Conceded);
            return null;
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        foreach (var viewer in new[] { 1, 2 })
        {
            var events = history.Select(e => For(e, table.Ids[viewer])).ToArray();
            var moved = events.Single(e => e.Type == nameof(CardMovedEvent)
                && e.Payload.GetProperty("from").GetString() == "Stack");
            moved.Payload.GetProperty("to").GetString().Should().Be("Battlefield");
            moved.Payload.GetProperty("cardId").GetGuid().Should().Be(alias!.Value);
            var reveal = events.Single(e => e.Type == nameof(CardRevealedEvent));
            reveal.Payload.GetProperty("cardId").GetGuid().Should().Be(alias!.Value);
            reveal.Payload.GetProperty("revealedCardId").GetGuid().Should().Be(card.InstanceId);
            reveal.Payload.GetProperty("cardName").GetString().Should().Be(card.PrintedName);
            foreach (var earlier in events.TakeWhile(e => e != reveal)) AssertPrivate(earlier.Payload.GetRawText(), card);
        }
    }

    private static EventDto For(EventEnvelope e, Guid viewer) =>
        e.PerPlayer is null ? e.Public : e.PerPlayer[viewer];

    private static void AssertPrivate(string json, Permanent card)
    {
        json.Should().NotContain(card.InstanceId.ToString());
        json.Should().NotContain(card.PrintedName);
        json.Should().NotContain("revealedCardId");
    }

    private static EventDto AssertReveal(IEnumerable<EventDto> events, Permanent card, Guid alias)
    {
        var reveal = events.Where(e => e.Payload.TryGetProperty("revealedCardId", out var id)
            && id.GetGuid() == card.InstanceId).Should().ContainSingle().Subject;
        reveal.Payload.GetProperty("cardId").GetGuid().Should().Be(alias);
        reveal.Payload.GetProperty("revealedName").GetString().Should().Be(card.PrintedName);
        return reveal;
    }
}
