using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.Definitions.Cases;

public sealed class TogetherTests
{
    private static readonly EffectDef Pump =
        EffectDef.Pump(new Affected.ThisObject(), QuantityDef.Of(1), QuantityDef.Of(1));

    /// <summary>What a trigger refuses inside a mode, or records as it fires, it finds inside this node too
    /// (CR 603.3c, 608.2h).</summary>
    [Fact]
    public void ItSaysWhatAnyOfItsChangesSays()
    {
        var plain = new EffectDef.Together(Seq.Of(Pump, Pump));
        Assert.False(plain.ContainsModalChoice);
        Assert.False(plain.ReadsCastSpellPower);

        var modal = new EffectDef.Modal(1, 1, Seq.Of(new ModeDef("a", [], Pump), new ModeDef("b", [], Pump)));
        Assert.True(new EffectDef.Together(Seq.Of(Pump, modal)).ContainsModalChoice);
        var conditioned = new EffectDef.IfCastSpellPower(new ObjectFilter.PowerCompared(4, AtLeast: true), Pump);
        Assert.True(new EffectDef.Together(Seq.Of(Pump, conditioned)).ReadsCastSpellPower);
        Assert.Equal(Pump.Intent | BotIntent.Removal,
            new EffectDef.Together(Seq.Of(new EffectDef.GainControl(0), Pump)).Intent);
    }
}
