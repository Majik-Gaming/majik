using System.Globalization;
using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "When this creature enters, you gain N life." (CR 603.6a, 119.3).</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersGainLifeWriterTests
{
    private static TriggeredAbilityDef Gain(int amount, params TargetSpec[] targets) =>
        new(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(amount)), Seq.Of(targets));

    [Fact]
    public void ACombatKeywordAndAnEntryGain_AreWrittenInPrintedOrder()
    {
        var card = Written(Pool("Valkyrior Skyrider"));

        card.Definition.Faces[0].Abilities.Should().Equal(new AbilityDef.Keyword("Flying"),
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(4))));
        DefinitionSource.Write(card).Should().Contain(
            ".WithKeyword(\"Flying\")\n        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(4))));\n");
    }

    [Fact]
    public void ATwoDigitGain_IsWrittenInFull_AndNeedsNoNamespaceBeyondTheEnvelope()
    {
        var text = FileOf(Row("Zz Fixture Healer", text: "When this creature enters, you gain 12 life."));

        text.Should().Contain("new EffectDef.GainLife(new QuantityDef.Fixed(12))").And.NotContain("Layers").And.NotContain("Targeting");
    }

    [Fact]
    public void ANumber_IsWrittenWithTheInvariantCulture_WhateverTheMachineUses()
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("sv-SE");
            DefinitionSource.Write(Hand(Gain(-3))).Should().Contain("new QuantityDef.Fixed(-3)");
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void AGainWithATarget_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Gain(3, TargetSpec.CreaturePermanent)));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void AGainOnAnotherTrigger_HasNoWriter_ItIsAnotherFamilysShape()
    {
        var onDeath = new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.GainLife(new QuantityDef.Fixed(1)));

        var write = () => DefinitionSource.Write(Hand(onDeath));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0").And.Contain("DiesSelf");
    }
}
