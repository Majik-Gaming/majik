using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "{cost}: Regenerate this creature." (CR 602.1, 701.19a, 614.8): a valid mana cost
/// and the whole frame, with the card's name or kind as the line has it.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class RegenerateSelfWriterTests
{
    private static ActivatedAbilityDef Regenerate(string mana, string? reference = null, TimingDef? timing = null) =>
        new(Seq.Of<CostDef>(new CostDef.Mana(mana)), default, new EffectDef.Regenerate(new Affected.ThisObject(reference)), timing ?? TimingDef.AnyTime);

    [Theory]
    [InlineData("this creature", "")]
    [InlineData("Fixture", "CardName[..7]")]
    [InlineData("Fixture the Guardian", "CardName")]
    [InlineData("this permanent", "\"this permanent\"")]
    public void TheTypedActivation_IsWrittenWithoutItsRulesLine(string subject, string referenceSource)
    {
        var line = $"{{1}}{{B/G}}: Regenerate {subject}.";
        var row = Row("Fixture the Guardian", "Legendary Creature — Bird", text: line);
        var card = Written(row);

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which
            .Should().Be(Grammar.Engine.ReadLine<ActivatedAbilityDef>(line, row, out _));
        DefinitionSource.Write(card).Should().NotContain(line).And.Contain(
            $".Activated(static c => c.Mana(\"{{1}}{{B/G}}\"), static t => {{ }}, new EffectDef.Regenerate(new Affected.ThisObject({referenceSource})))")
            .And.NotContain("Layers");
    }

    [Fact]
    public void ACostThatIsNotAManaCost_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Regenerate("{1}{Q}")));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void SorceryTimingIsWrittenByTheSharedFrame()
    {
        var frame = Regenerate("{1}", timing: TimingDef.Sorcery);

        ((IAbilitySourceWriter)new RegenerateSelfFamily()).TryWriteAbility(frame, "Fixture").Should().BeNull();
        DefinitionSource.Write(Hand(frame)).Should().Contain("TimingDef.Sorcery");
    }

    [Fact]
    public void TheTapCostIsWrittenByTheSharedFrame()
    {
        var withTap = new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana("{1}"), new CostDef.TapSelf()), default,
            new EffectDef.Regenerate(new Affected.ThisObject(null)), TimingDef.AnyTime);

        ((IAbilitySourceWriter)new RegenerateSelfFamily()).TryWriteAbility(withTap, "Fixture").Should().BeNull();
        DefinitionSource.Write(Hand(withTap)).Should().Contain("new CostDef.TapSelf()");
    }
}
