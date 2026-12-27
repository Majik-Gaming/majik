using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class CopyTriggeringCastOrDrawCase : RecordCase<EffectDef.CopyTriggeringCastOrDraw>
{
    protected override EffectDef.CopyTriggeringCastOrDraw Make() =>
        new(new EffectDef.CopySpell(new SpellCopySubject.TriggeringCast(), SpellCopyTargetPolicy.MayChooseNew),
            new EffectDef.Draw(QuantityDef.Of(1)));
}
