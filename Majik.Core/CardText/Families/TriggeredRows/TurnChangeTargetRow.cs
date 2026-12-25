using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"target creature gets ...", or "up to one": chosen as the ability is put on the stack (CR 603.3d) and asked
/// again as it resolves (CR 608.2b).</summary>
internal sealed class TurnChangeTargetRow : TurnChangeInstructionRow
{
    internal override string Id => "turn-change-target";

    protected override bool Holds(TurnChange change) => change.Who is Affected.Target;

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) => One(targets, ZoneType.Battlefield);
}
