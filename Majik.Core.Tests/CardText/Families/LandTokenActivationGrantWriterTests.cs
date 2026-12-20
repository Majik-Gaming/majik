using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class LandTokenActivationGrantWriterTests
{
    private const string Line = "Lands you control have \"{T}: Create a Treasure token.\"";
    private static LandTokenActivationGrantFamily Family => new();

    [Fact]
    public void ThePrintedGrantWritesTheExactFilterAndBearerAbility()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Bootleggers' Stash")!;
        var result = DefinitionGenerator.Generate(row);
        var card = Assert.IsType<GeneratedCard>(result.Card);
        var grant = Assert.IsType<StaticActivatedAbilityGrant>(Assert.Single(card.Definition.Faces[0].Abilities));
        Assert.Equal(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl, grant.Recipients);
        Assert.IsType<CostDef.TapSelf>(Assert.Single(grant.Activation.Costs));
        Assert.Empty(grant.Activation.Targets);
        Assert.Equal(TimingDef.AnyTime, grant.Activation.Timing);
        Assert.Equal(new EffectDef.CreatePredefinedTokens(QuantityDef.Of(1), PredefinedToken.Treasure), grant.Activation.Effect);
        Assert.Equal(Line, ((IAbilitySourceWriter)Family).TryPrintAbility(grant));
        Assert.Null(((IAbilitySourceWriter)Family).TryPrintAbility(grant with { Recipients = ObjectFilter.Is(CardType.Land) }));
        Assert.Equal("{T}: Create a Treasure token.", grant.QuotedText);
        var source = DefinitionSource.Write(card);
        Assert.Contains("new StaticActivatedAbilityGrant", source);
        Assert.DoesNotContain(grant.QuotedText, source);
    }

    [Theory]
    [InlineData("Lands have \"{T}: Create a Treasure token.\"")]
    [InlineData("Lands you control have \"{T}: Create two Treasure tokens.\"")]
    [InlineData("Creatures you control have \"{T}: Create a Treasure token.\"")]
    [InlineData("Lands you control have \"{1}, {T}: Create a Treasure token.\"")]
    [InlineData("Lands you control have \"{T}: Create a Treasure token.\" until end of turn.")]
    public void NeighboringPhrasesDoNotReadAsTheGrant(string text)
    {
        var row = new CardEntity { Name = "Grant Fixture", TypeLine = "Artifact", OracleText = text };
        Assert.Null(Family.Read(row, text));
    }

    [Fact]
    public void TheGrantMustBeAnUnconditionalPrintedAbilityOfAPermanent()
    {
        var mode = new CardEntity
        {
            Name = "Scoped Fixture", TypeLine = "Artifact", OracleText = "Choose one —\n• " + Line + "\n• Draw a card."
        };
        var spell = new CardEntity { Name = "Spell Fixture", TypeLine = "Sorcery", OracleText = Line };
        Assert.Null(Family.Read(mode, Line));
        Assert.Null(Family.Read(spell, Line));
    }
}
