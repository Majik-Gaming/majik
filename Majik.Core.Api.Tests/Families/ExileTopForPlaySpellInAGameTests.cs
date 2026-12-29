using Majik.TestSupport;
using FluentAssertions;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// The family of a paragraph of an instant or sorcery that exiles cards from the top of your library and lets you play
/// them (CR 406, 611.2a). Every card whose only paragraph it is is cast in a real game: its controller exiles exactly
/// that many cards, plays a back land face and casts a spell for its alternative cost, and the permission ends with the printed
/// duration. A card with another paragraph is read and left unclaimed until that paragraph has a proof.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[PlaysFamily(ExileTopForPlaySpellFamily.FamilyName)]
public sealed class ExileTopForPlaySpellInAGameTests
{
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal)
    {
    };

    public static readonly WholeLineFamily Family = FamilyRegistry.LineFamily(ExileTopForPlaySpellFamily.FamilyName);

    /// <summary>These games play a card whose other paragraphs are only its harmonize cost, which has its own games
    /// (<see cref="HarmonizeProofTests"/>): that paragraph is a way to cast it and changes nothing it does as it resolves.</summary>
    public static bool Plays(CardEntity card, PrintedLine line) =>
        PrintedLines.Of(card).All(l => l.Number == 0 || l.Number == line.Number
            || FamilyRegistry.LineFamily(HarmonizeKeywordFamily.FamilyName).Reads(card, l.RecordText)
            || PredefinedTokenWords.Read(l.Text.TrimEnd('.')) is not null);

    public static TheoryData<string> Cards() => Family.Cards();

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task EveryCard_ExilesThatManyToPlayForItsDuration(string name)
    {
        await ExileTopForPlaySpellGame.Plays(name, Variant.Plain);
        await ExileTopForPlaySpellGame.Plays(name, Variant.Plain, seats: 4);
        await ExileTopForPlaySpellGame.LastsItsDuration(name);
    }

    [Fact]
    public void TheGamesPlayTheCardsOfTheirFrame() =>
        Family.PlayedCards().Should().BeEquivalentTo(
            ["Act on Impulse", "Commune with Lava", "Inspired Tinkering", "Reckless Impulse", "Wrenn's Resolve", "Zenith Festival"]);
}
