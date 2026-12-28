using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AttackAsThoughNoDefenderCase : RecordCase<EffectDef.AttackAsThoughNoDefender>
{
    protected override EffectDef.AttackAsThoughNoDefender Make() => new(Affected.ThisObject.ThisCreature);

    internal override IEnumerable<object> Different() => [new EffectDef.AttackAsThoughNoDefender(new Affected.Target(0))];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        Refuse(() => new EffectDef.AttackAsThoughNoDefender(null!)),
        Refuse(() => new EffectDef.AttackAsThoughNoDefender(new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature))))),
    ];
}
