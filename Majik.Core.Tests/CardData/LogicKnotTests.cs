using FluentAssertions;
using Xunit;

namespace Majik.Core.Tests.CardData;

public class LogicKnotTests
{
    /// <summary>"Unless its controller pays {X}" binds X chosen by the caster;
    /// "{X}, where X is …" (Spell Rupture, Thassa's Rebuff) is an amount the
    /// text defines, so the template leaves it alone: binding it made those
    /// spells ask for an X their cost does not have.</summary>
    [Theory]
    [InlineData("Counter target spell unless its controller pays {X}.", true)]
    [InlineData("Counter target spell unless its controller pays {X}, where X is the greatest power among creatures you control.", false)]
    [InlineData("Counter target spell unless its controller pays {X}, where X is your devotion to blue.", true)]
    [InlineData("Counter target spell unless its controller pays {3}.", true)]
    public void CounterUnlessPay_BindsAChosenX_NotAnXTheTextDefines(string oracle, bool binds)
    {
        var parameters = new Majik.Core.CardData.SpellTemplates.Templates.Counter.CounterUnlessPayTemplate().TryExtractParams(oracle);
        (parameters is not null).Should().Be(binds);
    }
}
