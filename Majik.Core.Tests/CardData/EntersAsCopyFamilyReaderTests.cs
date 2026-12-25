using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>The "enters as a copy" line is read only when its data prints back every word (CR 707.5, 707.9).</summary>
public sealed class EntersAsCopyFamilyReaderTests
{
    private static readonly EntersAsCopyFamily Family = new();

    public static TheoryData<string> Claimed() => new()
    {
        "Body Double", "Clever Impersonator", "Clone", "Copy Artifact", "Copy Enchantment", "Copy Land", "Echoing Deeps",
        "Jwari Shapeshifter", "Malleable Impostor", "Masterwork of Ingenuity", "Mirror Image", "Mirrormade",
        "Phyrexian Metamorph", "Quicksilver Gargantuan", "Sculpting Steel", "Stunt Double", "Vesuva", "Voq, Torchbearer",
        "Waxen Shapethief",
    };

    [Theory]
    [MemberData(nameof(Claimed))]
    public void TheLineIsReadPrintedBackAndCitedToItself(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var (line, reading) = Assert.Single(Read(card));

        Family.TryRender(reading)!.Replace(WholeLineFamily.OwnName, reading.Self ?? WholeLineFamily.OwnName)
            .Should().Be(line);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
    }

    // Lines the pool prints with a part this family does not carry (counters, a quoted ability, a power threshold,
    // a duration, a condition): each is left unread, never read in part.
    [Theory]
    [InlineData("Spark Double")]
    [InlineData("Phantasmal Image")]
    [InlineData("Machine God's Effigy")]
    [InlineData("Deceptive Frostkite")]
    [InlineData("Cursed Mirror")]
    [InlineData("Protean Raider")]
    [InlineData("Mockingbird")]
    public void ALineWithAPartNotCarriedIsNotRead(string name) =>
        Read(EmbeddedCardRepository.Shared.GetByName(name)!).Should().BeEmpty();

    [Theory]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield, except it has haste and it's an artifact in addition to its other types.")]
    [InlineData("You may have this creature enter as a copy of an creature on the battlefield.")]
    [InlineData("You may have this creature enter as a copy of any creature on the battlefield.  ")]
    [InlineData("You may have this artifact enter as a copy of any creature on the battlefield.")]
    [InlineData("You may have Somebody enter as a copy of any creature on the battlefield.")]
    public void AWordTheDataWouldDropRefusesTheLine(string line)
    {
        var card = new CardEntity { Name = "Clone", TypeLine = "Creature — Shapeshifter", OracleText = line };

        Family.Read(card, line).Should().BeNull();
    }

    private static IEnumerable<(string Line, LineReading Reading)> Read(CardEntity card) =>
        from line in card.OracleText!.Split('\n')
        let reading = Family.Read(card, line)
        where reading is not null
        select (line, reading);
}
