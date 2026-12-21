using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>CR 508.3a, 608.2g. A named attack trigger can offer casts from the cards it exiles.</summary>
internal sealed class AttackExileEachFreeCastsPartition : TriggeredLinePartition
{
    internal const string Name = "attack-exile-each-free-casts";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ExileTopOfEachLibraryAndCastSpells;

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { PrintedReference: not null, While: null },
        Effect: EffectDef.ExileTopOfEachLibraryAndCastSpells,
        Optional: false, If: null, Word: null, Targets.Count: 0, FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    };
}
