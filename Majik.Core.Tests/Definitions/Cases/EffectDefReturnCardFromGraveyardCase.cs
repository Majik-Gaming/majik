using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefReturnCardFromGraveyardCase : RecordCase<EffectDef.ReturnCardFromGraveyard>
{
    protected override EffectDef.ReturnCardFromGraveyard Make() => new(0);

    internal override IEnumerable<object> Different() => [new EffectDef.ReturnCardFromGraveyard(1)];
}
