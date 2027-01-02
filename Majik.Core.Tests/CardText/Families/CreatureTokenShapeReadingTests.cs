using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>Every fixed creature token shape a spell can say (CR 111.3, 111.4, 105.2b, 105.2c).</summary>
[Trait("NotAGuard", "unit tests of one family's reader")]
public sealed class CreatureTokenShapeReadingTests
{
    private static readonly FixedCreatureTokenSpellFamily Family = new();

    [Theory]
    [InlineData("Create two 1/1 colorless Servo artifact creature tokens.")]
    [InlineData("Create a 1/1 colorless Spirit creature token.")]
    [InlineData("Create a 2/2 red and white Spirit creature token.")]
    [InlineData("Create a 3/3 white, blue, and black Angel Horror Soldier creature token.")]
    [InlineData("Create a 3/3 white, blue, black, red, and green Avatar creature token.")]
    [InlineData("Create two 2/2 white Knight Ally creature tokens.")]
    [InlineData("Create a 2/2 green Time Lord creature token.")]
    [InlineData("Create a 5/5 green Wurm creature token with trample.")]
    [InlineData("Create a 4/4 red Dragon Elemental creature token with flying and prowess.")]
    [InlineData("Create a 2/2 white Cleric creature token with flying, vigilance, and first strike.")]
    [InlineData("Create a 1/1 blue Shapeshifter creature token with changeling.")]
    [InlineData("Create five 1/1 red Goblin creature tokens with haste.")]
    [InlineData("Create ten 0/1 green Plant creature tokens with defender.")]
    [InlineData("Create eleven 1/1 white Soldier creature tokens.")]
    [InlineData("Create twelve 1/1 white Soldier creature tokens.")]
    [InlineData("Create an 8/8 blue Octopus creature token.")]
    [InlineData("Create a 1/1 white Spirit enchantment creature token with lifelink and double strike.")]
    [InlineData("Create a 3/3 colorless Phyrexian Golem artifact creature token.")]
    [InlineData("Create a 1/1 white Soldier creature token with \"This token can't block.\"")]
    public void EachShapeIsReadAndPrintsBackExactly(string text)
    {
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = text };
        var reading = Assert.IsType<LineReading>(Family.Read(card, text));
        Assert.Equal(text, Family.TryRender(reading));
        Assert.NotNull(Family.DefineSpell(reading));
    }

    [Theory]
    [InlineData("Create X 1/1 white Soldier creature tokens.")]
    [InlineData("Create a 1/1 white Soldier creature token for each creature you control.")]
    [InlineData("Create a 1/1 white Soldier creature token with \"This token can't block.\".")]
    [InlineData("Create a 1/1 white Soldier creature token named Bob.")]
    [InlineData("Create a legendary 1/1 white Soldier creature token.")]
    [InlineData("Create a token that's a copy of target creature.")]
    [InlineData("Create a 1/1 white Soldier creature token with toxic 1.")]
    [InlineData("Create a 1/1 white Soldier creature token with flying and flying.")]
    [InlineData("Create a 1/1 white Soldier creature token with flying, vigilance.")]
    [InlineData("Create a 1/1 white Soldier creature token with flying and vigilance and haste.")]
    [InlineData("Create a 1/1 white Soldier creature token with swampwalk.")]
    [InlineData("Create a 1/1 white and white Soldier creature token.")]
    [InlineData("Create a 1/1 white, blue and black Soldier creature token.")]
    [InlineData("Create a 1/1 colorless and white Soldier creature token.")]
    [InlineData("Create a 1/1 white Forest creature token.")]
    [InlineData("Create a 1/1 white Soldier Soldier creature token.")]
    [InlineData("Create a 1/1 white Soldier Knight Cleric Ally creature token.")]
    [InlineData("Create a 1/1 white Soldier land creature token.")]
    [InlineData("Create a 1/1 white Soldier artifact enchantment creature token.")]
    [InlineData("Create a 1/1 white Soldier creature tokens.")]
    [InlineData("Create two 1/1 white Soldier creature token.")]
    [InlineData("Create thirteen 1/1 white Soldier creature tokens.")]
    [InlineData("Create an 1/1 white Soldier creature token.")]
    [InlineData("Create a 8/8 blue Octopus creature token.")]
    [InlineData("Create a tapped 1/1 white Soldier creature token.")]
    [InlineData("Create a 1/1 white Soldier creature token that's attacking.")]
    public void EveryOtherWordingStaysUnread(string text) =>
        Assert.Null(Family.Read(new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = text }, text));

    // A caller other than the spell family does not compare what prints back.
    [Theory]
    [InlineData("create a 8/8 blue Octopus creature token")]
    [InlineData("create an 1/1 blue Octopus creature token")]
    [InlineData("create a 1/1 white, blue and black Soldier creature token")]
    [InlineData("create a 1/1 white Soldier creature token with flying, vigilance")]
    [InlineData("create a 1/1 colorless Dragon creature token with \"{R}: This land gets +1/+0 until end of turn.\"")]
    [InlineData("create a 1/1 red Dragon artifact creature token with \"{R}: This token gets +1/+0 until end of turn.\"")]
    public void TheEffectReaderRefusesWhatItWouldNotPrintBack(string phrase) =>
        Assert.Null(Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect, new Phrase(phrase)));

    [Fact]
    public void TheEffectReaderStillReadsTheQuotedAbilityOnTheOlderShape() =>
        Assert.IsType<EffectDef.CreateCreatureTokens>(Grammar.Engine.Start().Read<EffectDef>(NodeKind.Effect,
            new Phrase("create a 1/1 red Dragon creature token with \"{R}: This token gets +1/+0 until end of turn.\"")));
}
