using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class ShufflePermanentAndRevealFamilyWriterTests
{
    private static readonly ShufflePermanentAndRevealFamily Family = new();
    private const string Printed = "The owner of target permanent shuffles it into their library, then reveals the top card of their library. "
        + "If it's a permanent card, they put it onto the battlefield.";

    [Fact]
    public void TheWholeSpellRoundTripsAndWritesAnExactDefinition()
    {
        var card = Pool("Chaos Warp");
        var reading = Family.Read(card, Printed)!;
        reading.Should().NotBeNull();
        Family.TryRender(reading).Should().Be(Printed);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        var frame = new SpellDef(Seq.Of(TargetSpec.Permanent()), new EffectDef.ShufflePermanentAndReveal(new Affected.Target(0)));
        Family.DefineSpell(reading).Should().Be(frame);
        var written = Written(card);
        written.Definition.Faces[0].Spell.Should().Be(frame);
        DefinitionSource.Write(written).Should().Contain("targets.Target(TargetSpec.Permanent())")
            .And.Contain("new EffectDef.ShufflePermanentAndReveal(new Affected.Target(0))").And.NotContain(Printed);
    }

    [Theory]
    [InlineData("Oblation")]
    [InlineData("Deglamer")]
    [InlineData("Unravel the Aether")]
    [InlineData("Audacious Swap")]
    [InlineData("Zoyowa's Justice")]
    public void NeighboringPrintedSpellsAreNotRead(string name)
    {
        var card = Pool(name);
        PrintedLines.Of(card).Should().NotBeEmpty();
        PrintedLines.Of(card).Should().OnlyContain(line => Family.Read(card, line.RecordText) == null);
    }

    [Fact]
    public void AChangedTargetOrRiderDoesNotBorrowTheProof()
    {
        string[] nearMisses =
        [
            Printed.Replace("target permanent", "target nonland permanent", StringComparison.Ordinal),
            Printed.Replace("reveals", "may reveal", StringComparison.Ordinal),
            Printed.Replace("permanent card", "creature card", StringComparison.Ordinal),
            Printed + " Draw a card."
        ];
        foreach (var line in nearMisses)
            Family.Read(Row("Zz Fixture Instant", "Instant", line), line).Should().BeNull();
        Family.Read(Row("Zz Fixture Instant", "Instant", $"Choose one —\n• {Printed}\n• Draw a card."), Printed)
            .Should().BeNull();

        var writer = (IAbilitySourceWriter)Family;
        var effect = new EffectDef.ShufflePermanentAndReveal(new Affected.Target(0));
        writer.TryWriteSpell(new SpellDef(Seq.Of(TargetSpec.NonlandPermanent()), effect), "Fixture").Should().BeNull();
        writer.TryWriteSpell(new SpellDef(Seq.Of(TargetSpec.Permanent()), effect with { Who = new Affected.Target(1) }), "Fixture")
            .Should().BeNull();
    }
}
