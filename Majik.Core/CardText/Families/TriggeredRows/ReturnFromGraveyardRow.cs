using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>
/// "return target ... card from your graveyard to your hand" or "to the battlefield", tapped or not, and "put target ...
/// card from your graveyard on top of your library" (CR 400.7, 603.3d, 608.2b): one card, "up to one", or two or "up to
/// two", which move together (CR 603.6a). The words are <see cref="GraveyardTargetPhrase"/>'s; "another" is measured from
/// the source (CR 115.1, 603.10a).
/// </summary>
internal sealed class ReturnFromGraveyardRow : TriggerInstructionRow
{
    internal override string Id => "return-from-graveyard";

    internal override bool Records(EffectDef effect) => effect is EffectDef.ReturnFromGraveyard;

    internal override bool Matches(EffectDef effect) =>
        effect is EffectDef.ReturnFromGraveyard { Who: Affected.Target { JoinedSource: null } };

    internal override bool Takes(EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        targets is [{ Max: 1 or 2 } slot] && (slot.Min == 0 || slot.Min == slot.Max)
        && slot is { Rules: { DistinctFromRequest: null, ControlledByRequest: null }, Filter: ZoneSelector { Zone: ZoneType.Graveyard } };

    // No game joins it.
    internal override bool Joins(EffectDef effect) => false;

    // CR 603.5: "you may" is chosen as the ability resolves; the target was chosen before.
    internal override bool MayBeOptional(EffectDef effect) => true;
}
