using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.IndependentReprove;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// #5662 step 2, hidden information through the facade at three seats: Alice hides a card with Mosswort Bridge and then activates
/// "play the exiled card" three ways that leave it exiled: she declines the offer, the condition fails, and the card is a land that
/// the land play she already used this turn forbids. In none does a seat that may not look (Bob, Carol, a spectator) learn the card
/// from an event, a prompt or a snapshot: no offer reaches them and nothing differs between "declined" and "failed".
/// </summary>
[Trait("Category", "Guard")]
public sealed class PlayExiledCardInAGameTests
{
    private const string Commander = "Isamaru, Hound of Konda";

    private static string Json(object value) => JsonSerializer.Serialize(value);

    private static bool Names(string json, string name, Guid id) => json.Contains(name, StringComparison.Ordinal)
        || json.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("Lightning Bolt", 4, false, "a declined offer")]
    [InlineData("Lightning Bolt", 3, true, "a condition that fails")]
    [InlineData("Mutavault", 4, true, "a land the turn's land play forbids")]
    public async Task ACardThatStaysExiled_IsNamedToNoSeatThatMayNotLook(string hiddenName, int giants, bool answer, string why)
    {
        using var table = WireTable.Commander(
            new WireSeat(Commander, Hand: ["Mosswort Bridge", hiddenName, "Grizzly Bears", "Mind Stone", "Giant Growth"],
                Battlefield: ["Forest", .. Enumerable.Repeat("Hill Giant", giants)]),
            new WireSeat(Commander), new WireSeat(Commander));
        var alice = table.Facade.Seats[0];
        var bridgeCard = alice.Zones.Hand.GetCards().Single(card => card.Name == "Mosswort Bridge");
        var hidden = alice.Zones.Hand.GetCards().Single(card => card.Name == hiddenName);
        var history = new List<EventEnvelope>();
        using var subscription = table.Facade.SubscribeEnvelopes(history.Add);
        var step = 0;
        var offered = false;

        table.RevealAnswer = _ => new ChooseFromRevealedCommand(hidden.InstanceId);
        table.YesNo = (_, _) => { offered = true; return answer; };
        table.Act = (seat, _) =>
        {
            if (seat != 0 || (step < 2 && table.Facade.CurrentPhase != StepStateType.PreCombatMain)) return null;
            switch (step)
            {
                case 0:
                    foreach (var card in alice.Zones.Hand.GetCards().Where(c => c != bridgeCard).ToList())
                    {
                        alice.Zones.Hand.RemoveCard(card);
                        alice.Zones.Library.InsertCardAt(0, card);
                    }
                    alice.Zones.Library.RemoveCard(hidden);
                    alice.Zones.Library.InsertCardAt(0, hidden);
                    step = 1;
                    return new PlayLandCommand(bridgeCard.InstanceId);
                case 1:
                    if (hidden.Zone != ZoneType.Exile) return null; // the trigger is still on the stack: pass
                    var bridge = (Permanent)alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Mosswort Bridge");
                    // It enters tapped: the next priority, in whatever step it comes, lists the ability.
                    bridge.Untap();
                    step = 2;
                    return null;
                case 2:
                    step = 3;
                    bridge = (Permanent)alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Mosswort Bridge");
                    var ability = bridge.Abilities.OfType<Majik.Core.Abilities.ActivatedAbility>()
                        .Single(a => a is not Majik.Core.Abilities.IManaAbility);
                    return new ActivateAbilityCommand(bridge.InstanceId, ability.Id);
                default:
                    return null;
            }
        };

        await table.RunAsync(1);

        table.Problems.Should().BeEmpty(why);
        step.Should().Be(3, "the ability was activated");
        hidden.Zone.Should().Be(ZoneType.Exile, why);
        ((Card)hidden).IsExiledFaceDown.Should().BeTrue();
        offered.Should().Be(hiddenName == "Lightning Bolt" && giants == 4, "only a playable card with the condition met is offered");

        var seats = new[] { 1, 2 };
        foreach (var seat in seats)
        {
            Names(Json(table.State(seat)), hiddenName, hidden.InstanceId).Should().BeFalse($"{why}: the state of seat {seat}");
            foreach (var envelope in history)
                if (envelope.PerPlayer?.GetValueOrDefault(table.Ids[seat]) is { } view)
                    Names(Json(view.Payload), hiddenName, hidden.InstanceId).Should().BeFalse($"{why}: {envelope.Public.Type} to seat {seat}");
        }
        table.Prompts.Where(p => p.PlayerId != alice.Id).Should().OnlyContain(p => !Names(Json(p), hiddenName, hidden.InstanceId), why);
        foreach (var envelope in history)
            Names(Json((envelope.Spectator ?? envelope.Public).Payload), hiddenName, hidden.InstanceId)
                .Should().BeFalse($"{why}: {envelope.Public.Type} to a spectator");
    }
}
