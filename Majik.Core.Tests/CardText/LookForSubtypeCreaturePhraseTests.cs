using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

public sealed class LookForSubtypeCreaturePhraseTests
{
    private const string Look = "Look at the top five cards of your library. You may put a Klingon or Warrior "
        + "creature card from among them onto the battlefield. Put the rest on the bottom of your library in a random order";

    [Theory]
    [InlineData("five", "a Klingon or Warrior", 5, CardSubtype.Klingon, CardSubtype.Warrior, null)]
    [InlineData("eight", "a Dragon", 8, CardSubtype.Dragon, null, null)]
    [InlineData("two", "an Elf or Time Lord", 2, CardSubtype.Elf, CardSubtype.TimeLord, null)]
    [InlineData("ten", "a Klingon or Warrior or Dragon", 10, CardSubtype.Klingon, CardSubtype.Warrior, CardSubtype.Dragon)]
    public void TheFilterAndNumeralRoundTrip(string numeral, string kind, int count, CardSubtype first, CardSubtype? second,
        CardSubtype? third)
    {
        var words = Look.Replace("five", numeral, StringComparison.Ordinal)
            .Replace("a Klingon or Warrior", kind, StringComparison.Ordinal);
        var effect = Assert.IsType<EffectDef.LookForSubtypeCreatureToBattlefield>(LookForSubtypeCreaturePhrase.Read(words));
        var subtypes = new[] { first, second, third }.OfType<CardSubtype>();
        Assert.Equal(subtypes, effect.Subtypes);
        Assert.Equal(count, effect.Count);
        Assert.Equal(words, LookForSubtypeCreaturePhrase.Print(effect));
    }

    [Theory]
    [InlineData("Look at", "Reveal")]
    [InlineData("You may put", "Put")]
    [InlineData("Klingon or Warrior", "Klingon and Warrior")]
    [InlineData("Klingon or Warrior", "Klingon or Forest")]
    [InlineData("Klingon or Warrior", "Klingon or Klingon")]
    [InlineData("creature card", "card")]
    [InlineData("onto the battlefield", "onto the battlefield tapped and attacking")]
    [InlineData("in a random order", "in any order")]
    public void OtherInstructionsAreRefused(string from, string to) =>
        Assert.Null(LookForSubtypeCreaturePhrase.Read(Look.Replace(from, to, StringComparison.Ordinal)));

    [Fact]
    public void TheDefinitionRequiresACreatureSubtype()
    {
        Assert.Throws<ArgumentException>(() => new EffectDef.LookForSubtypeCreatureToBattlefield(5, Seq<CardSubtype>.Empty));
        Assert.Throws<ArgumentException>(() => new EffectDef.LookForSubtypeCreatureToBattlefield(5, CardSubtype.Forest));
    }
}
