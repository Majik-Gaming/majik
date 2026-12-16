using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of the landfall self-pump (CR 603.6a, 603.2c, 611.2c, 613.4c, 514.2): the trigger, the object
/// that triggered and its whole frame.</summary>
[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class LandfallPumpWriterTests
{
    [Fact]
    public void ThePrintedLine_IsWrittenAsTheSelfPump_WithNoNamespaceBeyondTheEnvelope()
    {
        var row = Row("Zz Fixture Lander", text: "Landfall — Whenever a land you control enters, this creature gets +2/+2 until end of turn.");

        var text = FileOf(row);

        text.Should().Contain(".WithAbility(new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(), EffectDef.Pump(new Affected.ThisObject(), "
            + "new QuantityDef.Fixed(2), new QuantityDef.Fixed(2))));\n").And.NotContain("Layers");
    }

    [Fact]
    public void APumpWithAPrintedReference_IsWrittenAsTheTriggeredFrame()
    {
        var named = new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(), new EffectDef.ModifyPt(new Affected.ThisObject("Zz"),
            new QuantityDef.Fixed(1), new QuantityDef.Fixed(1), DurationDef.UntilEndOfTurn));

        // Not the landfall family's frame; its words are a line the triggered frame reads (#6296), so that writes it.
        DefinitionSource.Write(Hand(named)).Should()
            .Contain("WithAbility(new TriggeredAbilityDef(new TriggerDef.LandEntersUnderYourControl(),")
            .And.Contain("new Affected.ThisObject(CardName[..2])");
    }
}
