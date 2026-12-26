using System.Globalization;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 614.1d, 614.12 — "This land enters tapped unless you have N or more opponents." and "… unless your opponents
/// control N or more lands." Every card the families claim is put onto the battlefield in a real game on both sides of
/// its number. Who is counted is the opponents of its controller still in the game (CR 102.2, 800.4a): a player who
/// left is none, their lands are gone, and the controller's own lands are not among them. The same game runs under the
/// generated scenarios.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(EntersTappedUnlessOpponentCountFamily))]
[CatalogOwner(typeof(EntersTappedUnlessOpponentsLandsFamily))]
[PlaysFamily("enters-tapped-unless-opponent-count", "enters-tapped-unless-opponents-lands")]
public sealed class EntersTappedUnlessOpponentsLinesInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    private static WholeLineFamily Players => FamilyRegistry.LineFamily("enters-tapped-unless-opponent-count");

    private static WholeLineFamily TheirLands => FamilyRegistry.LineFamily("enters-tapped-unless-opponents-lands");

    public static TheoryData<string> CountedOpponents() => Players.Cards();

    public static TheoryData<string> CountedLands() => TheirLands.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CountedOpponents))]
    public void EachClaimedLand_EntersUntappedOnlyWithItsNumberOfOpponents(string name)
    {
        var number = Number(Players, name);

        // Played as a land (CR 305.1), and put there by an effect (CR 614.12: however it enters).
        foreach (var played in new[] { true, false })
        {
            Arrive(name, played, seats: number, gone: 0).Should().BeTrue($"{name}: {number - 1} opponents");
            Arrive(name, played, seats: number + 1, gone: 0).Should().BeFalse($"{name}: {number} opponents");
            Arrive(name, played, seats: number + 1, gone: 1).Should().BeTrue($"{name}: one of them left");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(CountedLands))]
    public void EachClaimedLand_EntersUntappedOnlyWhileTheOpponentsControlItsNumberOfLands(string name)
    {
        var number = Number(TheirLands, name);

        foreach (var played in new[] { true, false })
        {
            // Seven of the opponent's, or eight; and ten of your own that are never counted.
            Arrive(name, played, seats: 2, gone: 0, yours: number + 2, theirs: [number - 1]).Should().BeTrue();
            Arrive(name, played, seats: 2, gone: 0, yours: 0, theirs: [number]).Should().BeFalse();
            // Added up across two opponents (CR 102.2).
            Arrive(name, played, seats: 3, gone: 0, theirs: [number / 2, number - (number / 2)]).Should().BeFalse();
            Arrive(name, played, seats: 3, gone: 0, theirs: [number / 2, number - (number / 2) - 1]).Should().BeTrue();
            // The one who left took theirs with them (CR 800.4a).
            Arrive(name, played, seats: 3, gone: 1, theirs: [number - 1, number]).Should().BeTrue();
        }
    }

    /// <summary>CR 102.3, 810.2: a teammate is no opponent. At a table of four in two teams of two, the two players
    /// of the other team are the opponents; your teammate and their lands are never counted.</summary>
    [Fact]
    public void ATeammate_IsNotCountedAsAnOpponent_NorAreTheirLands()
    {
        // Alice and Bob against Carol and Dave.
        static TestGame Teams() => new(carol: new(), dave: new(),
            seatTeams: System.Collections.Immutable.ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2));

        bool Enters(string name, Action<TestGame> arrange)
        {
            using var game = Teams();
            arrange(game);
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            card.Zone.Should().Be(ZoneType.Battlefield);
            return card.IsTapped;
        }

        // Two opponents (Carol, Dave): "two or more opponents" holds.
        Enters("Bountiful Promenade", _ => { }).Should().BeFalse("the other team is two opponents");
        // Dave leaves: one opponent, and Bob is a teammate, not a second one.
        Enters("Bountiful Promenade", g => g.Game.Leave(g.Players[3], LeaveReason.Conceded))
            .Should().BeTrue("a teammate is no opponent (CR 102.3)");

        // Bob's eight lands are a teammate's: not counted.
        Enters("Turbulent Fen", g => { for (var i = 0; i < 8; i++) g.Place(g.Bob, "Forest"); })
            .Should().BeTrue("a teammate's lands are not an opponent's");
        // Four each for Carol and Dave: eight among the opponents.
        Enters("Turbulent Fen", g =>
        {
            for (var i = 0; i < 4; i++) { g.Place(g.Carol, "Forest"); g.Place(g.Players[3], "Forest"); }
        }).Should().BeFalse("the opponents' lands are added up");
    }

    /// <summary>One game of a card under a generated scenario, on each side of its number.</summary>
    internal static Task Plays(string name, Variant variant)
    {
        var countsPlayers = Players.LinesOf(name).Count > 0;
        var number = Number(countsPlayers ? Players : TheirLands, name);
        foreach (var met in new[] { false, true })
        {
            using var game = Table.New(variant, ScenarioKit.Library, atLeast: countsPlayers ? number + 1 : 2);
            var table = Table.Of(game);
            if (countsPlayers)
            {
                // Short of the number, a player who is neither you nor the card's owner leaves.
                if (!met)
                    game.Game.Leave(game.Players.First(p => p != table.You && p != table.Owner), LeaveReason.Conceded);
            }
            else
            {
                // The original a token copy is made of is one of the opponents' lands itself.
                var theirs = game.Players.Where(p => p != table.You).ToList();
                var lands = (met ? number : number - 1) - (variant == Variant.Copy ? 1 : 0);
                for (var i = 0; i < lands; i++) game.Place(theirs[i % theirs.Count], "Forest");
                for (var i = 0; i < number + 2; i++) game.Place(table.You, "Forest");
            }

            var card = Enter(game, table, variant, name, out var tappedAsItArrived);

            card.Zone.Should().Be(ZoneType.Battlefield);
            card.Controller.Should().BeSameAs(table.You);
            card.IsTapped.Should().Be(!met, $"{name} with the number {(met ? "met" : "one short")}");
            tappedAsItArrived().Should().Be(!met, "it enters that way, it does not become so afterwards (CR 614.1d)");
        }

        return Task.CompletedTask;
    }

    internal static Permanent Enter(TestGame game, Table table, Variant variant, string name, out Func<bool?> tapped)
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

    // Whether the card arrived tapped at a table of this many, the last <paramref name="gone"/> of whom left first.
    private static bool Arrive(string name, bool played, int seats, int gone, int yours = 0, int[]? theirs = null)
    {
        using var game = Table.New(atLeast: seats);
        for (var i = 0; i < yours; i++) game.Place(game.Alice, "Forest");
        for (var opponent = 0; opponent < (theirs?.Length ?? 0); opponent++)
            for (var i = 0; i < theirs![opponent]; i++) game.Place(game.Players[opponent + 1], "Forest");
        for (var i = 0; i < gone; i++) game.Game.Leave(game.Players[seats - 1 - i], LeaveReason.Conceded);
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

    private static int Number(WholeLineFamily family, string name) =>
        int.Parse(family.LinesOf(name).Should().ContainSingle().Which.Parameters, CultureInfo.InvariantCulture);
}
