using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class StaticCombatDrawAnimationWriterTests
{
    private const string Bello = "Bello, Bard of the Brambles";

    [Fact]
    public void TheGeneratedDefinitionUsesOneStaticWithItsOwnTypedCombatTrigger()
    {
        var card = Written(Pool(Bello));
        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().BeOfType<AbilityDef.Static>()
            .Which.Effect.Parts.Should().HaveCount(3);
        DefinitionSource.Write(card).Should().Contain("new TriggerDef.CombatDamageSelf(TriggerPlayer.APlayer, \"this creature\")");
    }

    [Theory]
    [InlineData("During your turn", "During each turn")]
    [InlineData("non-Equipment artifact", "artifact")]
    [InlineData("non-Aura enchantment", "enchantment")]
    [InlineData("mana value 4 or greater", "mana value 4 or less")]
    [InlineData("deals combat damage", "deals damage")]
    [InlineData("draw a card", "you may draw a card")]
    public void RefusesOtherStaticAnimations(string current, string other)
    {
        var card = Pool(Bello);
        var text = PrintedLines.Of(card).Single(line => line.Number == 1).Text;
        var reader = new StaticCombatDrawAnimationFamily();
        reader.Read(card, text).Should().NotBeNull();
        reader.Read(card, text.Replace(current, other, StringComparison.Ordinal)).Should().BeNull();
    }

    [Theory]
    [InlineData("Station\n3+ | Flying\n{0}")]
    [InlineData("STATION 3 — Flying\n{0}")]
    [InlineData("Choose one —\n• {0}")]
    [InlineData("Solved — {0}")]
    [InlineData("Flying")]
    public void RefusesTheAnimationWithoutAnUnrestrictedPrintedParagraph(string oracle)
    {
        var text = PrintedLines.Of(Pool(Bello)).Single(line => line.Number == 1).Text;
        var card = Row(Bello, text: string.Format(oracle, text));
        new StaticCombatDrawAnimationFamily().Read(card, text).Should().BeNull();
    }
}
