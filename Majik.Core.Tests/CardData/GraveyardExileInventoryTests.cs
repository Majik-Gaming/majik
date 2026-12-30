using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Guard for the class "If a(n) [object] would be put into [a / your / an
/// opponent's] graveyard [from anywhere], exile it instead." (CR 614.1a).
/// The inventory comes from the card data: every card with the wording either
/// parses to a <see cref="GraveyardExileClause"/> or is on the shrink-only
/// <see cref="Unmodelled"/> list, and every implemented card that parses
/// carries the replacement when deck-built, in effect only while it is on the
/// battlefield.
/// </summary>
[Trait("Category", "Guard")]
public sealed class GraveyardExileInventoryTests
{
    private static readonly EmbeddedCardRepository Repo = new();

    private static readonly Regex Wording = new(
        @"^If an? .+ would be put into .*graveyard.*, exile it instead\.$",
        RegexOptions.CultureInvariant | RegexOptions.Multiline);

    /// <summary>Cards with the wording whose object this does not model yet.
    /// Shrink-only: remove a name when its clause parses.</summary>
    private static readonly HashSet<string> Unmodelled = new(StringComparer.Ordinal)
    {
        "Abandoned Sarcophagus",   // "a card that has a cycling ability ... and it wasn't cycled"
        "Valgavoth, Terror Eater", // "a card you didn't control"
    };

    private static IEnumerable<(string Name, string Oracle)> WithWording() =>
        Repo.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(e => e.OracleText is { } o && Wording.IsMatch(o.Replace("\r", "")))
            .Select(e => (e.Name, e.OracleText!));

    public static TheoryData<string> ImplementedWithClause()
    {
        var data = new TheoryData<string>();
        foreach (var (name, oracle) in WithWording())
            if (Repo.HasRules(name) && GraveyardExileClause.Parse(oracle) is not null) data.Add(name);
        return data;
    }

    [Fact]
    public void EveryCardWithTheWording_Parses_OrIsListedUnmodelled()
    {
        var all = WithWording().ToList();
        all.Should().HaveCountGreaterThanOrEqualTo(7, "the pool has Rest in Peace, Leyline of the Void, Dryad Militant and more");

        var unparsed = all.Where(c => GraveyardExileClause.Parse(c.Oracle) is null).Select(c => c.Name).ToHashSet();
        unparsed.Should().BeSubsetOf(Unmodelled, "a card with the wording must parse, or be listed (shrink-only)");
        Unmodelled.Should().BeSubsetOf(unparsed, "a listed card that now parses must be removed from the list");
    }

    [Theory]
    [MemberData(nameof(ImplementedWithClause))]
    public void AnImplementedCard_CarriesTheReplacement_OnlyWhileOnTheBattlefield(string name)
    {
        using var game = new TestGame();
        var owner = game.Alice;
        var s = game.Services;
        var card = game.Game.CreateCard(owner, name);
        game.Place(owner, card, ZoneType.Library);
        var probes = game.Players.SelectMany(seat => new[]
        {
            new ZoneMoveIntent(game.Place(seat, "Lightning Bolt", ZoneType.Hand), ZoneType.Hand, ZoneType.Graveyard),
            new ZoneMoveIntent(game.Place(seat, "Grizzly Bears"), ZoneType.Battlefield, ZoneType.Graveyard),
        }).ToList();

        // A definition card carries the replacement as its own data: only a card built from its text is bound.
        if (card is not Majik.Core.Cards.Card { Definition: not null })
            GraveyardExileBinder.BoundClause(card).Should().NotBeNull($"{name} has the printed replacement");
        var inLibrary = ExileReplacements(s, card, probes);
        inLibrary.Should().Be(0, "it applies only while on the battlefield (CR 614.12)");

        s.Zones.MoveCard(card, ZoneType.Library, ZoneType.Battlefield, owner);
        ExileReplacements(s, card, probes).Should().Be(1, $"{name} on the battlefield replaces once");

        s.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Graveyard, owner);
        ExileReplacements(s, card, probes).Should().Be(0);
    }

    [Theory]
    [InlineData("If a card or token would be put into a graveyard from anywhere, exile it instead.", "card or token", GraveyardScope.Any)]
    [InlineData("If a card would be put into an opponent's graveyard from anywhere, exile it instead.", "card", GraveyardScope.Opponents)]
    [InlineData("If a card or token would be put into your graveyard from anywhere, exile it instead.", "card or token", GraveyardScope.Yours)]
    [InlineData("If a permanent would be put into a graveyard, exile it instead.", "permanent", GraveyardScope.Any)]
    public void Parse_ReadsTheObjectAndWhoseGraveyard(string line, string what, GraveyardScope scope)
    {
        var clause = GraveyardExileClause.Parse("Flying\n" + line);
        clause.Should().NotBeNull();
        clause!.Object.Should().Be(what);
        clause.Scope.Should().Be(scope);
    }

    // A definition card's replacement stays registered in every zone and is judged as each move happens (CR 614.12):
    // it counts while it would replace a player's instant card or permanent going to a graveyard.
    private static int ExileReplacements(GameServices s, Majik.Core.Cards.ICard card, IReadOnlyList<ZoneMoveIntent> probes) =>
        s.Replacements.Registered<ZoneMoveIntent>().Count(registered => registered switch
        {
            Majik.Core.Definitions.FaceReplacement<ZoneMoveIntent> { Inner: GraveyardExileReplacement own } face =>
                ReferenceEquals(own.Source, card)
                && probes.Any(probe => face.Applies(probe, [])),
            GraveyardExileReplacement bound => ReferenceEquals(bound.Source, card),
            _ => false,
        });
}
