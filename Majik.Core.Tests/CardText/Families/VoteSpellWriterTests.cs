using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("Category", "Guard")]
public sealed class VoteSpellWriterTests
{
    private static readonly VoteSpellFamily Family = new();
    private static readonly CardEntity PrintedCard = EmbeddedCardRepository.Shared.GetByName("Selvala's Stampede")!;
    private static readonly string PrintedText = Assert.Single(PrintedLines.Of(PrintedCard), line => line.Number > 0).Text;

    [Fact]
    public void TheWholeLineRoundTripsAndWritesBothOutcomes()
    {
        var reading = Assert.IsType<LineReading>(Family.Read(PrintedCard, PrintedText));
        Assert.Equal("wild/free", reading.Parameters);
        Assert.Equal(PrintedText, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), PrintedCard));
        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        Assert.Empty(spell.Targets);
        var vote = Assert.IsType<EffectDef.Vote>(spell.Effect);
        Assert.Equal(["wild", "free"], vote.Options);
        var written = AbilitySource.WriteSpell(PrintedCard.Name, spell, AbilitySource.Writers).Call;
        Assert.Contains("new EffectDef.RevealCreaturesToBattlefieldThenShuffle(new QuantityDef.VotesFor(\"wild\"))", written);
        Assert.Contains("MaximumCount = new QuantityDef.VotesFor(\"free\")", written);
    }

    [Theory]
    [InlineData("for each wild vote", "for each free vote")]
    [InlineData("free vote.", "wild vote.")]
    [InlineData("wild or free.", "wild or free or tame.")]
    [InlineData("each player votes", "each player secretly votes")]
    [InlineData("Council's dilemma — ", "")]
    [InlineData("Council's dilemma", "Will of the council")]
    [InlineData("a permanent card", "a creature card")]
    [InlineData("then shuffle the rest into your library", "then put the rest on the bottom of your library")]
    [InlineData("free vote.", "free vote. Draw a card.")]
    public void AChangedLineIsNotRead(string from, string to)
    {
        var changed = PrintedText.Replace(from, to, StringComparison.Ordinal);
        Assert.NotEqual(PrintedText, changed);
        var card = new CardEntity { Name = "Fixture", TypeLine = "Sorcery", OracleText = changed };
        Assert.Null(Family.Read(card, changed));
    }

    [Fact]
    public void NoOtherPoolCardIsRead()
    {
        var read = EmbeddedCardRepository.Shared.Search(null, false, int.MaxValue)
            .Where(card => PrintedLines.Of(card).Any(line => line.Number > 0 && Family.Read(card, line.Text) is not null))
            .Select(card => card.Name);

        Assert.Equal(["Selvala's Stampede"], read);
    }

    [Fact]
    public void AnotherHostOrAChangedSpellIsNotClaimed()
    {
        var creature = new CardEntity { Name = "Fixture", TypeLine = "Creature", OracleText = PrintedText };
        Assert.Null(Family.Read(creature, PrintedText));

        var other = new SpellDef(default, new EffectDef.Vote(Seq.Of("wild", "free"), new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.RevealCreaturesToBattlefieldThenShuffle(new QuantityDef.VotesFor("free")),
            new EffectDef.MayPutFromHand(new CostSpellFilter.PermanentCard())
                { MaximumCount = new QuantityDef.VotesFor("wild") }))));
        Assert.Null(((IAbilitySourceWriter)Family).TryWriteSpell(other, "Fixture"));
    }
}
