using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class SelfEntryOrAttackGoadPartition : TriggeredLinePartition
{
    internal const string Name = "self-entry-or-attack-goad";

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override IReadOnlyList<string> Wordings => [TargetedGoadEffectFamily.Wording];
    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.Effect is EffectDef.Goad { Who: Affected.Target }
        && !(frame.Targets is [var target] && TargetedGoadEffectFamily.IsOptionalCreatureSlot(target));

    internal override bool Accepts(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersOrAttacksSelf { PrintedReference: { Length: > 0 } },
        Effect: EffectDef.Goad
        {
            Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null, NoEach: false },
            Duration: var duration,
        },
        Targets: [var target],
        Optional: false, If: null, Word: null, RequiredAnchor: null,
        FunctionsIn: ZoneType.Battlefield, EachModeOncePerTurn: false,
    } && target == TargetSpec.CreaturePermanent && duration == DurationDef.UntilYourNextTurn;
}
