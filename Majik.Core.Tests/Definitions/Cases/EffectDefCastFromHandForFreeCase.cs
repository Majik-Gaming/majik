using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefCastFromHandForFreeCase : RecordCase<EffectDef.CastFromHandForFree>
{
    protected override EffectDef.CastFromHandForFree Make() => new(5);
}
