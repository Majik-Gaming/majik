using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefConniveSelfCase : RecordCase<EffectDef.ConniveSelf>
{
    protected override EffectDef.ConniveSelf Make() => new(1);
    internal override IEnumerable<object> Different() => [new EffectDef.ConniveSelf(2)];
}

internal sealed class EffectDefExploreSelfCase : RecordCase<EffectDef.ExploreSelf>
{
    protected override EffectDef.ExploreSelf Make() => new(1);
    internal override IEnumerable<object> Different() => [new EffectDef.ExploreSelf(2)];
}

internal sealed class TriggerDefNthSpellEachTurnCase : RecordCase<TriggerDef.NthSpellEachTurn>
{
    protected override TriggerDef.NthSpellEachTurn Make() => new(2);
    internal override IEnumerable<object> Different() => [new TriggerDef.NthSpellEachTurn(3)];
}
