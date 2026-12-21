using FluentAssertions;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a paragraph of an instant or sorcery that exiles cards from the top of your library and lets you play
/// them (CR 406, 611.2a). Every card whose only paragraph it is is cast in a real game: its controller exiles exactly
/// that many cards, plays the land and casts the creature among them, and the permission ends with the printed
/// duration. A card with another paragraph is read and left unclaimed until that paragraph has a proof.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(ExileTopForPlaySpellFamily))]
[PlaysFamily(ExileTopForPlaySpellFamily.FamilyName)]
public sealed class ExileTopForPlaySpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ExileTopForPlaySpellFamily.FamilyName);

    /// <summary>These games play a card whose one paragraph is the line.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        PrintedLines.Of(card).All(l => l.Number == 0 || l.Number == line.Number);

    public static TheoryData<string> Cards() => Family.Cards();

    [Theory]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_ExilesThatManyToPlayForItsDuration(string name)
    {
        await ExileTopForPlaySpellGame.Plays(name, Variant.Plain);
        await ExileTopForPlaySpellGame.LastsItsDuration(name);
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() =>
        Family.PlayedCards().Should().BeEquivalentTo(
            ["Act on Impulse", "Commune with Lava", "Reckless Impulse", "Wrenn's Resolve"]);
}
