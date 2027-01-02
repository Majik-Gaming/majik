using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>Another permanent, or one that is attached, leaves the battlefield or dies (CR 603.6c, 700.4).</summary>
internal sealed class WatchedDepartureRow : TriggerEventRow
{
    internal override string Id => "departure";

    internal override bool LooksBack => true;

    internal static TriggerDef WithSourceZone(TriggerDef trigger, ConditionDef? condition) =>
        trigger is TriggerDef.ObjectLeaves { GraveyardOf: not null } departure
        && condition is not ConditionDef.SourceInZone { Zone: ZoneType.Graveyard }
            ? departure with { WatchFromBattlefield = true }
            : trigger;

    // CR 704.5m: the Aura whose enchanted permanent left is in the graveyard as the ability resolves, so it is no permanent to
    // change (CR 400.7). An Equipment stays on the battlefield.
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Once | TriggerOffer.NewToken
        | (trigger is TriggerDef.ObjectLeaves { Host.Attachment: Attachment.Enchanted }
            ? TriggerOffer.Source : TriggerOffer.Source | TriggerOffer.SourcePermanent)
        | (trigger is TriggerDef.ObjectLeaves { OneOrMore: false } leaves
            ? TriggerOffer.Object | TriggerOffer.ObjectController
                | (leaves.NamesPlayer ? TriggerOffer.Player : TriggerOffer.None)
                | (leaves is { OrSelf: false, To: DepartureEvent.Dies } && OnlyCreatures(leaves.What)
                    ? TriggerOffer.DamageDealer | TriggerOffer.BattlefieldCreature : TriggerOffer.None)
            : TriggerOffer.None);

    internal override bool ReservesRecords => true;

    internal override EffectDef? ReadSourceInstruction(string words) => ReturnFromGraveyardRow.ReadArrival(words);

    // Returning a noncreature can fire this ability again (CR 603.2c, 603.10a). The product games play independent firings.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect, IReadOnlyList<TargetSpec> targets) =>
        trigger is TriggerDef.ObjectLeaves { To: DepartureEvent.ReturnsToHand }
        && (effect is EffectDef.ReturnSpellToOwnersHand
            || effect is EffectDef.ReturnToOwnersHand { Who: Affected.Target { Slot: var slot } }
                && slot >= 0 && slot < targets.Count && ReturnsNoncreature(targets[slot].Filter)
            || effect is EffectDef.ReturnToOwnersHand { Who: Affected.Each each } && ReturnsNoncreature(each.Filter)
            || effect is EffectDef.ReturnChosenToOwnersHand chosen && ReturnsNoncreature(chosen.From.Filter));

    private static bool ReturnsNoncreature(Selector? selector) =>
        selector is ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter } && !OnlyCreatures(filter);

    private static bool OnlyCreatures(ObjectFilter filter) => TriggerDef.ObjectLeaves.OnlyType(filter, CardType.Creature);

    internal static bool ControllerReference(string text) => text is
        "that artifact's controller" or "that land's controller" or "that creature's controller" or "the creature's controller";

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectLeaves { GraveyardOf: null } or TriggerDef.ObjectLeaves { WatchFromBattlefield: true };
}
