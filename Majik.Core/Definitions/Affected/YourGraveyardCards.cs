using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record Affected
{
    /// <summary>All matching cards in the controller's graveyard. An instruction naming "other" cards omits the
    /// resulting object of its sacrifice payment (CR 109.5, 111.6, 400.7j, 118.12).</summary>
    public sealed record YourGraveyardCards(ObjectFilter Filter, bool ExceptSacrificed = false) : Affected
    {
        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            var player = context.Controller;
            var scope = new LiveScope(context.Source, player, player.Game?.Services.Effects);
            var excluded = ExceptSacrificed ? context.Resolution.SacrificePaymentObject?.Result : null;
            List<object>? cards = null;
            foreach (var candidate in player.Zones.Graveyard.CardsView)
                if (candidate is Card card && card.Ref != excluded && Matches(card, scope))
                    (cards ??= []).Add(card);
            return cards is null ? [] : cards;
        }

        internal bool Matches(Card card, in LiveScope scope) =>
            card is not Permanent { IsToken: true } && LiveDefinition.Matches(Filter, scope, card);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(Filter) is { } filter
                ? $"new Affected.YourGraveyardCards({filter}{(ExceptSacrificed ? ", ExceptSacrificed: true" : "")})"
                : null;
    }
}
