using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// CR 702.74a. "When this permanent enters, if its evoke cost was paid, its controller sacrifices it." The condition reads
/// <see cref="Permanent.PricePaid"/>; the sacrifice is a trigger of its own beside the creature's "enters" abilities, ordered by
/// their controller (CR 603.3b).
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

            // CR 702.74a, 701.21a: "its controller sacrifices it", also one who has taken it since it entered.
            if (source.Controller is { } holder)
                await Majik.Core.Primitives.Fx.SacrificeIfYouControlAsync(source, holder, ctx).ConfigureAwait(false);
        });

        return new TriggeredAbility(restored, source, controller, condition, [effect],
            activeZones: [ZoneType.Battlefield],
            interveningIfFor: _ => source.PricePaid == Costs.AlternativePriceKeyword.Evoke)
        {
            KeywordName = Keyword,
            Program = TriggerProgram.OfKeyword(Keyword),
        };
    }
}
