using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class ConditionalColorManaFamilyWriterTests
{
    private static readonly ConditionalColorManaFamily Family = new();
    private const string Present = "{T}: Add one mana of any color. If you control a creature with power 4 or greater, add two mana of any one color instead.";
    private static readonly ConditionDef.YouControl Condition =
        new(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4));
    private static readonly TapManaDef Frame = new(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}"), DoubleOutputIf: Condition);

    [Fact]
    public void TheExactLineRoundTripsThroughATypedOutputRead()
    {
        var card = Pool("Ilysian Caryatid");
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        line.Text.Should().Be(Present);
        var reading = Family.Read(card, line)!;
        Family.TryRender(reading).Should().Be(Present);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        Family.Define(reading)!.Value.Should().Equal(Frame);
        var generated = Written(card);
        generated.Definition.Faces[0].Abilities.Should().Equal(Frame);
        DefinitionSource.Write(generated).Should()
            .Contain("DoubleOutputIf: new ConditionDef.YouControl((ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4)))")
            .And.NotContain(Present);
    }

    [Theory]
    [InlineData("power 4", "power 3")]
    [InlineData("you control", "an opponent controls")]
    [InlineData("a creature", "a permanent")]
    [InlineData("two mana", "three mana")]
    [InlineData("any one color", "any combination of colors")]
    [InlineData("instead.", "as well.")]
    [InlineData("{T}:", "{1}, {T}:")]
    [InlineData(". If", ".\nIf")]
    public void PartialOrChangedTextIsNotClaimed(string from, string to)
    {
        var text = Present.Replace(from, to, StringComparison.Ordinal);
        var card = Row("Zz Fixture", typeLine: "Creature — Plant", text: text);
        PrintedLines.Of(card).Should().OnlyContain(line => Family.Read(card, line) == null);
    }

    [Theory]
    [InlineData("Station\n4+ — ")]
    [InlineData("This creature has \"")]
    [InlineData("Threshold — ")]
    public void ScopedOccurrencesCannotClaimTheOwnedLine(string prefix)
    {
        var text = prefix + Present + (prefix.EndsWith('"') ? "\"" : "");
        var card = Row("Zz Fixture", typeLine: "Creature — Plant", text: text);
        Family.Read(card, Present).Should().BeNull();
    }

    [Fact]
    public void WriterRefusesOtherAmountsAndQualifiers()
    {
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(Frame, "Zz Fixture").Should().NotBeNull();
        TapManaDef[] mutants =
        [
            Frame with { DoubleOutputIf = null },
            Frame with { DoubleOutputIf = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3)) },
            Frame with { Outputs = Seq.Of("{W}{U}", "{U}", "{B}", "{R}", "{G}") },
            Frame with { Outputs = Seq.Of("{W}", "{U}", "{B}", "{R}", "{C}") },
            Frame with { Outputs = Seq.Of("{W}", "{U}", "{B}", "{R}") },
        ];
        foreach (var mutant in mutants) writer.TryWriteAbility(mutant, "Zz Fixture").Should().BeNull();
        ((IAbilitySourceWriter)new TapForManaFamily()).TryWriteAbility(Frame, "Zz Fixture").Should().BeNull();
    }
}
