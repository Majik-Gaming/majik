using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class SpellCastOfChosenCreatureTypeCase : RecordCase<TriggerDef.SpellCastOfChosenCreatureType>
{
    protected override TriggerDef.SpellCastOfChosenCreatureType Make() => new();
}

internal sealed class CopyTriggeringSpellCase : RecordCase<EffectDef.CopyTriggeringSpell>
{
    protected override EffectDef.CopyTriggeringSpell Make() => new();
}
