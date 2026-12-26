using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Primitives;

/// <summary>The quality named by an ordinary single-object behold instruction (CR 701.4).</summary>
public readonly record struct BeholdQuality(CardSubtype Subtype, bool CreatureOnly = false)
{
    internal bool Matches(ICard card) => CurrentCharacteristics.HasSubtype(card, Subtype)
        && (!CreatureOnly || CurrentCharacteristics.HasType(card, CardType.Creature));

    internal string Description
    {
        get
        {
            var subtype = Subtype.ToString();
            var article = subtype[0] is 'A' or 'E' or 'I' or 'O' or 'U' ? "an" : "a";
            return $"behold {article} {subtype}{(CreatureOnly ? " creature" : "")}";
        }
    }
}

public enum BeholdOrigin
{
    Battlefield,
    Hand,
}

/// <summary>CR 400.7, 701.4b — the exact object and the quality it had when beheld.</summary>
public readonly record struct BeholdResult(ObjectRef Object, BeholdOrigin Origin, BeholdQuality Quality);

/// <summary>CR 701.4 — choose a qualifying permanent you control or reveal a qualifying card from your hand.</summary>
public static class Behold
{
    /// <summary>Offer "you may behold ... If you do ..." while resolving. Null means no object was beheld.</summary>
    public static async ValueTask<BeholdResult?> MayAsync(ResolutionContext context, Player player,
        BeholdQuality quality, string benefit, BotIntent intent)
    {
        if (context.DecisionsOf(player) is null) return null;
        var cost = new BeholdAdditionalCost(quality) { IsResolutionOffer = true };
        var offer = PaymentOffer.MayPay(player, ManaCost.Zero, context.SourceCard ?? context.Source,
            benefit, intent, [cost]);
        return await ResolutionPayment.TryPayAsync(offer, context).ConfigureAwait(false) ? cost.Result : null;
    }

    internal static IEnumerable<Card> Eligible(Player player, BeholdQuality quality, ICard? castSpell) =>
        SacrificeChoice.Controlled(player)
            .Concat<Card>(AdditionalCostHand.Without(player, castSpell).OfType<Card>()
                .Where(card => card.Zone == ZoneType.Hand && ReferenceEquals(card.Owner, player)))
            .Where(card => !card.HasLeftTheGame && quality.Matches(card));

    internal static BeholdResult? Nominate(Card card, BeholdQuality quality) => card.Zone switch
    {
        ZoneType.Battlefield => new(card.Ref, BeholdOrigin.Battlefield, quality),
        ZoneType.Hand => new(card.Ref, BeholdOrigin.Hand, quality),
        _ => null,
    };

    internal static bool Commit(Player player, Card card, BeholdResult selection, ICard? castSpell)
    {
        if (Nominate(card, selection.Quality) != selection
            || !Eligible(player, selection.Quality, castSpell).Contains(card))
            return false;
        if (selection.Origin != BeholdOrigin.Hand) return true;

        // CR 701.20a. Grant sight before publishing so observers see only this hand card.
        var game = player.Game;
        using var showing = HandReveals.RevealToAll([card]);
        if (castSpell is not null && game?.Services.Stack.FindCast(castSpell) is { } cast)
            HandReveals.RevealForCast(card, cast.RevealIdentity());
        else
            HiddenZoneReveals.DuringInstruction(card, ZoneType.Hand, player);
        game?.Services.EventBus.Publish(new CardRevealedEvent(card, player, ZoneType.Hand, castSpell?.Name ?? selection.Quality.Description));
        return true;
    }
}
