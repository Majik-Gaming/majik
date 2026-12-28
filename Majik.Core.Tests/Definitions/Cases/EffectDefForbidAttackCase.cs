using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefForbidAttackCase : RecordCase<EffectDef.ForbidAttack>
{
    protected override EffectDef.ForbidAttack Make() => new(new Affected.Target(0),
        AttackedKinds.Player | AttackedKinds.Planeswalker,
        new DurationDef.Conditional([new(DurationObject.Affected, DurationState.HasCounter) { Counter = CounterType.Charge }]),
        Exact: true);

    internal override IEnumerable<object> Different()
    {
        yield return new EffectDef.ForbidAttack(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))),
            AttackedKinds.Any, DurationDef.DuringTheirNextTurn, AttackingPlayer: new Affected.TriggeringPlayer(),
            AttackerWords: EffectDef.ForbidAttack.AttackerPhrase.ThatPlayer);
    }
}
