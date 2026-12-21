using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefPayForAdditionalCombatCase : RecordCase<EffectDef.PayForAdditionalCombat>
{
    protected override EffectDef.PayForAdditionalCombat Make() => new(new CostDef.Mana("{5}{R}{R}"));

    internal override IEnumerable<object> Different() =>
        [new EffectDef.PayForAdditionalCombat(new CostDef.Mana("{4}{R}{R}"))];

    internal override IEnumerable<Action> Refused() =>
    [
        () => _ = new EffectDef.PayForAdditionalCombat(null!),
        () => _ = new EffectDef.PayForAdditionalCombat(new CostDef.Mana("{X}{R}{R}")),
    ];
}
