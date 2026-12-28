using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Put the exiled card into its owner's hand" (CR 607.2a, 400.7, 109.5): the cards the ability's source
    /// exiled, that are still in exile (a card that left exile since, or that an earlier object of the same card exiled, is
    /// not one of them), each to the hand of its owner. The source is the object the ability is of: one that has left the
    /// battlefield by the time the ability resolves reads its own cards (CR 608.2h).</summary>
    public sealed record ReturnExiledToHand : EffectDef
    {
        internal override bool ReadsExiled => true;

        internal override async ValueTask Resolve(EffectContext context)
        {
            if (context.Source is not { } source) return;
            var moves = context.Resolution.ExiledWith(source)
                .Where(card => card.Owner is not null && card.Zone == ZoneType.Exile)
                .Select(card => new ZoneMove(card, ZoneType.Hand)).ToList();
            if (moves.Count == 0) return;
            var zones = ResolvingGame.Zones(context.Resolution, null) ?? moves[0].Card.Owner?.Game?.Services.Zones;
            if (zones is not null) await zones.MoveCardsToAsync(moves, context.Resolution).ConfigureAwait(false);
        }
    }
}
