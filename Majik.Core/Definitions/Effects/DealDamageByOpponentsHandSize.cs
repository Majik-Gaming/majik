using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Services;
using Majik.Core.Players;

namespace Majik.Core.Definitions;

public abstract partial record EffectDef
{
    /// <summary>The source deals each opponent damage equal to the size of that opponent's own hand (CR 120.4,
    /// 608.2h, 609.7). Each amount is read as the instruction resolves, before dealing one simultaneous event.</summary>
    public sealed record DealDamageByOpponentsHandSize : EffectDef
    {
        internal override BotIntent Intent => BotIntent.Burn;

        public override bool TakesLife() => true;

        public override int LifeChange(LibraryTakeProbe probe, Player player) =>
            ReferenceEquals(player, probe.Controller) ? 0 : -player.Zones.Hand.CardsView.Count;

        internal override async ValueTask Resolve(EffectContext context)
        {
            var players = ApnapOrdering.PlayersThisTurn([.. context.Scope.Players]);
            var damage = new List<DamageToDeal>();
            foreach (var opponent in ContextOpponents.Of(players, context.Controller))
            {
                var count = opponent.Zones.Hand.CardsView.Count;
                if (count > 0) damage.Add(new DamageToDeal(opponent, count));
            }
            if (damage.Count != 0) await DamageFunnel.DealTogetherAsync(damage, context.Resolution).ConfigureAwait(false);
        }
    }
}
