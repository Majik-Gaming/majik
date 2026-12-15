using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>CR 406.3, 708.2–9 — the identity links a departure gives, and what
/// a hidden print changes in an opponent's view: nothing.</summary>
[Trait("Category", "Guard")]
public sealed class FaceDownIdentityLinkTests
{
    private const string Commander = "Isamaru, Hound of Konda";

    private static EventDto For(EventEnvelope e, Guid viewer) =>
        e.PerPlayer is null ? e.Public : e.PerPlayer[viewer];

    private static JsonElement MoveSeenBy(TestGame game, Permanent card, ZoneType to, bool observed)
    {
        if (observed) game.Game.ObserveCard = (c, zone) => CardObservation.Capture(game.Game, c, zone);
        CardMovedEvent? moved = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(e => moved = e);
        game.Services.Zones.MoveCard(card, card.Zone, to);
        return EventPayloadBuilder.Build(moved!, game.Bob);
    }

    [Theory]
    [InlineData(ZoneType.Battlefield)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Stack)]
    public void ACardLeavingFaceDownExileFaceUp_LinksTheKnownIdToTheCard(ZoneType to)
    {
        foreach (var observed in new[] { true, false })
        {
            var game = new TestGame();
            var bear = new Creature("Secret Bear", "{1}{G}", 2, 2);
            bear.SetOwner(game.Alice);
            game.Place(game.Alice, bear, ZoneType.Library);
            game.Services.Zones.ExileFaceDown(bear, ZoneType.Library, [game.Alice], game.Alice);
            var alias = bear.FaceDownId!.Value;

            var move = MoveSeenBy(game, bear, to, observed);

            move.GetProperty("cardId").GetGuid().Should().Be(alias);
            move.GetProperty("revealedCardId").GetGuid().Should().Be(bear.InstanceId, "observed: {0}", observed);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFaceDownTokenThatLeaves_IsRevealedUnderItsKnownId(bool observed)
    {
        var game = new TestGame();
        var token = new Creature("Secret Bear", "", 2, 2);
        token.SetOwner(game.Alice);
        token.MarkAsToken();
        game.Place(game.Alice, token);
        token.MarkFaceDown();
        var alias = token.FaceDownId!.Value;

        var move = MoveSeenBy(game, token, ZoneType.Graveyard, observed);

        move.GetProperty("cardId").GetGuid().Should().Be(alias);
        move.GetProperty("revealedCardId").GetGuid().Should().Be(token.InstanceId);
        move.GetProperty("revealedName").GetString().Should().Be("Secret Bear");
    }

    [Fact]
    public async Task ATwoPlayerConcession_RevealsFaceDownPermanentsOnceBeforeTheLoss()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Battlefield: ["Air Elemental"]), new WireSeat(Commander));
        var card = (Permanent)table.Facade.Seats[0].Zones.Battlefield.GetCards().Single();
        card.MarkFaceDown();
        var alias = card.FaceDownId!.Value;
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(e => { lock (history) history.Add(e); });
        Task? conceded = null;
        table.Act = (_, _) =>
        {
            conceded ??= table.Facade.ConcedeAsync(table.Ids[1]);
            return null;
        };

        await table.RunAsync(2);
        await conceded!;

        var seen = history.Select(e => For(e, table.Ids[1])).ToList();
        var reveal = seen.Should().ContainSingle(e => e.Type == nameof(CardRevealedEvent)).Subject;
        reveal.Payload.GetProperty("cardId").GetGuid().Should().Be(alias);
        reveal.Payload.GetProperty("revealedCardId").GetGuid().Should().Be(card.InstanceId);
        seen.IndexOf(reveal).Should().BeLessThan(seen.FindIndex(e => e.Type == nameof(PlayerLostEvent)));
    }

    [Fact]
    public async Task ACancelledFaceDownCast_ShowsItsCasterTheirOwnCardComingBack()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Air Elemental"], Battlefield: ["Island", "Island", "Island", "Island", "Island"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var card = (Permanent)table.Facade.Seats[0].Zones.Hand.GetCards().Single();
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var proposed = false;
        table.Act = (seat, _) =>
        {
            if (seat != 0 || proposed || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            proposed = true;
            card.MarkFaceDown();
            return new CastSpellCommand(card.InstanceId, [], null, null);
        };
        table.Pay = (_, _) => new CancelCastCommand();

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        JsonElement Back(Guid viewer) => history.Select(e => For(e, viewer)).Single(e => e.Type == nameof(CardMovedEvent)
            && e.Payload.GetProperty("from").GetString() == "Stack").Payload;
        Back(table.Ids[0]).GetProperty("cardId").GetGuid().Should().Be(card.InstanceId);
        Back(table.Ids[0]).TryGetProperty("revealedCardId", out _).Should().BeFalse("nothing was revealed");
        foreach (var opponent in table.Ids.Skip(1))
            Back(opponent).EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("from", "to", "ownerId", "hidden");
    }

    // Swapping the hidden print changes nothing an opponent is sent, whatever
    // the card's types, colours, body or abilities are.
    [Theory]
    [InlineData(ZoneType.Battlefield)]
    [InlineData(ZoneType.Stack)]
    [InlineData(ZoneType.Exile)]
    public void AnOpponentsView_IsTheSameForEveryHiddenPrint(ZoneType zone)
    {
        string[] prints = ["Grizzly Bears", "Air Elemental", "Zoetic Cavern", "Lumithread Field", "Whetwheel",
            "Exalted Angel", "Birds of Paradise", "Dryad Arbor", "Vesuvan Shapeshifter", "Jace Beleren", "Smuggler's Copter"];
        var views = prints.ToDictionary(p => p, p => ViewOf(p, zone));
        views.Values.Distinct().Should().ContainSingle(string.Join("\n", views.Select(v => v.Key + ": " + v.Value)));
    }

    private static string ViewOf(string print, ZoneType zone)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: [print]),
            new WireSeat(Commander), new WireSeat(Commander));
        using var scope = table.Facade.Game.EnterScope();
        var owner = table.Facade.Seats[0];
        List<EventEnvelope> history = [];
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var card = (Permanent)owner.Zones.Hand.GetCards().Single(c => c.Name == print);
        var zones = table.Facade.Services.Zones;
        if (zone == ZoneType.Exile) zones.ExileFaceDown(card, ZoneType.Hand, [owner], owner);
        else card.MarkFaceDown();
        if (zone == ZoneType.Battlefield) zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, owner);
        if (zone == ZoneType.Stack)
        {
            zones.MoveCard(card, ZoneType.Hand, ZoneType.Stack, owner);
            table.Facade.Services.Stack.Push(new Majik.Core.Spells.Spell(card, owner));
        }
        var snapshot = StateSnapshotter.SnapshotCard(card, table.Facade.Seats[1]);
        var stack = zone == ZoneType.Stack
            ? JsonSerializer.Serialize(StateSnapshotter.SnapshotStackObjectCore(table.Facade.Services.Stack.GetAll().Single(), table.Facade.Seats[1])) : "";
        var sent = JsonSerializer.Serialize(snapshot) + stack
            + string.Concat(history.Select(e => For(e, table.Ids[1])).Select(e => e.Type + e.Payload.GetRawText()));
        sent.Should().NotContain(card.InstanceId.ToString()).And.NotContain(print);
        var ids = new Dictionary<string, int>();
        return Regex.Replace(sent, "[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", m =>
        {
            if (!ids.TryGetValue(m.Value, out var n)) ids[m.Value] = n = ids.Count;
            return "#" + n;
        });
    }
}
