using System.Text.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>
/// CR 708.2, 708.5: which card lies face down is known to its controller alone. The same three-seat game is played with
/// different cards manifested; everything another seat and a spectator receive (states, prompts, events, their order and
/// number) must be the same until the card is revealed as it leaves (CR 708.9). Ids count by first appearance.
/// </summary>
[Trait("Category", "Guard")]
public sealed partial class AFaceDownCardLooksTheSameInAGameTests
{
    [GeneratedRegex("[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}")]
    private static partial Regex Ids();

    [GeneratedRegex("\"At\":\"[^\"]*\"")]
    private static partial Regex Times();

    private sealed class Received
    {
        private readonly Dictionary<string, int> _seen = [];
        private long? _firstSeq;
        public List<string> Lines { get; } = [];
        public HashSet<string> RawIds { get; } = [];

        public void Add(EventDto sent) => Write(sent with { Seq = sent.Seq - (_firstSeq ??= sent.Seq) });

        public void Write(object sent) => Lines.Add(sent.GetType().Name + Ids().Replace(
            Times().Replace(JsonSerializer.Serialize(sent), ""), id =>
            {
                RawIds.Add(id.Value);
                if (!_seen.TryGetValue(id.Value, out var number)) _seen[id.Value] = number = _seen.Count;
                return "#" + number;
            }));
    }

    private static async Task<(Received Seat, Received Spectator, Guid Card)> Play(string name)
    {
        var table = LiveTable.Create(
            new Seat(Hand: ["Reality Shift", "Giant Growth"],
                Battlefield: ["Island", "Island", "Forest", "Memnite", "Glorious Anthem"], Library: [name]),
            new Seat(Hand: ["Murder"], Battlefield: ["Swamp", "Swamp", "Swamp", "Hill Giant"]),
            new Seat());
        using var facade = table.Facade;
        var card = facade.Alice.Zones.Library.GetCards().Single(c => c is Card { PrintedName: not "Wastes" });
        var (seat, spectator) = (new Received(), new Received());
        var (watching, wasDown, attacked) = (false, false, false);
        Permanent? Down() => facade.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().FirstOrDefault(p => p.IsFaceDown);

        using var events = facade.SubscribeEnvelopes(sent =>
        {
            if (!watching) return;
            // CR 708.9: from here everyone may know it.
            if (wasDown && Down() is null) { watching = false; return; }
            seat.Add(sent.PerPlayer is { } own ? own[table.Carol.Id] : sent.Public);
            spectator.Add(sent.Spectator ?? sent.Public);
        });
        table.Observe = prompt =>
        {
            if (!watching) return;
            wasDown |= Down() is not null;
            seat.Write(facade.GetStateFor(table.Carol.Id)!);
            if (prompt.PlayerId == table.Carol.Id) seat.Write(prompt);
        };
        table.AttackAnswer = prompt =>
        {
            if (prompt.PlayerId != table.Alice.Id || Down() is not { HasSummoningSickness: false } down) return null;
            attacked = true;
            return new([new AttackerDeclarationDto(down.InstanceId, table.Bob.Id)]);
        };

        var step = 0;
        await table.RunAsync(
            _ =>
            {
                if (!table.AliceTurn || !table.IsMain || table.StackCount > 0) return null;
                if (step == 0)
                {
                    // Alice drew it: back on top, where Reality Shift finds it.
                    ((Card)card).HeldBy!.RemoveCard(card);
                    ((Zone)table.Alice.Zones.Library).Place(card, 0);
                    watching = true;
                }
                switch (step++)
                {
                    case 0:
                        table.PreferTargets.Insert(0, table.In(table.Alice, ZoneType.Battlefield, "Memnite").InstanceId);
                        return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Reality Shift"));
                    case 1:
                        table.PreferTargets.Insert(0, Down()!.InstanceId);
                        table.PreferTargets.Insert(1, Down()!.FaceDownId!.Value);
                        return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Giant Growth"));
                    default: return null;
                }
            },
            bob: _ => attacked && table.StackCount == 0 && facade.CurrentPhase == StepStateType.End
                && table.Bob.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Murder") is { } murder ? LiveTable.Cast(murder) : null,
            maxTurns: 4);

        table.Problems.Should().BeEmpty(name);
        attacked.Should().BeTrue(name);
        wasDown.Should().BeTrue(name);
        watching.Should().BeFalse($"{name} died and was revealed");
        return (seat, spectator, card.InstanceId);
    }

    // One card for each way a card's own text reaches the game: a static ability, a grant to itself, a replacement, a
    // tax, a keyword, a computed size, a leaves trigger, another face, and no creature card at all.
    [Fact]
    public async Task WhateverCardIsManifested_AnotherSeatAndASpectatorReceiveTheSame()
    {
        var plain = await Play("Hill Giant");
        foreach (var name in new[]
                 {
                     "Goblin Tomb Raider", "Serra Ascendant", "Drannith Magistrate", "Imperious Perfect", "Rampaging Ferocidon",
                     "Signal Pest", "Battle Squadron", "Solemn Simulacrum", "Delver of Secrets", "Boon Reflection", "Forest", "Murder",
                 })
        {
            var other = await Play(name);
            other.Seat.RawIds.Should().NotContain(other.Card.ToString(), "{0}: only its controller has the card's id", name);
            other.Seat.Lines.Should().Equal(plain.Seat.Lines, "{0} is as unknown as a Hill Giant", name);
            other.Spectator.Lines.Should().Equal(plain.Spectator.Lines, "{0} is as unknown as a Hill Giant", name);
        }
    }
}
