using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefDealDamageTogetherCase : RecordCase<EffectDef.DealDamageTogether>
{
    protected override EffectDef.DealDamageTogether Make() =>
        new(new(new Affected.Target(0), QuantityDef.Of(4)),
            new(new Affected.Target(1, Distributive: true), QuantityDef.Of(3)));
}

internal sealed class ConditionDefLandEnteredUnderYourControlCase : RecordCase<ConditionDef.LandEnteredUnderYourControl>
{
    protected override ConditionDef.LandEnteredUnderYourControl Make() => new();
}
