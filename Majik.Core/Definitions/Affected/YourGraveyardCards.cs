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
        internal override ObjectFilter GraveyardGroupFilter => Filter;

        /// <summary>Whether the wording places "your graveyard" in the arrival clause.</summary>
        public bool NamesDestinationInArrival { get; init; }

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            List<object>? cards = null;
            var excluded = ExceptSacrificed ? context.Resolution.SacrificePaymentObject?.Result : null;
            AddGraveyardCards(context.Controller, Filter, excluded, ScopeOf(context), ref cards);
            return cards is null ? [] : cards;
        }

        internal bool Matches(Card card, in LiveScope scope) =>
            MatchesGraveyardCard(card, Filter, scope);

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(Filter) is { } filter
                ? $"new Affected.YourGraveyardCards({filter}{(ExceptSacrificed ? ", ExceptSacrificed: true" : "")})"
                    + (NamesDestinationInArrival ? " { NamesDestinationInArrival = true }" : "")
                : null;
    }

    /// <summary>Matching cards in each remaining player's graveyard (CR 404.1, 800.4a).</summary>
    public sealed record AllGraveyardCards(ObjectFilter Filter) : Affected
    {
        internal override ObjectFilter GraveyardGroupFilter => Filter;

        internal override IReadOnlyList<object> Resolve(EffectContext context)
        {
            List<object>? cards = null;
            var scope = ScopeOf(context);
            if (context.Controller.Game is { } game)
            {
                foreach (var player in game.Players)
                    if (!player.HasLost) AddGraveyardCards(player, Filter, null, scope, ref cards);
            }
            else AddGraveyardCards(context.Controller, Filter, null, scope, ref cards);
            return cards is null ? [] : cards;
        }

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            writer.Filter(Filter) is { } filter ? $"new Affected.AllGraveyardCards({filter})" : null;
    }

    // CR 109.5: "you" is the controller even when the card lies in a different player's graveyard.
    private static LiveScope ScopeOf(EffectContext context) =>
        new(context.Source, context.Controller, context.Controller.Game?.Services.Effects);

    private static void AddGraveyardCards(Players.Player player, ObjectFilter filter, ObjectRef? excluded,
        in LiveScope scope, ref List<object>? cards)
    {
        foreach (var candidate in player.Zones.Graveyard.CardsView)
            if (candidate is Card card && card.Ref != excluded && MatchesGraveyardCard(card, filter, scope))
                (cards ??= []).Add(card);
    }

    private static bool MatchesGraveyardCard(Card card, ObjectFilter filter, in LiveScope scope) =>
        card is not Permanent { IsToken: true } && LiveDefinition.Matches(filter, scope, card);
}
