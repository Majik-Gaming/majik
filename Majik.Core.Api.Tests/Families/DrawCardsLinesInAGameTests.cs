using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// majik.project#124, #5969 — the family of a paragraph of an instant or sorcery that is wholly "Draw a card." or "Draw N
/// cards." (CR 121). Every card whose other paragraphs these games drive is cast in a real game: its controller draws
/// exactly that many cards, one at a time from the top of their own library (CR 121.2, 109.5), and nobody else draws;
/// with fewer cards in the library the controller draws what is there and loses the game the next time state-based
/// actions are checked (CR 704.5b). The citation is <c>family:draw-cards(3)</c>. A card with another paragraph is
/// played when that paragraph is read by a family these games drive (a creature pump, cycling, a type cycling, proliferate,
/// scry, surveil or milling a player) or has a real game of its own in a done record (affinity, delve, a cost reduction or a
/// mana effect). Other cards are read and left unclaimed until their unproved paragraphs have proof (<see cref="Plays"/>).
/// </summary>
/// <remarks>
/// The control-change cell is a card of another player cast from exile by its caster; the three-seat cell casts it as the third
/// seat; the copy is made by the other player and draws first; the last-known-information cell counters the spell, then casts the
/// card again as a new object.
/// </remarks>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(DrawCardsFamily))]
[PlaysFamily("draw-cards")]
public sealed class DrawCardsLinesInAGameTests(ITestOutputHelper output)
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily("draw-cards");

    /// <summary>Whether these games play this paragraph: every other paragraph of the card is one they drive. A paragraph
    /// beside an unread or an undriven one is not claimed, for the card could not be cast and resolved as printed.
    /// A card whose paragraphs make one spell is played whole, by <see cref="SpellParagraphsInAGameTests"/>'s game.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        SpellParagraphsInAGameTests.Composes(card.Name) ||
        PrintedLines.Of(card).Where(l => l.Number > 0 && l.Number != line.Number).All(other => DrawSpellGame.Drives(card, other));

    public static TheoryData<string> Cards() => Family.Cards();

    public static IPlaysLine LineGame => CardLineGame.OfCard(name => new DrawCardsLinesInAGameTests(new NoOutput())
        .EveryDrawCardsLine_DrawsExactlyThatManyFromTheTopOfItsControllersLibrary(name));

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryDrawCardsLine_DrawsExactlyThatManyFromTheTopOfItsControllersLibrary(string name)
    {
        // The card is cast from its caster's hand, and resolves.
        await DrawSpellGame.Plays(name, Variant.Plain);

        // One card short: the caster draws what is there and has drawn from an empty library (CR 121.4, 704.5b).
        await DrawSpellGame.OneCardShort(name);
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrames_AndLeaveTheRestUnclaimedByTheirUnprovedLine()
    {
        var played = Family.PlayedCards();
        var unclaimed = FamilyCards.PoolLines().Where(c => c.Lines.Any(l => Family.Reads(c.Card, l.RecordText)))
            .Select(c => c.Card).Where(c => !played.Contains(c.Name)).ToList();
        var implemented = unclaimed.Count(c => CardImplementation.IsImplementedInFull(c.Name, out _));
        output.WriteLine($"{played.Count} cards played, {unclaimed.Count} cards read and not claimed ({implemented} implemented in full)");
        foreach (var card in unclaimed.OrderBy(c => c.Name, StringComparer.Ordinal))
        {
            var why = PrintedLines.Of(card).Where(l => l.Number > 0 && Family.Read(card, l.RecordText) is null)
                .Where(l => !DrawSpellGame.Drives(card, l)).Select(l => $"{l.Number}: {l.RecordText}").FirstOrDefault()
                ?? "(not built from its text in full)";
            output.WriteLine($"  {card.Name} — line {why}");
        }
        played.Should().NotBeEmpty();
    }
}
