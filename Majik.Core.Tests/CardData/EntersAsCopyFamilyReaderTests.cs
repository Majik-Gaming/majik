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
        "Activated Sleeper", "Body Double", "Clever Impersonator", "Clone", "Copy Artifact", "Copy Enchantment", "Copy Land", "Echoing Deeps", "Ezri Dax, Newly Joined",
        "Jwari Shapeshifter", "Malleable Impostor", "Masterwork of Ingenuity", "Mirror Image", "Mirrormade",
        "Phyrexian Metamorph", "Quicksilver Gargantuan", "Sculpting Steel", "Stunt Double", "Vesuva", "Voq, Torchbearer",
        "Waxen Shapethief",
        "Altered Ego", "Auton Soldier", "Copycrook", "Dack's Duplicate", "Dominion Saboteur", "Machine God's Effigy",
        "Mercurial Pretender", "Mockingbird", "Omni-Changeling", "Phantasmal Image", "Protean Raider", "Sakashima's Protege",
        "Spark Double", "Undercover Operative",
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

    // A line with an unsupported clause is not claimed.
    [Theory]
    [InlineData("Deceptive Frostkite")]
    [InlineData("Cursed Mirror")]
    [InlineData("Flesh Duplicate")]
    [InlineData("The Mimeoplasm")]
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

    // One word of a released line changed to one the family does not carry: the whole line is refused.
    [Theory]
    [InlineData("Altered Ego", "X additional", "X fewer")]
    [InlineData("Altered Ego", "+1/+1 counters", "+1/+0 counters")]
    [InlineData("Auton Soldier", "has myriad", "has myriad 2")]
    [InlineData("Copycrook", "it connives", "it connives twice and wins")]
    [InlineData("Dack's Duplicate", "and dethrone", "or dethrone")]
    [InlineData("Dominion Saboteur", "number and kinds", "number or kinds")]
    [InlineData("Dominion Saboteur", "If you do", "If you don't")]
    [InlineData("Machine God's Effigy", "it's an artifact and", "it's not an artifact and")]
    [InlineData("Mercurial Pretender", "its owner's hand", "its owner's sideboard")]
    [InlineData("Mockingbird", "less than or equal to", "different from")]
    [InlineData("Mockingbird", "spent to cast", "paid to cast")]
    [InlineData("Phantasmal Image", "the target of", "the tenth target of")]
    [InlineData("Protean Raider", "you attacked", "an opponent attacked")]
    [InlineData("Sakashima's Protege", "entered this turn", "entered last turn")]
    [InlineData("Spark Double", "if it's a planeswalker", "if it's a battle")]
    [InlineData("Undercover Operative", "if you control", "if you own")]
    public void ANearMissOfAReleasedLineIsRefused(string name, string printed, string changed)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var (line, _) = Assert.Single(Read(row));
        line.Should().Contain(printed);
        line = line.Replace(printed, changed, StringComparison.Ordinal);
        var card = new CardEntity { Name = name, TypeLine = row.TypeLine, OracleText = line };

        Family.Read(card, line).Should().BeNull();
    }

    // "Her name is ... and she's a legendary Trill": one clause for every pronoun, and no word of it is dropped.
    [Theory]
    [InlineData("she", "her", "")]
    [InlineData("he", "his", "")]
    [InlineData("it", "its", "")]
    [InlineData("she", "her", "from the battlefield|from anywhere")]
    [InlineData("she", "her", "this turn|last turn")]
    [InlineData("she", "her", "your graveyard|your hand")]
    [InlineData("she", "her", "a legendary Trill|a snow Trill")]
    [InlineData("she", "her", "a legendary Trill|a legendary Equipment")]
    [InlineData("she", "her", "and she's|and he's")]
    [InlineData("she", "her", "her other types|its other types")]
    [InlineData("she", "her", "her other types|her other creature types")]
    public void ALegendarySubtypeOfAGraveyardArrivalIsReadWholeOrNotAtAll(string subject, string possessive, string change)
    {
        var line = "You may have Copyist enter as a copy of any creature card in your graveyard that was put there from the battlefield "
            + $"this turn, except {possessive} name is Copyist and {subject}'s a legendary Trill in addition to {possessive} other types.";
        if (change.Split('|') is [var word, var other])
        {
            line.Should().Contain(word);
            line = line.Replace(word, other, StringComparison.Ordinal);
        }
        var card = new CardEntity { Name = "Copyist", TypeLine = "Legendary Creature — Trill", OracleText = line };

        var reading = Family.Read(card, line);

        if (change.Length > 0) reading.Should().BeNull();
        else Family.TryRender(reading!)!.Replace(WholeLineFamily.OwnName, "Copyist").Should().Be(line);
    }

    private static IEnumerable<(string Line, LineReading Reading)> Read(CardEntity card) =>
        from printed in PrintedLines.Of(card)
        let reading = Family.Read(card, printed.Text)
        where reading is not null
        select (printed.Text, reading);
}
