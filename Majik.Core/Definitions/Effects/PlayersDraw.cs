using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Target player draws two cards", "each player draws X cards" (CR 121.2c): the number is fixed once, for the
    /// resolving object's controller, before anybody draws (CR 107.3, 109.5, 608.2h). Then each named player in turn order
    /// makes all of their draws before the next player starts, through the one draw path, which replaces the number and each
    /// draw for that player (CR 121.2a, 121.6b). State-based actions wait for the instruction's end (CR 704.3), so an empty
    /// library loses only then (CR 704.5b).</summary>
    public sealed record PlayersDraw(Drawers Who, QuantityDef Count) : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Draw;

        internal override bool ReadsAnnouncedX => Count == QuantityDef.AnnouncedX;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Who.SourceIn(writer) is { } who && Count.SourceIn(writer) is { } count
                ? $"new EffectDef.PlayersDraw({who}, {count})" : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var players = Who.Resolve(context);
            if (players.Count == 0) return;
            // CR 608.2h — every number is fixed before anyone draws; each may be that player's own.
            var counts = players.ToDictionary(player => player, player => Count.Evaluate(context.WithChosenPlayer(player)));
            foreach (var player in players)
                if (counts[player] > 0 && !player.HasLost)
                    await Fx.DrawCardsAsync(player, counts[player], context.Resolution).ConfigureAwait(false);
        }
    }
}
