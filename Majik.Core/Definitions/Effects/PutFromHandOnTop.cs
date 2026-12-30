using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Zones;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Put two cards from your hand on top of your library in any order" (CR 401.4, 608.2c): the controller
    /// chooses the cards and their order in one decision, the first on top, and they move together (CR 603.10a). A hand
    /// with fewer gives what it has (CR 609.3). Nobody else sees them (CR 401.2).</summary>
    public sealed record PutFromHandOnTop(int Count) : EffectDef
    {
        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new EffectDef.PutFromHandOnTop({DefinitionLiterals.Number(Count)})";

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = context.Controller;
            if (player.HasLost) return;
            var hand = player.Zones.Hand.CardsView.ToArray();
            var count = Math.Min(Count, hand.Length);
            if (count == 0) return;
            var rc = context.Resolution;
            // With no seat to ask: the newest cards, the older of them on top.
            var ordered = rc.DecisionsOf(player) is { } decisions && decisions.IsSeated(player)
                ? await decisions.OrderFromHandAsync(player, hand, count, BotIntent.LibraryReorder, rc.Ct).ConfigureAwait(false)
                : hand[^count..];
            // CR 800.4a: a player who left the game during the choice is moved nothing.
            if (!player.HasLost) await HandToLibraryTop.PutAsync(rc, player, ordered).ConfigureAwait(false);
        }
    }
}
