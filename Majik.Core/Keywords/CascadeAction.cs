using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Cards.Types;
using Majik.Core.Decisions;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

/// <summary>CR 702.85a. Exile through the first cheaper nonland, offer its eligible cast, then
/// put the remaining exiled cards on the bottom in private random order.</summary>
[CastsWhileResolving]
internal static class CascadeAction
{
    internal static async ValueTask CascadeAsync(ResolutionContext rc, Player controller, int sourceManaValue)
    {
        if (ResolvingGame.Zones(rc, controller.Game?.Services.Zones) is not { } zones) return;
        var library = controller.Zones.Library.CardsView;
        var seen = new HashSet<Guid>();
        var exiled = new List<ZoneMove>();
        Card? hit = null;
        while (controller.IsInGame && library.Count > 0 && library[0] is Card top)
        {
            var original = top.Ref;
            // CR 609.3, 614.6. A prevented move cannot keep the scan on the same top card.
            if (!seen.Add(original.CardId)) break;
            var eligible = IsEligible(top, sourceManaValue);
            var moved = await zones.MoveCardsReportingAsync(
                [new ZoneMove(top, ZoneType.Exile) { ExpectedObject = original }], rc).ConfigureAwait(false);
            foreach (var move in moved)
            {
                if (move.Original != original || move is not { From: ZoneType.Library, To: ZoneType.Exile, Result: { } reference })
                    continue;

                exiled.Add(new ZoneMove(top, ZoneType.Library) { ExpectedObject = reference });
                if (eligible)
                {
                    hit = top;
                    break;
                }
            }
            if (hit is not null) break;
        }

        if (hit is not null && controller.IsInGame && IsCurrentExile(exiled[^1]) && !hit.IsExiledFaceDown
            && await OfferAsync(rc, controller, hit, exiled[^1].ExpectedObject!.Value, sourceManaValue)
                .ConfigureAwait(false))
            exiled.RemoveAt(exiled.Count - 1);

        var rest = exiled.Where(IsCurrentExile).ToList();
        if (controller.IsInGame && rest.Count > 0)
            await zones.MoveToRandomLibraryBottomAsync(rest, controller, rc).ConfigureAwait(false);
    }

    private static bool IsCurrentExile(ZoneMove move) =>
        move.Card is Card { Zone: ZoneType.Exile, HasLeftTheGame: false } card && card.Ref == move.ExpectedObject;

    private static async ValueTask<bool> OfferAsync(ResolutionContext rc, Player controller, Card card,
        ObjectRef reference, int sourceManaValue)
    {
        if (rc.Game is not { CastWhileResolving: { } cast, WhyNotCastWhileResolving: { } whyNot } game)
            return false;
        // CR 702.85a, 400.7h. Check each proposed face and name the exact exiled incarnation.
        var free = EffectCast.WithoutPaying(sourceManaValue).ForExiledObject(reference);
        if (whyNot(controller, card, free) is { } refused)
        {
            rc.Agent?.NotifyCastUnavailable(refused);
            return false;
        }

        var wants = await rc.Decisions.Ask(new YesNo(controller,
            new DecisionContext(DecisionReason.CastOffer, $"Cascade: cast {card.Name} without paying its mana cost?")
            {
                View = game,
                SourceName = card.Name,
                Casting = free,
                CastCard = card,
            }), rc.Ct).ConfigureAwait(false);
        return wants && controller.IsInGame && await cast(controller, card, free, rc.Ct).ConfigureAwait(false);
    }

    private static bool IsEligible(ICard card, int sourceManaValue) =>
        !CurrentCharacteristics.HasType(card, CardType.Land) && SpellManaValue.Of(card) < sourceManaValue;
}
