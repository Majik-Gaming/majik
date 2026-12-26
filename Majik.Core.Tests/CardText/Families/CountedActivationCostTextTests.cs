using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class CountedActivationCostTextTests
{
    private const string Draw = "{5}{U}, {T}: Draw a card.";
    private const string Tail = " This ability costs {2} less to activate for each other artifact you control.";

    [Fact]
    public void TheFrameKeepsTheCountInItsTextCitationAndSource()
    {
        const string line = Draw + Tail;
        var card = Row(line);
        var family = new SimpleActivationFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.Equal(line, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        Assert.Equal(reading, family.Uncite(family.Cite(reading)));
        var frame = Assert.IsType<ActivatedAbilityDef>(Assert.Single(family.Define(reading)!.Value));
        Assert.Equal(new ActivationCostReduction(2,
            CountNoun.Read("other artifact you control", plural: false)!), frame.CostsLess);
        Assert.Equal(TimingDef.AnyTime, frame.Timing);
        Assert.Empty(frame.Targets);
        Assert.IsType<EffectDef.Draw>(frame.Effect);
        var writer = Assert.Single(AbilitySource.Writers, c => c.Writer.TryPrintAbility(frame) is not null).Writer;
        Assert.Equal(line, writer.TryPrintAbility(frame));
        var generated = Generate(card);
        Assert.Equal(frame, Assert.Single(generated.Definition.Faces[0].Abilities));
        Assert.Contains("CostsLess = new ActivationCostReduction(2, Quantity.Count(Selector.Permanents(",
            DefinitionSource.Write(generated), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("for each other artifact you control and another creature.")]
    [InlineData("for each flugelhorn you control.")]
    [InlineData("for each Town you control.")]
    [InlineData("for each attacking creature you control.")]
    [InlineData("for each other artifact you control. Draw a card.")]
    [InlineData("for each other artifact you control. Activate only as a sorcery.")]
    [InlineData("if you control an artifact.")]
    public void AnUnprovedCountOrExtraClauseRefusesTheWholeLine(string tail)
    {
        var line = Draw + " This ability costs {2} less to activate " + tail;
        Assert.Null(new SimpleActivationFamily().Read(Row(line), line));
    }

    [Theory]
    [InlineData("{0}")]
    [InlineData("{01}")]
    [InlineData("{X}")]
    [InlineData("{U}")]
    [InlineData("{1}{U}")]
    [InlineData("{2147483648}")]
    public void OnlyOnePositiveGenericAmountIsRead(string mana)
    {
        var line = Draw + $" This ability costs {mana} less to activate for each other artifact you control.";
        Assert.Null(new SimpleActivationFamily().Read(Row(line), line));
    }

    [Fact]
    public void TheSharedFrameRefusesACountWithNoActivationGame()
    {
        const string effect = "{4}{R}, {T}: Create a 2/2 red Dwarf creature token.";
        const string line = effect + " This ability costs {1} less to activate for each Equipment you control.";
        Assert.NotNull(Grammar.Engine.ReadLine<ActivatedAbilityDef>(effect, Row(effect), out _));
        Assert.Null(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, Row(line), out _));
    }

    [Fact]
    public void AWriterThatDoesNotOwnTheReductionRefusesTheFrame()
    {
        const string printed = "{2}, {T}, Sacrifice this artifact: Draw a card.";
        var card = Row(printed);
        var frame = Assert.IsType<ActivatedAbilityDef>(Generate(card).Definition.Faces[0].Abilities.Single());
        var existing = Assert.Single(AbilitySource.Writers, c => c.Writer.TryWriteAbility(frame, card.Name) is not null);
        var discounted = frame with
        {
            CostsLess = new ActivationCostReduction(1, Quantity.Count(Selector.Permanents(
                ObjectFilter.Is(CardType.Artifact) & ObjectFilter.Other & ObjectFilter.YouControl))),
        };
        Assert.Null(existing.Writer.TryWriteAbility(discounted, card.Name));
        Assert.Null(existing.Writer.TryPrintAbility(discounted));
    }

    private static CardEntity Row(string line) =>
        WriterTestKit.Row("Counted Price Fixture", "Artifact", line, power: null, toughness: null);

    private static GeneratedCard Generate(CardEntity card)
    {
        var result = DefinitionGenerator.Generate(card);
        Assert.True(result.Card is not null, string.Join("; ", result.Refusals));
        return result.Card!;
    }
}
