using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The example of <see cref="CostDef.TapTotalPower"/> (#6450).</summary>
internal sealed class CostDefTapTotalPowerCase : RecordCase<CostDef.TapTotalPower>
{
    protected override CostDef.TapTotalPower Make() => new(3, crews: true);

    internal override IEnumerable<object> Different() => [new CostDef.TapTotalPower(2, crews: true), new CostDef.TapTotalPower(3)];

    internal override IEnumerable<RefusedDefinition> Refused() => [Refuse(() => new CostDef.TapTotalPower(0, crews: true))];
}

/// <summary>The example of <see cref="EffectDef.BecomeCrewed"/> (#6450).</summary>
internal sealed class EffectDefBecomeCrewedCase : RecordCase<EffectDef.BecomeCrewed>
{
    protected override EffectDef.BecomeCrewed Make() => new();
}
