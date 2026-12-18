using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 702.75a, 406.3, 701.20a, hideaway through the facade at three seats: Alice's Mosswort Bridge looks at her top
/// four cards (she sees them, nobody else does), exiles one face down and puts the rest on the bottom. The card is
/// named in no snapshot, event or prompt of a seat that may not look at it, spectators included; a seat that gains
/// control of the Bridge may look from that moment, and Alice still may.
/// </summary>
public sealed class HideawayInAGameTests
{
    private const string Commander = "Isamaru, Hound of Konda";
    private const string Hidden = "Lightning Bolt";

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static bool Names(string json, Guid id) => json.Contains(Hidden, StringComparison.Ordinal)
        || json.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase);

    [Fact]
    public async Task OnlyASeatThatMayLookCanReadTheHiddenCard_AndControlChangeGrantsItFromThatMoment()
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Mosswort Bridge", Hidden, "Grizzly Bears", "Mind Stone", "Giant Growth"]),
            new WireSeat(Commander), new WireSeat(Commander));
        var alice = table.Facade.Seats[0];
        var bridge = alice.Zones.Hand.GetCards().Single(card => card.Name == "Mosswort Bridge");
        var bolt = alice.Zones.Hand.GetCards().Single(card => card.Name == Hidden);
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        PromptDto? looked = null;
        var step = 0;
        GameStateDto[]? afterExile = null;
        GameStateDto[]? afterControl = null;

        table.RevealAnswer = prompt =>
        {
            looked = prompt;
            // CR 701.20a — looked at, not revealed: the choice is Alice's alone.
            return new ChooseFromRevealedCommand(bolt.InstanceId);
        };
        table.Act = (seat, _) =>
        {
            // A later priority of the same seat reads the snapshot that reflects the control change (the
            // facade refreshes the views it hands out at each priority grant).
            if (seat == 0 && step == 2)
            {
                afterControl = Enumerable.Range(0, 3).Select(table.State).ToArray();
                step = 3;
                return null;
            }
            if (seat != 0 || table.Facade.CurrentPhase != StepStateType.PreCombatMain) return null;
            switch (step)
            {
                case 0:
                    // The top four of her library: the bolt, and three cards that are not named anywhere else.
                    foreach (var card in alice.Zones.Hand.GetCards().Where(c => c != bridge).ToList())
                    {
                        alice.Zones.Hand.RemoveCard(card);
                        alice.Zones.Library.InsertCardAt(0, card);
                    }
                    alice.Zones.Library.RemoveCard(bolt);
                    alice.Zones.Library.InsertCardAt(0, bolt);
                    step = 1;
                    return new PlayLandCommand(bridge.InstanceId);
                case 1:
                    if (bolt.Zone != ZoneType.Exile) return null; // the trigger is still on the stack: pass
                    afterExile = Enumerable.Range(0, 3).Select(table.State).ToArray();
                    ((Card)bolt).MayLookAtFaceDownExile(alice).Should().BeTrue();
                    ((Card)bolt).MayLookAtFaceDownExile(table.Facade.Seats[1]).Should().BeFalse();
                    ((Card)bolt).MayLookAtFaceDownExile(table.Facade.Seats[2]).Should().BeFalse();
                    var permanent = (Permanent)alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Mosswort Bridge");
                    permanent.ChangeController(table.Facade.Seats[1]);
                    ((Card)bolt).MayLookAtFaceDownExile(table.Facade.Seats[1]).Should().BeTrue("Bob controls the Bridge that exiled it");
                    step = 2;
                    return null;
                default:
                    return null;
            }
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty();
        looked.Should().NotBeNull("the controller is shown the top cards and asked");
        looked!.PlayerId.Should().Be(alice.Id);
        looked.RevealView!.Revealed.Select(card => card.Name).Should().HaveCount(4).And.Contain(Hidden);
        afterExile.Should().NotBeNull();
        afterControl.Should().NotBeNull();

        // The prompt reaches only the looker: no other seat was ever asked about the cards.
        table.Prompts.Where(p => p.PlayerId != alice.Id).Should().OnlyContain(p => !Names(Json(p), bolt.InstanceId));

        // After the exile: Alice's own snapshot names it, a seat that may not look reads nothing of it.
        Names(Json(afterExile![0]), bolt.InstanceId).Should().BeTrue("a looker sees it");
        Names(Json(afterExile[1]), bolt.InstanceId).Should().BeFalse("Bob may not look");
        Names(Json(afterExile[2]), bolt.InstanceId).Should().BeFalse("Carol may not look");
        var spectator = Json(Majik.Core.Api.StateSnapshotter.Snapshot(table.Facade.GameId, 1, table.Facade.CurrentPhase,
            alice, table.Facade.Seats, table.Facade.Services.Stack, table.Facade.Game.Spectator));
        Names(spectator, bolt.InstanceId).Should().BeFalse("a spectator may not look");

        // Bob took control: he reads it from the next snapshot on, Alice still does, Carol never does.
        Names(Json(afterControl![1]), bolt.InstanceId).Should().BeTrue("Bob controls the Bridge that exiled it");
        Names(Json(afterControl[0]), bolt.InstanceId).Should().BeTrue("Alice has controlled it");
        Names(Json(afterControl[2]), bolt.InstanceId).Should().BeFalse("Carol never has");

        // Every event: what a seat that may not look is sent never names the card. Alice's sees it exiled.
        var exiledByLibraryMove = history.Where(e => e.Public.Type == "CardMovedEvent"
            && e.Public.Payload.GetProperty("to").GetString() == "Exile").ToList();
        exiledByLibraryMove.Should().ContainSingle();
        var move = exiledByLibraryMove.Single();
        Names(Json(move.PerPlayer![alice.Id].Payload), bolt.InstanceId).Should().BeTrue();
        foreach (var other in new[] { table.Facade.Seats[1].Id, table.Facade.Seats[2].Id })
            Names(Json(move.PerPlayer[other].Payload), bolt.InstanceId).Should().BeFalse();
        Names(Json((move.Spectator ?? move.Public).Payload), bolt.InstanceId).Should().BeFalse();
        foreach (var envelope in history.Where(e => e != move))
        {
            foreach (var other in new[] { table.Facade.Seats[1].Id, table.Facade.Seats[2].Id })
                if (envelope.PerPlayer?.GetValueOrDefault(other) is { } view)
                    Names(Json(view.Payload), bolt.InstanceId).Should().BeFalse($"{envelope.Public.Type} to a seat that may not look");
            Names(Json((envelope.Spectator ?? envelope.Public).Payload), bolt.InstanceId).Should().BeFalse(envelope.Public.Type);
        }
    }
}
