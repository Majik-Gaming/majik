using Majik.Core.CardText;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class RevealTopCastCase : RecordCase<EffectDef.RevealTopCast>
{
    protected override EffectDef.RevealTopCast Make() => new(RevealTopCastLimit.BelowTriggeringSpell,
        RevealTopCastFallback.PutIntoHandIfNotCast);
}
