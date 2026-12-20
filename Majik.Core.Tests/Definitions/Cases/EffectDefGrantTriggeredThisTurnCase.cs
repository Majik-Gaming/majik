using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGrantTriggeredThisTurnCase : RecordCase<EffectDef.GrantTriggeredThisTurn>
{
    protected override EffectDef.GrantTriggeredThisTurn Make() => new(LandAnimationAttackCounterFamily.CounterAttack);
}
