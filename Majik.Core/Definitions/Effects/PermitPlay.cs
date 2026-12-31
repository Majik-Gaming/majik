using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.Costs;
using Majik.Core.Decisions;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>Permission to play an object this instruction exiled (CR 305.2, 400.7, 611.2a). For a discarded card,
    /// the player first chooses whether to exile the exact card the discard put in their graveyard (CR 118.12).</summary>
    public sealed record PermitPlay(Referent Card, ExilePlayExpiry Until) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.Keywords", $"new EffectDef.PermitPlay(Referent.{Card}, ExilePlayExpiry.{Until})");

        internal override async ValueTask Resolve(EffectContext context)
        {
            var resolution = context.Resolution;
            var player = context.Controller;
            if (Card != Referent.DiscardedCard || resolution.TriggeringObject is not { Card: var card }
                || !ReferenceEquals(card.Owner, player) || player.HasLost
                || !resolution.TriggeringCardHasStayedIn(card, ZoneType.Graveyard)) return;
            var reference = card.Ref;
            if (!await resolution.Decisions.MayAsync(player, resolution.Game, $"Exile {card.Name} to play it this turn?",
                    Intent, context.SourceName, resolution.Ct).ConfigureAwait(false) || player.HasLost) return;
            var zones = ResolvingGame.Zones(resolution, null) ?? player.Game?.Services.Zones;
            if (zones is null) return;
            var moves = await zones.MoveCardsReportingAsync(
                [new ZoneMove(card, ZoneType.Exile) { ExpectedObject = reference }], resolution).ConfigureAwait(false);
            if (moves is [{ From: ZoneType.Graveyard, To: ZoneType.Exile, Result: { } exile }])
                Grant(card, exile, player, Until, resolution);
        }

        internal static bool CanGrant(Card card, ObjectRef exile, Player player) =>
            player.IsInGame && card is { Zone: ZoneType.Exile, IsExiledFaceDown: false, HasLeftTheGame: false }
                && card.Ref == exile;

        internal static void Grant(Card card, ObjectRef exile, Player player, ExilePlayExpiry until, ResolutionContext resolution)
        {
            if (CanGrant(card, exile, player))
                ExilePlayPermission.GrantUntil(card, player, PermittedCastPrice.ItsManaCost,
                    until, ResolvingGame.EventBus(resolution, null));
        }
    }
}
