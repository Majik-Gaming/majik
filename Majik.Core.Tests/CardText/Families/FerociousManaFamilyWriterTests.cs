using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class FerociousManaFamilyWriterTests
{
    private const string Unconditional = "{T}: Add {G}.";
    private const string Printed = "Ferocious — {T}: Add {G}{G}. Activate only if you control a creature with power 4 or greater.";
    private static readonly FerociousManaFamily Family = new();
    private static readonly ConditionDef.YouControl Condition =
        new(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4));
    private static readonly TapManaDef Frame = new(Seq.Of("{G}{G}"), ActivationCondition: Condition);

    [Fact]
    public void TheSeparateRestrictedActivationRoundTripsThroughTheDefinitionWriter()
    {
        var card = Pool("Whisperer of the Wilds");
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 2);
        var reading = Family.Read(card, line)!;
        Family.TryRender(reading).Should().Be(Printed);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        Family.Define(reading)!.Value.Should().Equal(Frame);
        Family.Read(card, Unconditional).Should().BeNull();

        var generated = Written(card);
        generated.Definition.Faces[0].Abilities.Should().Equal(new TapManaDef(Seq.Of("{G}")), Frame);
        DefinitionSource.Write(generated).Should()
            .Contain("ActivationCondition: new ConditionDef.YouControl((ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(4)))")
            .And.NotContain(Printed);
    }

    [Theory]
    [InlineData("power 4", "power 3")]
    [InlineData("you control", "an opponent controls")]
    [InlineData("a creature", "a permanent")]
    [InlineData("{T}:", "{1}, {T}:")]
    [InlineData("{G}{G}", "{G} or {R}")]
    [InlineData("or greater.", "or greater. Draw a card.")]
    public void AChangedParagraphCannotBindThroughTheFerociousOrBareTapReader(string from, string to)
    {
        var altered = Printed.Replace(from, to, StringComparison.Ordinal);
        var card = Row("Zz Fixture", text: Unconditional + "\n" + altered);
        PrintedLines.Of(card).Should().OnlyContain(line => Family.Read(card, line) == null);
        OracleManaBinder.ParseTapManaCosts(card.OracleText).Should().Equal(ManaCost.Parse("G"));
    }

    [Theory]
    [InlineData("Station\n4+ — ")]
    [InlineData("This creature has \"")]
    [InlineData("Threshold — ")]
    public void ScopedOccurrencesCannotClaimTheOwnedLine(string prefix)
    {
        var text = prefix + Printed + (prefix.EndsWith('"') ? "\"" : "");
        var card = Row("Zz Fixture", text: text);
        PrintedLines.Of(card).Should().OnlyContain(line => Family.Read(card, line) == null);
        Family.Read(card, Printed).Should().BeNull();
    }

    [Fact]
    public void TheWriterRequiresTheExactFrameAndDeclinesOtherConditionsAndCosts()
    {
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(Frame, "Zz Fixture").Should().NotBeNull();
        TapManaDef[] alternatives =
        [
            Frame with { ActivationCondition = null },
            Frame with { ActivationCondition = new ConditionDef.YouControl(ObjectFilter.Is(CardType.Creature) & ObjectFilter.PowerAtLeast(3)) },
            Frame with { ActivationCondition = new ConditionDef.YouControl(ObjectFilter.PowerAtLeast(4)) },
            Frame with { Outputs = Seq.Of("{G}", "{R}") },
            Frame with { Outputs = Seq.Of("{1}") },
            Frame with { Price = new CostDef.Mana("{1}") },
            Frame with { DamageToController = 1 },
        ];
        foreach (var alternative in alternatives)
            writer.TryWriteAbility(alternative, "Zz Fixture").Should().BeNull();
        ((IAbilitySourceWriter)new TapForManaFamily()).TryWriteAbility(Frame, "Zz Fixture").Should().BeNull();
    }
}
