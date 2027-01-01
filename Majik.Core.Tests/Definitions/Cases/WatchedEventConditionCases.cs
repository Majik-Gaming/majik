using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefPreviousTurnCase : RecordCase<ConditionDef.PreviousTurn>
{
    protected override ConditionDef.PreviousTurn Make() => new(ConditionDef.PreviousTurnFact.OnePlayerCastSpells, 2);
    internal override IEnumerable<object> Different() =>
        [Make() with { Minimum = 3 }, new ConditionDef.PreviousTurn(ConditionDef.PreviousTurnFact.AnotherCreatureEntered)];
}

internal sealed class EffectDefDoubleSourcePowerCase : RecordCase<EffectDef.DoubleSourcePower>
{
    protected override EffectDef.DoubleSourcePower Make() => new(new Affected.ThisObject("this creature"));
}
