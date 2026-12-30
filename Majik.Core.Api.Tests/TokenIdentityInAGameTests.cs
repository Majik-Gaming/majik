using System.Text.Json;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests;

[OwnCardRows("what the snapshots and move events say about the tokens each card makes")]
public sealed class TokenIdentityInAGameTests
{
    [Theory]
    [InlineData("Lingering Souls", "Plains", 3, "Spirit Token", 2)]
    [InlineData("Orcish Bowmasters", "Swamp", 2, "Orc Army Token", 1)]
    [InlineData("Strike It Rich", "Mountain", 1, "Treasure Token", 1)]
    [InlineData("Cackling Counterpart", "Island", 3, "Ornithopter", 1)]
    public async Task PrintedTokenMakers_ExposeTokenIdentityInSnapshotsAndMoves(
        string maker, string land, int landCount, string tokenName, int tokenCount)
    {
        var table = LiveTable.Create(new Seat(Hand: ["Ornithopter", maker],
            Battlefield: Enumerable.Repeat(land, landCount).ToArray()), new Seat(), new Seat());
        using var facade = table.Facade;
        var events = new List<EventDto>();
        using var subscription = facade.SubscribeEnvelopes(envelope =>
            events.Add(envelope.PerPlayer?.GetValueOrDefault(table.Carol.Id) ?? envelope.Public));
        var original = table.In(table.Alice, ZoneType.Hand, "Ornithopter");
        table.PreferTargets.Add(maker == "Cackling Counterpart" ? original.InstanceId : table.Bob.Id);
        IReadOnlyList<CardSnapshotDto>[] views = [];

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(original),
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, maker)),
            () =>
            {
                views = new[] { table.Alice, table.Bob, table.Carol }
                    .Select(seat => facade.GetStateFor(seat.Id)!.Players
                        .Single(p => p.Id == table.Alice.Id).Battlefield.Cards).ToArray();
                return null;
            }));

        table.Problems.Should().BeEmpty();
        views.Should().HaveCount(3);
        var entries = events.Where(e => e.Type == nameof(CardMovedEvent))
            .Select(e => e.Payload)
            .Where(p => p.GetProperty("to").GetString() == "Battlefield").ToArray();
        foreach (var view in views)
        {
            var originalSnapshot = view.Single(c => c.InstanceId == original.InstanceId);
            var originalJson = JsonSerializer.SerializeToElement(originalSnapshot, JsonSerializerOptions.Web);
            originalJson.TryGetProperty("isToken", out _).Should().BeFalse();
            originalJson.Deserialize<CardSnapshotDto>(JsonSerializerOptions.Web)!.IsToken.Should().BeFalse();
            var tokens = view.Where(c => c.Name == tokenName && c.InstanceId != original.InstanceId).ToArray();
            tokens.Should().HaveCount(tokenCount);
            foreach (var token in tokens)
            {
                var tokenJson = JsonSerializer.SerializeToElement(token, JsonSerializerOptions.Web);
                tokenJson.GetProperty("isToken").GetBoolean().Should().BeTrue();
                tokenJson.Deserialize<CardSnapshotDto>(JsonSerializerOptions.Web)!.IsToken.Should().BeTrue();
                var entry = entries.Single(e => e.GetProperty("cardId").GetGuid() == token.InstanceId);
                TokenFlag(entry).Should().BeTrue();
                TokenFlag(entry.GetProperty("arrival")).Should().BeTrue();
            }
        }
        var originalEntry = entries.Single(e => e.GetProperty("cardId").GetGuid() == original.InstanceId);
        originalEntry.Deserialize<CardMovedPayload>(JsonSerializerOptions.Web)!.IsToken.Should().BeFalse();
    }

    [Fact]
    public async Task TokenTarget_IsIdentifiedInThePromptAndTheChosenTargetEvent()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Lingering Souls", "Lightning Bolt"],
            Battlefield: ["Plains", "Plains", "Plains", "Mountain"]), new Seat());
        using var facade = table.Facade;
        var events = new List<EventDto>();
        using var subscription = facade.Subscribe(events.Add);
        Guid spirit = default;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lingering Souls")),
            () =>
            {
                spirit = table.Alice.Zones.Battlefield.GetCards().First(c => c.Name == "Spirit Token").InstanceId;
                table.PreferTargets.Add(spirit);
                return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Lightning Bolt"));
            }));

        table.Problems.Should().BeEmpty();
        var candidate = table.Prompts.SelectMany(p => p.Candidates ?? [])
            .First(card => card.InstanceId == spirit);
        candidate.IsToken.Should().BeTrue();
        var chosen = events.Where(e => e.Type == nameof(TargetsChosenEvent))
            .SelectMany(e => e.Payload.Deserialize<TargetsChosenPayload>(JsonSerializerOptions.Web)!.Targets)
            .Single(t => t.Id == spirit);
        chosen.IsToken.Should().BeTrue();
        var damage = events.Where(e => e.Type == nameof(DamageDealtEvent))
            .Select(e => e.Payload.Deserialize<DamageDealtPayload>(JsonSerializerOptions.Web)!)
            .Single(d => d.TargetInstanceId == spirit);
        damage.TargetIsToken.Should().BeTrue();
    }

    [Fact]
    public async Task TreasureSacrifice_PreservesTokenIdentityAfterItLeavesTheBattlefield()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Strike It Rich"], Battlefield: ["Mountain"]), new Seat());
        using var facade = table.Facade;
        var events = new List<EventDto>();
        using var subscription = facade.Subscribe(events.Add);
        Guid treasure = default;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Strike It Rich")),
            () =>
            {
                treasure = table.In(table.Alice, ZoneType.Battlefield, "Treasure Token").InstanceId;
                return new ActivateManaAbilityCommand(treasure, "R");
            }));

        table.Problems.Should().BeEmpty();
        var departure = events.Where(e => e.Type == nameof(CardMovedEvent)).Select(e => e.Payload)
            .Single(p => p.GetProperty("from").GetString() == "Battlefield"
                && p.GetProperty("cardId").GetGuid() == treasure);
        TokenFlag(departure).Should().BeTrue();
        TokenFlag(departure.GetProperty("departure")).Should().BeTrue();
        var sacrifice = events.Single(e => e.Type == nameof(PermanentSacrificedEvent)).Payload;
        sacrifice.GetProperty("wasToken").GetBoolean().Should().BeTrue();
        var mana = events.Where(e => e.Type == nameof(ManaAbilityActivatedEvent)).Select(e => e.Payload)
            .Single(p => p.GetProperty("sourceId").GetGuid() == treasure);
        mana.GetProperty("sourceIsToken").GetBoolean().Should().BeTrue();
        facade.GetStateFor(table.Bob.Id)!.Players.Single(p => p.Id == table.Alice.Id)
            .Graveyard.Cards.Should().NotContain(c => c.InstanceId == treasure, "CR 111.7 and 704.5d");
    }

    private static bool TokenFlag(JsonElement card) =>
        card.TryGetProperty("isToken", out var value) && value.GetBoolean();
}
