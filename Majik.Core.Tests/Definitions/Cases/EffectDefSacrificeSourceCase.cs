using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefSacrificeSourceCase : RecordCase<EffectDef.SacrificeSource>
{
    protected override EffectDef.SacrificeSource Make() => new(new Affected.ThisObject("it"));
    internal override IEnumerable<object> Different() =>
        [new EffectDef.SacrificeSource(new Affected.ThisObject("this creature")), Make() with { AtEndOfCombat = true }];
}
