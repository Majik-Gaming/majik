using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Cards.Types;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>"A Klingon or Warrior", "a creature or planeswalker": the two nouns an entry or departure event names (CR 205.3,
/// 205.2a), read and printed back by the one reader of these words, and only for the events that ask for them.</summary>
[Trait("NotAGuard", "unit tests of one reader")]
public sealed class PermanentPhraseTwoNounTests
{
    private static ObjectFilter Subtypes(CardSubtype one, CardSubtype two) => ObjectFilter.Is(one) | ObjectFilter.Is(two);

    public static TheoryData<string, ObjectFilter> Forms => new()
    {
        { "another Klingon or Warrior you control", Subtypes(CardSubtype.Klingon, CardSubtype.Warrior) },
        { "a Klingon or Warrior creature", ObjectFilter.Is(CardType.Creature) & Subtypes(CardSubtype.Klingon, CardSubtype.Warrior) },
        { "another nontoken Elf or Berserker you control", !ObjectFilter.Token & Subtypes(CardSubtype.Elf, CardSubtype.Berserker) },
        { "an Aura or Equipment you control", Subtypes(CardSubtype.Aura, CardSubtype.Equipment) },
        { "another creature or planeswalker you control", ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Planeswalker) },
        { "another creature or artifact you control", ObjectFilter.Is(CardType.Creature) | ObjectFilter.Is(CardType.Artifact) },
        { "an artifact or creature an opponent controls", ObjectFilter.Is(CardType.Artifact) | ObjectFilter.Is(CardType.Creature) },
    };

    [Theory]
    [MemberData(nameof(Forms))]
    public void EachFormReadsAndPrintsBack(string words, ObjectFilter filter)
    {
        var read = PermanentPhrase.Read(words, either: true);
        read.Should().NotBeNull();
        read!.Value.What.Should().Be(filter);
        PermanentPhrase.Print(read.Value, either: true).Should().Be(words);
        var departed = PermanentPhrase.Read(words, departure: true, either: true);
        departed!.Value.What.Should().Be(filter);
    }

    // Each of these says something these forms do not: how far a word before the first noun reaches, a mixed pair, a third
    // noun, a qualifier after the second one, or a plural.
    [Theory]
    [InlineData("another nontoken artifact creature or Vehicle you control")]
    [InlineData("a legendary creature or artifact you control")]
    [InlineData("an artifact or Artificer you control")]
    [InlineData("a creature or Vehicle you control")]
    [InlineData("a creature or enchantment you control")]
    [InlineData("a creature or creature you control")]
    [InlineData("a Klingon or Klingon you control")]
    [InlineData("a Klingon or nontoken Warrior you control")]
    [InlineData("an Elf or Faerie or Warrior you control")]
    [InlineData("a Klingon or Warrior you control with flying")]
    [InlineData("a Klingon or Warrior token you control")]
    public void OtherPairsStayUnread(string words) => PermanentPhrase.Read(words, either: true).Should().BeNull();

    [Fact]
    public void ThePluralStaysUnread() =>
        PermanentPhrase.Read("Klingons or Warriors you control", plural: true, either: true).Should().BeNull();

    // "Attacks", "becomes the target" and "deals combat damage" share this reader and have no game for two nouns.
    [Fact]
    public void AnEventThatDoesNotAskForTwoNounsReadsNone() =>
        PermanentPhrase.Read("another Klingon or Warrior you control").Should().BeNull();
}
