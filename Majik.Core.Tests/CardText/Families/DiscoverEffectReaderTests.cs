using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the Discover effect reader")]
public sealed class DiscoverEffectReaderTests
{
    [Fact]
    public void ReadsTheFirstInstructionOfThePrintedCompoundLine()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Hit the Mother Lode")!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var text = line.Text.Split('.')[0].ToLowerInvariant();
        Assert.Equal(new EffectDef.Discover(new QuantityDef.Fixed(10)), Read(text, card));
        Assert.Null(Read(line.Text.ToLowerInvariant(), card));
        var reading = Assert.IsType<LineReading>(Grammar.Engine.ReadLine<LineReading>(line, card, out _));
        Assert.Equal(DiscoverTreasureSpellFamily.FamilyName, reading.Family);
    }

    [Theory]
    [InlineData("discover 1", 1)]
    [InlineData("discover 4", 4)]
    [InlineData("discover 10", 10)]
    public void RendersTheSameEffectPhrase(string text, int amount)
    {
        var node = Assert.IsType<EffectDef.Discover>(Read(text));
        Assert.Equal(new QuantityDef.Fixed(amount), node.Amount);
        Assert.Equal(text, Grammar.Engine.Start().Render(NodeKind.Effect, node));
    }

    [Theory]
    [InlineData("discover")]
    [InlineData("Discover 10")]
    [InlineData("discover  1")]
    [InlineData("discover 0")]
    [InlineData("discover 01")]
    [InlineData("discover 010")]
    [InlineData("discover 11")]
    [InlineData("discover +1")]
    [InlineData("discover １")]
    [InlineData("discover 2147483648")]
    [InlineData("discover X")]
    [InlineData("discover 10.")]
    [InlineData("discover 10 then draw")]
    public void RefusesPhrasesOutsideTheFixedEffectGrammar(string text) => Assert.Null(Read(text));

    [Fact]
    public void WritesTheTypedQuantity()
    {
        var node = Assert.IsType<EffectDef.Discover>(Read("discover 10"));
        Assert.Equal("new EffectDef.Discover(new QuantityDef.Fixed(10))",
            node.SourceIn(new DefinitionSourceWriter("Test Discover")));
    }

    [Theory]
    [InlineData("Primordial Gnawer")]
    [InlineData("Etali's Favor")]
    [InlineData("Trumpeting Carnosaur")]
    [InlineData("Chimil, the Inner Sun")]
    [InlineData("U.S.S. Discovery, at Black Alert")]
    public void TriggerReadersLeaveDiscoverHostsUnclaimed(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(card), line => line.Text.Contains("discover ", StringComparison.Ordinal));
        Assert.Null(Grammar.Engine.ReadLine<TriggeredAbilityDef>(line, card, out _));
        Assert.Null(Grammar.Engine.ReadLine<LineReading>(line, card, out _));
        Assert.Null(DefinitionGenerator.Generate(card).Card);
    }

    private static EffectDef? Read(string text, CardEntity? card = null) =>
        Grammar.Engine.Start(card).Read<EffectDef>(NodeKind.Effect, new Phrase(text, card));
}
