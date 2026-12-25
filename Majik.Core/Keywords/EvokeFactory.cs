using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.74 — Evoke. Produces the printed triggered ability that pairs with
/// the evoke keyword on every evoke creature:
///
///   "When this creature enters, if its evoke cost was paid, sacrifice it."
///
/// Implementation notes:
/// - The trigger fires on the source creature's ETB <see cref="CardMovedEvent"/>
///   (Battlefield destination).
/// - <see cref="TriggeredAbility.InterveningIf"/> re-checks
///   <see cref="Creature.EvokeWasPaid"/> when the ability would go on the stack
///   (CR 603.4). The flag is set by
///   <see cref="Majik.Core.Costs.EvokeAlternativeCost.OnResolved"/> just before
///   the spell's card transitions Stack → Battlefield, so the flag is true
///   here exactly when the spell was cast for its evoke cost.
/// - The sacrifice effect (CR 701.16) moves the creature from battlefield to
///   its owner's graveyard. We guard against the creature having already left
///   the battlefield (rare interaction — Stifle / replacement effects).
/// </summary>
public static class EvokeFactory
{
    internal const string Keyword = "Evoke";

    public static TriggeredAbility Build(Permanent source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var controller = source.Controller ?? source.Owner
            ?? throw new InvalidOperationException("Evoke source must have a controller or owner");
        return Build(source, controller);
    }

    internal static TriggeredAbility Build(Permanent source, Player controller, TriggerIdentity? restored = null)
    {
        var condition = Triggers.AfterZoneChange(
            (e, _) => ReferenceEquals(e.Card, source) && e.ToZone == ZoneType.Battlefield);

        var effect = new Effect("Evoke — sacrifice (CR 702.74a)", async ctx =>
        {
            // CR 400.7 — "sacrifice it" is the permanent that entered: one that has
            // left is not sacrificed, also when it is back (a blink in response).
            if (!ctx.SourceIsStillThatPermanent(source)) return;

            var owner = source.Owner;
            if (owner == null) return;

            // CR 701.16 — sacrifice: move to owner's graveyard.
            await Majik.Core.Primitives.Fx.SacrificeAsync(source, ctx).ConfigureAwait(false);
        });

        return new TriggeredAbility(restored, source, controller, condition, [effect],
            activeZones: [ZoneType.Battlefield],
            interveningIfFor: _ => source.EvokeWasPaid)
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };
    }
}
