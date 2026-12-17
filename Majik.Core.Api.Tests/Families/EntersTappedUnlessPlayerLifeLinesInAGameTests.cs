using System.Globalization;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 614.1d, 614.12 — "This land enters tapped unless a player has N or less life." Every card the family claims is
/// put onto the battlefield in a real game: tapped as it arrives while every seat is above the number, untapped as it
/// arrives when any one seat, its controller or another, is at the number or below it. The same game runs under the
/// generated scenarios.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(EntersTappedUnlessPlayerLifeFamily))]
[PlaysFamily("enters-tapped-unless-a-player-life")]
public sealed class EntersTappedUnlessPlayerLifeLinesInAGameTests
{
    /// <summary>Cards whose line does not hold yet, sorted by name, each value starting with its open item. They are
    /// not claimed. Each is still built by a legacy factory that asks the condition by a callback of its own, which
    /// no check can read, and its factory tests call that factory (#4517).</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Peculiar Lighthouse"] = "#6489 step C: a legacy factory asks the condition by its own callback",
        ["Razortrap Gorge"] = "#6489 step C: a legacy factory asks the condition by its own callback",
        ["Strangled Cemetery"] = "#6489 step C: a legacy factory asks the condition by its own callback",
    };

    private static WholeLineFamily Family => FamilyRegistry.LineFamily("enters-tapped-unless-a-player-life");

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public void EachClaimedLand_EntersUntappedOnlyWhileAPlayerIsAtItsNumberOrLess(string name)
    {
        var number = Number(name);

        // Played as a land (CR 305.1), and put there by an effect (CR 614.12: however it enters).
        foreach (var played in new[] { true, false })
        {
            Arrive(name, played, seatAt: null, life: number + 1).Should().BeTrue($"{name}: every player is above {number}");
            Arrive(name, played, seatAt: 0, life: number).Should().BeFalse($"{name}: its controller has {number}");
            Arrive(name, played, seatAt: 0, life: number - 1).Should().BeFalse($"{name}: its controller has less");
            Arrive(name, played, seatAt: 1, life: number).Should().BeFalse($"{name}: another player has {number}");
        }
    }

    /// <summary>One game of a card under a generated scenario: tapped with every seat above the number, untapped with
    /// any one seat at it.</summary>
    internal static Task Plays(string name, Variant variant)
    {
        var number = Number(name);
        var seats = variant == Variant.ThreeSeats ? 3 : 2;
        for (var at = -1; at < seats; at++)
        {
            using var game = Table.New(variant, ScenarioKit.Library);
            var table = Table.Of(game);
            SetEveryone(game, number + 1);
            if (at >= 0) game.Players[at].LoseLife(1);
            var life = game.Players.Select(p => p.LifeTotal).ToArray();
            var card = Enter(game, table, variant, name, out var tappedAsItArrived);

            card.Zone.Should().Be(ZoneType.Battlefield);
            card.Controller.Should().BeSameAs(table.You);
            card.IsTapped.Should().Be(at < 0, $"{name} with seat {at} at {number}");
            tappedAsItArrived().Should().Be(at < 0, "it enters that way, it does not become so afterwards (CR 614.1c)");
            game.Players.Select(p => p.LifeTotal).Should().Equal(life);
        }

        return Task.CompletedTask;
    }

    private static Permanent Enter(TestGame game, Table table, Variant variant, string name, out Func<bool?> tapped)
    {
        var entered = new List<(ICard Card, bool Tapped)>();
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e.ToZone == ZoneType.Battlefield && e.Card is Permanent p) entered.Add((p, p.IsTapped));
        });

        Permanent card;
        if (variant == Variant.Copy)
        {
            // The original is already on its owner's battlefield; the token copy of it enters (CR 707.2, 614.12).
            var original = table.Stage(name);
            using var scope = game.Game.EnterScope();
            card = TokenFactory.CreateCopies(original, table.You, zones: game.Services.Zones).Single();
        }
        else if (variant == Variant.ControlChange)
        {
            card = ScenarioKit.Steal(game, table.Owner, table.You, name);
        }
        else
        {
            card = (Permanent)game.Enter(table.You, name);
        }

        tapped = () => entered.Where(e => ReferenceEquals(e.Card, card)).Select(e => (bool?)e.Tapped).SingleOrDefault();
        return card;
    }

    // Whether the card arrived tapped, with one seat (or none) at the given life and the rest at 20.
    private static bool Arrive(string name, bool played, int? seatAt, int life)
    {
        using var game = new TestGame();
        if (seatAt is { } seat) game.Players[seat].LoseLife(20 - life);
        else SetEveryone(game, life);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var taps = game.Record<PermanentTappedEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();
        bool? arrived = null;
        game.Services.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (ReferenceEquals(e.Card, card) && e.ToZone == ZoneType.Battlefield) arrived = card.IsTapped;
        });

        if (played)
        {
            game.ActAsync(game.Alice, new PriorityAction.PlayLand(card)).GetAwaiter().GetResult().Should().BeTrue($"{name} is played");
        }
        else
        {
            using var scope = game.Game.EnterScope();
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        }

        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsTapped.Should().Be(arrived!.Value);
        taps.Should().BeEmpty("entering tapped taps nothing (CR 110.5b)");
        stacked.Should().BeEmpty("a replacement effect uses no stack (CR 614.1)");
        return arrived.Value;
    }

    private static void SetEveryone(TestGame game, int life)
    {
        foreach (var player in game.Players) player.LoseLife(20 - life);
    }

    private static int Number(string name) =>
        int.Parse(Family.LinesOf(name).Should().ContainSingle().Which.Parameters, CultureInfo.InvariantCulture);
}
