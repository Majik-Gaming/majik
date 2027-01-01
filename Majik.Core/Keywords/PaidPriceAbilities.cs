using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Simulation;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>
/// The abilities a keyword's price brings to the permanent that prints it, each conditional on
/// <see cref="Permanent.PricePaid"/> (CR 702.74a, 702.109a, 702.152a). They are abilities of the permanent: one that
/// loses its abilities or becomes a copy of something else loses them with it (CR 613.1f, 707.2).
/// </summary>
internal static class PaidPriceAbilities
{
    internal const string Blitz = "Blitz";

    private const string DashHaste = "Dash: haste";
    private const string BlitzHaste = "Blitz: haste";

    /// <summary>What <paramref name="row"/> brings to <paramref name="card"/>, for the caller to give it.</summary>
    internal static IEnumerable<IAbility> BroughtTo(Permanent card, Player owner, TurnCastPrice row)
    {
        if ((row.Brings & PriceBrings.SacrificedAsItEnters) != 0)
            yield return EvokeFactory.Build(card, owner);
        if ((row.Brings & PriceBrings.Haste) != 0)
        {
            var dash = row.Keyword == AlternativePriceKeyword.Dash;
            yield return new ConditionalSelfGrant(new KeywordAbility("Haste", card, owner),
                dash ? static bearer => bearer.PricePaid == AlternativePriceKeyword.Dash
                    : static bearer => bearer.PricePaid == AlternativePriceKeyword.Blitz,
                keyword: null, dash ? DashHaste : BlitzHaste, "Haste");
        }
        if ((row.Brings & PriceBrings.DrawsWhenItDies) != 0)
            yield return BlitzDies(card, owner);
    }

    /// <summary>Whether <paramref name="card"/> already holds what <paramref name="row"/> brings, for a binder that may
    /// read a card its own code built.</summary>
    internal static bool IsAttached(Permanent card, TurnCastPrice row) =>
        (row.Brings & PriceBrings.SacrificedAsItEnters) != 0 ? HasTrigger(card, EvokeFactory.Keyword)
        : HasGrant(card, row.Keyword == AlternativePriceKeyword.Dash ? DashHaste : BlitzHaste);

    private static bool HasTrigger(Permanent card, string keyword)
    {
        foreach (var ability in card.Abilities)
            if (ability is TriggeredAbility trigger && trigger.KeywordName == keyword) return true;
        return false;
    }

    private static bool HasGrant(Permanent card, string text)
    {
        foreach (var ability in card.Abilities)
            if (ability is ConditionalSelfGrant grant && grant.Text == text) return true;
        return false;
    }

    // CR 702.152a, 603.10a: "When this permanent is put into a graveyard from the battlefield, draw a card." "You" is its
    // controller as it died, and it died for any reason.
    internal static TriggeredAbility BlitzDies(Permanent source, Player controller, TriggerIdentity? restored = null)
    {
        var effect = new Effect("Blitz — draw a card", async rc =>
            await Fx.DrawCardsAsync(rc.You(source), 1, rc).ConfigureAwait(false));
        return new TriggeredAbility(restored, source, controller, Triggers.OnDies(source), [effect],
            activeZones: [ZoneType.Battlefield],
            interveningIfFor: firing => firing.SourceView(source).Status.PricePaid == AlternativePriceKeyword.Blitz)
        {
            KeywordName = Blitz,
            Program = TriggerProgram.OfKeyword(Blitz),
        };
    }
}
