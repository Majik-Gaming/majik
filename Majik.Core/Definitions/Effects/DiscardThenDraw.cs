using Majik.Core.CardText.Families;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Primitives;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>"Discard a card. If you do, draw ..." (CR 608.2c, 701.9a): the discard is an instruction, not a payment
    /// (<see cref="OptionalDiscardDraw"/>), and the draw happens only if a card was discarded, wherever that card went.</summary>
    public sealed record DiscardThenDraw : EffectDef
    {
        internal override TriggerOffer EventAmountNeeds => Then.EventAmountNeeds;

        public DiscardThenDraw(Draw then)
        {
            if (then is not { Count: QuantityDef.Fixed { Value: 1 or 2 } })
                throw new ArgumentException("The conditional draw must be one or two cards.", nameof(then));
            Then = then;
        }

        public Draw Then { get; }
        public Drawers.TriggeringPlayer? DamagedPlayer { get; init; }

        internal override int WatchedDamageInstructionValue(in AttackInstructionWorth worth, int damage) =>
            DamagedPlayer is not null && Then.Count is QuantityDef.Fixed count && worth.NamedPlayer is { } player
                && player.Zones.Hand.Count > 0 ? WatchedDamageValue.RedrawWorth(worth.Actor, player, 1, count.Value) : 0;

        public override int CardsTakenFromLibrary(LibraryTakeProbe probe, Player player) =>
            DamagedPlayer is null ? Then.CardsTakenFromLibrary(probe, player)
                : ReferenceEquals(probe.TriggeringPlayer, player) && player.Zones.Hand.Count > 0
                    ? Then.Count.Evaluate(probe.Context()) : 0;

        internal override BotIntent Intent => BotIntent.CardAdvantage;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Then.SourceIn(writer) is { } draw ? $"new EffectDef.DiscardThenDraw({draw})"
                + (DamagedPlayer is null ? "" : $" {{ DamagedPlayer = {DamagedPlayer.SourceIn(writer)} }}") : null;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var player = DamagedPlayer is null ? context.Controller : context.Resolution.TriggeringPlayer;
            if (player is null || player.HasLost) return;
            var rule = new DiscardRule(1) { AtRandom = DamagedPlayer is not null };
            var discarded = await DiscardChoice.DiscardAsync(context.Resolution, player, rule).ConfigureAwait(false);
            if (discarded.Count == 0 || player.HasLost) return;
            if (DamagedPlayer is null) await Then.Resolve(context).ConfigureAwait(false);
            else await Fx.DrawCardsAsync(player, Then.Count.Evaluate(context), context.Resolution).ConfigureAwait(false);
        }
    }
}
