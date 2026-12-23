using System.Text.Json;
using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

/// <summary>
/// CR 708.2, 708.5, 708.9 — a manifested creature card is one object under its own id, and no seat that may not look
/// at it, nor a spectator, is sent that id (or its name) before it is turned face up or leaves the battlefield:
/// no snapshot, event or prompt of a whole game, in which an opponent targets it by the id they know.
/// </summary>
[Trait("Category", "Guard")]
public sealed class TurnedFaceUpHiddenInformationInAGameTests
{
    private const string Card = "Hill Giant";

    public enum Fate { TurnedUp, Dies, Bounced }

    private static LiveTable Position(Fate fate, bool knownTop)
    {
        var (answer, land) = fate switch
        {
            Fate.TurnedUp => ("Jump", "Island"),
            Fate.Dies => ("Shock", "Mountain"),
            _ => ("Unsummon", "Island"),
        };
        string[] battlefield = ["Island", "Island", "Forest", "Mountain", "Mountain", "Mountain", "Mountain", "Innocuous Rat"];
        var alice = new Seat(
            Hand: ["Reality Shift", "Giant Growth"],
            Battlefield: knownTop ? [.. battlefield, "Courser of Kruphix"] : battlefield,
            Library: Enumerable.Repeat(Card, 12).ToArray(), Wastes: 0);
        return LiveTable.Create(alice, new Seat(Hand: [answer], Battlefield: [land]), new Seat());
    }

    [Theory]
    [InlineData(Fate.TurnedUp, false)]
    [InlineData(Fate.Dies, false)]
    [InlineData(Fate.Bounced, false)]
    [InlineData(Fate.TurnedUp, true)]
    [InlineData(Fate.Dies, true)]
    public async Task NobodyElseIsSentTheCard_UntilItIsFaceUp(Fate fate, bool knownTop)
    {
        var t = Position(fate, knownTop);
        using var facade = t.Facade;
        var others = new[] { facade.Bob, facade.Seats[2] };
        var sent = new List<(bool Secret, string What, string Json)>();
        var secret = true;
        Guid card = default, alias = default;

        void Record(string what, object message)
        {
            var json = JsonSerializer.Serialize(message);
            // The move off the battlefield reveals the card (CR 708.9): it and what follows may name it.
            if (json.Contains("\"from\":\"Battlefield\"", StringComparison.Ordinal) && card != default
                && json.Contains(card.ToString(), StringComparison.Ordinal)) secret = false;
            lock (sent) sent.Add((secret, what, json));
        }

        void Look(string when)
        {
            foreach (var other in others) Record($"{other.Name}'s state {when}", facade.GetStateFor(other.Id)!);
            Record($"spectator state {when}", StateSnapshotter.Snapshot(facade.GameId, 1, null, facade.Alice,
                facade.Seats, facade.Game.Services.Stack, facade.Game.Spectator));
        }

        using var events = facade.SubscribeEnvelopes(envelope =>
        {
            foreach (var other in others)
                Record($"{other.Name}'s event", envelope.PerPlayer is { } own ? own[other.Id] : envelope.Public);
            Record("spectator event", envelope.Spectator ?? envelope.Public);
        });
        using var prompts = facade.SubscribePrompts(prompt =>
        {
            if (others.Any(other => other.Id == prompt.PlayerId)) Record("an opponent's prompt", prompt);
        });
        Permanent? FaceDown() => facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().SingleOrDefault(p => p.IsFaceDown);

        var answered = false;
        await t.RunAsync(
            t.InMain(
                () =>
                {
                    t.PreferTargets.Insert(0, t.In(t.Alice, ZoneType.Battlefield, "Innocuous Rat").InstanceId);
                    return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Reality Shift"));
                },
                () =>
                {
                    var faceDown = FaceDown()!;
                    (card, alias) = (faceDown.InstanceId, faceDown.FaceDownId!.Value);
                    Look("with it face down");
                    // Both players name it, each by the id they know it by.
                    t.PreferTargets.Insert(0, card);
                    t.PreferTargets.Insert(1, alias);
                    return LiveTable.Cast(t.In(t.Alice, ZoneType.Hand, "Giant Growth"));
                },
                () =>
                {
                    if (FaceDown() is not { } faceDown) return null;
                    Look("after an opponent targeted it");
                    var turnUp = t.TurnFaceUp(faceDown);
                    secret = false;
                    return turnUp;
                },
                () =>
                {
                    Look("once it is face up");
                    return null;
                }),
            bob: _ =>
            {
                if (answered || card == default || facade.Game.Services.Stack.Count != 1) return null;
                answered = true;
                return LiveTable.Cast(facade.Bob.Zones.Hand.GetCards().Single(c => c.Name != "Wastes"));
            });

        t.Problems.Should().BeEmpty();
        answered.Should().BeTrue("Bob answered Giant Growth");
        sent.Any(m => !m.Secret && m.Json.Contains(card.ToString())).Should().BeTrue("the card's id is public afterwards");
        var whileSecret = sent.Where(m => m.Secret).ToList();
        whileSecret.Any(m => m.What == "an opponent's prompt" && m.Json.Contains(alias.ToString())).Should()
            .BeTrue("Bob was offered it as a target under the id he knows");
        whileSecret.Where(m => m.Json.Contains(card.ToString(), StringComparison.OrdinalIgnoreCase))
            .Select(m => $"{m.What}: {m.Json}").Take(1).Should().BeEmpty("no one else is sent its own id (CR 708.5)");
        // Courser of Kruphix shows the top card to everyone, so only its name is known there.
        if (!knownTop)
            whileSecret.Where(m => m.Json.Contains(Card, StringComparison.Ordinal))
                .Select(m => $"{m.What}: {m.Json}").Take(1).Should().BeEmpty("no one else is sent its name");
    }
}
