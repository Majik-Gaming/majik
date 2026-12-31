using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CreaturesAttackingYouCase : RecordCase<QuantityDef.CreaturesAttackingYou>
{
    protected override QuantityDef.CreaturesAttackingYou Make() => new();
}

internal sealed class PreventAllDamageThisTurnCase : RecordCase<EffectDef.PreventAllDamageThisTurn>
{
    protected override EffectDef.PreventAllDamageThisTurn Make() =>
        new(new(new(DamageEndpointKind.Target, Slot: 1), DamageEndpoint.Any, DamageKind.Combat));

    internal override IEnumerable<object> Different() =>
    [
        new EffectDef.PreventAllDamageThisTurn(new(new(DamageEndpointKind.Target), DamageEndpoint.Any, DamageKind.Combat)),
        new EffectDef.PreventAllDamageThisTurn(new(new(DamageEndpointKind.Target, Slot: 1), DamageEndpoint.Any)),
    ];
}
