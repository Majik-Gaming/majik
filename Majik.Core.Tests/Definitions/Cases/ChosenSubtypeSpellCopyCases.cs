using Majik.Core.Definitions;
using Majik.Core.Services;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SpellCastOfChosenCreatureTypeCase : RecordCase<TriggerDef.SpellCastOfChosenCreatureType>
{
    protected override TriggerDef.SpellCastOfChosenCreatureType Make() => new();
}

internal sealed class CopySpellCase : RecordCase<EffectDef.CopySpell>
{
    protected override EffectDef.CopySpell Make() =>
        new(new SpellCopySubject.Target(0), SpellCopyTargetPolicy.MayChooseNew);
}

internal sealed class CopySpellTargetCase : RecordCase<SpellCopySubject.Target>
{
    protected override SpellCopySubject.Target Make() => new(0);
}

internal sealed class CopySpellTriggeringCastCase : RecordCase<SpellCopySubject.TriggeringCast>
{
    protected override SpellCopySubject.TriggeringCast Make() => new();
}
