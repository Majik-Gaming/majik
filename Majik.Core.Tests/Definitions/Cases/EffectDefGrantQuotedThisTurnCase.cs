using Majik.Core.CardText.Families;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class EffectDefGrantQuotedThisTurnCase : RecordCase<EffectDef.GrantQuotedThisTurn>
{
    protected override EffectDef.GrantQuotedThisTurn Make() => new(LandAnimationAttackCounterFamily.CounterAttack, new Affected.ThisObject());
}
