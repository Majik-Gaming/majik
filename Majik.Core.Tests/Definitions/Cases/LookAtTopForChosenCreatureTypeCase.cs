using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LookAtTopForChosenCreatureTypeCase : RecordCase<EffectDef.LookAtTopForChosenCreatureType>
{
    protected override EffectDef.LookAtTopForChosenCreatureType Make() => new();

    internal override IEnumerable<object> Different() => [];
}
